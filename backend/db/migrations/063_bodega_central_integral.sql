BEGIN;

-- ============================================================================
-- 063_bodega_central_integral.sql
-- Migración aditiva e idempotente para la planeación integral de Bodega Central:
--   1. Compras de bodega con empresa compradora, vencimiento opcional y recepción
--      física desacoplada / parcial con trazabilidad de lotes y vencimientos.
--   2. Lotes y vencimientos en bodega (FEFO + alertas) y mínimos por ubicación.
--   3. Pedidos de abastecimiento desde sucursales hacia bodega central.
--   4. Traslados completos: borrador, valor unitario interno, lote, cancelación,
--      múltiples recepciones parciales, incidencias/evidencia y resolución de
--      sobrantes/faltantes.
--   5. Crédito interno por sucursal completamente separado de cuentas_por_pagar.
-- IMPORTANTE: No altera la tabla productos ni modifica datos de producción.
-- ============================================================================

-- 1. Compras de bodega: metadatos y recepciones físicas parciales/totales
CREATE TABLE IF NOT EXISTS inventario_bodega_compras_meta (
  compra_id TEXT PRIMARY KEY REFERENCES compras(id),
  empresa_compradora TEXT NOT NULL DEFAULT '',
  moneda TEXT NOT NULL DEFAULT 'GTQ' CHECK (moneda = 'GTQ'),
  vencimiento_credito DATE,
  estado_recepcion TEXT NOT NULL DEFAULT 'Completa'
    CHECK (estado_recepcion IN ('Pendiente','Parcial','Completa')),
  updated_at TIMESTAMPTZ NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS inventario_compra_recepciones (
  id TEXT PRIMARY KEY,
  compra_id TEXT NOT NULL REFERENCES compras(id),
  operacion_id TEXT NOT NULL UNIQUE,
  solicitud_hash TEXT NOT NULL,
  actor_uid TEXT NOT NULL REFERENCES usuarios(uid),
  observacion TEXT NOT NULL DEFAULT '',
  recibido_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS inventario_compra_recepciones_compra_idx
  ON inventario_compra_recepciones(compra_id, recibido_at DESC);

CREATE TABLE IF NOT EXISTS inventario_compra_recepcion_items (
  id BIGSERIAL PRIMARY KEY,
  recepcion_id TEXT NOT NULL REFERENCES inventario_compra_recepciones(id),
  compra_item_id BIGINT NOT NULL REFERENCES compra_items(id),
  producto_id TEXT NOT NULL REFERENCES productos(id),
  cantidad_recibida NUMERIC(14,3) NOT NULL CHECK (cantidad_recibida > 0),
  lote_codigo TEXT NOT NULL DEFAULT '',
  fecha_vencimiento DATE,
  UNIQUE (recepcion_id, compra_item_id)
);
CREATE INDEX IF NOT EXISTS inventario_compra_recepcion_items_item_idx
  ON inventario_compra_recepcion_items(compra_item_id);

-- 2. Lotes y vencimientos en bodega (FEFO) + mínimos por ubicación
CREATE TABLE IF NOT EXISTS inventario_bodega_lotes (
  id BIGSERIAL PRIMARY KEY,
  producto_id TEXT NOT NULL REFERENCES productos(id),
  codigo_lote TEXT NOT NULL CHECK (length(btrim(codigo_lote)) BETWEEN 1 AND 80),
  fecha_vencimiento DATE,
  cantidad_inicial NUMERIC(14,3) NOT NULL CHECK (cantidad_inicial > 0),
  cantidad_disponible NUMERIC(14,3) NOT NULL CHECK (cantidad_disponible >= 0),
  costo_unitario NUMERIC(14,4) NOT NULL DEFAULT 0 CHECK (costo_unitario >= 0),
  compra_id TEXT REFERENCES compras(id),
  actor_uid TEXT NOT NULL REFERENCES usuarios(uid),
  created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  updated_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS inventario_bodega_lotes_fefo_idx
  ON inventario_bodega_lotes(producto_id, fecha_vencimiento NULLS LAST, id);

CREATE TABLE IF NOT EXISTS inventario_minimos_ubicacion (
  ubicacion_id TEXT NOT NULL REFERENCES sucursales(id),
  producto_id TEXT NOT NULL REFERENCES productos(id),
  stock_minimo NUMERIC(14,3) NOT NULL CHECK (stock_minimo >= 0),
  actor_uid TEXT REFERENCES usuarios(uid),
  updated_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  PRIMARY KEY (ubicacion_id, producto_id)
);

-- 3. Pedidos de abastecimiento de sucursal
CREATE TABLE IF NOT EXISTS inventario_pedidos (
  id TEXT PRIMARY KEY,
  folio TEXT NOT NULL UNIQUE,
  sucursal_id TEXT NOT NULL REFERENCES sucursales(id),
  estado TEXT NOT NULL DEFAULT 'Solicitado'
    CHECK (estado IN ('Solicitado','EnRevision','Aprobado','Preparando','AtendidoParcial','AtendidoTotal','Rechazado','Cancelado')),
  observacion TEXT NOT NULL DEFAULT '',
  motivo_cierre TEXT NOT NULL DEFAULT '',
  solicitado_por TEXT NOT NULL REFERENCES usuarios(uid),
  revisado_por TEXT REFERENCES usuarios(uid),
  creado_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  actualizado_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS inventario_pedidos_sucursal_idx
  ON inventario_pedidos(sucursal_id, creado_at DESC);
CREATE INDEX IF NOT EXISTS inventario_pedidos_estado_idx
  ON inventario_pedidos(estado, creado_at DESC);

CREATE TABLE IF NOT EXISTS inventario_pedido_items (
  id BIGSERIAL PRIMARY KEY,
  pedido_id TEXT NOT NULL REFERENCES inventario_pedidos(id),
  producto_id TEXT NOT NULL REFERENCES productos(id),
  cantidad_solicitada NUMERIC(14,3) NOT NULL CHECK (cantidad_solicitada > 0),
  cantidad_aprobada NUMERIC(14,3) CHECK (cantidad_aprobada IS NULL OR cantidad_aprobada >= 0),
  cantidad_despachada NUMERIC(14,3) NOT NULL DEFAULT 0 CHECK (cantidad_despachada >= 0),
  UNIQUE (pedido_id, producto_id)
);

-- 4. Extensión aditiva de traslados, ítems, movimientos y recepciones parciales múltiples
ALTER TABLE inventario_traslados
  ADD COLUMN IF NOT EXISTS folio TEXT NOT NULL DEFAULT '';
ALTER TABLE inventario_traslados
  ADD COLUMN IF NOT EXISTS pedido_id TEXT REFERENCES inventario_pedidos(id);
ALTER TABLE inventario_traslados
  ADD COLUMN IF NOT EXISTS cancelado_por TEXT REFERENCES usuarios(uid);
ALTER TABLE inventario_traslados
  ADD COLUMN IF NOT EXISTS cancelado_at TIMESTAMPTZ;
ALTER TABLE inventario_traslados
  ADD COLUMN IF NOT EXISTS motivo_cancelacion TEXT NOT NULL DEFAULT '';

UPDATE inventario_traslados
SET folio = 'TR-' || upper(left(id, 8))
WHERE btrim(folio) = '';

CREATE INDEX IF NOT EXISTS inventario_traslados_pedido_idx
  ON inventario_traslados(pedido_id) WHERE pedido_id IS NOT NULL;
CREATE INDEX IF NOT EXISTS inventario_traslados_destino_estado_idx
  ON inventario_traslados(destino_sucursal_id, estado, despachado_at DESC);

ALTER TABLE inventario_traslados
  DROP CONSTRAINT IF EXISTS inventario_traslados_estado_check;
ALTER TABLE inventario_traslados
  ADD CONSTRAINT inventario_traslados_estado_check
  CHECK (estado IN ('Borrador','EnTransito','RecepcionParcial','RecibidoConDiferencia','Recibido','Cancelado'));

ALTER TABLE inventario_traslados
  DROP CONSTRAINT IF EXISTS inventario_traslados_check3;
ALTER TABLE inventario_traslados
  ADD CONSTRAINT inventario_traslados_check3
  CHECK (
    (estado IN ('Borrador','EnTransito','Cancelado') AND recibido_at IS NULL AND actor_recepcion_uid IS NULL)
    OR (estado IN ('RecepcionParcial','Recibido','RecibidoConDiferencia') AND recibido_at IS NOT NULL AND actor_recepcion_uid IS NOT NULL)
  );

ALTER TABLE inventario_traslado_items
  ADD COLUMN IF NOT EXISTS valor_unitario_interno NUMERIC(14,4)
    CHECK (valor_unitario_interno IS NULL OR valor_unitario_interno >= 0);
ALTER TABLE inventario_traslado_items
  ADD COLUMN IF NOT EXISTS lote_id BIGINT REFERENCES inventario_bodega_lotes(id);
ALTER TABLE inventario_traslado_items
  ADD COLUMN IF NOT EXISTS lote_codigo TEXT NOT NULL DEFAULT '';
ALTER TABLE inventario_traslado_items
  ADD COLUMN IF NOT EXISTS fecha_vencimiento DATE;

UPDATE inventario_traslado_items
SET valor_unitario_interno = costo_unitario
WHERE valor_unitario_interno IS NULL;

-- Permitir múltiples recepciones parciales trazables e idempotentes por traslado
ALTER TABLE inventario_movimientos
  ADD COLUMN IF NOT EXISTS recepcion_id TEXT;
ALTER TABLE inventario_bodega_movimientos
  ADD COLUMN IF NOT EXISTS recepcion_id TEXT;

ALTER TABLE inventario_bodega_movimientos
  DROP CONSTRAINT IF EXISTS inventario_bodega_movimientos_tipo_check;
ALTER TABLE inventario_bodega_movimientos
  ADD CONSTRAINT inventario_bodega_movimientos_tipo_check
  CHECK (tipo IN ('EntradaDirecta','Compra','Ajuste','Devolucion','TrasladoSalida','TrasladoEntrada'));

DROP INDEX IF EXISTS inventario_movimientos_traslado_tipo_producto_uq;
CREATE UNIQUE INDEX IF NOT EXISTS inventario_movimientos_traslado_salida_uq
  ON inventario_movimientos(traslado_id, producto_id)
  WHERE traslado_id IS NOT NULL AND tipo = 'TrasladoSalida';
CREATE UNIQUE INDEX IF NOT EXISTS inventario_movimientos_traslado_recepcion_uq
  ON inventario_movimientos(traslado_id, recepcion_id, tipo, producto_id)
  WHERE traslado_id IS NOT NULL AND recepcion_id IS NOT NULL;

DROP INDEX IF EXISTS inventario_bodega_movimientos_traslado_tipo_uq;
CREATE UNIQUE INDEX IF NOT EXISTS inventario_bodega_movimientos_traslado_salida_uq
  ON inventario_bodega_movimientos(traslado_id, producto_id)
  WHERE traslado_id IS NOT NULL AND tipo = 'TrasladoSalida';
CREATE UNIQUE INDEX IF NOT EXISTS inventario_bodega_movimientos_traslado_recepcion_uq
  ON inventario_bodega_movimientos(traslado_id, recepcion_id, tipo, producto_id)
  WHERE traslado_id IS NOT NULL AND recepcion_id IS NOT NULL;

CREATE TABLE IF NOT EXISTS inventario_traslado_recepciones (
  id TEXT PRIMARY KEY,
  traslado_id TEXT NOT NULL REFERENCES inventario_traslados(id),
  operacion_id TEXT NOT NULL UNIQUE,
  solicitud_hash TEXT NOT NULL,
  actor_uid TEXT NOT NULL REFERENCES usuarios(uid),
  observacion TEXT NOT NULL DEFAULT '',
  evidencia_url TEXT NOT NULL DEFAULT '',
  recibido_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS inventario_traslado_recepciones_traslado_idx
  ON inventario_traslado_recepciones(traslado_id, recibido_at DESC);

CREATE TABLE IF NOT EXISTS inventario_traslado_recepcion_items (
  id BIGSERIAL PRIMARY KEY,
  recepcion_id TEXT NOT NULL REFERENCES inventario_traslado_recepciones(id),
  producto_id TEXT NOT NULL REFERENCES productos(id),
  cantidad_aceptada NUMERIC(14,3) NOT NULL DEFAULT 0 CHECK (cantidad_aceptada >= 0),
  cantidad_faltante NUMERIC(14,3) NOT NULL DEFAULT 0 CHECK (cantidad_faltante >= 0),
  cantidad_danada NUMERIC(14,3) NOT NULL DEFAULT 0 CHECK (cantidad_danada >= 0),
  cantidad_sobrante NUMERIC(14,3) NOT NULL DEFAULT 0 CHECK (cantidad_sobrante >= 0),
  valor_unitario_interno NUMERIC(14,4) NOT NULL DEFAULT 0 CHECK (valor_unitario_interno >= 0),
  motivo_diferencia TEXT NOT NULL DEFAULT '',
  sobrante_estado TEXT NOT NULL DEFAULT 'Ninguno'
    CHECK (sobrante_estado IN ('Ninguno','Pendiente','Aprobado','Rechazado')),
  sobrante_resuelto_por TEXT REFERENCES usuarios(uid),
  sobrante_resuelto_at TIMESTAMPTZ,
  faltante_resolucion TEXT NOT NULL DEFAULT 'Ninguno'
    CHECK (faltante_resolucion IN ('Ninguno','Pendiente','EntregaPosterior','Devolucion','Ajuste')),
  faltante_resuelto_por TEXT REFERENCES usuarios(uid),
  faltante_resuelto_at TIMESTAMPTZ,
  UNIQUE (recepcion_id, producto_id)
);

-- 5. Crédito interno por sucursal (independiente de cuentas_por_pagar a proveedores)
CREATE TABLE IF NOT EXISTS inventario_credito_config_sucursal (
  sucursal_id TEXT PRIMARY KEY REFERENCES sucursales(id),
  dias_vencimiento INTEGER CHECK (dias_vencimiento IS NULL OR dias_vencimiento >= 0),
  updated_at TIMESTAMPTZ NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS inventario_credito_cargos (
  id TEXT PRIMARY KEY,
  sucursal_id TEXT NOT NULL REFERENCES sucursales(id),
  traslado_id TEXT NOT NULL REFERENCES inventario_traslados(id),
  recepcion_id TEXT NOT NULL REFERENCES inventario_traslado_recepciones(id) UNIQUE,
  folio TEXT NOT NULL,
  fecha DATE NOT NULL,
  fecha_vencimiento DATE,
  monto_original NUMERIC(14,2) NOT NULL CHECK (monto_original > 0),
  monto_ajustado NUMERIC(14,2) NOT NULL DEFAULT 0,
  monto_abonado NUMERIC(14,2) NOT NULL DEFAULT 0 CHECK (monto_abonado >= 0),
  estado TEXT NOT NULL DEFAULT 'Pendiente'
    CHECK (estado IN ('Pendiente','Parcial','Pagado','Anulado')),
  actor_uid TEXT NOT NULL REFERENCES usuarios(uid),
  created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  updated_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  CHECK (monto_original + monto_ajustado - monto_abonado >= 0)
);
CREATE INDEX IF NOT EXISTS inventario_credito_cargos_sucursal_idx
  ON inventario_credito_cargos(sucursal_id, fecha DESC, created_at DESC);

CREATE TABLE IF NOT EXISTS inventario_credito_abonos (
  id TEXT PRIMARY KEY,
  sucursal_id TEXT NOT NULL REFERENCES sucursales(id),
  operacion_id TEXT NOT NULL UNIQUE,
  fecha DATE NOT NULL,
  monto NUMERIC(14,2) NOT NULL CHECK (monto > 0),
  metodo_pago TEXT NOT NULL DEFAULT 'Transferencia',
  referencia TEXT NOT NULL DEFAULT '',
  observacion TEXT NOT NULL DEFAULT '',
  comprobante_url TEXT NOT NULL DEFAULT '',
  actor_uid TEXT NOT NULL REFERENCES usuarios(uid),
  created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS inventario_credito_abonos_sucursal_idx
  ON inventario_credito_abonos(sucursal_id, fecha DESC, created_at DESC);

CREATE TABLE IF NOT EXISTS inventario_credito_abono_aplicaciones (
  id BIGSERIAL PRIMARY KEY,
  abono_id TEXT NOT NULL REFERENCES inventario_credito_abonos(id),
  cargo_id TEXT NOT NULL REFERENCES inventario_credito_cargos(id),
  monto NUMERIC(14,2) NOT NULL CHECK (monto > 0),
  UNIQUE (abono_id, cargo_id)
);

CREATE TABLE IF NOT EXISTS inventario_credito_ajustes (
  id TEXT PRIMARY KEY,
  cargo_id TEXT NOT NULL REFERENCES inventario_credito_cargos(id),
  sucursal_id TEXT NOT NULL REFERENCES sucursales(id),
  operacion_id TEXT NOT NULL UNIQUE,
  tipo TEXT NOT NULL CHECK (tipo IN ('Devolucion','Correccion','Anulacion')),
  monto NUMERIC(14,2) NOT NULL CHECK (monto <> 0),
  motivo TEXT NOT NULL CHECK (length(btrim(motivo)) BETWEEN 1 AND 300),
  actor_uid TEXT NOT NULL REFERENCES usuarios(uid),
  created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS inventario_credito_ajustes_cargo_idx
  ON inventario_credito_ajustes(cargo_id, created_at DESC);

COMMIT;

