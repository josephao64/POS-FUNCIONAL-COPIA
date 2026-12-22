-- 101_bodega_devoluciones_transito.sql
-- Devolución iniciada por la sucursal: se despacha (sale de la sucursal y queda En tránsito) y la nota de crédito
-- se genera solo cuando Bodega Central confirma la recepción, al costo original del despacho. Mientras siga en
-- tránsito puede anularse: la existencia vuelve a la sucursal y no se genera crédito ni movimiento financiero.
-- Las devoluciones ya registradas (flujo de un paso) quedan como Recibidas. Aditiva e idempotente.
BEGIN;
ALTER TABLE inventario_devoluciones_bodega
    ADD COLUMN IF NOT EXISTS estado text NOT NULL DEFAULT 'Recibida',
    ADD COLUMN IF NOT EXISTS despachado_at timestamptz NULL,
    ADD COLUMN IF NOT EXISTS equipo_despacho_id text NULL REFERENCES bodega_equipos_autorizados(id),
    ADD COLUMN IF NOT EXISTS recibido_por text NULL,
    ADD COLUMN IF NOT EXISTS recibido_at timestamptz NULL,
    ADD COLUMN IF NOT EXISTS anulado_por text NULL,
    ADD COLUMN IF NOT EXISTS anulado_at timestamptz NULL,
    ADD COLUMN IF NOT EXISTS motivo_anulacion text NULL,
    ADD COLUMN IF NOT EXISTS equipo_anulacion_id text NULL REFERENCES bodega_equipos_autorizados(id);
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'devolucion_bodega_estado_chk') THEN
        ALTER TABLE inventario_devoluciones_bodega
            ADD CONSTRAINT devolucion_bodega_estado_chk CHECK (estado IN ('EnTransito', 'Recibida', 'Anulada'));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'devolucion_bodega_credito_recibida_chk') THEN
        -- La nota de crédito (saldo disponible) solo existe en devoluciones recibidas.
        ALTER TABLE inventario_devoluciones_bodega
            ADD CONSTRAINT devolucion_bodega_credito_recibida_chk CHECK (estado = 'Recibida' OR disponible = 0);
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'devolucion_bodega_anulacion_chk') THEN
        ALTER TABLE inventario_devoluciones_bodega
            ADD CONSTRAINT devolucion_bodega_anulacion_chk CHECK (estado <> 'Anulada'
                OR (anulado_por IS NOT NULL AND anulado_at IS NOT NULL AND length(btrim(COALESCE(motivo_anulacion, ''))) BETWEEN 1 AND 300));
    END IF;
END $$;
UPDATE inventario_devoluciones_bodega
   SET recibido_por = actor_uid, recibido_at = creado, despachado_at = creado
 WHERE estado = 'Recibida' AND recibido_at IS NULL;
CREATE INDEX IF NOT EXISTS devolucion_bodega_transito ON inventario_devoluciones_bodega(creado) WHERE estado = 'EnTransito';
COMMIT;
