const assert = require('node:assert/strict');
const { createServer } = require('node:http');
const { readFileSync } = require('node:fs');
const path = require('node:path');
const { chromium } = require(process.argv[2] || 'playwright');

const source = readFileSync(path.join(__dirname, '../backend-dotnet/ControlOperativo.Web/wwwroot/agenda-reminders.js'));
const start = '2026-11-23T12:00:00Z';
const server = createServer((req, res) => {
    const url = new URL(req.url, 'http://127.0.0.1');
    if (url.pathname === '/agenda-reminders.js') {
        res.writeHead(200, { 'Content-Type': 'application/javascript' });
        res.end(source);
        return;
    }
    const id = url.searchParams.get('id') || 'default';
    const time = url.searchParams.get('start') || start;
    const config = { usuarioUid: 'qa-agenda', tareas: [{ id, start: time, title: 'Revisar cierre',
        estado: 'Pendiente', alerta: { activa: true, momento: 'Al momento' } }] };
    res.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8' });
    res.end(`<!doctype html><title>QA Agenda</title><p id="agenda-notification-status"></p>
        <script src="/agenda-reminders.js"></script><script>
        SistemiAgendaReminders.initialize(${JSON.stringify(config).replaceAll('<', '\\u003c')});
        </script>`);
});

(async () => {
    await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
    const origin = 'http://127.0.0.1:' + server.address().port;
    const browser = await chromium.launch({ executablePath: process.env.QA_CHROME || undefined, headless: true });
    try {
        const context = await browser.newContext();
        const cdp = await browser.newBrowserCDPSession();
        const { browserContextIds } = await cdp.send('Target.getBrowserContexts');
        await cdp.send('Browser.setPermission', { permission: { name: 'notifications' }, setting: 'denied',
            origin, browserContextId: browserContextIds[0] });
        const alerts = [];
        async function tab(time) {
            const page = await context.newPage();
            await page.clock.install({ time: new Date(time) });
            page.on('dialog', async dialog => { alerts.push(dialog.message()); await dialog.dismiss(); });
            return page;
        }
        async function load(page, id, date = start) {
            await page.goto(origin + '/?' + new URLSearchParams({ id, start: date }));
        }
        async function settled(page) {
            // Se ordena detrás de cualquier entrega del fixture en el mismo Web Lock.
            await page.evaluate(async () => {
                const url = new URL(location.href);
                await navigator.locks.request('sistemi:agenda-alert:qa-agenda:' + url.searchParams.get('id') +
                    ':' + Date.parse(url.searchParams.get('start')), () => {});
            });
        }
        const first = await tab('2026-11-23T11:55:00Z');
        await load(first, 'reopen');
        await first.close();
        assert.equal(alerts.length, 0);
        const reopened = await tab('2026-11-23T12:05:00Z');
        await load(reopened, 'reopen');
        await settled(reopened);
        assert.equal(await reopened.evaluate(() => Notification.permission), 'denied');
        assert.equal(alerts.length, 1);
        await reopened.reload();
        await settled(reopened);
        assert.equal(alerts.length, 1);

        const left = await tab('2026-11-23T11:55:00Z');
        const right = await tab('2026-11-23T11:55:00Z');
        await Promise.all([load(left, 'two-tabs'), load(right, 'two-tabs')]);
        await Promise.all([left.clock.fastForward(6 * 60 * 1000), right.clock.fastForward(6 * 60 * 1000)]);
        await Promise.all([settled(left), settled(right)]);
        assert.equal(alerts.length, 2);

        const suspended = await tab('2026-11-23T11:55:00Z');
        await load(suspended, 'sleep');
        await suspended.clock.fastForward(25 * 60 * 60 * 1000);
        await settled(suspended);
        assert.equal(alerts.length, 2);
        console.log('OK agenda en Chromium: permiso denegado, cierre, reapertura, recarga, dos pestañas y salto de reloj por suspensión.');
    } finally {
        await browser.close();
    }
})().catch(error => {
    console.error(error);
    process.exitCode = 1;
}).finally(() => server.close());
