ALTER TABLE ordenes_produccion ADD COLUMN IF NOT EXISTS cierre_snapshot jsonb;

CREATE TABLE IF NOT EXISTS inventario_sucursal_lotes (
    id text PRIMARY KEY,
    sucursal_id text NOT NULL REFERENCES sucursales(id),
    producto_id text NOT NULL REFERENCES productos(id),
    codigo text NOT NULL,
    fecha_ingreso timestamptz NOT NULL,
    fecha_vencimiento date,
    cantidad_inicial numeric(14,3) NOT NULL CHECK (cantidad_inicial > 0),
    disponible numeric(14,3) NOT NULL CHECK (disponible >= 0 AND disponible <= cantidad_inicial),
    costo_unitario numeric(14,4) NOT NULL CHECK (costo_unitario >= 0),
    compra_id text REFERENCES compras(id),
    orden_id text REFERENCES ordenes_produccion(id),
    anulado boolean NOT NULL DEFAULT false,
    CHECK (num_nonnulls(compra_id, orden_id) = 1)
);
CREATE INDEX IF NOT EXISTS inventario_sucursal_lotes_fifo
    ON inventario_sucursal_lotes (sucursal_id, producto_id, fecha_ingreso, id);
CREATE INDEX IF NOT EXISTS inventario_sucursal_lotes_compra
    ON inventario_sucursal_lotes (compra_id) WHERE compra_id IS NOT NULL;
