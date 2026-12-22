// Requiere el servidor --serve-fixtures y Playwright. No conecta con producción.
const { chromium } = require(process.argv[2] || 'playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const os = require('node:os');

(async () => {
  const browser = await chromium.launch({ channel: 'chrome', headless: true });
  const page = await browser.newPage({ viewport: { width: 1366, height: 900 } });
  const errors = [];
  page.on('pageerror', error => errors.push(error.message));
  const root = 'http://127.0.0.1:5088/reportes/compras';
  const artifacts = path.join(os.tmpdir(), 'control-operativo-reportes');
  fs.mkdirSync(artifacts, { recursive: true });
  try {
    assert.equal((await page.goto(root)).status(), 200);
    await page.getByRole('heading', { name: 'Compras por producto', exact: true }).waitFor();
    assert.equal(await page.locator('#report-from').getAttribute('aria-invalid'), 'false');
    assert.match(await page.title(), /Compras por producto/);
    assert.equal(await page.locator('.hp-table tbody tr').count(), 1);
    await page.screenshot({ path: path.join(artifacts, 'desktop.png'), fullPage: true });
    await page.getByLabel('Desde', { exact: true }).fill('2026-11-01');
    await page.getByLabel('Hasta', { exact: true }).fill('2026-11-03');
    await page.getByLabel('Tipo', { exact: true }).focus();
    await page.keyboard.press('ArrowDown');
    await page.keyboard.press('Enter');
    assert.equal(await page.getByLabel('Tipo', { exact: true }).inputValue(), 'Contado');
    await page.getByLabel('Proveedor', { exact: true }).selectOption('Proveedor');
    await Promise.all([page.waitForURL(/Desde=2026-11-01/), page.getByRole('button', { name: 'Consultar', exact: true }).click()]);
    // Exporta los filtros confirmados aunque se edite el formulario sin consultar.
    await page.getByLabel('Hasta', { exact: true }).fill('2026-11-10');
    const csvHref = await page.getByRole('link', { name: 'Descargar CSV' }).getAttribute('href');
    const csvUrl = new URL(csvHref, root);
    assert.equal(csvUrl.pathname, '/reportes/compras-productos.csv');
    assert.equal(csvUrl.searchParams.get('hasta'), '2026-11-03');
    assert.equal(csvUrl.searchParams.get('proveedor'), 'Proveedor');
    assert.equal(csvUrl.searchParams.get('tipo'), 'Contado');
    const download = await page.request.get(csvUrl.toString());
    assert.equal(download.status(), 200);
    assert.match(download.headers()['content-disposition'], /attachment/);
    assert.match(await download.text(), /'=SUM/);

    await page.goto(`${root}?Desde=2026-11-03&Hasta=2026-11-01`);
    assert.equal(await page.locator('#report-to').getAttribute('aria-invalid'), 'true');
    assert.equal(await page.locator('#report-error').evaluate(el => el === document.activeElement), true);
    assert.equal(await page.getByRole('link', { name: 'Descargar CSV' }).count(), 0);
    assert.equal(await page.locator('.hp-table').count(), 0);
    await page.goto(`${root}?Desde=no-es-fecha&Hasta=2026-11-03`);
    assert.equal(await page.locator('#report-from').getAttribute('aria-invalid'), 'true');
    assert.match(await page.locator('#from-error').innerText(), /Indica una fecha inicial válida/);
    await page.goto(`${root}?Proveedor=Sin%20compras`);
    assert.match(await page.locator('.hp-empty').innerText(), /No hay compras/);
    const failure = await page.goto(`${root}?Proveedor=Error%20de%20prueba`);
    assert.equal(failure.status(), 503);
    assert.match(await page.getByRole('alert').innerText(), /Conservamos los filtros/);
    assert.equal(await page.getByLabel('Proveedor', { exact: true }).inputValue(), 'Error de prueba');
    assert.equal(await page.locator('.hp-table').count(), 0);
    await page.getByRole('link', { name: 'Restablecer filtros' }).click();
    assert.equal(await page.getByLabel('Proveedor', { exact: true }).inputValue(), '');

    await page.setViewportSize({ width: 390, height: 844 });
    await page.waitForFunction(() => document.querySelector('.sidebar').getBoundingClientRect().right <= 1);
    await page.screenshot({ path: path.join(artifacts, 'mobile.png'), fullPage: true });
    const geometry = await page.evaluate(() => ({ width: innerWidth, scroll: document.documentElement.scrollWidth,
      tableOverflow: getComputedStyle(document.querySelector('.hp-table-wrap')).overflowX }));
    assert.ok(geometry.scroll <= geometry.width + 1, `Desborde de página: ${JSON.stringify(geometry)}`);
    assert.equal(geometry.tableOverflow, 'auto');
    await page.locator('.hp-table-wrap').focus();
    await page.keyboard.press('ArrowRight');
    await page.emulateMedia({ media: 'print' });
    assert.equal(await page.locator('.sidebar').evaluate(el => getComputedStyle(el).display), 'none');
    assert.equal(await page.locator('.hp-filters').evaluate(el => getComputedStyle(el).display), 'none');
    await page.pdf({ path: path.join(artifacts, 'compras-productos.pdf'), format: 'A4', landscape: true });
    await page.emulateMedia({ media: 'screen' });
    await page.setViewportSize({ width: 1366, height: 900 });
    for (const [route, title] of [['cuentas-por-pagar', 'Cuentas por pagar'], ['proveedores', 'Resumen de proveedores']]) {
      const url = `http://127.0.0.1:5088/reportes/${route}`;
      assert.equal((await page.goto(url)).status(), 200);
      await page.getByRole('heading', { name: title, exact: true }).waitFor();
      assert.equal(await page.locator('.hp-table tbody tr').count(), 2);
      assert.equal(await page.locator('.report-nav [aria-current="page"]').innerText(), title);
      if (route === 'cuentas-por-pagar') {
        assert.equal(await page.locator('input[type=date]').count(), 0);
        assert.match(await page.locator('.hp-table').innerText(), /Sin vencimiento/);
        assert.match(await page.locator('.hp-table').innerText(), /Pagada/);
        assert.equal((await page.goto(url + '?Desde=invalida')).status(), 200);
      } else {
        assert.match(await page.locator('.hp-table').innerText(), /Inactivo/);
        await page.getByLabel('Desde', { exact: true }).fill('2026-10-01');
        await page.getByLabel('Hasta', { exact: true }).fill('2026-10-31');
        await Promise.all([page.waitForURL(/Desde=2026-10-01/), page.getByRole('button', { name: 'Consultar', exact: true }).click()]);
        assert.match(await page.locator('.report-summary').innerText(), /01\/10\/2026/);
        assert.match(await page.locator('.report-note').innerText(), /situación actual/);
      }
      const downloadUrl = new URL(await page.getByRole('link', { name: 'Descargar CSV' }).getAttribute('href'), url);
      const financialCsv = await page.request.get(downloadUrl.toString());
      assert.equal(financialCsv.status(), 200);
      assert.match(financialCsv.headers()['content-disposition'], /attachment/);
      await page.screenshot({ path: path.join(artifacts, `${route}-desktop.png`), fullPage: true });
      await page.setViewportSize({ width: 390, height: 844 });
      await page.waitForFunction(() => document.querySelector('.sidebar').getBoundingClientRect().right <= 1);
      assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth + 1));
      await page.screenshot({ path: path.join(artifacts, `${route}-mobile.png`), fullPage: true });
      await page.emulateMedia({ media: 'print' });
      assert.equal(await page.locator('.report-nav').evaluate(el => getComputedStyle(el).display), 'none');
      await page.emulateMedia({ media: 'screen' });
      await page.setViewportSize({ width: 1366, height: 900 });
      await page.setExtraHTTPHeaders({ 'X-Fixture-Scenario': 'empty' });
      await page.goto(url);
      assert.match(await page.locator('.hp-empty').innerText(), /No hay/);
      await page.setExtraHTTPHeaders({ 'X-Fixture-Scenario': 'error' });
      assert.equal((await page.goto(url)).status(), 503);
      assert.match(await page.getByRole('alert').innerText(), /Conservamos los filtros/);
      assert.equal(await page.getByRole('link', { name: 'Descargar CSV' }).count(), 0);
      await page.setExtraHTTPHeaders({ 'X-Fixture-Role': 'admin' });
      assert.equal((await page.goto(url)).status(), 200);
      assert.equal(await page.locator('#report-branch').count(), 0);
      assert.equal((await page.request.get(url + '?sucursalId=all', { headers: { 'X-Fixture-Role': 'admin' } })).status(), 403);
      await page.setExtraHTTPHeaders({ 'X-Fixture-Role': 'cajero' });
      assert.equal((await page.request.get(url, { headers: { 'X-Fixture-Role': 'cajero' } })).status(), 403);
      assert.equal((await page.request.get(downloadUrl.toString(), { headers: { 'X-Fixture-Role': 'cajero' } })).status(), 403);
      await page.setExtraHTTPHeaders({ 'X-Fixture-Role': 'anonymous' });
      assert.equal((await page.request.get(url, { headers: { 'X-Fixture-Role': 'anonymous' } })).status(), 401);
      await page.setExtraHTTPHeaders({});
    }
    await page.goto('http://127.0.0.1:5088/reportes/proveedores?sucursalId=s1');
    await page.locator('.report-nav').getByRole('link', { name: 'Compras por producto', exact: true }).click();
    assert.equal(new URL(page.url()).searchParams.get('sucursalId'), 's1');
    await page.goto('http://127.0.0.1:5088/reportes/proveedores?Desde=2026-11-03&Hasta=2026-11-01');
    assert.equal(await page.locator('#report-to').getAttribute('aria-invalid'), 'true');
    assert.equal(await page.locator('#report-error').evaluate(el => el === document.activeElement), true);
    assert.equal(await page.locator('.hp-table').count(), 0);
    await require('./bank-browser.cjs')({ page, artifacts });
    assert.deepEqual(errors, []);
    console.log('OK: tres reportes MVC, filtros, teclado, CSV, vacío, validación, error, móvil, impresión y autorización HTTP.');
    console.log(`Evidencia local: ${artifacts}`);
  } finally {
    await browser.close();
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
