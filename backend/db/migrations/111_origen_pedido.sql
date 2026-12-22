BEGIN;
ALTER TABLE cuentas_mesa ADD COLUMN IF NOT EXISTS origen_pedido text NOT NULL DEFAULT 'Restaurante'
  CHECK (origen_pedido IN ('Restaurante','PedidosYa'));
ALTER TABLE pos_ventas ADD COLUMN IF NOT EXISTS origen_pedido text NOT NULL DEFAULT 'Restaurante'
  CHECK (origen_pedido IN ('Restaurante','PedidosYa'));
-- Las ventas históricas de plataforma se identifican por el método registrado.
UPDATE pos_ventas SET origen_pedido='PedidosYa' WHERE mesa_id IS NULL AND forma_pago='PedidosYa';
UPDATE cuentas_mesa c SET origen_pedido='PedidosYa'
FROM pos_ventas v WHERE c.venta_id=v.id AND c.mesa_id IS NULL AND v.origen_pedido='PedidosYa';
COMMIT;
