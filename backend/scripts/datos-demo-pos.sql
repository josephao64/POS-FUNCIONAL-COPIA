-- Precios y existencias de muestra para los 18 productos de venta directa del catálogo.
-- Todos los valores son provisionales (GTQ); la marca datosPrueba evita confundirlos con precios confirmados.
BEGIN;

WITH demo(codigo, precio, cantidad) AS (VALUES
  ('NT-001',8.00,20), ('NT-002',8.00,20), ('NT-003',8.00,20), ('NT-004',8.00,20),
  ('NT-005',8.00,20), ('NT-006',3.00,24), ('NT-007',5.00,20), ('NT-008',5.00,20),
  ('NT-009',2.00,30), ('NT-010',5.00,20), ('NT-011',5.00,20), ('NT-012',2.00,30),
  ('NT-013',8.00,20), ('NT-014',8.00,20), ('NT-015',10.00,15), ('NT-016',5.00,20),
  ('NT-017',5.00,20), ('NT-018',5.00,20)
)
UPDATE productos p SET precio_venta=d.precio, unidad='Unidad', vendible=true,
  created_by=COALESCE(p.created_by,'{}'::jsonb)||'{"datosPrueba":true,"datosPruebaId":"demo-pos-v1"}'::jsonb,
  updated_at=now()
FROM demo d WHERE p.codigo=d.codigo
  AND (p.created_by->>'uid'='catalogo-prueba' OR p.created_by->>'datosPruebaId'='demo-pos-v1');

WITH demo(codigo, cantidad) AS (VALUES
  ('NT-001',20), ('NT-002',20), ('NT-003',20), ('NT-004',20), ('NT-005',20), ('NT-006',24),
  ('NT-007',20), ('NT-008',20), ('NT-009',30), ('NT-010',20), ('NT-011',20), ('NT-012',30),
  ('NT-013',20), ('NT-014',20), ('NT-015',15), ('NT-016',20), ('NT-017',20), ('NT-018',20)
), seleccion AS (
  SELECT s.id AS sucursal_id,p.id AS producto_id,d.cantidad
  FROM demo d JOIN productos p ON p.codigo=d.codigo
  CROSS JOIN sucursales s
  WHERE (p.created_by->>'uid'='catalogo-prueba' OR p.created_by->>'datosPruebaId'='demo-pos-v1')
    AND s.id IN ('que-taco-1','que-taco-2','los-esquite') AND s.activo
), nuevos AS (
  INSERT INTO inventario_existencias(sucursal_id,producto_id,cantidad)
  SELECT sucursal_id,producto_id,cantidad FROM seleccion
  ON CONFLICT(sucursal_id,producto_id) DO NOTHING
  RETURNING sucursal_id,producto_id,cantidad
)
INSERT INTO inventario_movimientos(sucursal_id,producto_id,tipo,cantidad,costo_unitario,referencia,observacion,actor_uid)
SELECT n.sucursal_id,n.producto_id,'Apertura',n.cantidad,0,'demo-pos-v1',
  'Existencia inicial de prueba para validar POS; no es conteo físico confirmado.',
  (SELECT uid FROM usuarios WHERE username='superadmin' LIMIT 1)
FROM nuevos n;

COMMIT;
