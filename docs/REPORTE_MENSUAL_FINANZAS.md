# Reporte mensual de Finanzas

## Alcance aprobado

RF-POS-014 incorpora un módulo de consulta en `/finanzas/reporte-mensual`, inmediatamente después de Reportes operativos. Se mantienen las pantallas financieras existentes. El usuario confirmó que no existe un prototipo previo. La interfaz utiliza la paleta clara institucional definida en `theme.css` y nueve secciones. Las secciones se consultan en un modal y comparten los filtros.

El usuario confirmó estas reglas durante la implementación.

- El resultado mensual simplificado es ventas netas menos compras registradas y gastos registrados del mes. No equivale a utilidad neta contable.
- Las compras con `ProveedorId` pertenecen a Compras a proveedores. Las compras sin ese vínculo pertenecen a Compras generales. El nombre libre de un proveedor no crea una pertenencia al catálogo.
- El saldo pendiente de las compras se calcula al último día del mes seleccionado, utilizando las fechas de los pagos disponibles.

## Fuentes y alcance de seguridad

La pertenencia empresarial procede de `empresa_id` de la sesión validada. Los filtros del navegador no pueden elegir otra empresa. Las sucursales se contrastan con esa empresa y con el alcance del usuario antes de consultar operaciones. La bodega central no se suma como restaurante. La instalación actual tiene una sola empresa y no se habilita multiempresa operativo con este módulo.

Se incorporan permisos específicos `reporte-mensual:ver` y `reporte-mensual:exportar`. Las cuentas con permisos personalizados necesitan habilitarlos de forma individual. Los roles base de Administración, Encargado y Superadministrador conservan su alcance financiero. Caja y Cocina no reciben acceso al reporte. El consolidado sigue la política existente, disponible para Superadministrador dentro de su empresa.

Las ventas proceden de `pos_ventas`, conservan su identificador, cajero, apertura y modalidad, y se desglosan por `forma_pago`. No se obtienen del efectivo de los depósitos ni de los totales declarados en los cierres. Las fechas de las ventas se interpretan en America/Guatemala, zona operativa actualmente utilizada por SISTEMI. Las fechas documentales de compras, gastos y pagos conservan su fecha registrada.

El estado de ventas y documentos se interpreta al cierre del mes consultado. Una anulación efectuada después de ese corte no modifica retrospectivamente el importe ni el estado mostrado para el mes anterior. Los gastos de turno se atribuyen al día de su registro en Guatemala, aunque la apertura de caja haya ocurrido el día previo.

Las compras proceden de `compras` y sus artículos. Las cuentas por pagar permiten identificar los abonos sin contar una factura por segunda vez. Los pagos reflejados simultáneamente en pagos administrativos y pagos a proveedores se relacionan por su identificador de origen. Los gastos del turno, los gastos administrativos y las proyecciones históricas de cierre deben consolidarse sin sumar dos veces el mismo hecho económico.

## Criterios de presentación

Ventas, Efectivo, Tarjetas y PedidosYa son vistas del mismo universo de ventas. El resumen y los archivos exportados se calculan en backend con valores decimales. Los filtros adicionales se conservan al cambiar de sección. La paginación afecta solamente a la presentación, mientras que Excel y PDF incluyen el conjunto filtrado completo.

Los filtros de método, modalidad, cajero y estado afectan a ventas y sus indicadores. El filtro de proveedor afecta a compras y abonos de proveedores; el de categoría afecta a gastos. La búsqueda de texto se aplica a los registros de cada sección. Si se consulta un rango parcial de fechas, el comparativo utiliza esos mismos días del mes anterior, ajustados a la duración de ese mes.

Los montos se muestran con Q y dos decimales. Los valores no disponibles se identifican como tales y no se sustituyen por ceros. Las tablas conservan referencias comerciales y el detalle de artículos, sin exponer GUID en columnas administrativas.

## Datos que requieren respaldo histórico

El modelo actual guarda un único método de pago por venta. No existe un desglose de pagos mixtos que este módulo pueda reconstruir. Tampoco se identificó un registro de conciliación de liquidaciones de la plataforma PedidosYa. Las comisiones disponibles proceden de los importes registrados en los cierres y se identifican con esa fuente y fecha, sin aplicar porcentajes actuales a ventas históricas.

Algunas anulaciones de liquidaciones eliminan sus pagos derivados. Cuando la información de auditoría conservada no permite reconstruir un saldo histórico con certeza, el reporte debe identificar el saldo como no disponible. El reporte no crea pagos ni modifica históricos para completar esos datos.

## Verificación

Compilar la solución y ejecutar los checks generales. Las pruebas del reporte deben cubrir cruces de empresa/sucursal, límites de mes en Guatemala, anulaciones, cortes de pagos parciales, exclusión de duplicados, exportación completa y por sección y documentos vacíos. La prueba de PostgreSQL se ejecuta únicamente sobre una base temporal terminada en `_test`.

Revisar el modal y sus tablas en tablet horizontal y vertical. Abrir y cerrar detalles debe mantener los filtros y la posición de consulta. Verificar los archivos Excel y PDF con registros extensos y caracteres especiales.
