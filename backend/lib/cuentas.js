// Reglas de cuentas por pagar y seguimientos. Funciones puras (sin BD) para poder probarlas.

const FECHA_RE = /^\d{4}-\d{2}-\d{2}$/;

/** Fecha de vencimiento = fecha del documento + días de crédito ('YYYY-MM-DD'). */
function calcularVencimiento(fecha, diasCredito) {
  if (!FECHA_RE.test(String(fecha || ''))) return null;
  const [y, m, d] = fecha.split('-').map(Number);
  const v = new Date(Date.UTC(y, m - 1, d + (Number(diasCredito) || 0)));
  return v.toISOString().slice(0, 10);
}

/**
 * Vencimiento válido de un documento nuevo: el explícito si el usuario lo escribió;
 * si no, el calculado con los días de crédito del proveedor; si el proveedor no tiene
 * días de crédito (0), vence el mismo día de la compra.
 */
function resolverVencimiento({ fecha, vencimientoExplicito, diasCredito }) {
  if (FECHA_RE.test(String(vencimientoExplicito || ''))) return { vencimiento: vencimientoExplicito, manual: true };
  return { vencimiento: calcularVencimiento(fecha, diasCredito), manual: false };
}

// Orden de atención: vencidos, hoy, próximos y al final los completados (historial).
const ORDEN = { Vencido: 0, Hoy: 1, Próximo: 2, Completado: 3 };

/** Clasifica un seguimiento según su fecha límite (días respecto a hoy) y si ya se completó. */
function clasificar({ diasParaVencer, completado }) {
  if (completado) return 'Completado';
  if (diasParaVencer == null) return 'Próximo';
  if (diasParaVencer < 0) return 'Vencido';
  if (diasParaVencer === 0) return 'Hoy';
  return 'Próximo';
}

function ordenarSeguimientos(items) {
  return [...items].sort((a, b) =>
    (ORDEN[a.estado] - ORDEN[b.estado]) ||
    ((a.diasParaVencer ?? 9999) - (b.diasParaVencer ?? 9999)) ||
    String(a.descripcion).localeCompare(String(b.descripcion), 'es'));
}

module.exports = { calcularVencimiento, resolverVencimiento, clasificar, ordenarSeguimientos };
