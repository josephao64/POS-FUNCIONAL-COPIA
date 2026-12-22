-- 011: tipo de seguimiento de las actividades de la agenda.
--   fecha            → como hasta ahora (fecha, horas, alerta, repetición).
--   hasta_completar  → sigue pendiente aunque pase la fecha, hasta que alguien la marque como completada.
-- Incremental: no borra datos; las actividades existentes quedan "por fecha y hora".
BEGIN;
ALTER TABLE tareas ADD COLUMN IF NOT EXISTS seguimiento TEXT NOT NULL DEFAULT 'fecha';
DO $$ BEGIN IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname='tareas_seguimiento_valido') THEN
  ALTER TABLE tareas ADD CONSTRAINT tareas_seguimiento_valido CHECK (seguimiento IN ('fecha','hasta_completar'));
END IF; END $$;
-- Quién la completó (la fecha y hora ya se guardan en completado_at).
ALTER TABLE tareas ADD COLUMN IF NOT EXISTS completado_por JSONB;
CREATE INDEX IF NOT EXISTS tareas_hasta_completar_idx ON tareas(seguimiento, estado) WHERE seguimiento = 'hasta_completar';
COMMIT;
