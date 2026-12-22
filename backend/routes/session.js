// backend/routes/session.js
// Login con nombre de usuario y contraseña (bcrypt) contra PostgreSQL. Sin Firebase.
// La contraseña solo se compara contra el hash guardado: nunca se descifra, registra ni devuelve.
const router = require('express').Router();
const bcrypt = require('bcryptjs');
const { randomUUID, timingSafeEqual } = require('crypto');
const { pool, withTx } = require('../db/pool');
const { requireAuth, signToken } = require('../middleware/authz');
const { validarPassword, hashPassword } = require('../lib/password');

const CREDENCIALES_INVALIDAS = 'Credenciales inválidas. Verifica usuario y contraseña.';

// Hash ficticio para igualar el tiempo de respuesta cuando el usuario no existe.
const DUMMY_HASH = bcrypt.hashSync('no-such-user-' + Math.random(), 10);

const quickLoginAllowed = req => process.env.ENABLE_SUPERADMIN_QUICK_LOGIN === 'true'
  && ['localhost', '127.0.0.1', '::1', '[::1]'].includes(String(req.hostname || '').toLowerCase())
  && Boolean(process.env.SUPERADMIN_QUICK_PASSWORD);

async function getQuickSuperadminCredentials() {
  const username = String(process.env.SUPERADMIN_QUICK_USERNAME || 'superadmin').trim();
  const password = String(process.env.SUPERADMIN_QUICK_PASSWORD || '');
  if (!username || !password) return null;
  const { rows } = await pool.query(
    "SELECT 1 FROM usuarios WHERE lower(username)=lower($1) AND role='superadmin' AND disabled=false LIMIT 1",
    [username]
  );
  return rows.length ? { username, password } : null;
}

const bootstrapToken = () => String(process.env.SUPERADMIN_BOOTSTRAP_TOKEN || '');
const bootstrapConfigured = () => bootstrapToken().length >= 32;
const hasSuperadmin = async (db = pool) => {
  const { rows } = await db.query("SELECT 1 FROM usuarios WHERE role='superadmin' LIMIT 1");
  return rows.length > 0;
};

router.get('/superadmin-bootstrap/status', async (_req, res, next) => {
  try {
    res.set('Cache-Control', 'no-store');
    res.json({ ok: true, data: { enabled: !(await hasSuperadmin()), configured: bootstrapConfigured() } });
  } catch (e) { next(e); }
});

router.post('/superadmin-bootstrap', async (req, res, next) => {
  try {
    const expected = bootstrapToken();
    if (!bootstrapConfigured()) return res.status(404).json({ ok: false, message: 'La creación inicial de superadmin no está habilitada.' });

    const supplied = String(req.body?.bootstrapToken || '');
    const expectedBytes = Buffer.from(expected);
    const suppliedBytes = Buffer.from(supplied);
    if (expectedBytes.length !== suppliedBytes.length || !timingSafeEqual(expectedBytes, suppliedBytes)) {
      return res.status(403).json({ ok: false, message: 'Código de inicialización incorrecto.' });
    }

    const password = String(req.body?.password || '');
    const invalida = validarPassword(password);
    if (invalida) return res.status(400).json({ ok: false, message: invalida });

    const username = 'superadmin';
    const passwordHash = await hashPassword(password);
    const created = await withTx(async c => {
      await c.query("SELECT pg_advisory_xact_lock(hashtext('control-operativo-superadmin-bootstrap'))");
      if (await hasSuperadmin(c)) throw Object.assign(new Error('Ya existe una cuenta superadmin.'), { status: 409 });
      const { rows: [nameTaken] } = await c.query('SELECT uid FROM usuarios WHERE lower(username)=lower($1) LIMIT 1', [username]);
      if (nameTaken) throw Object.assign(new Error('El nombre superadmin ya pertenece a otra cuenta.'), { status: 409 });

      const uid = randomUUID();
      await c.query(`INSERT INTO usuarios
        (uid,username,email,email_lower,role,sucursal_id,disabled,password_hash,must_change_password,password_changed_at)
        VALUES($1,$2,NULL,NULL,'superadmin',NULL,false,$3,false,now())`, [uid, username, passwordHash]);
      await c.query(`INSERT INTO usuario_auditoria(usuario_uid,actor_uid,accion,detalle)
        VALUES($1,NULL,'superadmin_bootstrap',$2)`, [uid, { origen: 'configuracion inicial protegida' }]);
      return { username };
    });

    res.status(201).json({ ok: true, data: created });
  } catch (e) {
    if (e.status) return res.status(e.status).json({ ok: false, message: e.message });
    if (e.code === '23505') return res.status(409).json({ ok: false, message: 'La cuenta superadmin ya existe.' });
    next(e);
  }
});

// Relleno de credenciales exclusivamente para desarrollo local, opt-in por env y host local.
router.get('/superadmin-quick-login/status', async (req, res, next) => {
  try {
    const credentials = quickLoginAllowed(req) ? await getQuickSuperadminCredentials() : null;
    res.set('Cache-Control', 'no-store');
    res.json({ ok: true, data: { enabled: Boolean(credentials) } });
  } catch (e) { next(e); }
});

router.get('/superadmin-quick-login/credentials', async (req, res, next) => {
  try {
    if (!quickLoginAllowed(req)) return res.status(404).json({ ok: false, message: 'Acceso rápido no disponible.' });
    const credentials = await getQuickSuperadminCredentials();
    if (!credentials) return res.status(404).json({ ok: false, message: 'No hay un superadmin activo configurado para el acceso rápido.' });
    res.set('Cache-Control', 'no-store');
    res.json({ ok: true, data: credentials });
  } catch (e) { next(e); }
});

/* ---------- Bloqueo por intentos fallidos consecutivos (persistido en usuarios) ---------- */
const MAX_INTENTOS = 5;
const BLOQUEO_MIN = 15;

function mensajeBloqueo(hasta) {
  const min = Math.max(1, Math.ceil((new Date(hasta).getTime() - Date.now()) / 60000));
  return `Cuenta bloqueada temporalmente por intentos fallidos. Intenta de nuevo en ${min} minuto(s) o contacta al administrador.`;
}

/* ---------- Límite en memoria para nombres de usuario inexistentes ---------- */
const MAX_FALLOS = 8;
const VENTANA_MS = 15 * 60 * 1000;
const fallos = new Map(); // clave -> { n, desde }

function claveIntento(req, username) {
  return `${req.ip}|${String(username).toLowerCase()}`;
}
function bloqueado(clave) {
  const f = fallos.get(clave);
  if (!f) return false;
  if (Date.now() - f.desde > VENTANA_MS) { fallos.delete(clave); return false; }
  return f.n >= MAX_FALLOS;
}
// Bitácora de seguridad (ver lib/bitacora.js). Nunca se registra la contraseña ni el texto tecleado
// como usuario cuando no existe (podría ser una contraseña escrita en el campo equivocado).
function evento(req, u, accion, resultado, descripcion) {
  req.bitacora?.({ modulo: 'Seguridad', accion, entidad: 'Usuario', entidadId: u?.uid || null, resultado, descripcion,
    usuario: u ? { uid: u.uid, nombre: u.username, rol: u.role } : { uid: null, nombre: '(desconocido)', rol: null },
    sucursalId: u?.sucursal_id ?? null });
}

function registrarFallo(clave) {
  const f = fallos.get(clave);
  if (!f || Date.now() - f.desde > VENTANA_MS) fallos.set(clave, { n: 1, desde: Date.now() });
  else f.n += 1;
}

/* =========================================================
   POST /api/auth/login  { username, password }
   ========================================================= */
router.post('/login', async (req, res, next) => {
  try {
    const username = String(req.body?.username || '').trim().toLowerCase();
    const password = String(req.body?.password || '');
    if (!username || !password) {
      return res.status(400).json({ ok: false, message: 'Completa todos los campos.' });
    }

    const clave = claveIntento(req, username);
    if (bloqueado(clave)) {
      evento(req, null, 'Login rechazado', 'Rechazado', 'Demasiados intentos con un usuario inexistente');
      return res.status(429).json({ ok: false, message: 'Demasiados intentos fallidos. Intenta más tarde.' });
    }

    // El correo no participa en la autenticación: solo nombre de usuario (sin distinguir mayúsculas).
    const { rows } = await pool.query(
      `SELECT uid, username, email, role, sucursal_id, disabled, password_hash, must_change_password, locked_until, token_version
         FROM usuarios WHERE lower(username) = $1 LIMIT 1`,
      [username]
    );
    const u = rows[0];

    if (u?.locked_until && new Date(u.locked_until) > new Date()) {
      evento(req, u, 'Login rechazado', 'Rechazado', 'Cuenta bloqueada temporalmente por intentos fallidos');
      return res.status(429).json({ ok: false, message: mensajeBloqueo(u.locked_until) });
    }

    const ok = await bcrypt.compare(password, u?.password_hash || DUMMY_HASH);
    if (!u) {
      registrarFallo(clave);
      evento(req, null, 'Login fallido', 'Fallido', 'Usuario inexistente');
      return res.status(401).json({ ok: false, message: CREDENCIALES_INVALIDAS });
    }
    if (!u.password_hash || !ok) {
      // Al llegar a MAX_INTENTOS fallos seguidos se bloquea y el contador vuelve a 0 para el siguiente periodo.
      const { rows: [f] } = await pool.query(
        `UPDATE usuarios SET
           failed_attempts = CASE WHEN failed_attempts + 1 >= $2 THEN 0 ELSE failed_attempts + 1 END,
           locked_until    = CASE WHEN failed_attempts + 1 >= $2 THEN now() + make_interval(mins => $3) ELSE locked_until END
         WHERE uid = $1
         RETURNING failed_attempts = 0 AS bloqueado, failed_attempts, locked_until`,
        [u.uid, MAX_INTENTOS, BLOQUEO_MIN]
      );
      evento(req, u, 'Login fallido', 'Fallido', f?.bloqueado ? `Contraseña incorrecta (intento ${MAX_INTENTOS} de ${MAX_INTENTOS})`
        : `Contraseña incorrecta (intento ${f?.failed_attempts ?? '?'} de ${MAX_INTENTOS})`);
      if (f?.bloqueado) {
        evento(req, u, 'Bloqueo por intentos', 'Rechazado', `Cuenta bloqueada ${BLOQUEO_MIN} minutos tras ${MAX_INTENTOS} intentos fallidos`);
        await pool.query('INSERT INTO usuario_auditoria(usuario_uid,actor_uid,accion,detalle) VALUES($1,NULL,$2,$3)',
          [u.uid, 'bloqueado_por_intentos', { intentos: MAX_INTENTOS, minutos: BLOQUEO_MIN, hasta: f.locked_until }]);
        return res.status(429).json({ ok: false, message: mensajeBloqueo(f.locked_until) });
      }
      return res.status(401).json({ ok: false, message: CREDENCIALES_INVALIDAS });
    }
    if (u.disabled) {
      evento(req, u, 'Login rechazado', 'Rechazado', 'Cuenta deshabilitada');
      return res.status(403).json({ ok: false, message: 'Tu cuenta está deshabilitada. Contacta al administrador.' });
    }

    fallos.delete(clave);
    await pool.query('UPDATE usuarios SET last_login_at = now(), failed_attempts = 0, locked_until = NULL WHERE uid = $1', [u.uid]);
    const token = signToken({ uid: u.uid, role: u.role, tokenVersion: u.token_version });
    evento(req, u, 'Login exitoso', 'Exitoso', u.must_change_password ? 'Inicio de sesión · debe cambiar su contraseña' : 'Inicio de sesión');
    return res.json({ ok: true, data: {
      token, uid: u.uid, username: u.username, role: u.role, sucursalId: u.sucursal_id,
      mustChangePassword: Boolean(u.must_change_password),
    } });
  } catch (err) {
    return next(err);
  }
});

/* =========================================================
   GET /api/auth/me  -> perfil del usuario autenticado
   ========================================================= */
router.get('/me', requireAuth, (req, res) => {
  const { uid, username, role, sucursalId, mustChangePassword } = req.perfil;
  res.json({ ok: true, data: { uid, username, role, sucursalId, mustChangePassword: Boolean(mustChangePassword) } });
});

/* =========================================================
   POST /api/auth/change-password  { currentPassword, newPassword }
   El propio usuario cambia su contraseña (obligatorio si DebeCambiarContrasena).
   Invalida las demás sesiones y devuelve un token nuevo para la sesión actual.
   ========================================================= */
router.post('/change-password', requireAuth, async (req, res, next) => {
  try {
    const actual = String(req.body?.currentPassword || '');
    const nuevaPassword = String(req.body?.newPassword || '');
    const invalida = validarPassword(nuevaPassword);
    if (invalida) return res.status(400).json({ ok: false, message: invalida });

    const { rows } = await pool.query('SELECT password_hash FROM usuarios WHERE uid = $1', [req.perfil.uid]);
    const hash = rows[0]?.password_hash;
    // 400 (no 401): un 401 cerraría la sesión en el frontend.
    if (!hash || !(await bcrypt.compare(actual, hash))) {
      return res.status(400).json({ ok: false, message: 'La contraseña actual no es correcta.' });
    }
    if (await bcrypt.compare(nuevaPassword, hash)) {
      return res.status(400).json({ ok: false, message: 'La contraseña nueva debe ser distinta de la actual.' });
    }

    const nuevoHash = await hashPassword(nuevaPassword);
    const tokenVersion = await withTx(async (c) => {
      const { rows: [r] } = await c.query(
        `UPDATE usuarios SET password_hash = $2, must_change_password = false,
           token_version = token_version + 1, password_changed_at = now(), updated_at = now()
         WHERE uid = $1 RETURNING token_version`,
        [req.perfil.uid, nuevoHash]
      );
      await c.query('INSERT INTO usuario_auditoria(usuario_uid,actor_uid,accion,detalle) VALUES($1,$1,$2,$3)',
        [req.perfil.uid, 'contrasena_cambiada', { obligatorio: Boolean(req.perfil.mustChangePassword) }]);
      return r.token_version;
    });
    const token = signToken({ uid: req.perfil.uid, role: req.perfil.role, tokenVersion });
    req.bitacora?.({ modulo: 'Seguridad', accion: 'Cambio de contraseña', entidad: 'Usuario', entidadId: req.perfil.uid,
      descripcion: req.perfil.mustChangePassword ? 'Cambio obligatorio de contraseña inicial' : 'El usuario cambió su contraseña' });
    req.bitacora?.({ modulo: 'Seguridad', accion: 'Sesiones invalidadas', entidad: 'Usuario', entidadId: req.perfil.uid,
      descripcion: 'Sesiones anteriores cerradas por cambio de contraseña' });
    res.json({ ok: true, data: { token, mustChangePassword: false } });
  } catch (err) {
    next(err);
  }
});

/* =========================================================
   POST /api/auth/logout  -> solo deja constancia en la bitácora (el token vive en el cliente)
   ========================================================= */
router.post('/logout', requireAuth, (_req, res) => res.json({ ok: true }));

module.exports = router;
