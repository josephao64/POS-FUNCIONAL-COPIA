-- El cierre con fondo guarda el conteo (efectivoContado, incluye lo que se deja en caja)
-- y el efectivo a liquidar (efectivoLiquidar = esperado − fondo). La liquidación debe
-- usar el segundo; el conteo solo aplica a cierres anteriores, sin modo fondo.
BEGIN;
CREATE OR REPLACE VIEW v_cierres_liquidacion AS
SELECT c.id AS cierre_id, c.sucursal_id, c.fecha, c.turno_id, c.username, c.cierre_at, c.estado,
       x.efectivo,
       COALESCE(l.aplicado, 0) AS aplicado,
       x.efectivo - COALESCE(l.aplicado, 0) AS pendiente,
       CASE WHEN COALESCE(l.aplicado, 0) <= 0 AND x.efectivo > 0 THEN 'Pendiente'
            WHEN COALESCE(l.aplicado, 0) < x.efectivo THEN 'Parcial'
            ELSE 'Liquidado' END AS estado_liquidacion
  FROM cierres c
  CROSS JOIN LATERAL (
    SELECT CASE
             WHEN COALESCE((c.totales->>'modoFondo')::boolean, false)
                  AND c.totales ? 'efectivoLiquidar'
               THEN COALESCE((c.totales->>'efectivoLiquidar')::numeric, 0)
             ELSE COALESCE((c.totales->>'efectivoContado')::numeric,
                           (c.totales->>'efectivoLiquidar')::numeric,
                           CASE WHEN (c.totales->>'modoFondo')::boolean THEN 0 END,
                           NULLIF(c.arqueo->0->>'efectivoManual', '')::numeric, 0)
           END AS efectivo
  ) x
  LEFT JOIN (
    SELECT cierre_id, SUM(monto) AS aplicado
      FROM liquidaciones
     WHERE estado = 'Registrado'
     GROUP BY cierre_id
  ) l ON l.cierre_id = c.id;
COMMIT;
