# RF-POS-008 — Método de recepción de comandas

La configuración se administra en **Administración → Cocina, áreas e impresoras**. Un usuario administrador configura una sucursal concreta y puede seleccionar un método general o definir una excepción por área. La configuración de una sucursal no modifica las demás. Los campos de área vacíos heredan el método, origen y destino general.

## Métodos

- **Pantalla digital** muestra las comandas en el módulo de preparación y permite tomarlas y entregarlas. No genera impresión automática ni muestra una acción manual de impresión en las tarjetas.
- **Impresora de comandas** envía automáticamente al confirmar el cobro o el envío de mesa, según el flujo que originó la comanda. No requiere mantener abierta la pantalla de preparación. Su origen de impresión debe ser el POS.
- **Pantalla e impresora** mantiene la gestión en pantalla y agrega impresión automática en el origen configurado. No muestra una acción redundante de impresión manual en las tarjetas.

El destino de impresión continúa resolviéndose con la precedencia configurada para producto, área y sucursal. La configuración actual aplica a envíos nuevos, mientras que los registros históricos conservan su destino. La impresión automática no crea ventas ni comandas adicionales.

## Validación QA

1. Guardar cada método general desde Administración y volver a abrir la configuración para verificar persistencia.
2. Definir métodos distintos en Cocina y Barra, confirmar que la pantalla solo muestre las áreas configuradas para pantalla.
3. Confirmar que pantalla digital no imprima y que impresora de comandas imprima al confirmar el envío desde POS.
4. Confirmar que pantalla e impresora muestre la comanda y realice una sola impresión automática.
5. Confirmar que impresora de comandas no requiera abrir Cocina y que no haya botón de impresión manual en las tarjetas.
6. Cambiar una sucursal y verificar que las otras mantengan su método.
