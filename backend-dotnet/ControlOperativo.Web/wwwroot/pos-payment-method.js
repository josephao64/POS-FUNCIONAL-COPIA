// Selección del método al abrir el cobro o recuperar una orden.
(function (root, factory) {
  const resolve = factory();
  if (typeof module === 'object' && module.exports) module.exports = resolve;
  else root.sistemiResolvePosPayment = resolve;
})(typeof globalThis !== 'undefined' ? globalThis : this, function () {
  return function resolvePayment({ origin, lockedPayment }) {
    return {
      method: lockedPayment || (origin === 'PedidosYa' ? 'PedidosYa' : 'Efectivo'),
      automatic: !lockedPayment && origin === 'PedidosYa'
    };
  };
});
