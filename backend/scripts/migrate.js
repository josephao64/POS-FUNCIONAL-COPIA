// backend/scripts/migrate.js
// Aplica en orden las migraciones de db/migrations/*.sql que aún no estén registradas en
// schema_migrations. Nunca borra la base: cada migración es incremental e idempotente
// (IF NOT EXISTS, etc.), así que también es segura sobre una base creada desde schema.sql.
// El contenedor de la API la ejecuta al iniciar; manual: npm run db:upgrade
require('dotenv').config();
const fs = require('fs');
const path = require('path');
const { pool } = require('../db/pool');

const DIR = path.join(__dirname, '..', 'db', 'migrations');

async function main() {
  await pool.query(`CREATE TABLE IF NOT EXISTS schema_migrations (
    nombre TEXT PRIMARY KEY,
    applied_at TIMESTAMPTZ NOT NULL DEFAULT now()
  )`);
  const { rows } = await pool.query('SELECT nombre FROM schema_migrations');
  const aplicadas = new Set(rows.map((r) => r.nombre));
  const pendientes = fs.readdirSync(DIR).filter((f) => f.endsWith('.sql')).sort().filter((f) => !aplicadas.has(f));

  for (const nombre of pendientes) {
    const sql = fs.readFileSync(path.join(DIR, nombre), 'utf8');
    // Cada archivo maneja su propio BEGIN/COMMIT; si falla, se detiene y no se registra.
    await pool.query(sql);
    await pool.query('INSERT INTO schema_migrations(nombre) VALUES ($1)', [nombre]);
    console.log(`✅ Migración aplicada: ${nombre}`);
  }
  if (!pendientes.length) console.log('✅ Base de datos al día (sin migraciones pendientes)');
}

main()
  .then(() => pool.end())
  .catch(async (err) => {
    console.error('❌ Error aplicando migraciones:', err.message);
    await pool.end().catch(() => {});
    process.exit(1);
  });
