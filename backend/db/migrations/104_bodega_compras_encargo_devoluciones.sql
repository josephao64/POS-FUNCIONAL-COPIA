-- Bodega Central · Etapa 5: compras por encargo y devoluciones a proveedor.
--   * inventario_bodega_compra_pedidos: asigna cantidades de una compra de Bodega Central a líneas de pedidos
--     de sucursales (compras consolidadas por encargo). Solo traza la relación; no crea existencias ni cuentas.
--   * inventario_bodega_devoluciones_proveedor: devoluciones de mercadería comprada, con su efecto en la
--     cuenta por pagar de la compra. Origen 'Existencia' (sale del saldo disponible) o 'Retencion'
--     (mercadería ya separada como no disponible; no vuelve a descontarse).
-- Requiere 103_bodega_costeo_valorizacion.sql. Aditiva e idempotente. Aplicación manual por entorno
-- ANTES de activar el código de la etapa 5.
BEGIN;

CREATE TABLE IF NOT EXISTS inventario_bodega_compra_pedidos (
    id text PRIMARY KEY,
    compra_id text NOT NULL REFERENCES compras(id),
    pedido_item_id bigint NOT NULL REFERENCES inventario_pedido_items(id),
    producto_id text NOT NULL REFERENCES productos(id),
    cantidad numeric(14,3) NOT NULL CHECK (cantidad > 0),
    actor_uid text NOT NULL REFERENCES usuarios(uid),
    creado timestamptz NOT NULL DEFAULT now(),
    anulado_at timestamptz NULL,
    anulado_por text NULL REFERENCES usuarios(uid),
    motivo_anulacion text NOT NULL DEFAULT '' CHECK (length(motivo_anulacion) <= 300)
);
CREATE INDEX IF NOT EXISTS idx_bodega_compra_pedidos_compra ON inventario_bodega_compra_pedidos(compra_id) WHERE anulado_at IS NULL;
CREATE INDEX IF NOT EXISTS idx_bodega_compra_pedidos_item ON inventario_bodega_compra_pedidos(pedido_item_id) WHERE anulado_at IS NULL;

CREATE TABLE IF NOT EXISTS inventario_bodega_devoluciones_proveedor (
    id text PRIMARY KEY,
    compra_id text NOT NULL REFERENCES compras(id),
    producto_id text NOT NULL REFERENCES productos(id),
    lote_id bigint NULL REFERENCES inventario_bodega_lotes(id),
    origen text NOT NULL CHECK (origen IN ('Existencia','Retencion')),
    retencion_operacion text NULL,
    cantidad numeric(14,3) NOT NULL CHECK (cantidad > 0),
    cantidad_sin_costo numeric(14,3) NOT NULL DEFAULT 0 CHECK (cantidad_sin_costo >= 0 AND cantidad_sin_costo <= cantidad),
    costo_unitario numeric(18,6) NOT NULL CHECK (costo_unitario >= 0),
    importe numeric(18,2) NOT NULL CHECK (importe >= 0),
    cuenta_por_pagar_id text NULL REFERENCES cuentas_por_pagar(id),
    saldo_cxp_anterior numeric(18,2) NULL,
    -- Parte del importe que rebajó la cuenta por pagar. La diferencia (compra de contado o cuenta ya pagada)
    -- queda registrada como saldo a favor con el proveedor, sin documento financiero: su tratamiento está pendiente de definir.
    importe_aplicado_cxp numeric(18,2) NOT NULL DEFAULT 0 CHECK (importe_aplicado_cxp >= 0),
    documento text NOT NULL DEFAULT '' CHECK (length(documento) <= 120),
    motivo text NOT NULL CHECK (length(btrim(motivo)) BETWEEN 1 AND 300),
    actor_uid text NOT NULL REFERENCES usuarios(uid),
    creado timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT bodega_devprov_aplicado_chk CHECK (importe_aplicado_cxp <= importe),
    CONSTRAINT bodega_devprov_retencion_chk CHECK ((origen = 'Retencion') = (retencion_operacion IS NOT NULL))
);
CREATE INDEX IF NOT EXISTS idx_bodega_devprov_compra ON inventario_bodega_devoluciones_proveedor(compra_id, producto_id);

COMMIT;
