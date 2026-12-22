-- 082_edicion_pedidos_bodega.sql
-- Registra trazabilidad visible de última edición de un pedido antes de aprobación (usuario y fecha/hora).
-- Aditiva e idempotente: preserva 100% de los pedidos existentes (quedan en NULL hasta que se editen).
BEGIN;

ALTER TABLE inventario_pedidos
    ADD COLUMN IF NOT EXISTS editado_por TEXT REFERENCES usuarios(uid);

ALTER TABLE inventario_pedidos
    ADD COLUMN IF NOT EXISTS editado_at TIMESTAMPTZ;

COMMIT;
