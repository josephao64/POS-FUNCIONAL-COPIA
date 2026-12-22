BEGIN;

ALTER TABLE inventario_bodega_existencias
  ADD COLUMN IF NOT EXISTS costo_promedio NUMERIC(18,6) NOT NULL DEFAULT 0 CHECK (costo_promedio >= 0),
  ADD COLUMN IF NOT EXISTS ultimo_costo NUMERIC(18,6) NOT NULL DEFAULT 0 CHECK (ultimo_costo >= 0);

ALTER TABLE inventario_existencias
  ADD COLUMN IF NOT EXISTS costo_promedio NUMERIC(18,6) NOT NULL DEFAULT 0 CHECK (costo_promedio >= 0),
  ADD COLUMN IF NOT EXISTS ultimo_costo NUMERIC(18,6) NOT NULL DEFAULT 0 CHECK (ultimo_costo >= 0);

WITH lotes AS (
  SELECT producto_id,
         SUM(cantidad_disponible * costo_unitario) / NULLIF(SUM(cantidad_disponible), 0) AS costo
  FROM inventario_bodega_lotes
  WHERE cantidad_disponible > 0 AND cantidad_disponible <= cantidad_inicial AND costo_unitario > 0
  GROUP BY producto_id
)
UPDATE inventario_bodega_existencias e
SET costo_promedio = ROUND(COALESCE(NULLIF(e.ultimo_costo,0), l.costo, NULLIF(bp.costo_unitario_bodega,0)),6)
FROM (SELECT producto_id FROM inventario_bodega_existencias) u
LEFT JOIN lotes l USING (producto_id)
LEFT JOIN inventario_bodega_productos bp USING (producto_id)
WHERE e.producto_id = u.producto_id AND e.costo_promedio = 0
  AND (e.ultimo_costo > 0 OR l.costo > 0 OR bp.costo_unitario_bodega > 0);

WITH recibidos AS (
  SELECT sucursal_id, producto_id,
         ROUND(SUM(disponible * costo_unitario) / NULLIF(SUM(disponible), 0), 6) AS costo
  FROM inventario_sucursal_lotes
  WHERE NOT anulado AND compra_id IS NOT NULL
    AND disponible > 0 AND disponible <= cantidad_inicial AND costo_unitario > 0
  GROUP BY sucursal_id, producto_id
)
UPDATE inventario_existencias e
SET costo_promedio = COALESCE(NULLIF(e.ultimo_costo, 0), r.costo)
FROM recibidos r
WHERE e.sucursal_id = r.sucursal_id AND e.producto_id = r.producto_id
  AND e.costo_promedio = 0 AND e.cantidad > 0;

ALTER TABLE inventario_traslado_items ADD COLUMN IF NOT EXISTS lotes_despachados TEXT;

COMMIT;
