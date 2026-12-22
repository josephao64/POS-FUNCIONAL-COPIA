BEGIN;

-- Registra el motivo de autorización administrativa cuando una venta en POS
-- se realiza con faltantes de inventario, receta en borrador o precio excepcional.
ALTER TABLE pos_ventas
  ADD COLUMN IF NOT EXISTS autorizado_por TEXT REFERENCES usuarios(uid);
ALTER TABLE pos_ventas
  ADD COLUMN IF NOT EXISTS autorizacion_motivo TEXT NOT NULL DEFAULT '';

ALTER TABLE pos_venta_items
  ADD COLUMN IF NOT EXISTS autorizacion_motivo TEXT NOT NULL DEFAULT '';

-- Habilita los productos preparados (Transformado) en el menú POS para que puedan
-- venderse en caja (con autorización si su receta o insumos están pendientes).
UPDATE productos
   SET vendible = true
 WHERE tipo = 'Transformado' AND activo = true;

COMMIT;

