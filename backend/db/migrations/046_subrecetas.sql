ALTER TABLE recetas ADD COLUMN IF NOT EXISTS es_subreceta boolean NOT NULL DEFAULT false;
