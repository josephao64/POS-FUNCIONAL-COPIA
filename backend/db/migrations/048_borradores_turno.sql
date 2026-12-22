CREATE TABLE IF NOT EXISTS borradores_turno (
 id text PRIMARY KEY,
 apertura_id text NOT NULL,
 tipo text NOT NULL CHECK(tipo IN ('compra','gasto')),
 datos text NOT NULL,
 actualizado timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS borradores_turno_apertura ON borradores_turno(apertura_id);
