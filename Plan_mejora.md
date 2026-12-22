# Plan de mejora de Control Operativo

**Fecha** 1 de diciembre de 2026 · **Base revisada** `main` en `aaed5c9`.

La versión .NET tiene flujos operativos y una barrera de validación previa al despliegue. La prioridad es verificar desde la interfaz que las operaciones de dinero e inventario persistan una sola vez, puedan recuperarse de errores y conserven su trazabilidad. La evidencia de paridad con Node sigue limitada al escenario contable que ejecuta CI.

## Verificación de esta revisión

| Comprobación | Resultado |
| --- | --- |
| Salud local de .NET y PostgreSQL | `/health` respondió `{"status":"ok"}`. |
| Caja negra HTTP con PostgreSQL desechable | Pasaron inicio de sesión, alcance de sucursal, rechazo de escritura sin token antifalsificación y persistencia de una toma física. |
| Carga corta de lectura con la imagen local | 360 solicitudes sin errores. p95 de 19, 49 y 144 ms con 1, 8 y 24 clientes respectivamente. Mezcla de salud, productos y tomas físicas. |
| Recordatorios de agenda | Pasaron 4 pruebas del motor JavaScript, incluyendo reapertura y deduplicación al recargar. |

La prueba HTTP inicial reutilizó la imagen Docker local. Las métricas corresponden a una máquina de desarrollo y a datos de prueba.

## Avance de los P0

- **Cuadre y liquidación.** El fixture abre una caja y cubre venta, gasto, faltante, sobrante, cuadre exacto, fondos, corrección con un saldo ya aplicado, depósito, pago a proveedor y anulación. Chrome y el fixture confirmaron que el doble envío conserva un único movimiento. Se corrigió la normalización del UID que impedía anular depósitos.
- **Traslados.** Chrome verificó que un rechazo real por falta de existencias conserva el renglón, las cantidades, el motivo, las ubicaciones y la URL filtrada. También se comprobó alta y edición del borrador, despacho, recepción parcial y reintento sin duplicar inventario.
- **Recuperación.** Se ensayó el script con imágenes Docker reales, un contenedor que verificó salud y PostgreSQL aislado. Se ajustaron las rutas, la red y los tiempos de sondeo de la copia de QA. Con un arranque fallido y el esquema intacto, volvió la versión anterior y recuperó salud en 3 s desde el comienzo de la reversión y 59 s desde el inicio del intento de despliegue. Se restauró el respaldo de ese intento en otra base y se verificó un dato de control. Cuando el intento fallido aplicó una migración nueva, el script pidió recuperación manual y conservó en `.env` el SHA sano anterior. Los tiempos corresponden al ensayo local.

## Mejoras priorizadas

| Prioridad | Hallazgo | Trabajo y criterio de aceptación |
| --- | --- | --- |
| **P0 · Cuadre y liquidación** | Existen reglas de cálculo, correcciones auditadas y checks de cierre. La verificación HTTP ejecutada no cubre el ciclo completo de corrección y desembolso. | Automatizar apertura → venta → gasto → cierre → corrección → liquidación y anulación. Probar faltante, sobrante, fondos y liquidación parcial previa con cifras esperadas independientes. El estado del cuadre debe corresponder a la diferencia, y caja, banco, proveedor y bitácora deben conciliar después de cada transición aplicable. Repetir el envío y comprobar que no duplica efectos. |
| **P0 · Traslados** | Ante un error de negocio, el controlador redirige y reabre el modal con referencias al pedido o borrador. Los datos recién ingresados no se rehidratan desde la solicitud y pueden perderse. | Conservar renglones, cantidades, motivo, ubicaciones y la vista filtrada al corregir un error recuperable. En navegador, probar alta, edición de borrador, despacho y recepción parcial. Confirmar que los reintentos no duplican traslados, movimientos ni descuentos de stock. |
| **P0 · Recuperación del despliegue** | GitHub Actions ya valida antes de desplegar. El script respalda y migra, pero ante un fallo de salud termina con error y no ejecuta reversión. La imagen usa la etiqueta `latest`. | Conservar artefactos identificados por SHA, probar restauración del respaldo en un entorno aislado y documentar la recuperación según la compatibilidad del esquema. Simular un despliegue fallido y verificar qué versión vuelve a responder y cuánto tarda la recuperación. |
| **P1 · Paridad contable Node/.NET** | CI compara cifras de dos sucursales y dos fechas dentro de un fixture compartido. La documentación señala verificaciones pendientes en reportes de cierres, compras y bancos. | Extender los casos a límites de día en Guatemala, periodos de cierre, créditos y devoluciones aplicables. Comparar detalle y totales con resultados esperados independientes. Documentar diferencias explicadas y bloquear el corte del módulo si queda una discrepancia contable sin resolver. |
| **P1 · Bitácora de escrituras** | Hay eventos documentados para productos, proveedores y caja, entre otros. Falta un inventario que demuestre la cobertura transversal y la retención acordada. | Completar una matriz de operaciones mutables por módulo. Priorizar caja, bancos, inventario y usuarios. Por cada operación crítica, comprobar actor, sucursal, acción, referencia y persistencia del evento con el cambio correspondiente. Verificar que los fallos no dejen eventos de éxito ni escrituras parciales. |
| **P1 · Recordatorios de agenda** | El navegador programa avisos en la agenda y recupera recordatorios recientes al reabrir. La entrega con la página cerrada está pendiente de definición. | Probar en navegador recarga, cierre y reapertura, suspensión, permisos denegados y dos pestañas. Documentar cuándo se entrega o recupera el aviso y cómo se evita repetirlo. Si el negocio requiere avisos con el navegador cerrado, acordar el canal y la ventana de entrega antes de implementarlo. |
| **P1 · Regresión y carga en CI** | Ya hay checks, fixtures SQL y un ejecutor HTTP de caja negra. El workflow inspeccionado no invoca ese ejecutor. La carga actual solo mide lecturas y no define un objetivo de latencia. | Agregar a PR un smoke HTTP aislado que cubra las escrituras críticas con consulta posterior. Ejecutar aparte carga con registros representativos, concurrencia de caja y bodega y medición por ruta. Acordar umbrales de p95 y errores a partir de una línea base repetible. |

## Avance de los P1

- [Matriz de bitácora por módulo](docs/qa/bitacora-escrituras.md). El smoke prueba actor, sucursal y referencia en escrituras representativas. Cubre reversión de usuarios y cuentas bancarias si falla su auditoría. Se agregó el evento de inicio de conteo y la sucursal histórica al restablecer o desbloquear un usuario. El plazo de retención de .NET y la cobertura restante se mantienen como pendientes.
- [Pruebas de agenda y condiciones de entrega](PRUEBAS%20QA/README.md#recordatorios-de-agenda). Chromium verificó reapertura, recarga, permiso denegado, dos pestañas y suspensión simulada. Un Web Lock serializa la entrega entre pestañas y un aviso vencido hace más de 24 horas se omite al despertar. La entrega con la agenda cerrada requiere definir el canal.
- [Smoke en PR](.github/workflows/deploy-rest.yml) y [carga manual](.github/workflows/qa-carga.yml). El smoke escribe y consulta contra una base desechable. La carga registra p95, reintentos y errores definitivos por ruta y reconcilia las ventas y las entradas con existencias. El criterio de integridad exige cero errores definitivos. Los límites de latencia siguen pendientes hasta repetir la línea base en CI.
- **Validación del workflow.** La copia local ejecuta `--smoke --rabbit` en los PR dirigidos a `main`, falla el job si falla el smoke y mantiene excluido el despliegue de los PR. Al revisar `origin/main` en `bea172a`, el paso aún no estaba publicado. Falta comprobar su ejecución en GitHub con un PR que contenga los cambios.

### Línea base local de carga

Dos corridas consecutivas con la misma imagen Docker, PostgreSQL desechable y 300 productos adicionales. Cada corrida ejecutó 360 operaciones distribuidas entre cinco rutas y tres niveles de concurrencia. Ambas conciliaron ventas, entradas y existencias con cero errores definitivos.

| Ruta con 24 clientes | p95 observado | Reintentos HTTP en las dos corridas |
| --- | --- | --- |
| Salud | 70–75 ms | 0 |
| Productos | 129–149 ms | 0 |
| Inventario de bodega | 244–258 ms | 0 |
| Entrada de bodega | 412–436 ms | 1 y 1 |
| Venta POS sobre el mismo stock | 1,53–2,00 s | 58 y 59 |

El p95 incluye la espera de los reintentos. El POS bajo contención del mismo producto es la ruta a priorizar al repetir la línea base en CI.

### Set de estrés ampliado

Dos escenarios de 480 operaciones cada uno, con 1, 8, 24 y 48 clientes concurrentes. Se reutilizó la misma imagen Docker y se creó una base PostgreSQL nueva para cada escenario. Ambos usaron una sola caja y sucursal. El segundo escenario cambió únicamente la selección del producto en cada venta y preparó sus existencias. Las **960 operaciones** terminaron sin errores definitivos. En cada escenario se conciliaron 96 ventas y 96 entradas de bodega con inventario y con la bitácora de las entradas.

| Ruta a 48 clientes concurrentes | Mismo producto, p95 | Productos distintos, p95 | Reintentos HTTP por escenario |
| --- | ---: | ---: | --- |
| Salud | 158 ms | 186 ms | 0 / 0 |
| Productos | 256 ms | 285 ms | 0 / 0 |
| Consulta de inventario de bodega | 471 ms | 520 ms | 0 / 0 |
| Entrada de bodega | 764 ms | 914 ms | 7 / 8 |
| Venta POS | 1,89 s | 1,85 s | 70 / 68 |

- **POS es el principal cuello de botella.** A 48 clientes se hicieron 24 ventas por escenario y el ejecutor absorbió cerca de tres reintentos por venta. Repartir el stock entre productos no redujo sustancialmente la contención. La venta usa una transacción serializable con bloqueos de inventario y, cuando existen reglas aplicables, de comprobantes. Los datos todavía no identifican qué consulta provoca cada conflicto. El siguiente experimento debe separar varias aperturas en una sucursal de aperturas en distintas sucursales y registrar los conflictos por consulta.
- **Entradas de bodega muestran contención moderada.** A 48 clientes hubo reintentos aun con un producto distinto por entrada. Las operaciones persistieron con un solo movimiento y su evento. La consulta de bodega se acercó a medio segundo y se mantuvo sin reintentos.
- **Cobertura pendiente.** Falta medir cierre y liquidación concurrentes, compras, gastos, reportes con históricos voluminosos y una carga sostenida con varias cajas y sucursales. Los datos son de Docker local y el ejecutor reintenta los conflictos. La medición no representa tiempos percibidos por un cajero real ni establece la capacidad de producción.

### Verificación después de agregar colas

Se repitieron las **960 operaciones** con la cola FIFO de ventas por sucursal y otra cola para entradas de bodega central. Se conciliaron ventas, movimientos, existencias y auditoría. Hubo cero errores definitivos y cero reintentos HTTP en ambos escenarios.

| Ruta, con 48 clientes | p95 previo | p95 con cola |
| --- | ---: | ---: |
| Venta POS, mismo stock | 1,89 s | 582 ms |
| Venta POS, productos distintos | 1,85 s | 677 ms |
| Entrada de bodega, escenario de mismo stock POS | 764 ms | 390 ms |
| Entrada de bodega, escenario de stock POS distribuido | 914 ms | 445 ms |

La cola se probó para orden de llegada, cancelación, saturación y separación entre sucursales. Las mediciones corresponden a una instancia web y una caja de prueba. Queda por medir carga sostenida con varias aperturas y sucursales.

### Validación con RabbitMQ activo

El smoke detuvo el broker, registró una venta, recibió HTTP 202 al consultar el PDF y lo descargó tras reiniciar RabbitMQ. La prueba de carga ejecutó 480 operaciones con hasta 48 clientes, sin errores definitivos ni reintentos HTTP. Se generaron 96 PDFs, uno por venta, y quedaron cero pendientes. A 48 clientes, el p95 local fue de 1,74 s en POS y 1,03 s en entradas de bodega. Se corrigió la sonda que podía intentar leer o crear el archivo de autenticación de Erlang antes del arranque de RabbitMQ.

### Estrés masivo con 256 clientes

Se ejecutaron dos corridas de 5.000 operaciones, escalando de 24 a 64, 128 y 256 clientes. Se usó una caja, una sucursal, el mismo producto en todas las ventas y RabbitMQ activo. En la primera corrida todas las solicitudes HTTP terminaron, pero PostgreSQL agotó sus 100 conexiones y rechazó la consulta de conciliación final.

La segunda corrida limitó a 90 conexiones únicamente el pool de la aplicación de QA. Pasaron las 5.000 operaciones, con 1.000 ventas, 1.000 entradas de bodega, existencias y bitácora conciliadas. Se generaron 1.000 PDFs con cero pendientes. A 256 clientes se midió lo siguiente.

| Ruta | p95 | p99 | HTTP 429 recuperados |
| --- | ---: | ---: | ---: |
| Ventas POS | 7,06 s | 7,59 s | 454 |
| Entrada de bodega | 3,18 s | 3,97 s | 105 |
| Inventario de bodega | 1,16 s | 1,26 s | 0 |
| Productos | 905 ms | 976 ms | 0 |
| Salud | 255 ms | 268 ms | 0 |

La cola del POS empezó a responder con HTTP 429 en la etapa de 128 clientes. Los tiempos incluyen la espera de los reintentos del ejecutor. Antes de fijar capacidad, hace falta dimensionar el pool por instancia para reservar conexiones operativas y medir varias cajas y sucursales con el tráfico real del POS.

## Orden de ejecución

1. **Caja y Traslados.** Agregar primero las regresiones del cuadre y de la pérdida de datos del modal. Usar los fixtures actuales y ampliar solo los casos que falten.
2. **Despliegue y QA.** Ensayar la recuperación en un entorno aislado y conectar el smoke HTTP al flujo de PR.
3. **Corte por módulo.** Cerrar paridad y bitácora con evidencia reproducible, y validar recordatorios en navegador antes de decidir si hace falta entrega fuera de la agenda.

## Referencias del repositorio

- [Workflow .NET](.github/workflows/deploy-rest.yml) y [script de despliegue](deploy/rest/deploy.sh).
- [Estado de la migración .NET](backend-dotnet/README.md).
- [Programa de QA](PRUEBAS%20QA/README.md) y [matriz de regresión](PRUEBAS%20QA/Matriz%20de%20regresión.md).
- [Controlador de Traslados](backend-dotnet/ControlOperativo.Web/Controllers/TrasladosInventarioController.cs) y [vista de Traslados](backend-dotnet/ControlOperativo.Web/Views/TrasladosInventario/Index.cshtml).
- [Motor de recordatorios](backend-dotnet/ControlOperativo.Web/wwwroot/agenda-reminders.js) y [pruebas de agenda](backend/scripts/agenda-reminders.test.js).
