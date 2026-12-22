BEGIN;

ALTER TABLE aperturas
  ADD COLUMN IF NOT EXISTS arqueo_apertura JSONB NOT NULL DEFAULT '[]'::jsonb,
  ADD COLUMN IF NOT EXISTS caja_id TEXT,
  ADD COLUMN IF NOT EXISTS relevo_desde_apertura_id TEXT;

CREATE TABLE IF NOT EXISTS cajas_fisicas (
  id TEXT PRIMARY KEY DEFAULT gen_random_uuid()::text,
  sucursal_id TEXT NOT NULL REFERENCES sucursales(id),
  nombre TEXT NOT NULL,
  terminal TEXT,
  activa BOOLEAN NOT NULL DEFAULT TRUE,
  created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  updated_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  CONSTRAINT cajas_fisicas_nombre_no_vacio CHECK (length(trim(nombre)) BETWEEN 1 AND 80),
  CONSTRAINT cajas_fisicas_terminal_largo CHECK (terminal IS NULL OR length(trim(terminal)) <= 80)
);
CREATE UNIQUE INDEX IF NOT EXISTS cajas_fisicas_sucursal_nombre_unico
  ON cajas_fisicas(sucursal_id, lower(trim(nombre)));
CREATE INDEX IF NOT EXISTS cajas_fisicas_sucursal_activas_idx
  ON cajas_fisicas(sucursal_id, activa);
-- Keep existing branches operable after rollout. Superadmin can register additional named terminals.
INSERT INTO cajas_fisicas(id,sucursal_id,nombre,terminal)
SELECT 'caja-principal-'||s.id,s.id,'Caja principal',NULL
FROM sucursales s WHERE s.activo
  AND NOT EXISTS (SELECT 1 FROM cajas_fisicas c WHERE c.sucursal_id=s.id)
ON CONFLICT DO NOTHING;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname='aperturas_caja_fisica_fk') THEN
    ALTER TABLE aperturas ADD CONSTRAINT aperturas_caja_fisica_fk
      FOREIGN KEY (caja_id) REFERENCES cajas_fisicas(id) ON DELETE RESTRICT;
  END IF;
END $$;
DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname='aperturas_relevo_anterior_fk') THEN
    ALTER TABLE aperturas ADD CONSTRAINT aperturas_relevo_anterior_fk
      FOREIGN KEY (relevo_desde_apertura_id) REFERENCES aperturas(id) ON DELETE RESTRICT;
  END IF;
END $$;
CREATE UNIQUE INDEX IF NOT EXISTS aperturas_caja_fisica_activa_unica
  ON aperturas(caja_id) WHERE caja_id IS NOT NULL AND estado='Abierto';

CREATE TABLE IF NOT EXISTS configuracion_arqueo_caja (
  id TEXT PRIMARY KEY CHECK (id='global'),
  denominaciones JSONB NOT NULL CHECK (jsonb_typeof(denominaciones)='array'),
  updated_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  updated_by_uid TEXT
);
INSERT INTO configuracion_arqueo_caja(id,denominaciones)
VALUES ('global', '[{"tipo":"Billete","valor":200},{"tipo":"Billete","valor":100},{"tipo":"Billete","valor":50},{"tipo":"Billete","valor":20},{"tipo":"Billete","valor":10},{"tipo":"Billete","valor":5},{"tipo":"Moneda","valor":1},{"tipo":"Moneda","valor":0.5},{"tipo":"Moneda","valor":0.25},{"tipo":"Moneda","valor":0.1},{"tipo":"Moneda","valor":0.05}]'::jsonb)
ON CONFLICT (id) DO NOTHING;

COMMIT;
