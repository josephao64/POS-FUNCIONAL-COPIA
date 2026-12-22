// Reporte de pagos y salidas de dinero por periodo. Solo administración.
// Junta en una sola lista: pagos (proveedores, compras de contado, pagos del turno, otros pagos de la
// liquidación) y gastos registrados en los cierres. Los pagos a proveedor hechos en el cierre ya viven
// en `pagos`, así que de los gastos del cierre se omiten para no duplicarlos.
const router = require('express').Router();
const { pool } = require('../db/pool');
const { requireAuth, requireAdmin, canAccessSucursal } = require('../middleware/authz');
const { PAGO_PROVEEDOR } = require('../lib/cuadre');

router.use(requireAuth, requireAdmin);

const FECHA_RE = /^\d{4}-\d{2}-\d{2}$/;
const n = (v) => Number(v) || 0;
const iso = (d) => (d ? new Date(d).toISOString() : null);
const fechaTxt = (d) => (d instanceof Date ? d.toISOString().slice(0, 10) : d);
const turnoTxt = (t) => ({ dia: 'Día', noche: 'Noche', dia_completo: 'Día completo' }[t] || '');

/** Clasifica un pago guardado en `pagos` (cada item es un movimiento). */
function desdePago(p, it, k) {
  const base = { id: `${p.id}:${k}`, fecha: fechaTxt(p.fecha), fechaAt: iso(p.created_at), sucursalId: p.sucursal_id, sucursal: p.sucursal_nombre,
    formaPago: p.forma_pago || 'Efectivo', pagadoPor: p.forma_pago === 'Transferencia' || p.forma_pago === 'Cheque' ? 'Cuenta bancaria del negocio' : 'Sucursal', monto: n(it.monto), referencia: it.ref || '', archivoUrl: it.fileUrl || '',
    registradoPor: p.created_by?.username || '', turno: turnoTxt(p.turno_id) };
  if (p.liquidacion_id) {
    const extra = { origen: 'Liquidación de cierre', observacion: p.liq_observacion || '', referencia: p.liq_referencia || base.referencia, archivoUrl: p.liq_archivo || '' };
    if (p.cuenta_por_pagar_id) return { ...base, ...extra, grupo: 'proveedor', tipo: 'Pago a proveedor', beneficiario: p.cxp_proveedor || it.descripcion || '',
      descripcion: `Pago factura ${p.cxp_referencia || it.ref || 's/ref.'}` };
    return { ...base, ...extra, grupo: 'otro', tipo: p.liq_tipo_pago || 'Otro pago autorizado', beneficiario: p.liq_beneficiario || '',
      descripcion: p.liq_descripcion || it.descripcion || '' };
  }
  if (p.cuenta_por_pagar_id) return { ...base, grupo: 'proveedor', tipo: 'Pago a proveedor', beneficiario: p.cxp_proveedor || it.descripcion || '',
    descripcion: `Pago factura ${p.cxp_referencia || it.ref || 's/ref.'}`, referencia: base.referencia || p.cxp_referencia || '',
    origen: p.origen_cierre_id ? 'Cierre de caja' : 'Cuentas por pagar' };
  if (p.origen_cierre_id && it.categoria === 'Compras') {
    const [prov, ...resto] = String(it.descripcion || '').split(' · ');
    return { ...base, grupo: 'proveedor', tipo: 'Compra de contado', beneficiario: prov, descripcion: resto.join(' · ') || 'Compra de contado', origen: 'Cierre de caja' };
  }
  return { ...base, grupo: 'gasto', tipo: it.categoria || 'Gasto', beneficiario: '', descripcion: it.descripcion || '', origen: 'Pagos del turno' };
}

// GET /api/reportes/pagos?desde&hasta&sucursalId (sucursalId puede ser 'all').
router.get('/pagos', async (req, res, next) => {
  try {
    const { desde, hasta } = req.query;
    if (!FECHA_RE.test(String(desde || '')) || !FECHA_RE.test(String(hasta || ''))) return res.status(400).json({ ok: false, message: 'Periodo inválido' });
    const suc = String(req.query.sucursalId || '');
    if (!suc || (suc !== 'all' && !canAccessSucursal(req.perfil, suc))) return res.status(403).json({ ok: false, message: 'Sucursal no autorizada' });
    const params = suc === 'all' ? [desde, hasta] : [desde, hasta, suc];
    const porSuc = (a) => (suc === 'all' ? '' : `AND ${a}.sucursal_id=$3`);

    const { rows: pagos } = await pool.query(`SELECT p.*, s.nombre AS sucursal_nombre, cx.proveedor AS cxp_proveedor, cx.referencia AS cxp_referencia,
        l.beneficiario AS liq_beneficiario, l.tipo_pago AS liq_tipo_pago, l.descripcion AS liq_descripcion, l.referencia AS liq_referencia,
        l.observacion AS liq_observacion, l.archivo_url AS liq_archivo
      FROM pagos p JOIN sucursales s ON s.id=p.sucursal_id
      LEFT JOIN cuentas_por_pagar cx ON cx.id=p.cuenta_por_pagar_id
      LEFT JOIN liquidaciones l ON l.id=p.liquidacion_id
      WHERE p.fecha BETWEEN $1 AND $2 AND p.pago_administrativo_id IS NULL ${porSuc('p')}`, params);
    const { rows: cierres } = await pool.query(`SELECT c.id, c.fecha, c.sucursal_id, c.turno_id, c.username, c.cierre_at, c.created_at, c.gastos, s.nombre AS sucursal_nombre
      FROM cierres c JOIN sucursales s ON s.id=c.sucursal_id
      WHERE c.fecha BETWEEN $1 AND $2 AND jsonb_array_length(c.gastos) > 0 ${porSuc('c')}`, params);

    const { rows: administrativos } = await pool.query(`SELECT p.*,s.nombre AS sucursal_nombre,u.username AS registrado_por,
      cx.referencia AS cxp_referencia FROM pagos_administrativos p JOIN sucursales s ON s.id=p.sucursal_id
      JOIN usuarios u ON u.uid=p.created_by LEFT JOIN cuentas_por_pagar cx ON cx.id=p.cuenta_por_pagar_id
      WHERE p.fecha BETWEEN $1 AND $2 ${porSuc('p')}`, params);
    const movimientos = [];
    administrativos.forEach((p) => movimientos.push({id:`adm:${p.id}`,fecha:fechaTxt(p.fecha),fechaAt:iso(p.created_at),
      sucursalId:p.sucursal_id,sucursal:p.sucursal_nombre,grupo:p.cuenta_por_pagar_id?'proveedor':'gasto',tipo:p.tipo,
      beneficiario:p.beneficiario,descripcion:p.descripcion,formaPago:p.forma_pago,pagadoPor:p.pagado_por,
      monto:n(p.monto),referencia:p.referencia||p.cxp_referencia||'',archivoUrl:p.archivo_url,observacion:p.observacion,
      origen:'Pago administrativo',registradoPor:p.registrado_por,turno:''}));
    pagos.forEach((p) => (Array.isArray(p.items) ? p.items : []).forEach((it, k) => { if (n(it.monto) > 0) movimientos.push(desdePago(p, it, k)); }));
    cierres.forEach((c) => (Array.isArray(c.gastos) ? c.gastos : []).forEach((g, k) => {
      if (g.tipo === PAGO_PROVEEDOR || !(n(g.cantidad) > 0)) return;
      movimientos.push({ id: `${c.id}:g${k}`, fecha: fechaTxt(c.fecha), fechaAt: g.registradoAt || iso(c.cierre_at || c.created_at),
        sucursalId: c.sucursal_id, sucursal: c.sucursal_nombre, grupo: 'gasto', tipo: g.tipo || g.categoria || 'Gasto',
        beneficiario: g.beneficiario || '', descripcion: g.descripcion || '', formaPago: g.formaPago || 'Efectivo',
        pagadoPor: g.formaPago === 'Transferencia' || g.formaPago === 'Cheque' ? 'Cuenta bancaria del negocio' : 'Sucursal', monto: n(g.cantidad),
        referencia: g.referencia || g.ref || '', observacion: g.observacion || '', archivoUrl: g.fileUrl || '',
        origen: 'Cierre de caja', registradoPor: c.username || '', turno: turnoTxt(c.turno_id) });
    }));
    movimientos.sort((a, b) => (a.fechaAt || a.fecha).localeCompare(b.fechaAt || b.fecha));
    res.json({ ok: true, data: { desde, hasta, movimientos } });
  } catch (e) { next(e); }
});

/** Periodo y sucursal comunes: devuelve { desde, hasta, suc } o responde el error. */
function periodoYSucursal(req, res, { conPeriodo = true } = {}) {
  const { desde, hasta } = req.query;
  if (conPeriodo && (!FECHA_RE.test(String(desde || '')) || !FECHA_RE.test(String(hasta || '')))) { res.status(400).json({ ok: false, message: 'Periodo inválido' }); return null; }
  const suc = String(req.query.sucursalId || '');
  if (!suc || (suc !== 'all' && !canAccessSucursal(req.perfil, suc))) { res.status(403).json({ ok: false, message: 'Sucursal no autorizada' }); return null; }
  return { desde, hasta, suc };
}

// Compras por producto: cantidad, total y precio promedio de cada producto comprado en el periodo.
router.get('/compras-productos', async (req, res, next) => {
  try {
    const f = periodoYSucursal(req, res); if (!f) return;
    const params = [f.desde, f.hasta], where = ['k.fecha BETWEEN $1 AND $2'];
    if (f.suc !== 'all') { params.push(f.suc); where.push(`k.sucursal_id=$${params.length}`); }
    if (req.query.proveedor) { params.push(String(req.query.proveedor)); where.push(`k.proveedor_nombre=$${params.length}`); }
    if (req.query.tipo === 'Contado' || req.query.tipo === 'Crédito') { params.push(req.query.tipo); where.push(`k.tipo=$${params.length}`); }
    const { rows } = await pool.query(`SELECT MIN(btrim(i.producto)) AS producto, SUM(i.cantidad) AS cantidad, SUM(i.subtotal) AS total, COUNT(DISTINCT k.id) AS compras,
        MIN(i.precio_unitario) AS precio_min, MAX(i.precio_unitario) AS precio_max, string_agg(DISTINCT k.proveedor_nombre, ', ') AS proveedores
      FROM compras k JOIN compra_items i ON i.compra_id=k.id WHERE ${where.join(' AND ')}
      GROUP BY lower(btrim(i.producto)) ORDER BY SUM(i.subtotal) DESC`, params);
    const { rows: prov } = await pool.query(`SELECT DISTINCT proveedor_nombre FROM compras k WHERE ${where.slice(0, f.suc !== 'all' ? 2 : 1).join(' AND ')} ORDER BY 1`,
      params.slice(0, f.suc !== 'all' ? 3 : 2));
    res.json({ ok: true, data: { filas: rows.map((r) => ({ producto: r.producto, cantidad: n(r.cantidad), total: n(r.total), compras: Number(r.compras),
      promedio: n(r.cantidad) ? Math.round((n(r.total) / n(r.cantidad)) * 100) / 100 : 0, precioMin: n(r.precio_min), precioMax: n(r.precio_max), proveedores: r.proveedores || '' })),
      proveedores: prov.map((p) => p.proveedor_nombre).filter(Boolean) } });
  } catch (e) { next(e); }
});

// Cuentas por pagar: documentos con su saldo y estado (sin periodo: es la situación actual).
router.get('/cuentas-por-pagar', async (req, res, next) => {
  try {
    const f = periodoYSucursal(req, res, { conPeriodo: false }); if (!f) return;
    const { rows } = await pool.query(`SELECT c.*, s.nombre AS sucursal_nombre FROM v_cuentas_por_pagar c JOIN sucursales s ON s.id=c.sucursal_id
      ${f.suc === 'all' ? '' : 'WHERE c.sucursal_id=$1'} ORDER BY (c.saldo>0) DESC, c.vencimiento NULLS LAST, c.fecha`, f.suc === 'all' ? [] : [f.suc]);
    res.json({ ok: true, data: rows.map((c) => ({ id: c.id, proveedor: c.proveedor, documento: c.referencia || '', sucursal: c.sucursal_nombre,
      fecha: fechaTxt(c.fecha), vencimiento: fechaTxt(c.vencimiento), total: n(c.total), pagado: n(c.pagado), saldo: n(c.saldo), estado: c.estado,
      diasParaVencer: c.dias_para_vencer == null ? null : Number(c.dias_para_vencer) })) });
  } catch (e) { next(e); }
});

// Proveedores: comprado y pagado en el periodo, saldo y vencido actuales.
router.get('/proveedores', async (req, res, next) => {
  try {
    const f = periodoYSucursal(req, res); if (!f) return;
    const params = [f.desde, f.hasta, ...(f.suc === 'all' ? [] : [f.suc])];
    const s = (col) => (f.suc === 'all' ? '' : `AND ${col}=$3`);
    const { rows } = await pool.query(`SELECT p.id, p.nombre, p.activo,
        (SELECT COALESCE(SUM(k.total),0) FROM compras k WHERE k.proveedor_id=p.id AND k.fecha BETWEEN $1 AND $2 ${s('k.sucursal_id')}) AS comprado,
        (SELECT COALESCE(SUM(pg.total_utilizado),0) FROM pagos pg JOIN cuentas_por_pagar cx ON cx.id=pg.cuenta_por_pagar_id
           WHERE cx.proveedor_id=p.id AND pg.fecha BETWEEN $1 AND $2 ${s('pg.sucursal_id')}) AS pagado,
        (SELECT COALESCE(SUM(c.saldo),0) FROM v_cuentas_por_pagar c WHERE c.proveedor_id=p.id AND c.saldo>0 ${s('c.sucursal_id')}) AS saldo,
        (SELECT COALESCE(SUM(c.saldo),0) FROM v_cuentas_por_pagar c WHERE c.proveedor_id=p.id AND c.estado='Vencida' ${s('c.sucursal_id')}) AS vencido
      FROM proveedores p ORDER BY lower(p.nombre)`, params);
    res.json({ ok: true, data: rows.map((r) => ({ id: r.id, nombre: r.nombre, activo: r.activo, comprado: n(r.comprado), pagado: n(r.pagado),
      saldo: n(r.saldo), vencido: n(r.vencido) })) });
  } catch (e) { next(e); }
});

module.exports = router;
