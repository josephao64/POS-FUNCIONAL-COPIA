BEGIN;

-- La entrega cierra el flujo operativo, pero conserva la comanda y sus eventos.
ALTER TABLE comandas DROP CONSTRAINT IF EXISTS comandas_estado_check;
ALTER TABLE comandas ADD CONSTRAINT comandas_estado_check
  CHECK (estado IN ('Pendiente', 'En proceso', 'Listo para entregar', 'Entregada', 'Completado', 'Cancelado'));

COMMIT;
