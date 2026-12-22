-- 009: comisiones de Tarjeta y PedidosYa por sucursal + snapshot histórico por cierre.
-- Incremental: no borra datos ni modifica los totales guardados de los cierres.
BEGIN;

-- Configuración vigente: por sucursal (cada una puede tener condiciones distintas).
ALTER TABLE sucursales ADD COLUMN IF NOT EXISTS comision_tarjeta NUMERIC(5,2) NOT NULL DEFAULT 0 CHECK (comision_tarjeta BETWEEN 0 AND 100);
ALTER TABLE sucursales ADD COLUMN IF NOT EXISTS comision_pedidosya NUMERIC(5,2) NOT NULL DEFAULT 0 CHECK (comision_pedidosya BETWEEN 0 AND 100);
-- Punto de partida: el porcentaje global que ya estaba configurado.
UPDATE sucursales SET
  comision_tarjeta = COALESCE((SELECT (valor #>> '{}')::numeric FROM configuracion WHERE clave = 'comision_tarjeta'), 0),
  comision_pedidosya = COALESCE((SELECT (valor #>> '{}')::numeric FROM configuracion WHERE clave = 'comision_pedidosya'), 0)
WHERE comision_tarjeta = 0 AND comision_pedidosya = 0;

-- Valor histórico aplicado: solo existe cuando el cierre quedó liquidado por completo.
-- Mientras sea NULL, el cierre usa la comisión vigente de su sucursal.
ALTER TABLE cierres ADD COLUMN IF NOT EXISTS comision_tarjeta_pct_aplicada NUMERIC(5,2);
ALTER TABLE cierres ADD COLUMN IF NOT EXISTS comision_pedidosya_pct_aplicada NUMERIC(5,2);
ALTER TABLE cierres ADD COLUMN IF NOT EXISTS comision_aplicada_at TIMESTAMPTZ;

-- Cierres ya liquidados por completo: se congelan con la comisión vigente de su sucursal.
UPDATE cierres c SET comision_tarjeta_pct_aplicada = s.comision_tarjeta, comision_pedidosya_pct_aplicada = s.comision_pedidosya, comision_aplicada_at = now()
  FROM sucursales s, v_cierres_liquidacion v
 WHERE s.id = c.sucursal_id AND v.cierre_id = c.id AND v.estado_liquidacion = 'Liquidado' AND c.comision_tarjeta_pct_aplicada IS NULL;
COMMIT;
