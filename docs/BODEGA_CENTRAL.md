# Bodega Central

## Activación

Respaldar la base y probar la migración 094_bodega_central_catalogo_empaques.sql en una copia con las migraciones previas. Revisar la selección inicial de productos con actividad de bodega y comparar los saldos con el kardex antes de habilitar la versión. Conservar los registros históricos aunque se retire un producto del catálogo operativo.

## Operación

1. En Bodega Central, abrir Productos. Buscar el producto en el maestro antes de crearlo. Habilitarlo para bodega y revisar su unidad base, categoría y mínimo. Para un producto compartido conservar la unidad del maestro. El menú, las recetas, la producción y la caja se administran en restaurante.
2. Agregar las presentaciones. El factor es la cantidad de unidades base en un empaque. Un paquete de 100 bolsas y un fardo de 50 paquetes llevan factores 100 y 5000. Para empaques variables registrar la cantidad real en la unidad base.
3. En Cuentas por pagar → Compras → Ingresar factura / recibo, elegir presentación y escribir cantidad y precio por presentación. Verificar el equivalente antes de guardar. Si queda pendiente de recepción, confirmar la recepción al llegar la mercadería.
4. En inventario revisar mínimos y lotes. Usar la toma física para el conteo. Para daños, vencimientos, devoluciones u otras salidas elegir el motivo específico e indicar una cantidad positiva y la justificación. Revisar el saldo resultante en movimientos.
5. Preparar el pedido y despachar a la sucursal. En destino registrar solo lo recibido. Si faltan unidades, dejar la diferencia pendiente hasta recibirla o documentar su resolución. Evitar registrar una compra o venta por el traslado.
6. Consultar kardex y auditoría para contrastar fecha, usuario, cantidades y documento con el origen y destino.

## Validación de referencia

[Ejemplos del documento de reestructuración](INVENTARIO_REFERENCIA_BODEGA.csv). Son datos de prueba, no saldos para importar. Falta cotejar el inventario original mencionado en el documento.

Con 135 paquetes de 100 bolsas hay 13 500 bolsas. Al despachar 15 paquetes quedan 12 000 bolsas en bodega. Si la sucursal recibe 14 paquetes, se acreditan 1400 bolsas y quedan 100 pendientes. Repetir la misma confirmación no debe acreditar de nuevo la recepción.

Se mantienen las políticas existentes de costeo, permisos, vencimientos y existencias negativas. Validar cambios de política por separado.

En el selector del catálogo maestro, los nombres largos de producto se muestran en varias líneas para facilitar la lectura en pantallas pequeñas y grandes.
