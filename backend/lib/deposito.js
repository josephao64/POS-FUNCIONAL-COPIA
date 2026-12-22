// Cálculo administrativo de "Dinero para depositar". Función pura (sin BD) para poder probarla.
//
//   Efectivo generado     = efectivo inicial + ventas en efectivo − salidas pagadas en efectivo
//   Efectivo en caja      = efectivo generado − depósitos realizados en el periodo
//   Pendiente de depositar = efectivo en caja − reserva para la próxima apertura (nunca < 0)
//
// El efectivo inicial se toma del primer turno del periodo: los turnos siguientes arrancan
// con el dinero que quedó en caja, que ya está contado (y lo que se retiró está en depósitos).
//
// Salidas en efectivo = gastos del cuadre + filas de `pagos` (compras en efectivo, abonos a
// proveedores y otros egresos). Las compras/créditos a proveedor viven en `cuentas_por_pagar`
// y NO tocan el efectivo: solo el abono (que se registra como fila de `pagos`) lo descuenta.
// Tarjeta y PedidosYa se informan aparte y nunca suman al efectivo físico.
const amount = (v) => Number(v) || 0;
// Gasto que sale de la caja: en efectivo y que no sea pago a proveedor (ese se cuenta por su fila en pagos).
const gastoEnEfectivo = (g) => (g.formaPago || 'Efectivo') === 'Efectivo' && g.tipo !== 'Pago a proveedor';

// Efectivo cobrado en un turno cerrado. Desde que el cajero reporta su conteo, se deriva del
// conteo (dinero real): contado − inicial + salidas, para que al restar las salidas del periodo
// quede exactamente lo contado. Cuadres antiguos: ventas del sistema.
function efectivoCobrado(c) {
  const t = c.totales || {};
  // Cierres con fondo (sin conteo): ventas en efectivo del sistema o, mientras tanto, las reportadas.
  if (t.modoFondo && t.ventasEfectivoBase != null) return amount(t.ventasEfectivoBase);
  if (t.efectivoContado != null && t.salidasEfectivo != null) {
    return amount(t.efectivoContado) - amount(c.efectivo_inicial ?? t.efectivoInicial) + amount(t.salidasEfectivo);
  }
  return amount(c.cierre?.[0]?.efectivo);
}
const round = (v) => Math.round(v * 100) / 100;

function clasificarPago(item) {
  const name = String(item?.categoria || '').toLowerCase();
  if (name.includes('proveedor')) return 'pagosProveedores';
  if (name.includes('compra')) return 'compras';
  return 'otrosEgresos';
}

/**
 * @param {object} p
 * @param {Array}  p.cierres   cuadres cerrados del periodo (con efectivo_inicial de su apertura)
 * @param {Array}  p.pagos     filas de `pagos` del periodo (incluye las del turno activo)
 * @param {object} [p.apertura] turno abierto (si el periodo lo incluye)
 * @param {Array}  p.cuentas   cuentas por pagar de la sucursal
 * @param {Array}  p.depositos depósitos del periodo (los 'Anulado' se ignoran)
 * @param {number} p.reserva   reserva para la próxima apertura
 */
// `comisiones`: % vigente, solo para cuadres antiguos que no guardaron su propio %.
// `entregado`: efectivo entregado a una persona autorizada (Entrega de efectivo) en el periodo (liquidaciones). Sale de la sucursal.
function calcularDeposito({ cierres = [], pagos = [], apertura = null, cuentas = [], depositos = [], reserva = 0, comisiones = {}, entregado = 0 }) {
  const turnos = [
    ...cierres.map((c) => ({ at: c.inicio_at || c.cierre_at, inicial: c.efectivo_inicial ?? c.totales?.efectivoInicial })),
    ...(apertura ? [{ at: apertura.inicio_at, inicial: apertura.efectivo_inicial }] : []),
  ].sort((a, b) => new Date(a.at) - new Date(b.at));
  const inicial = amount(turnos[0]?.inicial);

  const ventas = cierres.reduce((v, c) => {
    const sistema = c.cierre?.[0] || {}, reportado = c.arqueo?.[0] || {};
    // Tarjeta y PedidosYa: dato del sistema si ya se registró; si no, lo reportado por el cajero.
    const usarSistema = sistema.efectivo !== '' && sistema.efectivo != null;
    v.efectivo += efectivoCobrado(c);
    const tj = amount(usarSistema ? sistema.tarjeta : reportado.tarjeta), py = amount(usarSistema ? sistema.pedidosYa : reportado.pedidosYa);
    v.tarjeta += tj;
    v.pedidosYa += py;
    // Neto que deberían depositar el procesador de tarjetas y PedidosYa (bruto − comisión).
    // % del cierre (histórico o vigente de su sucursal, resuelto en la consulta); si no viene, el de la sucursal.
    const pctTj = c.pct_tarjeta != null ? amount(c.pct_tarjeta) : amount(comisiones.tarjeta);
    const pctPy = c.pct_pedidosya != null ? amount(c.pct_pedidosya) : amount(comisiones.pedidosYa);
    v.netoTarjeta += tj - Math.round(tj * pctTj) / 100;
    v.netoPedidosYa += py - Math.round(py * pctPy) / 100;
    return v;
  }, { efectivo: 0, tarjeta: 0, pedidosYa: 0, netoTarjeta: 0, netoPedidosYa: 0 });

  const gastos = cierres.reduce((v, c) => v + (Array.isArray(c.gastos) ? c.gastos : []).filter(gastoEnEfectivo).reduce((x, g) => x + amount(g.cantidad), 0), 0);
  const egresos = pagos.reduce((v, p) => {
    for (const it of p.items || []) v[clasificarPago(it)] += amount(it.monto);
    return v;
  }, { compras: 0, pagosProveedores: 0, otrosEgresos: 0 });
  const salidas = gastos + egresos.compras + egresos.pagosProveedores + egresos.otrosEgresos;

  const disponible = inicial + ventas.efectivo - salidas;
  const depositado = depositos.filter((d) => (d.estado || 'Registrado') === 'Registrado').reduce((v, d) => v + amount(d.monto), 0);
  const enCaja = disponible - depositado - amount(entregado);
  const r = amount(reserva);
  const saldo = enCaja - r;
  // Situación a mostrar al administrador cuando no hay nada que depositar por un saldo negativo.
  const situacion = saldo >= 0 ? null
    : enCaja < 0 ? { tipo: 'depositos_exceden', monto: round(-enCaja) }
    : { tipo: 'reserva_incompleta', monto: round(-saldo) };

  const hoy = new Date(new Date().toDateString());
  const pendientes = cuentas
    .map((c) => ({ ...c, total: amount(c.total), pagado: amount(c.pagado), pendiente: round(amount(c.total) - amount(c.pagado)) }))
    .filter((c) => c.pendiente > 0)
    // `estado` viene de la vista v_cuentas_por_pagar (única regla de vencimiento).
    .map((c) => ({ ...c, vencido: c.estado ? c.estado === 'Vencida' : !!c.vencimiento && new Date(c.vencimiento) < hoy }));
  const proveedores = Object.values(pendientes.reduce((m, c) => {
    const key = c.proveedor.trim().toLowerCase();
    if (!m[key]) m[key] = { proveedor: c.proveedor, pendiente: 0, vencido: 0, documentos: [] };
    m[key].pendiente = round(m[key].pendiente + c.pendiente);
    if (c.vencido) m[key].vencido = round(m[key].vencido + c.pendiente);
    m[key].documentos.push(c);
    return m;
  }, {}));

  return {
    efectivo: {
      inicial: round(inicial), ventas: round(ventas.efectivo), gastos: round(gastos),
      compras: round(egresos.compras), pagosProveedores: round(egresos.pagosProveedores),
      otrosEgresos: round(egresos.otrosEgresos), salidas: round(salidas), disponible: round(disponible),
      depositado: round(depositado), entregadoDuena: round(amount(entregado)), enCaja: round(enCaja),
    },
    ventas: { efectivo: round(ventas.efectivo), tarjeta: round(ventas.tarjeta), pedidosYa: round(ventas.pedidosYa),
      netoTarjeta: round(ventas.netoTarjeta), comisionTarjeta: round(ventas.tarjeta - ventas.netoTarjeta),
      netoPedidosYa: round(ventas.netoPedidosYa), comisionPedidosYa: round(ventas.pedidosYa - ventas.netoPedidosYa) },
    compromisos: {
      total: round(proveedores.reduce((v, g) => v + g.pendiente, 0)),
      vencido: round(proveedores.reduce((v, g) => v + g.vencido, 0)),
      proveedores,
    },
    reserva: round(r),
    disponibleParaDeposito: round(Math.max(0, saldo)),
    situacion,
  };
}

module.exports = { calcularDeposito };
