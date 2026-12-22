BEGIN;
CREATE TABLE IF NOT EXISTS tipos_gasto (
  id TEXT PRIMARY KEY DEFAULT gen_random_uuid()::text,
  nombre TEXT NOT NULL,
  activo BOOLEAN NOT NULL DEFAULT true,
  created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
CREATE UNIQUE INDEX IF NOT EXISTS tipos_gasto_nombre_unico ON tipos_gasto (lower(btrim(nombre)));
INSERT INTO tipos_gasto(nombre) VALUES
  ('Transporte'),('Servicios'),('Insumos'),('Mantenimiento'),
  ('Sueldos y adelantos'),('Pago a proveedor'),('Otro')
ON CONFLICT (lower(btrim(nombre))) DO NOTHING;
COMMIT;
