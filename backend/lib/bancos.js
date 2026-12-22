// Movimientos bancarios compartidos por Bancos, Liquidaciones, Depósitos y pagos a proveedores.
// Cada movimiento generado por otro módulo guarda su origen; el índice único evita duplicados.

const TIPOS_MOV = {
  deposito_cierre: { naturaleza: 'entrada', nombre: 'Depósito de cierre' },
  deposito_manual: { naturaleza: 'entrada', nombre: 'Depósito manual' },
  otro_ingreso: { naturaleza: 'entrada', nombre: 'Otro ingreso' },
  pago_proveedor: { naturaleza: 'salida', nombre: 'Pago a proveedor' },
  pago_servicio: { naturaleza: 'salida', nombre: 'Pago de servicio' },
  transferencia: { naturaleza: 'salida', nombre: 'Transferencia' },
  otro_egreso: { naturaleza: 'salida', nombre: 'Otro egreso' },
};
const ORIGENES = { manual: 'Registro manual', liquidacion: 'Liquidación de cierre', deposito: 'Módulo Depósitos', pago: 'Pago a proveedor', transferencia: 'Transferencia entre cuentas', cierre_bancario: 'Ajuste de cierre bancario' };
const err = (status, message) => Object.assign(new Error(message), { status });

/** Cuenta activa y asociada a la sucursal (si se indica sucursal). */
async function cuentaValida(c, cuentaId, sucursalId) {
  const { rows: [cb] } = await c.query(`SELECT b.* FROM cuentas_bancarias b WHERE b.id=$1 AND b.activo
    AND ($2::text IS NULL OR EXISTS (SELECT 1 FROM cuenta_bancaria_sucursales s WHERE s.cuenta_id=b.id AND s.sucursal_id=$2))`, [cuentaId, sucursalId || null]);
  if (!cb) throw err(400, sucursalId ? 'La cuenta bancaria no está activa o no está asociada a esta sucursal' : 'Cuenta bancaria no encontrada o inactiva');
  return cb;
}

/** Último mes cerrado de la cuenta (primer día del mes) o null. */
async function ultimoMesCerrado(c, cuentaId) {
  const { rows: [r] } = await c.query('SELECT max(mes) AS mes FROM cierres_bancarios WHERE cuenta_id=$1', [cuentaId]);
  return r?.mes ? (r.mes instanceof Date ? r.mes.toISOString().slice(0, 10) : String(r.mes).slice(0, 10)) : null;
}

async function registrarMovimiento(c, m) {
  const t = TIPOS_MOV[m.tipo];
  if (!t) throw err(400, 'Tipo de movimiento inválido');
  // Un mes con cierre bancario ya no admite movimientos (salvo el ajuste del propio cierre).
  if (m.origen !== 'cierre_bancario') {
    const cerrado = await ultimoMesCerrado(c, m.cuentaId);
    if (cerrado && String(m.fecha).slice(0, 7) <= cerrado.slice(0, 7)) {
      throw err(409, `La cuenta tiene cerrado el mes ${cerrado.slice(5, 7)}/${cerrado.slice(0, 4)}: registra el movimiento con una fecha posterior.`);
    }
  }
  const { rows: [mov] } = await c.query(`INSERT INTO movimientos_bancarios(cuenta_id,fecha,naturaleza,tipo,descripcion,monto,referencia,sucursal_id,origen,origen_id,created_by)
    VALUES($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11) RETURNING *`,
    [m.cuentaId, m.fecha, t.naturaleza, m.tipo, m.descripcion || '', m.monto, m.referencia || '', m.sucursalId || null, m.origen || 'manual', m.origenId || null, m.actor]);
  return mov;
}

/** Anula el movimiento generado por un registro de otro módulo (al anular ese registro). */
async function anularPorOrigen(c, origen, origenId, actor, motivo) {
  await c.query(`UPDATE movimientos_bancarios SET estado='Anulado',anulado_por=$3,anulado_at=now(),anulado_motivo=$4
    WHERE origen=$1 AND origen_id=$2 AND estado='Registrado'`, [origen, origenId, actor, motivo || 'Anulado en el registro de origen']);
}

module.exports = { TIPOS_MOV, ORIGENES, cuentaValida, registrarMovimiento, anularPorOrigen, ultimoMesCerrado };
