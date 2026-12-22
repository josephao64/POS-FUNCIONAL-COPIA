# Programa de pruebas QA

Este directorio contiene el plan de calidad del sistema, la matriz de regresión y un ejecutor local para la versión ASP.NET Core/.NET que se publica en `rest.sistemi.com.gt` y se desarrolla localmente en `http://localhost:5001`.

## Archivos

- `Plan de pruebas del sistema.md`: alcance, ambientes, estrategia, criterios de entrada/salida y calendario recomendado.
- `Matriz de regresión.md`: escenarios funcionales por módulo, prioridad y automatización disponible.
- `ejecutar-qa.ps1`: restaura, compila y ejecuta los checks locales seguros (sin conexión a base de datos).
- `qa-http.cjs`: comprueba flujos de caja negra y mide carga HTTP con una aplicación y una base PostgreSQL desechables.
- `agenda-browser.cjs`: verifica recordatorios con el motor de agenda real en Chromium.
- `empresa-migracion.ps1`: verifica la migración de pertenencia empresarial con PostgreSQL desechable, huellas de datos previos, aplicación repetida de la migración, autenticación y regresión POS.

## Pertenencia empresarial

Desde la raíz del repositorio, con Docker y .NET disponibles, ejecutar `& ".\PRUEBAS QA\empresa-migracion.ps1"`. Crea un contenedor PostgreSQL exclusivo con puerto y contraseña aleatorios, aplica el esquema anterior y el fixture POS antes de migrar a `078`, comprueba que los datos previos se conserven y elimina el contenedor al finalizar. No utiliza la base local del sistema. El alcance es la primera etapa descrita en `docs/MULTIEMPRESA.md` y no certifica todavía aislamiento operativo entre dos empresas.

## Caja negra y estrés por HTTP

Desde la raíz, con Docker y Node.js 22 o superior:

```powershell
node "PRUEBAS QA/qa-http.cjs"
```

Por defecto construye la imagen del checkout. Usa `--imagen-local` para reutilizar
`taqueria-local-api:latest` si ya corresponde a la versión que quieres probar.
El ejecutor arranca la aplicación con configuración de desarrollo en un puerto
aleatorio de loopback, aplica las migraciones a una base temporal y elimina los
recursos de la prueba al terminar.

`--smoke` ejecuta la caja negra usada en PR. Incluye login, límites por sucursal,
antifalsificación, venta POS, toma física, alta bancaria y gestión de usuarios.
Consulta PostgreSQL después de las escrituras para verificar el evento,
los reintentos y la reversión cuando falla la auditoría.

`--smoke --rabbit` agrega un broker desechable. La prueba lo detiene antes de
cobrar, comprueba que el PDF queda pendiente y verifica la descarga autenticada
después de reiniciar RabbitMQ.

### QA-POS-01 · Cobro con RabbitMQ fuera de servicio

**Preparación**. La base desechable contiene una caja abierta, un producto de
Q 10 con dos unidades, dos cajeros de distintas sucursales y un administrador
de la sucursal de la venta.

| Paso | Resultado esperado |
| --- | --- |
| Detener RabbitMQ y cobrar una unidad en efectivo | HTTP 201. La venta se guarda aunque el broker esté detenido. |
| Reenviar la misma operación con RabbitMQ todavía detenido | HTTP 200 con el mismo ID. Hay una sola venta, una unidad descontada, un evento de venta y un único PDF pendiente. |
| Consultar el PDF antes de recuperar RabbitMQ | El dueño recibe HTTP 202 con `Retry-After`. Una sesión anónima va al login y el cajero ajeno recibe HTTP 404. |
| Reiniciar RabbitMQ y descargar el ticket | El dueño y el administrador autorizado reciben HTTP 200. El archivo es un PDF con el número del ticket. El cajero ajeno sigue recibiendo HTTP 404. |
| Intentar cobrar con efectivo insuficiente | HTTP 400. El inventario y el número de eventos de venta conservan los valores anteriores. |

En local se ejecuta con `node "PRUEBAS QA/qa-http.cjs" --imagen-local --smoke --rabbit`
usando una imagen ya compilada del checkout. Al incorporarlo en un PR hacia
`main`, el job `validate` de `deploy-rest.yml` construye la imagen del PR y
ejecuta el mismo caso con `--smoke --rabbit`. Si una aserción falla, falla
`validate`. Los PR no ejecutan el job de despliegue.

`--carga --rabbit` mantiene activo el broker durante la carga y verifica que
cada venta genere su PDF y que la cola de trabajos quede sin pendientes en
PostgreSQL al terminar.

`--carga` ejecuta únicamente la carga. El workflow independiente **Carga HTTP .NET**
permite dispararla manualmente y conserva un informe por ejecución. La carga
agrega un catálogo de 300 productos y combina ventas y entradas reales de
bodega con consultas de salud, productos e inventario de bodega. Cada etapa
ejecuta 120 operaciones con 1, 8 y 24 clientes concurrentes. El informe muestra
p95, errores definitivos, reintentos y solicitudes por segundo para cada ruta.
Cualquier error definitivo o diferencia en existencias falla la ejecución.
Para acordar un umbral de p95, repetir la prueba con la misma imagen, muestra y
entorno, sin otros trabajos de carga, y comparar varias corridas. Los tiempos
locales sirven como referencia inicial de QA.

Para repetir el set de estrés ampliado con la misma imagen:

```powershell
node "PRUEBAS QA/qa-http.cjs" --imagen-local --carga --carga-extendida
node "PRUEBAS QA/qa-http.cjs" --imagen-local --carga --carga-extendida --stock-distribuido
```

`--carga-extendida` agrega una etapa de 48 clientes. `--stock-distribuido`
vende un producto distinto por operación y mantiene una sola caja y sucursal.
La comparación ayuda a distinguir la contención del stock compartido de otros
recursos comunes de la venta.

Para ejecutar el escenario masivo con RabbitMQ:

```powershell
node "PRUEBAS QA/qa-http.cjs" --imagen-local --carga --carga-masiva --rabbit
```

Ejecuta 5.000 operaciones repartidas en cuatro etapas de 1.250, con 24, 64,
128 y 256 clientes concurrentes. Usa un catálogo de 1.100 productos de prueba.
Además del p95, registra p99 y los HTTP 429 que se reintentan al llenarse una
cola. La prueba valida el inventario, la bitácora y el procesamiento de los PDF.
Puedes repetirla con `--reserva-conexiones` para limitar el pool de la aplicación
de prueba a 90 conexiones y dejar espacio para las consultas de verificación en
PostgreSQL. Esta opción aplica exclusivamente al contenedor temporal de QA.

## Recordatorios de agenda

Con Playwright y Chromium instalados:

```powershell
node "PRUEBAS QA/agenda-browser.cjs"
```

Opcionalmente, pasa la ruta a Playwright como primer argumento y configura
`QA_CHROME` con el ejecutable local. El servidor de prueba abre una dirección de
loopback aleatoria y sirve el script real de producción con tareas ficticias.
Comprueba permiso denegado, cierre y reapertura, recarga, dos pestañas y un salto
de reloj que simula suspensión prolongada.

Los avisos se programan en una pestaña de agenda abierta. Con permiso denegado,
el aviso aparece dentro de la pestaña. Al reabrir la agenda se recuperan los
avisos de las últimas 24 horas. El navegador guarda la marca por usuario, tarea y
fecha de la actividad. Chromium usa Web Locks para evitar una entrega simultánea
en dos pestañas. En navegadores sin Web Locks, la marca de almacenamiento reduce
duplicados, con posibilidad de carrera. La entrega con la agenda cerrada sigue
pendiente de una decisión sobre canal y ventana de entrega.

## Ejecutar el conjunto local

Desde PowerShell, en cualquier directorio:

```powershell
& "D:\DESARROLLO WEB\control-operativo-main\PRUEBAS QA\ejecutar-qa.ps1"
```

O desde la raíz del repositorio:

```powershell
& ".\PRUEBAS QA\ejecutar-qa.ps1"
```

El script requiere el SDK fijado en `backend-dotnet/global.json` y Node.js para la prueba de recordatorios. No requiere Docker, no inicia servicios y no modifica una base de datos.

## Integración con PostgreSQL

Las pruebas que escriben datos solo deben ejecutarse contra una base desechable, creada para QA y con nombre terminado en `_test`. El workflow `.github/workflows/deploy-rest.yml` es la referencia automatizada: crea PostgreSQL efímero, aplica el esquema/migraciones/fixture y corre persistencia, conciliación y paridad Node/.NET antes de desplegar. No apuntar esas pruebas a producción ni a una base de trabajo con datos que deban conservarse.

El estado de cada ejecución debe registrarse en el workflow de GitHub Actions o en el seguimiento de QA del equipo. Esta carpeta define y ejecuta pruebas; no crea por sí sola un horario externo ni habilita despliegues.
