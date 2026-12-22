BEGIN;

-- 1. Auditoría de anulación en pos_ventas (aditivo, conserva todos los históricos existentes)
ALTER TABLE pos_ventas
    ADD COLUMN IF NOT EXISTS anulada_at timestamptz,
    ADD COLUMN IF NOT EXISTS anulada_por text REFERENCES usuarios(uid),
    ADD COLUMN IF NOT EXISTS anulada_por_nombre text NOT NULL DEFAULT '',
    ADD COLUMN IF NOT EXISTS anulada_motivo text NOT NULL DEFAULT '';

-- 2. Destino por ítem al anular (Merma vs Devolucion)
ALTER TABLE pos_venta_items
    ADD COLUMN IF NOT EXISTS destino_anulacion text,
    ADD COLUMN IF NOT EXISTS motivo_anulacion text NOT NULL DEFAULT '',
    ADD COLUMN IF NOT EXISTS anulado_at timestamptz,
    ADD COLUMN IF NOT EXISTS anulado_por text REFERENCES usuarios(uid);

ALTER TABLE pos_venta_items
    DROP CONSTRAINT IF EXISTS pos_venta_items_destino_anulacion_check;
ALTER TABLE pos_venta_items
    ADD CONSTRAINT pos_venta_items_destino_anulacion_check
    CHECK (destino_anulacion IS NULL OR destino_anulacion IN ('Merma', 'Devolucion'));

-- 3. Permitir tipo 'Merma' en inventario_movimientos para Kardex e historial de mermas
ALTER TABLE inventario_movimientos
    DROP CONSTRAINT IF EXISTS inventario_movimientos_tipo_check;
ALTER TABLE inventario_movimientos
    ADD CONSTRAINT inventario_movimientos_tipo_check
    CHECK (tipo IN ('Apertura', 'Compra', 'Venta', 'Ajuste', 'Devolucion', 'Merma', 'ProduccionEntrada', 'ProduccionSalida', 'TrasladoSalida', 'TrasladoEntrada'));

CREATE INDEX IF NOT EXISTS inventario_movimientos_merma_fecha_idx
    ON inventario_movimientos (sucursal_id, created_at DESC)
    WHERE tipo = 'Merma';

COMMIT;
