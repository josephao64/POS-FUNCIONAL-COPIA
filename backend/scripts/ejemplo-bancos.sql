-- Datos de EJEMPLO para ver el módulo Bancos (solo para pruebas locales; no es una migración).
-- Todo queda marcado con "[EJEMPLO]" y se borra con: backend/scripts/ejemplo-bancos-borrar.sql
-- Cargar:  docker exec -i que-taco-local-postgres-1 psql -U taqueria -d taqueria < backend/scripts/ejemplo-bancos.sql
BEGIN;

-- Cuentas (una cuenta compartida por Que Taco 1 y Que Taco 2)
INSERT INTO cuentas_bancarias (id, banco, nombre, titular, numero, tipo_cuenta, saldo_inicial, created_by) VALUES
  ('ejemplo-banrural', 'Banrural', '[EJEMPLO] Gladys', '[EJEMPLO] Gladys', 'EJ-3015-0001', 'Monetaria', 5000, '{"username":"ejemplo"}'),
  ('ejemplo-bac',      'BAC',      '[EJEMPLO] Que Taco Principal', '[EJEMPLO] Que Taco Principal', 'EJ-9020-0002', 'Monetaria', 8000, '{"username":"ejemplo"}'),
  ('ejemplo-bi',       'BI',       '[EJEMPLO] Operaciones', '[EJEMPLO] Operaciones', 'EJ-4410-0003', 'Ahorro', 3000, '{"username":"ejemplo"}')
ON CONFLICT (id) DO NOTHING;

INSERT INTO cuenta_bancaria_sucursales (cuenta_id, sucursal_id) VALUES
  ('ejemplo-banrural', 'que-taco-1'),
  ('ejemplo-bac', 'que-taco-1'), ('ejemplo-bac', 'que-taco-2'),
  ('ejemplo-bi', 'los-esquite')
ON CONFLICT DO NOTHING;

-- Movimientos de los últimos días (créditos y débitos)
INSERT INTO movimientos_bancarios (id, cuenta_id, fecha, naturaleza, tipo, descripcion, monto, referencia, sucursal_id, origen, created_by, created_at) VALUES
  ('ejemplo-m1', 'ejemplo-bac',      CURRENT_DATE - 6, 'entrada', 'deposito_manual', '[EJEMPLO] Depósito cierre Que Taco 1', 2500, 'BOL-1001', 'que-taco-1', 'manual', '{"username":"ejemplo"}', now() - interval '6 days'),
  ('ejemplo-m2', 'ejemplo-bac',      CURRENT_DATE - 5, 'salida',  'pago_proveedor',  '[EJEMPLO] Pago Coca-Cola',            800, 'FAC-4587', 'que-taco-1', 'manual', '{"username":"ejemplo"}', now() - interval '5 days'),
  ('ejemplo-m3', 'ejemplo-bac',      CURRENT_DATE - 4, 'salida',  'pago_servicio',   '[EJEMPLO] Pago energía eléctrica',     450, 'EEGSA-77', 'que-taco-2', 'manual', '{"username":"ejemplo"}', now() - interval '4 days'),
  ('ejemplo-m4', 'ejemplo-bac',      CURRENT_DATE - 3, 'entrada', 'deposito_manual', '[EJEMPLO] Depósito cierre Que Taco 2', 3200, 'BOL-1002', 'que-taco-2', 'manual', '{"username":"ejemplo"}', now() - interval '3 days'),
  ('ejemplo-m5', 'ejemplo-banrural', CURRENT_DATE - 2, 'entrada', 'otro_ingreso',    '[EJEMPLO] Transferencia recibida',    1000, 'TRF-5501', 'que-taco-1', 'manual', '{"username":"ejemplo"}', now() - interval '2 days'),
  ('ejemplo-m6', 'ejemplo-bi',       CURRENT_DATE - 1, 'salida',  'pago_proveedor',  '[EJEMPLO] Pago proveedor de carne',   1200, 'FAC-0912', 'los-esquite', 'manual', '{"username":"ejemplo"}', now() - interval '1 day')
ON CONFLICT (id) DO NOTHING;
COMMIT;
