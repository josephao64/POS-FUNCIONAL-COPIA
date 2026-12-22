-- 013: comprobantes (fotos de facturas, recibos, vales, boletas) con retención de 30 días.
--   - Los comprobantes se conservan 30 días; después se borra el contenido del archivo, pero la fila queda
--     (eliminado_at) para poder mostrar "Comprobante eliminado por política de retención".
--   - Los datos del movimiento (compra, gasto, pago, liquidación) nunca se borran.
--   - Los logos de sucursal no se retienen (retener=false).
-- Incremental: no borra datos.
BEGIN;
ALTER TABLE archivos ADD COLUMN IF NOT EXISTS retener BOOLEAN NOT NULL DEFAULT true;
ALTER TABLE archivos ADD COLUMN IF NOT EXISTS eliminado_at TIMESTAMPTZ;
CREATE INDEX IF NOT EXISTS archivos_retencion_idx ON archivos(created_at) WHERE retener AND eliminado_at IS NULL;

-- Logos ya cargados: no son comprobantes.
UPDATE archivos a SET retener=false
 WHERE a.nombre LIKE 'logo-sucursal.%'
    OR EXISTS (SELECT 1 FROM sucursales s WHERE s.logo_url = '/api/data/archivos/' || a.id);

-- Comprobante de cada compra (factura / recibo).
ALTER TABLE compras ADD COLUMN IF NOT EXISTS archivo_url TEXT NOT NULL DEFAULT '';
COMMIT;
