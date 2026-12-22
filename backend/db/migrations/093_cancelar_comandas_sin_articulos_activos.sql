BEGIN;

-- Corrige comandas que quedaron activas tras cancelar todos sus artículos.
-- Conserva las completadas y registra la corrección en el historial.
WITH previo AS (
  SELECT c.id, c.estado
  FROM comandas c
  WHERE c.estado IN ('Pendiente', 'En proceso', 'Listo para entregar')
    AND EXISTS (SELECT 1 FROM comanda_items i WHERE i.comanda_id = c.id)
    AND NOT EXISTS (SELECT 1 FROM comanda_items i WHERE i.comanda_id = c.id AND NOT i.cancelado)
  FOR UPDATE
), corregido AS (
  UPDATE comandas c
  SET estado = 'Cancelado', updated_at = now(),
      cancelado_motivo = COALESCE(NULLIF(c.cancelado_motivo, ''), 'Todos los artículos fueron cancelados')
  FROM previo p WHERE c.id = p.id
  RETURNING c.id, p.estado AS anterior
)
INSERT INTO comanda_eventos (comanda_id, actor_uid, estado_anterior, estado_nuevo, detalle)
SELECT id, NULL, anterior, 'Cancelado', '{"tipo":"CorreccionComandaSinArticulosActivos"}'::jsonb
FROM corregido;

COMMIT;
