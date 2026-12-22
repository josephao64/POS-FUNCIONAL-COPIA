-- 094_bodega_central_catalogo_empaques.sql
-- Reestructuración e independencia operativa del módulo de Bodega Central:
--   1. Catálogo operativo independiente de Bodega ligado al catálogo maestro productos (sin duplicar registros).
--   2. Catálogos administrables de categorías y unidades de medida de Bodega Central.
--   3. Presentaciones de compra/almacenamiento/despacho y equivalencias por producto con conversión automática.
--   4. Trazabilidad aditiva de empaque/conversión y salidas justificadas (dañado, vencido, devolución, otra salida).
-- 100% aditiva e idempotente; preserva todos los datos históricos y operaciones de restaurantes.

BEGIN;

-- 1. Catálogo operativo de Bodega Central (por producto maestro)
CREATE TABLE IF NOT EXISTS inventario_bodega_productos (
  producto_id TEXT PRIMARY KEY REFERENCES productos(id) ON DELETE CASCADE,
  habilitado BOOLEAN NOT NULL DEFAULT true,
  categoria_bodega TEXT NOT NULL DEFAULT '',
  unidad_base TEXT NOT NULL DEFAULT 'Unidad',
  costo_unitario_bodega NUMERIC(14,4) NULL CHECK (costo_unitario_bodega IS NULL OR costo_unitario_bodega >= 0),
  proveedor_id TEXT NULL REFERENCES proveedores(id) ON DELETE SET NULL,
  observaciones TEXT NOT NULL DEFAULT '',
  actualizado_por TEXT NULL REFERENCES usuarios(uid) ON DELETE SET NULL,
  created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  updated_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS idx_bodega_productos_hab ON inventario_bodega_productos(habilitado, categoria_bodega);

-- 2. Unidades de medida administrables en Bodega Central
CREATE TABLE IF NOT EXISTS inventario_bodega_unidades (
  id TEXT PRIMARY KEY,
  nombre TEXT NOT NULL CHECK (length(btrim(nombre)) BETWEEN 1 AND 60),
  abreviatura TEXT NOT NULL DEFAULT '' CHECK (length(btrim(abreviatura)) <= 20),
  permite_decimales BOOLEAN NOT NULL DEFAULT true,
  activa BOOLEAN NOT NULL DEFAULT true,
  orden INT NOT NULL DEFAULT 100,
  created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  updated_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
CREATE UNIQUE INDEX IF NOT EXISTS idx_bodega_unidades_nombre_lower
  ON inventario_bodega_unidades (LOWER(BTRIM(nombre)));

INSERT INTO inventario_bodega_unidades (id, nombre, abreviatura, permite_decimales, activa, orden, created_at, updated_at) VALUES
  ('und-unidad',    'Unidad',    'und',  false, true, 10, now(), now()),
  ('und-libra',     'Libra',     'lb',   true,  true, 20, now(), now()),
  ('und-onza',      'Onza',      'oz',   true,  true, 30, now(), now()),
  ('und-kilogramo', 'Kilogramo', 'kg',   true,  true, 40, now(), now()),
  ('und-gramo',     'Gramo',     'g',    true,  true, 50, now(), now()),
  ('und-litro',     'Litro',     'L',    true,  true, 60, now(), now()),
  ('und-mililitro', 'Mililitro', 'ml',   true,  true, 70, now(), now()),
  ('und-galon',     'Galón',     'gal',  true,  true, 80, now(), now()),
  ('und-caja',      'Caja',      'cja',  true,  true, 90, now(), now()),
  ('und-fardo',     'Fardo',     'fdo',  true,  true, 100, now(), now()),
  ('und-paquete',   'Paquete',   'paq',  true,  true, 110, now(), now()),
  ('und-bolsa',     'Bolsa',     'bls',  true,  true, 120, now(), now()),
  ('und-bote',      'Bote',      'bte',  true,  true, 130, now(), now()),
  ('und-botella',   'Botella',   'bot',  false, true, 140, now(), now()),
  ('und-lata',      'Lata',      'lta',  false, true, 150, now(), now()),
  ('und-docena',    'Docena',    'doc',  true,  true, 160, now(), now()),
  ('und-bandeja',   'Bandeja',   'bdj',  true,  true, 170, now(), now()),
  ('und-rollo',     'Rollo',     'rll',  true,  true, 180, now(), now())
ON CONFLICT DO NOTHING;

-- 3. Categorías operativas propias de Bodega Central
CREATE TABLE IF NOT EXISTS inventario_bodega_categorias (
  id TEXT PRIMARY KEY,
  nombre TEXT NOT NULL CHECK (length(btrim(nombre)) BETWEEN 1 AND 80),
  activa BOOLEAN NOT NULL DEFAULT true,
  orden INT NOT NULL DEFAULT 100,
  created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  updated_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
CREATE UNIQUE INDEX IF NOT EXISTS idx_bodega_categorias_nombre_lower
  ON inventario_bodega_categorias (LOWER(BTRIM(nombre)));

-- 4. Presentaciones de compra, empaques y equivalencias hacia la unidad base
CREATE TABLE IF NOT EXISTS inventario_producto_presentaciones (
  id BIGSERIAL PRIMARY KEY,
  producto_id TEXT NOT NULL REFERENCES productos(id) ON DELETE CASCADE,
  nombre TEXT NOT NULL CHECK (length(btrim(nombre)) BETWEEN 1 AND 100),
  unidad_empaque TEXT NOT NULL CHECK (length(btrim(unidad_empaque)) BETWEEN 1 AND 60),
  factor_conversion NUMERIC(14,4) NOT NULL CHECK (factor_conversion > 0),
  codigo_barras TEXT NOT NULL DEFAULT '',
  costo_referencia NUMERIC(14,4) NULL CHECK (costo_referencia IS NULL OR costo_referencia >= 0),
  es_compra BOOLEAN NOT NULL DEFAULT true,
  es_despacho BOOLEAN NOT NULL DEFAULT true,
  es_predeterminada_compra BOOLEAN NOT NULL DEFAULT false,
  es_predeterminada_despacho BOOLEAN NOT NULL DEFAULT false,
  activa BOOLEAN NOT NULL DEFAULT true,
  created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  updated_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS idx_inv_prod_pres_prod ON inventario_producto_presentaciones(producto_id, activa);

-- 5. Trazabilidad aditiva de empaque/conversión y salidas justificadas
ALTER TABLE inventario_bodega_movimientos
  ADD COLUMN IF NOT EXISTS presentacion_nombre TEXT NOT NULL DEFAULT '',
  ADD COLUMN IF NOT EXISTS cantidad_presentacion NUMERIC(14,3) NULL,
  ADD COLUMN IF NOT EXISTS factor_conversion NUMERIC(14,4) NULL,
  ADD COLUMN IF NOT EXISTS subtipo_salida TEXT NOT NULL DEFAULT '';

ALTER TABLE inventario_bodega_movimientos
  DROP CONSTRAINT IF EXISTS inventario_bodega_movimientos_tipo_check;
ALTER TABLE inventario_bodega_movimientos
  ADD CONSTRAINT inventario_bodega_movimientos_tipo_check
  CHECK (tipo IN ('EntradaDirecta','Compra','Ajuste','Devolucion','SalidaJustificada','TrasladoSalida','TrasladoEntrada'));

ALTER TABLE inventario_bodega_movimientos
  DROP CONSTRAINT IF EXISTS inventario_bodega_movimientos_subtipo_salida_check;
ALTER TABLE inventario_bodega_movimientos
  ADD CONSTRAINT inventario_bodega_movimientos_subtipo_salida_check
  CHECK (subtipo_salida IN ('','Danado','Vencido','DevolucionProveedor','OtraSalida'));

ALTER TABLE inventario_traslado_items
  ADD COLUMN IF NOT EXISTS presentacion_nombre TEXT NOT NULL DEFAULT '',
  ADD COLUMN IF NOT EXISTS cantidad_presentacion NUMERIC(14,3) NULL,
  ADD COLUMN IF NOT EXISTS factor_conversion NUMERIC(14,4) NULL;

ALTER TABLE inventario_pedido_items
  ADD COLUMN IF NOT EXISTS presentacion_nombre TEXT NOT NULL DEFAULT '',
  ADD COLUMN IF NOT EXISTS cantidad_presentacion NUMERIC(14,3) NULL,
  ADD COLUMN IF NOT EXISTS factor_conversion NUMERIC(14,4) NULL;

ALTER TABLE compra_items
  ADD COLUMN IF NOT EXISTS presentacion_nombre TEXT NOT NULL DEFAULT '',
  ADD COLUMN IF NOT EXISTS cantidad_presentacion NUMERIC(14,3) NULL,
  ADD COLUMN IF NOT EXISTS factor_conversion NUMERIC(14,4) NULL;

-- 6. Migración inicial no destructiva de productos existentes hacia inventario_bodega_productos:
-- Solo habilitar productos con actividad previa de Bodega Central.
INSERT INTO inventario_bodega_productos (
  producto_id, habilitado, categoria_bodega, unidad_base, costo_unitario_bodega, proveedor_id, observaciones, created_at, updated_at
)
SELECT
  p.id,
  CASE
    WHEN EXISTS (SELECT 1 FROM inventario_bodega_existencias e WHERE e.producto_id = p.id)
      OR EXISTS (SELECT 1 FROM inventario_bodega_movimientos m WHERE m.producto_id = p.id)
      OR EXISTS (SELECT 1 FROM inventario_bodega_lotes l WHERE l.producto_id = p.id)
      OR EXISTS (SELECT 1 FROM inventario_traslado_items ti JOIN inventario_traslados t ON t.id=ti.traslado_id WHERE ti.producto_id = p.id AND (t.origen_tipo='Bodega' OR t.destino_tipo='Bodega'))
      OR EXISTS (SELECT 1 FROM inventario_pedido_items pi WHERE pi.producto_id = p.id)
      OR EXISTS (
        SELECT 1 FROM compra_items ci
        JOIN compras c ON c.id = ci.compra_id
        WHERE ci.producto_id = p.id AND c.sucursal_id = 'BODEGA-CENTRAL'
      )
    THEN true
    ELSE false
  END,
  COALESCE(NULLIF(BTRIM(p.categoria), ''), ''),
  COALESCE(NULLIF(BTRIM(p.unidad), ''), 'Unidad'),
  NULL,
  p.proveedor_id,
  '',
  now(),
  now()
FROM productos p
ON CONFLICT (producto_id) DO NOTHING;

-- Poblar categorías iniciales de Bodega a partir de las categorías ya usadas por productos habilitados
INSERT INTO inventario_bodega_categorias (id, nombre, activa, orden, created_at, updated_at)
SELECT
  'bcat-' || substr(md5(lower(btrim(bp.categoria_bodega))), 1, 12),
  MIN(btrim(bp.categoria_bodega)),
  true,
  100, now(), now()
FROM inventario_bodega_productos bp
WHERE bp.habilitado = true
  AND btrim(bp.categoria_bodega) <> ''
GROUP BY lower(btrim(bp.categoria_bodega))
ON CONFLICT DO NOTHING;

COMMIT;
