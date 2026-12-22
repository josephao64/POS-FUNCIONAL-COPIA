const fs = require('node:fs');
const vm = require('node:vm');
const assert = require('node:assert/strict');
const read = name => fs.readFileSync('backend-dotnet/ControlOperativo.Web/wwwroot/' + name, 'utf8');
const pos = read('pos.js'), mesas = read('pos-mesas.js');
const part = (src, from, to) => {
  const start = src.indexOf(from), end = src.indexOf(to, start);
  assert.ok(start >= 0 && end > start);
  return src.slice(start, end);
};
// Una vista anterior no trae los botones. Tampoco debe fallar si falta el panel.
function checkDraftControls() {
  const nodes = {}, handlers = {};
  const scroll = {
    insertAdjacentHTML(where, html) {
      assert.equal(where, 'beforebegin');
      for (const [, id] of html.matchAll(/id="([^"]+)"/g)) {
        nodes[id] = {addEventListener: (type, fn) => handlers[id + type] = fn, replaceChildren() {}};
      }
    }
  };
  const ctx = vm.createContext({
    document: { querySelector: () => null }, $: id => nodes[id] || null,
    window: {}, context: {aperturaId:'turno'}, cart:[{}], pausedOrders:[],
    Option: function() {}, switchDraft: () => { ctx.paused = true; return true; }, activeDialog:null
  });
  vm.runInContext(part(pos, '  function initDraftControls()', '  function saveDraft()'), ctx);
  ctx.renderDrafts();
  ctx.document.querySelector = () => scroll;
  ctx.initDraftControls();
  ctx.renderDrafts();
  assert.equal(nodes['pos-drafts'].hidden, false);
  handlers['pause-orderclick']();
  assert.equal(ctx.paused, true);
  assert.equal(typeof handlers['paused-orderschange'], 'function');
}
checkDraftControls();
const store = new Map();
let full = false;
function load(aperturaId = 'turno') {
  const nodes = {};
  const ctx = vm.createContext({
    context: { username: 'Ana', aperturaId }, cart: [], appliedDiscount: null, orderNote: '',
    sessionStorage: { getItem: k => store.get(k), setItem(k,v) { if (full) throw Error('quota'); store.set(k,v); } },
    $: k => nodes[k] ||= {value: ''}, window: {__posTableHook:{isActive: () => false}},
    document: {querySelectorAll: () => []}, toast() {}, nitLookupVersion: 0,
    saleInFlight: false, frozenPayload: null, state: {tablesEnabled:true}
  });
  vm.runInContext(
    part(pos, '  const draftKey =', '  const pendingSaleKey =') +
    part(pos, '  function currentDraft()', '  function initDraftControls()') +
    'function renderCart(){ writeDraft(currentDraft()); }' +
    'const bridge = {' + part(pos, '    pausedCount:', '    resetOrderState:') + '};' +
    'globalThis.hook = {' + part(mesas, '    onDirectSaleCompleted:', '    onPendingChanged:') + '};', ctx);
  return ctx;
}
async function run() {
  let posA = load();
  posA.cart = [{productoId:'taco', cantidad:3, insumosExcluidos:['cebolla'], complementoId:'salsa'}];
  posA.orderNote = 'Sin cebolla';
  posA.appliedDiscount = {codigo:'PROMO'};
  posA.$('customer-name').value = 'Luis';
  posA.$('customer-nit').value = '123';
  assert.ok(posA.switchDraft());
  assert.equal(posA.cart.length, 0);
  assert.equal(posA.appliedDiscount, null);
  assert.equal(posA.$('customer-name').value, '');
  posA.cart = [{productoId:'agua',cantidad:1}];
  posA.renderCart();
  assert.equal(load('otro').cart.length, 0);
  posA = load();
  assert.equal(posA.cart[0].productoId, 'agua');
  assert.ok(posA.switchDraft(0));
  assert.equal(posA.cart[0].insumosExcluidos[0], 'cebolla');
  assert.equal(posA.cart[0].complementoId, 'salsa');
  assert.equal(posA.$('customer-nit').value, '123');
  assert.equal(posA.appliedDiscount.codigo, 'PROMO');
  assert.ok(posA.switchDraft(0));
  full = true;
  assert.equal(posA.switchDraft(), false);
  full = false;
  posA.frozenPayload = {};
  assert.equal(posA.switchDraft(0), false);
  posA.frozenPayload = null;
  assert.equal(posA.cart[0].productoId, 'agua');
  const sales = [];
  Object.assign(posA.window.__posTableHook, posA.hook, {isTablesEnabled: () => true, getDirectSaleMode: () => 'ParaLlevar'});
  Object.assign(posA, {
    crypto: require('node:crypto'), AbortSignal, token: 'test', receiptRule: {}, terminal: {},
    isActiveCourtesy: () => false, subtotalTotal: () => 10, activeOrderSubtotal: () => 10,
    persistPendingSale() {}, closeDialog() {}, updateModalChange() {}, refreshContext: async () => {},
    showTicket() {}, fetch: async (url, options) => {
      sales.push(JSON.parse(options.body));
      return {ok:true, json:async () => ({data:{numero:42,items:sales[0].items}})};
    }
  });
  vm.runInContext(part(pos, '  async function submitSale(', "  $('charge-button').addEventListener('click', () => submitSale()"), posA);
  await Promise.all([posA.submitSale(), posA.submitSale()]);
  assert.equal(sales.length, 1);
  assert.equal(sales[0].items.length, 1);
  assert.equal(sales[0].items[0].productoId, 'agua');
  assert.equal(sales[0].cliente, '');
  assert.equal(sales[0].descuentoToken, null);
  assert.equal(posA.hook.resumePending(), true);
  posA.hook.onTicketClosed();
  assert.equal(posA.orderNote, 'Sin cebolla');
  assert.equal(posA.$('customer-name').value, 'Luis');
  assert.equal(posA.cart[0].cantidad, 3);
  assert.equal(load().cart[0].productoId, 'taco');
  assert.equal(posA.hook.resumePending(), false);
  assert.ok(posA.switchDraft());
  posA.cart = [{productoId:'cafe',cantidad:1}];
  assert.ok(posA.switchDraft());
  posA.hook.onOrderCleared();
  assert.equal(posA.cart[0].productoId, 'cafe');
  assert.equal(JSON.parse(store.get('pos-order:Ana:turno')).paused.length, 1);
  console.log('OK: pausa, intercambio, recarga, aislamiento por turno, falta de espacio, cobro pendiente y regreso al cerrar el ticket.');
}
run().catch(error => { console.error(error); process.exitCode = 1; });
