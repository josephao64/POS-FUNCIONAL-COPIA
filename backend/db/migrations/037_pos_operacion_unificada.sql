BEGIN;
ALTER TABLE pos_ventas ADD COLUMN IF NOT EXISTS nota TEXT NOT NULL DEFAULT '';
CREATE TABLE IF NOT EXISTS entradas_caja (
 id TEXT PRIMARY KEY,
 apertura_id TEXT NOT NULL REFERENCES aperturas(id),
 usuario_uid TEXT NOT NULL REFERENCES usuarios(uid),
 monto NUMERIC(14,2) NOT NULL CHECK (monto>0),
 descripcion TEXT NOT NULL,
 referencia TEXT NOT NULL DEFAULT '',
 created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS entradas_caja_apertura_idx ON entradas_caja(apertura_id);
COMMIT;
