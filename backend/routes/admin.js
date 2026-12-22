// backend/routes/admin.js
// Gestión de usuarios (solo admin). Usuarios y contraseñas viven en PostgreSQL.
// Las contraseñas solo se guardan como hash bcrypt: el admin puede asignarlas o restablecerlas,
// nunca verlas ni recuperarlas. Ni la contraseña ni el hash se devuelven o se auditan.
const router = require('express').Router();
const { pool, withTx } = require('../db/pool');
const { requireAuth, requireAdmin, esSucursalReal } = require('../middleware/authz');

// Con una sucursal actual (no "Todas"), Usuarios solo gestiona a los cajeros de esa sucursal;
// los administradores (globales) se gestionan desde la vista "Todas las sucursales".
const FUERA_DE_SUCURSAL = 'Ese usuario no pertenece a la sucursal actual. Cambia a "Todas las sucursales" para gestionarlo.';
const enAlcance = (perfil, usuario) => !perfil.alcance || usuario?.sucursal_id === perfil.alcance;
async function usuarioEnAlcance(perfil, uid) {
  if (!perfil.alcance) return true;
  const { rows } = await pool.query('SELECT sucursal_id FROM usuarios WHERE uid = $1', [uid]);
  return !rows[0] || enAlcance(perfil, rows[0]); // si no existe, la ruta responde 404
}
const { validarPassword, hashPassword } = require('../lib/password');

router.use(requireAuth, requireAdmin);
// Un administrador puede gestionar cajeros; solo superadmin gestiona cuentas administrativas.
router.use(async (req, res, next) => {
  if (req.perfil.role === 'superadmin') return next();
  try {
    if (req.body?.role && req.body.role !== 'viewer') return res.status(403).json({ ok: false, message: 'Solo superadmin puede asignar roles administrativos.' });
    const uid = req.body?.uid || (/^\/usuarios\/([^/]+)\/auditoria$/.exec(req.path) || [])[1];
    if (uid) {
      const { rows: [u] } = await pool.query('SELECT role FROM usuarios WHERE uid=$1', [uid]);
      if (u && u.role !== 'viewer') return res.status(403).json({ ok: false, message: 'Solo superadmin puede gestionar esta cuenta.' });
    }
    next();
  } catch (e) { next(e); }
});

const ROLES = ['superadmin', 'admin', 'viewer'];
const lower = (s) => String(s ?? '').trim().toLowerCase();
const USERNAME_EN_USO = 'El nombre de usuario ya está en uso.';

/** true si otro usuario (distinto de exceptoUid) ya usa ese nombre, sin distinguir mayúsculas. */
async function usernameEnUso(username, exceptoUid = null) {
  const { rows } = await pool.query(
    'SELECT 1 FROM usuarios WHERE lower(username) = lower($1) AND uid IS DISTINCT FROM $2 LIMIT 1',
    [username, exceptoUid]
  );
  return rows.length > 0;
}

// El correo no forma parte del flujo de usuarios: no se pide, no se valida ni se devuelve.
function mapUsuario(r) {
  return {
    uid: r.uid,
    username: r.username,
    role: r.role,
    sucursalId: r.sucursal_id,
    disabled: r.disabled,
    createdAt: r.created_at,
    updatedAt: r.updated_at,
    lastLoginAt: r.last_login_at,
    mustChangePassword: Boolean(r.must_change_password),
    bloqueadoHasta: r.locked_until && new Date(r.locked_until) > new Date() ? r.locked_until : null,
  };
}

const COLUMNAS = 'uid, username, role, sucursal_id, disabled, created_at, updated_at, last_login_at, must_change_password, locked_until';

/** Valida y normaliza role + sucursal (admin => sin sucursal; viewer => sucursal obligatoria). */
function resolverRolSucursal(role, sucursalId) {
  const r = lower(role);
  if (!ROLES.includes(r)) return { error: 'Rol inválido (usa superadmin|admin|viewer)' };
  if (r !== 'superadmin') {
    if (sucursalId == null || sucursalId === '') return { error: 'La sucursal es obligatoria para administradores y cajeros' };
    return { role: r, sucursalId: String(sucursalId) };
  }
  return { role: r, sucursalId: null };
}

/* =========================================================
   GET /api/admin/usuarios
   ========================================================= */
router.get('/usuarios', async (req, res, next) => {
  try {
    const { rows } = await pool.query(
      `SELECT ${COLUMNAS} FROM usuarios WHERE ($1::text IS NULL OR sucursal_id = $1) ORDER BY username ASC`,
      [req.perfil.alcance || null]
    );
    res.json({ ok: true, data: rows.filter(u => req.perfil.role === 'superadmin' || u.role !== 'superadmin').map(mapUsuario) });
  } catch (err) {
    next(err);
  }
});

/* =========================================================
   POST /api/admin/createUser
   body: { username, password, role, sucursalId?, disabled?, mustChangePassword? (default true) }
   ========================================================= */
router.post('/createUser', async (req, res, next) => {
  try {
    const b = req.body || {};
    const username = String(b.username || '').trim();
    const password = String(b.password || '');
    const mustChange = b.mustChangePassword !== false;

    if (!username) return res.status(400).json({ ok: false, message: 'El nombre de usuario es requerido' });
    const invalida = validarPassword(password);
    if (invalida) return res.status(400).json({ ok: false, message: invalida });

    const rs = resolverRolSucursal(b.role, b.sucursalId);
    if (req.perfil.alcance && ['admin', 'superadmin'].includes(rs.role)) return res.status(403).json({ ok: false, message: 'Los administradores se crean desde "Todas las sucursales".' });
    if (rs.error) return res.status(400).json({ ok: false, message: rs.error });
    if (rs.sucursalId && !(await esSucursalReal(rs.sucursalId))) return res.status(400).json({ ok: false, message: 'Selecciona una sucursal válida' });
    if (await usernameEnUso(username)) return res.status(409).json({ ok: false, message: USERNAME_EN_USO });

    const { rows } = await pool.query(
      `INSERT INTO usuarios (uid, username, email, email_lower, role, sucursal_id, disabled, password_hash,
                             must_change_password, password_changed_at)
       VALUES (gen_random_uuid()::text, $1, NULL, NULL, $2, $3, $5, $4, $6, now())
       RETURNING ${COLUMNAS}`,
      [username, rs.role, rs.sucursalId, await hashPassword(password), Boolean(b.disabled), mustChange]
    );
    await pool.query('INSERT INTO usuario_auditoria(usuario_uid,actor_uid,accion,detalle) VALUES($1,$2,$3,$4)',
      [rows[0].uid,req.perfil.uid,'creado',{role:rs.role,sucursalId:rs.sucursalId,disabled:Boolean(b.disabled),debeCambiarContrasena:mustChange}]);
    res.status(201).json({ ok: true, data: mapUsuario(rows[0]) });
  } catch (err) {
    if (err.code === '23505') return res.status(409).json({ ok: false, message: USERNAME_EN_USO });
    if (err.code === '23503') return res.status(400).json({ ok: false, message: 'La sucursal no existe' });
    next(err);
  }
});

/* =========================================================
   POST /api/admin/updateUser
   body: { uid, username?, password?, mustChangePassword?, role?, sucursalId?, disabled? }
   Con password (restablecimiento): nuevo hash, cierra sus sesiones activas y quita el bloqueo.
   ========================================================= */
router.post('/updateUser', async (req, res, next) => {
  try {
    const b = req.body || {};
    const uid = String(b.uid || '');
    if (!uid) return res.status(400).json({ ok: false, message: 'uid requerido' });

    const { rows: curRows } = await pool.query(
      'SELECT uid, username, role, sucursal_id, disabled FROM usuarios WHERE uid = $1',
      [uid]
    );
    const cur = curRows[0];
    if (!cur) return res.status(404).json({ ok: false, message: 'Usuario no encontrado' });
    if (!enAlcance(req.perfil, cur)) return res.status(403).json({ ok: false, message: FUERA_DE_SUCURSAL });

    const disabled = b.disabled ?? b.authDisabled;
    if (uid === req.perfil.uid) {
      if (disabled === true) return res.status(400).json({ ok: false, message: 'No puedes deshabilitar tu propia cuenta' });
      if (b.role != null && lower(b.role) !== cur.role) return res.status(400).json({ ok: false, message: 'No puedes cambiar tu propio rol' });
    }

    const username = b.username != null ? String(b.username).trim() : null;
    if (username === '') return res.status(400).json({ ok: false, message: 'El nombre de usuario es requerido' });
    if (username && await usernameEnUso(username, uid)) return res.status(409).json({ ok: false, message: USERNAME_EN_USO });
    const reset = b.password != null && b.password !== '';
    if (reset) {
      const invalida = validarPassword(b.password);
      if (invalida) return res.status(400).json({ ok: false, message: invalida });
    }
    // Al restablecer, por defecto se obliga a cambiarla en el siguiente inicio de sesión.
    const mustChange = reset ? b.mustChangePassword !== false : null;

    // Rol y sucursal: si no se envía rol, se conserva el actual.
    const rs = b.role != null
      ? resolverRolSucursal(b.role, b.sucursalId)
      : resolverRolSucursal(cur.role, b.sucursalId ?? cur.sucursal_id);
    if (rs.error) return res.status(400).json({ ok: false, message: rs.error });
    if (req.perfil.alcance && ['admin', 'superadmin'].includes(rs.role)) return res.status(403).json({ ok: false, message: 'Para dar rol de administrador cambia a "Todas las sucursales".' });
    if (rs.sucursalId && !(await esSucursalReal(rs.sucursalId))) return res.status(400).json({ ok: false, message: 'Selecciona una sucursal válida' });

    const { rows } = await pool.query(
      `UPDATE usuarios SET
         username     = COALESCE($2, username),
         role         = $3,
         sucursal_id  = $4,
         disabled     = COALESCE($5, disabled),
         password_hash = COALESCE($6, password_hash),
         must_change_password = COALESCE($7, must_change_password),
         password_changed_at  = CASE WHEN $6::text IS NULL THEN password_changed_at ELSE now() END,
         token_version        = CASE WHEN $6::text IS NULL THEN token_version ELSE token_version + 1 END,
         failed_attempts      = CASE WHEN $6::text IS NULL THEN failed_attempts ELSE 0 END,
         locked_until         = CASE WHEN $6::text IS NULL THEN locked_until ELSE NULL END,
         updated_at   = now()
       WHERE uid = $1
       RETURNING ${COLUMNAS}`,
      [
        uid,
        username,
        rs.role,
        rs.sucursalId,
        typeof disabled === 'boolean' ? disabled : null,
        reset ? await hashPassword(b.password) : null,
        mustChange,
      ]
    );
    const changes=[];
    if(username!=null && username!==cur.username)changes.push('usuario_modificado');
    if(b.role!=null && rs.role!==cur.role)changes.push('rol_cambiado');
    if(rs.sucursalId!==cur.sucursal_id)changes.push('sucursal_cambiada');
    if(reset)changes.push('contrasena_restablecida');
    if(typeof disabled==='boolean' && disabled!==cur.disabled)changes.push(disabled?'deshabilitado':'habilitado');
    if(!changes.length)changes.push('usuario_modificado');
    for(const action of changes)await pool.query(
      'INSERT INTO usuario_auditoria(usuario_uid,actor_uid,accion,detalle) VALUES($1,$2,$3,$4)',
      [uid,req.perfil.uid,action,action==='contrasena_restablecida'
        ?{debeCambiarContrasena:mustChange,sesionesCerradas:true}
        :{role:rs.role,sucursalId:rs.sucursalId,disabled:rows[0].disabled}]);
    res.json({ ok: true, message: 'Usuario actualizado', data: mapUsuario(rows[0]) });
  } catch (err) {
    if (err.code === '23505') return res.status(409).json({ ok: false, message: USERNAME_EN_USO });
    if (err.code === '23503') return res.status(400).json({ ok: false, message: 'La sucursal no existe' });
    next(err);
  }
});

/* =========================================================
   POST /api/admin/unlockUser  { uid }
   Quita el bloqueo temporal por intentos fallidos.
   ========================================================= */
router.post('/unlockUser', async (req, res, next) => {
  try {
    const uid = String(req.body?.uid || '');
    if (!uid) return res.status(400).json({ ok: false, message: 'uid requerido' });
    if (!(await usuarioEnAlcance(req.perfil, uid))) return res.status(403).json({ ok: false, message: FUERA_DE_SUCURSAL });
    const data = await withTx(async (c) => {
      const { rows } = await c.query(
        `UPDATE usuarios SET failed_attempts = 0, locked_until = NULL, updated_at = now()
          WHERE uid = $1 RETURNING ${COLUMNAS}`, [uid]);
      if (!rows[0]) return null;
      await c.query('INSERT INTO usuario_auditoria(usuario_uid,actor_uid,accion,detalle) VALUES($1,$2,$3,$4)',
        [uid, req.perfil.uid, 'desbloqueado', {}]);
      return mapUsuario(rows[0]);
    });
    if (!data) return res.status(404).json({ ok: false, message: 'Usuario no encontrado' });
    res.json({ ok: true, message: 'Usuario desbloqueado', data });
  } catch (err) {
    next(err);
  }
});

// La baja física no está permitida: conservar usuario y trazabilidad.
router.post('/deleteUser', (_req,res)=>res.status(405).json({ok:false,message:'Deshabilita al usuario en lugar de eliminarlo'}));

router.get('/usuarios/:uid/auditoria', async (req,res,next)=>{
  try {
    if (!(await usuarioEnAlcance(req.perfil, req.params.uid))) return res.status(403).json({ ok: false, message: FUERA_DE_SUCURSAL });
    const {rows}=await pool.query(`SELECT a.accion,a.detalle,a.created_at,actor.username AS actor
      FROM usuario_auditoria a LEFT JOIN usuarios actor ON actor.uid=a.actor_uid
      WHERE a.usuario_uid=$1 ORDER BY a.created_at DESC LIMIT 100`,[req.params.uid]);
    res.json({ok:true,data:rows.map(r=>({accion:r.accion,detalle:r.detalle,createdAt:r.created_at,actor:r.actor}))});
  }catch(e){next(e)}
});

module.exports = router;
