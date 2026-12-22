# Permisos por usuario y sucursales

## Comportamiento implementado

- Los permisos se guardan en la cuenta, en `permisos_json` y `permisos_personalizados`. Las sucursales autorizadas se guardan aparte en `sucursales_acceso_json`.
- La migración `backend/db/migrations/081_permisos_y_sucursales_usuario.sql` conserva como sucursal autorizada la sucursal primaria que ya tenía cada usuario.
- La pantalla `/usuarios/{uid}/permisos` permite al superadministrador revisar la matriz de una cuenta, limitar módulos y acciones, asignar sucursales y restaurar los permisos base del rol.
- El cambio afecta únicamente la cuenta elegida. Cambiar de rol reinicia la personalización para evitar transportar permisos de un rol a otro.
- La autorización se valida en las solicitudes MVC en el servidor. Un enlace o formulario que utiliza `asp-action` se oculta cuando la acción correspondiente no está permitida. Las operaciones de crear compras y gastos también exigen permiso de creación al abrir el formulario.
- Las cuentas sin configuración personalizada conservan las autorizaciones existentes. La matriz base se obtiene de las políticas `[Authorize]` actuales, agrupadas por módulo y tipo de operación.
- Las cuentas `superadmin` conservan acceso completo y no admiten restricciones individuales. Los roles de caja y cocina que estaban ausentes de rutas administrativas ahora se admiten donde corresponde a la funcionalidad existente.
- El middleware aplica el contexto de sucursal activa. Una compra, gasto u otra operación con sucursal distinta a la seleccionada es rechazada con un mensaje que pide cambiar primero la sucursal de trabajo. El acceso a “Todas las sucursales” se conserva exclusivamente para superadmin.
- Los cambios de permisos, sucursales y restauración quedan registrados en la auditoría de usuarios.

## Límite de asignación

La matriz individual solo puede retirar permisos que el rol ya posee. No se habilitan acciones por encima de la política del rol, ya que la solicitud anterior no confirmó si una personalización debía poder ampliar privilegios. Para conceder una acción adicional se debe actualizar de manera explícita el rol o la política base y revisar sus controles del backend.

La matriz identifica la operación por la política de autorización, el nombre de la acción y el segmento de ruta. Debido a que las reglas de negocio y arquitectura mencionadas en `AGENTS.md` no estaban presentes en `docs` al implementar este cambio, se recomienda validar la clasificación de acciones de cada módulo antes de administrar permisos en producción. Los endpoints continúan protegidos por la autorización de rol existente y por la comprobación de permisos personalizados.

## Validación

- `dotnet build ControlOperativo.sln --no-restore`
- `dotnet run --project ControlOperativo.Checks --no-build`
- La migración debe aplicarse antes de desplegar la nueva versión.

La aplicación en contenedor se construye mediante Compose, que aplica las migraciones pendientes desde `backend/db/migrations`.

## Roles operativos aprobados

| Rol visible | Identificador | Alcance |
|---|---|---|
| Superadministrador | `superadmin` | Acceso completo al sistema y administración de permisos. |
| Administración | `admin` | Operaciones administrativas existentes, dentro de sus sucursales autorizadas. |
| Cajero | `viewer` | POS, cobros y operaciones de su caja. |
| Encargado de sucursal | `encargado` | Cuadres, compras, gastos, abastecimiento, cuentas por pagar, ventas y reportes de su sucursal, personal de caja/cocina y producción de insumos. |
| Bodega Central | `inventario` | Operación de Bodega Central, ingresos, compras, traslados y cuentas vinculadas. |
| Producción | `produccion` | Consultar, planificar y completar preparación de insumos en su sucursal. |

Encargado y Producción operan en su sucursal primaria. El backend rechaza asignarles sucursales adicionales en la matriz individual. Producción y Encargado usan el flujo operativo de producción. La edición del catálogo maestro de recetas requiere Administración o Superadministrador. El POS continúa reservado a Cajero y Superadministrador. Los roles existentes de Cocina y Abastecimiento de sucursal mantienen su funcionamiento. Las cuentas actuales conservan su rol hasta que el superadministrador cambie la asignación.

Aplicar `085_roles_encargado_produccion.sql` antes de crear cuentas con los roles nuevos.

## Mermas de inventario

Superadmin, Encargado y Producción pueden registrar mermas en su alcance autorizado. Bodega Central solo puede hacerlo sobre el inventario central. Administración y Caja no reciben este acceso. Los permisos personalizados `mermas:ver` y `mermas:crear` permiten restringir consulta y registro, respectivamente. Estas bajas exigen existencia suficiente y no generan movimientos de caja. Ver [Registro de mermas](INVENTARIO_MERMAS.md).

## Autorizaciones PIN en POS

- El PIN identifica una cuenta activa con rol Administración, Encargado o Superadministrador. La validación también comprueba el bloqueo de inicio y el bloqueo propio de autorizaciones POS, además del alcance de sucursal.
- Cada operación protegida transmite al repositorio un permiso fijo establecido por el servidor. Cancelar artículos o cuentas requiere `mesas:eliminar`; transferir una cuenta o editar precios requiere `mesas:editar`; registrar una entrada de caja requiere `caja:crear`. El cliente no puede elegir ni cambiar este alcance.
- A una cuenta con permisos personalizados se le exige la clave exacta de la operación. Las cuentas sin matriz personalizada mantienen el acceso base de su rol. Superadministrador conserva acceso completo.
- Los rechazos distinguen credencial inválida, cuenta deshabilitada o bloqueada, sucursal sin acceso y permiso insuficiente. La operación protegida permanece dentro de su transacción y no se confirma si falla la autorización.
- El PIN continúa guardándose únicamente como hash. Los eventos de mesa guardan al cajero, al autorizador, motivo, acción y marca temporal, nunca el PIN.
- El formulario PIN de mesa usa la altura disponible de `VisualViewport` y mantiene el desplazamiento dentro del formulario durante la apertura del teclado Android. Al cerrarse el teclado, la distribución normal se recupera.
