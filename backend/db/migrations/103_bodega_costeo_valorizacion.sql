-- 103_bodega_costeo_valorizacion.sql
-- Etapa 4. Costo promedio ponderado móvil de Bodega Central con capas valorizada y pendiente de valorización.
--   * La existencia guarda qué parte no tiene costo conocido (cantidad_pendiente). El promedio aplica solo a la
--     parte valorizada y solo esa parte puede despacharse. Un costo pendiente ya no se representa como costo cero.
--   * Movimientos, lotes y retenciones identifican la cantidad sin costo; los costos internos usan 6 decimales.
--   * inventario_bodega_valorizaciones registra la valorización posterior de existencias pendientes.
-- Requiere 102_bodega_control_inventario.sql. Aditiva e idempotente; no modifica valores de movimientos históricos.
-- Aplicación manual por entorno ANTES de activar el código de la etapa 4.
BEGIN;

-- 1. Existencias: capa pendiente. Una existencia positiva con costo promedio cero ya era, en la práctica,
--    mercadería sin costo conocido: se marca como pendiente para que ninguna entrada posterior la oculte.
ALTER TABLE inventario_bodega_existencias
    ADD COLUMN IF NOT EXISTS cantidad_pendiente numeric(14,3) NOT NULL DEFAULT 0;
-- No reclasificar reservas al reaplicar 103 después de 108.
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_attribute WHERE attrelid = 'inventario_bodega_existencias'::regclass
                   AND attname = 'cantidad_encargo' AND NOT attisdropped) THEN
        UPDATE inventario_bodega_existencias
           SET cantidad_pendiente = cantidad
         WHERE costo_promedio = 0 AND cantidad > 0 AND cantidad_pendiente = 0;
    END IF;
END $$;
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid = 'inventario_bodega_existencias'::regclass AND conname = 'bodega_existencia_pendiente_chk') THEN
        ALTER TABLE inventario_bodega_existencias
            ADD CONSTRAINT bodega_existencia_pendiente_chk
            CHECK (cantidad_pendiente >= 0 AND cantidad_pendiente <= GREATEST(cantidad, 0));
    END IF;
END $$;

-- 2. Movimientos (Kardex): parte de la cantidad sin costo conocido. Valor del movimiento =
--    (|cantidad| - cantidad_sin_costo) × costo_unitario. Los movimientos anteriores conservan sus valores.
ALTER TABLE inventario_bodega_movimientos
    ADD COLUMN IF NOT EXISTS cantidad_sin_costo numeric(14,3) NOT NULL DEFAULT 0;
ALTER TABLE inventario_bodega_movimientos ALTER COLUMN costo_unitario TYPE numeric(18,6);
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid = 'inventario_bodega_movimientos'::regclass AND conname = 'bodega_movimiento_sin_costo_chk') THEN
        ALTER TABLE inventario_bodega_movimientos
            ADD CONSTRAINT bodega_movimiento_sin_costo_chk
            CHECK (cantidad_sin_costo >= 0 AND cantidad_sin_costo <= abs(cantidad));
    END IF;
END $$;

-- 3. Lotes: identificación del lote cuyo costo aún no se conoce.
ALTER TABLE inventario_bodega_lotes
    ADD COLUMN IF NOT EXISTS costo_pendiente boolean NOT NULL DEFAULT false;
ALTER TABLE inventario_bodega_lotes ALTER COLUMN costo_unitario TYPE numeric(18,6);
-- No reclasificar reservas al reaplicar 103 después de 108.
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_attribute WHERE attrelid = 'inventario_bodega_existencias'::regclass
                   AND attname = 'cantidad_encargo' AND NOT attisdropped) THEN
        UPDATE inventario_bodega_lotes l
           SET costo_pendiente = true
         WHERE l.costo_unitario = 0 AND l.cantidad_disponible > 0 AND NOT l.costo_pendiente
           AND EXISTS (SELECT 1 FROM inventario_bodega_existencias e
                       WHERE e.producto_id = l.producto_id AND e.cantidad_pendiente > 0);
    END IF;
END $$;

-- 4. Costo base de compras de Bodega Central con la misma precisión interna.
ALTER TABLE compra_items ALTER COLUMN costo_base_bodega TYPE numeric(18,6);

-- 5. Retenciones (dañado / vencido): parte separada sin costo conocido y saldo de esa parte por resolver.
ALTER TABLE inventario_bodega_retenciones
    ADD COLUMN IF NOT EXISTS cantidad_sin_costo numeric(14,3) NOT NULL DEFAULT 0,
    ADD COLUMN IF NOT EXISTS sin_costo_pendiente numeric(14,3) NOT NULL DEFAULT 0;
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid = 'inventario_bodega_retenciones'::regclass AND conname = 'bodega_retencion_sin_costo_chk') THEN
        ALTER TABLE inventario_bodega_retenciones
            ADD CONSTRAINT bodega_retencion_sin_costo_chk
            CHECK (cantidad_sin_costo >= 0 AND cantidad_sin_costo <= cantidad
                   AND sin_costo_pendiente >= 0 AND sin_costo_pendiente <= cantidad_sin_costo
                   AND sin_costo_pendiente <= pendiente);
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid = 'inventario_bodega_retenciones'::regclass AND conname = 'bodega_retencion_costo_chk') THEN
        ALTER TABLE inventario_bodega_retenciones
            ADD CONSTRAINT bodega_retencion_costo_chk CHECK (costo >= 0);
    END IF;
END $$;
CREATE INDEX IF NOT EXISTS idx_bodega_resoluciones_operacion ON inventario_bodega_resoluciones(operacion, creado);

-- 6. Valorización posterior de existencias pendientes (distinta de la revaluación).
CREATE TABLE IF NOT EXISTS inventario_bodega_valorizaciones (
    id text PRIMARY KEY,
    producto_id text NOT NULL REFERENCES productos(id),
    lote_id bigint NULL REFERENCES inventario_bodega_lotes(id),
    cantidad numeric(14,3) NOT NULL CHECK (cantidad > 0),
    costo_unitario numeric(18,6) NOT NULL CHECK (costo_unitario > 0),
    importe numeric(18,2) NOT NULL CHECK (importe > 0),
    existencia numeric(14,3) NOT NULL CHECK (existencia >= 0),
    pendiente_anterior numeric(14,3) NOT NULL CHECK (pendiente_anterior >= cantidad),
    costo_anterior numeric(18,6) NOT NULL CHECK (costo_anterior >= 0),
    costo_nuevo numeric(18,6) NOT NULL CHECK (costo_nuevo > 0),
    documento text NOT NULL DEFAULT '' CHECK (length(documento) <= 120),
    motivo text NOT NULL CHECK (length(btrim(motivo)) BETWEEN 1 AND 300),
    actor_uid text NOT NULL REFERENCES usuarios(uid),
    creado timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS idx_bodega_valorizaciones_producto ON inventario_bodega_valorizaciones(producto_id, creado DESC);

COMMIT;
