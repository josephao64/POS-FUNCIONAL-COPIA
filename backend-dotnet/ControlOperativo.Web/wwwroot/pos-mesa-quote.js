// Importes de mesa en centavos y cantidades con tres decimales.
(function (root, factory) {
  const pricing = factory();
  if (typeof module === 'object' && module.exports) module.exports = pricing;
  else root.sistemiMesaQuote = pricing;
})(typeof globalThis !== 'undefined' ? globalThis : this, function () {
  const cents = value => Math.round(Number(value) * 100);
  const roundMoney = value => cents(value) / 100;
  const lineAmount = (price, paid, qty) => {
    const priceCents = cents(price), paidMilli = Math.round(Number(paid) * 1000), qtyMilli = Math.round(Number(qty) * 1000);
    const amount = milli => Math.floor((priceCents * milli + 500) / 1000);
    return (amount(paidMilli + qtyMilli) - amount(paidMilli)) / 100;
  };
  const discountCents = (baseCents, percent) => Math.floor((baseCents * Math.round(Number(percent) * 100) + 5000) / 10000);
  function calculate(items, selection, discount) {
    const chosen = selection === null ? null : new Map(selection.map(i => [i.itemId, Number(i.cantidad)]));
    let subtotalCents = 0, eligibleCents = 0;
    const lines = [];
    for (const item of items) {
      const qty = chosen ? (chosen.get(item.id) || 0) : item.disponible;
      if (qty <= 0) continue;
      const paid = Number(item.cantidadPagada || 0);
      const amount = lineAmount(item.precioUnitario, paid, qty);
      eligibleCents += cents(lineAmount(item.precioUnitario, paid, Math.min(qty, Number(item.cantidadDescontable || 0))));
      subtotalCents += cents(amount);
      lines.push({ ...item, cantidad: qty, subtotal: amount });
    }
    const prior = cents(discount?.subtotalDescontableAcumulado || 0), pct = Number(discount?.porcentaje || 0);
    const deducted = discount ? discountCents(prior + eligibleCents, pct) - discountCents(prior, pct) : 0;
    return { subtotal: subtotalCents / 100, descuento: deducted / 100, total: (subtotalCents - deducted) / 100,
      esCortesia: Boolean(discount?.esCortesia && eligibleCents === subtotalCents && subtotalCents === deducted),
      porcentaje: subtotalCents ? Math.round(deducted * 10000 / subtotalCents) / 100 : 0, lines };
  }
  return { calculate, lineAmount, roundMoney };
});
