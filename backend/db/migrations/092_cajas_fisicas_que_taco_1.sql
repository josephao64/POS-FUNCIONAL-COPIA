BEGIN;

-- Completa tres cajas físicas activas en QUE TACO 1 sin alterar cajas ni turnos existentes.
DO $$
DECLARE
  sucursal RECORD;
  cantidad INTEGER;
  numero INTEGER;
BEGIN
  IF (SELECT count(*) FROM sucursales WHERE activo AND upper(btrim(nombre)) = 'QUE TACO 1') > 1 THEN
    RAISE EXCEPTION 'Hay varias sucursales activas llamadas QUE TACO 1';
  END IF;

  FOR sucursal IN
    SELECT id FROM sucursales WHERE activo AND upper(btrim(nombre)) = 'QUE TACO 1'
  LOOP
    SELECT count(*) INTO cantidad FROM cajas_fisicas
      WHERE sucursal_id = sucursal.id AND activa;
    numero := 1;
    WHILE cantidad < 3 LOOP
      INSERT INTO cajas_fisicas (sucursal_id, nombre, activa)
        VALUES (sucursal.id, 'Caja ' || numero, TRUE)
        ON CONFLICT DO NOTHING;
      IF FOUND THEN
        cantidad := cantidad + 1;
      END IF;
      numero := numero + 1;
    END LOOP;
    RAISE NOTICE 'QUE TACO 1: % cajas físicas activas', cantidad;
  END LOOP;
END $$;

COMMIT;
