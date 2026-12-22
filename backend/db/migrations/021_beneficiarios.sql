BEGIN;
CREATE TABLE IF NOT EXISTS beneficiarios_gasto (
  id TEXT PRIMARY KEY DEFAULT gen_random_uuid()::text,
  nombre TEXT NOT NULL,
  activo BOOLEAN NOT NULL DEFAULT true,
  created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
CREATE UNIQUE INDEX IF NOT EXISTS beneficiarios_gasto_nombre_unico ON beneficiarios_gasto (lower(btrim(nombre)));
COMMIT;
