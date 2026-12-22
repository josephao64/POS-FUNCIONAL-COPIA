-- Aditiva: no cambia existencias, ventas, compras ni históricos existentes.
BEGIN;
CREATE TABLE IF NOT EXISTS inventario_tomas (
 id TEXT PRIMARY KEY,
 sucursal_id TEXT NOT NULL REFERENCES sucursales(id),
 nombre TEXT NOT NULL CHECK(length(nombre) BETWEEN 1 AND 200),
 estado TEXT NOT NULL DEFAULT 'En proceso' CHECK(estado IN ('En proceso','Finalizada')),
 creado_por TEXT NOT NULL REFERENCES usuarios(uid),
 creado_at TIMESTAMPTZ NOT NULL DEFAULT now(),
 finalizado_por TEXT REFERENCES usuarios(uid),
 finalizado_at TIMESTAMPTZ,
 UNIQUE(id,sucursal_id)
);
CREATE TABLE IF NOT EXISTS inventario_toma_items (
 id TEXT PRIMARY KEY,
 toma_id TEXT NOT NULL,
 sucursal_id TEXT NOT NULL,
 producto_id TEXT NOT NULL REFERENCES productos(id),
 nombre TEXT NOT NULL, unidad TEXT NOT NULL, categoria TEXT NOT NULL,
 activo BOOLEAN NOT NULL DEFAULT true,
 estado TEXT NOT NULL DEFAULT 'Pendiente' CHECK(estado IN ('Pendiente','Contado','Recontar')),
 referencia NUMERIC(14,3), version_stock TEXT, revision INTEGER NOT NULL DEFAULT 0,
 contado NUMERIC(14,3) CHECK(contado>=0), diferencia NUMERIC(14,3),
 comentario TEXT NOT NULL DEFAULT '', contado_por TEXT REFERENCES usuarios(uid), contado_at TIMESTAMPTZ,
 antes NUMERIC(14,3), despues NUMERIC(14,3) CHECK(despues>=0),
 FOREIGN KEY(toma_id,sucursal_id) REFERENCES inventario_tomas(id,sucursal_id),
 UNIQUE(toma_id,producto_id),
 CHECK(estado <> 'Contado' OR (contado IS NOT NULL AND referencia IS NOT NULL AND diferencia=contado-referencia))
);
CREATE UNIQUE INDEX IF NOT EXISTS inventario_toma_producto_activo ON inventario_toma_items(sucursal_id,producto_id) WHERE activo;
CREATE INDEX IF NOT EXISTS inventario_tomas_sucursal_fecha ON inventario_tomas(sucursal_id,creado_at DESC);
COMMIT;
