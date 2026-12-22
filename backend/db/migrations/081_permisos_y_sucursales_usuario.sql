-- Permisos individualizados y alcance de sucursales por cuenta.
-- Las cuentas existentes conservan su sucursal actual y heredan los accesos de su rol.
BEGIN;

ALTER TABLE usuarios
  ADD COLUMN IF NOT EXISTS permisos_personalizados BOOLEAN NOT NULL DEFAULT false,
  ADD COLUMN IF NOT EXISTS permisos_json JSONB NOT NULL DEFAULT '[]'::jsonb,
  ADD COLUMN IF NOT EXISTS sucursales_acceso_json JSONB NOT NULL DEFAULT '[]'::jsonb;

UPDATE usuarios
SET sucursales_acceso_json = jsonb_build_array(sucursal_id)
WHERE sucursal_id IS NOT NULL
  AND sucursales_acceso_json = '[]'::jsonb;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'usuarios_permisos_json_array_check') THEN
    ALTER TABLE usuarios ADD CONSTRAINT usuarios_permisos_json_array_check
      CHECK (jsonb_typeof(permisos_json) = 'array');
  END IF;
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'usuarios_sucursales_acceso_json_array_check') THEN
    ALTER TABLE usuarios ADD CONSTRAINT usuarios_sucursales_acceso_json_array_check
      CHECK (jsonb_typeof(sucursales_acceso_json) = 'array');
  END IF;
END $$;

COMMIT;
