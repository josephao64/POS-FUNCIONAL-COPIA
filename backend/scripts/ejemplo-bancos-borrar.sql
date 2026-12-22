-- Borra SOLO los datos de ejemplo del módulo Bancos (ids que empiezan con "ejemplo-").
-- docker exec -i que-taco-local-postgres-1 psql -U taqueria -d taqueria < backend/scripts/ejemplo-bancos-borrar.sql
BEGIN;
DELETE FROM cierres_bancarios WHERE cuenta_id LIKE 'ejemplo-%';
DELETE FROM movimientos_bancarios WHERE id LIKE 'ejemplo-%' OR cuenta_id LIKE 'ejemplo-%';
DELETE FROM cuenta_bancaria_sucursales WHERE cuenta_id LIKE 'ejemplo-%';
DELETE FROM cuentas_bancarias WHERE id LIKE 'ejemplo-%';
COMMIT;
