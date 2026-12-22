-- 010: instrucciones para el encargado sobre qué hacer con el efectivo de un cierre.
-- Incremental: no borra datos. Son indicaciones editables (no mueven dinero); el movimiento real
-- se sigue registrando en liquidaciones.
BEGIN;

CREATE TABLE IF NOT EXISTS instrucciones_liquidacion (
  id TEXT PRIMARY KEY DEFAULT gen_random_uuid()::text,
  cierre_id TEXT NOT NULL REFERENCES cierres(id),
  orden INT NOT NULL DEFAULT 0,
  tipo TEXT NOT NULL CHECK (tipo IN ('depositar','proveedor','servicio','propietario','otro')),
  destino TEXT NOT NULL,
  monto NUMERIC(14,2) NOT NULL CHECK (monto > 0),
  banco TEXT NOT NULL DEFAULT '',
  cuenta TEXT NOT NULL DEFAULT '',
  referencia TEXT NOT NULL DEFAULT '',
  created_by JSONB NOT NULL,
  created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  updated_by JSONB,
  updated_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS instrucciones_liquidacion_cierre_idx ON instrucciones_liquidacion(cierre_id, orden);
COMMIT;
