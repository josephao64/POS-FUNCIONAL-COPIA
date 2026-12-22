# Pedidos a bodega desde el POS

## Preparar el pedido y atender una venta

1. Con la caja abierta, pulsa **Pedidos a Bodega** junto a **Comandas** y **Mesas**. En pantallas pequeñas busca **Bodega** o abre **☰ → Pedidos a bodega**.
2. Comprueba la sucursal en el encabezado. El destino es Bodega central. En **Mi pedido**, usa **Buscar y Agregar Producto** o **Sugerir stock bajo** si hay sugerencias.
3. Introduce las cantidades y la observación. El aviso **Borrador guardado en este dispositivo** confirma el guardado local de cada cambio. Puedes dejar cantidades incompletas mientras preparas el pedido.
4. Si llega un cliente, pulsa **Volver a ventas**. El carrito de venta se mantiene separado del pedido a bodega. Cobra normalmente y vuelve a pulsar **Bodega** para continuar donde estabas.
5. Revisa las cantidades y pulsa **Confirmar y Guardar Pedido** para enviarlo a Bodega central. Solo la confirmación del servidor registra el pedido. Pausar el trabajo no envía pedidos, no crea ventas ni descuenta existencias.

## Consultar y modificar

- **Pedidos enviados** permite buscar por folio o nota, filtrar por estado, ver e imprimir el detalle y repetir un pedido.
- **Editar** está disponible para pedidos que todavía admiten cambios. Bodega central aplica las mismas validaciones del módulo administrativo.
- **Mi pedido** recupera el borrador de creación. Si estabas editando o repitiendo una orden y recargaste la página, vuelve a elegir la misma acción en el mismo folio para recuperar sus cambios.

## Acceso y recuperación

El módulo usa la sucursal de la caja abierta para usuarios de POS y superadministradores. Las cuentas con permisos personalizados requieren los permisos correspondientes en **Pedidos a bodega desde POS**. El módulo no habilita aprobar pedidos ni despachar inventario desde caja.

Los borradores se separan por usuario, sucursal, operación y pedido de origen. Permanecen en el almacenamiento local del mismo navegador y dirección del sistema. No se sincronizan entre equipos. Si aparece una advertencia de almacenamiento, mantén abierta la pestaña y el formulario. Al cambiar de dispositivo, de puerto o de perfil del navegador, el borrador no se traslada.

Para enviar se requiere conexión. Si se pierde la respuesta, consulta **Pedidos enviados** antes de reintentar. La creación conserva el identificador del borrador para reconocer un reintento del mismo pedido. Una respuesta satisfactoria retira el borrador correspondiente.

## Consultar pedidos y recibir mercadería

Dentro de **POS → Pedidos a bodega** hay cuatro pestañas.

| Pestaña | Uso |
| --- | --- |
| Mi pedido | Preparar la solicitud con guardado automático en este navegador. |
| Pedidos enviados | Buscar por folio o nota y filtrar por estado. Abre **Ver / imprimir orden** para consultar productos, cantidades y traslados vinculados. |
| Por recibir | Revisar los envíos de Bodega central destinados a la sucursal de la caja que tienen cantidades pendientes. |
| Historial de recepciones | Consultar las entregas registradas, ordenadas por última recepción. **Ver constancia** muestra las cantidades, responsables y diferencias de cada entrega. |

El estado de la solicitud y la entrega física se consultan por separado. Una solicitud aprobada aparecerá en **Por recibir** cuando bodega despache la mercadería.

1. En **Por recibir**, localiza el folio y pulsa **Verificar y recibir**. Comprueba que el pedido y la sucursal coincidan.
2. Cuenta la mercadería e introduce las cantidades físicas. Registra las diferencias, su motivo y, si corresponde, una foto o PDF.
3. Si falta una segunda entrega, deja desmarcada la opción **Cerrar traslado con diferencia**. Confirma la recepción una sola vez. Solo las unidades aceptadas ingresan al inventario de la sucursal.
4. Si queda saldo por entregar, consulta la primera constancia en **Historial de recepciones**. Para completar la entrega, vuelve a **Por recibir**, abre el traslado y selecciona **Registrar entrega adicional**.

Las cuentas con permisos personalizados necesitan **Ver** para consultar y **Autorizar** en **Pedidos a bodega desde POS** para confirmar recepciones. El guardado automático corresponde a la solicitud de pedido. La recepción requiere confirmación explícita y conexión al servidor.
