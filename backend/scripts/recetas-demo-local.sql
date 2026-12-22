-- Ejemplos opcionales de desarrollo. Solo agrega fichas nuevas.
BEGIN;

INSERT INTO productos (id, nombre, unidad, tipo, activo, vendible, precio_venta)
VALUES
    ('demo-rec-tomate', 'TOMATE PICADO (DEMO)', 'G', 'Insumo', true, false, 0),
    ('demo-rec-cilantro', 'CILANTRO PICADO (DEMO)', 'G', 'Insumo', true, false, 0),
    ('demo-rec-yogur', 'YOGUR NATURAL (DEMO)', 'G', 'Insumo', true, false, 0),
    ('demo-rec-tortilla', 'TORTILLA DE MAÍZ (DEMO)', 'UNIDAD', 'Insumo', true, false, 0),
    ('demo-rec-salsa', 'SALSA FRESCA (DEMO)', 'G', 'Insumo', true, false, 0),
    ('demo-rec-crema', 'CREMA DE CILANTRO (DEMO)', 'G', 'Insumo', true, false, 0),
    ('demo-rec-taco', 'TACO CON SALSA FRESCA (DEMO)', 'UNIDAD', 'Transformado', true, true, 16),
    ('demo-rec-tostada', 'TOSTADA CON DOS SALSAS (DEMO)', 'UNIDAD', 'Transformado', true, true, 22)
ON CONFLICT (id) DO NOTHING;

WITH nuevas AS (
    INSERT INTO recetas (id, producto_id, rendimiento, modo_consumo, activa, es_subreceta, preparacion)
    VALUES
        ('demo-ficha-salsa', 'demo-rec-salsa', 100, 'produccion', true, true, 'MEZCLAR EL TOMATE CON EL CILANTRO PICADO.'),
        ('demo-ficha-crema', 'demo-rec-crema', 100, 'produccion', true, true, 'MEZCLAR EL YOGUR CON EL CILANTRO HASTA INTEGRAR.'),
        ('demo-ficha-taco', 'demo-rec-taco', 1, 'venta', true, false, 'CALENTAR LA TORTILLA Y AÑADIR LA SALSA FRESCA.'),
        ('demo-ficha-tostada', 'demo-rec-tostada', 1, 'venta', true, false, 'TOSTAR LA TORTILLA, UNTAR LA CREMA Y TERMINAR CON LA SALSA FRESCA.')
    ON CONFLICT (id) DO NOTHING
    RETURNING id
)
INSERT INTO receta_ingredientes (receta_id, producto_id, cantidad)
SELECT n.id, i.producto_id, i.cantidad
FROM nuevas n JOIN (VALUES
    ('demo-ficha-salsa', 'demo-rec-tomate', 95), ('demo-ficha-salsa', 'demo-rec-cilantro', 5),
    ('demo-ficha-crema', 'demo-rec-yogur', 96), ('demo-ficha-crema', 'demo-rec-cilantro', 4),
    ('demo-ficha-taco', 'demo-rec-tortilla', 1), ('demo-ficha-taco', 'demo-rec-salsa', 20),
    ('demo-ficha-tostada', 'demo-rec-tortilla', 1), ('demo-ficha-tostada', 'demo-rec-salsa', 15),
    ('demo-ficha-tostada', 'demo-rec-crema', 12.5)
) AS i(receta_id, producto_id, cantidad) ON i.receta_id = n.id;
COMMIT;
