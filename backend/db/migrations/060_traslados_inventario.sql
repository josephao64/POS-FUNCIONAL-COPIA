BEGIN;

ALTER TABLE usuarios DROP CONSTRAINT IF EXISTS usuarios_role_check;
ALTER TABLE usuarios ADD CONSTRAINT usuarios_role_check CHECK (role IN ('superadmin','admin','viewer','cocina','inventario'));

CREATE TABLE IF NOT EXISTS inventario_bodega_existencias (
  producto_id TEXT PRIMARY KEY REFERENCES productos(id),
  cantidad NUMERIC(14,3) NOT NULL DEFAULT 0 CHECK (cantidad >= 0),
  updated_at TIMESTAMPTZ NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS inventario_traslados (
  id TEXT PRIMARY KEY,
  operacion_id TEXT NOT NULL UNIQUE,
  solicitud_hash TEXT NOT NULL,
  origen_tipo TEXT NOT NULL CHECK (origen_tipo IN ('Bodega','Sucursal')),
  origen_sucursal_id TEXT REFERENCES sucursales(id),
  destino_tipo TEXT NOT NULL CHECK (destino_tipo IN ('Bodega','Sucursal')),
  destino_sucursal_id TEXT REFERENCES sucursales(id),
  estado TEXT NOT NULL DEFAULT 'EnTransito' CHECK (estado IN ('EnTransito','Recibido')),
  motivo TEXT NOT NULL CHECK (length(btrim(motivo)) BETWEEN 1 AND 300),
  actor_despacho_uid TEXT NOT NULL REFERENCES usuarios(uid),
  actor_recepcion_uid TEXT REFERENCES usuarios(uid),
  despachado_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  recibido_at TIMESTAMPTZ,
  CHECK ((origen_tipo = 'Bodega' AND origen_sucursal_id IS NULL) OR (origen_tipo = 'Sucursal' AND origen_sucursal_id IS NOT NULL)),
  CHECK ((destino_tipo = 'Bodega' AND destino_sucursal_id IS NULL) OR (destino_tipo = 'Sucursal' AND destino_sucursal_id IS NOT NULL)),
  CHECK (origen_tipo <> destino_tipo OR origen_sucursal_id IS DISTINCT FROM destino_sucursal_id),
  CHECK ((estado = 'EnTransito' AND recibido_at IS NULL AND actor_recepcion_uid IS NULL) OR (estado = 'Recibido' AND recibido_at IS NOT NULL AND actor_recepcion_uid IS NOT NULL))
);
ALTER TABLE inventario_traslados ADD COLUMN IF NOT EXISTS solicitud_hash TEXT;
UPDATE inventario_traslados SET solicitud_hash = 'legacy' WHERE solicitud_hash IS NULL;
ALTER TABLE inventario_traslados ALTER COLUMN solicitud_hash SET NOT NULL;
CREATE INDEX IF NOT EXISTS inventario_traslados_historial_idx ON inventario_traslados(despachado_at DESC);

CREATE TABLE IF NOT EXISTS inventario_traslado_items (
  id BIGSERIAL PRIMARY KEY,
  traslado_id TEXT NOT NULL REFERENCES inventario_traslados(id),
  producto_id TEXT NOT NULL REFERENCES productos(id),
  cantidad NUMERIC(14,3) NOT NULL CHECK (cantidad > 0),
  costo_unitario NUMERIC(14,4) NOT NULL CHECK (costo_unitario >= 0),
  existencia_origen_anterior NUMERIC(14,3) NOT NULL CHECK (existencia_origen_anterior >= 0),
  existencia_origen_posterior NUMERIC(14,3) NOT NULL CHECK (existencia_origen_posterior >= 0),
  existencia_destino_anterior NUMERIC(14,3),
  existencia_destino_posterior NUMERIC(14,3),
  UNIQUE (traslado_id, producto_id),
  CHECK ((existencia_destino_anterior IS NULL AND existencia_destino_posterior IS NULL) OR (existencia_destino_anterior >= 0 AND existencia_destino_posterior >= 0))
);
CREATE INDEX IF NOT EXISTS inventario_traslado_items_producto_idx ON inventario_traslado_items(producto_id, traslado_id);

CREATE TABLE IF NOT EXISTS inventario_bodega_movimientos (
  id BIGSERIAL PRIMARY KEY,
  producto_id TEXT NOT NULL REFERENCES productos(id),
  tipo TEXT NOT NULL CHECK (tipo IN ('EntradaDirecta','TrasladoSalida','TrasladoEntrada')),
  cantidad NUMERIC(14,3) NOT NULL CHECK (cantidad <> 0),
  existencia_anterior NUMERIC(14,3) NOT NULL CHECK (existencia_anterior >= 0),
  existencia_posterior NUMERIC(14,3) NOT NULL CHECK (existencia_posterior >= 0),
  costo_unitario NUMERIC(14,4) NOT NULL CHECK (costo_unitario >= 0),
  referencia TEXT NOT NULL DEFAULT '',
  observacion TEXT NOT NULL DEFAULT '',
  actor_uid TEXT NOT NULL REFERENCES usuarios(uid),
  traslado_id TEXT REFERENCES inventario_traslados(id),
  operacion_id TEXT,
  solicitud_hash TEXT,
  created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
ALTER TABLE inventario_bodega_movimientos ADD COLUMN IF NOT EXISTS solicitud_hash TEXT;
CREATE UNIQUE INDEX IF NOT EXISTS inventario_bodega_movimientos_operacion_uq ON inventario_bodega_movimientos(operacion_id, producto_id) WHERE operacion_id IS NOT NULL;
CREATE UNIQUE INDEX IF NOT EXISTS inventario_bodega_movimientos_traslado_tipo_uq ON inventario_bodega_movimientos(traslado_id, tipo, producto_id) WHERE traslado_id IS NOT NULL;
CREATE INDEX IF NOT EXISTS inventario_bodega_movimientos_producto_idx ON inventario_bodega_movimientos(producto_id, created_at DESC);

ALTER TABLE inventario_movimientos ADD COLUMN IF NOT EXISTS traslado_id TEXT REFERENCES inventario_traslados(id);
ALTER TABLE inventario_movimientos DROP CONSTRAINT IF EXISTS inventario_movimientos_tipo_check;
ALTER TABLE inventario_movimientos ADD CONSTRAINT inventario_movimientos_tipo_check
  CHECK (tipo IN ('Apertura','Compra','Venta','Ajuste','Devolucion','ProduccionEntrada','ProduccionSalida','TrasladoSalida','TrasladoEntrada'));
CREATE UNIQUE INDEX IF NOT EXISTS inventario_movimientos_traslado_tipo_producto_uq ON inventario_movimientos(traslado_id, tipo, producto_id) WHERE traslado_id IS NOT NULL;

COMMIT;
