-- Modalidad de consumo por ingrediente de receta (migración aditiva e idempotente).
-- Conserva 100% de las recetas, productos, existencias y ventas históricas existentes.
-- Todas las filas previas inician con 'insumo' (descuento directo de existencia propia),
-- preservando exactamente el comportamiento previo del POS hasta que se configure una
-- subreceta como 'subreceta_momento' (descuento de sus ingredientes al momento de la venta).

BEGIN;

ALTER TABLE receta_ingredientes
    ADD COLUMN IF NOT EXISTS modalidad_consumo TEXT NOT NULL DEFAULT 'insumo';

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint WHERE conname = 'receta_ingredientes_modalidad_consumo_check'
    ) THEN
        ALTER TABLE receta_ingredientes
            ADD CONSTRAINT receta_ingredientes_modalidad_consumo_check
            CHECK (modalidad_consumo IN ('insumo', 'subreceta_momento'));
    END IF;
END $$;

COMMIT;
