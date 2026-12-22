CREATE TABLE IF NOT EXISTS cierre_gastos (
    id text PRIMARY KEY,
    cierre_id text NOT NULL REFERENCES cierres(id) ON DELETE CASCADE,
    sucursal_id text NOT NULL,
    fecha date NOT NULL,
    tipo text NOT NULL DEFAULT '',
    beneficiario text NOT NULL DEFAULT '',
    descripcion text NOT NULL DEFAULT '',
    monto numeric(14,2) NOT NULL DEFAULT 0,
    forma_pago text NOT NULL DEFAULT '',
    calidad text NOT NULL DEFAULT 'Completo',
    created_at timestamptz NOT NULL DEFAULT now()
);

CREATE INDEX IF NOT EXISTS ix_cierre_gastos_sucursal_fecha
    ON cierre_gastos (sucursal_id, fecha DESC);
CREATE INDEX IF NOT EXISTS ix_cierre_gastos_cierre
    ON cierre_gastos (cierre_id);

-- Normaliza el JSON histórico una sola vez. Los importes o conceptos dudosos
-- quedan marcados para que el resumen no los presente como datos confirmados.
INSERT INTO cierre_gastos
    (id, cierre_id, sucursal_id, fecha, tipo, beneficiario, descripcion, monto, forma_pago, calidad, created_at)
SELECT
    'legacy-' || c.id || '-' || item.ordinality::text,
    c.id,
    c.sucursal_id,
    c.fecha,
    COALESCE(item.value->>'tipo', ''),
    COALESCE(item.value->>'beneficiario', ''),
    COALESCE(item.value->>'descripcion', ''),
    CASE WHEN COALESCE(item.value->>'cantidad', '') ~ '^-?[0-9]+([.][0-9]+)?$'
         THEN (item.value->>'cantidad')::numeric(14,2) ELSE 0 END,
    COALESCE(item.value->>'formaPago', ''),
    CASE WHEN NULLIF(BTRIM(item.value->>'tipo'), '') IS NOT NULL
               AND CASE WHEN COALESCE(item.value->>'cantidad', '') ~ '^[0-9]+([.][0-9]+)?$'
                        THEN (item.value->>'cantidad')::numeric > 0 ELSE false END
         THEN 'Migrado' ELSE 'Incompleto' END,
    c.created_at
FROM cierres c
CROSS JOIN LATERAL jsonb_array_elements(
    CASE WHEN jsonb_typeof(c.gastos) = 'array' THEN c.gastos ELSE '[]'::jsonb END
) WITH ORDINALITY AS item(value, ordinality)
ON CONFLICT (id) DO NOTHING;

CREATE INDEX IF NOT EXISTS ix_compras_sucursal_fecha ON compras (sucursal_id, fecha DESC);
CREATE INDEX IF NOT EXISTS ix_pagos_administrativos_sucursal_fecha ON pagos_administrativos (sucursal_id, fecha DESC);
CREATE INDEX IF NOT EXISTS ix_turno_gastos_apertura ON turno_gastos (apertura_id, created_at DESC);

-- Persist normalized sales figures so the result report can aggregate closures
-- in PostgreSQL instead of loading every JSON document into application memory.
ALTER TABLE cierres ADD COLUMN IF NOT EXISTS ventas_efectivo numeric(14,2) NOT NULL DEFAULT 0;
ALTER TABLE cierres ADD COLUMN IF NOT EXISTS ventas_tarjeta numeric(14,2) NOT NULL DEFAULT 0;
ALTER TABLE cierres ADD COLUMN IF NOT EXISTS ventas_pedidosya numeric(14,2) NOT NULL DEFAULT 0;
ALTER TABLE cierres ADD COLUMN IF NOT EXISTS total_fel numeric(14,2) NOT NULL DEFAULT 0;
ALTER TABLE cierres ADD COLUMN IF NOT EXISTS comision_tarjeta_monto numeric(14,2) NOT NULL DEFAULT 0;
ALTER TABLE cierres ADD COLUMN IF NOT EXISTS comision_pedidosya_monto numeric(14,2) NOT NULL DEFAULT 0;
ALTER TABLE cierres ADD COLUMN IF NOT EXISTS ventas_confirmadas boolean NOT NULL DEFAULT false;
ALTER TABLE cierres ADD COLUMN IF NOT EXISTS fel_reportado boolean NOT NULL DEFAULT false;

WITH source AS (
    SELECT c.id, c.sucursal_id, c.apertura_id,
           c.comision_tarjeta_pct_aplicada, c.comision_pedidosya_pct_aplicada,
           s.comision_tarjeta AS branch_card_pct, s.comision_pedidosya AS branch_delivery_pct,
           COALESCE(a.efectivo_inicial, 0) AS opening_cash,
           CASE WHEN jsonb_typeof(c.cierre) = 'array' THEN COALESCE(c.cierre->0, '{}'::jsonb) ELSE c.cierre END AS system_data,
           CASE WHEN jsonb_typeof(c.arqueo) = 'array' THEN COALESCE(c.arqueo->0, '{}'::jsonb) ELSE c.arqueo END AS reported_data,
           COALESCE(c.totales, '{}'::jsonb) AS totals_data
    FROM cierres c
    LEFT JOIN sucursales s ON s.id = c.sucursal_id
    LEFT JOIN aperturas a ON a.id = c.apertura_id
), raw_values AS (
    SELECT *,
        system_data->>'efectivo' AS sys_cash_text, system_data->>'tarjeta' AS sys_card_text,
        system_data->>'pedidosYa' AS sys_delivery_text,
        reported_data->>'tarjeta' AS reported_card_text, reported_data->>'pedidosYa' AS reported_delivery_text,
        reported_data->>'efectivoManual' AS manual_cash_text, reported_data->>'totalFel' AS fel_text,
        totals_data->>'ventasEfectivoReportadas' AS reported_cash_text,
        totals_data->>'efectivoContado' AS counted_cash_text, totals_data->>'salidasEfectivo' AS cash_out_text,
        totals_data->>'comisionTarjetaPct' AS card_pct_text, totals_data->>'comisionPedidosYaPct' AS delivery_pct_text
    FROM source
), parsed AS (
    SELECT *,
        CASE WHEN sys_cash_text ~ '^-?[0-9]+([.][0-9]+)?$' THEN sys_cash_text::numeric END AS sys_cash,
        CASE WHEN sys_card_text ~ '^-?[0-9]+([.][0-9]+)?$' THEN sys_card_text::numeric END AS sys_card,
        CASE WHEN sys_delivery_text ~ '^-?[0-9]+([.][0-9]+)?$' THEN sys_delivery_text::numeric END AS sys_delivery,
        CASE WHEN reported_card_text ~ '^-?[0-9]+([.][0-9]+)?$' THEN reported_card_text::numeric END AS reported_card,
        CASE WHEN reported_delivery_text ~ '^-?[0-9]+([.][0-9]+)?$' THEN reported_delivery_text::numeric END AS reported_delivery,
        CASE WHEN reported_cash_text ~ '^-?[0-9]+([.][0-9]+)?$' THEN reported_cash_text::numeric END AS reported_cash,
        CASE WHEN counted_cash_text ~ '^-?[0-9]+([.][0-9]+)?$' THEN counted_cash_text::numeric END AS counted_cash,
        CASE WHEN manual_cash_text ~ '^-?[0-9]+([.][0-9]+)?$' THEN manual_cash_text::numeric END AS manual_cash,
        CASE WHEN cash_out_text ~ '^-?[0-9]+([.][0-9]+)?$' THEN cash_out_text::numeric ELSE 0 END AS cash_out,
        CASE WHEN fel_text ~ '^-?[0-9]+([.][0-9]+)?$' THEN fel_text::numeric ELSE 0 END AS fel,
        CASE WHEN card_pct_text ~ '^-?[0-9]+([.][0-9]+)?$' THEN card_pct_text::numeric END AS totals_card_pct,
        CASE WHEN delivery_pct_text ~ '^-?[0-9]+([.][0-9]+)?$' THEN delivery_pct_text::numeric END AS totals_delivery_pct
    FROM raw_values
), calculated AS (
    SELECT id,
        COALESCE(sys_cash, reported_cash, COALESCE(counted_cash, manual_cash, 0) - opening_cash + cash_out, 0) AS cash,
        CASE WHEN sys_cash IS NOT NULL THEN COALESCE(sys_card, 0) ELSE COALESCE(reported_card, 0) END AS card,
        CASE WHEN sys_cash IS NOT NULL THEN COALESCE(sys_delivery, 0) ELSE COALESCE(reported_delivery, 0) END AS delivery,
        fel,
        COALESCE(comision_tarjeta_pct_aplicada, totals_card_pct, branch_card_pct, 0) AS card_pct,
        COALESCE(comision_pedidosya_pct_aplicada, totals_delivery_pct, branch_delivery_pct, 0) AS delivery_pct,
        sys_cash IS NOT NULL AS confirmed,
        COALESCE(fel_text ~ '^-?[0-9]+([.][0-9]+)?$', false) AS has_fel
    FROM parsed
)
UPDATE cierres c SET
    ventas_efectivo = ROUND(calc.cash, 2),
    ventas_tarjeta = ROUND(calc.card, 2),
    ventas_pedidosya = ROUND(calc.delivery, 2),
    total_fel = ROUND(calc.fel, 2),
    comision_tarjeta_monto = ROUND(calc.card * calc.card_pct / 100, 2),
    comision_pedidosya_monto = ROUND(calc.delivery * calc.delivery_pct / 100, 2),
    ventas_confirmadas = calc.confirmed,
    fel_reportado = calc.has_fel
FROM calculated calc WHERE calc.id = c.id;

CREATE INDEX IF NOT EXISTS ix_cierres_sucursal_fecha ON cierres (sucursal_id, fecha DESC);
