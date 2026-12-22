BEGIN;

CREATE TABLE IF NOT EXISTS producto_grupos (
  id TEXT PRIMARY KEY DEFAULT gen_random_uuid()::text,
  nombre TEXT NOT NULL,
  categoria TEXT NOT NULL DEFAULT '',
  tipo TEXT NOT NULL DEFAULT 'NoTransformado' CHECK (tipo IN ('Transformado', 'NoTransformado', 'Insumo')),
  requiere_cocina BOOLEAN NOT NULL DEFAULT false,
  tiempo_estimado_minutos INTEGER NULL CHECK (tiempo_estimado_minutos IS NULL OR (tiempo_estimado_minutos >= 1 AND tiempo_estimado_minutos <= 1440)),
  activo BOOLEAN NOT NULL DEFAULT true,
  foto_producto_id TEXT NULL REFERENCES productos(id) ON DELETE SET NULL,
  created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  updated_at TIMESTAMPTZ NOT NULL DEFAULT now()
);

CREATE UNIQUE INDEX IF NOT EXISTS producto_grupos_nombre_unico
  ON producto_grupos (lower(btrim(nombre)));

ALTER TABLE productos
  ADD COLUMN IF NOT EXISTS grupo_id TEXT NULL REFERENCES producto_grupos(id) ON DELETE SET NULL,
  ADD COLUMN IF NOT EXISTS presentacion_nombre TEXT NOT NULL DEFAULT '',
  ADD COLUMN IF NOT EXISTS presentacion_orden INTEGER NOT NULL DEFAULT 0;

CREATE INDEX IF NOT EXISTS productos_grupo_idx
  ON productos (grupo_id, presentacion_orden, nombre)
  WHERE grupo_id IS NOT NULL;

CREATE UNIQUE INDEX IF NOT EXISTS productos_grupo_presentacion_unica
  ON productos (grupo_id, lower(btrim(presentacion_nombre)))
  WHERE grupo_id IS NOT NULL AND btrim(presentacion_nombre) <> '';

-- Migración automática, segura e idempotente de productos existentes con sufijos de tamaño/presentación.
-- Conserva intactos id, nombre original, precio_venta, recetas, inventario_existencias e historial de ventas.
DO $$
DECLARE
  grp RECORD;
  item RECORD;
  new_group_id TEXT;
  target_group_name TEXT;
  ord INTEGER;
BEGIN
  CREATE TEMP TABLE tmp_pres_candidatos ON COMMIT DROP AS
  WITH raw_candidates AS (
    SELECT
      p.id,
      p.nombre,
      upper(btrim(p.categoria)) AS categoria_norm,
      p.tipo,
      p.precio_venta,
      p.requiere_cocina,
      p.tiempo_estimado_minutos,
      p.activo,
      p.foto_actualizada_at,
      regexp_match(
        upper(btrim(p.nombre)),
        '^(.+?)(?:\s*[\-·–—/]\s*|\s+)\(?(\d+(?:[.,]\d+)?)\s*(OZ|ONZ|ONZAS?|ML|CC|LTS?|LITROS?|L|GAL(?:ON(?:ES)?)?|GRS?|GRAMOS?|G|KGS?|LBS?|LIBRAS?|PZAS?|PZ|PIEZAS?|UND|UNID(?:AD(?:ES)?)?)\.?\s*\)?$'
      ) AS m_num,
      regexp_match(
        upper(btrim(p.nombre)),
        '^(.+?)(?:\s*[\-·–—/]\s*|\s+)\(?(EXTRA\s*GRANDE|EXTRAGRANDE|PEQUE[ÑN][OA]|PEQ\.?|CHIC[OA]|MEDIAN[OA]|MED\.?|GRANDE|GRD\.?|JUMBO|FAMILIAR|PERSONAL|INDIVIDUAL|MINI|DOBLE|TRIPLE)\)?$'
      ) AS m_word
    FROM productos p
    WHERE p.grupo_id IS NULL
      AND p.presentacion_orden >= 0
      AND p.tipo IN ('Transformado', 'NoTransformado')
  ),
  parsed AS (
    SELECT
      id,
      nombre,
      categoria_norm,
      tipo,
      precio_venta,
      requiere_cocina,
      tiempo_estimado_minutos,
      activo,
      foto_actualizada_at,
      regexp_replace(btrim(COALESCE(m_num[1], m_word[1]), ' -·–—/.,'), '\s+', ' ', 'g') AS base_name,
      CASE
        WHEN m_num IS NOT NULL THEN
          REPLACE(m_num[2], ',', '.') || ' ' ||
          CASE
            WHEN m_num[3] IN ('OZ', 'ONZ', 'ONZA', 'ONZAS') THEN CASE WHEN REPLACE(m_num[2], ',', '.')::numeric = 1 THEN 'ONZA' ELSE 'ONZAS' END
            WHEN m_num[3] IN ('L', 'LT', 'LTS', 'LITRO', 'LITROS') THEN CASE WHEN REPLACE(m_num[2], ',', '.')::numeric = 1 THEN 'LITRO' ELSE 'LITROS' END
            WHEN m_num[3] IN ('GAL', 'GALON', 'GALONES') THEN CASE WHEN REPLACE(m_num[2], ',', '.')::numeric = 1 THEN 'GALÓN' ELSE 'GALONES' END
            WHEN m_num[3] IN ('G', 'GR', 'GRS', 'GRAMO', 'GRAMOS') THEN 'G'
            WHEN m_num[3] IN ('KG', 'KGS') THEN 'KG'
            WHEN m_num[3] IN ('LB', 'LBS', 'LIBRA', 'LIBRAS') THEN CASE WHEN REPLACE(m_num[2], ',', '.')::numeric = 1 THEN 'LIBRA' ELSE 'LIBRAS' END
            WHEN m_num[3] IN ('PZ', 'PZA', 'PZAS', 'PIEZA', 'PIEZAS') THEN CASE WHEN REPLACE(m_num[2], ',', '.')::numeric = 1 THEN 'PIEZA' ELSE 'PIEZAS' END
            WHEN m_num[3] IN ('UND', 'UNID', 'UNIDAD', 'UNIDADES') THEN CASE WHEN REPLACE(m_num[2], ',', '.')::numeric = 1 THEN 'UNIDAD' ELSE 'UNIDADES' END
            ELSE m_num[3]
          END
        WHEN m_word IS NOT NULL THEN
          CASE
            WHEN m_word[2] ~ '^EXTRA' THEN 'EXTRA GRANDE'
            WHEN m_word[2] LIKE 'PEQ%' THEN 'PEQUEÑO'
            WHEN m_word[2] LIKE 'CHIC%' THEN 'CHICO'
            WHEN m_word[2] LIKE 'MED%' THEN 'MEDIANO'
            WHEN m_word[2] LIKE 'GRD%' OR m_word[2] = 'GRANDE' THEN 'GRANDE'
            ELSE m_word[2]
          END
      END AS pres_name,
      CASE
        WHEN m_num IS NOT NULL THEN REPLACE(m_num[2], ',', '.')::numeric
        WHEN m_word IS NOT NULL THEN
          CASE
            WHEN m_word[2] = 'MINI' THEN 1
            WHEN m_word[2] IN ('PERSONAL', 'INDIVIDUAL') THEN 2
            WHEN m_word[2] LIKE 'PEQ%' OR m_word[2] LIKE 'CHIC%' THEN 3
            WHEN m_word[2] LIKE 'MED%' THEN 4
            WHEN m_word[2] LIKE 'GRD%' OR m_word[2] = 'GRANDE' THEN 5
            WHEN m_word[2] ~ '^EXTRA' OR m_word[2] = 'JUMBO' THEN 6
            WHEN m_word[2] = 'DOBLE' THEN 7
            WHEN m_word[2] = 'TRIPLE' THEN 8
            WHEN m_word[2] = 'FAMILIAR' THEN 9
            ELSE 50
          END
      END AS sort_val
    FROM raw_candidates
    WHERE m_num IS NOT NULL OR m_word IS NOT NULL
  )
  SELECT *
  FROM parsed
  WHERE length(base_name) >= 3
    AND length(pres_name) BETWEEN 1 AND 60;

  FOR grp IN
    SELECT
      base_name,
      categoria_norm,
      tipo,
      bool_or(requiere_cocina) AS req_cocina,
      max(tiempo_estimado_minutos) AS tiempo_min,
      bool_or(activo) AS grp_activo,
      (ARRAY_AGG(id ORDER BY (foto_actualizada_at IS NULL), sort_val, precio_venta, nombre))[1] AS first_photo_candidate
    FROM tmp_pres_candidatos
    GROUP BY base_name, categoria_norm, tipo
    HAVING COUNT(*) >= 2
       AND COUNT(DISTINCT lower(btrim(pres_name))) = COUNT(*)
  LOOP
    target_group_name := grp.base_name;
    IF EXISTS (SELECT 1 FROM producto_grupos g WHERE lower(btrim(g.nombre)) = lower(btrim(target_group_name))) THEN
      IF grp.categoria_norm <> '' THEN
        target_group_name := left(grp.base_name || ' (' || grp.categoria_norm || ')', 120);
      END IF;
    END IF;

    IF NOT EXISTS (SELECT 1 FROM producto_grupos g WHERE lower(btrim(g.nombre)) = lower(btrim(target_group_name))) THEN
      new_group_id := gen_random_uuid()::text;
      INSERT INTO producto_grupos (
        id, nombre, categoria, tipo, requiere_cocina, tiempo_estimado_minutos, activo, foto_producto_id
      )
      VALUES (
        new_group_id,
        target_group_name,
        grp.categoria_norm,
        grp.tipo,
        grp.req_cocina,
        grp.tiempo_min,
        grp.grp_activo,
        (SELECT p.id FROM productos p WHERE p.id = grp.first_photo_candidate AND p.foto_actualizada_at IS NOT NULL)
      );

      ord := 0;
      FOR item IN
        SELECT id, pres_name
        FROM tmp_pres_candidatos
        WHERE base_name = grp.base_name
          AND categoria_norm = grp.categoria_norm
          AND tipo = grp.tipo
        ORDER BY sort_val ASC, precio_venta ASC, nombre ASC
      LOOP
        ord := ord + 1;
        UPDATE productos
        SET grupo_id = new_group_id,
            presentacion_nombre = item.pres_name,
            presentacion_orden = ord,
            updated_at = now()
        WHERE id = item.id;
      END LOOP;
    END IF;
  END LOOP;
END $$;

COMMIT;
