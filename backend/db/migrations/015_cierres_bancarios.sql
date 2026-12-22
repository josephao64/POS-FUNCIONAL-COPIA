-- 015: cierre bancario mensual (cuadre de cada cuenta contra el saldo real del banco).
--   - Se guarda el saldo según sistema, el saldo real del banco y la diferencia.
--   - Si hay diferencia, se registra un movimiento de ajuste (origen 'cierre_bancario') el último día del mes,
--     así el mes siguiente empieza desde el saldo confirmado sin borrar movimientos.
--   - Un mes cerrado no admite movimientos nuevos con fecha dentro de él.
-- Incremental: no borra datos.
BEGIN;
CREATE TABLE IF NOT EXISTS cierres_bancarios (
  id TEXT PRIMARY KEY DEFAULT gen_random_uuid()::text,
  cuenta_id TEXT NOT NULL REFERENCES cuentas_bancarias(id),
  mes DATE NOT NULL,                       -- primer día del mes cerrado
  saldo_sistema NUMERIC(14,2) NOT NULL,
  saldo_banco NUMERIC(14,2) NOT NULL,      -- saldo final confirmado (inicio del mes siguiente)
  diferencia NUMERIC(14,2) NOT NULL,       -- saldo_banco − saldo_sistema
  observacion TEXT NOT NULL DEFAULT '',
  ajuste_movimiento_id TEXT REFERENCES movimientos_bancarios(id),
  created_by JSONB,
  created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  UNIQUE (cuenta_id, mes)
);

ALTER TABLE movimientos_bancarios DROP CONSTRAINT IF EXISTS movimientos_bancarios_origen_check;
ALTER TABLE movimientos_bancarios ADD CONSTRAINT movimientos_bancarios_origen_check
  CHECK (origen IN ('manual','liquidacion','deposito','pago','transferencia','cierre_bancario'));
COMMIT;
