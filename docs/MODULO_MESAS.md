# Módulo de Mesas Configurables y Cuentas Persistentes

## 1. Resumen y alcance implementado (v1)

El módulo agrega administración de zonas, catálogo de mesas configurables por sucursal, editor visual de plano con borrador/publicación y cuentas persistentes por mesa integradas con el POS, Cocina, Inventario, Impresión 80mm y Cierre de Caja.

- **Sin límite fijo de mesas** por sucursal: soporta creación individual o en lote atómico e idempotente (`prefijo`, `numeroInicial`, `cantidad`, `cerosIzquierda`, vista previa de códigos antes de confirmar).
- **Reducción sin pérdida histórica**: desactivar mesas libres conserva el historial y reserva el código dentro de la sucursal (para reutilizar un código se reactiva la mesa existente).
- **Compatibilidad total**: las ventas directas sin mesa en el POS y los datos históricos existentes (`pos_ventas`, `comandas`, `inventario_movimientos`, `aperturas`, `cierres`, `recetas`) permanecen intactos.
- **Fuera de alcance**: reservas, usuarios meseros, unión de cuentas, traslado entre sucursales y mesas offline.

## 2. Decisiones operativas aprobadas

1. **Preparación antes del pago**: habilitada para mesas. `comandas.venta_id` pasó a ser nullable (conservando el `CHECK (venta_id IS NOT NULL OR cuenta_mesa_id IS NOT NULL)`), permitiendo múltiples envíos sucesivos a cocina antes del cobro sin repetir artículos de envíos previos.
2. **Consumo de inventario y cancelaciones**:
   - El inventario se descuenta **una sola vez al enviar a preparación / confirmar entrega directa**, vinculando `inventario_movimientos` con `cuenta_mesa_item_id` y `envio_mesa_id`.
   - Cuando los lotes concilian con la existencia de la sucursal, el envío consume primero los lotes vigentes más antiguos (FIFO). El detalle de consumo guarda lote, cantidad y costo, y se conserva en la venta al cobrar. Si los saldos no concilian o falta registro de lotes, el consumo queda identificado sin lote asignado, siguiendo el mismo criterio operativo de la venta directa.
   - Al cobrar, los artículos ya consumidos (`inventario_consumido = true`) **no vuelven a descontar inventario**.
   - Si se cancela un artículo **antes de iniciar preparación** (`Pendiente` en cocina o artículo directo sin entregar), el administrador puede autorizar **reversión física de stock** (`Devolucion`) o registrarlo como `Merma`.
   - La reversión repone las cantidades en sus lotes de origen, incluso si el envío los agotó. Las mermas se muestran sobre la salida original en el Kardex, con el motivo de cancelación. La salida, su costo y los lotes permanecen como evidencia de la baja ya aplicada.
   - Si el artículo **ya inició preparación o fue entregado** (`En proceso`, `Listo para entregar`, `Completado` o directo entregado), el backend **impide la devolución automática** y registra `Merma` auditada sin crear ventas ni gastos ficticios.
3. **Liberación de mesa**: la mesa permanece ocupada hasta que todos los productos estén pagados y el personal confirme **`Finalizar atención`**. Si hay entregas pendientes, se solicita confirmación adicional al liberar.
4. **Responsabilidad, transferencia y cierre de turno**:
   - Cada cuenta tiene un único responsable; transferir responsabilidad a otro cajero con turno abierto en la misma sucursal requiere autorización administrativa (`PosRepository.AutorizarExcepcionAsync`) o acción directa de `admin`/`superadmin`.
   - `CajaRepository.CerrarAsync` bloquea el cierre de turno mientras el usuario tenga cuentas activas (`Abierta` o `Pagada` con `mesa_ocupada = true`).
5. **Precio de artículos enviados**: los artículos confirmados conservan su precio aceptado aunque cambie el catálogo; editar el precio posterior requiere autorización administrativa y motivo auditado.
6. **Atención simultánea multi-mesa y botón «Nueva orden»**: desde una cuenta de mesa (con pendientes guardados, artículos enviados o pagada pendiente de entrega), **Nueva orden** sincroniza los cambios pendientes en servidor, desvincula el panel de pedidos, limpia el carrito visual y abre el selector para iniciar una nueva mesa o venta **Para llevar** independiente. Al volver a una mesa ocupada se recupera exclusivamente su cuenta activa junto con exclusiones e información de pago registrado si ya fue cobrada. En una mesa con cuenta abierta, el panel del pedido muestra además **Dejar cuenta abierta**, con el mismo efecto (también en la ventana del pedido en teléfono); los artículos pendientes quedan guardados sin enviarse a cocina y el POS lo advierte.
7. **Imprimir cuenta no pagada**: junto a **Pagar Venta**, el botón **Imprimir** emite un ticket con todos los artículos de la cuenta abierta (enviados y pendientes), subtotal, descuento y total, con la leyenda **NO PAGADO** y sin forma de pago. Usa los mismos canales que el comprobante de venta (impresora de la terminal Android, impresora de red/Windows configurada o diálogo del navegador). No cobra, no cierra la cuenta, no descuenta inventario ni cambia su estado. Está deshabilitado sin cuenta abierta o sin artículos. Endpoint de impresora configurada: `POST /pos/mesas/cuentas/{id}/precuenta/imprimir`.
8. **PIN de administrador para cancelar cuentas**: un administrador crea su PIN numérico (4 a 6 dígitos, sin repetir el mismo número) en el pie del menú lateral o del perfil del POS, **PIN de administrador** (`/cuenta/pin`, pide la contraseña actual; solo se guarda su hash). Al pulsar **Cancelar cuenta** en una cuenta con productos, un cajero debe escribir ese PIN junto con el motivo; sin PIN válido la cuenta no se cancela. Administradores, encargados y superadmin no lo necesitan. El PIN lo acepta cualquier administrador de la sucursal o superadmin con PIN configurado; la cancelación queda en bitácora con quién autorizó. Tras 5 intentos fallidos del cajero se bloquea la autorización 15 minutos. Hasta que un administrador cree su PIN, los cajeros no pueden cancelar cuentas con productos. Migración: `089_pin_administrador.sql`.

## 3. Migración y preservación de datos

- **Migración aditiva e idempotente**: `backend/db/migrations/068_modulo_mesas.sql`.
- **Nuevas tablas**: `zonas_mesas`, `mesas_configuracion`, `mesas`, `mesas_lotes_operaciones`, `distribuciones_mesas`, `cuentas_mesa`, `envios_mesa`, `cuenta_mesa_items`, `cuentas_mesa_operaciones`, `cuentas_mesa_eventos`.
- **Garantías de integridad en PostgreSQL**:
  - `cuentas_mesa_unica_ocupada_uq`: índice único parcial `ON cuentas_mesa (mesa_id) WHERE mesa_ocupada = true` (máximo una cuenta ocupando cada mesa).
  - `cuenta_mesa_pago_items` vincula cada venta con los artículos y cantidades cobrados. `cuentas_mesa.venta_id` identifica el último cobro al completar la cuenta.
  - `mesas_sucursal_codigo_uq`: código único por sucursal incluyendo mesas inactivas.
  - Extensiones opcionales/nullable sobre `pos_ventas`, `pos_venta_items`, `comandas`, `comanda_items` e `inventario_movimientos`.

La migración `112_cobros_por_productos_mesa.sql` permite varios cobros por cuenta y recupera las relaciones de ventas anteriores. Cada cobro registra sus cantidades, método y comprobante en caja. El bloqueo de la cuenta y la clave de operación protegen contra cobros duplicados. El inventario se consume al enviar y los cobros posteriores conservan los envíos existentes.

El descuento autorizado se aplica a las cantidades pendientes existentes al momento de aplicarlo. Los productos agregados después mantienen su precio completo. Los cobros ya registrados conservan sus importes. La anulación de ventas divididas se bloquea hasta contar con un flujo de reversión específico.

## 4. Arquitectura y archivos principales

- **Dominio**: `backend-dotnet/ControlOperativo.Domain/Entities/MesasEntities.cs` (+ campos opcionales en `PosEntities.cs` y `Producto.cs`).
- **Aplicación (reglas puras y contratos)**: `backend-dotnet/ControlOperativo.Application/Abstractions/IMesasRepository.cs` (`ReglasMesas`, `IMesasRepository`, `GestionarMesas`).
- **Infraestructura (persistencia transaccional Serializable + idempotencia + bloqueos ordenados)**:
  - `backend-dotnet/ControlOperativo.Infrastructure/Persistence/MesasRepository.cs`
  - `backend-dotnet/ControlOperativo.Infrastructure/Persistence/ControlOperativoDbContext.cs`
  - `backend-dotnet/ControlOperativo.Infrastructure/Persistence/CajaRepository.cs`
  - `backend-dotnet/ControlOperativo.Infrastructure/Persistence/CocinaConfiguracionRepository.cs`
  - `backend-dotnet/ControlOperativo.Infrastructure/Printing/TicketPrinterService.cs`
- **Web / UI**:
  - Administración (`/mesas`, roles `admin,superadmin`): `MesasController.cs`, `Views/Mesas/Index.cshtml`, `wwwroot/mesas-admin.js`, `wwwroot/mesas.css`.
  - POS (`/pos/mesas/*`, roles `viewer,superadmin`): `PosMesasController.cs`, `Views/Pos/Index.cshtml`, `Views/Shared/_Layout.cshtml`, `wwwroot/pos.js`, `wwwroot/pos-mesas.js`.
  - Cocina (`/cocina`): `CocinaController.cs`, `PosComandasController.cs`, `wwwroot/cocina.js`.
- **Verificaciones automatizadas**: `backend-dotnet/ControlOperativo.Checks/MesasChecks.cs` (`RunUnitAsync` y `--mesas` para PostgreSQL).

## 5. Despliegue seguro y plan de reversión

### Pasos de despliegue a producción (cuando el equipo lo autorice)
1. **Respaldo previo obligatorio** en el servidor de producción:
   ```bash
   pg_dump --no-owner --no-privileges -Fc -f backup_pre_068_$(date +%Y%m%d_%H%M).dump "$DATABASE_URL"
   ```
2. **Verificar migraciones pendientes** (`066_tickets_pdf.sql`, `067_liquidacion_caja_fuerte.sql`, `068_modulo_mesas.sql`) y aplicarlas en orden sobre una copia aislada antes de producción.
3. **Aplicar `068_modulo_mesas.sql` en producción** (`psql -v ON_ERROR_STOP=1 -f backend/db/migrations/068_modulo_mesas.sql`). El módulo inicia **deshabilitado por defecto** (`habilitado = false`) para cada sucursal, por lo que no interrumpe el POS existente.
4. **Desplegar el binario compilado** de `ControlOperativo.Web` y verificar `/health`.
5. **Activación gradual por sucursal**: en `/mesas` crear zonas, crear mesas, publicar el plano y activar la sucursal desde *Configuración e historial*.

### Plan de reversión (sin pérdida de datos)
- **Reversión operativa inmediata (sin DDL)**: deshabilitar el módulo por sucursal en `/mesas` (una vez cerradas/finalizadas las cuentas activas). Las ventas directas y comandas previas siguen operando normalmente.
- **Reversión de aplicación**: restaurar la imagen/binario anterior. Como `068_modulo_mesas.sql` solo agrega tablas/columnas nullable, solo se debe evitar mantener `comandas` abiertas con `venta_id IS NULL` antes de volver a una versión que haga `INNER JOIN pos_ventas`.
- **Reversión total de base de datos** (solo si no hubo operación real posterior): restaurar el `pg_dump` previo al despliegue.
### Entrega directa y salida de comandas

La ficha de cada producto o presentación permite elegir entre entrega directa y preparación en cocina. En una mesa se pueden cobrar los directos pendientes junto con lo que ya se envió. El cobro confirma esos directos y consume su inventario dentro de la misma transacción. Si quedan artículos de preparación pendientes en una cuenta de mesa, el POS solicita enviarlos antes de cobrar. En un pedido para llevar, la preparación se despacha tras confirmar el cobro.

El POS aplica automáticamente el método de salida configurado en Administración > Cocina, áreas e impresoras para la sucursal y el área. Cada comanda guarda su canal y solo contiene productos que requieren preparación. Las comandas de mesa pueden salir antes del cobro. Las comandas para llevar se crean y salen después del cobro confirmado. El cobro de una mesa no vuelve a enviar artículos que ya tienen un envío registrado.

### Flujo operativo de cocina

Las comandas activas se administran en dos columnas: **Pendientes** y **En proceso**. «Tomar orden» registra el paso de Pendiente a En proceso y «Entregar orden» registra el paso de En proceso a **Entregada**. La transición se realiza con una actualización condicional para impedir que dos terminales entreguen la misma comanda. Cada cambio conserva el actor y la fecha en `comanda_eventos`.

Al confirmarse la entrega, la comanda deja de aparecer en las columnas activas y permanece en el historial reciente. Entregar una comanda de mesa no cobra ni libera la mesa por sí solo. Las consultas de cuentas, cancelaciones y disponibilidad de áreas consideran Entregada como estado terminal. El estado histórico `Completado` se sigue reconociendo para no alterar registros anteriores. La migración `095_comandas_estado_entregada.sql` añade el estado permitido sin borrar datos.

## Cancelación de todos los artículos de una comanda

Si se cancelan todos los artículos de una comanda activa, esta pasa a Cancelado aunque ya estuviera lista para entregar. Las comandas completadas conservan su estado. La migración 093 corrige las comandas activas cuyos artículos ya estaban cancelados y registra el cambio en su historial. Una mesa pagada que siga ocupada se libera mediante Finalizar atención según el flujo vigente.

## Pausar un pedido para atender otra venta

1. En **Punto de venta → Para llevar**, agrega los productos y pulsa **Pausar y vender** en el panel de la orden. Se abre un carrito vacío. La pausa no cobra, descuenta inventario ni envía comandas.
2. Cobra la venta rápida. Al cerrar el ticket, se recupera el último pedido pausado, con cantidades, complementos, exclusiones, nota, cliente, NIT y descuento. El importe recibido se introduce de nuevo en cada cobro.
3. Para alternar entre varios pedidos usa **En pausa**. Si el carrito tiene productos, pasa a la lista al elegir otro. **Limpiar** descarta solo la orden actual tras confirmar.
4. Si estás atendiendo una mesa, pulsa **Nueva orden** y selecciona **Para llevar**. Para volver, abre la mesa ocupada. Si abres una mesa ocupada desde un pedido para llevar, confirma **Pausar pedido y abrir Mesa**.

Los borradores para llevar se conservan al recargar la misma pestaña, por usuario y apertura de caja. No se sincronizan con otros dispositivos. Resuelve cualquier cobro pendiente antes de cambiar de pedido y todos los borradores antes de cerrar el turno. No cierres la pestaña si hay pedidos en pausa.

## Pedidos para llevar con cobro previo al envío a preparación

Los pedidos para llevar se seleccionan desde la modalidad correspondiente y continúan directamente al catálogo y panel de venta. La migración `084_pedidos_para_llevar.sql` permite que las cuentas persistentes para llevar tengan `cuentas_mesa.mesa_id` nulo y no ocupen mesas.

- El cajero agrega, modifica o elimina artículos y puede iniciar el cobro sin enviar primero una comanda.
- La venta, el comprobante, el consumo de inventario y las comandas de productos configurados para preparación se registran dentro de la transacción del cobro. Si falla una validación o se cancela el cobro, no se confirma la venta ni se crean comandas.
- Los productos de entrega directa no se incluyen en comandas. Los productos de cocina y barra se enrutan según su configuración de producto, receta, área e impresora.
- Los identificadores de operación hacen idempotente el cobro. Un reintento devuelve la venta existente y no vuelve a descontar inventario ni crea comandas duplicadas.
- Si se pierde la respuesta del cobro o falla la impresión, las comandas persistidas siguen vinculadas a la venta y se pueden reimprimir desde el comprobante sin volver a cobrar ni generar órdenes nuevas.
- La modalidad funciona también en sucursales con el módulo de mesas deshabilitado. Las políticas de ocupación y liberación de mesas aplican únicamente a las cuentas asociadas a una mesa.

El flujo de las cuentas con mesa se mantiene independiente y conserva las acciones operativas vigentes. Cualquier cambio a su secuencia de preparación y cobro requiere confirmación del responsable del negocio.

## Selector compacto de modalidad y mesas en el POS

Una orden nueva permite agregar productos directamente al catálogo. La modalidad se puede elegir desde el panel del pedido o al intentar cobrar o enviar una comanda. Al elegir mesa libre se conservan los productos del borrador. Al elegir para llevar se conserva el pedido actual. El selector de modalidad y el de mesas se reemplazan entre sí.

Las mesas operativas se muestran como tarjetas compactas, ordenadas por el número de su código, con distinción visual y etiqueta accesible para libres, ocupadas y pagadas. Para códigos sin número o números duplicados se conserva el código identificador para evitar ambigüedades. Los filtros y la consulta de historial siguen sujetos a sus permisos actuales.

El plano, sus coordenadas y la preferencia Plano/Lista permanecen disponibles en Administración de mesas. El selector de ventas usa exclusivamente tarjetas y mantiene los identificadores originales de mesa y cuenta.

## Selección simple de modalidad de consumo

Requerimiento aprobado el 15/12/2026. Implementado con tarjetas de mesa.

### Lógica del flujo

Al elegir o cambiar la modalidad, el POS presenta las opciones **Mesa** y **Para llevar**. El catálogo queda disponible desde el inicio de la orden.

- **Mesa** abre la gestión de mesas de la sucursal seleccionada, con plano, lista, zonas, búsqueda y estados disponibles. Al elegir una mesa, se abre o recupera su cuenta y se continúa al panel de venta asociado a esa mesa.
- **Para llevar** cierra la selección y continúa directamente al panel de venta para llevar. No requiere seleccionar mesa ni recorrer el plano.
- El plano y los controles de gestión de mesas se muestran después de elegir **Mesa**.
- En sucursales con mesas deshabilitadas se continúa con el flujo de venta para llevar existente.
- Cambiar de modalidad respeta las cuentas guardadas y los pedidos pendientes. Las confirmaciones existentes para conservar, pausar o trasladar productos se mantienen cuando corresponda. Seleccionar una modalidad por sí solo no cobra, envía comandas ni genera movimientos de inventario.

### Implementación prevista

1. Separar visualmente la selección inicial de modalidad y el selector de mesas en `Views/Pos/Index.cshtml` y sus estilos. La primera pantalla presenta únicamente las dos opciones de consumo.
2. En `wwwroot/pos-mesas.js`, conectar **Mesa** con la apertura del selector de mesas y **Para llevar** con el flujo existente que inicia o cambia al pedido para llevar. Reutilizar la conservación de cuentas, borradores y confirmaciones actuales.
3. Mantener diferenciadas las acciones de elegir modalidad, seleccionar otra cuenta y trasladar la cuenta actual a otra mesa. Cada acción conserva sus validaciones y permisos del servidor.
4. Adaptar ambas pantallas a tablet y SUNMI, con controles táctiles accesibles y cierre o retorno visible. Volver desde la selección de mesa permite elegir otra modalidad sin crear una cuenta adicional.

### Criterios de aceptación

- Al abrir una orden nueva, el usuario puede agregar productos sin seleccionar modalidad. Para cobrar o enviar una comanda debe elegirla.
- Elegir **Mesa** muestra la gestión de mesas de la sucursal y permite recuperar una cuenta ocupada o abrir una mesa libre según las reglas vigentes.
- Elegir **Para llevar** lleva directamente al catálogo y al panel del pedido.
- Volver o cerrar la selección conserva la orden en curso y no genera cuentas ni envíos duplicados.
- Cambiar desde una mesa con productos enviados conserva su cuenta y sus comandas. Los pendientes se gestionan mediante las confirmaciones existentes.
- El cobro para llevar conserva los flujos de entrega directa, preparación y pedidos mixtos ya documentados.
- La revisión funcional incluye escritorio, tablet y SUNMI, sucursales con mesas habilitadas y deshabilitadas, y navegación de ida y vuelta entre modalidades.

## Restricción de historial en la ventana de mesas del POS

- En la ventana de selección y administración de mesas del POS (`/pos`), se eliminó la opción **Historial** para todos los usuarios (incluyendo Cajero y Superadministrador), conservando únicamente las vistas **Plano** y **Lista** para agilizar la atención operativa.
- En el backend, los usuarios con rol **Cajero (`viewer`)** tienen bloqueado el acceso a `GET /pos/mesas/historial` (`403` / `/cuenta/denegado`), a `GET /pos/mesas/cuentas/{cuentaId}` para cuentas pagadas finalizadas o canceladas (`403 ACCESO_RESTRINGIDO`), así como a `/mesas`, `/mesas/api/historial` y `/ventas`.
- Los administradores (`admin`), encargados (`encargado`) y superadministradores (`superadmin`) conservan el acceso completo al historial de cuentas pagadas, canceladas y finalizadas desde el módulo administrativo **Mesas** (`/mesas`, pestaña **Historial**) sin afectar cuentas activas ni registros históricos.
