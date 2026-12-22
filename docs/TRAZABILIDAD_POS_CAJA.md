# Trazabilidad de POS, caja y autorizaciones

## Identidad y alcance de operaciones

- Cada venta se crea dentro de una transacción con `pos_ventas.created_by` igual al usuario autenticado y `apertura_id` igual a su turno abierto. La sucursal también se toma de esa apertura, no del cuerpo de la solicitud.
- La venta conserva sus datos originales cuando se autoriza una excepción. `autorizado_por` identifica al autorizador y `autorizacion_motivo` conserva el motivo sin reemplazar `created_by`.
- Compras, pagos a proveedores, gastos de turno y entradas de caja se vinculan a una apertura. Los endpoints de turno verifican que pertenezca al usuario que registra el movimiento. La apertura conserva usuario, sucursal, turno y hora de inicio.
- El cierre solo se puede registrar por el dueño de la apertura. Se crea desde el `apertura_id` y consolida ventas, compras, pagos, gastos y entradas consultando ese mismo identificador. Su `usuario_uid` permanece ligado al usuario que abrió el turno.
- Las revisiones administrativas guardan su propio actor y evento de auditoría. No sustituyen el dueño de la caja ni el usuario que creó la venta.

## Arqueos y cajas físicas

- La migración 092 completa al menos tres cajas físicas activas para la sucursal activa QUE TACO 1, si existe. Conserva las cajas y los turnos existentes. Una caja con turno abierto sigue sin estar disponible para otra apertura.

- Cada apertura conserva el conteo de billetes y monedas en `aperturas.arqueo_apertura`, además del monto inicial. El servidor valida que se incluyan todas las denominaciones activas y que la suma coincida exactamente con el monto declarado.
- El arqueo de cierre conserva su desglose en los totales del cierre. Solo acepta las denominaciones que estaban activas al abrir el turno, por lo que una actualización global posterior no cambia turnos abiertos.
- El superadministrador administra un catálogo global de denominaciones y registra terminales/cajas físicas asignadas a una sucursal. Una caja no puede tener dos turnos abiertos al mismo tiempo.
- La configuración inicial crea una caja llamada «Caja principal» para cada sucursal existente que todavía no tenga cajas, evitando interrumpir la apertura al instalar la migración. El superadministrador puede registrar terminales adicionales.
- La entrega a otro cajero se compone de dos operaciones trazables. El cajero saliente cierra su turno con conteo y el receptor abre un nuevo turno en esa misma caja, realiza su propio conteo y confirma que recibe el efectivo. `relevo_desde_apertura_id` vincula ambas aperturas sin transferir ventas ni cambiar la identidad de sus responsables.
- Las denominaciones soportadas se configuran globalmente. Q0.01 está excluida de la lista aprobada para este flujo.

## Cancelaciones y autorizaciones

- La anulación de una venta conserva el usuario creador y registra aparte usuario, nombre, motivo y fecha de anulación. Cada partida también guarda quién la anuló, cuándo y su destino de inventario.
- La cancelación de artículos o cuentas de mesa guarda por separado al cajero solicitante y al autorizador. Los eventos incluyen motivo, operación y fecha.
- El PIN o la contraseña se validan en backend contra una cuenta activa y desbloqueada, con sucursal permitida y el permiso específico del servidor para la acción. Los permisos personalizados se verifican en su lista individual. El cliente no puede seleccionar el permiso requerido.
- Un rechazo de autorización interrumpe la transacción y no confirma cancelación, ajuste ni movimiento de inventario.
- Los valores PIN no se almacenan en auditoría ni se devuelven en respuestas. Solo se conserva el hash de credencial.

## Criterios de regresión

1. Registrar una venta y comprobar `created_by`, `apertura_id` y sucursal de la apertura activa.
2. Autorizar una cancelación de mesa y comprobar que actor y autorizador sean distintos cuando la realiza un cajero, con motivo y hora registrados.
3. Rechazar credencial incorrecta, cuenta inactiva, cuenta bloqueada, sucursal no asignada y permiso específico ausente, comprobando que el registro permanezca sin cambios.
4. Registrar movimientos desde dos aperturas y comprobar que cada uno solo forme parte del cierre de su apertura.
5. Revisar/corregir un cierre como administrador y comprobar que el dueño original, sus ventas y la apertura no cambien de identidad.
6. Intentar anular de nuevo una venta ya anulada y comprobar que no se dupliquen movimientos de inventario.
7. Abrir un turno con conteos por denominación y verificar que un total manipulado o una denominación desactivada sea rechazado por el servidor.
8. Cerrar con un conteo exacto, uno con sobrante y uno con faltante. Comprobar que ventas por tarjeta/transferencia/PedidosYa no cambien el efectivo esperado.
9. Intentar abrir una caja física ya ocupada y verificar que la apertura sea rechazada.
10. Entregar caja. Comprobar que el saliente cierre su turno y que el receptor registre una nueva apertura en la misma terminal, conservando por separado usuario, conteo y movimientos.

Las comprobaciones automatizadas disponibles se ejecutan con `dotnet run --project ControlOperativo.Checks`. Las comprobaciones que crean operaciones reales requieren una base temporal indicada por `QA_TEST_CONNECTION` y nunca deben apuntarse a la base de producción.
