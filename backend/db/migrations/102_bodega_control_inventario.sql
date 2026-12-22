-- Etapa 3. Aplicación manual por entorno antes de activar el código.
BEGIN;
ALTER TABLE inventario_bodega_productos
  ADD COLUMN IF NOT EXISTS abastecimiento text NOT NULL DEFAULT 'Inventario' CHECK (abastecimiento IN ('Inventario','Encargo','Ambas')),
  ADD COLUMN IF NOT EXISTS fraccionable boolean NOT NULL DEFAULT true,
  ADD COLUMN IF NOT EXISTS factor_maestro numeric(13,6) NOT NULL DEFAULT 1 CHECK(factor_maestro>0);
ALTER TABLE inventario_producto_presentaciones ADD COLUMN IF NOT EXISTS contenido_variable boolean NOT NULL DEFAULT false;

-- Desglose histórico de la toma de apertura. El saldo se registra solo en la toma existente.
CREATE TABLE IF NOT EXISTS inventario_bodega_apertura (
    toma_id text PRIMARY KEY REFERENCES inventario_tomas(id),
    revision integer NOT NULL DEFAULT 0,
    detalle jsonb NOT NULL DEFAULT '[]' CHECK(jsonb_typeof(detalle)='array')
);
CREATE TABLE IF NOT EXISTS inventario_bodega_retenciones (
    operacion text PRIMARY KEY, producto_id text NOT NULL REFERENCES productos(id),
    clase text NOT NULL CHECK(clase IN ('Danado','Vencido')),
    cantidad numeric(14,3) NOT NULL CHECK(cantidad>0),
    pendiente numeric(14,3) NOT NULL CHECK(pendiente>=0 AND pendiente<=cantidad),
    costo numeric(18,6) NOT NULL, motivo text NOT NULL,
    lote_id bigint REFERENCES inventario_bodega_lotes(id),
    usuario text NOT NULL REFERENCES usuarios(uid), creado timestamptz NOT NULL DEFAULT now()
);
CREATE TABLE IF NOT EXISTS inventario_bodega_resoluciones (
    id text PRIMARY KEY, operacion text NOT NULL REFERENCES inventario_bodega_retenciones(operacion),
    destino text NOT NULL CHECK(destino IN ('Reincorporar','Proveedor','Perdida','Descarte')),
    cantidad numeric(14,3) NOT NULL CHECK(cantidad>0), motivo text NOT NULL,
    usuario text NOT NULL REFERENCES usuarios(uid), creado timestamptz NOT NULL DEFAULT now()
);
COMMIT;
