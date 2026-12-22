-- 098_bodega_revaluaciones.sql
-- Historial de revaluaciones de costo de Bodega Central: costo anterior, nuevo costo, existencia,
-- impacto en la valorización, motivo, usuario y fecha. Aditiva e idempotente; no modifica históricos.
BEGIN;
CREATE TABLE IF NOT EXISTS inventario_bodega_revaluaciones (
    id text PRIMARY KEY,
    producto_id text NOT NULL REFERENCES productos(id),
    existencia numeric(14,3) NOT NULL CHECK (existencia >= 0),
    costo_anterior numeric(18,6) NOT NULL CHECK (costo_anterior >= 0),
    costo_nuevo numeric(18,6) NOT NULL CHECK (costo_nuevo > 0),
    impacto numeric(18,2) NOT NULL,
    motivo text NOT NULL CHECK (length(btrim(motivo)) BETWEEN 1 AND 300),
    actor_uid text NOT NULL,
    creado timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS idx_bodega_revaluaciones_fecha ON inventario_bodega_revaluaciones(creado DESC);
CREATE INDEX IF NOT EXISTS idx_bodega_revaluaciones_producto ON inventario_bodega_revaluaciones(producto_id, creado DESC);
COMMIT;
