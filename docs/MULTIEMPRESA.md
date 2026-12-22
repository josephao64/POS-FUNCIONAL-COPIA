# Pertenencia empresarial y separación progresiva

## Decisiones confirmadas

- Todas las sucursales actuales pertenecen a una sola empresa.
- La bodega actual es común entre las sucursales de esa misma empresa.
- Las empresas independientes deben disponer de catálogos independientes de productos, recetas y proveedores.
- No se autoriza compartir inventario de bodega entre empresas independientes.
- La base PostgreSQL seguirá siendo compartida.

## Primera etapa implementada

La migración `078_identidad_empresa_actual.sql` crea `empresas` y asigna el identificador técnico `empresa-principal` a usuarios, sucursales, productos, grupos de presentaciones, categorías, recetas, proveedores y preferencias del Dashboard. `EMPRESA PRINCIPAL` es una etiqueta inicial y no una razón social ni una configuración fiscal.

Se conservan los IDs existentes, las etiquetas históricas `sucursales.empresa`, los documentos y las relaciones con ventas, compras, recetas e inventario. Las marcas Que Taco y Los Esquite no se convierten en empresas diferentes. Las nuevas altas reciben la misma pertenencia mediante valores predeterminados compatibles con SQL y EF Core.

Las claves foráneas impiden referencias a empresas inexistentes. El inicio de sesión y la validación de la sesión consultan la pertenencia empresarial en el servidor. La cookie incorpora `empresa_id` y renueva las sesiones anteriores que carecían de esa información. Esto no amplía los permisos por sucursal ni convierte `superadmin` en un administrador de plataforma.

**Esta etapa no habilita multiempresa operativo ni certifica aislamiento entre dos empresas.** Una restricción temporal en `empresas` impide registrar una segunda empresa mientras subsistan consultas globales. Es una barrera de despliegue y deberá retirarse únicamente con la siguiente etapa verificada.

## Componentes pendientes para habilitar varias empresas

1. Alcance empresarial obligatorio en cada operación y repositorio, incluidos SQL directo, reportes, exportaciones, archivos adjuntos y tareas en segundo plano. El alcance debe resolverse desde la sesión validada y no desde un ID enviado por el navegador.
2. Propiedad empresarial de los registros operativos y configuraciones, relaciones compuestas que rechacen cruces entre empresas y reglas de unicidad por empresa donde corresponda. Mantener la integridad de los históricos y la precisión decimal.
3. Bodega e inventario por empresa, con pedidos, traslados, lotes, mínimos y crédito interno vinculados exclusivamente a sucursales y catálogos de esa empresa.
4. Consultas y escritura de catálogos, recetas y costos con el mismo alcance. Evitar que una asignación de receta, proveedor o presentación enlace datos de otra empresa.
5. Separación de preferencias, cachés, borradores, tickets, colas y ventas POS pendientes locales. Revalidar empresa, usuario, sucursal y productos al sincronizar.
6. Definir antes de introducirlos los permisos de administración entre empresas y el mecanismo de incorporación de una empresa. El rol actual no implica autorización entre empresas.
7. Pruebas con dos empresas, roles y sucursales diferentes. Manipular IDs, rutas, formularios y solicitudes concurrentes, y verificar rechazo sin efectos parciales. Incluir POS, recetas, producción, caja, bodega, reportes y procesos de tickets.

No debe retirarse la restricción temporal con solo agregar filtros visuales, un claim o filtros de EF Core. Las consultas SQL y todos los procesos de escritura deben estar cubiertos.

## Verificación de esta etapa

En PostgreSQL temporal aplicar `schema.sql`, migraciones hasta `077`, datos de prueba existentes y después `078` dos veces para verificar backfill e idempotencia. Ejecutar `ControlOperativo.Checks --empresa-fixture` con `QA_TEST_CONNECTION` apuntando únicamente a una base local terminada en `_empresa_test`.

La prueba verifica pertenencia de las tablas cubiertas, nuevas altas, autenticación, claims, rechazo de otra empresa y rechazo de referencias inexistentes. Ejecuta sus altas dentro de una transacción que revierte al terminar. Las pruebas POS existentes siguen siendo necesarias para verificar regresiones de las tablas extendidas.

El ejecutor reproducible `PRUEBAS QA/empresa-migracion.ps1` prepara ese entorno desechable y comprueba las huellas de todas las tablas previas antes y después de migrar. También ejecuta los checks generales y el fixture POS. El workflow `deploy-rest.yml` incorpora la prueba de pertenencia empresarial y reaplica `078` sobre una copia del fixture efímero antes del despliegue.
