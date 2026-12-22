-- ============================================================================
-- 071_areas_preparacion_e_impresoras_comandas.sql
-- Migración aditiva e idempotente para:
--   1. Áreas de preparación configurables (Cocina predeterminada, Barra de preparación, etc.)
--   2. Configuración de impresora general, por área (por sucursal) e individual por producto
--   3. Asignación de área de preparación a usuarios con rol 'cocina'
--   4. Generación e impresión de comandas segmentadas por área y destino de impresora
--
-- Garantías de preservación de datos en producción:
--   - No borra tablas, columnas ni históricos existentes.
--   - Crea el área predeterminada 'cocina-general' ("Cocina") y vincula comandas y usuarios
--     de cocina existentes a dicha área para preservar el comportamiento actual sin cortes.
--   - Productos existentes mantienen su comportamiento actual: los que ya tienen
--     requiere_cocina = true y area_preparacion_id NULL operan automáticamente en 'cocina-general'.
-- ============================================================================

BEGIN;

-- 1. Catálogo de áreas de preparación
CREATE TABLE IF NOT EXISTS areas_preparacion (
    id TEXT PRIMARY KEY DEFAULT gen_random_uuid()::text,
    nombre TEXT NOT NULL,
    descripcion TEXT NOT NULL DEFAULT '',
    es_predeterminada BOOLEAN NOT NULL DEFAULT false,
    activa BOOLEAN NOT NULL DEFAULT true,
    orden INT NOT NULL DEFAULT 10,
    created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT now()
);

CREATE UNIQUE INDEX IF NOT EXISTS areas_preparacion_nombre_uq
    ON areas_preparacion (lower(btrim(nombre)));

CREATE UNIQUE INDEX IF NOT EXISTS areas_preparacion_unica_predeterminada_uq
    ON areas_preparacion (es_predeterminada) WHERE es_predeterminada = true;

INSERT INTO areas_preparacion (id, nombre, descripcion, es_predeterminada, activa, orden)
VALUES ('cocina-general', 'Cocina', 'Área predeterminada de preparación de alimentos.', true, true, 1)
ON CONFLICT (id) DO NOTHING;

-- Asegura que si existía un área con nombre 'Cocina' pero distinto id, exista una predeterminada
UPDATE areas_preparacion
SET es_predeterminada = true, activa = true
WHERE id = 'cocina-general'
  AND NOT EXISTS (SELECT 1 FROM areas_preparacion WHERE es_predeterminada = true);

-- 2. Configuración por sucursal para cada área de preparación (hereda de cocina_configuracion si está vacío/NULL)
CREATE TABLE IF NOT EXISTS area_preparacion_sucursal (
    sucursal_id TEXT NOT NULL REFERENCES sucursales(id),
    area_id TEXT NOT NULL REFERENCES areas_preparacion(id),
    impresora TEXT NOT NULL DEFAULT '',
    impresora_modo TEXT NOT NULL DEFAULT ''
        CHECK (impresora_modo IN ('', 'Windows', 'EscPosRaw', 'Tcp9100', 'Navegador')),
    metodo_entrega TEXT NOT NULL DEFAULT ''
        CHECK (metodo_entrega IN ('', 'Pantalla', 'Impresion', 'Ambos')),
    origen_impresion TEXT NOT NULL DEFAULT ''
        CHECK (origen_impresion IN ('', 'Pos', 'Cocina')),
    sonido_nueva_orden BOOLEAN,
    updated_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    PRIMARY KEY (sucursal_id, area_id)
);

CREATE INDEX IF NOT EXISTS area_preparacion_sucursal_area_idx
    ON area_preparacion_sucursal (area_id);

-- 3. Configuración individual de impresora de comanda por producto y sucursal (override por sucursal)
CREATE TABLE IF NOT EXISTS producto_impresora_comanda (
    sucursal_id TEXT NOT NULL REFERENCES sucursales(id),
    producto_id TEXT NOT NULL REFERENCES productos(id),
    impresora TEXT NOT NULL DEFAULT '',
    impresora_modo TEXT NOT NULL DEFAULT ''
        CHECK (impresora_modo IN ('', 'Windows', 'EscPosRaw', 'Tcp9100', 'Navegador')),
    usar_herencia BOOLEAN NOT NULL DEFAULT false,
    updated_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    PRIMARY KEY (sucursal_id, producto_id)
);

CREATE INDEX IF NOT EXISTS producto_impresora_comanda_prod_idx
    ON producto_impresora_comanda (producto_id);

-- 4. Extensiones aditivas en productos y producto_grupos (compatibles con catálogo y menú POS existentes)
ALTER TABLE productos
    ADD COLUMN IF NOT EXISTS area_preparacion_id TEXT REFERENCES areas_preparacion(id);
ALTER TABLE productos
    ADD COLUMN IF NOT EXISTS impresora_comanda TEXT NOT NULL DEFAULT '';
ALTER TABLE productos
    ADD COLUMN IF NOT EXISTS impresora_comanda_modo TEXT NOT NULL DEFAULT '';

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'productos_impresora_comanda_modo_chk') THEN
        ALTER TABLE productos ADD CONSTRAINT productos_impresora_comanda_modo_chk
            CHECK (impresora_comanda_modo IN ('', 'Windows', 'EscPosRaw', 'Tcp9100', 'Navegador'));
    END IF;
END $$;

CREATE INDEX IF NOT EXISTS productos_area_preparacion_idx
    ON productos (area_preparacion_id) WHERE area_preparacion_id IS NOT NULL;

ALTER TABLE producto_grupos
    ADD COLUMN IF NOT EXISTS area_preparacion_id TEXT REFERENCES areas_preparacion(id);

-- 5. Asignación de área de preparación a usuarios de cocina
ALTER TABLE usuarios
    ADD COLUMN IF NOT EXISTS area_preparacion_id TEXT REFERENCES areas_preparacion(id);

CREATE INDEX IF NOT EXISTS usuarios_area_preparacion_idx
    ON usuarios (area_preparacion_id) WHERE area_preparacion_id IS NOT NULL;

-- Usuarios de cocina existentes se vinculan al área predeterminada 'Cocina' para que al crear
-- nuevas áreas (ej. Barra de preparación) no reciban órdenes ajenas sin ser reasignados.
UPDATE usuarios
SET area_preparacion_id = 'cocina-general'
WHERE role = 'cocina'
  AND area_preparacion_id IS NULL;

-- 6. Segmentación de comandas por área de preparación
ALTER TABLE comandas
    ADD COLUMN IF NOT EXISTS area_preparacion_id TEXT REFERENCES areas_preparacion(id);

UPDATE comandas
SET area_preparacion_id = 'cocina-general'
WHERE area_preparacion_id IS NULL;

ALTER TABLE comandas
    ALTER COLUMN area_preparacion_id SET DEFAULT 'cocina-general';
ALTER TABLE comandas
    ALTER COLUMN area_preparacion_id SET NOT NULL;

-- Reemplazar restricción única de una sola comanda por venta por una comanda por (venta, área)
DO $$
DECLARE
    con_name TEXT;
BEGIN
    SELECT c.conname INTO con_name
    FROM pg_constraint c
    JOIN pg_class t ON t.oid = c.conrelid
    JOIN pg_namespace n ON n.oid = t.relnamespace
    WHERE n.nspname = current_schema()
      AND t.relname = 'comandas'
      AND c.contype = 'u'
      AND array_length(c.conkey, 1) = 1
      AND (SELECT a.attname FROM pg_attribute a WHERE a.attrelid = t.oid AND a.attnum = c.conkey[1]) = 'venta_id'
    LIMIT 1;

    IF con_name IS NOT NULL THEN
        EXECUTE format('ALTER TABLE comandas DROP CONSTRAINT %I', con_name);
    END IF;
END $$;

DROP INDEX IF EXISTS comandas_venta_id_uq;
CREATE UNIQUE INDEX IF NOT EXISTS comandas_venta_area_uq
    ON comandas (venta_id, area_preparacion_id)
    WHERE venta_id IS NOT NULL;

-- Reemplazar índice único de una sola comanda por envío de mesa por una comanda por (envío, área)
DROP INDEX IF EXISTS comandas_envio_mesa_uq;
CREATE UNIQUE INDEX IF NOT EXISTS comandas_envio_mesa_area_uq
    ON comandas (envio_mesa_id, area_preparacion_id)
    WHERE envio_mesa_id IS NOT NULL;

CREATE INDEX IF NOT EXISTS comandas_sucursal_area_estado_idx
    ON comandas (sucursal_id, area_preparacion_id, estado, created_at);

COMMIT;
