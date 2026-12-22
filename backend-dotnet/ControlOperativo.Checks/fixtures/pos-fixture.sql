-- Datos exclusivos de QA para PosFixtureChecks. Solo ejecutar en una base efímera.
BEGIN;

INSERT INTO cajas_fisicas(id,sucursal_id,nombre,terminal,activa)
VALUES
  ('qa-caja-que-taco-1-2','que-taco-1','Caja QA 2','QA-02',true),
  ('qa-caja-que-taco-1-3','que-taco-1','Caja QA 3','QA-03',true),
  ('qa-caja-que-taco-1-4','que-taco-1','Caja QA 4','QA-04',true),
  ('qa-caja-que-taco-1-5','que-taco-1','Caja QA 5','QA-05',true)
ON CONFLICT (id) DO NOTHING;

INSERT INTO usuarios(uid, username, email, email_lower, role, sucursal_id, disabled)
VALUES
  ('cajero-prueba', 'cajero-prueba', 'cajero-prueba@example.invalid', 'cajero-prueba@example.invalid', 'viewer', 'que-taco-1', false),
  ('cajero-dos', 'cajero-dos', 'cajero-dos@example.invalid', 'cajero-dos@example.invalid', 'viewer', 'que-taco-2', false),
  ('cajero-tres', 'cajero-tres', 'cajero-tres@example.invalid', 'cajero-tres@example.invalid', 'viewer', 'que-taco-1', false),
  ('cajero-concurrente', 'cajero-concurrente', 'cajero-concurrente@example.invalid', 'cajero-concurrente@example.invalid', 'viewer', 'que-taco-1', false),
  ('cajero-cuatro', 'cajero-cuatro', 'cajero-cuatro@example.invalid', 'cajero-cuatro@example.invalid', 'viewer', 'que-taco-1', false),
  ('cajero-cinco', 'cajero-cinco', 'cajero-cinco@example.invalid', 'cajero-cinco@example.invalid', 'viewer', 'que-taco-1', false),
  ('admin-prueba', 'admin-prueba', 'admin-prueba@example.invalid', 'admin-prueba@example.invalid', 'admin', 'que-taco-1', false),
  ('superadmin-prueba', 'superadmin-prueba', 'superadmin-prueba@example.invalid', 'superadmin-prueba@example.invalid', 'superadmin', NULL, false)
ON CONFLICT (uid) DO NOTHING;

INSERT INTO productos(id, nombre, unidad, categoria, activo, codigo, codigo_barras, precio_venta,
                      costo_unitario, stock_minimo, vendible, tipo, updated_at)
VALUES
  ('producto-dotnet', 'Producto POS QA', 'Unidad', 'QA', true, 'QA-POS-1', 'QA-POS-1', 10, 0, 0, true, 'NoTransformado', now()),
  ('producto-concurrente', 'Producto concurrencia QA', 'Unidad', 'QA', true, 'QA-POS-2', 'QA-POS-2', 10, 0, 0, true, 'NoTransformado', now()),
  ('producto-compra', 'Producto compra QA', 'Unidad', 'QA', true, 'QA-COMPRA-1', 'QA-COMPRA-1', 10, 4, 0, true, 'NoTransformado', now())
ON CONFLICT (id) DO UPDATE SET activo=true, vendible=true, tipo='NoTransformado';

INSERT INTO productos(id, nombre, unidad, categoria, activo, codigo, codigo_barras, precio_venta,
                      costo_unitario, stock_minimo, vendible, tipo, updated_at)
VALUES
  ('receta-base-qa', 'Insumo base receta QA', 'kg', 'QA', true, 'QA-REC-1', 'QA-REC-1', 0, 1, 0, false, 'Insumo', now()),
  ('receta-sub-qa', 'Subreceta QA', 'kg', 'QA', true, 'QA-REC-2', 'QA-REC-2', 0, 0, 0, false, 'Insumo', now()),
  ('receta-sub-inactiva-qa', 'Subreceta inactiva QA', 'kg', 'QA', true, 'QA-REC-3', 'QA-REC-3', 0, 0, 0, false, 'Insumo', now()),
  ('receta-plato-qa', 'Plato receta QA', 'Unidad', 'QA', true, 'QA-REC-4', 'QA-REC-4', 20, 0, 0, true, 'Transformado', now())
ON CONFLICT (id) DO UPDATE SET activo=true;

INSERT INTO productos(id, nombre, unidad, categoria, activo, codigo, codigo_barras, precio_venta,
                      costo_unitario, stock_minimo, vendible, tipo, updated_at)
VALUES
  ('node-rec-base', 'Insumo base rutas Node QA', 'kg', 'QA', true, 'QA-NODE-1', 'QA-NODE-1', 0, 1, 0, false, 'Insumo', now()),
  ('node-rec-sub', 'Subreceta rutas Node QA', 'kg', 'QA', true, 'QA-NODE-2', 'QA-NODE-2', 0, 0, 0, false, 'Insumo', now()),
  ('node-rec-sub-2', 'Subreceta dos rutas Node QA', 'kg', 'QA', true, 'QA-NODE-3', 'QA-NODE-3', 0, 0, 0, false, 'Insumo', now()),
  ('node-rec-sub-3', 'Subreceta tres rutas Node QA', 'kg', 'QA', true, 'QA-NODE-6', 'QA-NODE-6', 0, 0, 0, false, 'Insumo', now()),
  ('node-rec-plato', 'Plato rutas Node QA', 'Unidad', 'QA', true, 'QA-NODE-4', 'QA-NODE-4', 20, 0, 0, true, 'Transformado', now()),
  ('node-rec-plato-3', 'Plato tres rutas Node QA', 'Unidad', 'QA', true, 'QA-NODE-5', 'QA-NODE-5', 20, 0, 0, true, 'Transformado', now())
ON CONFLICT (id) DO UPDATE SET activo=true;

INSERT INTO inventario_existencias(sucursal_id, producto_id, cantidad, updated_at)
VALUES ('que-taco-1', 'producto-dotnet', 2, now()),
       ('que-taco-1', 'producto-concurrente', 1, now()),
       ('que-taco-1', 'producto-compra', 0, now()),
       ('que-taco-1', 'receta-base-qa', 10, now()),
       ('que-taco-1', 'node-rec-base', 100, now())
ON CONFLICT (sucursal_id, producto_id) DO UPDATE SET cantidad=EXCLUDED.cantidad, updated_at=now();

INSERT INTO aperturas(id, fecha, sucursal_id, turno_id, usuario_uid, username, inicio_at,
                      efectivo_inicial, estado, created_at, updated_at)
VALUES ('turno-prueba', (now() AT TIME ZONE 'America/Guatemala')::date, 'que-taco-1', 'dia',
        'cajero-prueba', 'cajero-prueba', now(), 0, 'Abierto', now(), now())
ON CONFLICT (id) DO NOTHING;

-- Controles del POS: sucursal propia, cajero, administrador y una receta de venta.
INSERT INTO usuarios(uid, username, email, email_lower, role, sucursal_id, disabled)
VALUES
  ('cajero-controles', 'cajero-controles', 'cajero-controles@example.invalid', 'cajero-controles@example.invalid', 'viewer', 'los-esquite', false),
  ('admin-controles', 'admin-controles', 'admin-controles@example.invalid', 'admin-controles@example.invalid', 'admin', 'los-esquite', false)
ON CONFLICT (uid) DO NOTHING;

INSERT INTO productos(id, nombre, unidad, categoria, activo, codigo, codigo_barras, precio_venta,
                      costo_unitario, stock_minimo, vendible, tipo, updated_at)
VALUES
  ('plato-controles', 'Plato controles QA', 'Unidad', 'QA', true, 'QA-CTL-1', 'QA-CTL-1', 10, 0, 0, true, 'Transformado', now()),
  ('insumo-controles', 'Insumo controles QA', 'kg', 'QA', true, 'QA-CTL-2', 'QA-CTL-2', 0, 1, 0, false, 'Insumo', now())
ON CONFLICT (id) DO UPDATE SET activo=true;

INSERT INTO recetas(id, producto_id, rendimiento, modo_consumo, activa)
VALUES ('receta-controles', 'plato-controles', 1, 'venta', true)
ON CONFLICT (producto_id) DO NOTHING;
INSERT INTO receta_ingredientes(receta_id, producto_id, cantidad)
VALUES ('receta-controles', 'insumo-controles', 1)
ON CONFLICT (receta_id, producto_id) DO NOTHING;

INSERT INTO inventario_existencias(sucursal_id, producto_id, cantidad, updated_at)
VALUES ('los-esquite', 'insumo-controles', 100, now())
ON CONFLICT (sucursal_id, producto_id) DO UPDATE SET cantidad=EXCLUDED.cantidad, updated_at=now();

INSERT INTO aperturas(id, fecha, sucursal_id, turno_id, usuario_uid, username, inicio_at,
                      efectivo_inicial, estado, created_at, updated_at)
VALUES ('turno-controles', (now() AT TIME ZONE 'America/Guatemala')::date, 'los-esquite', 'dia',
        'cajero-controles', 'cajero-controles', now(), 0, 'Abierto', now(), now())
ON CONFLICT (id) DO NOTHING;

COMMIT;
