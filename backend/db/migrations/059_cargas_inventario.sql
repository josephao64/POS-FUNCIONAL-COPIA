-- 059: módulo de Carga masiva de inventario (cabecera, detalle de renglones y vínculo opcional en Kardex).
-- 100 % aditiva e idempotente: no modifica ni elimina existencias ni movimientos históricos.
BEGIN;

CREATE TABLE IF NOT EXISTS inventario_cargas (
  id TEXT PRIMARY KEY,
  sucursal_id TEXT NOT NULL REFERENCES sucursales(id),
  actor_uid TEXT NOT NULL REFERENCES usuarios(uid),
  modalidad TEXT NOT NULL CHECK (modalidad IN ('Inicial','Reposicion')),
  cantidad_productos INTEGER NOT NULL CHECK (cantidad_productos > 0),
  created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);

CREATE INDEX IF NOT EXISTS inventario_cargas_sucursal_fecha
  ON inventario_cargas(sucursal_id, created_at DESC);

ALTER TABLE inventario_movimientos
  ADD COLUMN IF NOT EXISTS carga_id TEXT REFERENCES inventario_cargas(id);

CREATE INDEX IF NOT EXISTS inventario_movimientos_carga
  ON inventario_movimientos(carga_id)
  WHERE carga_id IS NOT NULL;

CREATE TABLE IF NOT EXISTS inventario_carga_items (
  id BIGSERIAL PRIMARY KEY,
  carga_id TEXT NOT NULL REFERENCES inventario_cargas(id) ON DELETE CASCADE,
  producto_id TEXT NOT NULL REFERENCES productos(id),
  existencia_anterior NUMERIC(14,3) NOT NULL DEFAULT 0 CHECK (existencia_anterior >= 0),
  cantidad_ingresada NUMERIC(14,3) NOT NULL DEFAULT 0 CHECK (cantidad_ingresada >= 0),
  existencia_posterior NUMERIC(14,3) NOT NULL DEFAULT 0 CHECK (existencia_posterior >= 0),
  costo_unitario NUMERIC(14,4) NOT NULL DEFAULT 0 CHECK (costo_unitario >= 0),
  movimiento_id TEXT NULL REFERENCES inventario_movimientos(id)
);

CREATE INDEX IF NOT EXISTS inventario_carga_items_carga_idx
  ON inventario_carga_items(carga_id);

COMMIT;
