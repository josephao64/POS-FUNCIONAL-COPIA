-- Cada comprobante queda ligado a la sucursal que lo subió. '*' lo comparte con cualquier rol (logos).
-- NULL (archivos anteriores) solo lo leen administración y superadmin.
ALTER TABLE archivos ADD COLUMN IF NOT EXISTS sucursal_id TEXT;
UPDATE archivos SET sucursal_id = '*'
 WHERE sucursal_id IS NULL AND retener = false AND nombre LIKE 'logo-sucursal.%';
