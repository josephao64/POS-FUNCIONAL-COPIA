BEGIN;
ALTER TABLE sucursales ADD COLUMN IF NOT EXISTS mostrar_guias_pos boolean NOT NULL DEFAULT true;
COMMIT;
