const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { chromium } = require(process.argv[2] || 'playwright');

const root = path.resolve(__dirname, '../../backend-dotnet/ControlOperativo.Web');
const view = fs.readFileSync(path.join(root, 'Views/Cocina/Index.cshtml'), 'utf8');
const html = '<!doctype html><html lang="es"><head><meta charset="utf-8"><style>body{margin:0;font-family:Arial,sans-serif}*{box-sizing:border-box}</style></head><body>' +
  view.slice(view.indexOf('<style>'))
    .replaceAll('@@', '@')
    .replaceAll('@headingTitle', 'Comandas de cocina')
    .replace('@(areaName ?? "Cocina")', 'Todas las áreas')
    .replace('@Html.AntiForgeryToken()', '<input value="fixture-token">') + '</body></html>';

const recipe = [
  { nombre: 'Piña', cantidad: 150, unidad: 'G', excluido: false },
  { nombre: 'Azúcar', cantidad: 25, unidad: 'G', excluido: true }
];
const item = id => ({
  id, nombre: 'Refresco de piña', presentacion: 'Vaso grande', cantidad: 2,
  tiempoEstimadoMinutos: 5, observaciones: 'Sin hielo', receta: recipe,
  preparacion: 'Licuar todos los ingredientes. Servir frío.'
});
const order = id => ({
  id, numero: id, estado: 'En proceso', creado: new Date().toISOString(),
  enProcesoAt: new Date().toISOString(), areaNombre: 'Barra de bebidas',
  nota: 'Cliente alérgico', tiempoEstimadoMinutos: 5, items: [item(id * 10), item(id * 10 + 1)]
});

(async () => {
  const browser = await chromium.launch({ executablePath: process.env.QA_CHROME || undefined, headless: true });
  try {
    const page = await browser.newPage({ viewport: { width: 820, height: 1180 } });
    page.setDefaultTimeout(15000);
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    let rows = [order(1), order(2), order(3)];
    let refreshCount = 0;
    await page.route('http://kitchen.test/**', async route => {
      const url = new URL(route.request().url());
      if (url.pathname === '/cocina/datos') {
        refreshCount++;
        return route.fulfill({ json: { orders: rows, config: { sonidoNuevaOrden: false } } });
      }
      if (url.pathname.endsWith('/imprimir')) {
        return route.fulfill({ json: { usarNavegador: true } });
      }
      if (url.pathname.endsWith('/cocina.js')) {
        return route.fulfill({ contentType: 'text/javascript', body: fs.readFileSync(path.join(root, 'wwwroot/cocina.js'), 'utf8') });
      }
      return route.fulfill({ contentType: 'text/html', body: html });
    });
    await page.addInitScript(() => { window.print = () => { window.fixturePrints = (window.fixturePrints || 0) + 1; }; });
    await page.goto('http://kitchen.test/');
    await page.waitForFunction(() => document.querySelectorAll('.kitchen-recipe-toggle').length === 6);
    const buttons = page.locator('.kitchen-recipe-toggle');
    assert.equal(await page.locator('.kitchen-recipe-content:visible').count(), 0);
    assert.equal(await page.locator('.kitchen-modifications:visible').count(), 6);
    assert.equal(await page.locator('.kitchen-item .kitchen-note:visible').count(), 6);
    assert.equal(await page.locator('.kitchen-item-presentation:visible').count(), 6);
    assert.equal(await page.getByRole('button', { name: 'Listo para entregar', exact: true }).count(), 3);
    assert.equal(await page.getByRole('button', { name: 'Imprimir comanda', exact: true }).count(), 3);
    await buttons.nth(0).click();
    await buttons.nth(1).click();
    await buttons.nth(0).click();
    assert.equal(await buttons.nth(0).getAttribute('aria-expanded'), 'false');
    assert.equal(await buttons.nth(1).textContent(), 'Ocultar receta');
    const focusedKey = await buttons.nth(0).getAttribute('data-recipe-toggle');
    const openedKey = await buttons.nth(1).getAttribute('data-recipe-toggle');
    const oldRefreshCount = refreshCount;
    rows[0].items.reverse();
    rows.push(order(4));
    await page.waitForResponse(response => response.url().endsWith('/cocina/datos'));
    await page.waitForFunction(() => document.querySelectorAll('.kitchen-recipe-toggle').length === 8);
    assert(refreshCount > oldRefreshCount);
    assert.equal(await page.locator('.kitchen-recipe-content:visible').count(), 1);
    const expanded = page.locator('.kitchen-recipe-toggle[aria-expanded="true"]');
    assert.equal(await expanded.getAttribute('data-recipe-toggle'), openedKey);
    assert.equal(await page.evaluate(() => document.activeElement.dataset.recipeToggle), focusedKey);
    assert.equal(await page.locator('.kitchen-item').first().locator('.kitchen-preparation').isVisible(), true);
    assert.equal(await page.locator('.kitchen-item').last().locator('.kitchen-preparation').isVisible(), false);
    await expanded.click();
    const cards = page.locator('#process > .kitchen-card');
    const firstBox = await cards.nth(0).boundingBox();
    const secondBox = await cards.nth(1).boundingBox();
    assert(secondBox.x > firstBox.x, 'Tablet muestra varias comandas en paralelo');
    await page.getByRole('button', { name: 'Imprimir comanda', exact: true }).first().click();
    await page.waitForFunction(() => window.fixturePrints === 1);
    assert((await page.locator('#kitchen-print-area').textContent()).includes('Licuar todos'));
    assert((await page.locator('#kitchen-print-area').textContent()).includes('SIN Azúcar'));
    for (const width of [1280, 820, 390]) {
      await page.setViewportSize({ width, height: 1000 });
      if (width >= 820) {
        const boxes = await Promise.all([cards.nth(0).boundingBox(), cards.nth(1).boundingBox()]);
        assert(boxes[1].x > boxes[0].x, 'Comandas en paralelo a ' + width);
      }
      assert(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth), 'Sin desbordamiento horizontal a ' + width);
      if (process.env.QA_SCREENSHOTS) {
        await page.screenshot({ path: path.join(process.env.QA_SCREENSHOTS, 'cocina-recetas-' + width + '.png'), fullPage: true });
      }
    }
    assert.deepEqual(errors, []);
    console.log('OK: recetas contraídas, controles independientes, notas y exclusiones visibles, actualización con reordenamiento, impresión completa y distribución 1280/820/390px.');
  } finally {
    await browser.close();
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
