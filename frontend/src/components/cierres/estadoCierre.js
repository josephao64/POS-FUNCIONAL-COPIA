// Estado de revisión de un cuadre, derivado de sus datos (no se guarda aparte).
export function estadoCierre(c) {
  const t = c.totales || {};
  if (c.estado === 'Corrección') return 'En corrección';
  if (t.efectivoEsperado == null || t.diferenciaCaja == null) return 'Por revisar';
  const d = Number(t.diferenciaCaja);
  if (Math.abs(d) < 0.005) return 'Cuadrado';
  return d < 0 ? 'Faltante' : 'Sobrante';
}

// Clase visual de cada estado (reutiliza los indicadores de ui.css).
export const claseEstado = { 'Por revisar': 'hoy', 'En corrección': 'parcial', Cuadrado: 'completado', Faltante: 'vencido', Sobrante: 'proximo' };
