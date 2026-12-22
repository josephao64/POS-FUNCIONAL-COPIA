-- 014: módulo Bancos. Cuentas bancarias (ya existían desde 012) con saldo inicial y movimientos.
--   Saldo actual = saldo inicial + entradas − salidas (solo movimientos 'Registrado').
--   Los movimientos generados por otros módulos guardan su origen (origen + origen_id) para no duplicarse:
--   liquidación de cierre (depósito), depósito del módulo Depósitos, pago a proveedor desde banco.
-- Incremental: no borra datos.
BEGIN;

ALTER TABLE cuentas_bancarias ADD COLUMN IF NOT EXISTS nombre TEXT NOT NULL DEFAULT '';
ALTER TABLE cuentas_bancarias ADD COLUMN IF NOT EXISTS tipo_cuenta TEXT NOT NULL DEFAULT 'Monetaria';
ALTER TABLE cuentas_bancarias ADD COLUMN IF NOT EXISTS saldo_inicial NUMERIC(14,2) NOT NULL DEFAULT 0;
ALTER TABLE cuentas_bancarias ADD COLUMN IF NOT EXISTS updated_at TIMESTAMPTZ NOT NULL DEFAULT now();
UPDATE cuentas_bancarias SET nombre = titular WHERE nombre = '' AND titular <> '';

CREATE TABLE IF NOT EXISTS movimientos_bancarios (
  id TEXT PRIMARY KEY DEFAULT gen_random_uuid()::text,
  cuenta_id TEXT NOT NULL REFERENCES cuentas_bancarias(id),
  fecha DATE NOT NULL,
  naturaleza TEXT NOT NULL CHECK (naturaleza IN ('entrada','salida')),
  tipo TEXT NOT NULL CHECK (tipo IN ('deposito_cierre','deposito_manual','otro_ingreso',
                                     'pago_proveedor','pago_servicio','transferencia','otro_egreso')),
  descripcion TEXT NOT NULL DEFAULT '',
  monto NUMERIC(14,2) NOT NULL CHECK (monto > 0),
  referencia TEXT NOT NULL DEFAULT '',
  sucursal_id TEXT REFERENCES sucursales(id),
  origen TEXT NOT NULL DEFAULT 'manual' CHECK (origen IN ('manual','liquidacion','deposito','pago','transferencia')),
  origen_id TEXT,                              -- id del registro que lo generó (liquidación, depósito, pago…)
  estado TEXT NOT NULL DEFAULT 'Registrado' CHECK (estado IN ('Registrado','Anulado')),
  created_by JSONB,
  created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  anulado_por JSONB,
  anulado_at TIMESTAMPTZ,
  anulado_motivo TEXT
);
CREATE INDEX IF NOT EXISTS movimientos_bancarios_cuenta_idx ON movimientos_bancarios(cuenta_id, fecha, created_at);
CREATE INDEX IF NOT EXISTS movimientos_bancarios_fecha_idx ON movimientos_bancarios(fecha);
-- Un registro de origen genera un solo movimiento vigente (no duplicar).
CREATE UNIQUE INDEX IF NOT EXISTS movimientos_bancarios_origen_unico
  ON movimientos_bancarios(origen, origen_id) WHERE origen <> 'manual' AND estado = 'Registrado';

-- Depósitos del módulo Depósitos: cuenta a la que se depositó (opcional).
ALTER TABLE depositos ADD COLUMN IF NOT EXISTS cuenta_bancaria_id TEXT REFERENCES cuentas_bancarias(id);
-- Liquidaciones (depósito bancario): cuenta registrada en Bancos.
ALTER TABLE liquidaciones ADD COLUMN IF NOT EXISTS cuenta_bancaria_id TEXT REFERENCES cuentas_bancarias(id);
COMMIT;
