// Prueba visual E2E del diseño de tarjetas con la hoja CSS real del POS .NET.
// Requiere localhost:5001, Google Chrome y Playwright. No inicia sesión ni modifica datos.
const { chromium } = require(process.argv[2] || 'playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');

const baseUrl = process.env.POS_BASE_URL || 'http://localhost:5001';
const artifacts = path.join(os.tmpdir(), 'control-operativo-pos-cards');
const landscape = Buffer.from('<svg xmlns="http://www.w3.org/2000/svg" width="640" height="160"><rect width="640" height="160" fill="#f1f5f9"/><circle cx="320" cy="80" r="62" fill="#2f6f73"/></svg>').toString('base64');
const portrait = Buffer.from('<svg xmlns="http://www.w3.org/2000/svg" width="160" height="640"><rect width="160" height="640" fill="#f1f5f9"/><circle cx="80" cy="320" r="62" fill="#278b38"/></svg>').toString('base64');

const products = [
  { name: 'Horchata de la casa', image: landscape, category: 'Bebidas', stock: 'Disponible: 18 Vaso', price: 'Q 12.00', details: true },
  { name: 'Combo familiar de tacos, guacamole y bebida para compartir', image: portrait, category: 'Combos familiares', stock: 'Disponible: 4 Combo', warning: '⚠ Sin inventario disponible', flag: 'Elige un complemento', price: 'Q 89.00', details: true },
  { name: 'Tacos de pollo', image: landscape, category: 'Tacos · Unidad', stock: 'Disponible en 3 de 3 presentaciones', pill: '3 presentaciones', price: 'Q 15.00 – Q 42.00' },
  { name: 'Burrito especial', image: portrait, category: 'Especialidades · Unidad', stock: 'Disponible en 2 de 2 presentaciones', pill: '2 presentaciones', price: 'Q 28.00' },
  { name: 'Agua pura', image: landscape, category: 'Bebidas · Unidad', stock: 'Disponible: 24 Unidad', price: 'Q 5.00', details: true },
  { name: 'Paquete de desayuno con frijoles, huevos, plátanos, queso y tortillas recién hechas', image: portrait, category: 'Desayunos', stock: 'Disponible: 2 Paquete', warning: '⚠ Sin inventario disponible', price: 'Q 38.00', details: true },
  { name: 'Tacos al pastor', image: landscape, category: 'Tacos · Unidad', stock: 'Disponible en 2 de 2 presentaciones', pill: '2 presentaciones', price: 'Q 18.00 – Q 45.00' },
  { name: 'Pastel de chocolate', image: portrait, category: 'Postres · Porción', stock: 'Disponible: 6 Porción', flag: 'Receta pendiente', price: 'Q 22.00', details: true }
];

function card(product, index) {
  return `<div class="pos-product-tile">
    <button type="button" class="pos-product-card${product.pill ? ' is-grouped' : ''}" aria-label="Agregar ${product.name}">
      <img class="pos-product-media pos-uploaded-photo" alt="${product.name}" src="data:image/svg+xml;base64,${index % 2 ? portrait : landscape}">
      ${product.pill ? `<span class="pos-presentations-pill">${product.pill}</span>` : ''}
      <span class="pos-product-category">${product.category}</span>
      <strong>${product.name}</strong>
      <span class="pos-product-stock">${product.stock}</span>
      ${product.warning ? `<span class="pos-out-of-stock" role="status">${product.warning}</span>` : ''}
      ${product.flag ? `<span class="pos-product-flag">${product.flag}</span>` : ''}
      <span class="pos-product-price">${product.price}</span>
    </button>
    ${product.details ? '<button type="button" class="pos-details-trigger" aria-label="Ver detalles"><span>Detalles</span></button>' : ''}
  </div>`;
}

(async () => {
  fs.mkdirSync(artifacts, { recursive: true });
  const browser = await chromium.launch({ channel: 'chrome', headless: true });
  const page = await browser.newPage({ viewport: { width: 1366, height: 900 } });
  const errors = [];
  page.on('pageerror', error => errors.push(error.message));
  try {
    const response = await page.goto(`${baseUrl}/pos-responsive.css`);
    assert.equal(response.status(), 200, 'La hoja de estilos del POS .NET debe estar disponible');
    await page.setContent(`<!doctype html><html lang="es"><head><meta name="viewport" content="width=device-width,initial-scale=1"><link rel="stylesheet" href="${baseUrl}/theme.css"><link rel="stylesheet" href="${baseUrl}/pos-responsive.css"><style>
      :root{--ink:#1f2933;--ink-muted:#5b6b73;--line:#d9e2e3;--surface:#fff;--surface-soft:#f5f7f7;--brand:#2f6f73;--brand-soft:#e6f0ef;--brand-text:#245d61}
      html,body{margin:0;min-height:100%;font-family:Arial,sans-serif;background:#f5f7f7}
      .pos-workspace{padding:16px}.pos-layout{display:grid;grid-template-columns:180px minmax(0,1fr) 280px;gap:12px}
      .pos-catalog-panel{container-type:inline-size;min-width:0}.pos-products{width:100%}
    </style></head><body><div class="pos-workspace"><section id="pos-main"><div class="pos-layout"><nav aria-label="Categorías"></nav><section class="pos-catalog-panel"><div class="pos-products" id="pos-products">${products.map(card).join('')}</div></section><aside></aside></div></section></div></body></html>`, { waitUntil: 'load' });
    await page.locator('.pos-product-media').last().evaluate(img => img.decode());

    const desktop = await page.evaluate(() => {
      const cards = [...document.querySelectorAll('.pos-product-card')];
      const rects = cards.map(card => card.getBoundingClientRect());
      const images = [...document.querySelectorAll('.pos-product-media')];
      const names = cards.map(card => {
        const name = card.querySelector('strong');
        const style = getComputedStyle(name);
        return { height: name.getBoundingClientRect().height, scroll: name.scrollHeight, client: name.clientHeight,
          lineHeight: parseFloat(style.lineHeight), clamp: style.webkitLineClamp, text: name.innerText };
      });
      const overlays = [...document.querySelectorAll('.pos-presentations-pill,.pos-details-trigger')]
        .map(el => ({ top: el.getBoundingClientRect().top - el.closest('.pos-product-tile').getBoundingClientRect().top }));
      const contentSpacing = [...document.querySelectorAll('.pos-product-category,.pos-product-stock,.pos-out-of-stock,.pos-product-flag')]
        .map(el => parseFloat(getComputedStyle(el).marginTop) || 0);
      const prices = cards.map(card => {
        const price = card.querySelector('.pos-product-price').getBoundingClientRect();
        return { bottom: price.bottom, cardBottom: card.getBoundingClientRect().bottom };
      });
      return {
        widths: images.map(el => el.getBoundingClientRect().width), heights: images.map(el => el.getBoundingClientRect().height),
        fit: images.map(el => getComputedStyle(el).objectFit), ratios: images.map(el => el.naturalWidth / el.naturalHeight),
        cardHeights: rects.map(rect => rect.height), names, overlays, prices, contentSpacing,
        columns: getComputedStyle(document.querySelector('.pos-products')).gridTemplateColumns.split(' ').length,
        overflow: document.documentElement.scrollWidth - innerWidth
      };
    });
    assert.equal(desktop.widths.length, products.length);
    assert.ok(desktop.widths.every(x => Math.abs(x - desktop.widths[0]) < 1), 'Las imágenes deben compartir ancho');
    assert.ok(desktop.heights.every(x => Math.abs(x - desktop.heights[0]) < 1), 'Las imágenes deben compartir altura');
    assert.ok(desktop.heights[0] > 0 && Math.abs(desktop.widths[0] / desktop.heights[0] - 1.5) < .02, 'Las imágenes deben usar proporción 3:2');
    assert.ok(desktop.ratios.some(x => x > 3) && desktop.ratios.some(x => x < .3), 'La prueba incluye fotos originales con proporciones distintas');
    assert.ok(desktop.fit.every(x => x === 'contain'), 'Las fotos deben mostrarse completas y centradas');
    assert.ok(desktop.cardHeights.every(x => Math.abs(x - desktop.cardHeights[0]) < 1), 'Todas las tarjetas deben mantener la misma altura');
    assert.ok(desktop.names.some(x => x.height >= x.lineHeight * 3), 'Los nombres largos deben distribuirse en varias líneas');
    assert.ok(desktop.names.every(x => x.scroll <= x.client + 1 && x.clamp === 'none'), 'Los nombres no deben truncarse ni desbordarse');
    assert.ok(desktop.contentSpacing.every(x => x <= 5), 'Categoría, existencias y alertas deben conservar separaciones compactas');
    assert.ok(desktop.overlays.every(x => Math.abs(x.top - desktop.overlays[0].top) < 1), 'Los indicadores y detalles deben alinearse sobre la imagen');
    const priceOffsets = desktop.prices.map(x => x.cardBottom - x.bottom);
    assert.ok(priceOffsets.every(x => Math.abs(x - priceOffsets[0]) < 1), 'Los precios deben mantener el mismo margen inferior en cada tarjeta');
    assert.ok(desktop.overflow <= 1, 'El catálogo no debe crear desbordamiento horizontal en escritorio');
    await page.screenshot({ path: path.join(artifacts, 'desktop.png'), fullPage: true });

    await page.setViewportSize({ width: 390, height: 844 });
    const mobile = await page.evaluate(() => ({
      width: innerWidth, scroll: document.documentElement.scrollWidth,
      columns: getComputedStyle(document.querySelector('.pos-products')).gridTemplateColumns.split(' ').length,
      cardHeights: [...document.querySelectorAll('.pos-product-card')].map(el => el.getBoundingClientRect().height),
      media: [...document.querySelectorAll('.pos-product-media')].map(el => {
        const rect = el.getBoundingClientRect(); return { width: rect.width, height: rect.height, fit: getComputedStyle(el).objectFit };
      })
    }));
    assert.equal(mobile.columns, 2, 'En móvil deben conservarse dos columnas');
    assert.ok(mobile.scroll <= mobile.width + 1, `Desbordamiento horizontal móvil: ${mobile.scroll}px`);
    assert.ok(mobile.cardHeights.every(x => Math.abs(x - mobile.cardHeights[0]) < 1), 'Las tarjetas móviles deben mantener altura uniforme');
    assert.ok(mobile.media.every(x => Math.abs(x.width / x.height - 1.5) < .02 && x.fit === 'contain'), 'Las imágenes móviles deben conservar la proporción y el encuadre');
    await page.screenshot({ path: path.join(artifacts, 'mobile.png'), fullPage: true });
    assert.deepEqual(errors, []);
    console.log('OK: tarjetas POS .NET, fotos 3:2 sin recorte, nombres completos, altura y acciones alineadas en escritorio y móvil.');
    console.log(`Evidencia: ${artifacts}`);
  } finally {
    await browser.close();
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
