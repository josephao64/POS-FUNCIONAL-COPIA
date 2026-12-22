# Producción de insumos elaborados

- **Fecha de revisión** 8 de diciembre de 2026
- **Versión revisada** `45d4145` · ASP.NET Core MVC, EF Core y PostgreSQL
- **Ambiente** Docker local · comprobación HTTP de solo lectura como superadministrador
- **Dictamen de revisión** Flujo operativo incompleto. Aprobación de QA pendiente.

## Hallazgo principal

La **tortita de hamburguesa** puede configurarse como insumo elaborado en **Productos y venta → Recetas → Recetas de insumos (subrecetas) → Nueva receta de insumo**. Allí se define el rendimiento del lote y se agrega la carne molida en su unidad base. La tortita puede seleccionarse después como subreceta activa en la receta de una hamburguesa.

En la versión MVC, el servidor tiene operaciones para planificar y completar órdenes, pero el menú y la vista de Recetas no ofrecen un listado de órdenes ni formularios para operar Producción. La versión anterior React sí contiene controles de producción. El problema reportado corresponde a una brecha de la interfaz MVC sobre un backend parcialmente implementado.

| Comprobación local | Evidencia |
| --- | --- |
| Abrir Recetas de insumos en Los Esquites | HTTP 200. La respuesta ofrece **Nueva receta de insumo** y carece de enlaces y formularios de producción. |
| Abrir por GET `/productos/recetas/produccion` | HTTP 404. La ruta de consulta y operación de Producción está ausente. |
| Abrir por GET `/productos/recetas/produccion/nueva` | HTTP 405. La operación de creación está definida como POST. |

Se inspeccionó el código de escritura y los checks existentes. Esta revisión no creó compras, órdenes ni movimientos de inventario, y no ejecutó el fixture transaccional.

## Cobertura actual y brechas

| Requisito | Estado observado | Brecha para aceptación |
| --- | --- | --- |
| Elegir insumo, receta y cantidad | Parcial. El POST recibe receta y cantidad y fija la versión, el rendimiento y los ingredientes al planificar. El insumo sale de la receta asignada. | Pantalla de Producción con sucursal de trabajo, insumo, receta activa, cantidad planificada y consulta de órdenes. |
| Descontar materia prima e ingresar insumo elaborado | Implementado en el repositorio a nivel de saldo agregado. Al cerrar, valida existencias, descuenta ingredientes y aumenta el saldo del elaborado dentro de una transacción serializable. | Exponer el cierre en la UI y conciliar cantidades reales. El consumo actual se calcula a partir de las unidades buenas informadas al cerrar. |
| Calcular el costo de producción | Parcial. Recetas muestra un estimado con el costo unitario vigente. El cierre de Producción no valoriza sus movimientos ni guarda un costo real por orden o lote. | Persistir costo por consumo, total y costo por unidad aceptada. Definir la valoración aplicable al consumir el producto elaborado en POS. |
| Registrar mermas | Pendiente. Existe diferencia entre cantidad planeada y producida, pero el cierre carece de cantidad, unidad y motivo de merma. | Distinguir materiales usados, unidades buenas y pérdidas medidas. Evitar duplicar la salida de material que ya se consumió. |
| Generar kardex | Implementado en el repositorio. Registra `ProduccionSalida` y `ProduccionEntrada` con referencia a la orden y actor. También escribe bitácora. | Mostrar la relación entre órdenes, movimientos y lotes. Probar que un cierre fallido o repetido deja inventario y auditoría consistentes. |
| Trazabilidad de lotes y FIFO | Pendiente en Producción. El cierre opera sobre `inventario_existencias`. La recepción de Bodega maneja lotes y sus despachos usan FEFO. La compra normal en sucursal incrementa el saldo agregado. | Registrar lotes también en el flujo que abastece Producción, asociar cada consumo al lote de origen y crear un lote de salida con saldo propio. |
| Usar la tortita en la hamburguesa | Implementado en la configuración de recetas. POS consume directamente los ingredientes de la receta de venta, por lo que una tortita referenciada se descuenta por su propio ID. | Probar compra → producción → venta con existencias y costo. Mantener la trazabilidad del consumo posterior si debe consultarse el lote producido hasta la venta. |

**Riesgo contable.** Si para 20 tortitas se usan 2 kg y solo 18 quedan buenas, con una receta de 2 kg por 20 unidades el cierre actual descuenta 1.800 kg. Los 0.200 kg de diferencia seguirían en inventario aunque la planta haya usado los 2 kg. Esto exige capturar consumo real y merma antes de aprobar el módulo.

**Límite actual de recetas.** Una receta de venta admite subrecetas activas. Una receta de insumo solo admite ingredientes base. Si se requiere usar tortitas en otro insumo elaborado, esa composición debe confirmarse como alcance adicional.

## Diseño propuesto para completar el flujo

1. Agregar **Inventario → Producción** con órdenes por sucursal, fecha y estado. Mostrar **Nueva orden** y **Completar** según permisos y estado. Usar una sucursal activa concreta para escribir. El alcance consolidado queda disponible para consulta cuando el rol lo permita.
2. Al planificar, seleccionar el insumo elaborado y su receta activa. Mostrar unidad, rendimiento, cantidad planeada y requerimientos estimados. Conservar la versión y el detalle de receta que se usó.
3. Al completar, mostrar por ingrediente el consumo sugerido, el consumo real en unidad base, la disponibilidad y la asignación de lotes. Capturar cantidad buena y merma medida con su unidad y motivo. Conservar el saldo disponible cuando se detecte un faltante y permitir corregir la orden.
4. Guardar en una transacción EF Core el consumo por lote, la salida de materia prima, la entrada del lote elaborado, el costo, la merma, el estado de la orden y la bitácora. Los reintentos deben mantener una sola orden por operación y una sola aplicación de inventario.
5. Vincular desde el kardex la orden, los lotes de origen y el lote elaborado. Mantener la tortita como un insumo reutilizable del catálogo y conservar los descuentos de ingredientes de la receta de hamburguesa sobre su existencia.

### Campos de la orden propuestos

| Momento | Campos |
| --- | --- |
| Planificación | Sucursal, insumo elaborado, unidad base, receta y versión, rendimiento, cantidad planeada, fecha operativa y observaciones. |
| Cierre | Consumo real por ingrediente, lotes de origen y cantidades usadas, unidades buenas, merma con cantidad, unidad y motivo, lote elaborado, fecha de elaboración, vencimiento cuando aplique y responsable. |
| Resultado | Costo total, costo unitario del elaborado, saldo por lote, referencias de kardex, estado y eventos de bitácora. |

### Definiciones de negocio pendientes

- **Lotes con vencimiento.** El requerimiento solicita FIFO para Producción y Bodega usa FEFO. Operaciones debe aprobar cómo priorizar lotes vigentes cuando orden de ingreso y vencimiento difieran, y cómo manejar lotes vencidos, vencimiento del resultado y existencias históricas sin lote. El escenario de QA de abajo usa lotes vigentes y orden FIFO por fecha de ingreso.
- **Valoración.** Confirmar con Finanzas si el costo incluye solo materias primas, cómo se trata la merma, la política de redondeo y qué costo lleva el POS. La propuesta de prueba atribuye a las unidades buenas todo el costo de la materia prima efectivamente utilizada. Falta definir el tratamiento de lotes totalmente perdidos.
- **Aprobación.** Esta ficha recoge la aprobación de QA para la entrega. Si también se requiere una aprobación operativa para liberar cada lote, definir los roles autorizados y cuándo el lote queda disponible para inventario y venta.

## Casos de prueba para aprobación

Ejecutar sobre PostgreSQL aislado. Adjuntar capturas de navegador y evidencia de la orden, saldos por lote, kardex y bitácora. En los casos de venta, agregar la referencia del comprobante. Los resultados esperados son datos de prueba independientes del cálculo de la app.

| Caso | Prueba | Resultado esperado | Resultado real / evidencia | Estado |
| --- | --- | --- | --- | --- |
| PROD-01 | Configurar Tortita de hamburguesa con receta activa de 2.000 kg de carne para 20 unidades y planificar 20. | Una orden pendiente con insumo, sucursal y versión correctos. Planificar no mueve stock. | — | Pendiente |
| PROD-02 | Recibir lote A con 1.200 kg a Q 40.00/kg y lote B posterior con 2.000 kg a Q 50.00/kg. Completar 20 con 2.000 kg reales. | FIFO consume A completo y 0.800 kg de B. Quedan 0.000 y 1.200 kg, respectivamente. Entran 20 tortitas. Costo total Q 88.00 y unitario Q 4.40 bajo la propuesta. Kardex y orden apuntan a ambos lotes y al lote elaborado. | — | Pendiente |
| PROD-03 | En un escenario reiniciado, usar 2.000 kg de los mismos lotes, obtener 18 unidades buenas y registrar 0.200 kg de merma pesada. | Salen los 2.000 kg una sola vez, entran 18 unidades y se guarda la merma con su motivo. Costo total Q 88.00 y unitario esperado de referencia Q 4.8889 a cuatro decimales. | — | Pendiente |
| PROD-04 | Registrar una hamburguesa con una tortita del lote de PROD-03 y cobrarla una vez. | Quedan 17 tortitas. La venta registra el consumo de la tortita. La carne molida conserva sus saldos. Validar costo y vínculo con el lote según la política aprobada. | — | Pendiente |
| PROD-05 | Completar con stock insuficiente, o simular un fallo al guardar uno de los movimientos. | Orden pendiente. Saldos y lotes intactos. Kardex y bitácora sin registros de éxito para el intento fallido. | — | Pendiente |
| PROD-06 | Repetir la creación y el cierre, incluido doble envío concurrente. Probar dos órdenes que compiten por el mismo stock. | Una orden por clave de operación, un cierre aplicado por orden y ningún lote negativo. | — | Pendiente |
| PROD-07 | Intentar producir en otra sucursal con un admin, y guardar desde «Todas» como superadmin. | El admin solo opera su sucursal. La escritura exige una sucursal autorizada y concreta. | — | Pendiente |
| PROD-08 | Editar la receta después de planificar. Probar lotes vigentes con distinto orden de ingreso y vencimiento, un lote vencido y una existencia antigua sin lote. | El cierre conserva la versión planificada. Las decisiones sobre asignación, vencimiento y saldos antiguos coinciden con la política aprobada y quedan trazables. | — | Pendiente |

## Aprobación QA

| Campo | Registro |
| --- | --- |
| Versión, commit o imagen aprobada | ______________________________ |
| Ambiente, fecha y sucursal de prueba | ______________________________ |
| Responsable QA | ______________________________ |
| Resultado de ejecución (aprobadas / fallidas / bloqueadas / pendientes) | ____ / ____ / ____ / ____ |
| Evidencias y defectos asociados | ______________________________ |
| Políticas de lotes, costo y merma aprobadas por | ______________________________ |
| Dictamen QA | ☒ Pendiente · ☐ Aprobado · ☐ Rechazado |
| Observaciones y condiciones de aprobación | ______________________________ |
| Firma de QA y fecha | ______________________________ |

**Criterio de aprobación.** Ejecutar los casos con evidencia sobre la versión candidata y cerrar los defectos que afecten disponibilidad, cantidades, costo, permisos, trazabilidad o duplicación de movimientos.

## Cambios de la versión candidata

La ruta **Inventario → Producción** permite consultar órdenes, planificar con una receta activa y completar capturando el consumo real, las unidades buenas, la merma y el vencimiento opcional. El cierre guarda costo, lotes y bitácora junto con el kardex.

Desde **Recetas**, la acción **Preparar** abre una nueva orden con la receta y el rendimiento de un lote como cantidad inicial. Si se parte de **Todas las sucursales**, se conserva la receta al elegir la sucursal. El cierre muestra la existencia registrada por ingrediente junto al consumo sugerido y real. Los accesos anteriores de consulta redirigen a **Inventario → Producción**.

La migración `077_produccion_cierre.sql` conserva las órdenes anteriores. Las compras nuevas en sucursal generan lotes. El sistema conserva el código del proveedor si se registra en la compra administrativa, o genera un código interno. Producción, ventas directas y envíos de mesa consumen lotes vigentes por fecha de ingreso cuando el total de sus saldos coincide con la existencia. Bodega Central mantiene su política FEFO.

Cuando todo el saldo previo carece de lote, Producción lo identifica como **Saldo sin lote** y lo valoriza al costo vigente de catálogo. Cuando coexisten lotes y un saldo que no concilia, Producción solicita corregirlo antes de cerrar. El POS conserva su operación sobre el saldo agregado cuando falta esa conciliación. En una mesa el consumo queda marcado como **Sin lote asignado** y el Kardex indica el motivo. La conciliación de históricos y la propagación de lotes en ajustes y traslados requieren trabajo adicional. El caso de pérdida total y la aprobación operativa por lote siguen sujetos a definición.

**Rastrear lote en Kardex**, desde una orden completada, busca la referencia de la orden y sus movimientos de consumo posteriores. En mesa, el cobro conserva la asignación y el costo del envío. Una devolución autorizada reintegra las cantidades a los lotes de origen. Después de iniciar la preparación, el Kardex muestra la merma y su motivo sobre la salida original.

La prueba automatizada de caja negra vive en [qa-http.cjs](../../PRUEBAS%20QA/qa-http.cjs). Usa una base temporal. La aprobación de la ficha requiere completar las evidencias y el dictamen.

| Casos | Evidencia ejecutada en la versión candidata | Resultado |
| --- | --- | --- |
| PROD-01, PROD-03, PROD-04 | Compra de dos lotes, orden de 20, ingreso de 18, registro de 0.200 kg de merma, costo total de Q 88.00 y venta que dejó 17 unidades del lote elaborado. | Conforme en caja negra. |
| PROD-02 | Confirmó consumo FIFO de 1.200 kg de A y 0.800 kg de B durante la ejecución de PROD-03. | Falta ejecutar el cierre con 20 buenas como caso separado. |
| PROD-05, PROD-06 | Rechazo por stock insuficiente, fallo forzado en el kardex con reversión, repetición de creación y cierre, y dos órdenes concurrentes con un solo cierre exitoso. | Conforme en caja negra. |
| PROD-07 | Acceso de un administrador a una sucursal ajena denegado. El superadministrador pudo consultar «Todas» y recibió HTTP 400 al intentar crear desde ese alcance. | Conforme en caja negra. |
| PROD-08 | Conservó la versión de receta al editar el rendimiento. Un lote vencido no permitió completar. | Falta ejecutar comparaciones con saldo histórico y escenarios de Bodega. |
| Mesas | Una comanda consumió 17 tortitas del lote anterior y una del siguiente. La devolución recuperó ambos saldos. El cobro conservó los dos lotes y el costo unitario de Q 4.8951. La cancelación en preparación dejó la merma visible en el Kardex sin una segunda salida. | Conforme en caja negra. |
| Interfaz | Edge a 1440 y 390 px. Se verificó el listado, la apertura de Nueva orden y el ancho de la página. | Conforme en las dos resoluciones verificadas. |

**Comando ejecutado** `node "PRUEBAS QA/qa-http.cjs" --imagen-local --smoke`.

## Fuentes del repositorio

- [Recetas MVC y rutas POST de Producción](../../backend-dotnet/ControlOperativo.Web/Controllers/RecetasController.cs#L209)
- [Vista de Recetas y subrecetas](../../backend-dotnet/ControlOperativo.Web/Views/Recetas/Index.cshtml#L215)
- [Órdenes, consumos, kardex y bitácora de Producción](../../backend-dotnet/ControlOperativo.Infrastructure/Persistence/RecetasRepository.cs#L443)
- [Consumo de ingredientes y costo de catálogo en POS](../../backend-dotnet/ControlOperativo.Infrastructure/Persistence/PosRepository.cs#L179)
- [Compras de sucursal y lotes de Bodega](../../backend-dotnet/ControlOperativo.Infrastructure/Persistence/ComprasRepository.cs#L220) y [política FEFO de Bodega](../INVENTARIO_TRASLADOS.md#reglas-e-invariantes-clave)
- [Controles de Producción en React](../../frontend/src/components/productos/RecetasProduccion.jsx#L17)
- [Fixture existente para producción y subrecetas](../../backend-dotnet/ControlOperativo.Checks/RecetasFixtureChecks.cs#L55)
# Asignación de recetas a preparados

Los preparados activos y sus presentaciones aparecen en el selector de asignación, incluyendo los ocultos del menú POS. La clasificación de un preparado se conserva al asignar su receta.

El reemplazo requiere confirmar la receta anterior. El backend comprueba su identificador y guarda el cambio en una transacción. La receta anterior conserva sus ingredientes e historial y queda sin producto. Las copias conservan la asignación de origen.

Las recetas de consumo al vender recalculan el costo del producto al asignarse. El consumo de inventario sigue el modo configurado, al vender o producir. Las órdenes existentes conservan sus datos históricos.

Verificar asignación, duplicación, reemplazo confirmado y rechazo de confirmaciones desactualizadas con ControlOperativo.Checks --pos-fixture sobre PostgreSQL temporal.
