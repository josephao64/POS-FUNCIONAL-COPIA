-- 004: logo/estado de sucursal y depósitos realizados. Idempotente: no borra datos.
BEGIN;
ALTER TABLE sucursales ADD COLUMN IF NOT EXISTS logo_url TEXT;
ALTER TABLE sucursales ADD COLUMN IF NOT EXISTS activo BOOLEAN NOT NULL DEFAULT true;
-- Solo completa logos vacíos; respeta los que el administrador ya haya configurado.
UPDATE sucursales SET logo_url='/img/que-taco-1.jpg' WHERE id='que-taco-1' AND logo_url IS NULL;
UPDATE sucursales SET logo_url='/img/que-taco-2.jpg' WHERE id='que-taco-2' AND logo_url IS NULL;
UPDATE sucursales SET logo_url='/img/los-esquites.jpg' WHERE id='los-esquite' AND logo_url IS NULL;

CREATE TABLE IF NOT EXISTS depositos (
  id TEXT PRIMARY KEY DEFAULT gen_random_uuid()::text,
  sucursal_id TEXT NOT NULL REFERENCES sucursales(id),
  apertura_id TEXT REFERENCES aperturas(id),
  fecha_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  monto NUMERIC(14,2) NOT NULL CHECK (monto > 0),
  usuario_uid TEXT NOT NULL REFERENCES usuarios(uid),
  username TEXT NOT NULL DEFAULT '',
  referencia TEXT NOT NULL DEFAULT '',
  observacion TEXT NOT NULL DEFAULT '',
  estado TEXT NOT NULL DEFAULT 'Registrado' CHECK (estado IN ('Registrado','Anulado')),
  anulado_por TEXT REFERENCES usuarios(uid),
  anulado_at TIMESTAMPTZ,
  created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  updated_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS depositos_sucursal_fecha_idx ON depositos(sucursal_id,fecha_at);
CREATE INDEX IF NOT EXISTS depositos_apertura_idx ON depositos(apertura_id);
COMMIT;
