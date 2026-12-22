-- Las ventas .NET anteriores asignaban numero con MAX(numero)+1 y no avanzaban
-- la secuencia de identidad. Sincronizarla antes de usar el valor generado.
BEGIN;
LOCK TABLE pos_ventas IN ACCESS EXCLUSIVE MODE;
SELECT setval(
  pg_get_serial_sequence('pos_ventas', 'numero'),
  COALESCE(MAX(numero), 1),
  MAX(numero) IS NOT NULL
)
FROM pos_ventas;
COMMIT;
