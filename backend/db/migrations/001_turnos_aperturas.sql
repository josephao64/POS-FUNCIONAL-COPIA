-- 001: turnos y aperturas. Conserva cierres anteriores sin turno.
BEGIN;
CREATE TABLE IF NOT EXISTS turnos (
  id TEXT PRIMARY KEY,
  nombre TEXT NOT NULL UNIQUE,
  orden INTEGER NOT NULL DEFAULT 0,
  activo BOOLEAN NOT NULL DEFAULT true,
  created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
INSERT INTO turnos(id,nombre,orden) VALUES ('dia','Día',1),('noche','Noche',2)
ON CONFLICT (id) DO NOTHING;

ALTER TABLE cierres ADD COLUMN IF NOT EXISTS turno_id TEXT REFERENCES turnos(id);
ALTER TABLE cierres ADD COLUMN IF NOT EXISTS usuario_uid TEXT REFERENCES usuarios(uid) ON DELETE SET NULL;
ALTER TABLE cierres ADD COLUMN IF NOT EXISTS inicio_at TIMESTAMPTZ;
ALTER TABLE cierres ADD COLUMN IF NOT EXISTS cierre_at TIMESTAMPTZ;
ALTER TABLE cierres ADD COLUMN IF NOT EXISTS estado TEXT;
ALTER TABLE cierres ADD COLUMN IF NOT EXISTS apertura_id TEXT;
DO $$ BEGIN IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname='cierres_estado_valido') THEN ALTER TABLE cierres ADD CONSTRAINT cierres_estado_valido CHECK (estado IS NULL OR estado IN ('Abierto','Cerrado')); END IF; END $$;

CREATE TABLE IF NOT EXISTS aperturas (
  id TEXT PRIMARY KEY DEFAULT gen_random_uuid()::text,
  fecha DATE NOT NULL,
  sucursal_id TEXT NOT NULL REFERENCES sucursales(id),
  turno_id TEXT NOT NULL REFERENCES turnos(id),
  usuario_uid TEXT NOT NULL REFERENCES usuarios(uid),
  username TEXT NOT NULL,
  inicio_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  efectivo_inicial NUMERIC(14,2) NOT NULL CHECK (efectivo_inicial >= 0),
  estado TEXT NOT NULL DEFAULT 'Abierto' CHECK (estado IN ('Abierto','Cerrado')),
  cierre_at TIMESTAMPTZ,
  cierre_id TEXT REFERENCES cierres(id),
  created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  updated_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  CONSTRAINT apertura_estado_fechas CHECK ((estado='Abierto' AND cierre_at IS NULL AND cierre_id IS NULL) OR (estado='Cerrado' AND cierre_at IS NOT NULL AND cierre_id IS NOT NULL))
);
CREATE UNIQUE INDEX IF NOT EXISTS aperturas_activas_unicas ON aperturas(sucursal_id,turno_id,usuario_uid) WHERE estado='Abierto';
CREATE INDEX IF NOT EXISTS aperturas_busqueda_idx ON aperturas(fecha,sucursal_id,turno_id,usuario_uid);
CREATE UNIQUE INDEX IF NOT EXISTS cierres_apertura_unica ON cierres(apertura_id) WHERE apertura_id IS NOT NULL;
CREATE INDEX IF NOT EXISTS cierres_turno_usuario_idx ON cierres(fecha,sucursal_id,turno_id,usuario_uid);
DO $$ BEGIN IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname='cierres_apertura_fk') THEN ALTER TABLE cierres ADD CONSTRAINT cierres_apertura_fk FOREIGN KEY (apertura_id) REFERENCES aperturas(id); END IF; END $$;
INSERT INTO sucursales(id,nombre,empresa,ubicacion) VALUES ('que-taco-1','Que Taco 1','Que Taco','Que Taco 1'),('que-taco-2','Que Taco 2','Que Taco','Que Taco 2'),('los-esquite','Los Esquite','Los Esquite','Los Esquite') ON CONFLICT (id) DO NOTHING;
COMMIT;
