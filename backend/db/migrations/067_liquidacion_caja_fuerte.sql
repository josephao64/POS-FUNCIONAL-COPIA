BEGIN;
ALTER TABLE liquidaciones DROP CONSTRAINT IF EXISTS liquidaciones_tipo_check;
ALTER TABLE liquidaciones ADD CONSTRAINT liquidaciones_tipo_check
    CHECK (tipo IN ('deposito', 'duena', 'proveedor', 'otro', 'reserva', 'caja_fuerte'));
COMMIT;
