const { nombreTurno } = require('../lib/turnos');
// Liquidación del efectivo de cada cierre: qué pasó con el dinero después del turno.
// Solo administración. Cada movimiento queda ligado a su cierre de origen y, cuando aplica,
// a su transacción real (depósito bancario o pago), sin duplicar gastos.
const router = require('express').Router();
const { pool, withTx } = require('../db/pool');
const { requireAuth, requireAdmin, canAccessSucursal } = require('../middleware/authz');
const { sincronizarSnapshotComision } = require('../lib/cuadre');
const { cuentaValida, registrarMovimiento, anularPorOrigen } = require('../lib/bancos');

router.use(requireAuth, requireAdmin);

const TIPOS = { deposito: 'Depósito bancario', duena: 'Entrega de efectivo', proveedor: 'Pago a proveedor', otro: 'Otro pago autorizado', reserva: 'Reserva para próxima apertura' };
const FORMAS = ['Efectivo', 'Transferencia', 'Cheque', 'Tarjeta'];
const MONEY_RE = /^\d+(?:\.\d{1,2})?$/;
const n = (v) => Number(v) || 0;
const round = (v) => Math.round(v * 100) / 100;
const txt = (v, max = 200) => String(v ?? '').trim().slice(0, max);
const money = (v) => (MONEY_RE.test(String(v ?? '').trim()) ? Number(v) : null);
const iso = (d) => (d ? new Date(d).toISOString() : null);
const fechaTxt = (d) => (d instanceof Date ? d.toISOString().slice(0, 10) : d);
const actor = (p) => ({ uid: p.uid, username: p.username });
const err = (status, message) => Object.assign(new Error(message), { status });

const mapLiq = (l) => ({
  id: l.id, cierreId: l.cierre_id, sucursalId: l.sucursal_id, turnoId: l.turno_id, fechaCierre: fechaTxt(l.fecha_cierre),
  tipo: l.tipo, tipoNombre: TIPOS[l.tipo], monto: n(l.monto), fechaAt: iso(l.fecha_at), banco: l.banco, referencia: l.referencia,
  recibio: l.recibio, beneficiario: l.beneficiario, tipoPago: l.tipo_pago, descripcion: l.descripcion, formaPago: l.forma_pago,
  proveedorId: l.proveedor_id, archivoUrl: l.archivo_url, observacion: l.observacion, detalle: l.detalle, estado: l.estado,
  registradoPor: l.created_by?.username || '', registradoAt: iso(l.created_at),
  anuladoPor: l.anulado_por?.username || null, anuladoAt: iso(l.anulado_at), anuladoMotivo: l.anulado_motivo,
});
const mapEstado = (v) => ({ cierreId: v.cierre_id, sucursalId: v.sucursal_id, fecha: fechaTxt(v.fecha), turnoId: v.turno_id,
  cajero: v.username, cierreAt: iso(v.cierre_at), efectivo: n(v.efectivo), aplicado: n(v.aplicado), pendiente: round(n(v.pendiente)),
  estado: v.estado_liquidacion });

/** Texto corto del destino para listados y reportes. */
function detalleTexto(l) {
  switch (l.tipo) {
    case 'deposito': return [l.banco, l.referencia && `Boleta ${l.referencia}`].filter(Boolean).join(' · ') || 'Depósito';
    case 'duena': return `Recibió: ${l.recibio || 'persona autorizada'}`;
    case 'proveedor': return [l.beneficiario, ...(l.detalle?.facturas || []).map((f) => `Fact. ${f.documento || 's/ref'}`)].filter(Boolean).join(' · ');
    case 'otro': return [l.beneficiario, l.tipo_pago, l.descripcion].filter(Boolean).join(' · ');
    default: return 'Próxima apertura';
  }
}

// Estados de liquidación por periodo (para el listado de cierres). sucursalId puede ser 'all'.
router.get('/estados', async (req, res, next) => {
  try {
    const { desde, hasta } = req.query;
    const suc = String(req.query.sucursalId || '');
    if (!/^\d{4}-\d{2}-\d{2}$/.test(String(desde || '')) || !/^\d{4}-\d{2}-\d{2}$/.test(String(hasta || ''))) return res.status(400).json({ ok: false, message: 'Periodo inválido' });
    if (!suc || (suc !== 'all' && !canAccessSucursal(req.perfil, suc))) return res.status(403).json({ ok: false, message: 'Sucursal no autorizada' });
    const { rows } = await pool.query(`SELECT * FROM v_cierres_liquidacion WHERE fecha BETWEEN $1 AND $2 ${suc === 'all' ? '' : 'AND sucursal_id=$3'}`,
      suc === 'all' ? [desde, hasta] : [desde, hasta, suc]);
    res.json({ ok: true, data: rows.map(mapEstado) });
  } catch (e) { next(e); }
});

// Liquidación de un cierre: estado y movimientos.
router.get('/cierre/:id', async (req, res, next) => {
  try {
    const { rows: [v] } = await pool.query('SELECT * FROM v_cierres_liquidacion WHERE cierre_id=$1', [req.params.id]);
    if (!v) return res.status(404).json({ ok: false, message: 'Cierre no encontrado' });
    if (!canAccessSucursal(req.perfil, v.sucursal_id)) return res.status(403).json({ ok: false, message: 'Sucursal no autorizada' });
    const { rows } = await pool.query('SELECT * FROM liquidaciones WHERE cierre_id=$1 ORDER BY fecha_at, created_at', [req.params.id]);
    res.json({ ok: true, data: { resumen: mapEstado(v), movimientos: rows.map((l) => ({ ...mapLiq(l), detalleTexto: detalleTexto(l) })),
      instrucciones: await listarInstrucciones(pool, req.params.id) } });
  } catch (e) { next(e); }
});

/**
 * Registra el destino de (parte de) el efectivo de un cierre dentro de una transacción: la liquidación y sus efectos
 * reales (depósito + entrada bancaria, pago a proveedor, otro pago). Lo usan el registro manual y la confirmación
 * de una instrucción. Devuelve { id } de la liquidación.
 */
async function registrarDestino(c, cierreId, b, perfil) {
  const req = { perfil };
  if (!TIPOS[b.tipo]) throw err(400, 'Destino inválido');
  const fechaAt = Date.parse(b.fechaAt) ? new Date(b.fechaAt) : new Date();
  if (fechaAt > new Date(Date.now() + 5 * 60 * 1000)) throw err(400, 'La fecha del movimiento no puede ser futura');
  // Bloquea el cierre para que dos registros simultáneos no excedan el efectivo disponible.
  const { rows: [ci] } = await c.query('SELECT id,sucursal_id,turno_id,fecha,cierre_at FROM cierres WHERE id=$1 FOR UPDATE', [cierreId]);
  if (!ci) throw err(404, 'Cierre no encontrado');
  if (!canAccessSucursal(req.perfil, ci.sucursal_id)) throw err(403, 'Sucursal no autorizada');
  if (ci.cierre_at && fechaAt < new Date(new Date(ci.cierre_at).getTime() - 60 * 1000)) throw err(400, 'El movimiento no puede ser anterior al cierre');
  const { rows: [v] } = await c.query('SELECT * FROM v_cierres_liquidacion WHERE cierre_id=$1', [ci.id]);
  const pendiente = round(n(v.pendiente));
  const fechaMov = fechaAt.toLocaleDateString('en-CA', { timeZone: 'America/Guatemala' });

  let monto, extra = {}, detalle = {};
  if (b.tipo === 'proveedor') {
    if (!b.proveedorId) throw err(400, 'Selecciona el proveedor');
    const apl = (Array.isArray(b.aplicaciones) ? b.aplicaciones : []).map((a) => ({ cuentaId: String(a.cuentaId || ''), monto: money(a.monto) }));
    if (apl.some((a) => !a.cuentaId || a.monto === null)) throw err(400, 'Monto inválido en una factura');
    const aplicar = apl.filter((a) => a.monto > 0);
    if (!aplicar.length) throw err(400, 'Indica cuánto se paga de al menos una factura');
    monto = round(aplicar.reduce((s, a) => s + a.monto, 0));
    if (!FORMAS.includes(b.formaPago)) throw err(400, 'Indica la forma de pago');
    const { rows: [prov] } = await c.query('SELECT id,nombre FROM proveedores WHERE id=$1', [b.proveedorId]);
    if (!prov) throw err(400, 'Proveedor no encontrado');
    extra = { proveedorId: prov.id, beneficiario: prov.nombre, aplicaciones: aplicar };
  } else {
    monto = money(b.monto);
    if (!monto) throw err(400, 'El monto debe ser mayor a 0');
    if (b.tipo === 'otro' && !txt(b.beneficiario)) throw err(400, 'Indica el beneficiario');
    if (b.tipo === 'duena' && !txt(b.recibio)) throw err(400, 'Indica el nombre de la persona que recibió');
  }
  if (monto > pendiente + 0.001) throw err(400, 'El monto supera el efectivo pendiente de liquidar.');
  // Depósito bancario: a una cuenta registrada en Bancos (genera la entrada bancaria).
  let cuentaDep = null;
  if (b.tipo === 'deposito') {
    if (!b.cuentaBancariaId) throw err(400, 'Selecciona la cuenta bancaria (regístrala en Bancos si no existe)');
    cuentaDep = await cuentaValida(c, String(b.cuentaBancariaId), ci.sucursal_id);
    b.banco = `${cuentaDep.banco} ${cuentaDep.numero}`;
  }

  const { rows: [liq] } = await c.query(`INSERT INTO liquidaciones(cierre_id,sucursal_id,turno_id,fecha_cierre,tipo,monto,fecha_at,banco,referencia,recibio,
      beneficiario,tipo_pago,descripcion,forma_pago,proveedor_id,archivo_url,observacion,created_by)
    VALUES($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12,$13,$14,$15,$16,$17,$18) RETURNING *`,
    [ci.id, ci.sucursal_id, ci.turno_id, ci.fecha, b.tipo, monto, fechaAt, txt(b.banco, 80), txt(b.referencia, 80), txt(b.recibio, 120),
     extra.beneficiario || txt(b.beneficiario), txt(b.tipoPago, 60), txt(b.descripcion, 300),
     b.tipo === 'proveedor' || b.tipo === 'otro' ? (FORMAS.includes(b.formaPago) ? b.formaPago : 'Efectivo') : null,
     extra.proveedorId || null, /^\/api\/data\/archivos\/[\w-]+$/.test(String(b.archivoUrl || '')) ? b.archivoUrl : '',
     txt(b.observacion, 500), actor(req.perfil)]);

  // Efectos reales, ligados a la liquidación (una sola transacción, sin gastos duplicados).
  if (b.tipo === 'deposito') {
    await c.query('UPDATE liquidaciones SET cuenta_bancaria_id=$2 WHERE id=$1', [liq.id, cuentaDep.id]);
    await c.query(`INSERT INTO depositos(sucursal_id,apertura_id,fecha_at,monto,usuario_uid,username,referencia,observacion,liquidacion_id,cuenta_bancaria_id)
      VALUES($1,NULL,$2,$3,$4,$5,$6,$7,$8,$9)`, [ci.sucursal_id, fechaAt, monto, req.perfil.uid, req.perfil.username || '',
      [liq.banco, liq.referencia].filter(Boolean).join(' · '), liq.observacion || 'Liquidación de cierre', liq.id, cuentaDep.id]);
    // Entrada bancaria ligada a la liquidación (el depósito del módulo Depósitos no genera otra).
    await registrarMovimiento(c, { cuentaId: cuentaDep.id, fecha: fechaMov, tipo: 'deposito_cierre', monto, referencia: liq.referencia,
      descripcion: `Depósito del cierre ${fechaTxt(ci.fecha)} ${nombreTurno(ci.turno_id).toLowerCase()}${liq.observacion ? ` · ${liq.observacion}` : ''}`,
      sucursalId: ci.sucursal_id, origen: 'liquidacion', origenId: liq.id, actor: actor(req.perfil) });
  } else if (b.tipo === 'proveedor') {
    const facturas = [];
    for (const a of extra.aplicaciones) {
      const { rows: [cta] } = await c.query('SELECT * FROM cuentas_por_pagar WHERE id=$1 FOR UPDATE', [a.cuentaId]);
      if (!cta || cta.sucursal_id !== ci.sucursal_id || cta.proveedor_id !== extra.proveedorId) throw err(400, 'Factura no válida para este proveedor');
      const saldoAnterior = round(n(cta.total) - n(cta.pagado));
      if (a.monto > saldoAnterior + 0.001) throw err(400, `El pago de la factura ${cta.referencia || ''} supera su saldo (${saldoAnterior.toFixed(2)})`);
      await c.query('UPDATE cuentas_por_pagar SET pagado=pagado+$2,updated_at=now() WHERE id=$1', [cta.id, a.monto]);
      await c.query(`INSERT INTO pagos(fecha,sucursal_id,cuenta_por_pagar_id,items,total_utilizado,forma_pago,liquidacion_id,usuario_uid,created_by)
        VALUES($1,$2,$3,$4,$5,$6,$7,$8,$9)`, [fechaMov, ci.sucursal_id, cta.id,
        JSON.stringify([{ categoria: 'Pago a proveedor', descripcion: extra.beneficiario, monto: a.monto, ref: cta.referencia }]),
        a.monto, liq.forma_pago, liq.id, req.perfil.uid, actor(req.perfil)]);
      facturas.push({ cuentaId: cta.id, documento: cta.referencia, saldoAnterior, pagoAplicado: a.monto, saldoNuevo: round(saldoAnterior - a.monto) });
    }
    detalle = { facturas };
  } else if (b.tipo === 'otro') {
    await c.query(`INSERT INTO pagos(fecha,sucursal_id,items,total_utilizado,forma_pago,liquidacion_id,usuario_uid,created_by)
      VALUES($1,$2,$3,$4,$5,$6,$7,$8)`, [fechaMov, ci.sucursal_id,
      JSON.stringify([{ categoria: liq.tipo_pago || 'Otro pago autorizado', descripcion: [liq.beneficiario, liq.descripcion].filter(Boolean).join(' · '), monto, ref: liq.referencia }]),
      monto, liq.forma_pago, liq.id, req.perfil.uid, actor(req.perfil)]);
  }
  if (Object.keys(detalle).length) await c.query('UPDATE liquidaciones SET detalle=$2 WHERE id=$1', [liq.id, JSON.stringify(detalle)]);
  await sincronizarSnapshotComision(c, ci.id);
  return { id: liq.id };
}

// Registrar el destino de (parte de) el efectivo de un cierre.
router.post('/cierre/:id', async (req, res, next) => {
  try {
    const result = await withTx((c) => registrarDestino(c, req.params.id, req.body || {}, req.perfil));
    res.status(201).json({ ok: true, data: result });
  } catch (e) {
    if (e.status) return res.status(e.status).json({ ok: false, message: e.message });
    next(e);
  }
});

// Anular un movimiento registrado por error: revierte su depósito/pago y la cuenta por pagar. No se borra.
router.post('/:id/anular', async (req, res, next) => {
  try {
    const motivo = txt(req.body?.motivo, 300);
    if (!motivo) return res.status(400).json({ ok: false, message: 'Indica el motivo' });
    await withTx(async (c) => {
      const { rows: [l] } = await c.query('SELECT * FROM liquidaciones WHERE id=$1 FOR UPDATE', [req.params.id]);
      if (!l) throw err(404, 'Movimiento no encontrado');
      if (!canAccessSucursal(req.perfil, l.sucursal_id)) throw err(403, 'Sucursal no autorizada');
      if (l.estado === 'Anulado') throw err(409, 'El movimiento ya está anulado');
      const { rows: pagos } = await c.query('SELECT id,cuenta_por_pagar_id,total_utilizado FROM pagos WHERE liquidacion_id=$1 FOR UPDATE', [l.id]);
      for (const p of pagos) {
        if (p.cuenta_por_pagar_id) await c.query('UPDATE cuentas_por_pagar SET pagado=pagado-$2,updated_at=now() WHERE id=$1', [p.cuenta_por_pagar_id, p.total_utilizado]);
      }
      await c.query('DELETE FROM pagos WHERE liquidacion_id=$1', [l.id]);
      await c.query("UPDATE depositos SET estado='Anulado',anulado_por=$2,anulado_at=now(),updated_at=now() WHERE liquidacion_id=$1 AND estado='Registrado'", [l.id, req.perfil.uid]);
      await anularPorOrigen(c, 'liquidacion', l.id, actor(req.perfil), motivo);
      await c.query(`UPDATE instrucciones_liquidacion SET estado='Pendiente',liquidacion_id=NULL,confirmado_por=NULL,confirmado_at=NULL,archivo_url=''
        WHERE liquidacion_id=$1`, [l.id]);
      await c.query("UPDATE liquidaciones SET estado='Anulado',anulado_por=$2,anulado_at=now(),anulado_motivo=$3 WHERE id=$1", [l.id, actor(req.perfil), motivo]);
      await sincronizarSnapshotComision(c, l.cierre_id);
    });
    res.json({ ok: true });
  } catch (e) {
    if (e.status) return res.status(e.status).json({ ok: false, message: e.message });
    next(e);
  }
});

/* ============================ Instrucciones para el encargado ============================ */
// Indicaciones editables de qué hacer con el efectivo del cierre (no mueven dinero).
const TIPOS_INSTRUCCION = { depositar: 'Depositar', proveedor: 'Pagar proveedor', servicio: 'Pagar servicio', propietario: 'Entregar a persona', otro: 'Otro' };
const mapInstr = (i) => ({ id: i.id, tipo: i.tipo, tipoNombre: TIPOS_INSTRUCCION[i.tipo], destino: i.destino, monto: n(i.monto),
  banco: i.banco, cuenta: i.cuenta, referencia: i.referencia, factura: i.factura || '',
  cuentaBancariaId: i.cuenta_bancaria_id, proveedorId: i.proveedor_id, proveedorCuentaId: i.proveedor_cuenta_id, cuentaPorPagarId: i.cuenta_por_pagar_id,
  actualizadoPor: (i.updated_by || i.created_by)?.username || '', actualizadoAt: iso(i.updated_at),
  estado: i.estado || 'Pendiente', liquidacionId: i.liquidacion_id, confirmadoPor: i.confirmado_por?.username || null, confirmadoAt: iso(i.confirmado_at),
  archivoUrl: i.archivo_url || '', noRealizadoMotivo: i.no_realizado_motivo || '', noRealizadoPor: i.no_realizado_por?.username || null, noRealizadoAt: iso(i.no_realizado_at) });

/** Normaliza una línea según su tipo: valida lo que ese tipo necesita y vacía los campos que no usa. */
async function normalizarInstruccion(c, x, sucursalId, linea) {
  const e = (m) => err(400, `Línea ${linea}: ${m}`);
  const base = { ...x, banco: '', cuenta: '', factura: '', cuentaBancariaId: null, proveedorId: null, proveedorCuentaId: null, cuentaPorPagarId: null };
  switch (x.tipo) {
    case 'depositar': {
      if (!x.cuentaBancariaId) throw e('elige la cuenta bancaria');
      const { rows: [cb] } = await c.query(`SELECT b.* FROM cuentas_bancarias b JOIN cuenta_bancaria_sucursales s ON s.cuenta_id=b.id
        WHERE b.id=$1 AND s.sucursal_id=$2`, [x.cuentaBancariaId, sucursalId]);
      if (!cb) throw e('la cuenta bancaria no está registrada para esta sucursal');
      return { ...base, cuentaBancariaId: cb.id, banco: cb.banco, cuenta: cb.numero, destino: cb.titular ? `${cb.titular}` : `Cuenta ${cb.numero}` };
    }
    case 'proveedor': {
      if (!x.proveedorId) throw e('elige el proveedor');
      const { rows: [p] } = await c.query('SELECT id,nombre FROM proveedores WHERE id=$1', [x.proveedorId]);
      if (!p) throw e('proveedor no encontrado');
      const r = { ...base, proveedorId: p.id, destino: p.nombre, factura: x.factura };
      if (x.cuentaPorPagarId) {
        const { rows: [cta] } = await c.query('SELECT id,referencia FROM cuentas_por_pagar WHERE id=$1 AND proveedor_id=$2 AND sucursal_id=$3', [x.cuentaPorPagarId, p.id, sucursalId]);
        if (!cta) throw e('la factura no corresponde a este proveedor');
        Object.assign(r, { cuentaPorPagarId: cta.id, factura: cta.referencia || x.factura });
      }
      if (x.proveedorCuentaId) {
        const { rows: [pc] } = await c.query('SELECT * FROM proveedor_cuentas WHERE id=$1 AND proveedor_id=$2', [x.proveedorCuentaId, p.id]);
        if (!pc) throw e('la cuenta bancaria no es de este proveedor');
        Object.assign(r, { proveedorCuentaId: pc.id, banco: pc.banco, cuenta: pc.numero });
      }
      return r;
    }
    case 'servicio':
      if (!x.destino) throw e('indica el servicio o beneficiario');
      return { ...base, banco: x.cuenta ? x.banco : '', cuenta: x.cuenta };
    default: // propietario (persona) y otro: sin datos bancarios
      if (!x.destino) throw e(x.tipo === 'propietario' ? 'indica el nombre de la persona' : 'indica el destino o descripción');
      return base;
  }
}

/* ---- Confirmación de instrucciones al liquidar ---- */
/** Convierte una instrucción en el destino real que registra registrarDestino. */
function destinoDeInstruccion(i, extra) {
  const base = { monto: n(i.monto).toFixed(2), referencia: extra.referencia || i.referencia || '', archivoUrl: extra.archivoUrl,
    observacion: [`Instrucción: ${TIPOS_INSTRUCCION[i.tipo]} · ${i.destino}`, extra.observacion].filter(Boolean).join(' — ') };
  switch (i.tipo) {
    case 'depositar': return { ...base, tipo: 'deposito', cuentaBancariaId: i.cuenta_bancaria_id };
    case 'propietario': return { ...base, tipo: 'duena', recibio: i.destino };
    case 'proveedor':
      if (i.cuenta_por_pagar_id) return { ...base, tipo: 'proveedor', proveedorId: i.proveedor_id, formaPago: 'Efectivo',
        aplicaciones: [{ cuentaId: i.cuenta_por_pagar_id, monto: n(i.monto).toFixed(2) }] };
      return { ...base, tipo: 'otro', beneficiario: i.destino, tipoPago: 'Pago a proveedor', descripcion: i.factura ? `Factura ${i.factura}` : '', formaPago: 'Efectivo' };
    case 'servicio': return { ...base, tipo: 'otro', beneficiario: i.destino, tipoPago: 'Servicios', formaPago: 'Efectivo' };
    default: return { ...base, tipo: 'otro', beneficiario: i.destino, tipoPago: 'Otro', formaPago: 'Efectivo' };
  }
}

// Marcar realizada: registra el movimiento real (descuenta el pendiente) y completa la instrucción.
router.post('/instrucciones/:id/realizar', async (req, res, next) => {
  try {
    const b = req.body || {};
    const archivoUrl = /^\/api\/data\/archivos\/[\w-]+$/.test(String(b.archivoUrl || '')) ? b.archivoUrl : '';
    const data = await withTx(async (c) => {
      const { rows: [i] } = await c.query('SELECT * FROM instrucciones_liquidacion WHERE id=$1 FOR UPDATE', [req.params.id]);
      if (!i) throw err(404, 'Instrucción no encontrada');
      if (i.estado === 'Realizada') throw err(409, 'La instrucción ya fue confirmada');
      const liq = await registrarDestino(c, i.cierre_id, destinoDeInstruccion(i, { archivoUrl, referencia: txt(b.referencia, 80), observacion: txt(b.observacion, 300) }), req.perfil);
      await c.query(`UPDATE instrucciones_liquidacion SET estado='Realizada',liquidacion_id=$2,confirmado_por=$3,confirmado_at=now(),archivo_url=$4,
        no_realizado_motivo='',no_realizado_por=NULL,no_realizado_at=NULL WHERE id=$1`, [i.id, liq.id, actor(req.perfil), archivoUrl]);
      return { liquidacionId: liq.id };
    });
    res.json({ ok: true, data });
  } catch (e) {
    if (e.status) return res.status(e.status).json({ ok: false, message: e.message });
    next(e);
  }
});

// No realizada: queda pendiente para que el administrador la modifique y la vuelva a enviar.
router.post('/instrucciones/:id/no-realizado', async (req, res, next) => {
  try {
    const motivo = txt(req.body?.motivo, 300);
    if (!motivo) return res.status(400).json({ ok: false, message: 'Indica por qué no se realizó' });
    const { rows: [i] } = await pool.query(`UPDATE instrucciones_liquidacion SET estado='No realizada',no_realizado_motivo=$2,no_realizado_por=$3,no_realizado_at=now()
      WHERE id=$1 AND estado<>'Realizada' RETURNING id`, [req.params.id, motivo, actor(req.perfil)]);
    if (!i) return res.status(409).json({ ok: false, message: 'La instrucción no existe o ya fue realizada' });
    res.json({ ok: true });
  } catch (e) { next(e); }
});

/* ---- Cuentas bancarias reutilizables ---- */
const mapCuenta = (b) => ({ id: b.id, banco: b.banco, numero: b.numero, titular: b.nombre || b.titular, sucursales: b.sucursales || [] });

// Cuentas de la empresa disponibles para una sucursal.
router.get('/cuentas-bancarias', async (req, res, next) => {
  try {
    const suc = String(req.query.sucursalId || '');
    if (!suc || !canAccessSucursal(req.perfil, suc)) return res.status(403).json({ ok: false, message: 'Sucursal no autorizada' });
    const { rows } = await pool.query(`SELECT b.*, (SELECT array_agg(sucursal_id) FROM cuenta_bancaria_sucursales WHERE cuenta_id=b.id) AS sucursales
      FROM cuentas_bancarias b WHERE b.activo AND EXISTS (SELECT 1 FROM cuenta_bancaria_sucursales s WHERE s.cuenta_id=b.id AND s.sucursal_id=$1)
      ORDER BY lower(b.banco), b.numero`, [suc]);
    res.json({ ok: true, data: rows.map(mapCuenta) });
  } catch (e) { next(e); }
});

// Registrar una cuenta (o reutilizar la existente con el mismo banco y número) y asociarla a sucursales.
router.post('/cuentas-bancarias', async (req, res, next) => {
  try {
    const b = req.body || {};
    const banco = txt(b.banco, 80), numero = txt(b.numero, 60), titular = txt(b.titular, 120);
    const sucursales = [...new Set((Array.isArray(b.sucursales) ? b.sucursales : []).map(String))];
    if (!banco || !numero) return res.status(400).json({ ok: false, message: 'Indica el banco y el número de cuenta' });
    if (!sucursales.length) return res.status(400).json({ ok: false, message: 'Asocia la cuenta al menos a una sucursal' });
    if (sucursales.some((s) => !canAccessSucursal(req.perfil, s))) return res.status(403).json({ ok: false, message: 'Sucursal no autorizada' });
    const cuenta = await withTx(async (c) => {
      const { rows: [cb] } = await c.query(`INSERT INTO cuentas_bancarias(banco,numero,titular,created_by) VALUES($1,$2,$3,$4)
        ON CONFLICT (lower(btrim(banco)), btrim(numero)) DO UPDATE SET activo=true, titular=CASE WHEN EXCLUDED.titular<>'' THEN EXCLUDED.titular ELSE cuentas_bancarias.titular END
        RETURNING *`, [banco, numero, titular, actor(req.perfil)]);
      for (const s of sucursales) await c.query('INSERT INTO cuenta_bancaria_sucursales(cuenta_id,sucursal_id) VALUES($1,$2) ON CONFLICT DO NOTHING', [cb.id, s]);
      const { rows: [x] } = await c.query('SELECT array_agg(sucursal_id) AS sucursales FROM cuenta_bancaria_sucursales WHERE cuenta_id=$1', [cb.id]);
      return mapCuenta({ ...cb, sucursales: x.sucursales });
    });
    res.status(201).json({ ok: true, data: cuenta });
  } catch (e) { next(e); }
});

// Cuentas bancarias de un proveedor.
router.get('/proveedores/:id/cuentas', async (req, res, next) => {
  try {
    const { rows } = await pool.query('SELECT * FROM proveedor_cuentas WHERE proveedor_id=$1 AND activo ORDER BY lower(banco), numero', [req.params.id]);
    res.json({ ok: true, data: rows.map(mapCuenta) });
  } catch (e) { next(e); }
});
router.post('/proveedores/:id/cuentas', async (req, res, next) => {
  try {
    const b = req.body || {};
    const banco = txt(b.banco, 80), numero = txt(b.numero, 60), titular = txt(b.titular, 120);
    if (!banco || !numero) return res.status(400).json({ ok: false, message: 'Indica el banco y el número de cuenta' });
    const { rows: [p] } = await pool.query('SELECT id FROM proveedores WHERE id=$1', [req.params.id]);
    if (!p) return res.status(404).json({ ok: false, message: 'Proveedor no encontrado' });
    const { rows: [pc] } = await pool.query(`INSERT INTO proveedor_cuentas(proveedor_id,banco,numero,titular,created_by) VALUES($1,$2,$3,$4,$5)
      ON CONFLICT (proveedor_id, lower(btrim(banco)), btrim(numero)) DO UPDATE SET activo=true RETURNING *`, [p.id, banco, numero, titular, actor(req.perfil)]);
    res.status(201).json({ ok: true, data: mapCuenta(pc) });
  } catch (e) { next(e); }
});
async function listarInstrucciones(db, cierreId) {
  const { rows } = await db.query('SELECT * FROM instrucciones_liquidacion WHERE cierre_id=$1 ORDER BY orden, created_at', [cierreId]);
  return rows.map(mapInstr);
}

// Guarda la lista completa: actualiza las existentes (por id), agrega las nuevas y elimina las que ya no vienen.
router.put('/cierre/:id/instrucciones', async (req, res, next) => {
  try {
    const lista = Array.isArray(req.body?.instrucciones) ? req.body.instrucciones : null;
    if (!lista || lista.length > 50) return res.status(400).json({ ok: false, message: 'Instrucciones inválidas' });
    const recibidos = lista.map((x, i) => ({ id: x.id ? String(x.id) : null, orden: i, tipo: String(x.tipo || ''), destino: txt(x.destino, 160),
      monto: money(x.monto), banco: txt(x.banco, 80), cuenta: txt(x.cuenta, 60), referencia: txt(x.referencia, 300), factura: txt(x.factura, 80),
      cuentaBancariaId: x.cuentaBancariaId ? String(x.cuentaBancariaId) : null, proveedorId: x.proveedorId ? String(x.proveedorId) : null,
      proveedorCuentaId: x.proveedorCuentaId ? String(x.proveedorCuentaId) : null, cuentaPorPagarId: x.cuentaPorPagarId ? String(x.cuentaPorPagarId) : null }));
    for (const [i, x] of recibidos.entries()) {
      if (!TIPOS_INSTRUCCION[x.tipo]) return res.status(400).json({ ok: false, message: `Línea ${i + 1}: tipo inválido` });
      if (!x.monto) return res.status(400).json({ ok: false, message: `Línea ${i + 1}: el monto debe ser mayor a 0` });
    }
    const data = await withTx(async (c) => {
      const { rows: [ci] } = await c.query('SELECT id,sucursal_id FROM cierres WHERE id=$1 FOR UPDATE', [req.params.id]);
      if (!ci) throw err(404, 'Cierre no encontrado');
      if (!canAccessSucursal(req.perfil, ci.sucursal_id)) throw err(403, 'Sucursal no autorizada');
      const { rows: actuales } = await c.query('SELECT id,estado,monto FROM instrucciones_liquidacion WHERE cierre_id=$1', [ci.id]);
      const realizadas = actuales.filter((r) => r.estado === 'Realizada');
      const idsRealizadas = new Set(realizadas.map((r) => r.id));
      const items = [];
      for (const [i, x] of recibidos.entries()) if (!idsRealizadas.has(x.id)) items.push(await normalizarInstruccion(c, x, ci.sucursal_id, i + 1));
      const { rows: [v] } = await c.query('SELECT efectivo FROM v_cierres_liquidacion WHERE cierre_id=$1', [ci.id]);
      const total = round(items.reduce((s, x) => s + x.monto, 0) + realizadas.reduce((s, r) => s + n(r.monto), 0));
      if (total > n(v.efectivo) + 0.001) throw err(400, `El total asignado (${total.toFixed(2)}) supera el efectivo disponible (${n(v.efectivo).toFixed(2)}).`);

      const ids = new Set(actuales.map((r) => r.id));
      const quedan = [...items.filter((x) => x.id && ids.has(x.id)).map((x) => x.id), ...idsRealizadas];
      await c.query('DELETE FROM instrucciones_liquidacion WHERE cierre_id=$1 AND NOT (id = ANY($2))', [ci.id, quedan]);
      for (const x of items) {
        const vals = [x.orden, x.tipo, x.destino, x.monto, x.banco, x.cuenta, x.referencia, actor(req.perfil),
          x.factura, x.cuentaBancariaId, x.proveedorId, x.proveedorCuentaId, x.cuentaPorPagarId];
        const cambio = `(tipo,destino,monto,banco,cuenta,referencia,factura,cuenta_bancaria_id,proveedor_id,proveedor_cuenta_id,cuenta_por_pagar_id)
          IS DISTINCT FROM ($3,$4,$5::numeric,$6,$7,$8,$10,$11,$12,$13,$14)`;
        if (x.id && ids.has(x.id)) {
          // Solo marca como editada la línea que realmente cambió (no cuenta un cambio de orden por eliminar otra).
          await c.query(`UPDATE instrucciones_liquidacion SET orden=$2,
              updated_by=CASE WHEN ${cambio} THEN $9 ELSE updated_by END,
              updated_at=CASE WHEN ${cambio} THEN now() ELSE updated_at END,
              tipo=$3,destino=$4,monto=$5,banco=$6,cuenta=$7,referencia=$8,factura=$10,cuenta_bancaria_id=$11,proveedor_id=$12,
              proveedor_cuenta_id=$13,cuenta_por_pagar_id=$14,
              estado=CASE WHEN estado='No realizada' AND ${cambio} THEN 'Pendiente' ELSE estado END
            WHERE id=$1 AND estado<>'Realizada'`, [x.id, ...vals]);
        } else {
          await c.query(`INSERT INTO instrucciones_liquidacion(cierre_id,orden,tipo,destino,monto,banco,cuenta,referencia,created_by,
              factura,cuenta_bancaria_id,proveedor_id,proveedor_cuenta_id,cuenta_por_pagar_id)
            VALUES($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12,$13,$14)`, [ci.id, ...vals]);
        }
      }
      return listarInstrucciones(c, ci.id);
    });
    res.json({ ok: true, data });
  } catch (e) {
    if (e.status) return res.status(e.status).json({ ok: false, message: e.message });
    next(e);
  }
});

/* ============================ Reporte de Cierres y Liquidación ============================ */
const FECHA_RE = /^\d{4}-\d{2}-\d{2}$/;

router.get('/reporte', async (req, res, next) => {
  try {
    const { desde, hasta } = req.query;
    if (!FECHA_RE.test(String(desde || '')) || !FECHA_RE.test(String(hasta || ''))) return res.status(400).json({ ok: false, message: 'Periodo inválido' });
    const suc = String(req.query.sucursalId || '');
    if (!suc || (suc !== 'all' && !canAccessSucursal(req.perfil, suc))) return res.status(403).json({ ok: false, message: 'Sucursal no autorizada' });
    const params = [desde, hasta];
    const where = ['c.fecha BETWEEN $1 AND $2'];
    if (suc !== 'all') { params.push(suc); where.push(`c.sucursal_id=$${params.length}`); }
    if (req.query.cajero) { params.push(String(req.query.cajero)); where.push(`c.username=$${params.length}`); }
    const { rows: cierres } = await pool.query(`SELECT c.*, s.nombre AS sucursal_nombre, v.efectivo, v.aplicado, v.pendiente, v.estado_liquidacion
      FROM cierres c JOIN sucursales s ON s.id=c.sucursal_id JOIN v_cierres_liquidacion v ON v.cierre_id=c.id
      WHERE ${where.join(' AND ')} ORDER BY c.fecha, s.nombre, c.turno_id`, params);
    const estado = String(req.query.estado || '');
    const lista = estado ? cierres.filter((c) => c.estado_liquidacion === estado) : cierres;
    const ids = lista.map((c) => c.id);
    const { rows: movs } = ids.length
      ? await pool.query("SELECT * FROM liquidaciones WHERE cierre_id = ANY($1) AND estado='Registrado' ORDER BY fecha_at", [ids])
      : { rows: [] };

    const porTipo = { deposito: 0, duena: 0, proveedor: 0, otro: 0, reserva: 0 };
    movs.forEach((l) => { porTipo[l.tipo] += n(l.monto); });
    const detalle = lista.map((c) => {
      const t = c.totales || {}, rep = c.arqueo?.[0] || {}, sis = c.cierre?.[0] || {};
      const conSis = sis.efectivo !== '' && sis.efectivo != null;
      const ventas = {
        // Ventas en efectivo (no el conteo de caja): sistema; si no, lo reportado; cierres anteriores: su conteo.
        efectivo: conSis ? n(sis.efectivo) : n(t.ventasEfectivoReportadas ?? t.efectivoContado ?? rep.efectivoManual),
        tarjeta: conSis ? n(sis.tarjeta) : n(t.tarjetaReportada ?? rep.tarjeta),
        pedidosYa: conSis ? n(sis.pedidosYa) : n(t.pedidosYaReportado ?? rep.pedidosYa),
        fuente: conSis ? 'sistema' : 'reportado',
        // FEL: control (no se suma a las ventas). null si el cierre no lo registró.
        totalFel: rep.totalFel === undefined || rep.totalFel === '' || rep.totalFel === null ? null : n(rep.totalFel),
      };
      return {
        cierreId: c.id, fecha: fechaTxt(c.fecha), sucursal: c.sucursal_nombre, sucursalId: c.sucursal_id, turnoId: c.turno_id,
        cajero: c.username, cierreAt: iso(c.cierre_at), ventas,
        compras: round(n(t.comprasContado) + n(t.comprasCredito)), gastos: n(t.totalGastos ?? (c.gastos || []).reduce((s, g) => s + n(g.cantidad), 0)),
        efectivoEsperado: t.efectivoEsperado ?? null, efectivoReportado: n(c.efectivo), diferencia: t.diferenciaCaja ?? null,
        liquidacion: { efectivo: n(c.efectivo), aplicado: n(c.aplicado), pendiente: round(n(c.pendiente)), estado: c.estado_liquidacion,
          movimientos: movs.filter((l) => l.cierre_id === c.id).map((l) => ({ fechaAt: iso(l.fecha_at), tipo: l.tipo, tipoNombre: TIPOS[l.tipo],
            detalle: detalleTexto(l), monto: n(l.monto), registradoPor: l.created_by?.username || '' })) },
      };
    });
    const suma = (f) => round(detalle.reduce((s, d) => s + n(f(d)), 0));
    const resumen = {
      cierres: detalle.length,
      ventasEfectivo: suma((d) => d.ventas.efectivo), ventasTarjeta: suma((d) => d.ventas.tarjeta), ventasPedidosYa: suma((d) => d.ventas.pedidosYa),
      compras: suma((d) => d.compras), gastos: suma((d) => d.gastos), efectivoGenerado: suma((d) => d.efectivoReportado),
      depositado: round(porTipo.deposito), entregadoDuena: round(porTipo.duena), pagadoProveedores: round(porTipo.proveedor),
      otrosDestinos: round(porTipo.otro), reservado: round(porTipo.reserva), pendienteLiquidar: suma((d) => Math.max(0, d.liquidacion.pendiente)),
      faltantes: suma((d) => (d.diferencia != null && d.diferencia < 0 ? -d.diferencia : 0)),
      sobrantes: suma((d) => (d.diferencia != null && d.diferencia > 0 ? d.diferencia : 0)),
    };
    resumen.ventasTotales = round(resumen.ventasEfectivo + resumen.ventasTarjeta + resumen.ventasPedidosYa);
    const { rows: cajeros } = await pool.query(`SELECT DISTINCT username FROM cierres c WHERE ${where.slice(0, suc !== 'all' ? 2 : 1).join(' AND ')} ORDER BY username`,
      params.slice(0, suc !== 'all' ? 3 : 2));
    res.json({ ok: true, data: { desde, hasta, resumen, cierres: detalle, cajeros: cajeros.map((x) => x.username) } });
  } catch (e) { next(e); }
});

module.exports = { router, TIPOS };
