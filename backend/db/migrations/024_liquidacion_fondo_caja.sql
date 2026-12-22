-- Cierres con "Dinero que se deja en caja" (sin conteo): el efectivo a liquidar es
-- lo esperado menos el fondo para la siguiente apertura (totales.efectivoLiquidar).
-- Cierres anteriores conservan su conteo (totales.efectivoContado) como antes.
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
  CROSS JOIN LATERAL (SELECT COALESCE((c.totales->>'efectivoContado')::numeric,
                                      (c.totales->>'efectivoLiquidar')::numeric,
                                      CASE WHEN (c.totales->>'modoFondo')::boolean THEN 0 END,
                                      NULLIF(c.arqueo->0->>'efectivoManual', '')::numeric, 0) AS efectivo) x
  LEFT JOIN (SELECT cierre_id, SUM(monto) AS aplicado FROM liquidaciones WHERE estado = 'Registrado' GROUP BY cierre_id) l
         ON l.cierre_id = c.id;
COMMIT;
