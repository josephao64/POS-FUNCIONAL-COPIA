-- Cada cajero mantiene una sola caja abierta, independientemente de otras
-- cajas de la sucursal. No se cierran ni modifican aperturas existentes.
BEGIN;
DO $$ BEGIN
  IF EXISTS (SELECT 1 FROM aperturas WHERE estado='Abierto' GROUP BY usuario_uid HAVING count(*) > 1) THEN
    RAISE EXCEPTION 'Hay usuarios con más de una caja abierta. Revisar y cerrar sus cajas antes de aplicar la migración.';
  END IF;
END $$;
CREATE UNIQUE INDEX IF NOT EXISTS aperturas_una_activa_por_usuario
  ON aperturas(usuario_uid) WHERE estado='Abierto';
DROP INDEX IF EXISTS aperturas_una_caja_activa;
COMMIT;
