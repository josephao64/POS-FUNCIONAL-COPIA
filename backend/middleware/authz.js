// backend/middleware/authz.js
// Sesiones propias con JWT (HS256) firmado con JWT_SECRET. Sin Firebase.
// El rol y el estado (disabled) se leen de PostgreSQL en cada petición,
// así un cambio de rol o deshabilitar a un usuario surte efecto de inmediato.
// Un cambio o restablecimiento de contraseña incrementa token_version e invalida los tokens anteriores.
const jwt = require('jsonwebtoken');
const { pool } = require('../db/pool');

const TOKEN_TTL = process.env.JWT_TTL || '12h';

function getSecret() {
  const s = process.env.JWT_SECRET || '';
  if (s.length < 32) throw new Error('JWT_SECRET requerido (mínimo 32 caracteres)');
  return s;
}

function signToken(perfil) {
  return jwt.sign({ sub: perfil.uid, role: perfil.role, ver: Number(perfil.tokenVersion || 0) }, getSecret(), {
    algorithm: 'HS256',
    expiresIn: TOKEN_TTL,
  });
}

function getBearerToken(req) {
  const h = req.headers.authorization || '';
  const m = /^Bearer\s+(.+)$/i.exec(h);
  return m ? m[1] : null;
}

/** Carga el perfil del usuario desde la tabla usuarios. */
async function getPerfilByUid(uid) {
  const { rows } = await pool.query(
    `SELECT uid, username, email, role, sucursal_id, disabled, must_change_password, token_version
       FROM usuarios
      WHERE uid = $1`,
    [uid]
  );
  if (!rows[0]) return null;
  const r = rows[0];
  return {
    uid: r.uid,
    username: r.username,
    email: r.email,
    role: r.role,
    sucursalId: r.sucursal_id,
    disabled: r.disabled,
    mustChangePassword: r.must_change_password,
    tokenVersion: Number(r.token_version || 0),
  };
}

// Con DebeCambiarContrasena activo solo se permite consultar el perfil y cambiar la contraseña.
const RUTAS_CAMBIO_OBLIGATORIO = new Set(['/api/auth/me', '/api/auth/change-password', '/api/auth/logout']);

async function requireAuth(req, res, next) {
  let decoded;
  try {
    const token = getBearerToken(req);
    if (!token) return res.status(401).json({ ok: false, message: 'Falta Authorization Bearer' });
    decoded = jwt.verify(token, getSecret(), { algorithms: ['HS256'] });
  } catch {
    return res.status(401).json({ ok: false, message: 'Token inválido o vencido' });
  }

  try {
    const perfil = await getPerfilByUid(decoded.sub);
    if (!perfil) return res.status(403).json({ ok: false, message: 'Usuario sin perfil en la aplicación' });
    if (perfil.disabled) return res.status(403).json({ ok: false, message: 'Tu cuenta está deshabilitada' });
    // Restablecer o cambiar la contraseña invalida las sesiones emitidas antes (tokens sin "ver" cuentan como 0).
    if (Number(decoded.ver || 0) !== perfil.tokenVersion) {
      return res.status(401).json({ ok: false, message: 'Tu sesión expiró. Inicia sesión nuevamente.' });
    }
    if (perfil.mustChangePassword && !RUTAS_CAMBIO_OBLIGATORIO.has(String(req.originalUrl || '').split('?')[0])) {
      return res.status(403).json({ ok: false, code: 'MUST_CHANGE_PASSWORD', message: 'Debes cambiar tu contraseña antes de continuar.' });
    }
    // Alcance de sucursal de la petición (ver aplicarAlcance).
    perfil.alcance = perfil.role === 'superadmin' ? sucursalDeContexto(req) : (perfil.sucursalId || SIN_SUCURSAL);
    req.perfil = perfil;
    if (!aplicarAlcance(req, res)) return;
    return next();
  } catch (err) {
    return next(err);
  }
}

/* ---------- Alcance de sucursal (regla global) ----------
   - Cajero: siempre su sucursal asignada (no depende de nada que envíe el cliente).
   - Administrador: la "Sucursal actual" del panel, enviada en la cabecera X-Sucursal-Activa.
     Sin cabecera o con "all" = vista global (puede ver todas o elegir una).
   Con alcance, canAccessSucursal() rechaza cualquier otra sucursal y los parámetros
   sucursalId de la petición se fijan a la sucursal del alcance (vacío/"all" → esa sucursal;
   otra distinta → 403). Así todas las rutas respetan la misma regla sin lógica propia. */
const SIN_SUCURSAL = '__sin_sucursal__'; // cajero sin sucursal asignada: no coincide con ninguna
const HEADER_SUCURSAL = 'x-sucursal-activa';

function sucursalDeContexto(req) {
  const v = String(req.headers[HEADER_SUCURSAL] || '').trim();
  return v && v !== 'all' ? v.slice(0, 80) : null;
}

function aplicarAlcance(req, res) {
  const alcance = req.perfil.alcance;
  if (!alcance) return true;
  const fuera = () => {
    res.status(403).json({ ok: false, message: 'Esa sucursal está fuera de la sucursal actual. Cambia a "Todas las sucursales" para consultarla.' });
    return false;
  };
  const q = req.query || {};
  const vq = q.sucursalId == null ? '' : String(q.sucursalId);
  if (!vq || vq === 'all') q.sucursalId = alcance;
  else if (vq !== alcance) return fuera();
  const b = req.body;
  if (b && typeof b === 'object' && !Array.isArray(b) && b.sucursalId != null && b.sucursalId !== '') {
    if (b.sucursalId === 'all') b.sucursalId = alcance;
    else if (String(b.sucursalId) !== alcance) return fuera();
  }
  return true;
}

/** true si el perfil tiene una sucursal fija (cajero o administrador en una sucursal específica). */
const tieneAlcance = (perfil) => Boolean(perfil?.alcance);

function requireAdmin(req, res, next) {
  if (!['admin', 'superadmin'].includes(req.perfil?.role)) {
    return res.status(403).json({ ok: false, message: 'Solo admin' });
  }
  return next();
}

/** Admin en vista global puede todo; con sucursal actual (o cajero) solo esa sucursal. */
function canAccessSucursal(perfil, sucursalId) {
  if (!perfil) return false;
  if (['admin', 'superadmin'].includes(perfil.role)) return !perfil.alcance || perfil.alcance === sucursalId;
  return perfil.sucursalId != null && perfil.sucursalId === sucursalId;
}

/** true si el id es una sucursal real y activa (no '', 'all' ni un texto de placeholder). */
async function esSucursalReal(id, db = pool) {
  const v = String(id ?? '').trim();
  if (!v || v === 'all') return false;
  const { rows } = await db.query('SELECT 1 FROM sucursales WHERE id = $1 AND activo', [v]);
  return rows.length > 0;
}

module.exports = { requireAuth, requireAdmin, canAccessSucursal, tieneAlcance, getPerfilByUid, signToken, esSucursalReal };
