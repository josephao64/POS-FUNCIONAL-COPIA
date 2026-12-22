BEGIN;

-- Conserva las cantidades por confirmar de las recetas importadas como borradores.
ALTER TABLE recetas ADD COLUMN IF NOT EXISTS pendientes JSONB NOT NULL DEFAULT '[]'::jsonb;

COMMIT;
