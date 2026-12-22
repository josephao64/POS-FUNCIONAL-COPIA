# Registro de mermas

## Alcance aprobado

En **Inventario → Producción → Registrar merma** se dan de baja productos dañados, vencidos o echados a perder que ya forman parte de las existencias. Bodega Central dispone de **Mermas** en su navegación. El formulario usa el catálogo actual y la unidad base del producto, sin conversiones entre unidades ni modificación de recetas.

La confirmación del usuario del 16 de diciembre de 2026 aprobó:

- Superadmin registra y consulta en las ubicaciones autorizadas por su contexto de trabajo; Encargado y Producción únicamente en su sucursal. El rol Bodega Central (`inventario`) solo opera en Bodega Central. Administración, Caja, Cocina y Abastecimiento no reciben este permiso.
- Rechazar cantidades superiores a la existencia disponible, mostrando el saldo. No hay autorización para generar inventario negativo.
- Cantidades positivas con hasta tres decimales para peso y volumen. Unidad, Caja, Paquete y Docena requieren enteros. Las unidades no reconocidas como medidas de peso o volumen requieren enteros; no se infieren conversiones para etiquetas libres.

Los permisos personalizados `mermas:ver` y `mermas:crear` pueden retirar acceso, dentro de los límites del rol. Registrar exige permiso de creación y consultar el historial exige visualización. La autorización de ubicación y cantidad también se valida en persistencia.

## Existencias y lotes

El registro indica producto, cantidad, unidad base y motivo obligatorio de hasta 300 caracteres. Si existen lotes, el operador elige el afectado; puede dar de baja lotes vencidos. También puede elegir saldo sin lote cuando esté disponible. No se aplica una selección automática FEFO para decidir qué producto se dañó. Si los lotes superan el saldo agregado, se exige revisar la conciliación antes de registrar.

En una sola transacción serializable se descuenta el saldo del producto y del lote elegido, se inserta el registro permanente `inventario_mermas`, un movimiento de salida en el Kardex de la ubicación y un evento de bitácora. No se crean ventas, cobros ni movimientos de caja. El Kardex conserva el tipo existente `Ajuste` y lo identifica mediante `MERMA:<id>`, motivo y lote.

El historial conserva fecha, ubicación, producto, unidad, cantidad, motivo, lote, usuario y saldos anterior/posterior como datos del momento del registro. No ofrece edición ni eliminación. Su paginación permite consultar los registros históricos.

La clave de operación impide descuentos duplicados, incluidos reenvíos simultáneos. Se compara el contenido y el responsable de cada solicitud para rechazar la reutilización de una clave con datos diferentes. Los conflictos de concurrencia se reintentan sin permitir existencias negativas.

La merma informativa capturada en el cierre de una producción se conserva con su comportamiento actual. No debe registrarse de nuevo aquí materia prima que ya fue consumida en ese cierre. Este formulario da de baja existencias disponibles.

## Despliegue y validación

Aplicar `backend/db/migrations/088_registro_mermas.sql` antes de ejecutar la nueva versión. La migración es aditiva e idempotente. Compose local utiliza el ejecutor de migraciones existente.

Comandos desde la raíz:

```powershell
dotnet build backend-dotnet/ControlOperativo.sln -c Release
dotnet run --project backend-dotnet/ControlOperativo.Checks -c Release --no-build
$env:QA_TEST_CONNECTION = 'Host=127.0.0.1;Port=5432;Database=qa_mermas_test;Username=postgres;Password=...'
dotnet run --project backend-dotnet/ControlOperativo.Checks -c Release --no-build -- --mermas
node --check backend-dotnet/ControlOperativo.Web/wwwroot/inventario-mermas.js
```

La prueba PostgreSQL requiere una base local vacía cuyo nombre termine en `_mermas_test`; instala el esquema y las migraciones, y verifica cantidades decimales, permisos, lotes vencidos, idempotencia, conflictos entre salidas, Kardex e inexistencia de ventas/caja.
