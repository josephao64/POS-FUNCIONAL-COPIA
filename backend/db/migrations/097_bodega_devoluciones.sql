BEGIN;
CREATE TABLE IF NOT EXISTS inventario_devoluciones_bodega (
    id text PRIMARY KEY,
    traslado_id text NOT NULL REFERENCES inventario_traslados(id),
    sucursal_id text NOT NULL,
    producto_id text NOT NULL REFERENCES productos(id),
    cantidad numeric(14,3) NOT NULL CHECK(cantidad > 0),
    costo numeric(18,6) NOT NULL CHECK(costo > 0),
    importe numeric(18,2) NOT NULL CHECK(importe >= 0),
    disponible numeric(18,2) NOT NULL CHECK(disponible BETWEEN 0 AND importe),
    motivo text NOT NULL,
    actor_uid text NOT NULL,
    creado timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS devolucion_bodega_origen ON inventario_devoluciones_bodega(traslado_id,producto_id);
CREATE INDEX IF NOT EXISTS devolucion_bodega_credito ON inventario_devoluciones_bodega(sucursal_id,creado) WHERE disponible>0;
ALTER TABLE compra_items ADD COLUMN IF NOT EXISTS costo_base_bodega numeric(18,4) CHECK (costo_base_bodega >= 0);
COMMIT;
