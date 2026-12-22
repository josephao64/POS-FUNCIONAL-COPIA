// Crea/actualiza las cuentas locales de demostración. Nunca apunta a producción.
// Uso: DATABASE_URL=... node scripts/seed-local-demo.js
require('dotenv').config();
const { URL } = require('url');
const { hashPassword } = require('../lib/password');
const { pool } = require('../db/pool');

const cuentas = [
  { uid: 'demo-superadmin', username: 'superadmin', role: 'superadmin', sucursalId: null, password: 'Temporal-Super-2026!' },
  { uid: 'demo-admin', username: 'admin', role: 'admin', sucursalId: null, password: 'Temporal-Admin-2026!' },
  { uid: 'demo-cajero', username: 'cajero', role: 'viewer', sucursalId: 'que-taco-1', password: 'Temporal-Cajero-2026!' },
];

async function main() {
  const raw = process.env.DATABASE_URL;
  if (!raw) throw new Error('Falta DATABASE_URL.');
  const url = new URL(raw);
  if (!['localhost', '127.0.0.1', '::1', 'postgres', 'taqueria-local-postgres-1'].includes(url.hostname)) {
    throw new Error('Carga cancelada: este script solo permite la base de datos local.');
  }

  await pool.query(`ALTER TABLE usuarios DROP CONSTRAINT IF EXISTS usuarios_role_check`);
  await pool.query(`ALTER TABLE usuarios ADD CONSTRAINT usuarios_role_check CHECK (role IN ('superadmin','admin','viewer'))`);

  for (const cuenta of cuentas) {
    const hash = await hashPassword(cuenta.password);
    await pool.query(`INSERT INTO usuarios
      (uid,username,email,email_lower,role,sucursal_id,disabled,password_hash,password_changed_at,must_change_password)
      VALUES($1,$2,NULL,NULL,$3,$4,false,$5,now(),true)
      ON CONFLICT(uid) DO UPDATE SET username=EXCLUDED.username,role=EXCLUDED.role,
        sucursal_id=EXCLUDED.sucursal_id,disabled=false,password_hash=EXCLUDED.password_hash,
        password_changed_at=now(),must_change_password=true,failed_attempts=0,locked_until=NULL`,
    [cuenta.uid, cuenta.username, cuenta.role, cuenta.sucursalId, hash]);
  }
  console.log('Cuentas locales de demostración listas.');
}

main().catch((err) => {
  console.error(`Error preparando cuentas locales: ${err.message}`);
  process.exitCode = 1;
}).finally(() => pool.end().catch(() => {}));
