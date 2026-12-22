-- 081_folio_incremental_pedidos.sql
-- Secuencia incremental para folios de pedidos de sucursal a Bodega Central (PED-0001, PED-0002, ...).
-- Aditiva e idempotente: preserva 100% de los pedidos y folios históricos existentes.
BEGIN;

CREATE SEQUENCE IF NOT EXISTS inventario_pedidos_folio_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;

DO $$
DECLARE
    max_num BIGINT;
    total_rows BIGINT;
    cur_val BIGINT;
    cur_called BOOLEAN;
    seed_val BIGINT;
BEGIN
    SELECT COALESCE(MAX((substring(folio FROM '^PED-([0-9]+)$'))::BIGINT), 0), COUNT(*)
      INTO max_num, total_rows
      FROM inventario_pedidos;

    SELECT last_value, is_called
      INTO cur_val, cur_called
      FROM inventario_pedidos_folio_seq;

    seed_val := GREATEST(max_num, total_rows, CASE WHEN cur_called THEN cur_val ELSE 0 END);
    IF seed_val > 0 THEN
        PERFORM setval('inventario_pedidos_folio_seq', seed_val, true);
    END IF;
END $$;

COMMIT;
