BEGIN;
INSERT INTO turnos(id,nombre,orden,activo) VALUES
  ('dia','Día',1,true),('noche','Noche',2,true),('dia_completo','Día completo',3,true)
ON CONFLICT (id) DO UPDATE SET nombre=EXCLUDED.nombre, orden=EXCLUDED.orden, activo=true;
UPDATE turnos SET activo=false WHERE id NOT IN ('dia','noche','dia_completo');
COMMIT;
