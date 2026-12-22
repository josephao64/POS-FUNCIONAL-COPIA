BEGIN;

-- Preparación anticipada de recetas y subrecetas: costo del lote, consumo aplicado e idempotencia.
-- Aditiva: las columnas admiten las órdenes anteriores y las que registre el backend Node.
ALTER TABLE ordenes_produccion ADD COLUMN IF NOT EXISTS operacion_id TEXT;
ALTER TABLE ordenes_produccion ADD COLUMN IF NOT EXISTS costo_total NUMERIC(14,4) CHECK (costo_total >= 0);
ALTER TABLE ordenes_produccion ADD COLUMN IF NOT EXISTS costo_unitario NUMERIC(14,4) CHECK (costo_unitario >= 0);
ALTER TABLE ordenes_produccion ADD COLUMN IF NOT EXISTS consumo_snapshot JSONB NOT NULL DEFAULT '[]'::jsonb;

CREATE UNIQUE INDEX IF NOT EXISTS ordenes_produccion_operacion_uq
  ON ordenes_produccion (operacion_id) WHERE operacion_id IS NOT NULL;
CREATE INDEX IF NOT EXISTS ordenes_produccion_sucursal_fecha_idx
  ON ordenes_produccion (sucursal_id, created_at DESC);

COMMIT;
