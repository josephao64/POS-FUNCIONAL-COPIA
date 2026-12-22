-- backend/db/schema.sql
-- Esquema PostgreSQL que reemplaza las colecciones de Firestore:
--   usuarios, sucursales, cierres, pagos, categorias
-- Los IDs se mantienen como TEXT para conservar los IDs de Firestore durante la migración.
-- Aplicar con:  psql "$DATABASE_URL" -f backend/db/schema.sql
-- (Es idempotente: se puede volver a correr.)

BEGIN;

/* =========================================================
   Helpers
   ========================================================= */

-- Equivalente de num() en frontend/src/utils/kpi.js.
-- Acepta "Q 1,234.56", "1.234,56", "12,5", etc. Devuelve 0 si no es numérico.
CREATE OR REPLACE FUNCTION safe_num(v text)
RETURNS numeric
LANGUAGE plpgsql
IMMUTABLE
AS $$
DECLARE
  s text;
BEGIN
  IF v IS NULL THEN
    RETURN 0;
  END IF;

  s := regexp_replace(trim(v), '[^0-9.,-]', '', 'g');

  IF position('.' IN s) = 0 AND length(s) - length(replace(s, ',', '')) = 1 THEN
    -- coma como decimal cuando no hay punto
    s := replace(s, ',', '.');
  ELSE
    -- quita separadores de miles estilo US
    s := replace(s, ',', '');
  END IF;

  -- parseFloat: toma el prefijo numérico válido
  s := substring(s FROM '^-?[0-9]*\.?[0-9]+');
  IF s IS NULL THEN
    RETURN 0;
  END IF;
  RETURN s::numeric;
EXCEPTION WHEN others THEN
  RETURN 0;
END;
$$;

/* =========================================================
   Tablas
   ========================================================= */

CREATE TABLE IF NOT EXISTS sucursales (
  id              TEXT PRIMARY KEY,
  nombre          TEXT NOT NULL DEFAULT '',
  empresa         TEXT NOT NULL DEFAULT '',
  ubicacion       TEXT NOT NULL DEFAULT '',
  kpi_depositos   NUMERIC(14,2) NOT NULL DEFAULT 0,
  reserva_apertura NUMERIC(14,2) NOT NULL DEFAULT 0,
  logo_url        TEXT,                        -- ruta pública del logo (/img/...); NULL = ícono genérico
  activo          BOOLEAN NOT NULL DEFAULT true,
  extras         JSONB NOT NULL DEFAULT '{}'::jsonb,
  created_at      TIMESTAMPTZ NOT NULL DEFAULT now(),
  updated_at      TIMESTAMPTZ NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS usuarios (
  uid             TEXT PRIMARY KEY,           -- UID de Firebase Auth
  username        TEXT NOT NULL DEFAULT '',
  email           TEXT NOT NULL DEFAULT '',
  email_lower     TEXT NOT NULL DEFAULT '',
  role            TEXT NOT NULL DEFAULT 'viewer' CHECK (role IN ('superadmin', 'admin', 'viewer', 'cocina', 'inventario')),
  sucursal_id     TEXT REFERENCES sucursales(id) ON DELETE SET NULL,
  disabled        BOOLEAN NOT NULL DEFAULT false,
  created_at      TIMESTAMPTZ NOT NULL DEFAULT now(),
  updated_at      TIMESTAMPTZ NOT NULL DEFAULT now()
);
-- Un correo = una cuenta (sin distinguir mayúsculas). Requerido por el upsert de create-admin.
CREATE UNIQUE INDEX IF NOT EXISTS usuarios_email_lower_uq ON usuarios (email_lower);
-- Hash bcrypt de la contraseña. NULL = el usuario aún no puede iniciar sesión (lo define un admin).
ALTER TABLE usuarios ADD COLUMN IF NOT EXISTS password_hash TEXT;
ALTER TABLE usuarios ADD COLUMN IF NOT EXISTS last_login_at TIMESTAMPTZ;
CREATE TABLE IF NOT EXISTS usuario_auditoria (
  id BIGSERIAL PRIMARY KEY,
  usuario_uid TEXT NOT NULL REFERENCES usuarios(uid),
  actor_uid TEXT REFERENCES usuarios(uid),
  accion TEXT NOT NULL,
  detalle JSONB NOT NULL DEFAULT '{}'::jsonb,
  created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS usuario_auditoria_usuario_fecha ON usuario_auditoria(usuario_uid,created_at DESC);

-- Comprobantes adjuntos a gastos (antes en Firebase Storage). El id es aleatorio (UUID),
-- igual que un enlace de descarga con token.
CREATE TABLE IF NOT EXISTS archivos (
  id          TEXT PRIMARY KEY DEFAULT gen_random_uuid()::text,
  nombre      TEXT NOT NULL DEFAULT '',
  mime        TEXT NOT NULL DEFAULT 'application/octet-stream',
  size_bytes  INTEGER NOT NULL DEFAULT 0,
  data        BYTEA NOT NULL,
  created_at  TIMESTAMPTZ NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS cierres (
  id                          TEXT PRIMARY KEY DEFAULT gen_random_uuid()::text,
  fecha                       DATE NOT NULL,
  sucursal_id                 TEXT NOT NULL REFERENCES sucursales(id),
  username                    TEXT NOT NULL DEFAULT '',
  created_by                  JSONB,
  arqueo                      JSONB NOT NULL DEFAULT '{}'::jsonb,
  cierre                      JSONB NOT NULL DEFAULT '{}'::jsonb,
  gastos                      JSONB NOT NULL DEFAULT '[]'::jsonb,
  comentario                  TEXT NOT NULL DEFAULT '',
  categorias                  JSONB NOT NULL DEFAULT '[]'::jsonb,
  faltante_pagado             NUMERIC(14,2) NOT NULL DEFAULT 0,
  kpi_depositos_at_save       NUMERIC(14,2) NOT NULL DEFAULT 0,
  extras                      JSONB NOT NULL DEFAULT '{}'::jsonb,
  totales                     JSONB NOT NULL DEFAULT '{}'::jsonb,
  -- Total "a depositar" del cuadre; alimenta el KPI de la sucursal.
  total_general               NUMERIC(14,2) NOT NULL DEFAULT 0,
  created_at                  TIMESTAMPTZ NOT NULL DEFAULT now(),
  updated_at                  TIMESTAMPTZ NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS cierres_sucursal_fecha_idx ON cierres (sucursal_id, fecha);
CREATE INDEX IF NOT EXISTS cierres_fecha_idx ON cierres (fecha);

CREATE TABLE IF NOT EXISTS pagos (
  id                            TEXT PRIMARY KEY DEFAULT gen_random_uuid()::text,
  fecha                         DATE NOT NULL,
  sucursal_id                   TEXT NOT NULL REFERENCES sucursales(id),
  items                         JSONB NOT NULL DEFAULT '[]'::jsonb,
  total_utilizado               NUMERIC(14,2) NOT NULL DEFAULT 0,
  sobrante_para_manana          NUMERIC(14,2) NOT NULL DEFAULT 0,
  kpi_depositos_at_save         NUMERIC(14,2) NOT NULL DEFAULT 0,
  created_by                    JSONB,
  updated_by                    JSONB,
  created_at                    TIMESTAMPTZ NOT NULL DEFAULT now(),
  updated_at                    TIMESTAMPTZ NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS pagos_sucursal_fecha_idx ON pagos (sucursal_id, fecha);

-- Listas de categorías. `scope` reemplaza la ruta de documento de Firestore
-- (por ejemplo "configuracion/categorias-cierre").
CREATE TABLE IF NOT EXISTS categorias (
  scope       TEXT PRIMARY KEY,
  categorias  JSONB NOT NULL DEFAULT '[]'::jsonb,
  created_at  TIMESTAMPTZ NOT NULL DEFAULT now(),
  updated_at  TIMESTAMPTZ NOT NULL DEFAULT now()
);

/* =========================================================
   Lógica de negocio en la base de datos
   ========================================================= */

-- El dinero para depósitos es el efectivo físico declarado en cuadres cerrados.
-- Los pagos del turno ya se reflejan en ese efectivo contado; no se restan dos veces.
CREATE OR REPLACE FUNCTION recompute_sucursal_kpi(p_sucursal_id text)
RETURNS numeric LANGUAGE plpgsql AS $$
DECLARE v_saldo numeric;
BEGIN
  SELECT coalesce(sum(total_general),0) INTO v_saldo FROM cierres WHERE sucursal_id=p_sucursal_id;
  UPDATE sucursales SET kpi_depositos=v_saldo,updated_at=now() WHERE id=p_sucursal_id;
  RETURN v_saldo;
END;
$$;

CREATE TABLE IF NOT EXISTS turnos (
  id TEXT PRIMARY KEY,
  nombre TEXT NOT NULL UNIQUE,
  orden INTEGER NOT NULL DEFAULT 0,
  activo BOOLEAN NOT NULL DEFAULT true,
  created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
INSERT INTO turnos(id,nombre,orden) VALUES ('dia','Día',1),('noche','Noche',2),('dia_completo','Día completo',3)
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
  arqueo_apertura JSONB NOT NULL DEFAULT '[]'::jsonb,
  caja_id TEXT,
  relevo_desde_apertura_id TEXT,
  estado TEXT NOT NULL DEFAULT 'Abierto' CHECK (estado IN ('Abierto','Cerrado')),
  cierre_at TIMESTAMPTZ,
  cierre_id TEXT REFERENCES cierres(id),
  created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  updated_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  CONSTRAINT apertura_estado_fechas CHECK ((estado='Abierto' AND cierre_at IS NULL AND cierre_id IS NULL) OR (estado='Cerrado' AND cierre_at IS NOT NULL AND cierre_id IS NOT NULL))
);
DROP INDEX IF EXISTS aperturas_activas_unicas;
CREATE UNIQUE INDEX IF NOT EXISTS aperturas_una_caja_activa ON aperturas(sucursal_id) WHERE estado='Abierto';
CREATE INDEX IF NOT EXISTS aperturas_busqueda_idx ON aperturas(fecha,sucursal_id,turno_id,usuario_uid);
CREATE TABLE IF NOT EXISTS cajas_fisicas (
  id TEXT PRIMARY KEY DEFAULT gen_random_uuid()::text,
  sucursal_id TEXT NOT NULL REFERENCES sucursales(id), nombre TEXT NOT NULL, terminal TEXT,
  activa BOOLEAN NOT NULL DEFAULT TRUE, created_at TIMESTAMPTZ NOT NULL DEFAULT now(), updated_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
CREATE UNIQUE INDEX IF NOT EXISTS cajas_fisicas_sucursal_nombre_unico ON cajas_fisicas(sucursal_id,lower(trim(nombre)));
CREATE INDEX IF NOT EXISTS cajas_fisicas_sucursal_activas_idx ON cajas_fisicas(sucursal_id,activa);
INSERT INTO cajas_fisicas(id,sucursal_id,nombre,terminal)
SELECT 'caja-principal-'||s.id,s.id,'Caja principal',NULL FROM sucursales s WHERE s.activo
 AND NOT EXISTS (SELECT 1 FROM cajas_fisicas c WHERE c.sucursal_id=s.id) ON CONFLICT DO NOTHING;
DO $$ BEGIN IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname='aperturas_caja_fisica_fk') THEN
  ALTER TABLE aperturas ADD CONSTRAINT aperturas_caja_fisica_fk FOREIGN KEY (caja_id) REFERENCES cajas_fisicas(id) ON DELETE RESTRICT;
END IF; END $$;
DO $$ BEGIN IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname='aperturas_relevo_anterior_fk') THEN
  ALTER TABLE aperturas ADD CONSTRAINT aperturas_relevo_anterior_fk FOREIGN KEY (relevo_desde_apertura_id) REFERENCES aperturas(id) ON DELETE RESTRICT;
END IF; END $$;
CREATE UNIQUE INDEX IF NOT EXISTS aperturas_caja_fisica_activa_unica ON aperturas(caja_id) WHERE caja_id IS NOT NULL AND estado='Abierto';
CREATE TABLE IF NOT EXISTS configuracion_arqueo_caja (
  id TEXT PRIMARY KEY CHECK (id='global'), denominaciones JSONB NOT NULL CHECK (jsonb_typeof(denominaciones)='array'),
  updated_at TIMESTAMPTZ NOT NULL DEFAULT now(), updated_by_uid TEXT
);
INSERT INTO configuracion_arqueo_caja(id,denominaciones) VALUES ('global','[{"tipo":"Billete","valor":200},{"tipo":"Billete","valor":100},{"tipo":"Billete","valor":50},{"tipo":"Billete","valor":20},{"tipo":"Billete","valor":10},{"tipo":"Billete","valor":5},{"tipo":"Moneda","valor":1},{"tipo":"Moneda","valor":0.5},{"tipo":"Moneda","valor":0.25},{"tipo":"Moneda","valor":0.1},{"tipo":"Moneda","valor":0.05}]'::jsonb) ON CONFLICT(id) DO NOTHING;
CREATE UNIQUE INDEX IF NOT EXISTS cierres_apertura_unica ON cierres(apertura_id) WHERE apertura_id IS NOT NULL;
CREATE INDEX IF NOT EXISTS cierres_turno_usuario_idx ON cierres(fecha,sucursal_id,turno_id,usuario_uid);
ALTER TABLE pagos ADD COLUMN IF NOT EXISTS apertura_id TEXT REFERENCES aperturas(id);
ALTER TABLE pagos ADD COLUMN IF NOT EXISTS turno_id TEXT REFERENCES turnos(id);
ALTER TABLE pagos ADD COLUMN IF NOT EXISTS usuario_uid TEXT REFERENCES usuarios(uid);
CREATE INDEX IF NOT EXISTS pagos_apertura_idx ON pagos(apertura_id);
ALTER TABLE pagos ADD COLUMN IF NOT EXISTS cuenta_por_pagar_id TEXT;
CREATE TABLE IF NOT EXISTS cuentas_por_pagar (
  id TEXT PRIMARY KEY DEFAULT gen_random_uuid()::text,
  sucursal_id TEXT NOT NULL REFERENCES sucursales(id),
  proveedor TEXT NOT NULL,
  tipo TEXT NOT NULL DEFAULT 'credito_proveedor',
  referencia TEXT NOT NULL DEFAULT '',
  fecha DATE NOT NULL DEFAULT (now() AT TIME ZONE 'America/Guatemala')::date,
  vencimiento DATE,
  total NUMERIC(14,2) NOT NULL CHECK(total>0),
  pagado NUMERIC(14,2) NOT NULL DEFAULT 0 CHECK(pagado>=0),
  created_by TEXT REFERENCES usuarios(uid),
  created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  updated_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  CHECK(pagado<=total)
);
CREATE INDEX IF NOT EXISTS cuentas_por_pagar_sucursal_idx ON cuentas_por_pagar(sucursal_id,proveedor);

-- Depósitos realizados: traslado de efectivo de la caja al banco. Movimiento propio:
-- no es gasto, compra ni pago a proveedor, y nunca modifica ventas ni cuadres cerrados.
-- No se borran: un depósito registrado por error se marca como 'Anulado'.
CREATE TABLE IF NOT EXISTS depositos (
  id TEXT PRIMARY KEY DEFAULT gen_random_uuid()::text,
  sucursal_id TEXT NOT NULL REFERENCES sucursales(id),
  apertura_id TEXT REFERENCES aperturas(id),           -- turno abierto al momento del retiro (si había)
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

DO $$ BEGIN IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname='cierres_apertura_fk') THEN ALTER TABLE cierres ADD CONSTRAINT cierres_apertura_fk FOREIGN KEY (apertura_id) REFERENCES aperturas(id); END IF; END $$;


INSERT INTO sucursales(id,nombre,empresa,ubicacion,logo_url) VALUES ('que-taco-1','Que Taco 1','Que Taco','Que Taco 1','/img/que-taco-1.jpg'),('que-taco-2','Que Taco 2','Que Taco','Que Taco 2','/img/que-taco-2.jpg'),('los-esquite','Los Esquite','Los Esquite','Los Esquite','/img/los-esquites.jpg') ON CONFLICT (id) DO NOTHING;
COMMIT;
