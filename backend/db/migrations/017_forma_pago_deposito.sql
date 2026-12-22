-- 017: forma de pago "Depósito" (el cajero solo usa Efectivo o Depósito en sus compras).
-- Igual que Tarjeta/Transferencia/Cheque, no sale de la caja del turno (solo 'Efectivo' descuenta caja).
-- Incremental: no borra datos; solo amplía los valores permitidos.
BEGIN;
ALTER TABLE pagos DROP CONSTRAINT IF EXISTS pagos_forma_pago_valida;
ALTER TABLE pagos ADD CONSTRAINT pagos_forma_pago_valida CHECK (forma_pago IN ('Efectivo','Depósito','Tarjeta','Transferencia','Cheque'));
ALTER TABLE compras DROP CONSTRAINT IF EXISTS compras_forma_pago_check;
ALTER TABLE compras ADD CONSTRAINT compras_forma_pago_check CHECK (forma_pago IS NULL OR forma_pago IN ('Efectivo','Depósito','Tarjeta','Transferencia','Cheque'));
COMMIT;
