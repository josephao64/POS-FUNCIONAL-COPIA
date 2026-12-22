# Migración gradual a .NET 10

La implementación actual React/Node se mantiene operativa mientras se extraen módulos al nuevo monolito modular. No se reutiliza la base de producción con un esquema paralelo ni se corta el sistema existente durante el arranque.

## Capas

- **Domain**: entidades e invariantes, sin dependencias de infraestructura.
- **Application**: contratos y casos de uso.
- **Infrastructure**: EF Core/Npgsql, Identity y adaptadores.
- **Web**: ASP.NET Core MVC, Razor, endpoints HTTP y JavaScript por funcionalidad.

## Requisitos locales

Instalar .NET SDK 10.0.301. La versión queda fijada en `global.json` con `rollForward: latestFeature`. Configurar `ConnectionStrings:Postgres` mediante User Secrets o variables de entorno; no guardar claves reales en `appsettings*.json`.

```powershell
cd backend-dotnet
 dotnet restore ControlOperativo.sln
 dotnet run --project ControlOperativo.Web
```

## Docker local

Desde la raíz del repositorio, configura `DB_PASSWORD` en `.env` y ejecuta:

```powershell
docker compose -f compose.local.yml up -d --build
```

Compose levanta PostgreSQL, aplica las migraciones pendientes desde
`backend/db/migrations` y ejecuta la aplicación MVC de .NET 10. La aplicación
queda en `http://localhost:5001` por defecto; se puede cambiar con `APP_PORT`.
El volumen `postgres_data` se conserva entre actualizaciones. La imagen de la
aplicación no incluye el runtime anterior de Node ni el frontend React.

Para consultar los logs o detener los contenedores:

```powershell
docker compose -f compose.local.yml logs -f api
docker compose -f compose.local.yml down
```

## Avance actual

### Complementos del catálogo POS

Un superadmin puede abrir la receta asignada al producto en **Recetas y subrecetas**
y marcar los productos directos que se elegirán en caja. Los productos directos
también pueden agregarse como ingredientes fijos sin perder su tipo de catálogo.
Guarda la receta base sin incluir el snack elegible entre sus ingredientes fijos.
También se pueden vincular opciones desde el editor del producto. Con opciones vinculadas, cada
línea del POS MVC exige una selección. Por cada unidad vendida se consume una
unidad del complemento en la sucursal del turno, además del consumo habitual
del producto principal. Si se consume al vender, la receta debe estar activa y
tener existencias para consumirse completa. El precio sigue siendo el del principal. Diferentes
selecciones se conservan en líneas separadas; ventas y tickets muestran el
nombre guardado aunque después cambie la configuración del catálogo.

La migración aditiva `057_complementos_pos.sql` debe aplicarse antes de usar
esta versión con cualquiera de los dos servidores. El POS Node anterior
rechaza un pedido nuevo con un producto que requiere complemento y dirige al
POS MVC. Se mantiene la ruta heredada de anulación de Node y se reutilizan sus
consumos guardados para devolver principal y complemento. La pantalla MVC
de ventas sigue siendo de consulta e impresión.

- Login por cookie contra la tabla `usuarios`; conserva compatibilidad con bcrypt legado y migra hashes correctos al formato Identity V3 al autenticarse.
- Alta inicial de `superadmin` protegida por el secret `SUPERADMIN_BOOTSTRAP_TOKEN` (mínimo 32 bytes). El formulario solo aparece sin superadmins; la creación se bloquea transaccionalmente si dos solicitudes llegan a la vez.
- Cambio obligatorio de contraseña, bloqueo temporal tras cinco intentos y refresco del rol/sucursal de la cuenta.
- Gestión de sucursales para admin y superadmin con alcance por rol; el superadmin puede crear, mientras admin gestiona únicamente su sucursal. Incluye configuración de servicios, comisiones, caja y logos.
- Administración de usuarios: superadmin gestiona todos los roles; admin solo cajeros de su sucursal. Incluye alta, edición, deshabilitación, restablecimiento de contraseña, desbloqueo y auditoría `usuario_auditoria`.
- Las contraseñas nuevas se guardan con ASP.NET Identity V3 PBKDF2 (210 000 iteraciones). Los hashes bcrypt existentes se verifican y se actualizan al nuevo formato después de un acceso correcto; hashes inválidos fallan de forma segura. Los formularios admiten de 10 a 256 caracteres. No se devuelve ni registra el hash.
- Catálogo global de proveedores con datos comerciales, términos de crédito, activación y saldos calculados desde `v_cuentas_por_pagar` por sucursal. Las altas y modificaciones escriben en la bitácora actual mediante EF Core.
- Detalle de proveedor con documentos, vencimientos, resumen de compras/pagos, historial y registro de abonos en efectivo o banco con comprobante; el pago bancario y su movimiento quedan en una sola transacción.
- Catálogo de productos asociado a proveedores y categorías; incluye vistas por tipo (directos, preparados e insumos), filtros de configuración, solicitudes pendientes, existencias por sucursal y kardex de los últimos 250 movimientos. El editor adapta los campos al tipo y permite configurar recetas para preparados; los ajustes impiden existencias negativas y quedan auditados en la misma operación EF Core.
- Cuentas por pagar: alta de facturas de crédito, vencimiento calculado según días del proveedor o editado manualmente, abonos parciales en efectivo y saldos derivados con la vista PostgreSQL actual; audita cada cambio con EF Core.
- Compras: registro contado o crédito con renglones de productos, pago o cuenta por pagar vinculada, recepción de existencias y movimientos de kardex; consulta por sucursal y actualización del costo unitario, todo en una transacción EF Core.
- Gastos administrativos: listado por fechas y sucursal, alta con tipos/beneficiarios existentes, abono opcional a una factura por pagar y movimiento asociado a caja o banco. La cuenta bancaria valida sucursal y cierre mensual; toda la escritura usa EF Core en una transacción serializable.
- Caja: turnos configurados Día/Noche/Día completo y apertura con fondo inicial por cajero. Varios usuarios pueden abrir cajas en la misma sucursal y turno; cada usuario puede tener una sola apertura activa y no puede duplicar su propio turno de la misma fecha. Ventas, movimientos, fondos y cierres se consultan por apertura; administración puede supervisar todas las cajas autorizadas. Se puede anular únicamente una apertura sin movimientos, conservando auditoría. La migración `043_caja_por_usuario.sql` debe aplicarse antes de iniciar esta versión; si detecta un mismo usuario con varias cajas abiertas, se detiene para que se revisen sin cerrar datos automáticamente.
- Catálogo de compras (administración, bodega y caja). Solo admite insumos y productos de venta directa activos sin receta de producción activa asociada. EF Core aplica el mismo filtro al listar y al guardar.
- Movimientos de turno: registro de salidas en efectivo y gastos con tipo, beneficiario, forma de pago y referencia; historial visible para el cajero dueño de la apertura. También se registran compras de contado o crédito ligadas al turno; contado crea un pago con su forma de pago, crédito crea la cuenta por pagar y ambos actualizan existencias, kardex y costo del producto. Se impiden escrituras en turnos cerrados y se confirma cada cambio con EF Core en transacción serializable.
- Medios de pago del turno (compras, facturas y gastos): Efectivo desde caja, Transferencia bancaria, Crédito y Otro medio (con detalle libre obligatorio). Solo "Efectivo desde caja" reduce el efectivo esperado del cierre; Crédito crea la cuenta por pagar del proveedor (compras con tipo `compra_credito`, gastos con `factura_proveedor`); las compras siempre suman existencias y kardex y los gastos nunca mueven inventario. Cada documento puede llevar la foto de la factura o recibo (cámara del teléfono) subida a `/api/data/archivos`, con la retención de 30 días de los comprobantes. Un gasto a crédito se cuenta una sola vez en el Estado de Resultados (como factura). Migración `055_medios_pago_turno.sql`; reglas en `MedioPagoTurno` y checks en `ControlOperativo.Checks/CajaMediosPagoChecks.cs`.
- Punto de venta: catálogo disponible para la sucursal y búsqueda por nombre/código, carrito con cantidades y precios, cobro con efectivo/tarjeta/transferencia/PedidosYa, cálculo del vuelto y ticket de 80 mm con logo. Incluye alta rápida desde el turno con cantidad física confirmada, inventario inicial y movimiento de kardex; el producto queda disponible para la sucursal de ese turno. Cada venta valida el turno abierto, descuenta inventario o insumos de receta, actualiza kardex y registra incidencias; las excepciones requieren confirmación física y autorización de admin/superadmin. La operación es idempotente y refresca totales/productos tras cobrar para comenzar otra venta sin recargar la página. Persistencia EF Core en transacción serializable.
- Cierre de caja: el cajero confirma la revisión de compras y gastos, declara el fondo que deja y el total FEL; ventas se consolidan directamente desde POS, se calculan comisiones y efectivo liquidable, y pagos, compras, ventas y apertura quedan ligados al cuadre en una transacción EF Core serializable. Admin y superadmin consultan el historial por sucursal y rango de fechas, con auditoría y KPI de depósitos recalculado.
- Supervisión de cierres: filtros por periodo, cajero, turno, estado del cuadre y estado de liquidación; atajos al detalle/liquidación y al reporte analítico de cierres.
- Si hay un conteo físico, el fondo que se deja no puede superar lo contado al cerrar o corregir el cuadre. La revisión administrativa y la corrección rechazan cambios que reduzcan el efectivo a liquidar por debajo del total de liquidaciones registradas.
- Revisión de cuadre: el detalle administrativo presenta compras y renglones, gastos, pagos, ventas, apertura siguiente y eventos. Admin registra las cifras verificadas del POS y sus observaciones, con actualización de diferencias, comisiones, liquidación y bitácora. El cajero solo ve sus cierres; puede solicitar una corrección, admin la autoriza o rechaza y el cajero autorizado actualiza fondo/FEL para volver a cerrar. Cada transición registra evento y auditoría con EF Core.
- Bitácora global (solo superadmin): consulta de los últimos 30 días con filtros de fecha, sucursal/global, usuario, módulo, acción, resultado y texto; incluye paginación y diferencias antes/después. Lee los eventos existentes a través de EF Core sin crear tablas paralelas.
- Bancos (administración): cuentas compartidas con asignación por sucursal, alta/edición y saldos derivados; historial filtrable, movimientos manuales, transferencias entre cuentas, anulación con actor/motivo y conciliación mensual con ajuste transaccional. Toda lectura/escritura se hace con EF Core y aplica el alcance por sucursal.
- Depósitos manuales: consulta por periodo y sucursal, registro con motivo, asociación opcional a cuenta bancaria dentro de la misma transacción EF Core y anulación coordinada con el movimiento. Los depósitos generados por liquidaciones quedan protegidos para revertirse desde el cierre de origen.
- Liquidaciones de cierres: saldo pendiente basado en `v_cierres_liquidacion`, destinos de depósito, entrega, proveedor, otros pagos autorizados y reserva; pagos a facturas actualizan sus saldos, depósitos crean movimiento bancario y todas las anulaciones revierten sus efectos. La interfaz está integrada al detalle del cierre y usa EF Core con transacciones serializables.
- Pagos administrativos: captura por sucursal, propietaria o cuenta bancaria; asociación opcional a factura por pagar, caja abierta o cuenta bancaria; comprobante y consulta de historial por periodo/sucursal. Los cambios de caja, banco, saldo del proveedor y bitácora comparten una transacción EF Core.
- Historial general de pagos: unifica pagos de turno, proveedores, compras de contado, gastos de cierre, liquidaciones y pagos administrativos. Filtros por periodo, sucursal y datos del movimiento; acceso a comprobantes e impresión desde MVC. Lectura y composición con EF Core.
- Estado de Resultados: consolida ventas, compras/facturas, gastos, pagos operativos y comisiones desde cierres, compras, cuentas por pagar, pagos administrativos y movimientos bancarios manuales. Incluye periodos mes/semana/día/rango, sucursal/global, detalle por día y sucursal, categorías e impresión. El control FEL se presenta aparte y no altera el resultado. Consultas con EF Core.
- Recetas y producción: edición de recetas globales con borradores y datos pendientes, consumo por producción o venta, snapshots para órdenes, confirmación de cantidad real, descuento de ingredientes y entrada de producto terminado. El lote completo actualiza existencias y kardex dentro de una transacción EF Core serializable.

## Módulos pendientes de migración

### Reportes bancarios

`/reportes/bancos` y `/reportes/creditos-bancarios` muestran movimientos y solo
créditos respectivamente. Ambos tienen JSON (`/datos`), CSV (`.csv`), impresión,
filtros de periodo, banco, cuenta y anulados; el primero permite filtrar naturaleza.
El periodo inicial es el mes actual de Guatemala. Las cuentas inactivas se incluyen
para conservar consultas históricas.

El saldo es el de la cuenta completa hasta cada movimiento, calculado con una
ventana PostgreSQL ordenada por fecha, creación e id antes de filtrar el reporte.
Incluye historia anterior al periodo y movimientos de otras sucursales en cuentas
compartidas. Solo se muestran filas de la sucursal autorizada y cuentas asociadas a
ella; superadmin tiene alcance global. Anulados aparecen sin saldo y no afectan los
totales. No se suman saldos entre cuentas. El reporte de créditos fuerza entradas
aunque se manipule el parámetro de naturaleza.

La lectura utiliza `Database.SqlQuery` parametrizado de EF Core sobre el esquema
existente. Las pruebas sin conexión verifican preparación/mapeo de la consulta y
parametrización; no prueban su ejecución ni cifras reales en PostgreSQL.

### Reportes de cuentas por pagar y proveedores

- `/reportes/cuentas-por-pagar`: situación actual de todos los documentos,
  incluidos pagados y sin vencimiento; días para vencer desde la vista existente
  `v_cuentas_por_pagar`, que usa la fecha de Guatemala. No utiliza periodo.
- `/reportes/proveedores`: compras y abonos a facturas dentro del periodo, con
  saldo y vencido actuales. Incluye proveedores inactivos y sin movimientos.
  Conserva el cálculo Node: los pagos son los registrados en `pagos` ligados a
  cuentas por pagar, sin volver a sumar registros de pagos administrativos.
- Ambos tienen pantalla MVC, CSV (`.csv`) y JSON (`/datos`). Admin consulta solo
  su sucursal; superadmin puede consultar global. La lectura usa EF Core sobre
  tablas y vistas existentes, sin crear esquemas ni ejecutar migraciones.

### Reporte de pagos y salidas

`/reportes/pagos` reutiliza la composición del historial financiero .NET y agrega
JSON (`/reportes/pagos/datos`) y CSV (`/reportes/pagos.csv`) con filtros de periodo,
sucursal, grupo, tipo, beneficiario, forma de pago, pagado por y referencia. Une
pagos registrados, pagos administrativos y gastos de cierres; omite los gastos de
cierre tipo pago a proveedor para evitar duplicarlos. Mantiene disponible la ruta
anterior `/finanzas/historial-pagos`. Admin queda limitado a su sucursal y
superadmin puede elegir alcance global.

### Reporte de compras y gastos

`/reportes/compras-gastos` permite consultar por día, semana, mes o rango
personalizado; sucursal, tipo de movimiento, proveedor/beneficiario y método de
pago. Agrupa el detalle por día y sucursal, muestra subtotales diarios y un
resumen por cada sucursal con total consolidado cuando el superadmin consulta
globalmente. Incluye compras activas y gastos administrativos/de cierres; omite
compras anuladas y conceptos de pago a proveedor registrados dentro del cierre.
Los abonos a cuentas por pagar se presentan aparte como salidas pagadas, sin
volver a sumarlos como compras o gastos. Las compras a crédito se presentan como
compras, pero no como egreso pagado hasta registrar un abono. La vista permite
imprimir o guardar como PDF y descarga un Excel `.xlsx` con hojas de resumen
general, resumen por sucursal, resumen diario y detalle filtrable, formato de
moneda Q y subtotales de día y sucursal.

### Reporte de cierres y liquidaciones

La ruta MVC existente `/finanzas/liquidaciones/reporte` también está disponible
como `/reportes/liquidaciones`, con JSON en `/datos` y Excel en `.xlsx`. Conserva
los filtros de periodo, sucursal, estado de liquidación y cajero. Exporta ventas
por medio de pago, compras, gastos, cuadre de caja, saldo pendiente y movimientos
registrados de liquidación por cierre. La pantalla y el CSV incluyen un resumen
por sucursal calculado sobre los mismos cierres filtrados. FEL queda como control
aparte y los movimientos anulados no se incluyen, igual que en el reporte Node.

### Agenda y calendario

`/finanzas/agenda` muestra vistas de mes, semana, día y agenda de 30 días. Combina
actividades visibles, vencimientos, cierres pendientes de liquidar y el depósito
pendiente del día. Las tareas usan la tabla existente `tareas`, respetan visibilidad
global/personal/por sucursal, permiten editar, cancelar, completar y reabrir, y
conservan prioridad, repetición y recordatorios de pestaña mientras la agenda está
abierta. También importa de forma idempotente las actividades que queden en el
`localStorage` del calendario React. El resumen administrativo `/finanzas/dashboard`
ya reúne incidencias POS, deuda vencida y próxima, depósito pendiente, niveles de
inventario, liquidaciones y seguimientos; desde la misma pantalla se pueden revisar
y resolver incidencias. El menú `/productos/menu-pos` permite administrar categorías,
visibilidad de productos y su categoría POS por sucursal.

`ControlOperativo.Checks` comprueba filtros y permisos, exportaciones, errores
recuperables y traducción SQL de Npgsql sin abrir una conexión real. El workflow
de .NET ejecuta esos checks y, en un PostgreSQL efímero, aplica el esquema y las
migraciones del repositorio antes de probar escrituras de POS, compras a crédito,
gastos, inventario, kardex, bitácora, cierre de caja y conciliación del Estado de
Resultados. Después consulta el reporte del backend Node sobre esa misma base y
compara ventas, compras, gastos, ingresos, egresos y resultado con .NET. Un fallo
detiene el despliegue de `rest.sistemi.com.gt`.

El fixture también comprueba faltante, sobrante y cuadre exacto. Registra un
depósito y un pago a proveedor, comprueba que los reintentos con el mismo
identificador no los dupliquen, valida una corrección con saldo ya aplicado y
verifica la reversión de caja, banco y proveedor al anular.

El cierre permite liquidar efectivo en **Caja fuerte**. Este destino reduce el
saldo pendiente, queda en el historial y se agrupa en «Otros destinos» del
reporte. El depósito bancario requiere una cuenta activa asociada a la sucursal
del cierre. La migración `067_liquidacion_caja_fuerte.sql` habilita el nuevo destino.

### Colas de ventas y entradas de bodega

El proceso web dentro del contenedor ordena las ventas por sucursal y las
entradas directas de bodega central en otra cola. Cada cola ejecuta una escritura
a la vez, por orden de llegada, y admite hasta 64 solicitudes en espera.
La confirmación se entrega cuando PostgreSQL confirma la transacción. La
impresión y las consultas posteriores al cobro se ejecutan fuera de la cola.

Al llenarse la cola, los clientes JSON reciben HTTP 429 con indicación de
reintento. Los clientes deben conservar el identificador original de la
operación. Las solicitudes en espera se mantienen en memoria durante la vida
del contenedor. Las transacciones y las claves de operación siguen protegiendo
la integridad en PostgreSQL. Si se instalan varias réplicas web, cada una tendrá
su propia cola y será necesario coordinar la admisión entre réplicas.

### PDF de tickets con RabbitMQ

`compose.local.yml` levanta RabbitMQ y su volumen. El broker escucha en la
red de Compose. La configuración se habilita con `TicketsPdf:RabbitHost`,
`TicketsPdf:RabbitUser` y `TicketsPdf:RabbitPassword`. En Compose local se
puede ajustar la contraseña inicial con `RABBITMQ_PASSWORD`.

En las ventas nuevas, PostgreSQL guarda la tarea de PDF junto con la venta.
El consumidor publica el identificador en una cola durable, espera la
confirmación de RabbitMQ y confirma el consumo cuando el PDF está guardado
en PostgreSQL. La tarea sigue disponible para republicación si falla o
desaparece el mensaje. La clave de venta mantiene un PDF por venta.

El cajero puede usar **Descargar PDF** en el ticket. La descarga requiere
acceso a la venta y devuelve HTTP 202 mientras el archivo está pendiente.
El cobro conserva su confirmación e impresión habitual durante una caída
del broker. La función se habilita en el Compose local y es optativa en otros
entornos.

El fixture de escritura está en
`ControlOperativo.Checks/fixtures/pos-fixture.sql`; solo debe aplicarse a una base
temporal vacía. Para correrlo localmente, preparar una base de QA con
`backend/db/schema.sql`, aplicar en orden `backend/db/migrations/*.sql`, ejecutar
el fixture y correr:

```powershell
$env:QA_TEST_CONNECTION = "Host=localhost;Port=5432;Database=control_operativo;Username=control_operativo;Password=..."
dotnet run --project ControlOperativo.Checks -- --pos-fixture
```

La comparación Node/.NET usa la fecha y sucursal del fixture compartido y valida
cifras contables conocidas. No reemplaza todavía la validación integral de todos
los flujos de negocio ni el contraste de cada módulo entre ambas versiones.

### Sucursal de trabajo

El selector de la barra lateral guarda la sucursal de trabajo del superadministrador durante la sesión. Las consultas con filtro de sucursal usan esa selección cuando se abren sin un filtro explícito. Al cambiar la sucursal desde un selector de consulta se actualiza también el contexto de trabajo. Las cuentas asignadas a una sucursal siguen usando el alcance de su cuenta.

«Todas las sucursales» permite consultar información consolidada. Las pantallas que requieren una sucursal concreta muestran una selección antes de abrir su configuración. En los formularios operativos, el servidor rechaza los cambios cuyo destino contradice la sucursal de trabajo. Los catálogos compartidos conservan su alcance general.

### Menú del punto de venta por sucursal

La migración `069_menu_pos_por_sucursal.sql` inicializa cada menú con sus asignaciones existentes y copia las categorías de partida. En **Menú del punto de venta**, la sucursal seleccionada determina sus categorías, clasificación, visibilidad, disponibilidad, orden y precios locales. Cada presentación usa el precio local de su propio producto del catálogo y, si se restablece, vuelve al precio general.

### Áreas de preparación e impresoras de comandas (general, por área y por producto)

La migración aditiva e idempotente `071_areas_preparacion_e_impresoras_comandas.sql` habilita:

- **Configuración general de comandas e impresora predeterminada** por sucursal en `/cocina-configuracion`.
- **Áreas de preparación configurables** (`areas_preparacion` y `area_preparacion_sucursal`): conserva el área predeterminada **Cocina** (`cocina-general`, no desactivable) y permite crear estaciones adicionales desde el panel administrativo (p. ej. **Barra de preparación**, **Parrilla**, **Postres**) con su propia impresora, modo de conexión, método de salida y alerta sonora por sucursal. No se permite desactivar un área con comandas activas sin completar.
- **Impresora individual por producto**: configurable tanto desde `/cocina-configuracion` (por sucursal en `producto_impresora_comanda`) como desde el editor del producto `/productos/{id}/editar` (valor global en `productos.impresora_comanda` / `impresora_comanda_modo`). Al imprimir una comanda, los artículos se agrupan por destino resuelto con la precedencia: **1) impresora individual por producto en sucursal → 2) impresora individual global del producto → 3) impresora del área de preparación en sucursal → 4) impresora general de comandas**. Los fallos de una impresora quedan aislados y nunca revierten la venta ni el envío de mesa.
- **Usuarios por área**: los usuarios con rol `cocina` pueden asignarse a un área específica (`usuarios.area_preparacion_id`) o a *Todas las áreas* desde `/usuarios`. Los usuarios de cocina existentes se vinculan al área predeterminada `Cocina` al migrar; en `/cocina` cada operador únicamente visualiza, imprime y cambia el estado de comandas de su sucursal y área asignada.
- **Segmentación de comandas**: tanto las ventas directas en POS como los envíos de Mesas generan una comanda por cada área involucrada (`comandas_venta_area_uq`, `comandas_envio_mesa_area_uq`) sin alterar ventas, precios, inventario, recetas ni cierres.
- **Verificación aislada**: `dotnet run --project backend-dotnet/ControlOperativo.Checks` (unitarios sin BD) y `dotnet run --project backend-dotnet/ControlOperativo.Checks -- --cocina-areas` sobre una base temporal terminada en `_test`.
- **Despliegue en producción**: respaldar con `pg_dump --no-owner --no-privileges -Fc`, aplicar `071_areas_preparacion_e_impresoras_comandas.sql` antes de desplegar la aplicación y verificar `/health`. Como la migración es aditiva y usa `cocina-general` por defecto, todos los productos y usuarios existentes conservan su operación sin interrupción.

Retirar o pausar un producto en el menú conserva su ficha, receta, inventario e historial. El orden se aplica de menor a mayor con el nombre como desempate. Las categorías del catálogo se administran desde Productos.

### Stock mínimo de productos

El catálogo permite configurar el stock mínimo para productos directos e insumos. Al crear o editar un preparado, el formulario oculta ese campo y el servidor guarda el mínimo en cero. Las alertas de stock mínimo omiten los preparados, incluso si conservan un umbral histórico o uno por ubicación. La disponibilidad se sigue calculando con las reglas vigentes de receta e inventario.

### Reporte de compras por producto

Disponible para admin y superadmin en `GET /reportes/compras-productos` (JSON) y
`GET /reportes/compras-productos.csv` (descarga compatible con Excel).
La pantalla MVC está en `GET /reportes/compras`, accesible desde el menú y Compras.
Inicia con el mes actual de Guatemala; conserva filtros en la URL y permite
restablecerlos, descargar CSV e imprimir/guardar PDF. Los errores no muestran
totales anteriores ni se confunden con un reporte vacío.
Parámetros: `desde` y `hasta` obligatorios (`yyyy-MM-dd`), `sucursalId`, `proveedor`
y `tipo` (`Contado` o `Crédito`). Admin consulta únicamente su sucursal; superadmin
puede consultar `all`. Agrupa nombres sin espacios exteriores ni distinción de
mayúsculas, cuenta compras distintas y calcula promedio ponderado, mínimos y máximos
sin el límite de 100 compras del listado operativo. No modifica datos.

Verificación sin base de datos: `dotnet run --project ControlOperativo.Checks`.
Estas pruebas cubren filtros, permisos, exportación y estados de la vista.
Para probar Razor en navegador sin base de datos, iniciar
`dotnet run --project ControlOperativo.Checks -- --serve-fixtures` y ejecutar en
otra terminal `node ControlOperativo.Checks/browser.cjs`, con Playwright instalado
y Google Chrome disponible. El script también acepta la ruta al módulo Playwright
como primer argumento. El servidor usa datos ficticios, escucha solo en
`127.0.0.1:5088` y no forma parte de la aplicación productiva.
Falta comparar la consulta EF contra el reporte Node en PostgreSQL de prueba.

La presentación de tarjetas del POS se puede verificar con Chrome y Playwright
contra la hoja CSS real del servidor local en `http://localhost:5001`:
`node ControlOperativo.Checks/pos-product-cards-browser.cjs`. La prueba cubre
proporción y encuadre de fotos, nombres largos, alturas, alineación de precio y
controles, y desbordamiento en escritorio y móvil; usa tarjetas de muestra y no
modifica datos.

Auditoría estática del alcance .NET desde la raíz del repositorio:
`python <skill-premium>/scripts/audit_project.py . --config premium-ui.dotnet.json --mode strict`.
El auditor no interpreta Razor: las vistas se verifican con compilación, checks y
el recorrido de navegador. Los hallazgos del frontend React anterior se mantienen
fuera de este alcance de migración.

La migración funcional todavía no está completa. La versión Node/React continúa operativa y conserva funcionalidades que aún no tienen su equivalente completo en .NET:

- Finanzas: depósitos manuales, estados por periodo, instrucciones editables y su confirmación/no realización, liquidaciones, comprobantes con retención de 30 días, reporte analítico de cierres y pagos administrativos están migrados.
- Reportes operativos: compras por producto, compras y gastos, cuentas por pagar, proveedores, movimientos bancarios, créditos/depósitos, pagos/salidas de dinero y cierres/liquidaciones tienen vistas MVC y exportaciones específicas. El reporte de compras y gastos incluye Excel y PDF por impresión; el reporte de cierres incluye XLSX, ventas, faltantes, sobrantes, pendientes y resumen por sucursal.
- Agenda, tareas y calendario: actividades con visibilidad global, personal o por sucursal; estados, prioridades, alertas y seguimiento hasta completar. Integra vencimientos, depósitos pendientes y liquidaciones en MVC y permite importar las tareas locales del calendario anterior. El dashboard financiero y el menú POS ya tienen vistas MVC; falta confirmar las alertas en uso real.
- Menú POS: categorías administrables, productos habilitados para venta y organización por categoría ya están migrados a MVC.
- Sucursales: el módulo MVC incluye alta, edición, activación, servicios de cobro, modalidad de caja, comisiones y logos validados; las opciones de tarjeta y PedidosYa en revisión de cierres siguen la configuración por sucursal. El borrado conserva el bloqueo cuando hay operaciones relacionadas.
- Auditoría de operaciones: el visor ya está migrado. La captura de productos registra altas, modificaciones, categorías POS, configuración del menú y ajustes de inventario junto con cada escritura EF Core; queda revisar las operaciones de los demás módulos y confirmar la retención.

Las pantallas existentes en .NET no sustituyen todavía todos los flujos de la versión anterior. El corte se hará módulo por módulo después de migrar y comparar sus reglas y resultados.

La persistencia de módulos .NET usa EF Core con el proveedor Npgsql sobre las tablas actuales de PostgreSQL. No se ejecutan migraciones automáticas ni se crean tablas Identity paralelas. La app Node sigue siendo la referencia funcional hasta validar el corte de cada módulo.

## Orden propuesto de migración

1. Migrar reportes operativos, historial general de pagos, Estado de Resultados y exportaciones.
2. Migrar agenda/calendario y completar pantallas de gestión de productos todavía ausentes.
3. Completar captura transversal de bitácora y comparar todos los flujos con la app Node antes del corte.

Cada módulo se migra con contratos y persistencia propios, migraciones EF revisadas y comparación de resultados antes de cambiar el tráfico. El servicio Node sigue siendo la fuente de verdad hasta que cada módulo pase su corte explícito.

Las fotografías de productos se guardan en PostgreSQL en `producto_fotos`, por lo que deben incluirse en los respaldos de la base de datos. La migración `044_fotos_productos.sql` debe aplicarse antes de iniciar esta versión. Se aceptan archivos JPG, PNG y WEBP de hasta 5 MB y 20 megapíxeles; el servidor los ajusta a un máximo de 1200 píxeles por lado y los guarda comprimidos en WEBP. Para comprobar el procesamiento: `dotnet run --project ControlOperativo.Checks -- --producto-foto`.

### Movimientos de inventario

`/inventario/movimientos` permite a `admin` (su sucursal) y `superadmin` (sucursal seleccionada o consulta global) registrar entradas y salidas manuales con buscador dinámico por nombre, código/SKU y código de barras, vista previa de existencias actuales y resultantes, confirmación modal, idempotencia por `operacion_id` y consulta filtrable del historial con saldos antes/después y usuario responsable. `/inventario/ajustes` sube a permanece como ruta compatible. La ficha de existencias por producto y la sección Kardex son de consulta; el registro manual solo está disponible desde Movimientos de inventario. Requiere aplicar la migración aditiva `backend/db/migrations/056_ajustes_inventario_historial.sql`. Validación aislada: `dotnet run --project backend-dotnet/ControlOperativo.Checks -- --ajustes-inventario` sobre una base terminada en `_ajustes_test`.

## Preferencias de Dashboard

El Dashboard operativo y el de Bodega comparten un panel responsive para mostrar u ocultar tarjetas, limitar la cantidad visible, cambiar su orden con arrastre o controles de teclado y restaurar valores predeterminados. En Bodega también se puede ampliar el ancho de cada tarjeta. Las preferencias se guardan automáticamente en `dashboard_preferencias`, con llave `(usuario_uid, dashboard)`; la identidad se toma de la sesión autenticada y el backend valida cada tarjeta frente al catálogo del dashboard y los roles autorizados. Requiere la migración `065_dashboard_preferencias.sql`. Las métricas que no existen en el modelo actual no se simulan; por ejemplo, no se presenta una valoración monetaria de inventario sin una regla de costo aprobada.

La migración `078_identidad_empresa_actual.sql` introduce la empresa formal y su pertenencia en usuarios, sucursales, catálogos y preferencias. Todas las sucursales actuales pertenecen a `empresa-principal` y comparten la bodega dentro de esa empresa. El campo de texto histórico `sucursales.empresa` conserva sus etiquetas y no determina la pertenencia. Las sesiones resuelven `empresa_id` desde PostgreSQL.

Esta primera etapa no garantiza todavía aislamiento operativo entre varias empresas. La base bloquea la creación de una segunda empresa hasta completar el alcance empresarial de operaciones, SQL directo, reportes y procesos en segundo plano. Las preferencias mantienen su llave actual y su empresa explícita. Alcance y pendientes en [MULTIEMPRESA.md](../docs/MULTIEMPRESA.md). Aplicar `078` antes de iniciar esta versión. Prueba aislada con `ControlOperativo.Checks --empresa-fixture`, usando una base local terminada en `_empresa_test`.

## Visibilidad de categorías en el POS

Aplicar la migración `072_visibilidad_categorias_pos.sql` antes de desplegar esta versión. Todas las categorías comienzan con la visibilidad que ya tenía el menú. En Productos → Categorías, seleccionar una sucursal y cambiar «Visibilidad en POS». Ocultar una categoría conserva su estado general y las asignaciones de productos. Volver a mostrarla respeta la disponibilidad y las opciones de venta de cada producto.


## Arqueo y efectivo a liquidar

Los cierres nuevos requieren efectivo contado y desglose válido de billetes y monedas. El fondo del siguiente turno debe estar entre cero y el efectivo contado. La diferencia de caja es contado menos esperado. El efectivo a liquidar es contado menos fondo dejado. Faltantes y sobrantes se conservan por separado.

El POST antiguo de cierre redirige al arqueo del POS y no registra cierres. Las revisiones administrativas actualizan las ventas esperadas y su diferencia, conservando el conteo físico. Las correcciones del fondo recalculan el efectivo disponible y se rechazan si dejan menos que lo ya liquidado. Los reportes distinguen efectivo contado de efectivo a liquidar.

Los cierres históricos conservan los valores guardados hasta una revisión o corrección explícita. Cuando un histórico carece de conteo, se mantiene el respaldo de efectivo esperado y se identifica con baseLiquidacion=esperado_historico al revisarlo.

## Mensajes de guía del POS

La configuración «Mostrar mensajes de guía», en Operaciones → Personalizar POS → Más opciones, se guarda en PostgreSQL por sucursal (`sucursales.mostrar_guias_pos`). Aplicar la migración `079_guias_pos_sucursal.sql` antes de desplegar. Comienza activada para todas las sucursales. El superadministrador puede modificarla desde el POS de la sucursal que está atendiendo; el endpoint también permite al administrador configurar únicamente su propia sucursal. Los cajeros reciben la configuración al abrir el POS y no pueden cambiarla.

Oculta los pasos de orientación y el texto para continuar una mesa. Conserva advertencias de inventario, turnos pendientes, errores, estados de pago y entrega y las validaciones de envío y cobro. Las preferencias locales de perfiles y su restablecimiento no sustituyen este valor de sucursal. La prueba PostgreSQL `--pos-fixture` comprueba persistencia y conservación de las preferencias de otras sucursales.

En «Menú del punto de venta» está disponible el mismo control con «Guardar configuración» para administradores y superadministradores. En el POS, la casilla de «Más opciones» guarda el cambio directamente. Los puestos que ya estaban abiertos reciben el nuevo valor al volver a abrir el POS.

## Impresión del comprobante al cobrar en el POS

Cuando el servidor confirma un cobro nuevo, el POS solicita una impresión por venta. Aplica a mesa, para llevar y PedidosYa con cualquier forma de pago. El tipo de comprobante se determina por las reglas de la sucursal. Las cortesías al 100 % conservan su comprobante manual. Una precuenta se identifica como no pagada y se solicita por separado.

Se usa la impresora de venta seleccionada en la terminal Android o, en su ausencia, la configuración de ventas de la sucursal. En modo Navegador se abre el diálogo del sistema. Las comandas de cocina mantienen su propio destino y momento de envío.

Si el servidor reconoce una operación repetida o falla la impresión, comprobar la salida del papel y usar **Reimprimir** si hace falta. No volver a cobrar. La confirmación del envío no garantiza que haya salido papel.
