// Proveedores: ¿a quién le debo y bajo qué condiciones? Solo administración.
// El catálogo es de la empresa; los saldos se calculan por la sucursal activa.
const router = require('express').Router();
const { pool, withTx } = require('../db/pool');
const { resolverVencimiento } = require('../lib/cuentas');
const { requireAuth, requireAdmin, canAccessSucursal } = require('../middleware/authz');

router.use(requireAuth);

const amount = (v) => Number(v) || 0;

/* ---- Consultas operativas permitidas al cajero (para su cuadre) ---- */

// Autocompletar: catálogo activo sin saldos ni condiciones financieras.
router.get('/buscar', async (req, res, next) => {
  try {
    const q = String(req.query.q || '').trim().toLowerCase().slice(0, 60);
    const { rows } = await pool.query(`SELECT id,nombre,nombre_comercial,dias_credito FROM proveedores
      WHERE activo AND ($1='' OR lower(nombre) LIKE '%'||$1||'%' OR lower(nombre_comercial) LIKE '%'||$1||'%')
      ORDER BY lower(nombre) LIMIT 15`, [q]);
    res.json({ ok: true, data: rows.map((p) => ({ id: p.id, nombre: p.nombre, nombreComercial: p.nombre_comercial, diasCredito: Number(p.dias_credito) })) });
  } catch (e) { next(e); }
});

// Facturas pendientes de un proveedor en la sucursal del cajero (para registrar un pago).
router.get('/:id/pendientes', async (req, res, next) => {
  try {
    const suc = ['admin', 'superadmin'].includes(req.perfil.role) ? String(req.query.sucursalId || '') : req.perfil.sucursalId;
    if (!suc || !canAccessSucursal(req.perfil, suc)) return res.status(403).json({ ok: false, message: 'Sucursal no autorizada' });
    const { rows } = await pool.query(`SELECT id,referencia,fecha,vencimiento,saldo FROM v_cuentas_por_pagar
      WHERE proveedor_id=$1 AND sucursal_id=$2 AND saldo>0 ORDER BY vencimiento NULLS LAST, fecha`, [req.params.id, suc]);
    res.json({ ok: true, data: rows.map((d) => ({ id: d.id, documento: d.referencia, fecha: fechaTxt(d.fecha),
      vencimiento: fechaTxt(d.vencimiento), saldo: amount(d.saldo) })) });
  } catch (e) { next(e); }
});

/* ---- Administración (solo admin) ---- */
router.use(requireAdmin);
const fechaTxt = (d) => (d instanceof Date ? d.toISOString().slice(0, 10) : d || null);
const texto = (v, max = 200) => String(v ?? '').trim().slice(0, max);
const sucursalDe = (req, res) => {
  const id = String(req.query.sucursalId || '');
  if (!id || !canAccessSucursal(req.perfil, id)) { res.status(403).json({ ok: false, message: 'Sucursal no autorizada' }); return null; }
  return id;
};

const mapProveedor = (p) => ({
  id: p.id, nombre: p.nombre, nombreComercial: p.nombre_comercial, nit: p.nit, telefono: p.telefono,
  contacto: p.contacto, direccion: p.direccion, observaciones: p.observaciones,
  diasCredito: Number(p.dias_credito), activo: p.activo,
});

function datosProveedor(b) {
  const nombre = texto(b.nombre);
  const dias = Number(b.diasCredito);
  if (!nombre) return { error: 'El nombre es obligatorio' };
  if (!Number.isInteger(dias) || dias < 0 || dias > 365) return { error: 'Días de crédito inválidos (0 a 365)' };
  return {
    nombre, nombreComercial: texto(b.nombreComercial), nit: texto(b.nit, 30), telefono: texto(b.telefono, 40),
    contacto: texto(b.contacto, 120), direccion: texto(b.direccion, 300), observaciones: texto(b.observaciones, 1000),
    diasCredito: dias, activo: b.activo == null ? true : Boolean(b.activo),
  };
}

const duplicado = (err, res) => {
  if (err.code === '23505') { res.status(409).json({ ok: false, message: 'Ya existe un proveedor con ese nombre' }); return true; }
  return false;
};

// Resuelve el proveedor escrito por el cajero sin alterar el nombre reportado.
// Si la compra fue a crédito, liga también su factura y calcula vencimiento al conocer los días de crédito.
router.post('/resolver', async (req, res, next) => {
  try {
    const { compraId, proveedorId, nuevoNombre } = req.body || {};
    const diasCredito = Number(req.body?.diasCredito ?? 0);
    if (!compraId || (!proveedorId && !texto(nuevoNombre))) return res.status(400).json({ok:false,message:'Indica la compra y el proveedor'});
    if (!proveedorId && (!Number.isInteger(diasCredito) || diasCredito < 0 || diasCredito > 365))
      return res.status(400).json({ok:false,message:'Días de crédito inválidos'});
    const data = await withTx(async (c) => {
      const {rows:[compra]} = await c.query('SELECT * FROM compras WHERE id=$1 FOR UPDATE',[compraId]);
      if (!compra) throw Object.assign(new Error('Compra no encontrada'),{status:404});
      if (!canAccessSucursal(req.perfil,compra.sucursal_id)) throw Object.assign(new Error('Sucursal no autorizada'),{status:403});
      if (compra.proveedor_id) throw Object.assign(new Error('Esta compra ya tiene proveedor catalogado'),{status:409});
      let proveedor;
      if (proveedorId) ({rows:[proveedor]} = await c.query('SELECT * FROM proveedores WHERE id=$1 AND activo',[proveedorId]));
      else ({rows:[proveedor]} = await c.query(`INSERT INTO proveedores(nombre,dias_credito,created_by) VALUES($1,$2,$3)
        ON CONFLICT (lower(btrim(nombre))) DO UPDATE SET activo=true RETURNING *`,[texto(nuevoNombre),diasCredito,req.perfil.uid]));
      if (!proveedor) throw Object.assign(new Error('Proveedor no encontrado'),{status:404});
      await c.query('UPDATE compras SET proveedor_id=$2 WHERE id=$1',[compra.id,proveedor.id]);
      if (compra.cuenta_por_pagar_id) {
        const {vencimiento} = resolverVencimiento({fecha:fechaTxt(compra.fecha),diasCredito:proveedor.dias_credito});
        await c.query(`UPDATE cuentas_por_pagar SET proveedor_id=$2,
          vencimiento=COALESCE(vencimiento,$3::date),updated_at=now() WHERE id=$1 AND sucursal_id=$4`,
          [compra.cuenta_por_pagar_id,proveedor.id,vencimiento,compra.sucursal_id]);
      }
      return mapProveedor(proveedor);
    });
    res.json({ok:true,data});
  } catch(e) { if (e.status) return res.status(e.status).json({ok:false,message:e.message}); next(e); }
});

// Listado con saldos de la sucursal activa ('all' = todas las sucursales).
router.get('/', async (req, res, next) => {
  try {
    const id = sucursalDe(req, res); if (!id) return;
    const { rows } = await pool.query(`
      SELECT p.*,
        COALESCE(SUM(c.saldo) FILTER (WHERE c.saldo > 0), 0) AS saldo,
        COALESCE(SUM(c.saldo) FILTER (WHERE c.estado = 'Vencida'), 0) AS vencido,
        MIN(c.vencimiento) FILTER (WHERE c.saldo > 0) AS proximo_vencimiento
      FROM proveedores p
      LEFT JOIN v_cuentas_por_pagar c ON c.proveedor_id = p.id AND ($1 = 'all' OR c.sucursal_id = $1)
      GROUP BY p.id ORDER BY p.activo DESC, lower(p.nombre)`, [id]);
    res.json({ ok: true, data: rows.map((r) => ({ ...mapProveedor(r), saldo: amount(r.saldo), vencido: amount(r.vencido),
      proximoVencimiento: fechaTxt(r.proximo_vencimiento) })) });
  } catch (e) { next(e); }
});

router.post('/', async (req, res, next) => {
  try {
    const d = datosProveedor(req.body || {}); if (d.error) return res.status(400).json({ ok: false, message: d.error });
    const { rows } = await pool.query(`INSERT INTO proveedores(nombre,nombre_comercial,nit,telefono,contacto,direccion,observaciones,dias_credito,activo,created_by)
      VALUES($1,$2,$3,$4,$5,$6,$7,$8,$9,$10) RETURNING *`,
      [d.nombre, d.nombreComercial, d.nit, d.telefono, d.contacto, d.direccion, d.observaciones, d.diasCredito, d.activo, req.perfil.uid]);
    res.status(201).json({ ok: true, data: mapProveedor(rows[0]) });
  } catch (e) { if (!duplicado(e, res)) next(e); }
});

// Editar (incluye habilitar/deshabilitar). Cambiar días de crédito no recalcula documentos ya emitidos.
router.put('/:id', async (req, res, next) => {
  try {
    const d = datosProveedor(req.body || {}); if (d.error) return res.status(400).json({ ok: false, message: d.error });
    const { rows } = await pool.query(`UPDATE proveedores SET nombre=$2,nombre_comercial=$3,nit=$4,telefono=$5,contacto=$6,direccion=$7,
      observaciones=$8,dias_credito=$9,activo=$10,updated_at=now() WHERE id=$1 RETURNING *`,
      [req.params.id, d.nombre, d.nombreComercial, d.nit, d.telefono, d.contacto, d.direccion, d.observaciones, d.diasCredito, d.activo]);
    if (!rows[0]) return res.status(404).json({ ok: false, message: 'Proveedor no encontrado' });
    res.json({ ok: true, data: mapProveedor(rows[0]) });
  } catch (e) { if (!duplicado(e, res)) next(e); }
});

// Detalle: totales, documentos e historial de pagos en la sucursal activa ('all' = todas).
router.get('/:id', async (req, res, next) => {
  try {
    const id = sucursalDe(req, res); if (!id) return;
    const { rows: [p] } = await pool.query('SELECT * FROM proveedores WHERE id=$1', [req.params.id]);
    if (!p) return res.status(404).json({ ok: false, message: 'Proveedor no encontrado' });
    const { rows: docs } = await pool.query(`SELECT id,tipo,referencia,fecha,vencimiento,vencimiento_manual,total,pagado,saldo,estado,dias_para_vencer
      FROM v_cuentas_por_pagar WHERE proveedor_id=$1 AND ($2='all' OR sucursal_id=$2) ORDER BY (saldo>0) DESC, vencimiento NULLS LAST, fecha DESC`, [p.id, id]);
    const { rows: pagos } = await pool.query(`SELECT p.id,p.fecha,p.total_utilizado,p.created_at,p.created_by,c.referencia,
        COALESCE(NULLIF(p.items->0->>'fileUrl',''), l.archivo_url, '') AS archivo_url
      FROM pagos p JOIN cuentas_por_pagar c ON c.id=p.cuenta_por_pagar_id LEFT JOIN liquidaciones l ON l.id=p.liquidacion_id
      WHERE c.proveedor_id=$1 AND ($2='all' OR c.sucursal_id=$2) ORDER BY p.created_at DESC`, [p.id, id]);
    const pendientes = docs.filter((d) => amount(d.saldo) > 0);
    res.json({ ok: true, data: {
      proveedor: mapProveedor(p),
      totales: {
        comprado: docs.reduce((v, d) => v + amount(d.total), 0),
        pagado: docs.reduce((v, d) => v + amount(d.pagado), 0),
        saldo: pendientes.reduce((v, d) => v + amount(d.saldo), 0),
        vencido: docs.filter((d) => d.estado === 'Vencida').reduce((v, d) => v + amount(d.saldo), 0),
        proximoVencimiento: fechaTxt(pendientes.map((d) => d.vencimiento).filter(Boolean).sort((a, b) => a - b)[0]),
      },
      documentos: docs.map((d) => ({ id: d.id, tipo: d.tipo, referencia: d.referencia, fecha: fechaTxt(d.fecha),
        vencimiento: fechaTxt(d.vencimiento), vencimientoManual: d.vencimiento_manual, total: amount(d.total),
        pagado: amount(d.pagado), saldo: amount(d.saldo), estado: d.estado, diasParaVencer: d.dias_para_vencer })),
      pagos: pagos.map((x) => ({ id: x.id, fecha: fechaTxt(x.fecha), registradoAt: x.created_at, monto: amount(x.total_utilizado),
        referencia: x.referencia, usuario: x.created_by?.username || '', archivoUrl: x.archivo_url || '' })),
    } });
  } catch (e) { next(e); }
});

module.exports = router;
