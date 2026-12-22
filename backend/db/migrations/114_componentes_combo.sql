ALTER TABLE receta_ingredientes ADD COLUMN IF NOT EXISTS destino_combo text NOT NULL DEFAULT '';

ALTER TABLE comanda_items ADD COLUMN IF NOT EXISTS combo_ref text;
CREATE INDEX IF NOT EXISTS comanda_items_combo_ref_idx ON comanda_items(combo_ref) WHERE combo_ref IS NOT NULL;

CREATE OR REPLACE VIEW estado_preparacion_combo AS
SELECT i.combo_ref,
       CASE WHEN bool_or(c.estado IN ('Pendiente','En proceso')) THEN 'En preparación'
            WHEN bool_and(c.estado = 'Cancelado') THEN 'Cancelado'
            ELSE 'Listo' END AS estado
FROM comanda_items i JOIN comandas c ON c.id=i.comanda_id
WHERE i.combo_ref IS NOT NULL AND NOT i.cancelado
GROUP BY i.combo_ref;
