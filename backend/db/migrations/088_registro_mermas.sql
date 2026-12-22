-- Mermas de existencias ya registradas, independientes del cierre de producción.
-- El id es la clave idempotente y MERMA:<id> vincula el registro con su Kardex.
CREATE TABLE IF NOT EXISTS inventario_mermas (
    id text PRIMARY KEY,
    ubicacion_id text NOT NULL,
    ubicacion_nombre text NOT NULL,
    producto_id text NOT NULL REFERENCES productos(id) ON DELETE RESTRICT,
    producto_nombre text NOT NULL,
    cantidad numeric(14,3) NOT NULL CHECK (cantidad > 0),
    unidad text NOT NULL,
    motivo text NOT NULL CHECK (length(btrim(motivo)) BETWEEN 1 AND 300),
    lote_id text,
    lote_codigo text NOT NULL DEFAULT '',
    existencia_anterior numeric(14,3) NOT NULL,
    existencia_posterior numeric(14,3) NOT NULL CHECK (existencia_posterior >= 0),
    actor_uid text NOT NULL REFERENCES usuarios(uid) ON DELETE RESTRICT,
    actor_nombre text NOT NULL,
    solicitud_hash text NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    CHECK (existencia_anterior - cantidad = existencia_posterior)
);
CREATE INDEX IF NOT EXISTS inventario_mermas_ubicacion_fecha_idx ON inventario_mermas (ubicacion_id, created_at DESC, id);
