-- Personalización de ingredientes por receta/presentación (migración aditiva e idempotente).
-- Conserva 100% de las recetas, productos, presentaciones, inventario y ventas existentes.
-- Por seguridad operativa, todos los ingredientes existentes inician como Obligatorios (es_opcional = false)
-- para impedir la exclusión accidental de insumos indispensables hasta que el administrador marque
-- explícitamente cuáles ingredientes son opcionales en cada receta.

BEGIN;

ALTER TABLE receta_ingredientes
    ADD COLUMN IF NOT EXISTS es_opcional BOOLEAN NOT NULL DEFAULT false;

COMMIT;
