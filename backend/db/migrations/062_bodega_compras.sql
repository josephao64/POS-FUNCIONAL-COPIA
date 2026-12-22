BEGIN;

INSERT INTO sucursales (id, nombre, empresa, ubicacion, kpi_depositos, reserva_apertura, comision_tarjeta, comision_pedidosya, modalidad_caja, activo, extras)
VALUES ('BODEGA-CENTRAL', 'Bodega central', 'SISTEMI', 'Ubicación interna de inventario', 0, 0, 0, 0, 'turnos', false, jsonb_build_object('tipo', 'bodega'))
ON CONFLICT (id) DO UPDATE
SET nombre = EXCLUDED.nombre,
    activo = false,
    extras = COALESCE(sucursales.extras, jsonb_build_object()) || jsonb_build_object('tipo', 'bodega');

ALTER TABLE inventario_bodega_movimientos
  DROP CONSTRAINT IF EXISTS inventario_bodega_movimientos_tipo_check;
ALTER TABLE inventario_bodega_movimientos
  ADD CONSTRAINT inventario_bodega_movimientos_tipo_check
  CHECK (tipo IN ('EntradaDirecta','Compra','Ajuste','TrasladoSalida','TrasladoEntrada'));

COMMIT;
