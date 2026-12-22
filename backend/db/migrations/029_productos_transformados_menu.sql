BEGIN;

-- Clasificación operativa: producto terminado con receta, producto de venta directa e insumo.
ALTER TABLE productos DROP CONSTRAINT IF EXISTS productos_tipo_check;
UPDATE productos SET tipo=CASE
  WHEN tipo IN ('Preparado','Subreceta','Transformado') THEN 'Transformado'
  WHEN tipo IN ('Ingrediente','Insumo') THEN 'Insumo'
  ELSE 'NoTransformado' END;
ALTER TABLE productos ALTER COLUMN tipo SET DEFAULT 'NoTransformado';
ALTER TABLE productos ADD CONSTRAINT productos_tipo_check CHECK (tipo IN ('Transformado','NoTransformado','Insumo'));

CREATE TABLE IF NOT EXISTS categorias_productos (
  id TEXT PRIMARY KEY DEFAULT gen_random_uuid()::text,
  nombre TEXT NOT NULL,
  activa BOOLEAN NOT NULL DEFAULT true,
  orden INTEGER NOT NULL DEFAULT 0,
  created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
CREATE UNIQUE INDEX IF NOT EXISTS categorias_productos_nombre_unico ON categorias_productos(lower(btrim(nombre)));
INSERT INTO categorias_productos(nombre)
SELECT DISTINCT ON (lower(btrim(categoria))) btrim(categoria) FROM productos WHERE btrim(categoria)<>''
ORDER BY lower(btrim(categoria)),btrim(categoria)
ON CONFLICT (lower(btrim(nombre))) DO NOTHING;
INSERT INTO categorias_productos(nombre) VALUES('General')
ON CONFLICT (lower(btrim(nombre))) DO NOTHING;

ALTER TABLE pos_venta_items ADD COLUMN IF NOT EXISTS consumo_snapshot JSONB NOT NULL DEFAULT '[]'::jsonb;

COMMIT;
