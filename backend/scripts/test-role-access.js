// Verifica permisos contra el servicio local sin borrar datos ni abrir turnos.
const assert = require('node:assert/strict');
const base = process.env.TEST_API_URL || 'http://127.0.0.1:8080/api';
async function request(path, token, body) {
  const res = await fetch(base + path, { method: body ? 'POST' : 'GET', headers: {
    'Content-Type': 'application/json', ...(token ? { Authorization: `Bearer ${token}` } : {}),
  }, ...(body ? { body: JSON.stringify(body) } : {}) });
  return { status: res.status, body: await res.json() };
}
async function login(username, password, role) {
  assert.ok(password, `Falta contraseña para ${username}`);
  const r = await request('/auth/login', null, { username, password });
  assert.equal(r.status, 200, `Login de ${username}`);
  assert.equal(r.body.data.role, role);
  return r.body.data;
}
(async () => {
  const root = await login('superadmin', process.env.TEST_SUPER_PASSWORD, 'superadmin');
  const admin = await login('admin', process.env.TEST_ADMIN_PASSWORD, 'admin');
  const cajero = await login('cajero', process.env.TEST_CAJERO_PASSWORD, 'viewer');
  assert.equal((await request('/admin/usuarios', root.token)).status, 200);
  const users = await request('/admin/usuarios', admin.token);
  assert.equal(users.status, 200);
  assert.ok(users.body.data.every(u => u.role !== 'superadmin'));
  assert.equal((await request('/admin/updateUser', admin.token, { uid: root.uid, disabled: false })).status, 403);
  assert.equal((await request('/admin/createUser', admin.token, { role: 'superadmin' })).status, 403);
  assert.equal((await request('/data/sucursales/que-taco-2', admin.token)).status, 403);
  assert.equal((await request('/data/sucursales/que-taco-1', admin.token)).status, 200);
  const branches = await request('/data/sucursales', admin.token);
  assert.deepEqual(branches.body.data.map(s => s.id), ['que-taco-1']);
  assert.equal((await request('/admin/usuarios', cajero.token)).status, 403);
  assert.equal((await request('/data/sucursales/que-taco-2', cajero.token)).status, 403);
  assert.equal((await request('/data/sucursales/que-taco-1', cajero.token)).status, 200);
  assert.equal((await request('/pos/contexto', cajero.token)).status, 200);
  assert.equal((await request('/pos/contexto', root.token)).status, 200);
  assert.equal((await request('/pos/contexto', admin.token)).status, 403);
  assert.equal((await request('/data/aperturas/activas', cajero.token)).status, 200);
  console.log('OK: tres roles, acceso a caja, aislamiento por sucursal y protección de superadmin.');
})().catch(e => { console.error(e.message); process.exitCode = 1; });
