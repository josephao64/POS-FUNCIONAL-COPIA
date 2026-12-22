-- 019: modalidad de operación de caja por sucursal.
--   turnos         → el cajero elige Día, Noche o Día completo al abrir caja (como hasta ahora).
--   jornada_unica  → una sola apertura y cierre en el día: el turno es siempre "Día completo".
-- Incremental: no borra datos. Las sucursales existentes quedan "Por turnos".
BEGIN;
ALTER TABLE sucursales ADD COLUMN IF NOT EXISTS modalidad_caja TEXT NOT NULL DEFAULT 'turnos';
DO $$ BEGIN IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname='sucursales_modalidad_caja_valida') THEN
  ALTER TABLE sucursales ADD CONSTRAINT sucursales_modalidad_caja_valida CHECK (modalidad_caja IN ('turnos','jornada_unica'));
END IF; END $$;
COMMIT;
