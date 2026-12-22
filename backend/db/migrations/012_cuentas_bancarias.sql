-- 012: cuentas bancarias reutilizables para las instrucciones del efectivo.
--   cuentas_bancarias          → cuentas de la empresa; una misma cuenta puede usarse en varias sucursales.
--   proveedor_cuentas          → cuentas bancarias de cada proveedor.
-- Las instrucciones guardan además banco/cuenta como texto (lo que se envió por WhatsApp).
-- Incremental: no borra datos.
BEGIN;

CREATE TABLE IF NOT EXISTS cuentas_bancarias (
  id TEXT PRIMARY KEY DEFAULT gen_random_uuid()::text,
  banco TEXT NOT NULL,
  numero TEXT NOT NULL,
  titular TEXT NOT NULL DEFAULT '',
  activo BOOLEAN NOT NULL DEFAULT true,
  created_by JSONB,
  created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
CREATE UNIQUE INDEX IF NOT EXISTS cuentas_bancarias_unica ON cuentas_bancarias (lower(btrim(banco)), btrim(numero));

CREATE TABLE IF NOT EXISTS cuenta_bancaria_sucursales (
  cuenta_id TEXT NOT NULL REFERENCES cuentas_bancarias(id) ON DELETE CASCADE,
  sucursal_id TEXT NOT NULL REFERENCES sucursales(id),
  PRIMARY KEY (cuenta_id, sucursal_id)
);
CREATE INDEX IF NOT EXISTS cuenta_bancaria_sucursales_suc_idx ON cuenta_bancaria_sucursales(sucursal_id);

CREATE TABLE IF NOT EXISTS proveedor_cuentas (
  id TEXT PRIMARY KEY DEFAULT gen_random_uuid()::text,
  proveedor_id TEXT NOT NULL REFERENCES proveedores(id),
  banco TEXT NOT NULL,
  numero TEXT NOT NULL,
  titular TEXT NOT NULL DEFAULT '',
  activo BOOLEAN NOT NULL DEFAULT true,
  created_by JSONB,
  created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
CREATE UNIQUE INDEX IF NOT EXISTS proveedor_cuentas_unica ON proveedor_cuentas (proveedor_id, lower(btrim(banco)), btrim(numero));

-- Datos por tipo de instrucción.
ALTER TABLE instrucciones_liquidacion ADD COLUMN IF NOT EXISTS cuenta_bancaria_id TEXT REFERENCES cuentas_bancarias(id);
ALTER TABLE instrucciones_liquidacion ADD COLUMN IF NOT EXISTS proveedor_id TEXT REFERENCES proveedores(id);
ALTER TABLE instrucciones_liquidacion ADD COLUMN IF NOT EXISTS proveedor_cuenta_id TEXT REFERENCES proveedor_cuentas(id);
ALTER TABLE instrucciones_liquidacion ADD COLUMN IF NOT EXISTS cuenta_por_pagar_id TEXT REFERENCES cuentas_por_pagar(id);
ALTER TABLE instrucciones_liquidacion ADD COLUMN IF NOT EXISTS factura TEXT NOT NULL DEFAULT '';
COMMIT;
