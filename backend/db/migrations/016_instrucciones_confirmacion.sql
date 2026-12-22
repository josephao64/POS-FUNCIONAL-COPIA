-- 016: confirmación de las instrucciones del efectivo al liquidar.
--   Pendiente   → generada, falta que el encargado la realice.
--   Realizada   → confirmada al liquidar: generó su movimiento real (liquidacion_id) con fecha, usuario y comprobante.
--   No realizada → el encargado no pudo hacerla; el administrador la modifica y vuelve a Pendiente.
-- Incremental: no borra datos. Las instrucciones existentes quedan Pendiente.
BEGIN;
ALTER TABLE instrucciones_liquidacion ADD COLUMN IF NOT EXISTS estado TEXT NOT NULL DEFAULT 'Pendiente';
DO $$ BEGIN IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname='instrucciones_estado_valido') THEN
  ALTER TABLE instrucciones_liquidacion ADD CONSTRAINT instrucciones_estado_valido CHECK (estado IN ('Pendiente','Realizada','No realizada'));
END IF; END $$;
ALTER TABLE instrucciones_liquidacion ADD COLUMN IF NOT EXISTS liquidacion_id TEXT REFERENCES liquidaciones(id);
ALTER TABLE instrucciones_liquidacion ADD COLUMN IF NOT EXISTS confirmado_por JSONB;
ALTER TABLE instrucciones_liquidacion ADD COLUMN IF NOT EXISTS confirmado_at TIMESTAMPTZ;
ALTER TABLE instrucciones_liquidacion ADD COLUMN IF NOT EXISTS archivo_url TEXT NOT NULL DEFAULT '';
ALTER TABLE instrucciones_liquidacion ADD COLUMN IF NOT EXISTS no_realizado_motivo TEXT NOT NULL DEFAULT '';
ALTER TABLE instrucciones_liquidacion ADD COLUMN IF NOT EXISTS no_realizado_por JSONB;
ALTER TABLE instrucciones_liquidacion ADD COLUMN IF NOT EXISTS no_realizado_at TIMESTAMPTZ;
COMMIT;
