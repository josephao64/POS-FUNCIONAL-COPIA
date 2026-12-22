-- 100_bodega_pedido_presentaciones.sql
-- Permite pedir el mismo producto en presentaciones distintas dentro de un pedido: la unicidad pasa de
-- (pedido, producto) a (pedido, producto, presentación). Cada línea conserva su factor, cantidades y despacho.
-- Aditiva e idempotente; no modifica históricos.
BEGIN;
DO $$
DECLARE r record;
BEGIN
    FOR r IN
        SELECT c.conname
        FROM pg_constraint c
        WHERE c.conrelid = 'inventario_pedido_items'::regclass AND c.contype = 'u'
          AND (SELECT array_agg(a.attname::text ORDER BY a.attname)
               FROM unnest(c.conkey) k JOIN pg_attribute a ON a.attrelid = c.conrelid AND a.attnum = k)
              = ARRAY['pedido_id', 'producto_id']
    LOOP
        EXECUTE format('ALTER TABLE inventario_pedido_items DROP CONSTRAINT %I', r.conname);
    END LOOP;
END $$;
CREATE UNIQUE INDEX IF NOT EXISTS ux_inventario_pedido_items_presentacion
    ON inventario_pedido_items(pedido_id, producto_id, presentacion_nombre);
CREATE INDEX IF NOT EXISTS idx_inventario_pedido_items_pedido_producto
    ON inventario_pedido_items(pedido_id, producto_id);
COMMIT;
