-- 018: catálogo de productos para las compras.
--   El cajero elige un producto del catálogo o escribe uno nuevo (queda "no catalogado": producto_id NULL).
--   El administrador decide si lo agrega al catálogo; al hacerlo se liga el detalle de compra al producto.
-- Incremental: no borra datos. Las compras existentes quedan como no catalogadas.
BEGIN;
CREATE TABLE IF NOT EXISTS productos (
  id TEXT PRIMARY KEY DEFAULT gen_random_uuid()::text,
  nombre TEXT NOT NULL,
  unidad TEXT NOT NULL DEFAULT 'Unidad',
  categoria TEXT NOT NULL DEFAULT '',
  activo BOOLEAN NOT NULL DEFAULT true,
  created_by JSONB,
  created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
CREATE UNIQUE INDEX IF NOT EXISTS productos_nombre_unico ON productos (lower(btrim(nombre)));

ALTER TABLE compra_items ADD COLUMN IF NOT EXISTS producto_id TEXT REFERENCES productos(id);
CREATE INDEX IF NOT EXISTS compra_items_producto_idx ON compra_items(producto_id);
COMMIT;
