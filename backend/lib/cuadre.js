// Cuadre del turno (cajero): ventas reportadas, compras y gastos/pagos.
// El cajero reporta a ciegas; aquí se guardan los efectos (cuentas por pagar, pagos, salidas
// de caja) y se calculan internamente esperado/diferencias. Solo el administrador los ve.
const { resolverVencimiento } = require('./cuentas');

const FORMAS_PAGO = ['Efectivo', 'Depósito', 'Tarjeta', 'Transferencia', 'Cheque'];
const TIPOS_GASTO = ['Transporte', 'Servicios', 'Insumos', 'Mantenimiento', 'Sueldos y adelantos', 'Pago a proveedor', 'Otro'];
const PAGO_PROVEEDOR = 'Pago a proveedor';
const FECHA_RE = /^\d{4}-\d{2}-\d{2}$/;
const MONEY_RE = /^\d+(?:\.\d{1,2})?$/;
const CANT_RE = /^\d+(?:\.\d{1,3})?$/;
const ARCHIVO_RE = /^\/api\/data\/archivos\/[\w-]+$/; // comprobante subido a /api/data/archivos

const n = (v) => Number(v) || 0;
const round = (v) => Math.round(v * 100) / 100;
const txt = (v, max = 200) => String(v ?? '').trim().slice(0, max);
const money = (v) => (MONEY_RE.test(String(v ?? '').trim()) ? Number(v) : null);

/** Un gasto sale de la caja si se pagó en efectivo. Los pagos a proveedor se cuentan por su fila en `pagos`. */
const gastoEnEfectivo = (g) => (g.formaPago || 'Efectivo') === 'Efectivo' && g.tipo !== PAGO_PROVEEDOR;

/** Valida y normaliza lo que envía el cajero. Devuelve { error } o { ventas, compras, gastos }.
 *  soloMovimientos: compra o gasto guardado durante el turno (no lleva ventas). */
function validarCuadre(b, hoy, { soloMovimientos = false } = {}) {
  const v = b?.ventas || {};
  if (soloMovimientos) return validarMovimientos(b, hoy, null);
  const efectivo = money(v.efectivo);
  if (efectivo === null) return { error: 'Ventas: ingresa las ventas en efectivo (escribe 0 si no hubo)' };
  // Dinero que se deja en caja: fondo para la siguiente apertura (no son ventas ni conteo).
  const dejaEnCaja = money(v.dejaEnCaja);
  if (dejaEnCaja === null) return { error: 'Ingresa el dinero que se deja en caja (0 si no se deja)' };
  // Sin valores asumidos: vacío = no confirmado (0 = confirmado sin movimiento).
  const tarjeta = money(v.tarjeta);
  if (tarjeta === null) return { error: 'Ventas: confirma el monto de tarjeta (escribe 0 si no hubo)' };
  const pedidosYa = money(v.pedidosYa);
  if (pedidosYa === null) return { error: 'Ventas: confirma el monto de PedidosYa (escribe 0 si no hubo)' };
  // Total facturado FEL del turno: obligatorio (0 si no se facturó). Es control, no venta adicional.
  const totalFel = money(v.totalFel);
  if (totalFel === null) return { error: 'Ventas: ingresa el total facturado FEL (escribe 0 si no hubo facturas)' };
  return validarMovimientos(b, hoy, { efectivo, dejaEnCaja, tarjeta, pedidosYa, totalFel });
}

function validarMovimientos(b, hoy, ventas) {

  const compras = [];
  for (const [i, c] of (Array.isArray(b.compras) ? b.compras : []).entries()) {
    const k = `Compra ${i + 1}`;
    if (!['Contado', 'Crédito'].includes(c.tipo)) return { error: `${k}: tipo inválido` };
    if (c.tipo === 'Contado' && !FORMAS_PAGO.includes(c.formaPago)) return { error: `${k}: indica la forma de pago` };
    if (!c.proveedorId && !txt(c.proveedorNombre)) return { error: `${k}: indica el proveedor` };
    const fecha = txt(c.fecha, 10) || hoy;
    if (!FECHA_RE.test(fecha) || fecha > hoy) return { error: `${k}: fecha inválida` };
    const items = [];
    for (const [j, it] of (Array.isArray(c.items) ? c.items : []).entries()) {
      const producto = txt(it.producto);
      const cantidad = CANT_RE.test(String(it.cantidad ?? '').trim()) ? Number(it.cantidad) : null;
      const precio = money(it.precioUnitario);
      if (!producto || !cantidad || precio === null) return { error: `${k}, producto ${j + 1}: completa producto, cantidad y precio` };
      // productoId: producto del catálogo; sin él queda "no catalogado" para que el administrador lo revise.
      items.push({ producto, cantidad, precioUnitario: precio, subtotal: round(cantidad * precio), productoId: it.productoId ? String(it.productoId) : null });
    }
    if (!items.length) return { error: `${k}: agrega al menos un producto` };
    const total = round(items.reduce((s, it) => s + it.subtotal, 0));
    if (total <= 0) return { error: `${k}: el total debe ser mayor a 0` };
    compras.push({ proveedorId: c.proveedorId || null, proveedorNombre: txt(c.proveedorNombre), documento: txt(c.documento, 60),
      fecha, tipo: c.tipo, formaPago: c.tipo === 'Contado' ? c.formaPago : null, observaciones: txt(c.observaciones, 500), items, total,
      archivoUrl: ARCHIVO_RE.test(String(c.archivoUrl || '')) ? c.archivoUrl : '' });
  }

  const gastos = [];
  for (const [i, g] of (Array.isArray(b.gastos) ? b.gastos : []).entries()) {
    const k = `Gasto/pago ${i + 1}`;
    if (!txt(g.tipo, 120)) return { error: `${k}: indica el tipo` };
    if (!FORMAS_PAGO.includes(g.formaPago)) return { error: `${k}: indica la forma de pago` };
    const registradoAt = !Number.isNaN(Date.parse(g.registradoAt)) ? new Date(g.registradoAt).toISOString() : new Date().toISOString();
    const base = { tipo: txt(g.tipo, 120), tipoId: g.tipoId ? String(g.tipoId) : null, beneficiarioId: g.beneficiarioId ? String(g.beneficiarioId) : null, formaPago: g.formaPago, descripcion: txt(g.descripcion, 300), referencia: txt(g.referencia, 60),
      observacion: txt(g.observacion, 500), registradoAt, fileUrl: txt(g.fileUrl, 500), fileName: txt(g.fileName, 200), fileMime: txt(g.fileMime, 80) };
    if (g.tipo === PAGO_PROVEEDOR) {
      if (!g.proveedorId) return { error: `${k}: selecciona el proveedor` };
      const aplicaciones = [];
      for (const a of Array.isArray(g.aplicaciones) ? g.aplicaciones : []) {
        const monto = money(a.monto);
        if (!a.cuentaId || monto === null) return { error: `${k}: monto inválido en una factura` };
        if (monto > 0) aplicaciones.push({ cuentaId: String(a.cuentaId), monto });
      }
      if (!aplicaciones.length) return { error: `${k}: indica cuánto se paga de al menos una factura` };
      const monto = round(aplicaciones.reduce((s, a) => s + a.monto, 0));
      gastos.push({ ...base, beneficiario: txt(g.beneficiario), proveedorId: String(g.proveedorId), aplicaciones, cantidad: monto });
    } else {
      const monto = money(g.monto);
      if (!monto) return { error: `${k}: el monto debe ser mayor a 0` };
      if (!txt(g.beneficiario)) return { error: `${k}: indica el beneficiario` };
      gastos.push({ ...base, beneficiario: txt(g.beneficiario), cantidad: monto });
    }
  }
  return { ventas, compras, gastos };
}

/** Cálculo interno del cuadre (solo administración lo ve). `sistema` = datos del POS capturados por el admin. */
// Los depósitos no participan: son de la sucursal, no de la caja del turno.
// `comisiones`: % que cobran el procesador de tarjetas y PedidosYa; el neto es lo que deberían depositar.
function calcularTotales({ inicial, ventas, sistema, gastos, pagosEfectivo, comprasContado, comprasCredito, comisiones = {} }) {
  // Tres formatos de cierre:
  //  - fondo (actual): ventas.efectivo = ventas en efectivo; ventas.dejaEnCaja = fondo para la siguiente apertura. Sin conteo.
  //  - conteo: ventas.efectivo = ventas en efectivo; ventas.efectivoContado = conteo al cierre.
  //  - anterior: ventas.efectivo era el conteo de caja.
  const dato = (x) => x !== undefined && x !== '' && x !== null;
  const conFondo = dato(ventas.dejaEnCaja);
  const conConteo = !conFondo && dato(ventas.efectivoContado);
  const contado = conFondo ? null : n(conConteo ? ventas.efectivoContado : ventas.efectivo);
  const ventasEfectivoReportadas = conFondo || conConteo ? n(ventas.efectivo) : null;
  const gastosEfectivo = round(gastos.filter(gastoEnEfectivo).reduce((s, g) => s + n(g.cantidad), 0));
  const salidas = round(gastosEfectivo + n(pagosEfectivo));
  const conSistema = sistema && sistema.efectivo !== '' && sistema.efectivo != null;
  // Esperado = inicial + ventas en efectivo − compras/gastos/pagos en efectivo (puede quedar negativo si las salidas superan las ventas).
  // Ventas en efectivo: las del sistema si ya se registraron; si no, las que reportó el cajero.
  const ventasEfectivoBase = conSistema ? n(sistema.efectivo) : ventasEfectivoReportadas;
  const esperado = ventasEfectivoBase === null ? null : round(n(inicial) + ventasEfectivoBase - salidas);
  const diferenciaVentasEfectivo = conSistema && ventasEfectivoReportadas !== null ? round(ventasEfectivoReportadas - n(sistema.efectivo)) : null;
  // Sin conteo (fondo), la diferencia es la de ventas en efectivo: cajero vs sistema (pendiente hasta registrar el sistema).
  const diferencia = conFondo ? diferenciaVentasEfectivo : esperado === null ? null : round(contado - esperado);
  // Efectivo a liquidar (fondo): lo esperado en caja menos lo que se deja para la siguiente apertura.
  const dejaEnCaja = conFondo ? n(ventas.dejaEnCaja) : null;
  const efectivoLiquidar = conFondo && esperado !== null ? Math.max(0, round(esperado - dejaEnCaja)) : null;
  // Base de la comisión: dato del sistema si ya se registró; si no, lo reportado por el cajero.
  const neto = (bruto, pct) => { const com = round(n(bruto) * n(pct) / 100); return { comision: com, neto: round(n(bruto) - com) }; };
  const tj = neto(conSistema ? sistema.tarjeta : ventas.tarjeta, comisiones.tarjeta);
  const py = neto(conSistema ? sistema.pedidosYa : ventas.pedidosYa, comisiones.pedidosYa);
  // FEL: se compara contra las ventas por medio de pago (sistema si ya existe; si no, lo reportado). No se suma.
  const reportadas = round((ventasEfectivoReportadas ?? contado) + n(ventas.tarjeta) + n(ventas.pedidosYa));
  const totalFel = ventas.totalFel === '' || ventas.totalFel == null ? null : n(ventas.totalFel);
  const baseFel = conSistema ? round(n(sistema.efectivo) + n(sistema.tarjeta) + n(sistema.pedidosYa)) : reportadas;
  return {
    efectivoInicial: n(inicial), efectivoContado: contado, ventasEfectivoReportadas, tarjetaReportada: n(ventas.tarjeta), pedidosYaReportado: n(ventas.pedidosYa),
    ventasEfectivoBase, esperadoSobreSistema: !!conSistema, diferenciaVentasEfectivo,
    modoFondo: conFondo, dejaEnCaja, efectivoLiquidar,
    ventasReportadas: reportadas,
    ventasEfectivo: conSistema ? n(sistema.efectivo) : null, ventasTarjeta: conSistema ? n(sistema.tarjeta) : null,
    ventasPedidosYa: conSistema ? n(sistema.pedidosYa) : null,
    ventasTotales: conSistema ? round(n(sistema.efectivo) + n(sistema.tarjeta) + n(sistema.pedidosYa)) : null,
    totalGastos: round(gastos.reduce((s, g) => s + n(g.cantidad), 0)), gastosEfectivo, pagosEfectivo: round(n(pagosEfectivo)),
    comprasContado: round(n(comprasContado)), comprasCredito: round(n(comprasCredito)),
    salidasEfectivo: salidas,
    efectivoEsperado: esperado, diferenciaCaja: diferencia,
    faltanteEfectivo: diferencia === null ? null : Math.max(0, -diferencia),
    sobranteEfectivo: diferencia === null ? null : Math.max(0, diferencia),
    diferenciaTarjeta: conSistema ? round(n(ventas.tarjeta) - n(sistema.tarjeta)) : null,
    diferenciaPedidosYa: conSistema ? round(n(ventas.pedidosYa) - n(sistema.pedidosYa)) : null,
    comisionTarjetaPct: n(comisiones.tarjeta), comisionTarjeta: tj.comision, netoTarjeta: tj.neto,
    comisionPedidosYaPct: n(comisiones.pedidosYa), comisionPedidosYa: py.comision, netoPedidosYa: py.neto,
    netoSobreSistema: !!conSistema,
    totalFel, diferenciaFel: totalFel === null ? null : round(baseFel - totalFel), felSobreSistema: !!conSistema,
  };
}

/* ============================ Efectos en BD (dentro de una transacción) ============================ */

const actor = (perfil) => ({ uid: perfil.uid, username: perfil.username });

/** Guarda compras y pagos a proveedor del cuadre. Devuelve los gastos con saldo anterior/nuevo por factura. */
async function aplicarEfectos(c, { cierreId, apertura: a, perfil, compras, gastos }) {
  const insertPago = (cuentaId, item, total, formaPago) => c.query(
    `INSERT INTO pagos(fecha,sucursal_id,apertura_id,turno_id,usuario_uid,cuenta_por_pagar_id,items,total_utilizado,forma_pago,origen_cierre_id,created_by)
     VALUES($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11) RETURNING id`,
    [a.fecha, a.sucursal_id, a.id, a.turno_id, perfil.uid, cuentaId, JSON.stringify([item]), total, formaPago, cierreId, actor(perfil)]);

  for (const k of compras) {
    let prov = null;
    if (k.proveedorId) {
      ({ rows: [prov] } = await c.query('SELECT id,nombre,dias_credito,activo FROM proveedores WHERE id=$1', [k.proveedorId]));
      if (!prov || !prov.activo) throw Object.assign(new Error(`Proveedor no encontrado o deshabilitado: ${k.proveedorNombre || k.proveedorId}`), { status: 400 });
    }
    const nombre = prov ? prov.nombre : k.proveedorNombre;
    let pagoId = null, cuentaId = null;
    if (k.tipo === 'Crédito') {
      // Proveedor no catalogado: se registra la deuda con nombre libre y vencimiento pendiente.
      const vencimiento = prov ? resolverVencimiento({ fecha: k.fecha, diasCredito: prov.dias_credito }).vencimiento : null;
      ({ rows: [{ id: cuentaId }] } = await c.query(
        `INSERT INTO cuentas_por_pagar(sucursal_id,proveedor,proveedor_id,tipo,referencia,fecha,vencimiento,vencimiento_manual,total,created_by)
         VALUES($1,$2,$3,'compra_credito',$4,$5,$6,false,$7,$8) RETURNING id`,
        [a.sucursal_id, nombre, prov?.id || null, k.documento, k.fecha, vencimiento, k.total, perfil.uid]));
    } else {
      const item = { categoria: 'Compras', descripcion: `${nombre}${k.documento ? ` · Fact. ${k.documento}` : ''}`, monto: k.total, ref: k.documento, fileUrl: k.archivoUrl || '' };
      ({ rows: [{ id: pagoId }] } = await insertPago(null, item, k.total, k.formaPago));
    }
    const { rows: [{ id: compraId }] } = await c.query(
      `INSERT INTO compras(sucursal_id,apertura_id,cierre_id,proveedor_id,proveedor_nombre,documento,fecha,tipo,forma_pago,observaciones,total,pago_id,cuenta_por_pagar_id,created_by,archivo_url)
       VALUES($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12,$13,$14,$15) RETURNING id`,
      [a.sucursal_id, a.id, cierreId, prov?.id || null, nombre, k.documento, k.fecha, k.tipo, k.formaPago, k.observaciones, k.total, pagoId, cuentaId, perfil.uid, k.archivoUrl || '']);
    for (const it of k.items) {
      const {rows:[item]}=await c.query('INSERT INTO compra_items(compra_id,producto,cantidad,precio_unitario,subtotal,producto_id) VALUES($1,$2,$3,$4,$5,(SELECT id FROM productos WHERE id=$6)) RETURNING id,producto_id',
        [compraId, it.producto, it.cantidad, it.precioUnitario, it.subtotal, it.productoId || null]);
      if(item.producto_id){
        await c.query(`INSERT INTO inventario_existencias(sucursal_id,producto_id,cantidad) VALUES($1,$2,$3)
          ON CONFLICT(sucursal_id,producto_id) DO UPDATE SET cantidad=inventario_existencias.cantidad+EXCLUDED.cantidad,updated_at=now()`,[a.sucursal_id,item.producto_id,it.cantidad]);
        await c.query(`INSERT INTO inventario_movimientos(sucursal_id,producto_id,tipo,cantidad,costo_unitario,referencia,observacion,actor_uid,origen_item_id)
          VALUES($1,$2,'Compra',$3,$4,$5,$6,$7,$8)`,[a.sucursal_id,item.producto_id,it.cantidad,it.precioUnitario,compraId,k.documento||'',perfil.uid,item.id]);
        await c.query('UPDATE compra_items SET inventario_aplicado=true WHERE id=$1',[item.id]);
        await c.query('UPDATE productos SET costo_unitario=$2,updated_at=now() WHERE id=$1',[item.producto_id,it.precioUnitario]);
      }
    }
  }

  const resultado = [];
  for (const g of gastos) {
    if (g.tipoId) {
      const { rows: [tipo] } = await c.query('SELECT nombre FROM tipos_gasto WHERE id=$1 AND activo', [g.tipoId]);
      if (!tipo) throw Object.assign(new Error('Tipo de gasto inválido'), { status: 400 });
    }
    if (g.tipo !== PAGO_PROVEEDOR) {
      if (g.beneficiarioId) {
        const { rows: [beneficiario] } = await c.query('SELECT id FROM beneficiarios_gasto WHERE id=$1 AND activo', [g.beneficiarioId]);
        if (!beneficiario) throw Object.assign(new Error('Beneficiario inválido'), { status: 400 });
      }
      resultado.push(g); continue;
    }
    const { rows: [prov] } = await c.query('SELECT id,nombre FROM proveedores WHERE id=$1', [g.proveedorId]);
    if (!prov) throw Object.assign(new Error('Proveedor no encontrado'), { status: 400 });
    const aplicaciones = [];
    const pagoIds = [];
    for (const ap of g.aplicaciones) {
      const { rows: [cta] } = await c.query('SELECT * FROM cuentas_por_pagar WHERE id=$1 FOR UPDATE', [ap.cuentaId]);
      if (!cta || cta.sucursal_id !== a.sucursal_id || cta.proveedor_id !== prov.id) throw Object.assign(new Error('Factura no válida para este proveedor'), { status: 400 });
      const saldoAnterior = round(n(cta.total) - n(cta.pagado));
      if (ap.monto > saldoAnterior) throw Object.assign(new Error(`El pago a ${prov.nombre} (${cta.referencia || 'sin ref.'}) supera el saldo de ${saldoAnterior.toFixed(2)}`), { status: 400 });
      await c.query('UPDATE cuentas_por_pagar SET pagado=pagado+$2,updated_at=now() WHERE id=$1', [cta.id, ap.monto]);
      const { rows: [{ id: pagoId }] } = await insertPago(cta.id, { categoria: PAGO_PROVEEDOR, descripcion: prov.nombre, monto: ap.monto, ref: cta.referencia, fileUrl: g.fileUrl || '' }, ap.monto, g.formaPago);
      pagoIds.push(pagoId);
      aplicaciones.push({ cuentaId: cta.id, documento: cta.referencia, saldoAnterior, pagoAplicado: ap.monto, saldoNuevo: round(saldoAnterior - ap.monto) });
    }
    resultado.push({ ...g, beneficiario: prov.nombre, aplicaciones, pagoIds });
  }
  return resultado;
}

/** Revierte los efectos de un cuadre (para corregirlo): compras, cuentas por pagar y pagos que generó. */
async function revertirEfectos(c, cierreId) {
  const { rows: compras } = await c.query('SELECT id,cuenta_por_pagar_id FROM compras WHERE cierre_id=$1', [cierreId]);
  const { rows: items } = await c.query(`SELECT i.id,i.producto_id,i.cantidad,k.sucursal_id FROM compra_items i JOIN compras k ON k.id=i.compra_id
    WHERE k.cierre_id=$1 AND i.inventario_aplicado=true AND i.producto_id IS NOT NULL FOR UPDATE OF i`, [cierreId]);
  for (const it of items) {
    const { rowCount } = await c.query('UPDATE inventario_existencias SET cantidad=cantidad-$3,updated_at=now() WHERE sucursal_id=$1 AND producto_id=$2 AND cantidad >= $3', [it.sucursal_id,it.producto_id,it.cantidad]);
    if (!rowCount) throw Object.assign(new Error('No se puede corregir la compra: parte de esa existencia ya se consumió. Ajusta primero la compra o el inventario.'), { status: 409 });
    await c.query(`INSERT INTO inventario_movimientos(sucursal_id,producto_id,tipo,cantidad,referencia,observacion)
      VALUES($1,$2,'Ajuste',-$3,$4,'Reversión por corrección de cierre')`, [it.sucursal_id,it.producto_id,it.cantidad,it.id]);
  }
  await c.query('DELETE FROM compras WHERE cierre_id=$1', [cierreId]);
  const { rows: pagos } = await c.query('SELECT id,cuenta_por_pagar_id,total_utilizado FROM pagos WHERE origen_cierre_id=$1 FOR UPDATE', [cierreId]);
  for (const p of pagos) {
    if (p.cuenta_por_pagar_id) await c.query('UPDATE cuentas_por_pagar SET pagado=pagado-$2,updated_at=now() WHERE id=$1', [p.cuenta_por_pagar_id, p.total_utilizado]);
  }
  await c.query('DELETE FROM pagos WHERE origen_cierre_id=$1', [cierreId]);
  for (const k of compras.filter((x) => x.cuenta_por_pagar_id)) {
    const { rows: [cta] } = await c.query('SELECT pagado,referencia FROM cuentas_por_pagar WHERE id=$1 FOR UPDATE', [k.cuenta_por_pagar_id]);
    if (n(cta?.pagado) > 0) throw Object.assign(new Error(`La compra a crédito ${cta.referencia || ''} ya tiene pagos registrados; corrígela desde Proveedores.`), { status: 409 });
    await c.query('DELETE FROM cuentas_por_pagar WHERE id=$1', [k.cuenta_por_pagar_id]);
  }
}

/**
 * Comisión que corresponde a un cierre (la decide el backend):
 *  - si el cierre ya tiene comisión histórica (quedó liquidado) → esa;
 *  - si no (pendiente, por revisar, con diferencia, en corrección) → la vigente de su sucursal.
 * `fila` trae las columnas de snapshot del cierre y las de la sucursal (comision_tarjeta, comision_pedidosya).
 */
function comisionAplicable(fila) {
  const historica = fila.comision_tarjeta_pct_aplicada != null;
  return historica
    ? { tarjeta: n(fila.comision_tarjeta_pct_aplicada), pedidosYa: n(fila.comision_pedidosya_pct_aplicada), historica }
    : { tarjeta: n(fila.comision_tarjeta), pedidosYa: n(fila.comision_pedidosya), historica };
}

/** Recalcula comisión y neto de los totales con el % aplicable (al leer; no se depende del valor guardado). */
function conComisiones(totales, cierre, com) {
  const t = totales || {}, sis = cierre.cierre?.[0] || {}, rep = cierre.arqueo?.[0] || {};
  const conSistema = sis.efectivo !== '' && sis.efectivo != null;
  const calc = (bruto, pct) => { const comision = round(n(bruto) * n(pct) / 100); return { comision, neto: round(n(bruto) - comision) }; };
  const tj = calc(conSistema ? sis.tarjeta : rep.tarjeta, com.tarjeta);
  const py = calc(conSistema ? sis.pedidosYa : rep.pedidosYa, com.pedidosYa);
  return { ...t, comisionTarjetaPct: com.tarjeta, comisionTarjeta: tj.comision, netoTarjeta: tj.neto,
    comisionPedidosYaPct: com.pedidosYa, comisionPedidosYa: py.comision, netoPedidosYa: py.neto,
    netoSobreSistema: conSistema, comisionHistorica: !!com.historica };
}

/** Recalcula y guarda los totales internos del cuadre con los datos actuales del turno. */
/** Efectivo del cierre para liquidar y depósitos: con fondo, lo esperado menos lo que se deja; si no, el conteo. */
const efectivoBase = (t) => n(t.modoFondo && t.efectivoLiquidar != null ? t.efectivoLiquidar : (t.efectivoContado ?? t.efectivoLiquidar));

async function recalcular(c, cierreId) {
  const { rows: [r] } = await c.query(`SELECT c.*, a.efectivo_inicial, s.comision_tarjeta, s.comision_pedidosya
    FROM cierres c LEFT JOIN aperturas a ON a.id=c.apertura_id JOIN sucursales s ON s.id=c.sucursal_id WHERE c.id=$1`, [cierreId]);
  const reportado = r.arqueo?.[0] || {};
  const ventas = { efectivo: reportado.efectivoManual, efectivoContado: reportado.efectivoContado, dejaEnCaja: reportado.dejaEnCaja, tarjeta: reportado.tarjeta, pedidosYa: reportado.pedidosYa, totalFel: reportado.totalFel };
  const { rows: [m] } = await c.query(`SELECT
      COALESCE((SELECT SUM(total_utilizado) FROM pagos WHERE apertura_id=$1 AND forma_pago='Efectivo'),0) AS pagos,
      COALESCE((SELECT SUM(total) FROM compras WHERE cierre_id=$2 AND tipo='Contado'),0) AS contado,
      COALESCE((SELECT SUM(total) FROM compras WHERE cierre_id=$2 AND tipo='Crédito'),0) AS credito`, [r.apertura_id, cierreId]);
  const totales = calcularTotales({ inicial: r.efectivo_inicial, ventas, sistema: r.cierre?.[0], gastos: Array.isArray(r.gastos) ? r.gastos : [],
    pagosEfectivo: m.pagos, comprasContado: m.contado, comprasCredito: m.credito, comisiones: comisionAplicable(r) });
  await c.query('UPDATE cierres SET totales=$2,total_general=$3,kpi_depositos_at_save=$4,updated_at=now() WHERE id=$1',
    [cierreId, JSON.stringify(totales), round(efectivoBase(totales) + n(r.faltante_pagado)), efectivoBase(totales)]);
  await c.query('SELECT recompute_sucursal_kpi($1)', [r.sucursal_id]);
  return totales;
}

/**
 * Congela la comisión aplicada cuando el cierre queda liquidado por completo; si deja de
 * estarlo (se anuló un movimiento), vuelve a usar la comisión vigente de su sucursal.
 */
async function sincronizarSnapshotComision(c, cierreId) {
  const { rows: [v] } = await c.query('SELECT estado_liquidacion FROM v_cierres_liquidacion WHERE cierre_id=$1', [cierreId]);
  if (v?.estado_liquidacion === 'Liquidado') {
    await c.query(`UPDATE cierres c SET comision_tarjeta_pct_aplicada=s.comision_tarjeta, comision_pedidosya_pct_aplicada=s.comision_pedidosya,
        comision_aplicada_at=now() FROM sucursales s WHERE c.id=$1 AND s.id=c.sucursal_id AND c.comision_tarjeta_pct_aplicada IS NULL`, [cierreId]);
  } else {
    await c.query('UPDATE cierres SET comision_tarjeta_pct_aplicada=NULL, comision_pedidosya_pct_aplicada=NULL, comision_aplicada_at=NULL WHERE id=$1', [cierreId]);
  }
}

async function registrarEvento(c, cierreId, accion, perfil, detalle = {}) {
  await c.query('INSERT INTO cierre_eventos(cierre_id,accion,actor_uid,actor_nombre,detalle) VALUES($1,$2,$3,$4,$5)',
    [cierreId, accion, perfil.uid, perfil.username || perfil.email || '', JSON.stringify(detalle)]);
}

module.exports = { FORMAS_PAGO, TIPOS_GASTO, PAGO_PROVEEDOR, gastoEnEfectivo, validarCuadre, calcularTotales, efectivoBase,
  aplicarEfectos, revertirEfectos, recalcular, registrarEvento, comisionAplicable, conComisiones, sincronizarSnapshotComision };
