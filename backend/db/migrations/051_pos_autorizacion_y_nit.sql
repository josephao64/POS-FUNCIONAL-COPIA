-- Las autorizaciones fallidas del POS se cuentan aparte del inicio de sesión normal del administrador.
ALTER TABLE usuarios ADD COLUMN IF NOT EXISTS pos_auth_failed_attempts INT NOT NULL DEFAULT 0;
ALTER TABLE usuarios ADD COLUMN IF NOT EXISTS pos_auth_locked_until TIMESTAMPTZ;

-- Búsqueda del nombre por NIT dentro de una sucursal. La expresión es la que genera EF Core
-- para v.Nit.Trim().ToUpper(): upper(btrim(nit, E' \t\n\r')).
CREATE INDEX IF NOT EXISTS pos_ventas_sucursal_nit_idx
  ON pos_ventas (sucursal_id, (upper(btrim(nit, E' \t\n\r'))), created_at DESC);
