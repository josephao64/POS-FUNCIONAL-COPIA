BEGIN;

-- 1. Categorías de productos
INSERT INTO categorias_productos (id, nombre, activa, orden, created_at)
VALUES 
    (gen_random_uuid()::text, 'Tacos', true, 1, now()),
    (gen_random_uuid()::text, 'Especialidades', true, 2, now()),
    (gen_random_uuid()::text, 'Bebidas', true, 3, now()),
    (gen_random_uuid()::text, 'Snacks & Dulces', true, 4, now()),
    (gen_random_uuid()::text, 'Acompañamientos', true, 5, now()),
    (gen_random_uuid()::text, 'Postres', true, 6, now())
ON CONFLICT (lower(btrim(nombre))) DO UPDATE 
SET activa = true, orden = EXCLUDED.orden;

-- 2. Productos de prueba
-- 2.1 Snacks con fotos demostrativas
INSERT INTO productos (id, nombre, unidad, categoria, activo, vendible, tipo, codigo, codigo_barras, precio_venta, costo_unitario, stock_minimo, created_by, created_at, updated_at)
VALUES
    ('0ae20ad7-1e66-4ec0-96a2-c9114edae8fd', 'Lucas Skwinkles Chunks', 'Unidad', 'Snacks & Dulces', true, true, 'NoTransformado', 'SNK-001', '7401011', 12.00, 6.00, 5.000, jsonb_build_object('datosPrueba', true, 'datosPruebaId', 'demo-pos-20261107'), now(), now()),
    ('b9df9b80-aa4d-4480-ab18-ec430d14e6f8', 'Lucas Muecas Chamoy', 'Unidad', 'Snacks & Dulces', true, true, 'NoTransformado', 'SNK-002', '7401012', 10.00, 5.00, 5.000, jsonb_build_object('datosPrueba', true, 'datosPruebaId', 'demo-pos-20261107'), now(), now()),
    ('8236c005-ec9c-45e4-938c-d45bbf2f6533', 'Lucas Gusano Chamoy', 'Unidad', 'Snacks & Dulces', true, true, 'NoTransformado', 'SNK-003', '7401013', 8.00, 4.00, 5.000, jsonb_build_object('datosPrueba', true, 'datosPruebaId', 'demo-pos-20261107'), now(), now()),
    ('33e28e14-2a53-4d7b-bb3a-22357226c58a', 'Skwinkles Salsagheti', 'Unidad', 'Snacks & Dulces', true, true, 'NoTransformado', 'SNK-004', '7401014', 12.00, 6.00, 5.000, jsonb_build_object('datosPrueba', true, 'datosPruebaId', 'demo-pos-20261107'), now(), now()),
    ('d97054dc-8a0d-4148-85ec-4fc2889627ba', 'Elotitos Preparados con Chile', 'Unidad', 'Snacks & Dulces', true, true, 'NoTransformado', 'SNK-005', '7401015', 15.00, 7.00, 5.000, jsonb_build_object('datosPrueba', true, 'datosPruebaId', 'demo-pos-20261107'), now(), now())
ON CONFLICT (lower(btrim(nombre))) DO UPDATE 
SET precio_venta = EXCLUDED.precio_venta, costo_unitario = EXCLUDED.costo_unitario, categoria = EXCLUDED.categoria, activo = true, vendible = true, updated_at = now();

-- 2.2 Tacos
INSERT INTO productos (id, nombre, unidad, categoria, activo, vendible, tipo, codigo, codigo_barras, precio_venta, costo_unitario, stock_minimo, created_by, created_at, updated_at)
VALUES
    (gen_random_uuid()::text, 'Tacos al Pastor (Orden de 3)', 'Orden', 'Tacos', true, true, 'NoTransformado', 'TAC-001', '7401001', 25.00, 11.00, 10.000, jsonb_build_object('datosPrueba', true, 'datosPruebaId', 'demo-pos-20261107'), now(), now()),
    (gen_random_uuid()::text, 'Tacos de Asada (Orden de 3)', 'Orden', 'Tacos', true, true, 'NoTransformado', 'TAC-002', '7401002', 28.00, 13.00, 10.000, jsonb_build_object('datosPrueba', true, 'datosPruebaId', 'demo-pos-20261107'), now(), now()),
    (gen_random_uuid()::text, 'Tacos de Birria con Consomé', 'Orden', 'Tacos', true, true, 'NoTransformado', 'TAC-003', '7401003', 35.00, 16.00, 8.000, jsonb_build_object('datosPrueba', true, 'datosPruebaId', 'demo-pos-20261107'), now(), now()),
    (gen_random_uuid()::text, 'Tacos de Carnitas Michoacán', 'Orden', 'Tacos', true, true, 'NoTransformado', 'TAC-004', '7401004', 26.00, 12.00, 10.000, jsonb_build_object('datosPrueba', true, 'datosPruebaId', 'demo-pos-20261107'), now(), now())
ON CONFLICT (lower(btrim(nombre))) DO UPDATE 
SET precio_venta = EXCLUDED.precio_venta, costo_unitario = EXCLUDED.costo_unitario, categoria = EXCLUDED.categoria, activo = true, vendible = true, updated_at = now();

-- 2.3 Especialidades
INSERT INTO productos (id, nombre, unidad, categoria, activo, vendible, tipo, codigo, codigo_barras, precio_venta, costo_unitario, stock_minimo, created_by, created_at, updated_at)
VALUES
    (gen_random_uuid()::text, 'Gringa de Pastor Especial', 'Unidad', 'Especialidades', true, true, 'NoTransformado', 'ESP-001', '7401021', 32.00, 14.00, 5.000, jsonb_build_object('datosPrueba', true, 'datosPruebaId', 'demo-pos-20261107'), now(), now()),
    (gen_random_uuid()::text, 'Quesadilla de Asada en Harina', 'Unidad', 'Especialidades', true, true, 'NoTransformado', 'ESP-002', '7401022', 30.00, 13.50, 5.000, jsonb_build_object('datosPrueba', true, 'datosPruebaId', 'demo-pos-20261107'), now(), now()),
    (gen_random_uuid()::text, 'Torta de Asada Gigante', 'Unidad', 'Especialidades', true, true, 'NoTransformado', 'ESP-003', '7401023', 35.00, 15.00, 5.000, jsonb_build_object('datosPrueba', true, 'datosPruebaId', 'demo-pos-20261107'), now(), now()),
    (gen_random_uuid()::text, 'Burrito Mixto Especial', 'Unidad', 'Especialidades', true, true, 'NoTransformado', 'ESP-004', '7401024', 38.00, 17.00, 5.000, jsonb_build_object('datosPrueba', true, 'datosPruebaId', 'demo-pos-20261107'), now(), now())
ON CONFLICT (lower(btrim(nombre))) DO UPDATE 
SET precio_venta = EXCLUDED.precio_venta, costo_unitario = EXCLUDED.costo_unitario, categoria = EXCLUDED.categoria, activo = true, vendible = true, updated_at = now();

-- 2.4 Bebidas
INSERT INTO productos (id, nombre, unidad, categoria, activo, vendible, tipo, codigo, codigo_barras, precio_venta, costo_unitario, stock_minimo, created_by, created_at, updated_at)
VALUES
    (gen_random_uuid()::text, 'Horchata Artesanal 500ml', 'Vaso', 'Bebidas', true, true, 'NoTransformado', 'BEB-001', '7401031', 12.00, 4.50, 10.000, jsonb_build_object('datosPrueba', true, 'datosPruebaId', 'demo-pos-20261107'), now(), now()),
    (gen_random_uuid()::text, 'Jamaica Artesanal 500ml', 'Vaso', 'Bebidas', true, true, 'NoTransformado', 'BEB-002', '7401032', 12.00, 4.50, 10.000, jsonb_build_object('datosPrueba', true, 'datosPruebaId', 'demo-pos-20261107'), now(), now()),
    (gen_random_uuid()::text, 'Coca-Cola Vidrio 355ml', 'Botella', 'Bebidas', true, true, 'NoTransformado', 'BEB-003', '7401033', 10.00, 5.50, 15.000, jsonb_build_object('datosPrueba', true, 'datosPruebaId', 'demo-pos-20261107'), now(), now()),
    (gen_random_uuid()::text, 'Cerveza Corona 355ml', 'Botella', 'Bebidas', true, true, 'NoTransformado', 'BEB-004', '7401034', 20.00, 11.00, 10.000, jsonb_build_object('datosPrueba', true, 'datosPruebaId', 'demo-pos-20261107'), now(), now()),
    (gen_random_uuid()::text, 'Agua Pura 600ml', 'Botella', 'Bebidas', true, true, 'NoTransformado', 'BEB-005', '7401035', 6.00, 2.50, 10.000, jsonb_build_object('datosPrueba', true, 'datosPruebaId', 'demo-pos-20261107'), now(), now())
ON CONFLICT (lower(btrim(nombre))) DO UPDATE 
SET precio_venta = EXCLUDED.precio_venta, costo_unitario = EXCLUDED.costo_unitario, categoria = EXCLUDED.categoria, activo = true, vendible = true, updated_at = now();

-- 2.5 Acompañamientos
INSERT INTO productos (id, nombre, unidad, categoria, activo, vendible, tipo, codigo, codigo_barras, precio_venta, costo_unitario, stock_minimo, created_by, created_at, updated_at)
VALUES
    (gen_random_uuid()::text, 'Guacamole con Totopos', 'Porción', 'Acompañamientos', true, true, 'NoTransformado', 'ACO-001', '7401041', 18.00, 7.00, 5.000, jsonb_build_object('datosPrueba', true, 'datosPruebaId', 'demo-pos-20261107'), now(), now()),
    (gen_random_uuid()::text, 'Frijoles Charros', 'Porción', 'Acompañamientos', true, true, 'NoTransformado', 'ACO-002', '7401042', 15.00, 5.50, 5.000, jsonb_build_object('datosPrueba', true, 'datosPruebaId', 'demo-pos-20261107'), now(), now()),
    (gen_random_uuid()::text, 'Cebollitas Cambray Asadas', 'Porción', 'Acompañamientos', true, true, 'NoTransformado', 'ACO-003', '7401043', 12.00, 4.00, 5.000, jsonb_build_object('datosPrueba', true, 'datosPruebaId', 'demo-pos-20261107'), now(), now())
ON CONFLICT (lower(btrim(nombre))) DO UPDATE 
SET precio_venta = EXCLUDED.precio_venta, costo_unitario = EXCLUDED.costo_unitario, categoria = EXCLUDED.categoria, activo = true, vendible = true, updated_at = now();

-- 2.6 Postres
INSERT INTO productos (id, nombre, unidad, categoria, activo, vendible, tipo, codigo, codigo_barras, precio_venta, costo_unitario, stock_minimo, created_by, created_at, updated_at)
VALUES
    (gen_random_uuid()::text, 'Flan Casero Napolitano', 'Porción', 'Postres', true, true, 'NoTransformado', 'POS-001', '7401051', 15.00, 6.00, 5.000, jsonb_build_object('datosPrueba', true, 'datosPruebaId', 'demo-pos-20261107'), now(), now()),
    (gen_random_uuid()::text, 'Pastel Tres Leches', 'Porción', 'Postres', true, true, 'NoTransformado', 'POS-002', '7401052', 18.00, 7.50, 5.000, jsonb_build_object('datosPrueba', true, 'datosPruebaId', 'demo-pos-20261107'), now(), now())
ON CONFLICT (lower(btrim(nombre))) DO UPDATE 
SET precio_venta = EXCLUDED.precio_venta, costo_unitario = EXCLUDED.costo_unitario, categoria = EXCLUDED.categoria, activo = true, vendible = true, updated_at = now();

-- 3. Existencias en todas las sucursales activas (50 unidades de inventario para cada producto)
INSERT INTO inventario_existencias (sucursal_id, producto_id, cantidad, updated_at)
SELECT s.id, p.id, 50.000, now()
FROM sucursales s
CROSS JOIN productos p
WHERE s.activo = true AND p.activo = true AND p.vendible = true
ON CONFLICT (sucursal_id, producto_id) DO UPDATE 
SET cantidad = 50.000, updated_at = now();

-- 4. Movimientos iniciales de kardex
INSERT INTO inventario_movimientos (id, sucursal_id, producto_id, tipo, cantidad, costo_unitario, referencia, observacion, created_at)
SELECT 
    gen_random_uuid()::text,
    s.id,
    p.id,
    'Ajuste',
    50.000,
    p.costo_unitario,
    'DEMO-INICIAL-2026',
    'Carga inicial de productos de prueba con inventario',
    now()
FROM sucursales s
CROSS JOIN productos p
WHERE s.activo = true AND p.activo = true AND p.vendible = true
AND NOT EXISTS (
    SELECT 1 FROM inventario_movimientos m 
    WHERE m.sucursal_id = s.id AND m.producto_id = p.id AND m.referencia = 'DEMO-INICIAL-2026'
);

COMMIT;

