ALTER TABLE pos_ventas ADD COLUMN IF NOT EXISTS nit TEXT NOT NULL DEFAULT '';
CREATE INDEX IF NOT EXISTS pos_ventas_nit_lookup_idx ON pos_ventas (upper(btrim(nit)), created_at DESC) WHERE btrim(nit) <> '';
