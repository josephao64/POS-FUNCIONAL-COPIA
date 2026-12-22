BEGIN;

ALTER TABLE productos
  ADD COLUMN IF NOT EXISTS tiempo_estimado_minutos INTEGER
  CHECK (tiempo_estimado_minutos IS NULL OR (tiempo_estimado_minutos >= 1 AND tiempo_estimado_minutos <= 1440));

ALTER TABLE comandas
  ADD COLUMN IF NOT EXISTS en_proceso_at TIMESTAMPTZ;

UPDATE comandas
SET en_proceso_at = updated_at
WHERE estado IN ('En proceso', 'Listo para entregar', 'Completado')
  AND en_proceso_at IS NULL;

ALTER TABLE comanda_items
  ADD COLUMN IF NOT EXISTS tiempo_estimado_minutos INTEGER
  CHECK (tiempo_estimado_minutos IS NULL OR (tiempo_estimado_minutos >= 1 AND tiempo_estimado_minutos <= 1440));

COMMIT;
