ALTER TABLE pos_venta_items ADD COLUMN IF NOT EXISTS receta_snapshot JSONB NOT NULL DEFAULT '[]'::jsonb;
ALTER TABLE comanda_items ADD COLUMN IF NOT EXISTS receta_snapshot JSONB NOT NULL DEFAULT '[]'::jsonb;
