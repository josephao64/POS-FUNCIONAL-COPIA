// Política de retención de comprobantes: el archivo se conserva 30 días y después se borra su contenido.
// La fila de `archivos` se queda (con eliminado_at) para poder avisar que el comprobante se eliminó;
// los datos del movimiento (compra, gasto, pago, liquidación) nunca se tocan.
const { pool } = require('../db/pool');

const DIAS_RETENCION = 30;
const CADA_MS = 6 * 60 * 60 * 1000; // revisa cada 6 horas

async function aplicarRetencion() {
  const { rowCount } = await pool.query(`UPDATE archivos SET data='\\x'::bytea, size_bytes=0, eliminado_at=now()
    WHERE retener AND eliminado_at IS NULL AND created_at < now() - make_interval(days => $1)`, [DIAS_RETENCION]);
  if (rowCount) console.log(`🗑️  Retención: ${rowCount} comprobante(s) de más de ${DIAS_RETENCION} días eliminados`);
  return rowCount;
}

function programarRetencion() {
  const correr = () => aplicarRetencion().catch((e) => console.error('❌ Retención de comprobantes:', e.message));
  setTimeout(correr, 30 * 1000).unref(); // poco después de arrancar (ya con migraciones aplicadas)
  setInterval(correr, CADA_MS).unref();
}

module.exports = { DIAS_RETENCION, aplicarRetencion, programarRetencion };
