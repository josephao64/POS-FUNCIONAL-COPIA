-- Bodega Central · Decisiones 06 y 03.
-- 06: estado de pedido «PendienteConciliacion»: todo lo aprobado fue despachado, pero hay mercadería en tránsito
--     o diferencias de recepción sin resolver. El pedido pasa a AtendidoTotal solo al conciliar, o por cierre manual con motivo.
-- 03: compras con empaque de contenido variable. compra_items.cantidad guarda el contenido real total (unidad de control),
--     cantidad_presentacion el número de empaques y factor_conversion el contenido nominal de referencia.
-- Requiere 063_bodega_central_integral.sql (aplicar después de 106). Aplicación manual por entorno ANTES de activar el código.
BEGIN;

-- 06. Estado del pedido (la restricción de 063 es anónima: se localiza por definición).
DO $$
DECLARE r record;
BEGIN
    FOR r IN SELECT conname FROM pg_constraint
             WHERE conrelid = 'inventario_pedidos'::regclass AND contype = 'c'
               AND pg_get_constraintdef(oid) ILIKE '%estado%AtendidoParcial%'
    LOOP
        EXECUTE format('ALTER TABLE inventario_pedidos DROP CONSTRAINT %I', r.conname);
    END LOOP;
END $$;
ALTER TABLE inventario_pedidos ADD CONSTRAINT inventario_pedidos_estado_check
    CHECK (estado IN ('Solicitado','EnRevision','Aprobado','Preparando','AtendidoParcial','PendienteConciliacion',
                      'AtendidoTotal','Rechazado','Cancelado'));

-- 03. Detalle del contenido real por línea de compra (vacío si solo se registró el total).
ALTER TABLE compra_items ADD COLUMN IF NOT EXISTS contenido_variable BOOLEAN NOT NULL DEFAULT false;
ALTER TABLE compra_items ADD COLUMN IF NOT EXISTS contenido_real_detalle TEXT NOT NULL DEFAULT '';
ALTER TABLE compra_items DROP CONSTRAINT IF EXISTS compra_items_contenido_real_detalle_len_chk;
ALTER TABLE compra_items ADD CONSTRAINT compra_items_contenido_real_detalle_len_chk
    CHECK (char_length(contenido_real_detalle) <= 4000);

-- 03. Empaques y contenido real de cada recepción física (recepciones pendientes y parciales).
ALTER TABLE inventario_compra_recepcion_items ADD COLUMN IF NOT EXISTS empaques_recibidos NUMERIC(14,3);
ALTER TABLE inventario_compra_recepcion_items ADD COLUMN IF NOT EXISTS contenido_real_detalle TEXT NOT NULL DEFAULT '';
ALTER TABLE inventario_compra_recepcion_items DROP CONSTRAINT IF EXISTS inventario_compra_recepcion_items_empaques_chk;
ALTER TABLE inventario_compra_recepcion_items ADD CONSTRAINT inventario_compra_recepcion_items_empaques_chk
    CHECK (empaques_recibidos IS NULL OR empaques_recibidos > 0);

COMMIT;
