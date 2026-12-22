-- Bitácora general (transversal) de movimientos del sistema. Retención: 30 días (lib/bitacora.js).
-- Sin llaves foráneas: el registro conserva una foto (usuario, rol, sucursal) aunque luego cambien.
-- Nunca guarda contraseñas, hashes, tokens ni cuerpos completos de peticiones.
-- usuario_auditoria y cierre_eventos siguen siendo los historiales permanentes de su pantalla.
BEGIN;
CREATE TABLE IF NOT EXISTS bitacora (
  id                BIGSERIAL PRIMARY KEY,
  fecha_hora        TIMESTAMPTZ NOT NULL DEFAULT now(),
  usuario_uid       TEXT,
  usuario_nombre    TEXT NOT NULL DEFAULT '',
  rol               TEXT,
  sucursal_id       TEXT,                 -- NULL = global / todas las sucursales
  sucursal_nombre   TEXT,
  modulo            TEXT NOT NULL,
  accion            TEXT NOT NULL,
  entidad           TEXT,
  entidad_id        TEXT,
  descripcion       TEXT NOT NULL DEFAULT '',
  resultado         TEXT NOT NULL CHECK (resultado IN ('Exitoso', 'Fallido', 'Rechazado', 'Error')),
  datos_anteriores  JSONB,
  datos_nuevos      JSONB,
  ruta              TEXT,
  ip                TEXT
);
CREATE INDEX IF NOT EXISTS bitacora_fecha ON bitacora (fecha_hora DESC);
CREATE INDEX IF NOT EXISTS bitacora_sucursal_fecha ON bitacora (sucursal_id, fecha_hora DESC);
CREATE INDEX IF NOT EXISTS bitacora_usuario_fecha ON bitacora (usuario_uid, fecha_hora DESC);
CREATE INDEX IF NOT EXISTS bitacora_modulo_fecha ON bitacora (modulo, fecha_hora DESC);
COMMIT;
