BEGIN;

CREATE TABLE categorias_menu_sucursal (
    sucursal_id text NOT NULL REFERENCES sucursales(id) ON DELETE CASCADE,
    id text NOT NULL,
    nombre text NOT NULL,
    orden integer NOT NULL DEFAULT 0 CHECK (orden >= 0),
    PRIMARY KEY (sucursal_id, id)
);
CREATE UNIQUE INDEX categorias_menu_sucursal_nombre
    ON categorias_menu_sucursal (sucursal_id, lower(btrim(nombre)));

INSERT INTO categorias_menu_sucursal (sucursal_id, id, nombre, orden)
SELECT s.id, c.id, c.nombre, GREATEST(c.orden, 0)
FROM sucursales s CROSS JOIN categorias_productos c WHERE c.activa;

INSERT INTO categorias_menu_sucursal (sucursal_id, id, nombre)
SELECT DISTINCT ON (m.sucursal_id, lower(btrim(m.categoria)))
    m.sucursal_id, gen_random_uuid()::text, btrim(m.categoria)
FROM productos_menu_sucursal m WHERE btrim(m.categoria) <> ''
ORDER BY m.sucursal_id, lower(btrim(m.categoria)), btrim(m.categoria)
ON CONFLICT DO NOTHING;

INSERT INTO productos_menu_sucursal (sucursal_id, producto_id, categoria, vendible)
SELECT s.id, p.id, COALESCE(p.categoria, ''), COALESCE(p.vendible, false)
FROM sucursales s CROSS JOIN productos p ON CONFLICT DO NOTHING;

ALTER TABLE productos_menu_sucursal
    ADD COLUMN orden integer NOT NULL DEFAULT 0 CHECK (orden >= 0),
    ADD COLUMN disponible boolean NOT NULL DEFAULT true;

COMMIT;
