const test = require('node:test');
const assert = require('node:assert/strict');
const resolve = require('../ControlOperativo.Web/wwwroot/pos-payment-method.js');

test('PedidosYa se selecciona al abrir y al recuperar un cobro pendiente', () => {
  assert.deepEqual(resolve({ origin: 'PedidosYa' }), { method: 'PedidosYa', automatic: true });
  assert.deepEqual(resolve({ origin: 'PedidosYa', lockedPayment: 'Tarjeta' }), { method: 'Tarjeta', automatic: false });
});

test('cada cobro nuevo comienza en efectivo y un reintento conserva su método', () => {
  for (const origin of [null, 'Restaurante']) {
    assert.equal(resolve({ origin }).method, 'Efectivo');
    assert.equal(resolve({ origin, lockedPayment: 'Tarjeta' }).method, 'Tarjeta');
  }
});
