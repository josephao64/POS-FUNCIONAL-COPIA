-- 080: anulación auditable de compras y cuentas por pagar asociadas + idempotencia en guardado de compras.
-- Aditiva e idempotente: preserva 100% de registros existentes en producción.
BEGIN;

ALTER TABLE compras ADD COLUMN IF NOT EXISTS estado TEXT NOT NULL DEFAULT 'Activa';
ALTER TABLE compras ADD COLUMN IF NOT EXISTS anulada_at TIMESTAMPTZ;
ALTER TABLE compras ADD COLUMN IF NOT EXISTS anulada_por_uid TEXT REFERENCES usuarios(uid);
ALTER TABLE compras ADD COLUMN IF NOT EXISTS anulada_por_nombre TEXT NOT NULL DEFAULT '';
ALTER TABLE compras ADD COLUMN IF NOT EXISTS anulada_motivo TEXT NOT NULL DEFAULT '';
ALTER TABLE compras ADD COLUMN IF NOT EXISTS operacion_id TEXT;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'compras_estado_check') THEN
    ALTER TABLE compras ADD CONSTRAINT compras_estado_check
      CHECK (estado IN ('Activa', 'Anulada'));
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'compras_anulacion_consistente_check') THEN
    ALTER TABLE compras ADD CONSTRAINT compras_anulacion_consistente_check
      CHECK (
        (estado = 'Activa' AND anulada_at IS NULL) OR
        (estado = 'Anulada' AND anulada_at IS NOT NULL AND btrim(anulada_motivo) <> '')
      );
  END IF;
END $$;

CREATE UNIQUE INDEX IF NOT EXISTS compras_operacion_id_unico
  ON compras (operacion_id)
  WHERE operacion_id IS NOT NULL;

CREATE INDEX IF NOT EXISTS compras_dup_check_idx
  ON compras (sucursal_id, proveedor_id, fecha, total)
  WHERE estado = 'Activa';

ALTER TABLE cuentas_por_pagar ADD COLUMN IF NOT EXISTS estado TEXT NOT NULL DEFAULT 'Activa';
ALTER TABLE cuentas_por_pagar ADD COLUMN IF NOT EXISTS anulada_at TIMESTAMPTZ;
ALTER TABLE cuentas_por_pagar ADD COLUMN IF NOT EXISTS anulada_por_uid TEXT REFERENCES usuarios(uid);
ALTER TABLE cuentas_por_pagar ADD COLUMN IF NOT EXISTS anulada_motivo TEXT NOT NULL DEFAULT '';

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'cuentas_por_pagar_estado_check') THEN
    ALTER TABLE cuentas_por_pagar ADD CONSTRAINT cuentas_por_pagar_estado_check
      CHECK (estado IN ('Activa', 'Anulada'));
  END IF;
END $$;

CREATE OR REPLACE VIEW v_cuentas_por_pagar AS
SELECT c.id,
       c.sucursal_id,
       c.proveedor,
       c.tipo,
       c.referencia,
       c.fecha,
       c.vencimiento,
       c.total,
       c.pagado,
       c.created_by,
       c.created_at,
       c.updated_at,
       c.proveedor_id,
       c.vencimiento_manual,
       CASE WHEN c.estado = 'Anulada' THEN 0::numeric ELSE c.total - c.pagado END AS saldo,
       CASE
         WHEN c.estado = 'Anulada' THEN 'Anulada'
         WHEN c.pagado >= c.total THEN 'Pagada'
         WHEN c.vencimiento IS NOT NULL AND c.vencimiento < (now() AT TIME ZONE 'America/Guatemala')::date THEN 'Vencida'
         WHEN c.pagado > 0 THEN 'Parcial'
         ELSE 'Pendiente'
       END AS estado,
       CASE
         WHEN c.estado = 'Anulada' THEN NULL::integer
         ELSE c.vencimiento - (now() AT TIME ZONE 'America/Guatemala')::date
       END AS dias_para_vencer
  FROM cuentas_por_pagar c;

COMMIT;
