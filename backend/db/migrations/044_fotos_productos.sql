ALTER TABLE productos ADD COLUMN IF NOT EXISTS foto_actualizada_at timestamptz;
CREATE TABLE IF NOT EXISTS producto_fotos (producto_id text PRIMARY KEY REFERENCES productos(id) ON DELETE CASCADE, contenido bytea NOT NULL, actualizado_at timestamptz NOT NULL DEFAULT now());
