const test = require('node:test');
const assert = require('node:assert/strict');
const { calculate, lineAmount } = require('../ControlOperativo.Web/wwwroot/pos-mesa-quote.js');

const item = (id, price, available, eligible, paid = 0) => ({ id, precioUnitario: price,
  disponible: available, cantidadDescontable: eligible, cantidadPagada: paid });
const discount = { porcentaje: 10, subtotalDescontableAcumulado: 0 };

test('cobra cantidades individuales y conserva el descuento de los productos originales', () => {
  const first = calculate([item(1, 12, 3, 3), item(2, 30, 1, 1)], [{ itemId: 1, cantidad: 1 }], discount);
  assert.equal(first.total, 10.8);
  const rest = calculate([item(1, 12, 2, 2, 1), item(2, 30, 1, 1), item(3, 12, 1, 0)], null,
    { ...discount, subtotalDescontableAcumulado: 12 });
  assert.equal(rest.subtotal, 66);
  assert.equal(rest.descuento, 5.4);
  assert.equal(rest.total, 60.6);
});

test('el redondeo acumulado conserva centavos al dividir unidades', () => {
  assert.equal(lineAmount(0.01, 0, 0.5), 0.01);
  assert.equal(lineAmount(0.01, 0.5, 0.5), 0);
  const first = calculate([item(1, 0.05, 1, 1)], null, discount);
  const second = calculate([item(2, 0.05, 1, 1)], null, { ...discount, subtotalDescontableAcumulado: 0.05 });
  assert.equal(first.descuento + second.descuento, 0.01);
});

test('una cortesía previa no cubre productos agregados después', () => {
  const quote = calculate([item(1, 10, 1, 1), item(2, 5, 1, 0)], null, { porcentaje: 100, esCortesia: true });
  assert.equal(quote.total, 5);
  assert.equal(quote.esCortesia, false);
  assert.equal(calculate([item(1, 0.01, 1, 1)], null, { porcentaje: 99.99, esCortesia: false }).esCortesia, false);
});
