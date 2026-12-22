-- Una cuenta operativa de mesa puede generar varios comprobantes.
BEGIN;
ALTER TABLE cuentas_mesa ADD COLUMN IF NOT EXISTS descuento_snapshot jsonb;
ALTER TABLE cuenta_mesa_items ADD COLUMN IF NOT EXISTS clave_borrador text;
CREATE UNIQUE INDEX IF NOT EXISTS cuenta_mesa_items_borrador_uq
    ON cuenta_mesa_items(cuenta_id, clave_borrador) WHERE clave_borrador IS NOT NULL;
ALTER TABLE pos_ventas ADD COLUMN IF NOT EXISTS pago_dividido boolean NOT NULL DEFAULT false;
DROP INDEX IF EXISTS pos_ventas_cuenta_mesa_uq;
CREATE INDEX IF NOT EXISTS pos_ventas_cuenta_mesa_idx ON pos_ventas(cuenta_mesa_id) WHERE cuenta_mesa_id IS NOT NULL;
CREATE TABLE IF NOT EXISTS cuenta_mesa_pago_items (
    venta_id text NOT NULL REFERENCES pos_ventas(id),
    item_id bigint NOT NULL REFERENCES cuenta_mesa_items(id),
    cantidad numeric(14,3) NOT NULL CHECK (cantidad > 0),
    subtotal numeric(14,2) NOT NULL CHECK (subtotal >= 0),
    descuento_snapshot_id text,
    subtotal_descontable numeric(14,2) NOT NULL DEFAULT 0 CHECK (subtotal_descontable >= 0),
    PRIMARY KEY (venta_id, item_id)
);
CREATE INDEX IF NOT EXISTS cuenta_mesa_pago_items_item_idx ON cuenta_mesa_pago_items(item_id);
-- Las ventas anteriores ya contienen la relación con su artículo de mesa.
INSERT INTO cuenta_mesa_pago_items(venta_id,item_id,cantidad,subtotal)
SELECT venta_id,cuenta_mesa_item_id,cantidad,subtotal FROM pos_venta_items
WHERE cuenta_mesa_item_id IS NOT NULL
ON CONFLICT (venta_id,item_id) DO NOTHING;
COMMIT;
