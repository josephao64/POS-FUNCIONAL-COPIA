BEGIN;

ALTER TABLE inventario_traslado_items
  ADD COLUMN IF NOT EXISTS cantidad_recibida NUMERIC(14,3);

UPDATE inventario_traslado_items i
SET cantidad_recibida = i.cantidad
FROM inventario_traslados t
WHERE t.id = i.traslado_id
  AND t.estado = 'Recibido'
  AND i.cantidad_recibida IS NULL;

ALTER TABLE inventario_traslado_items
  DROP CONSTRAINT IF EXISTS inventario_traslado_items_cantidad_recibida_check;
ALTER TABLE inventario_traslado_items
  ADD CONSTRAINT inventario_traslado_items_cantidad_recibida_check
  CHECK (cantidad_recibida IS NULL OR (cantidad_recibida >= 0 AND cantidad_recibida <= cantidad));

ALTER TABLE inventario_traslados
  DROP CONSTRAINT IF EXISTS inventario_traslados_estado_check;
ALTER TABLE inventario_traslados
  ADD CONSTRAINT inventario_traslados_estado_check
  CHECK (estado IN ('EnTransito','Recibido','RecibidoConDiferencia'));

ALTER TABLE inventario_traslados
  DROP CONSTRAINT IF EXISTS inventario_traslados_check3;
ALTER TABLE inventario_traslados
  ADD CONSTRAINT inventario_traslados_check3
  CHECK (
    (estado = 'EnTransito' AND recibido_at IS NULL AND actor_recepcion_uid IS NULL)
    OR (estado IN ('Recibido','RecibidoConDiferencia') AND recibido_at IS NOT NULL AND actor_recepcion_uid IS NOT NULL)
  );

COMMIT;
