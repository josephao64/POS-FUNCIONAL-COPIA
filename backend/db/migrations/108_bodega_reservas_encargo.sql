-- Aplicación manual después de 107. No inferir reservas de compras históricas.
BEGIN;
ALTER TABLE inventario_bodega_existencias ADD COLUMN IF NOT EXISTS cantidad_encargo numeric(14,3) NOT NULL DEFAULT 0
 CHECK (cantidad_encargo >= 0 AND cantidad_encargo + cantidad_pendiente <= GREATEST(cantidad,0));
CREATE TABLE IF NOT EXISTS inventario_bodega_encargo_capas (
 id bigserial PRIMARY KEY, compra_id text NOT NULL REFERENCES compras(id), producto_id text NOT NULL REFERENCES productos(id),
 pedido_item_id bigint REFERENCES inventario_pedido_items(id), asignacion_id text UNIQUE REFERENCES inventario_bodega_compra_pedidos(id),
 capa_origen_id bigint REFERENCES inventario_bodega_encargo_capas(id),
 costo_unitario numeric(18,6) NOT NULL CHECK(costo_unitario >= 0),
 cantidad numeric(14,3) NOT NULL CHECK(cantidad >= 0), cantidad_ingresada numeric(14,3) NOT NULL CHECK(cantidad_ingresada >= 0),
 creado_at timestamptz NOT NULL, actualizado_at timestamptz NOT NULL
);
CREATE INDEX IF NOT EXISTS ix_encargo_producto_pedido ON inventario_bodega_encargo_capas(producto_id,pedido_item_id) WHERE cantidad>0;
CREATE TABLE IF NOT EXISTS inventario_bodega_encargo_movimientos (
 id bigserial PRIMARY KEY, capa_id bigint NOT NULL REFERENCES inventario_bodega_encargo_capas(id),
 tipo text NOT NULL, cantidad numeric(14,3) NOT NULL, costo_unitario numeric(18,6) NOT NULL,
 referencia text NOT NULL, traslado_id text REFERENCES inventario_traslados(id) DEFERRABLE INITIALLY DEFERRED,
 pedido_item_destino_id bigint REFERENCES inventario_pedido_items(id), operacion_id text, motivo text NOT NULL,
 actor_uid text NOT NULL REFERENCES usuarios(uid), creado_at timestamptz NOT NULL
);
CREATE INDEX IF NOT EXISTS ix_encargo_movimientos_operacion ON inventario_bodega_encargo_movimientos(operacion_id);
CREATE TABLE IF NOT EXISTS inventario_traslado_item_origenes (
 id bigserial PRIMARY KEY, traslado_id text NOT NULL REFERENCES inventario_traslados(id) DEFERRABLE INITIALLY DEFERRED,
 producto_id text NOT NULL REFERENCES productos(id), origen text NOT NULL CHECK(origen IN ('Inventario','Encargo')),
 capa_id bigint REFERENCES inventario_bodega_encargo_capas(id), cantidad numeric(14,3) NOT NULL CHECK(cantidad>0),
 costo_unitario numeric(18,6) NOT NULL, cantidad_aceptada numeric(14,3) NOT NULL,
 cantidad_diferencia numeric(14,3) NOT NULL, cantidad_devuelta numeric(14,3) NOT NULL,
 criterio text NOT NULL, creado_at timestamptz NOT NULL, actualizado_at timestamptz NOT NULL,
 CHECK ((origen='Encargo')=(capa_id IS NOT NULL)),
 CHECK (cantidad_aceptada>=0 AND cantidad_diferencia>=0 AND cantidad_devuelta BETWEEN 0 AND cantidad)
);
CREATE INDEX IF NOT EXISTS ix_traslado_origen_linea ON inventario_traslado_item_origenes(traslado_id,producto_id);
CREATE TABLE IF NOT EXISTS inventario_recepcion_origen (
 recepcion_id text NOT NULL REFERENCES inventario_traslado_recepciones(id),
 origen_id bigint NOT NULL REFERENCES inventario_traslado_item_origenes(id),
 aceptado numeric(14,3) NOT NULL CHECK(aceptado>=0), faltante numeric(14,3) NOT NULL CHECK(faltante>=0),
 danado numeric(14,3) NOT NULL CHECK(danado>=0), criterio text NOT NULL,
 entregado_despues numeric(14,3) NOT NULL DEFAULT 0 CHECK(entregado_despues BETWEEN 0 AND faltante),
 PRIMARY KEY(recepcion_id,origen_id)
);
COMMIT;
