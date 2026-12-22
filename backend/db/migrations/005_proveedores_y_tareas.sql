-- 005: proveedores (con días de crédito), vínculo con cuentas por pagar, estado derivado
-- y tareas administrativas de la agenda. Incremental e idempotente: no borra datos.
BEGIN;

CREATE TABLE IF NOT EXISTS proveedores (
  id TEXT PRIMARY KEY DEFAULT gen_random_uuid()::text,
  nombre TEXT NOT NULL,
  nombre_comercial TEXT NOT NULL DEFAULT '',
  nit TEXT NOT NULL DEFAULT '',
  telefono TEXT NOT NULL DEFAULT '',
  contacto TEXT NOT NULL DEFAULT '',
  direccion TEXT NOT NULL DEFAULT '',
  observaciones TEXT NOT NULL DEFAULT '',
  dias_credito INTEGER NOT NULL DEFAULT 0 CHECK (dias_credito >= 0),
  activo BOOLEAN NOT NULL DEFAULT true,
  created_by TEXT REFERENCES usuarios(uid),
  created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  updated_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
CREATE UNIQUE INDEX IF NOT EXISTS proveedores_nombre_unico ON proveedores (lower(btrim(nombre)));

-- Cuentas por pagar existentes: se reutilizan. `proveedor` (texto) se conserva como nombre
-- histórico del documento; `proveedor_id` lo liga al catálogo.
ALTER TABLE cuentas_por_pagar ADD COLUMN IF NOT EXISTS proveedor_id TEXT REFERENCES proveedores(id);
-- true = la fecha de vencimiento la escribió el usuario; false = calculada con los días de crédito.
ALTER TABLE cuentas_por_pagar ADD COLUMN IF NOT EXISTS vencimiento_manual BOOLEAN NOT NULL DEFAULT false;
CREATE INDEX IF NOT EXISTS cuentas_por_pagar_proveedor_idx ON cuentas_por_pagar(proveedor_id);

-- Proveedores que ya existían solo como texto en cuentas por pagar → catálogo.
INSERT INTO proveedores (nombre)
SELECT DISTINCT ON (lower(btrim(proveedor))) btrim(proveedor)
  FROM cuentas_por_pagar WHERE btrim(proveedor) <> ''
ON CONFLICT DO NOTHING;
UPDATE cuentas_por_pagar c SET proveedor_id = p.id
  FROM proveedores p
 WHERE c.proveedor_id IS NULL AND lower(btrim(c.proveedor)) = lower(btrim(p.nombre));
-- Antes de esta migración el vencimiento solo podía escribirse a mano: se marca como explícito.
-- (Corre una sola vez: el runner registra la migración en schema_migrations.)
UPDATE cuentas_por_pagar SET vencimiento_manual = true WHERE vencimiento IS NOT NULL AND NOT vencimiento_manual;

-- Estado derivado de la misma cuenta (no se guarda aparte): Pagada, Vencida, Parcial o Pendiente.
DROP VIEW IF EXISTS v_cuentas_por_pagar;
CREATE VIEW v_cuentas_por_pagar AS
SELECT c.*,
       c.total - c.pagado AS saldo,
       CASE
         WHEN c.pagado >= c.total THEN 'Pagada'
         WHEN c.vencimiento IS NOT NULL AND c.vencimiento < (now() AT TIME ZONE 'America/Guatemala')::date THEN 'Vencida'
         WHEN c.pagado > 0 THEN 'Parcial'
         ELSE 'Pendiente'
       END AS estado,
       c.vencimiento - (now() AT TIME ZONE 'America/Guatemala')::date AS dias_para_vencer
  FROM cuentas_por_pagar c;

-- Tareas administrativas de la agenda (antes vivían solo en el navegador).
CREATE TABLE IF NOT EXISTS tareas (
  id TEXT PRIMARY KEY DEFAULT gen_random_uuid()::text,
  titulo TEXT NOT NULL,
  descripcion TEXT NOT NULL DEFAULT '',
  inicio_at TIMESTAMPTZ NOT NULL,
  fin_at TIMESTAMPTZ NOT NULL,
  prioridad TEXT NOT NULL DEFAULT 'Media' CHECK (prioridad IN ('Alta','Media','Baja')),
  estado TEXT NOT NULL DEFAULT 'Pendiente' CHECK (estado IN ('Pendiente','En curso','Completado','Cancelada')),
  categoria TEXT NOT NULL DEFAULT '',
  frecuencia TEXT NOT NULL DEFAULT 'Nunca',
  alerta JSONB NOT NULL DEFAULT '{}'::jsonb,
  visibilidad TEXT NOT NULL DEFAULT 'all' CHECK (visibilidad IN ('all','mine','branch')),
  sucursal_id TEXT REFERENCES sucursales(id),
  owner_uid TEXT NOT NULL REFERENCES usuarios(uid),
  completado_at TIMESTAMPTZ,
  origen_local TEXT,               -- clave del evento importado desde el navegador (evita duplicados)
  created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  updated_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  CHECK (fin_at >= inicio_at)
);
CREATE INDEX IF NOT EXISTS tareas_inicio_idx ON tareas(inicio_at);
CREATE UNIQUE INDEX IF NOT EXISTS tareas_origen_local_unico ON tareas(owner_uid, origen_local) WHERE origen_local IS NOT NULL;
COMMIT;
