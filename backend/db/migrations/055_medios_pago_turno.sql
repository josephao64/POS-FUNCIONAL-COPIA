-- 055: medios de pago del turno para compras, facturas y gastos.
--   Crédito                → cuenta por pagar al proveedor (sin pago).
--   Transferencia          → pago registrado; no sale de la caja.
--   Efectivo (desde caja)  → pago registrado; es la única salida que reduce el efectivo esperado.
--   Otro                   → pago registrado con el detalle libre del medio; no sale de la caja.
-- Incremental e idempotente: no borra datos.
BEGIN;

ALTER TABLE pagos DROP CONSTRAINT IF EXISTS pagos_forma_pago_valida;
ALTER TABLE pagos ADD CONSTRAINT pagos_forma_pago_valida
  CHECK (forma_pago IN ('Efectivo','Depósito','Tarjeta','Transferencia','Cheque','Otro'));

ALTER TABLE compras DROP CONSTRAINT IF EXISTS compras_forma_pago_check;
ALTER TABLE compras ADD CONSTRAINT compras_forma_pago_check
  CHECK (forma_pago IS NULL OR forma_pago IN ('Efectivo','Depósito','Tarjeta','Transferencia','Cheque','Otro'));

-- Detalle libre cuando la forma de pago es "Otro" (por ejemplo, "Tarjeta de la dueña").
ALTER TABLE compras ADD COLUMN IF NOT EXISTS forma_pago_detalle TEXT NOT NULL DEFAULT '';
DO $$ BEGIN IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname='compras_forma_pago_detalle_otro') THEN
  ALTER TABLE compras ADD CONSTRAINT compras_forma_pago_detalle_otro
    CHECK (forma_pago IS DISTINCT FROM 'Otro' OR btrim(forma_pago_detalle) <> '');
END IF; END $$;

COMMIT;
