# Tomas físicas y diferencias de inventario

Referencia de comportamiento: `SISTEMI-GT/sistemi-restaurante-pos-pro`, commit `fbb2e000b0f048050a70f8cacdfc5ff51fc890ea`, servicio `PhysicalInventoryCountService`.

Acceso: Productos → Tomas físicas y diferencias. Administradores cuentan su sucursal; superadministradores seleccionan una sucursal concreta. Crear una toma incluye los productos activos de todas las categorías o de la categoría seleccionada. No se permite que un producto participe en dos tomas abiertas de la misma sucursal.

1. Iniciar un producto captura la existencia y versión PostgreSQL `xmin` de la fila, o referencia cero sin fila de existencia. Cada inicio tiene una revisión para rechazar formularios obsoletos. En la pantalla de detalle, las cantidades y comentarios se capturan en línea dentro de las celdas de la tabla (con navegación por teclado y pegado por filas), iniciando automáticamente la referencia de cada producto al editar su fila y guardando cada celda sin recargar la página.
2. Guardar admite cantidades físicas no negativas de hasta tres decimales, incluidos cero y fracciones de insumos. Vacío no significa cero. Si la existencia se modificó durante el conteo se exige recontar, incluso cuando el saldo vuelve al mismo número.
3. Diferencia = contado − referencia. Negativa: faltante; positiva: sobrante; cero: correcto. Guardar no modifica las existencias operativas.
4. Finalizar exige todos los productos contados, bloquea la toma y las existencias, suma cada diferencia al saldo actual y registra ajustes en el kardex y auditoría dentro de una transacción. Conserva movimientos posteriores al conteo. Si el saldo resultante es negativo o excede su precisión, no se aplica ningún ajuste. Reenviar una finalización no vuelve a aplicar diferencias.
5. La toma finalizada conserva nombre y unidad del producto, referencia, cantidad contada, diferencia, usuario, fechas, saldo antes y saldo después. No se edita ni elimina desde esta funcionalidad.

## Instalación y preservación

La migración `055_tomas_inventario.sql` crea dos tablas e índices. No reemplaza datos ni inicializa existencias; no altera compras, ventas o ajustes históricos. Antes de desplegar, verificar copia de seguridad y recuperación de la base real. Aplicar con el mecanismo de migraciones del repositorio, antes del código que consulta esas tablas. No ejecutar semillas de prueba en producción.

Reversión del código: conservar las tablas y tomas guardadas. No borrar datos ni restaurar una copia antigua encima de operaciones nuevas. Un ajuste ya finalizado exige un nuevo movimiento explícito y autorizado, no borrado del kardex.

Validación: build de `ControlOperativo.Web`; checks de conteo con `dotnet run --project backend-dotnet/ControlOperativo.Checks -- --conteo-inventario`. La integración usa exclusivamente `QA_TEST_CONNECTION` con nombre de base terminado en `_conteo_test`, creada para pruebas. No usar una base operativa.
