BEGIN;
CREATE OR REPLACE FUNCTION recompute_sucursal_kpi(p_sucursal_id text)
RETURNS numeric LANGUAGE plpgsql AS $$
DECLARE v_saldo numeric;
BEGIN
  SELECT coalesce(sum(total_general),0) INTO v_saldo FROM cierres WHERE sucursal_id=p_sucursal_id;
  UPDATE sucursales SET kpi_depositos=v_saldo,updated_at=now() WHERE id=p_sucursal_id;
  RETURN v_saldo;
END;
$$;
DROP FUNCTION IF EXISTS pago_impact(jsonb,numeric,numeric);
ALTER TABLE pagos ADD COLUMN IF NOT EXISTS apertura_id TEXT REFERENCES aperturas(id);
ALTER TABLE pagos ADD COLUMN IF NOT EXISTS turno_id TEXT REFERENCES turnos(id);
ALTER TABLE pagos ADD COLUMN IF NOT EXISTS usuario_uid TEXT REFERENCES usuarios(uid);
CREATE INDEX IF NOT EXISTS pagos_apertura_idx ON pagos(apertura_id);
DROP INDEX IF EXISTS aperturas_activas_unicas;
CREATE UNIQUE INDEX IF NOT EXISTS aperturas_una_caja_activa ON aperturas(sucursal_id) WHERE estado='Abierto';
ALTER TABLE sucursales DROP COLUMN IF EXISTS caja_chica;
ALTER TABLE cierres DROP COLUMN IF EXISTS caja_chica_usada;
ALTER TABLE cierres DROP COLUMN IF EXISTS caja_chica_disponible_at_save;
ALTER TABLE pagos DROP COLUMN IF EXISTS caja_chica_usada;
ALTER TABLE pagos DROP COLUMN IF EXISTS caja_chica_disponible_at_save;
UPDATE sucursales s SET kpi_depositos=coalesce((SELECT sum(c.total_general) FROM cierres c WHERE c.sucursal_id=s.id),0);
ALTER TABLE sucursales ADD COLUMN IF NOT EXISTS reserva_apertura NUMERIC(14,2) NOT NULL DEFAULT 0;
ALTER TABLE pagos ADD COLUMN IF NOT EXISTS cuenta_por_pagar_id TEXT;
CREATE TABLE IF NOT EXISTS cuentas_por_pagar (
  id TEXT PRIMARY KEY DEFAULT gen_random_uuid()::text,
  sucursal_id TEXT NOT NULL REFERENCES sucursales(id),
  proveedor TEXT NOT NULL,
  tipo TEXT NOT NULL DEFAULT 'credito_proveedor',
  referencia TEXT NOT NULL DEFAULT '',
  fecha DATE NOT NULL DEFAULT (now() AT TIME ZONE 'America/Guatemala')::date,
  vencimiento DATE,
  total NUMERIC(14,2) NOT NULL CHECK(total>0),
  pagado NUMERIC(14,2) NOT NULL DEFAULT 0 CHECK(pagado>=0),
  created_by TEXT REFERENCES usuarios(uid),
  created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  updated_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  CHECK(pagado<=total)
);
CREATE INDEX IF NOT EXISTS cuentas_por_pagar_sucursal_idx ON cuentas_por_pagar(sucursal_id,proveedor);
COMMIT;
