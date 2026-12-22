BEGIN;
CREATE TABLE IF NOT EXISTS turno_gastos (
  id TEXT PRIMARY KEY DEFAULT gen_random_uuid()::text,
  apertura_id TEXT NOT NULL REFERENCES aperturas(id),
  gasto JSONB NOT NULL,
  pago_ids TEXT[] NOT NULL DEFAULT '{}',
  created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS turno_gastos_apertura_idx ON turno_gastos(apertura_id,created_at);
COMMIT;
