// backend/db/pool.js
const { Pool } = require('pg');

// DATABASE_URL, ej: postgres://user:pass@host:5432/taqueria
// SSL: pon PGSSL=true si el servidor exige SSL (p. ej. proveedor administrado)
const pool = new Pool({
  connectionString: process.env.DATABASE_URL,
  ssl: process.env.PGSSL === 'true' ? { rejectUnauthorized: false } : undefined,
  max: Number(process.env.PG_POOL_MAX || 10),
});

pool.on('error', (err) => {
  console.error('❌ Error inesperado en el pool de PostgreSQL:', err.message);
});

/** Ejecuta fn(client) dentro de una transacción. Hace ROLLBACK si falla. */
async function withTx(fn) {
  const client = await pool.connect();
  try {
    await client.query('BEGIN');
    const result = await fn(client);
    await client.query('COMMIT');
    return result;
  } catch (err) {
    await client.query('ROLLBACK').catch(() => {});
    throw err;
  } finally {
    client.release();
  }
}

module.exports = { pool, withTx };
