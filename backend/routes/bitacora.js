// backend/routes/bitacora.js
// Consulta de la bitácora general (solo administrador): global o por sucursal, con filtros.
const router = require('express').Router();
const { pool } = require('../db/pool');
const { requireAuth } = require('../middleware/authz');
const { DIAS_RETENCION, RESULTADOS, catalogoAcciones, ordenModulo } = require('../lib/bitacora');

router.use(requireAuth, (req, res, next) => {
  if (req.perfil.role !== 'superadmin') return res.status(403).json({ ok: false, message: 'Solo el superadmin puede consultar la bitácora.' });
  next();
});

const FECHA_RE = /^\d{4}-\d{2}-\d{2}$/;
/** YYYY-MM-DD que además exista en el calendario (2026-13-01 o 2026-02-30 no). */
function fechaValida(v) {
  if (!FECHA_RE.test(v)) return false;
  const d = new Date(`${v}T00:00:00Z`);
  return !Number.isNaN(d.getTime()) && d.toISOString().slice(0, 10) === v;
}
const TZ = 'America/Guatemala';

const mapRegistro = (r) => ({
  id: String(r.id), fechaHora: r.fecha_hora, usuarioUid: r.usuario_uid, usuarioNombre: r.usuario_nombre, rol: r.rol,
  sucursalId: r.sucursal_id, sucursalNombre: r.sucursal_nombre, modulo: r.modulo, accion: r.accion, entidad: r.entidad,
  entidadId: r.entidad_id, descripcion: r.descripcion, resultado: r.resultado,
  datosAnteriores: r.datos_anteriores, datosNuevos: r.datos_nuevos,
});

/* =========================================================
   GET /api/bitacora?desde&hasta&sucursalId (id | global)&usuario&modulo&accion&resultado&pagina&porPagina
   ========================================================= */
router.get('/', async (req, res, next) => {
  try {
    const f = req.query;
    const where = [], params = [];
    const add = (sql, v) => { params.push(v); where.push(sql.replace('?', () => `$${params.length}`)); };
    if (f.desde) {
      if (!fechaValida(String(f.desde))) return res.status(400).json({ ok: false, message: 'Fecha desde inválida' });
      add(`fecha_hora >= (?::date)::timestamp AT TIME ZONE '${TZ}'`, String(f.desde));
    }
    if (f.hasta) {
      if (!fechaValida(String(f.hasta))) return res.status(400).json({ ok: false, message: 'Fecha hasta inválida' });
      add(`fecha_hora < ((?::date) + 1)::timestamp AT TIME ZONE '${TZ}'`, String(f.hasta));
    }
    if (f.sucursalId === 'global') where.push('sucursal_id IS NULL');
    else if (f.sucursalId) add('sucursal_id = ?', String(f.sucursalId));
    if (f.usuario) add('usuario_uid = ?', String(f.usuario));
    if (f.modulo) add('modulo = ?', String(f.modulo));
    // Una edición con varios cambios guarda "Cambio de rol / Cambio de sucursal": también cuenta para cada parte.
    if (f.accion) add("(' / ' || accion || ' / ') LIKE '% / ' || ? || ' / %'", String(f.accion).replace(/[%_\\]/g, '\\$&'));
    if (f.resultado) {
      if (!RESULTADOS.includes(String(f.resultado))) return res.status(400).json({ ok: false, message: 'Resultado inválido' });
      add('resultado = ?', String(f.resultado));
    }
    if (f.texto) add("descripcion ILIKE '%' || ? || '%'", String(f.texto).slice(0, 100));

    const porPagina = Math.min(200, Math.max(10, Number(f.porPagina) || 50));
    const pagina = Math.max(1, Number(f.pagina) || 1);
    const filtro = where.length ? `WHERE ${where.join(' AND ')}` : '';
    const [{ rows }, { rows: [{ total }] }] = await Promise.all([
      pool.query(`SELECT * FROM bitacora ${filtro} ORDER BY fecha_hora DESC, id DESC LIMIT ${porPagina} OFFSET ${(pagina - 1) * porPagina}`, params),
      pool.query(`SELECT count(*)::int AS total FROM bitacora ${filtro}`, params),
    ]);
    res.json({ ok: true, data: { items: rows.map(mapRegistro), total, pagina, porPagina, diasRetencion: DIAS_RETENCION } });
  } catch (err) {
    next(err);
  }
});

/* =========================================================
   GET /api/bitacora/opciones -> valores para los filtros
   ========================================================= */
router.get('/opciones', async (req, res, next) => {
  try {
    // Catálogo del filtro = lo que el sistema puede registrar (no solo lo que ya ocurrió).
    // Se suma lo que haya en la bitácora por si existe algo fuera del catálogo (p. ej. una ruta nueva).
    // Con sucursal actual, el catálogo se limita a ella: sus cajeros y los administradores (que operan en todas).
    const alcance = req.perfil.alcance || null;
    const [acc, usr, usrLog, suc] = await Promise.all([
      pool.query('SELECT DISTINCT modulo, accion FROM bitacora'),
      pool.query(`SELECT uid, username, role, disabled FROM usuarios
                   WHERE $1::text IS NULL OR sucursal_id = $1 OR role IN ('admin','superadmin') ORDER BY lower(username)`, [alcance]),
      pool.query(`SELECT DISTINCT ON (usuario_uid) usuario_uid, usuario_nombre, rol FROM bitacora
                   WHERE usuario_uid IS NOT NULL AND ($1::text IS NULL OR sucursal_id = $1) ORDER BY usuario_uid, fecha_hora DESC`, [alcance]),
      pool.query('SELECT id, nombre, activo FROM sucursales WHERE $1::text IS NULL OR id = $1 ORDER BY nombre', [alcance]),
    ]);

    const acciones = catalogoAcciones();
    const vistas = new Set(acciones.map((a) => `${a.modulo}|${a.accion}`));
    for (const r of acc.rows) {
      for (const accion of r.accion.split(' / ')) {
        if (!vistas.has(`${r.modulo}|${accion}`)) { vistas.add(`${r.modulo}|${accion}`); acciones.push({ modulo: r.modulo, accion }); }
      }
    }
    const modulos = [...new Set(acciones.map((a) => a.modulo))].sort((a, b) => ordenModulo(a) - ordenModulo(b) || a.localeCompare(b));

    // Todos los usuarios del sistema (también deshabilitados: su historial sigue siendo consultable).
    const usuarios = usr.rows.map((u) => ({ uid: u.uid, nombre: u.username, rol: u.role, deshabilitado: u.disabled }));
    const conocidos = new Set(usuarios.map((u) => u.uid));
    for (const r of usrLog.rows) if (!conocidos.has(r.usuario_uid)) usuarios.push({ uid: r.usuario_uid, nombre: r.usuario_nombre, rol: r.rol, deshabilitado: false });

    res.json({ ok: true, data: {
      modulos,
      acciones,
      usuarios: usuarios.sort((a, b) => a.nombre.localeCompare(b.nombre, 'es')),
      sucursales: suc.rows.map((r) => ({ id: r.id, nombre: r.nombre, activo: r.activo })),
      resultados: RESULTADOS,
      diasRetencion: DIAS_RETENCION,
    } });
  } catch (err) {
    next(err);
  }
});

module.exports = router;
