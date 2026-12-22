BEGIN;
ALTER TABLE sucursales ADD COLUMN IF NOT EXISTS permitir_venta_sin_existencias_pos boolean NOT NULL DEFAULT false;
COMMIT;
