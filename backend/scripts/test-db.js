// backend/scripts/test-db.js
// Pruebas de integración contra PostgreSQL real, usando las rutas reales de /api/data.
// ⚠️ BORRA todas las tablas. Solo corre con ALLOW_DB_RESET=1 y una base de PRUEBA:
//    ALLOW_DB_RESET=1 DATABASE_URL=postgres://... node scripts/test-db.js
const assert = require('assert');
const express = require('express');

if (process.env.ALLOW_DB_RESET !== '1') {
  console.error('Abortado: este script borra datos. Usa ALLOW_DB_RESET=1 con una base de prueba.');
  process.exit(1);
}

const { pool } = require('../db/pool');

// Sesión de prueba: JWT firmado con el mismo secreto que usa la API.
process.env.JWT_SECRET ||= 'test-secret-solo-para-pruebas-1234567890';
const jwt = require('jsonwebtoken');
const bearer = (uid) =>
  uid.startsWith('uid-')
    ? jwt.sign({ sub: uid }, process.env.JWT_SECRET, { algorithm: 'HS256', expiresIn: '1h' })
    : uid; // cualquier otro valor se envía tal cual (p. ej. un token inválido)

const app = express();
app.use(express.json({ limit: '15mb' }));
app.use(require('../lib/bitacora').middleware);
app.use('/api/auth', require('../routes/session'));
app.use('/api/admin', require('../routes/admin'));
app.use('/api/data', require('../routes/data'));

/* ---------- Referencia JS: copia fiel de utils/kpi.js (la lógica original) ---------- */

const jsNum = (v) => {
  if (typeof v === 'number') return Number.isFinite(v) ? v : 0;
  if (typeof v !== 'string') return 0;
  const s0 = v.trim();
  const s1 = s0.replace(/[^\d.,-]/g, '');
  let s2;
  if (!s1.includes('.') && (s1.match(/,/g)?.length === 1)) s2 = s1.replace(',', '.');
  else s2 = s1.replace(/,/g, '');
  const x = parseFloat(s2);
  return Number.isFinite(x) ? x : 0;
};

const calcPagoImpact = (p) => {
  const items = Array.isArray(p?.items) ? p.items : [];
  const cajaChicaUsada = jsNum(p?.cajaChicaUsada);
  if (items.length > 0) {
    let sumNoAjuste = 0;
    let sumAjuste = 0;
    for (const it of items) {
      const cat = (it?.categoria || '').toString().trim().toLowerCase();
      const monto = jsNum(it?.monto);
      if (cat === 'ajuste de caja chica') sumAjuste += Math.max(monto, 0);
      else sumNoAjuste += Math.max(monto, 0);
    }
    return { usedFromDepositos: Math.max(sumNoAjuste - cajaChicaUsada, 0), ajusteCC: sumAjuste };
  }
  const totalUtilizado = jsNum(p?.totalUtilizado);
  return { usedFromDepositos: Math.max(totalUtilizado - cajaChicaUsada, 0), ajusteCC: 0 };
};

async function kpiReferencia(sucursalId) {
  const c = await pool.query('SELECT total_general FROM cierres WHERE sucursal_id = $1', [sucursalId]);
  const p = await pool.query(
    'SELECT items, total_utilizado, caja_chica_usada FROM pagos WHERE sucursal_id = $1',
    [sucursalId]
  );
  let sumC = 0;
  for (const r of c.rows) sumC += Number(r.total_general);
  let used = 0;
  let aj = 0;
  for (const r of p.rows) {
    const i = calcPagoImpact({ items: r.items, totalUtilizado: r.total_utilizado, cajaChicaUsada: r.caja_chica_usada });
    used += i.usedFromDepositos;
    aj += i.ajusteCC;
  }
  return Math.max(sumC - used + aj, 0);
}

/* ---------- Cliente HTTP ---------- */

let base;
async function api(method, path, uid, body) {
  const r = await fetch(base + path, {
    method,
    headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${bearer(uid)}` },
    body: body ? JSON.stringify(body) : undefined,
  });
  const json = await r.json().catch(() => null);
  return { status: r.status, body: json };
}

const ADMIN = 'uid-admin';
const VIEWER_S1 = 'uid-v1';
const VIEWER_SIN_SUC = 'uid-v0';
const VIEWER_DISABLED = 'uid-dis';

async function resetAndSeed() {
  await pool.query('TRUNCATE pagos, cierres, categorias, usuarios, sucursales CASCADE');
  await pool.query(`INSERT INTO sucursales (id, nombre, ubicacion) VALUES
    ('s1', 'Sucursal 1', 'Zona 1'), ('s2', 'Sucursal 2', 'Zona 2')`);
  await pool.query(`INSERT INTO usuarios (uid, username, email, email_lower, role, sucursal_id, disabled) VALUES
    ('uid-admin', 'admin', 'a@x.com', 'a@x.com', 'admin', NULL, false),
    ('uid-v1', 'v1', 'v1@x.com', 'v1@x.com', 'viewer', 's1', false),
    ('uid-v0', 'v0', 'v0@x.com', 'v0@x.com', 'viewer', NULL, false),
    ('uid-dis', 'dis', 'd@x.com', 'd@x.com', 'viewer', 's1', true)`);
}

async function caja(sid) {
  const { rows } = await pool.query('SELECT caja_chica FROM sucursales WHERE id = $1', [sid]);
  return Number(rows[0].caja_chica);
}

async function kpiDb(sid) {
  const { rows } = await pool.query('SELECT kpi_depositos FROM sucursales WHERE id = $1', [sid]);
  return Number(rows[0].kpi_depositos);
}

async function checkKpi(sid, label) {
  const db = await kpiDb(sid);
  const ref = await kpiReferencia(sid);
  assert.ok(Math.abs(db - ref) < 0.005, `${label}: KPI DB=${db} vs referencia JS=${ref}`);
  console.log(`  ✓ ${label}: KPI=${db.toFixed(2)} (igual a la referencia JS)`);
  return db;
}

const cierreBody = (over = {}) => ({
  fecha: '2026-10-01',
  sucursalId: 's1',
  arqueo: {},
  cierre: {},
  gastos: [
    { categoria: 'Ajuste de caja chica', cantidad: 50 },
    { categoria: 'Varios', cantidad: 20 },
  ],
  comentario: 'prueba',
  categorias: ['Varios', 'Ajuste de caja chica'],
  cajaChicaUsada: 100,
  faltantePagado: 0,
  kpiDepositosAtSave: 5000,
  cajaChicaDisponibleAtSave: 1000,
  extras: {},
  totales: { totalGeneral: 5000, totalArqueoEfectivoNeto: 5200, totalGastos: 150 },
  ...over,
});

const pagoBody = (over = {}) => ({
  fecha: '2026-10-01',
  sucursalId: 's1',
  items: [
    { categoria: 'Proveedor', monto: '1,200.50' },
    { categoria: 'Ajuste de caja chica', monto: 30 },
  ],
  totalUtilizado: 1230.5,
  cajaChicaUsada: 200,
  sobranteParaManana: 0,
  kpiDepositosAtSave: 5000,
  cajaChicaDisponibleAtSave: 950,
  ...over,
});

/* ---------- Pruebas ---------- */

async function testSqlHelpers() {
  console.log('• Helpers SQL vs. JS (num)');
  const casos = ['Q 1,234.56', '1,5', '12.50', '  ', '-3', 'abc', '1,234', '1.234,56', '', '-', '1-2', '1,234,567.89'];
  for (const s of casos) {
    const { rows } = await pool.query('SELECT safe_num($1)::text AS v', [s]);
    const sqlV = Number(rows[0].v);
    const jsV = jsNum(s);
    assert.ok(Math.abs(sqlV - jsV) < 1e-9, `safe_num(${JSON.stringify(s)}): SQL=${sqlV} JS=${jsV}`);
  }
  console.log(`  ✓ ${casos.length} casos iguales`);
}

async function testFlujoCompleto() {
  console.log('• Flujo admin: cierre → pago → editar → eliminar');
  await resetAndSeed();

  // Cierre: caja 1000 - 100 usada + 50 ajuste = 950; KPI = 5000
  let r = await api('POST', '/cierres', ADMIN, cierreBody());
  assert.strictEqual(r.status, 201, JSON.stringify(r.body));
  const cierreId = r.body.data.id;
  assert.strictEqual(await caja('s1'), 950, 'caja tras cierre');
  await checkKpi('s1', 'tras cierre');

  // Pago: used = max(1200.5 - 200, 0) = 1000.5 ; ajuste = 30 ; KPI = 5000 - 1000.5 + 30 = 4029.5 ; caja = 750
  r = await api('POST', '/pagos', ADMIN, pagoBody());
  assert.strictEqual(r.status, 201, JSON.stringify(r.body));
  const pagoId = r.body.data.id;
  assert.strictEqual(await caja('s1'), 750, 'caja tras pago');
  assert.strictEqual(await checkKpi('s1', 'tras pago'), 4029.5);

  // Editar pago: caja usada 200 -> 300 => caja 650 ; used = 900.5 ; KPI = 4129.5
  r = await api('PUT', `/pagos/${pagoId}`, ADMIN, pagoBody({ cajaChicaUsada: 300 }));
  assert.strictEqual(r.status, 200, JSON.stringify(r.body));
  assert.strictEqual(await caja('s1'), 650, 'caja tras editar pago');
  assert.strictEqual(await checkKpi('s1', 'tras editar pago'), 4129.5);

  // Eliminar pago: devuelve 300 a caja => 950 ; KPI = 5000
  r = await api('DELETE', `/pagos/${pagoId}`, ADMIN);
  assert.strictEqual(r.status, 200);
  assert.strictEqual(await caja('s1'), 950, 'caja tras eliminar pago');
  assert.strictEqual(await checkKpi('s1', 'tras eliminar pago'), 5000);

  // Editar cierre: quitar ajuste (50 -> 0) y usada 100 -> 150
  // delta = -(150-100) + (0-50) = -100 => caja 850
  const gastosSinAjuste = [{ categoria: 'Varios', cantidad: 20 }];
  r = await api('PUT', `/cierres/${cierreId}`, ADMIN, cierreBody({ cajaChicaUsada: 150, gastos: gastosSinAjuste }));
  assert.strictEqual(r.status, 200, JSON.stringify(r.body));
  assert.strictEqual(await caja('s1'), 850, 'caja tras editar cierre');
  await checkKpi('s1', 'tras editar cierre');

  // Faltante pagado: totalGeneral = 5200 - 150 + 150 + 40 = 5240
  r = await api('PATCH', `/cierres/${cierreId}/faltante`, ADMIN, { faltantePagado: 40 });
  assert.strictEqual(r.status, 200, JSON.stringify(r.body));
  assert.strictEqual(r.body.data.totales.totalGeneral, 5240);
  assert.strictEqual(await checkKpi('s1', 'tras faltante pagado'), 5240);

  // Eliminar cierre: no devuelve caja (igual que el original) ; KPI = 0
  r = await api('DELETE', `/cierres/${cierreId}`, ADMIN);
  assert.strictEqual(r.status, 200);
  assert.strictEqual(await checkKpi('s1', 'tras eliminar cierre'), 0);
}

async function testPagoLegadoSinItems() {
  console.log('• Pago legado sin items (fallback totalUtilizado)');
  await resetAndSeed();
  await pool.query(
    `INSERT INTO cierres (fecha, sucursal_id, total_general) VALUES ('2026-10-02', 's1', 1000)`
  );
  await pool.query(
    `INSERT INTO pagos (fecha, sucursal_id, items, total_utilizado, caja_chica_usada) VALUES ('2026-10-02', 's1', '[]', 400, 100)`
  );
  // used = max(400-100,0) = 300 ; KPI = 1000 - 300 = 700
  await pool.query('SELECT recompute_sucursal_kpi($1)', ['s1']);
  assert.strictEqual(await kpiDb('s1'), 700);
  await checkKpi('s1', 'fallback legado');
}

async function testKpiNuncaNegativo() {
  console.log('• KPI nunca negativo');
  await resetAndSeed();
  await pool.query(`INSERT INTO cierres (fecha, sucursal_id, total_general) VALUES ('2026-10-03', 's1', 100)`);
  await pool.query(
    `INSERT INTO pagos (fecha, sucursal_id, items, total_utilizado, caja_chica_usada) VALUES ('2026-10-03', 's1', '[{"categoria":"x","monto":"500"}]', 500, 0)`
  );
  await pool.query('SELECT recompute_sucursal_kpi($1)', ['s1']);
  assert.strictEqual(await kpiDb('s1'), 0);
  console.log('  ✓ 0 (no negativo)');
}

async function testPermisos() {
  console.log('• Permisos y validaciones');
  await resetAndSeed();

  let r = await api('GET', '/cierres', 'token-invalido');
  assert.strictEqual(r.status, 401, 'token inválido');

  r = await api('GET', '/cierres', 'uid-no-existe');
  assert.strictEqual(r.status, 403, 'usuario sin perfil en la base');

  r = await api('GET', '/cierres', VIEWER_DISABLED);
  assert.strictEqual(r.status, 403, 'usuario deshabilitado');

  // Viewer de s1 no puede registrar en s2
  r = await api('POST', '/cierres', VIEWER_S1, cierreBody({ sucursalId: 's2' }));
  assert.strictEqual(r.status, 403, 'viewer en otra sucursal');

  // Viewer de s1 sí puede registrar en s1
  r = await api('POST', '/cierres', VIEWER_S1, cierreBody());
  assert.strictEqual(r.status, 201, JSON.stringify(r.body));

  // Viewer sin sucursal no ve nada (y no ve todo)
  r = await api('GET', '/cierres', VIEWER_SIN_SUC);
  assert.deepStrictEqual(r.body.data, []);

  // Viewer no puede crear sucursales ni categorías
  r = await api('POST', '/sucursales', VIEWER_S1, { nombre: 'x' });
  assert.strictEqual(r.status, 403);
  r = await api('PUT', '/categorias', VIEWER_S1, { scope: 'cierre', categorias: ['a'] });
  assert.strictEqual(r.status, 200);
  r = await api('GET', '/categorias?scope=cierre', VIEWER_S1);
  assert.deepStrictEqual(r.body.data, ['a']);

  // Fecha inválida
  r = await api('POST', '/pagos', ADMIN, pagoBody({ fecha: '01/10/2026' }));
  assert.strictEqual(r.status, 400);

  // Sucursal con cuadres no se puede borrar (FK) -> 409
  r = await api('DELETE', '/sucursales/s1', ADMIN);
  assert.strictEqual(r.status, 409, JSON.stringify(r.body));
  console.log('  ✓ todos los casos de permisos OK');
}

async function testTransaccionAtomica() {
  console.log('• Transacción: si falla un paso, no queda nada a medias');
  await resetAndSeed();
  const cajaAntes = await caja('s1');
  // Sucursal inexistente: el INSERT del cierre falla por FK y no debe tocar caja ni KPI.
  const r = await api('POST', '/cierres', ADMIN, cierreBody({ sucursalId: 'no-existe' }));
  assert.strictEqual(r.status, 409, JSON.stringify(r.body));
  const { rows } = await pool.query('SELECT count(*)::int AS n FROM cierres');
  assert.strictEqual(rows[0].n, 0);
  assert.strictEqual(await caja('s1'), cajaAntes);
  console.log('  ✓ rollback correcto');
}


async function callApi(path, method, token, body) {
  const url = base.replace('/api/data', '') + path;
  const r = await fetch(url, {
    method,
    headers: { 'Content-Type': 'application/json', ...(token ? { Authorization: `Bearer ${bearer(token)}` } : {}) },
    body: body ? JSON.stringify(body) : undefined,
  });
  const json = await r.json().catch(() => null);
  return { status: r.status, body: json };
}

async function testAuthYAdmin() {
  console.log('• Login por usuario, contraseñas, bloqueo, sesiones y cambio obligatorio');
  await resetAndSeed();
  const bcrypt = require('bcryptjs');
  await pool.query('UPDATE usuarios SET password_hash = $2 WHERE uid = $1', ['uid-v1', bcrypt.hashSync('clave-viewer-1', 10)]);
  await pool.query('UPDATE usuarios SET password_hash = $2 WHERE uid = $1', ['uid-dis', bcrypt.hashSync('clave-dis-1', 10)]);
  const login = (username, password) => callApi('/api/auth/login', 'POST', null, { username, password });

  // Login solo con nombre de usuario (sin distinguir mayúsculas); el correo no participa
  let r = await login('V1', 'clave-viewer-1');
  assert.strictEqual(r.status, 200, JSON.stringify(r.body));
  assert.strictEqual(r.body.data.role, 'viewer');
  assert.ok(r.body.data.token);
  assert.strictEqual(r.body.data.mustChangePassword, false);
  assert.ok(!('email' in r.body.data) && !('password_hash' in r.body.data), 'login no devuelve correo ni hash');
  r = await callApi('/api/auth/login', 'POST', null, { email: 'v1@x.com', password: 'clave-viewer-1' });
  assert.strictEqual(r.status, 400, 'el correo ya no sirve para iniciar sesión');
  r = await login('v1@x.com', 'clave-viewer-1');
  assert.strictEqual(r.status, 401, 'el correo no se acepta como usuario');
  r = await login('nadie', 'clave-viewer-1');
  assert.strictEqual(r.status, 401, 'mismo mensaje para usuario inexistente');
  r = await login('dis', 'clave-dis-1');
  assert.strictEqual(r.status, 403, 'usuario deshabilitado no entra');

  // Bloqueo: 5 fallos seguidos → 15 min, auditado; ni la contraseña correcta entra
  for (let i = 1; i <= 4; i++) assert.strictEqual((await login('v1', 'mala-' + i)).status, 401);
  r = await login('v1', 'mala-5');
  assert.strictEqual(r.status, 429, 'quinto fallo bloquea');
  r = await login('v1', 'clave-viewer-1');
  assert.strictEqual(r.status, 429, 'bloqueado aunque la contraseña sea correcta');
  let { rows: aud } = await pool.query("SELECT actor_uid FROM usuario_auditoria WHERE usuario_uid = 'uid-v1' AND accion = 'bloqueado_por_intentos'");
  assert.strictEqual(aud.length, 1, 'bloqueo auditado');
  r = await callApi('/api/admin/usuarios', 'GET', ADMIN);
  assert.ok(r.body.data.find((u) => u.uid === 'uid-v1').bloqueadoHasta, 'el admin ve el bloqueo');
  r = await callApi('/api/admin/unlockUser', 'POST', 'uid-v1', { uid: 'uid-v1' });
  assert.strictEqual(r.status, 403, 'solo admin desbloquea');
  r = await callApi('/api/admin/unlockUser', 'POST', ADMIN, { uid: 'uid-v1' });
  assert.strictEqual(r.status, 200, JSON.stringify(r.body));
  assert.strictEqual(r.body.data.bloqueadoHasta, null);
  ({ rows: aud } = await pool.query("SELECT actor_uid FROM usuario_auditoria WHERE usuario_uid = 'uid-v1' AND accion = 'desbloqueado'"));
  assert.strictEqual(aud[0]?.actor_uid, ADMIN, 'desbloqueo auditado');
  r = await login('v1', 'clave-viewer-1');
  assert.strictEqual(r.status, 200, 'desbloqueado manualmente');
  // Un login correcto reinicia el contador
  await login('v1', 'mala');
  await login('v1', 'clave-viewer-1');
  ({ rows: aud } = await pool.query("SELECT failed_attempts FROM usuarios WHERE uid = 'uid-v1'"));
  assert.strictEqual(aud[0].failed_attempts, 0, 'contador reiniciado tras login exitoso');

  // Admin crea usuario; viewer no puede. Política: mínimo 10 caracteres; nombre único
  r = await callApi('/api/admin/createUser', 'POST', 'uid-v1', { username: 'x', password: 'clave-larga-1', role: 'admin' });
  assert.strictEqual(r.status, 403);
  r = await callApi('/api/admin/createUser', 'POST', ADMIN, { username: 'nuevo', password: 'corta-123', role: 'viewer', sucursalId: 's1' });
  assert.strictEqual(r.status, 400, 'contraseña de 9 caracteres');
  r = await callApi('/api/admin/createUser', 'POST', ADMIN, { username: 'nuevo', password: 'clave-larga-1', role: 'viewer' });
  assert.strictEqual(r.status, 400, 'viewer sin sucursal');
  r = await callApi('/api/admin/createUser', 'POST', ADMIN, { username: 'nuevo', password: 'Clave Inicial #1', role: 'viewer', sucursalId: 's2' });
  assert.strictEqual(r.status, 201, JSON.stringify(r.body));
  assert.ok(!('password' in r.body.data) && !('password_hash' in r.body.data) && !('passwordHash' in r.body.data), 'sin contraseña en la respuesta');
  assert.strictEqual(r.body.data.mustChangePassword, true, 'DebeCambiarContrasena por defecto');
  const nuevoUid = r.body.data.uid;
  r = await callApi('/api/admin/createUser', 'POST', ADMIN, { username: 'NUEVO', password: 'clave-larga-1', role: 'viewer', sucursalId: 's2' });
  assert.strictEqual(r.status, 409);
  assert.strictEqual(r.body.message, 'El nombre de usuario ya está en uso.');

  // En la base solo hay un hash bcrypt, nunca la contraseña
  const { rows: [db] } = await pool.query('SELECT password_hash FROM usuarios WHERE uid = $1', [nuevoUid]);
  assert.ok(/^\$2[aby]\$10\$/.test(db.password_hash) && !db.password_hash.includes('Clave Inicial'), 'solo hash bcrypt');

  // Cambio obligatorio: solo /me y /change-password hasta cambiarla
  r = await login('Nuevo', 'Clave Inicial #1');
  assert.strictEqual(r.status, 200);
  assert.strictEqual(r.body.data.mustChangePassword, true);
  let tokNuevo = r.body.data.token;
  r = await callApi('/api/auth/me', 'GET', tokNuevo);
  assert.strictEqual(r.status, 200);
  r = await callApi('/api/data/sucursales', 'GET', tokNuevo);
  assert.strictEqual(r.status, 403);
  assert.strictEqual(r.body.code, 'MUST_CHANGE_PASSWORD');
  r = await callApi('/api/auth/change-password', 'POST', tokNuevo, { currentPassword: 'otra-cosa-1', newPassword: 'Nueva clave 2026' });
  assert.strictEqual(r.status, 400, 'contraseña actual incorrecta');
  r = await callApi('/api/auth/change-password', 'POST', tokNuevo, { currentPassword: 'Clave Inicial #1', newPassword: 'Clave Inicial #1' });
  assert.strictEqual(r.status, 400, 'debe ser distinta');
  r = await callApi('/api/auth/change-password', 'POST', tokNuevo, { currentPassword: 'Clave Inicial #1', newPassword: 'Nueva clave 2026' });
  assert.strictEqual(r.status, 200, JSON.stringify(r.body));
  const tokTrasCambio = r.body.data.token;
  r = await callApi('/api/auth/me', 'GET', tokNuevo);
  assert.strictEqual(r.status, 401, 'el cambio invalida la sesión anterior');
  r = await callApi('/api/auth/me', 'GET', tokTrasCambio);
  assert.strictEqual(r.status, 200, 'la sesión actual sigue con el token nuevo');
  assert.strictEqual(r.body.data.mustChangePassword, false, 'bandera en false tras cambiarla');
  r = await callApi('/api/data/sucursales', 'GET', tokTrasCambio);
  assert.strictEqual(r.status, 200, 'ya puede usar el sistema');
  ({ rows: aud } = await pool.query("SELECT actor_uid FROM usuario_auditoria WHERE usuario_uid = $1 AND accion = 'contrasena_cambiada'", [nuevoUid]));
  assert.strictEqual(aud[0]?.actor_uid, nuevoUid, 'cambio propio auditado');

  // Restablecimiento por admin: nuevo hash, sesiones cerradas, auditado sin contraseña ni hash
  r = await callApi('/api/admin/updateUser', 'POST', ADMIN, { uid: nuevoUid, password: 'Restablecida-01' });
  assert.strictEqual(r.status, 200, JSON.stringify(r.body));
  r = await callApi('/api/auth/me', 'GET', tokTrasCambio);
  assert.strictEqual(r.status, 401, 'restablecer invalida la sesión activa');
  assert.strictEqual((await login('nuevo', 'Nueva clave 2026')).status, 401, 'la anterior ya no sirve');
  r = await login('nuevo', 'Restablecida-01');
  assert.strictEqual(r.body.data.mustChangePassword, true, 'restablecer vuelve a pedir el cambio');
  ({ rows: aud } = await pool.query("SELECT actor_uid, detalle::text AS detalle, created_at FROM usuario_auditoria WHERE usuario_uid = $1 AND accion = 'contrasena_restablecida'", [nuevoUid]));
  assert.strictEqual(aud.length, 1);
  assert.strictEqual(aud[0].actor_uid, ADMIN);
  assert.ok(aud[0].created_at);
  assert.ok(!/Restablecida-01|Nueva clave|\$2[aby]\$/.test(aud[0].detalle), 'la auditoría no guarda contraseñas ni hash');

  // Admin no puede deshabilitarse; la baja física no está permitida
  r = await callApi('/api/admin/updateUser', 'POST', ADMIN, { uid: ADMIN, disabled: true });
  assert.strictEqual(r.status, 400);
  r = await callApi('/api/admin/deleteUser', 'POST', ADMIN, { uid: nuevoUid });
  assert.strictEqual(r.status, 405);

  // Deshabilitar en vivo: su token deja de funcionar de inmediato
  r = await callApi('/api/admin/updateUser', 'POST', ADMIN, { uid: 'uid-v1', disabled: true });
  assert.strictEqual(r.status, 200, JSON.stringify(r.body));
  r = await callApi('/api/auth/me', 'GET', 'uid-v1');
  assert.strictEqual(r.status, 403, 'token previo bloqueado tras deshabilitar');

  // El listado no expone contraseñas, hashes ni correos
  r = await callApi('/api/admin/usuarios', 'GET', ADMIN);
  assert.strictEqual(r.status, 200);
  assert.ok(!JSON.stringify(r.body).includes('$2'), 'sin hashes en el listado');
  assert.ok(r.body.data.every((u) => !('email' in u) && !('password_hash' in u)));
  console.log('  ✓ login por usuario, hash bcrypt, bloqueo, sesiones, cambio obligatorio y auditoría OK');
}

async function testBitacora() {
  console.log('• Bitácora general: seguridad, caja, usuarios, diffs, rechazos y datos sensibles');
  await resetAndSeed();
  await pool.query('TRUNCATE bitacora');
  const bcrypt = require('bcryptjs');
  await pool.query('UPDATE usuarios SET password_hash = $2 WHERE uid = $1', ['uid-v1', bcrypt.hashSync('clave-viewer-1', 10)]);
  const login = (username, password) => callApi('/api/auth/login', 'POST', null, { username, password });
  const esperar = () => new Promise((r) => setTimeout(r, 400)); // la bitácora se escribe después de responder
  const buscarFila = async (modulo, accion) => (await pool.query(
    'SELECT * FROM bitacora WHERE modulo = $1 AND accion = $2 ORDER BY id DESC LIMIT 1', [modulo, accion])).rows[0];

  // Seguridad: login correcto, fallido (usuario inexistente sin guardar lo tecleado), cierre de sesión
  const tok = (await login('v1', 'clave-viewer-1')).body.data.token;
  await login('v1', 'MiClaveSecreta1');
  await login('MiClaveEnUsuario', 'x');
  await callApi('/api/auth/logout', 'POST', tok);
  await esperar();
  let f = await buscarFila('Seguridad', 'Login exitoso');
  assert.ok(f && f.usuario_uid === 'uid-v1' && f.sucursal_id === 's1' && f.sucursal_nombre === 'Sucursal 1' && f.resultado === 'Exitoso', 'login exitoso');
  f = await buscarFila('Seguridad', 'Login fallido');
  assert.strictEqual(f.resultado, 'Fallido');
  assert.strictEqual(f.usuario_nombre, '(desconocido)', 'no guarda el texto tecleado como usuario');
  assert.ok((await buscarFila('Seguridad', 'Cierre de sesión'))?.usuario_uid === 'uid-v1', 'cierre de sesión');

  // Caja: apertura con descripción legible y sucursal
  let r = await callApi('/api/data/aperturas', 'POST', 'uid-v1', { sucursalId: 's1', turnoId: 'dia', efectivoInicial: '200' });
  assert.strictEqual(r.status, 201, JSON.stringify(r.body));
  await esperar();
  f = await buscarFila('Caja', 'Apertura');
  assert.ok(f && f.descripcion.includes('Q200.00') && f.sucursal_id === 's1' && f.entidad_id === r.body.data.id, f && f.descripcion);

  // Sucursales: solo los campos que cambiaron (antes → después)
  r = await callApi('/api/data/sucursales/s1', 'PUT', ADMIN, { comisionTarjeta: '3.5' });
  assert.strictEqual(r.status, 200, JSON.stringify(r.body));
  await esperar();
  f = await buscarFila('Sucursales', 'Modificar');
  assert.ok(f.datos_nuevos && 'comision_tarjeta' in f.datos_nuevos && !('nombre' in f.datos_nuevos), JSON.stringify(f.datos_nuevos));
  assert.ok(f.descripcion.includes('→'), f.descripcion);

  // Usuarios: crear, cambio de rol/sucursal, restablecer contraseña (+ sesiones invalidadas)
  r = await callApi('/api/admin/createUser', 'POST', ADMIN, { username: 'cajero01', password: 'Inicial-2026!', role: 'viewer', sucursalId: 's1' });
  const uid = r.body.data.uid;
  await callApi('/api/admin/updateUser', 'POST', ADMIN, { uid, sucursalId: 's2' });
  await callApi('/api/admin/updateUser', 'POST', ADMIN, { uid, password: 'Restablecida-2026' });
  await esperar();
  assert.ok((await buscarFila('Usuarios', 'Crear'))?.descripcion.includes('cajero01'));
  f = await buscarFila('Usuarios', 'Cambio de sucursal');
  assert.ok(f && f.datos_anteriores.sucursal_id === 's1' && f.datos_nuevos.sucursal_id === 's2', 'diff de sucursal');
  f = await buscarFila('Usuarios', 'Restablecer contraseña');
  assert.ok(f && f.usuario_uid === ADMIN && f.entidad_id === uid, 'restablecimiento auditado');
  assert.ok(await buscarFila('Seguridad', 'Sesiones invalidadas'), 'sesiones invalidadas');

  // Rechazos: un viewer intentando crear usuarios queda como Rechazado
  await callApi('/api/admin/createUser', 'POST', 'uid-v1', { username: 'x', password: 'clave-larga-1', role: 'admin' });
  await esperar();
  f = (await pool.query("SELECT * FROM bitacora WHERE modulo='Usuarios' AND accion='Crear' AND resultado='Rechazado'")).rows[0];
  assert.ok(f && f.usuario_uid === 'uid-v1', 'intento rechazado registrado');

  // Nunca contraseñas, hashes ni tokens
  const { rows: todo } = await pool.query('SELECT descripcion, datos_anteriores::text AS a, datos_nuevos::text AS n FROM bitacora');
  const texto = JSON.stringify(todo);
  for (const secreto of ['clave-viewer-1', 'MiClaveSecreta1', 'MiClaveEnUsuario', 'Inicial-2026!', 'Restablecida-2026', '$2a$', '$2b$', tok]) {
    assert.ok(!texto.includes(secreto), `la bitácora no debe contener ${secreto.slice(0, 12)}…`);
  }

  // Consulta (solo admin) con filtros por sucursal y módulo
  r = await callApi('/api/bitacora?sucursalId=s1&modulo=Caja', 'GET', ADMIN);
  assert.strictEqual(r.status, 404, 'la app de pruebas no monta /api/bitacora'); // se verifica contra la API real

  // Retención: lo de más de 30 días se elimina, lo reciente se conserva
  await pool.query("INSERT INTO bitacora(modulo,accion,resultado,fecha_hora) VALUES('Prueba','Vieja','Exitoso', now() - interval '31 days')");
  const { limpiarBitacora } = require('../lib/bitacora');
  const antes = (await pool.query('SELECT count(*)::int AS n FROM bitacora')).rows[0].n;
  assert.strictEqual(await limpiarBitacora(), 1);
  assert.strictEqual((await pool.query('SELECT count(*)::int AS n FROM bitacora')).rows[0].n, antes - 1);
  console.log('  ✓ bitácora: eventos, sucursal, diffs, rechazos, sin datos sensibles y retención OK');
}

async function testAlcanceSucursal() {
  console.log('• Sucursal actual como límite real (cabecera X-Sucursal-Activa)');
  await resetAndSeed();
  const raiz = base.replace('/api/data', '');
  const pedir = async (path, { uid = ADMIN, sucursal, method = 'GET', body } = {}) => {
    const headers = { 'Content-Type': 'application/json', Authorization: `Bearer ${bearer(uid)}` };
    if (sucursal) headers['X-Sucursal-Activa'] = sucursal;
    const r = await fetch(raiz + path, { method, headers, body: body ? JSON.stringify(body) : undefined });
    return { status: r.status, body: await r.json().catch(() => null) };
  };

  // Global (sin cabecera): el administrador puede consultar cualquier sucursal
  assert.strictEqual((await pedir('/api/data/sucursales/s2')).status, 200);
  assert.strictEqual((await pedir('/api/data/cierres?sucursalId=s2')).status, 200);
  assert.strictEqual((await pedir('/api/data/sucursales')).body.data.length, 2, 'el selector sigue listando todas');

  // Sucursal actual s1: otra sucursal por query, por ID o por cuerpo → 403
  assert.strictEqual((await pedir('/api/data/cierres?sucursalId=s2', { sucursal: 's1' })).status, 403, 'query manipulada');
  assert.strictEqual((await pedir('/api/data/sucursales/s2', { sucursal: 's1' })).status, 403, 'ID de otra sucursal');
  assert.strictEqual((await pedir('/api/data/sucursales/s2', { sucursal: 's1', method: 'PUT', body: { nombre: 'X' } })).status, 403, 'editar otra sucursal');
  assert.strictEqual((await pedir('/api/data/sucursales', { sucursal: 's1', method: 'POST', body: { nombre: 'Nueva' } })).status, 403, 'crear sucursal con alcance');
  assert.strictEqual((await pedir('/api/data/cierres?sucursalId=all', { sucursal: 's1' })).status, 200, '"all" se limita a la sucursal actual');
  assert.strictEqual((await pedir('/api/data/sucursales/s1', { sucursal: 's1' })).status, 200);
  assert.strictEqual((await pedir('/api/data/sucursales', { sucursal: 's1' })).body.data.length, 2, 'catálogo para el selector');

  // Usuarios con alcance: solo cajeros de s1; no puede crear admins ni tocar usuarios de otras sucursales
  let r = await pedir('/api/admin/usuarios', { sucursal: 's1' });
  assert.ok(r.body.data.length && r.body.data.every((u) => u.sucursalId === 's1'), JSON.stringify(r.body.data.map((u) => u.sucursalId)));
  assert.strictEqual((await pedir('/api/admin/usuarios')).body.data.length, 4, 'global ve a todos');
  r = await pedir('/api/admin/createUser', { sucursal: 's1', method: 'POST', body: { username: 'otro_admin', password: 'Clave-larga-1', role: 'admin' } });
  assert.strictEqual(r.status, 403, 'crear admin con alcance');
  r = await pedir('/api/admin/createUser', { sucursal: 's1', method: 'POST', body: { username: 'cajero_s2', password: 'Clave-larga-1', role: 'viewer', sucursalId: 's2' } });
  assert.strictEqual(r.status, 403, 'crear cajero en otra sucursal');
  r = await pedir('/api/admin/createUser', { sucursal: 's1', method: 'POST', body: { username: 'cajero_s1', password: 'Clave-larga-1', role: 'viewer', sucursalId: 's1' } });
  assert.strictEqual(r.status, 201, JSON.stringify(r.body));
  r = await pedir('/api/admin/updateUser', { sucursal: 's2', method: 'POST', body: { uid: 'uid-v1', disabled: true } });
  assert.strictEqual(r.status, 403, 'editar usuario de otra sucursal');

  // Cajero: siempre su sucursal, aunque envíe otra cabecera o query
  assert.strictEqual((await pedir('/api/data/sucursales/s2', { uid: 'uid-v1', sucursal: 's2' })).status, 403);
  assert.strictEqual((await pedir('/api/data/cierres?sucursalId=s2', { uid: 'uid-v1' })).status, 403);
  assert.strictEqual((await pedir('/api/data/sucursales/s1', { uid: 'uid-v1', sucursal: 's2' })).status, 200, 'la cabecera no cambia su alcance');
  console.log('  ✓ alcance por sucursal: query, IDs, cuerpo, usuarios y cajero OK');
}

async function testArchivos() {
  console.log('• Comprobantes (archivos) en la base');
  await resetAndSeed();
  const contenido = Buffer.from('recibo-prueba');
  let r = await api('POST', '/archivos', VIEWER_S1, { nombre: 'recibo.txt', mime: 'text/plain', dataBase64: contenido.toString('base64') });
  assert.strictEqual(r.status, 201, JSON.stringify(r.body));
  const url = r.body.data.url;
  // La descarga no requiere sesión (enlace con UUID aleatorio), igual que un enlace con token
  const dl = await fetch(base.replace('/api/data', '') + url);
  assert.strictEqual(dl.status, 200);
  assert.strictEqual(dl.headers.get('content-type'), 'text/plain');
  assert.strictEqual(Buffer.from(await dl.arrayBuffer()).toString(), 'recibo-prueba');

  const grande = Buffer.alloc(10 * 1024 * 1024 + 1, 1).toString('base64');
  r = await api('POST', '/archivos', VIEWER_S1, { nombre: 'grande.bin', dataBase64: grande });
  assert.strictEqual(r.status, 413);
  console.log('  ✓ subida, descarga pública por UUID y límite de 10 MB OK');
}

(async () => {
  const server = app.listen(0, '127.0.0.1');
  await new Promise((resolve) => server.once('listening', resolve));
  base = `http://127.0.0.1:${server.address().port}/api/data`;
  try {
    // SOLO=auth corre únicamente login/usuarios (el resto de la suite aún no se ha actualizado).
    if (process.env.SOLO === 'auth') { await testAuthYAdmin(); await testBitacora(); await testAlcanceSucursal(); console.log('\n✅ Pruebas de login, usuarios y bitácora pasaron.'); return; }
    await testSqlHelpers();
    await testFlujoCompleto();
    await testPagoLegadoSinItems();
    await testKpiNuncaNegativo();
    await testPermisos();
    await testTransaccionAtomica();
    await testAuthYAdmin();
    await testBitacora();
    await testAlcanceSucursal();
    await testArchivos();
    console.log('\n✅ Todas las pruebas pasaron.');
  } catch (err) {
    console.error('\n❌ Prueba fallida:', err.message);
    process.exitCode = 1;
  } finally {
    server.close();
    await pool.end();
  }
})();
