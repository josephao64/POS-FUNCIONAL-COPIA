-- 035: vincular productos e insumos con su proveedor habitual/asociado.
BEGIN;

ALTER TABLE productos ADD COLUMN IF NOT EXISTS proveedor_id TEXT REFERENCES proveedores(id) ON DELETE SET NULL;
CREATE INDEX IF NOT EXISTS productos_proveedor_idx ON productos(proveedor_id);

COMMIT;

