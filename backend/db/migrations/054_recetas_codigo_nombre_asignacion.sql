BEGIN;

ALTER TABLE recetas ADD COLUMN IF NOT EXISTS codigo TEXT NOT NULL DEFAULT '';
ALTER TABLE recetas ADD COLUMN IF NOT EXISTS nombre TEXT NOT NULL DEFAULT '';
ALTER TABLE recetas ALTER COLUMN producto_id DROP NOT NULL;

UPDATE recetas r
SET nombre = COALESCE(NULLIF(btrim(r.nombre), ''), p.nombre)
FROM productos p
WHERE r.producto_id = p.id
  AND btrim(r.nombre) = '';

WITH max_codes AS (
  SELECT es_subreceta,
         COALESCE(MAX(CASE
           WHEN upper(btrim(codigo)) ~ '^(REC|SUB)-[0-9]+$'
             THEN substring(upper(btrim(codigo)) FROM '[0-9]+$')::int
           ELSE 0
         END), 0) AS base_num
  FROM recetas
  GROUP BY es_subreceta
),
numeradas AS (
  SELECT r.id,
         CASE WHEN r.es_subreceta THEN 'SUB-' ELSE 'REC-' END
         || LPAD((COALESCE(m.base_num, 0) + ROW_NUMBER() OVER (PARTITION BY r.es_subreceta ORDER BY r.updated_at, r.id))::text, 3, '0') AS nuevo_codigo
  FROM recetas r
  LEFT JOIN max_codes m ON m.es_subreceta = r.es_subreceta
  WHERE btrim(r.codigo) = ''
)
UPDATE recetas r
SET codigo = n.nuevo_codigo
FROM numeradas n
WHERE r.id = n.id;

CREATE UNIQUE INDEX IF NOT EXISTS recetas_codigo_unico
  ON recetas (upper(btrim(codigo)))
  WHERE btrim(codigo) <> '';

COMMIT;
