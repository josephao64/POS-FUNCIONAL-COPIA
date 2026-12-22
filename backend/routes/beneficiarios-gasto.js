const router = require('express').Router();
const { pool, withTx } = require('../db/pool');
const { requireAuth, requireAdmin, canAccessSucursal } = require('../middleware/authz');
router.use(requireAuth);
const nombre = (x) => String(x ?? '').trim().slice(0, 200);
router.get('/buscar', async (req, res, next) => {
  try {
    const q = nombre(req.query.q).toLowerCase();
    const { rows } = await pool.query(`SELECT id,nombre FROM beneficiarios_gasto WHERE activo AND ($1='' OR lower(nombre) LIKE '%'||$1||'%')
      ORDER BY (lower(nombre) LIKE $1||'%') DESC, lower(nombre) LIMIT 20`, [q]);
    res.json({ ok: true, data: rows });
  } catch (e) { next(e); }
});
// Admin resolves one reported beneficiary; the recorded name remains unchanged.
router.post('/resolver', requireAdmin, async (req, res, next) => {
  try {
    const { cierreId, indice, beneficiarioId, nuevoNombre } = req.body || {};
    if (!cierreId || !Number.isInteger(indice) || indice < 0 || (!beneficiarioId && !nombre(nuevoNombre)))
      return res.status(400).json({ ok: false, message: 'Indica el movimiento y beneficiario' });
    const data = await withTx(async (c) => {
      const { rows: [cierre] } = await c.query('SELECT sucursal_id,gastos FROM cierres WHERE id=$1 FOR UPDATE', [cierreId]);
      if (!cierre) throw Object.assign(new Error('Cierre no encontrado'), { status: 404 });
      if (!canAccessSucursal(req.perfil, cierre.sucursal_id)) throw Object.assign(new Error('Sucursal no autorizada'), { status: 403 });
      const gastos = Array.isArray(cierre.gastos) ? cierre.gastos : [];
      if (!gastos[indice]) throw Object.assign(new Error('Movimiento no encontrado'), { status: 404 });
      if (gastos[indice].tipo === 'Pago a proveedor') throw Object.assign(new Error('El beneficiario de este pago es un proveedor'), { status: 400 });
      if (gastos[indice].beneficiarioId) throw Object.assign(new Error('El beneficiario ya fue catalogado'), { status: 409 });
      let beneficiario;
      if (beneficiarioId) ({ rows: [beneficiario] } = await c.query('SELECT id,nombre FROM beneficiarios_gasto WHERE id=$1 AND activo', [beneficiarioId]));
      else ({ rows: [beneficiario] } = await c.query(`INSERT INTO beneficiarios_gasto(nombre) VALUES($1)
        ON CONFLICT (lower(btrim(nombre))) DO UPDATE SET activo=true RETURNING id,nombre`, [nombre(nuevoNombre)]));
      if (!beneficiario) throw Object.assign(new Error('Beneficiario no encontrado'), { status: 404 });
      gastos[indice] = { ...gastos[indice], beneficiarioId: beneficiario.id };
      await c.query('UPDATE cierres SET gastos=$2 WHERE id=$1', [cierreId, JSON.stringify(gastos)]);
      return beneficiario;
    });
    res.json({ ok: true, data });
  } catch (e) { if (e.status) return res.status(e.status).json({ ok:false, message:e.message }); next(e); }
});
module.exports = { router };
