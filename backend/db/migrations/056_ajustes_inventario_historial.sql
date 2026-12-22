-- Aditiva: agrega trazabilidad de existencias antes/después e idempotencia para ajustes sin alterar históricos.
BEGIN;
ALTER TABLE inventario_movimientos ADD COLUMN IF NOT EXISTS existencia_anterior NUMERIC(14,3);
ALTER TABLE inventario_movimientos ADD COLUMN IF NOT EXISTS existencia_posterior NUMERIC(14,3);
ALTER TABLE inventario_movimientos ADD COLUMN IF NOT EXISTS operacion_id TEXT;
DO $$
BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'inventario_movimientos_existencia_posterior_check') THEN
    ALTER TABLE inventario_movimientos
      ADD CONSTRAINT inventario_movimientos_existencia_posterior_check
      CHECK (existencia_posterior IS NULL OR existencia_posterior >= 0);
  END IF;
END $$;
CREATE UNIQUE INDEX IF NOT EXISTS inventario_movimientos_operacion_id_uq
  ON inventario_movimientos (operacion_id)
  WHERE operacion_id IS NOT NULL;
CREATE INDEX IF NOT EXISTS inventario_movimientos_ajustes_fecha_idx
  ON inventario_movimientos (sucursal_id, created_at DESC)
  WHERE tipo = 'Ajuste';
COMMIT;
