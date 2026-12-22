# Plan de pruebas del sistema

## 1. Propósito

Mantener una verificación repetible de la versión .NET del sistema de restaurante, detectar regresiones antes de integrar cambios y conservar evidencia de qué se comprobó. La versión React/Node se considera referencia de paridad únicamente en los flujos que aún comparten responsabilidades.

## 2. Alcance

Incluye compilación, checks funcionales sin base de datos, pruebas de persistencia sobre PostgreSQL temporal, autorización por rol/sucursal, integración entre módulos, comparación de reportes Node/.NET y recorridos visuales cuando se soliciten o el cambio afecte UI.

Áreas cubiertas en la matriz: autenticación y administración, dashboard/reportes, POS y cocina, caja/cierres, compras y gastos, productos/inventario, bodega, pedidos de sucursal, traslados, recetas/producción, finanzas y comprobantes.

No se asume que las pruebas listadas como manuales estén automatizadas. La matriz identifica la automatización que ya existe y deja explícitas las brechas.

## 3. Ambientes y seguridad de datos

| Ambiente | Uso | Datos permitidos |
| --- | --- | --- |
| Local sin DB | Restore, build, checks puros y pruebas Node unitarias | Fixtures en memoria |
| QA PostgreSQL efímero | Migraciones, integraciones y conciliación | Base temporal vacía reconstruible |
| Navegador QA | E2E y responsive | Cuenta/sucursal de prueba y operaciones reversibles |
| Producción | Solo smoke checks de lectura autorizados | Nunca ejecutar fixtures ni suites que escriban |

La suite de integración debe usar una base cuyo nombre termine en `_test`, con credenciales de QA y sin secretos versionados. El fixture `ControlOperativo.Checks/fixtures/pos-fixture.sql` solo se ejecuta sobre una base temporal vacía.

## 4. Capas de prueba

### A. Verificación local segura

Ejecutar `ejecutar-qa.ps1`. Corre `dotnet restore`, build Release, `ControlOperativo.Checks` sin argumentos y `node --test backend/scripts/agenda-reminders.test.js`. No usa red de base de datos.

### B. Integración y regresión de persistencia

Ejecutar en CI sobre PostgreSQL temporal siguiendo `.github/workflows/deploy-rest.yml`:

1. Preparar servicio PostgreSQL y aplicar `backend/db/schema.sql`.
2. Aplicar todas las migraciones SQL en orden y el fixture POS.
3. Correr pruebas de rutas de recetas del backend anterior.
4. Ejecutar `ControlOperativo.Checks` en Release.
5. Ejecutar los checks funcionales y de alcance sin argumentos.
6. Crear las bases efímeras `control_operativo_traslados_test` y `control_operativo_bodega_test` y ejecutar `--traslados-inventario` y `--bodega-central`. Cada suite exige su base vacía con sufijo específico y crea sus fixtures/migraciones de prueba.
7. Ejecutar `ControlOperativo.Checks -- --pos-fixture` con `QA_TEST_CONNECTION`.
8. Ejecutar `node scripts/compare-dotnet-results.js` para comparar reportes.

Las pruebas de pedidos/recepción y traslados entre sucursales son bloqueantes en el workflow .NET y usan bases separadas del fixture POS. Los checks de inventario físico y carga masiva con PostgreSQL todavía no forman parte de esta suite bloqueante.

### C. Navegador y experiencia de usuario

Para cambios visuales o de navegación, comprobar escritorio, tableta y móvil; teclado y foco; mensajes de validación; estados vacíos/error/carga; y que no haya desbordamiento horizontal. Los scripts `ControlOperativo.Checks/browser.cjs`, `bank-browser.cjs` y `pos-product-cards-browser.cjs` cubren páginas o componentes acotados, no una E2E completa de todo el sistema. Requieren Chrome/Playwright y el servidor/fixtures indicados en `backend-dotnet/README.md`.

## 5. Frecuencia propuesta

| Momento | Suite | Responsable sugerido |
| --- | --- | --- |
| Cada cambio local | Verificación local segura | Desarrollador |
| Cada pull request a `main` | Build + checks + integración PostgreSQL + paridad | CI; revisión del equipo |
| Antes de publicar cambios de alto riesgo | Regresión del módulo y permisos/sucursal afectados | Desarrollador + QA |
| Después de desplegar | Smoke de salud y lectura, sin mutaciones | Responsable de despliegue |
| Mensual o antes de una entrega amplia | Regresión transversal y recorrido responsive | QA/operaciones |

## 6. Priorización

- **P0:** autenticación/autorización, aislamiento por sucursal, integridad de ventas/caja/inventario, migraciones y despliegue.
- **P1:** compras, gastos, pagos, traslados, recepción, recetas y conciliación financiera.
- **P2:** filtros, exportaciones, estados vacíos, impresión, accesibilidad y responsive.

## 7. Criterios de entrada y salida

**Entrada:** alcance del cambio identificado, reglas aprobadas, ambiente QA aislado disponible cuando se escriban datos, migraciones aplicables en orden y cuenta/rol de prueba definidos.

**Salida:** build exitoso; checks relevantes aprobados; escenarios negativos y permisos probados; conciliaciones sin diferencias inesperadas; ningún P0 abierto; evidencia y commit asociados al cambio. Si algo no se pudo ejecutar, se marca como bloqueado/no ejecutado con causa; nunca como aprobado.

## 8. Evidencia mínima por ejecución

Registrar fecha, commit, ambiente, versión .NET, comandos ejecutados, resultado por suite, incidencias, capturas/logs pertinentes y quién revisó. No incluir contraseñas, tokens, datos personales reales ni cadenas de conexión en la evidencia.
