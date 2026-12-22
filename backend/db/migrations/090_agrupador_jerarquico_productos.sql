-- Agrupador jerárquico multinivel para productos y agrupaciones existentes.
-- Cambio estrictamente aditivo e idempotente: preserva todos los IDs, nombres,
-- precios, recetas, existencias e historial de ventas existentes.
BEGIN;

ALTER TABLE producto_grupos
  ADD COLUMN IF NOT EXISTS grupo_padre_id TEXT NULL REFERENCES producto_grupos(id) ON DELETE SET NULL,
  ADD COLUMN IF NOT EXISTS orden INTEGER NOT NULL DEFAULT 0;

DO $$
BEGIN
  IF NOT EXISTS (
    SELECT 1
    FROM pg_constraint
    WHERE conname = 'producto_grupos_no_self_parent'
      AND conrelid = 'producto_grupos'::regclass
  ) THEN
    ALTER TABLE producto_grupos
      ADD CONSTRAINT producto_grupos_no_self_parent
      CHECK (grupo_padre_id IS NULL OR grupo_padre_id <> id);
  END IF;
END $$;

CREATE INDEX IF NOT EXISTS producto_grupos_padre_idx
  ON producto_grupos (grupo_padre_id, orden, nombre)
  WHERE grupo_padre_id IS NOT NULL;

COMMIT;
