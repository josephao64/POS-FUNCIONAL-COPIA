// backend/scripts/create-admin.js
// Crea (o actualiza la contraseña de) un administrador. Uso único para el primer acceso.
//   ADMIN_USERNAME='admin' ADMIN_PASSWORD='contraseña-larga' node scripts/create-admin.js
// Si el nombre de usuario ya existe, se vuelve admin, se habilita y se cambia su contraseña.
require('dotenv').config();
const { validarPassword, hashPassword } = require('../lib/password');
const { pool } = require('../db/pool');

async function main() {
  const username = String(process.env.ADMIN_USERNAME || process.env.ADMIN_NAME || '').trim();
  const password = String(process.env.ADMIN_PASSWORD || '');

  if (!username) throw new Error('ADMIN_USERNAME es requerido');
  const invalida = validarPassword(password);
  if (invalida) throw new Error(`ADMIN_PASSWORD: ${invalida}`);

  const hash = await hashPassword(password);
  let { rows } = await pool.query(
    `UPDATE usuarios SET role = 'admin', sucursal_id = NULL, disabled = false,
       password_hash = $2, failed_attempts = 0, locked_until = NULL,
       token_version = token_version + 1, password_changed_at = now(), updated_at = now()
     WHERE lower(username) = lower($1)
     RETURNING uid, username, role`,
    [username, hash]
  );
  if (!rows.length) {
    ({ rows } = await pool.query(
      `INSERT INTO usuarios (uid, username, email, email_lower, role, sucursal_id, disabled, password_hash, password_changed_at)
       VALUES (gen_random_uuid()::text, $1, NULL, NULL, 'admin', NULL, false, $2, now())
       RETURNING uid, username, role`,
      [username, hash]
    ));
  }
  console.log(`✅ Admin listo: ${rows[0].username} (uid ${rows[0].uid})`);
}

main()
  .catch((err) => {
    console.error('❌', err.message);
    process.exitCode = 1;
  })
  .finally(() => pool.end().catch(() => {}));
