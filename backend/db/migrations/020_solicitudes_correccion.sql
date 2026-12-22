-- 020: solicitudes de corrección de un cierre (el cajero pide reabrirlo; el administrador aprueba o rechaza).
--   Pendiente → Aprobada (el cierre pasa a 'Corrección') → Corregida (el cajero guardó y el cierre vuelve a 'Cerrado')
--   Pendiente → Rechazada (el cierre sigue cerrado).
-- Cada paso también queda en cierre_eventos (historial del cierre). Incremental: no borra datos.
BEGIN;
CREATE TABLE IF NOT EXISTS solicitudes_correccion (
  id TEXT PRIMARY KEY DEFAULT gen_random_uuid()::text,
  cierre_id TEXT NOT NULL REFERENCES cierres(id),
  sucursal_id TEXT NOT NULL REFERENCES sucursales(id),
  motivo TEXT NOT NULL,
  estado TEXT NOT NULL DEFAULT 'Pendiente' CHECK (estado IN ('Pendiente','Aprobada','Rechazada','Corregida')),
  solicitado_por JSONB NOT NULL,
  solicitado_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  respondido_por JSONB,
  respondido_at TIMESTAMPTZ,
  comentario_respuesta TEXT NOT NULL DEFAULT '',
  corregido_por JSONB,
  corregido_at TIMESTAMPTZ,
  cambios JSONB
);
CREATE INDEX IF NOT EXISTS solicitudes_correccion_cierre_idx ON solicitudes_correccion(cierre_id, solicitado_at);
CREATE INDEX IF NOT EXISTS solicitudes_correccion_pendientes_idx ON solicitudes_correccion(sucursal_id) WHERE estado = 'Pendiente';
-- Una sola solicitud abierta (pendiente o aprobada sin corregir) por cierre.
CREATE UNIQUE INDEX IF NOT EXISTS solicitudes_correccion_abierta_unica ON solicitudes_correccion(cierre_id) WHERE estado IN ('Pendiente','Aprobada');
COMMIT;
