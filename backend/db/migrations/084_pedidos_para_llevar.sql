BEGIN;

-- Los pedidos para llevar reutilizan cuentas, envíos y consumos transaccionales,
-- sin ocupar ni crear una mesa en el catálogo.
ALTER TABLE cuentas_mesa ALTER COLUMN mesa_id DROP NOT NULL;
ALTER TABLE cuentas_mesa DROP CONSTRAINT IF EXISTS cuentas_mesa_estado_ocupacion_check;
ALTER TABLE cuentas_mesa ADD CONSTRAINT cuentas_mesa_estado_ocupacion_check CHECK (
    (estado = 'Abierta' AND mesa_ocupada = (mesa_id IS NOT NULL))
    OR (estado = 'Pagada' AND (mesa_id IS NOT NULL OR mesa_ocupada = false))
    OR (estado = 'Cancelada' AND mesa_ocupada = false)
);

COMMIT;
