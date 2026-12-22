# Plan de Implementación — Módulo de Ajustes de Inventario

> **Fase actual:** Análisis técnico y propuesta de implementación únicamente. No se ha modificado código fuente ni base de datos. Elaborado bajo los lineamientos de `AGENTS.md`, `DESIGN.md`, `UX-CONTRACT.md` y la skill `preservar-datos-produccion`.

---

## 1. Diagnóstico del sistema actual (hechos verificados)

### 1.1 Arquitectura y entorno operativo
- **Aplicación principal activa:** Monolito modular en **ASP.NET Core MVC (.NET 10)** ubicado en `backend-dotnet/` con cuatro capas (`ControlOperativo.Domain`, `ControlOperativo.Application`, `ControlOperativo.Infrastructure`, `ControlOperativo.Web`) y suite de verificación en `ControlOperativo.Checks`.
- **Coexistencia con backend legado:** El servicio Node/Express (`backend/routes/productos.js`) comparte la misma base de datos PostgreSQL 16 y se valida en integración continua junto con .NET (`compare-dotnet-results.js` y `test:recetas`). Cualquier cambio de base de datos **debe ser estrictamente aditivo y compatible** con ambos servicios.
- **Despliegue continuo activo:** Según `.github/workflows/deploy-rest.yml` y `deploy/rest/deploy.sh`, todo `push` a la rama `main` compila la imagen Docker, ejecuta `deploy/rest/backup-db.sh` (`pg_dump -Fc`), aplica las migraciones SQL pendientes de `backend/db/migrations/*.sql` mediante `migrate-db.sh` y recrea el contenedor productivo en `rest.sistemi.com.gt`.
- **Normalización de cadenas en EF Core:** `ControlOperativoDbContext.NormalizeUserText()` convierte automáticamente a mayúsculas las propiedades `string` al guardar, excepto identificadores (`*Id`, `*Uid`) y los campos declarados en `PreserveStringCasing` (entre ellos `Tipo`, `Referencia`, `Rol`, `Estado`, `Modulo`, `Accion`, `Entidad`, `Ruta`, `CodigoBarras`).

### 1.2 Estructura actual de productos, sucursales e inventario en PostgreSQL
1. **Sucursales (sin entidad de bodegas separadas):**
   - El inventario se controla por **sucursal activa** (`sucursales.id` donde `sucursales.activo = true`).
   - **Hecho verificado:** No existe tabla de bodegas independientes ni módulo de traslados entre sucursales en el esquema actual. Conforme a `AGENTS.md` (*implementar únicamente el alcance aprobado*), el selector operativo corresponde a **Sucursal**.
2. **Catálogo (`productos`):**
   - Campos relevantes para búsqueda y ajuste: `id` (`text`), `nombre` (`text`), `codigo` (`text`, actúa como código interno / SKU), `codigo_barras` (`text`), `unidad` (`text`, ej. `Unidad`, `KG`, `G`, `VASO`, `PORCIÓN`), `categoria` (`text`), `tipo` (`NoTransformado`, `Transformado`, `Insumo`), `costo_unitario` (`numeric(14,4)`), `stock_minimo` (`numeric(14,3)`), `activo` (`boolean`).
   - Índices existentes: `productos_nombre_unico` (`lower(btrim(nombre))`), `productos_codigo_unico` (`upper(btrim(codigo))`), `productos_barcode_unico` (`btrim(codigo_barras)`).
3. **Existencias (`inventario_existencias`):**
   - Clave primaria compuesta `(sucursal_id, producto_id)`, `cantidad numeric(14,3) NOT NULL DEFAULT 0`, `updated_at timestamptz`.
   - Cuando un producto aún no ha tenido movimientos en una sucursal, no existe fila en `inventario_existencias` y el sistema interpreta su saldo como `0`.
4. **Kardex (`inventario_movimientos`):**
   - Columnas actuales: `id` (`text`), `sucursal_id` (`text`), `producto_id` (`text`), `tipo` (`text`), `cantidad` (`numeric(14,3)`), `costo_unitario` (`numeric(14,4)`), `referencia` (`text`), `observacion` (`text`), `actor_uid` (`text REFERENCES usuarios(uid)`), `created_at` (`timestamptz`), `origen_item_id` (`bigint UNIQUE`).
   - Restricciones críticas verificadas:
     - `inventario_movimientos_cantidad_check`: `CHECK (cantidad <> 0)`
     - `inventario_movimientos_costo_unitario_check`: `CHECK (costo_unitario >= 0)`
     - `inventario_movimientos_tipo_check`: `CHECK (tipo IN ('Apertura', 'Compra', 'Venta', 'Ajuste', 'Devolucion', 'ProduccionEntrada', 'ProduccionSalida'))`
   - Índice existente: `inventario_movimientos_busqueda_idx (sucursal_id, producto_id, created_at DESC)`.
5. **Auditoría (`bitacora`):**
   - Registra `usuario_uid`, `usuario_nombre`, `rol`, `sucursal_id`, `modulo`, `accion`, `entidad`, `entidad_id`, `descripcion`, `resultado`, `datos_anteriores` (`jsonb`), `datos_nuevos` (`jsonb`), `ruta`, `ip` y `fecha_hora`.

### 1.3 Funcionalidades similares existentes y brechas detectadas
Actualmente existen **dos mecanismos** relacionados, ninguno de los cuales cubre por completo el flujo centralizado solicitado:

| Funcionalidad actual | Ubicación | Qué ya resuelve | Limitaciones frente al requerimiento |
|---|---|---|---|
| **Ajuste individual por producto** | `GET/POST /productos/{id}/inventario` (`ProductosController`, `Inventario.cshtml`, `ProductosRepository.AjustarExistenciaAsync`) | Bloqueo `Serializable` (`productos` → `inventario_existencias`), impide stock negativo, inserta en `inventario_movimientos` (`Tipo = 'Ajuste'`) y registra en `bitacora`. | 1) No tiene acceso propio en menú ni buscador integrado (obliga a ir al catálogo producto por producto).<br>2) Usa un solo campo numérico con signo (`5` o `-2`) sin selector explícito **Entrada / Salida** ni previsualización de saldo resultante.<br>3) Carece de token de idempotencia (`operacion_id`) contra doble clic/reenvío.<br>4) No persiste `existencia_anterior` ni `existencia_posterior` en `inventario_movimientos`.<br>5) No valida `p.Activo` en el repositorio .NET.<br>6) El historial muestra solo 50 filas de ese producto, sin usuario responsable ni filtros por fecha/tipo/producto. |
| **Tomas físicas de inventario** | `/inventario/tomas` (`TomasInventarioController`, `TomasInventarioRepository`) | Conteo físico masivo por hoja tipo Excel y aplicación transaccional de diferencias (`Referencia = 'TOMA:<id>'`). | Diseñado para arqueos/conteos integrales de catálogo o categoría; no sustituye el registro ágil de entradas/salidas puntuales (mermas inmediatas, roturas, correcciones documentadas) ni ofrece consulta filtrable de ajustes. |

---

## 2. Viabilidad de la implementación

**Dictamen: Altamente viable, compatible y sin impacto destructivo.**

La arquitectura actual ya posee las entidades, bloqueos transaccionales, estilos visuales y tabla de kardex necesarios. El módulo puede implementarse de forma **100 % aditiva**:
1. Reutilizando la tabla `inventario_existencias` e `inventario_movimientos` (manteniendo `tipo = 'Ajuste'` con `cantidad > 0` para **Entrada** y `cantidad < 0` para **Salida**, respetando `inventario_movimientos_tipo_check`).
2. Agregando únicamente tres columnas anulables (`existencia_anterior`, `existencia_posterior`, `operacion_id`) e índices no disruptivos en `inventario_movimientos` para soportar trazabilidad exacta de saldos en el historial e idempotencia ante reenvíos.
3. Conservando intactos todos los movimientos históricos previos y manteniendo operativo el acceso `/productos/{id}/inventario` existente (redirigiendo o compartiendo exactamente la misma regla de dominio para evitar lógica duplicada).

---

## 3. Análisis técnico de permisos, concurrencia e impacto en otros módulos

### 3.1 Permisos y alcance por rol
En consonancia con `ProductosController` y `TomasInventarioController`:
- **`superadmin`**: Acceso completo. Al registrar un ajuste debe seleccionar una sucursal activa concreta (nunca `"all"`). En el historial de ajustes puede filtrar una sucursal específica o `"all"` (todas las sucursales).
- **`admin`**: Acceso restringido estrictamente a la sucursal de su sesión (`claim "sucursal_id"`). Backend ignora o rechaza con `403 Forbid` cualquier intento de consultar o ajustar otra sucursal.
- **`viewer` (cajero) y `cocina`**: Sin acceso (`403 Forbid`). Los cajeros no realizan ajustes manuales de inventario.

### 3.2 Integridad transaccional, concurrencia e idempotencia
- **Orden de bloqueo obligatorio:** Todo ajuste debe ejecutarse en una transacción con `IsolationLevel.Serializable` bloqueando primero `SELECT * FROM productos WHERE id = @id FOR UPDATE` y después `SELECT * FROM inventario_existencias WHERE sucursal_id = @branch AND producto_id = @id FOR UPDATE`. Este es exactamente el mismo orden usado por `PosRepository`, `ProductosRepository` y `TomasInventarioRepository`, evitando interbloqueos (*deadlocks*) durante ventas simultáneas en caja y serializando el caso en que aún no exista fila en `inventario_existencias`.
- **Prevención de duplicados (idempotencia):** El formulario generará un `OperacionId` (`Guid`) único por captura. Antes de aplicar el cambio (y respaldado por un índice `UNIQUE` parcial sobre `operacion_id`), si `operacion_id` ya existe en `inventario_movimientos`, el sistema no volverá a sumar ni restar existencias.
- **Precisión decimal y validaciones:**
  - Cantidades con precisión `numeric(14,3)` (positivas mayores a `0`, máximo `99,999,999,999.999`, hasta 3 decimales, parseadas con `CultureInfo.InvariantCulture` aceptando `.` o `,`).
  - En salidas (`delta < 0`), si `existencia_actual - cantidad < 0`, la operación se rechaza antes de modificar datos.
  - Solo se permiten ajustes sobre productos **activos** (`productos.activo = true`) en **sucursales activas** (`sucursales.activo = true`).
  - **Regla sobre productos preparados (`Transformado`):** Si un producto `Transformado` tiene receta activa con `modo_consumo = 'venta'`, el POS descuenta sus **insumos** al vender y no la existencia del plato preparado (`PosRepository.cs`, `HomeDashboardRepository.cs:40`). La interfaz advertirá claramente esta condición al seleccionarlo para evitar confusiones operativas (permitiendo ajustar normalmente `Insumo`, `NoTransformado` y `Transformado` con `modo_consumo = 'produccion'`).

### 3.3 Evaluación de impacto transversal
- **Ventas POS (`PosRepository`):** Sin incompatibilidades. Las entradas habilitan disponibilidad inmediata en caja; las salidas actualizan el stock disponible y evitan vender existencias inexistentes sin autorización administrativa.
- **Tomas físicas (`TomasInventarioRepository`):** Si un producto participa en una toma física `En proceso` en la misma sucursal, actualizar `inventario_existencias` cambia el `xmin` de la fila en PostgreSQL. El módulo de tomas ya detecta ese cambio y marca el renglón como `Recontar`. Adicionalmente, el buscador de Ajustes mostrará un aviso informativo cuando el producto tenga una toma abierta en esa sucursal.
- **Compras y costos (`ComprasRepository`, `HomeDashboardRepository`):**
  - El ajuste manual **no modifica** `productos.costo_unitario` (que pertenece al flujo de compras y fichas de producto).
  - En `inventario_movimientos.costo_unitario` se guardará como referencia informativa el `costo_unitario` vigente del producto al momento del ajuste (mayor o igual a `0`), sin alterar costos históricos de tickets (`pos_venta_items.costo_unitario`).
- **Estado de Resultados, Cierres y Bancos (`ResultadosRepository`, `ReportesRepository`):** Sin impacto contable. Los reportes financieros y la paridad Node/.NET calculan ventas, compras, gastos y pagos desde sus tablas financieras; no suman `inventario_movimientos` como ingreso ni egreso monetario.
- **Backend legado Node (`backend/routes/productos.js`):** Seguirá funcionando sin cambios porque `tipo = 'Ajuste'` se mantiene dentro del `CHECK` actual y las columnas nuevas en `inventario_movimientos` admiten `NULL`.

---

## 4. Propuesta de interfaz y experiencia de usuario

### 4.1 Integración con el diseño actual (sin alterar la identidad visual)
- **Tema y tokens:** Uso exclusivo de las variables de `theme.css` (`--brand`, `--brand-soft`, `--brand-border`, `--surface`, `--surface-soft`, `--ink`, `--ink-muted`, `--line`, `--ok`, `--danger`, `--warn`). *Nota verificada:* el sistema opera únicamente en **tema claro** con barra lateral oscura (`theme.css` línea 1); no existe modo oscuro global.
- **Ubicación en navegación:**
  1. **Menú lateral (`_Layout.cshtml`):** Nuevo ítem **«Ajustes de inventario»** (`/inventario/ajustes`) dentro del grupo desplegable **`PRODUCTOS Y VENTA`**, debajo de `Productos e inventario` (y activación automática de `openProducts` cuando la ruta inicie con `/inventario/`).
  2. **Pestañas de catálogo (`Views/Productos/Index.cshtml`):** Enlace rápido **«Ajustes de inventario»** junto a `Tomas físicas y diferencias` y `Control de inventario`.
  3. **Búsqueda global `Ctrl+K` (`module-search.js`):** Alias para `/inventario/ajustes` (`ajustes inventario entradas salidas mermas existencias kardex stock`).

### 4.2 Estructura de la pantalla `/inventario/ajustes`
Siguiendo la densidad compacta de `admin-modules.css`, `admin-density.css`, `compras-gastos.css` y el selector buscable de `products-catalog.css`:

1. **Encabezado (`admin-module-heading`):**
   - Eyebrow `CATÁLOGO · INVENTARIO`, título `Ajustes de inventario`, descripción breve y acciones secundarias hacia `Control de inventario` y `Tomas físicas`.
2. **Bloque superior — Tarjeta «Registrar ajuste manual» (`.cg-section-card`):**
   - **Paso 1 — Sucursal:** `<select>` nativo para `superadmin`; campo informativo fijo con el nombre de su sucursal para `admin`.
   - **Paso 2 — Buscador dinámico de producto:** Componente estilo `.ingredient-picker` (`.ingredient-search` + lista desplegable `.ingredient-options`) alimentado dinámicamente mientras el usuario escribe (`debounce` de 180 ms sobre `GET /inventario/ajustes/productos?sucursalId=...&q=...` o precarga ligera de activos de la sucursal), buscando por **nombre**, **código/SKU (`codigo`)** y **código de barras (`codigo_barras`)**, con navegación por teclado (`↑`, `↓`, `Enter`, `Escape`).
   - **Paso 3 — Resumen del producto seleccionado:** Panel compacto que muestra al instante:
     - Nombre, código/SKU y categoría/tipo (`Directo`, `Preparado`, `Insumo`).
     - **Existencia actual** en la sucursal seleccionada y **Unidad de medida**.
     - Aviso contextual si el producto tiene una toma física abierta o si es preparado de consumo en venta.
   - **Paso 4 — Datos del movimiento:**
     - **Tipo de movimiento:** Selector claro entre **Entrada (+ incrementar existencias)** y **Salida (− disminuir existencias)**.
     - **Cantidad a ajustar:** `<input type="number" min="0.001" step="0.001">` acompañado de la unidad de medida del producto.
     - **Motivo u observación:** `<textarea maxlength="300" required>` (ej. merma, producto dañado, ajuste de recepción, sobrante verificado).
   - **Paso 5 — Previsualización antes de confirmar:**
     - Recuadro de cálculo inmediato con cifras tabulares:
       `Existencia actual` → `Ajuste (+ / −)` → **`Existencia resultante`**.
     - Si es una salida mayor a la existencia actual, muestra alerta semántica en rojo (`--danger`) y deshabilita la confirmación.
   - **Paso 6 — Confirmación segura (`<dialog>` nativo):**
     - Al pulsar **Revisar y confirmar ajuste**, se abre un `<dialog>` nativo (`admin-module-dialog`) con el resumen exacto de la operación antes de ejecutar el `POST` con antiforgery token y `OperacionId`, deshabilitando el botón durante el envío (`aria-busy="true"`) para impedir clics repetidos.
3. **Bloque inferior — Tarjeta «Historial de ajustes» (`.cg-section-card`):**
   - **Barra de filtros GET (`admin-module-filter`):**
     - `Desde` y `Hasta` (`input type="date"` nativos, máximo hoy en Guatemala `UTC-6`, por defecto el mes en curso).
     - `Sucursal` (visible como selector para `superadmin`).
     - `Tipo de movimiento`: `Todos`, `Entradas (+)`, `Salidas (−)`.
     - `Producto`: campo de búsqueda por nombre, código o SKU.
     - Botones `Consultar` y enlace `Restablecer`.
   - **Tabla responsive (`admin-module-table`):**
     - Columnas: **Fecha y hora** (`dd/MM/yyyy HH:mm`), **Producto** (nombre + código/SKU), **Sucursal** (cuando aplica alcance global o siempre visible de forma compacta), **Tipo** (badge verde `Entrada` / rojo `Salida`, indicando subtítulo si proviene de `Toma física` o `Edición de compra`), **Cantidad** (`+0.###` / `-0.###` + unidad), **Existencia anterior**, **Existencia posterior**, **Motivo**, **Usuario responsable**.
     - Paginación ligera por página (`page`) para mantener tiempos de respuesta rápidos incluso con miles de registros históricos.

```mermaid
flowchart LR
    A["Seleccionar sucursal (si superadmin)"] --> B["Buscar producto (nombre / SKU / código de barras)"]
    B --> C["Mostrar existencia actual y unidad"]
    C --> D["Elegir Entrada (+) o Salida (−), cantidad y motivo"]
    D --> E["Previsualizar existencia actual vs resultante"]
    E --> F["Confirmar en diálogo nativo (con OperacionId)"]
    F --> G["Transacción Serializable: actualizar stock + kardex + bitácora"]
    G --> H["Refrescar saldo y mostrar registro en Historial de ajustes"]
```

---

## 5. Componentes reutilizables identificados

| Capa | Componente existente | Cómo se reutilizará |
|---|---|---|
| **Infraestructura / Dominio** | Patrón de bloqueo en `ProductosRepository.AjustarExistenciaAsync` y `TomasInventarioRepository` | Mismo orden de bloqueo (`productos FOR UPDATE` → `inventario_existencias FOR UPDATE`) en `IsolationLevel.Serializable` y auditoría en `Bitacora`. |
| **Aplicación** | `GestionarProductos.SucursalesAsync` y utilidades de fecha Guatemala (`UTC-6`) | Resolución y validación de sucursales activas y rangos de fecha operativos. |
| **Estilos CSS** | `theme.css`, `admin-modules.css`, `admin-density.css`, `compras-gastos.css`, `products-catalog.css` | Clases `.admin-module`, `.admin-module-heading`, `.cg-section-card`, `.admin-module-filter`, `.admin-module-table`, `.ingredient-picker` y `<dialog>` nativo, más una hoja mínima específica `inventario-ajustes.css` solo para el recuadro de vista previa `Actual → Resultante` y badges de Entrada/Salida. |
| **JavaScript** | Patrón combobox accesible de `product-editor.js` (`fold`, navegación `ArrowUp`/`ArrowDown`/`Enter`/`Escape`) y `notice-dialog.js` | Buscador dinámico con resaltado de existencias, cálculo reactivo de existencia resultante y modal de confirmación con bloqueo de doble envío. |

---

## 6. Cambios necesarios en la base de datos

Se creará una única migración SQL **aditiva, idempotente y compatible hacia atrás**:
- **Archivo:** `backend/db/migrations/056_ajustes_inventario_historial.sql`
- **Operaciones DDL:**
  1. `ALTER TABLE inventario_movimientos ADD COLUMN IF NOT EXISTS existencia_anterior NUMERIC(14,3);`
  2. `ALTER TABLE inventario_movimientos ADD COLUMN IF NOT EXISTS existencia_posterior NUMERIC(14,3);`
  3. `ALTER TABLE inventario_movimientos ADD COLUMN IF NOT EXISTS operacion_id TEXT;`
  4. Restricción de no negatividad en saldos nuevos (validando con `DO $$ ... IF NOT EXISTS` para que la migración sea repetible):
     `CHECK (existencia_posterior IS NULL OR existencia_posterior >= 0)`
  5. Índice único parcial de idempotencia:
     `CREATE UNIQUE INDEX IF NOT EXISTS inventario_movimientos_operacion_id_uq ON inventario_movimientos (operacion_id) WHERE operacion_id IS NOT NULL;`
  6. Índice parcial de lectura para el historial de ajustes por sucursal y fecha:
     `CREATE INDEX IF NOT EXISTS inventario_movimientos_ajustes_fecha_idx ON inventario_movimientos (sucursal_id, created_at DESC) WHERE tipo = 'Ajuste';`

**Garantía de preservación de datos históricos:**
- Ningún registro existente en `inventario_movimientos`, `inventario_existencias` ni `bitacora` se elimina, trunca ni recalcula artificialmente.
- Los ajustes anteriores a la migración conservarán `existencia_anterior = NULL` y `existencia_posterior = NULL`, mostrándose con `—` en esas dos columnas sin errores de lectura ni datos inventados.
- Todos los ajustes nuevos (tanto desde `/inventario/ajustes`, como desde `/productos/{id}/inventario` y cierres de `/inventario/tomas`) poblarán `existencia_anterior` y `existencia_posterior`.

---

## 7. Archivos que deberán crearse o modificarse

### Archivos nuevos
1. `backend/db/migrations/056_ajustes_inventario_historial.sql` — Migración aditiva e idempotente para saldos antes/después e idempotencia `operacion_id`.
2. `backend-dotnet/ControlOperativo.Application/Abstractions/IAjustesInventarioRepository.cs` — Contratos, DTOs (`ProductoAjusteOpcion`, `RegistrarAjusteCommand`, `ResultadoAjusteInventario`, `FiltroHistorialAjustes`, `AjusteInventarioItem`) y reglas puras de validación/cálculo (`ReglasAjusteInventario`).
3. `backend-dotnet/ControlOperativo.Infrastructure/Persistence/AjustesInventarioRepository.cs` — Búsqueda dinámica de productos con stock por sucursal, escritura transaccional `Serializable` con `operacion_id` + kardex + bitácora, y consulta paginada/filtrada del historial con `LEFT JOIN usuarios` y `sucursales`.
4. `backend-dotnet/ControlOperativo.Web/Controllers/AjustesInventarioController.cs` — Rutas `GET /inventario/ajustes` (pantalla + historial filtrado), `GET /inventario/ajustes/productos` (JSON para buscador dinámico por nombre/SKU/código de barras y existencias de la sucursal) y `POST /inventario/ajustes` (registro validado con antiforgery).
5. `backend-dotnet/ControlOperativo.Web/Models/AjustesInventarioViewModels.cs` — ViewModels de pantalla, filtros y formulario de captura.
6. `backend-dotnet/ControlOperativo.Web/Views/AjustesInventario/Index.cshtml` — Vista Razor con captura guiada, vista previa `Actual → Resultante`, modal `<dialog>` de confirmación e historial filtrable.
7. `backend-dotnet/ControlOperativo.Web/wwwroot/inventario-ajustes.js` — Lógica cliente del buscador dinámico, vista previa reactiva, confirmación modal y prevención de doble envío.
8. `backend-dotnet/ControlOperativo.Web/wwwroot/inventario-ajustes.css` — Estilos puntuales alineados a `theme.css` para el comparador de existencias y etiquetas Entrada/Salida.
9. `backend-dotnet/ControlOperativo.Checks/AjustesInventarioChecks.cs` — Pruebas automatizadas unitarias y de integración en base aislada (`*_ajustes_test`).

### Archivos existentes a modificar (de forma acotada y compatible)
1. `backend-dotnet/ControlOperativo.Domain/Entities/InventarioMovimiento.cs` (o el archivo de entidad donde reside `InventarioMovimiento`) y `backend-dotnet/ControlOperativo.Infrastructure/Persistence/ControlOperativoDbContext.cs` — Mapear las 3 propiedades opcionales (`ExistenciaAnterior`, `ExistenciaPosterior`, `OperacionId`) y agregar `"OperacionId"` (ya cubierto por sufijo `Id`, verificado).
2. `backend-dotnet/ControlOperativo.Infrastructure/Persistence/ProductosRepository.cs` y `TomasInventarioRepository.cs` — Poblar `ExistenciaAnterior` y `ExistenciaPosterior` cuando se generen movimientos `Ajuste` desde las rutas existentes para mantener consistencia total en el historial, y exigir `p.Activo` en `ProductosRepository.AjustarExistenciaAsync`.
3. `backend-dotnet/ControlOperativo.Web/Program.cs` — Registrar `IAjustesInventarioRepository` / caso de uso en el contenedor DI.
4. `backend-dotnet/ControlOperativo.Web/Views/Shared/_Layout.cshtml` — Agregar enlace **«Ajustes de inventario»** en `PRODUCTOS Y VENTA` y mantener abierto el grupo en rutas `/inventario/*`.
5. `backend-dotnet/ControlOperativo.Web/Views/Productos/Index.cshtml` — Agregar pestaña/acceso directo a **«Ajustes de inventario»**.
6. `backend-dotnet/ControlOperativo.Web/wwwroot/module-search.js` — Agregar sinónimos de búsqueda para `/inventario/ajustes`.
7. `backend-dotnet/ControlOperativo.Checks/Program.cs` — Conectar la ejecución de `AjustesInventarioChecks` (reglas en memoria dentro de la corrida estándar y prueba SQL aislada bajo bandera `--ajustes-inventario`).
8. Documentación del repositorio (`backend-dotnet/README.md` y `UX-CONTRACT.md`) — Documentar ruta, alcance y reglas del módulo conforme a `AGENTS.md`.

---

## 8. Etapas de implementación propuestas

1. **Etapa 1 — Esquema y Dominio:**
   - Crear `056_ajustes_inventario_historial.sql` y mapear las propiedades opcionales en `InventarioMovimiento` y `ControlOperativoDbContext`.
   - Implementar `ReglasAjusteInventario` en `ControlOperativo.Application` (cálculo exacto Entrada/Salida, precisión de 3 decimales, bloqueo de negativos y autorización por sucursal/rol).
2. **Etapa 2 — Persistencia e Integración con Kardex y Bitácora:**
   - Implementar `AjustesInventarioRepository` con búsqueda por `nombre`, `codigo` y `codigo_barras`, transacción `Serializable`, idempotencia por `operacion_id`, registro en `inventario_movimientos` y `bitacora`, y consulta paginada del historial.
   - Alinear `ProductosRepository.AjustarExistenciaAsync` y `TomasInventarioRepository.FinalizarAsync` para registrar `ExistenciaAnterior` y `ExistenciaPosterior` en nuevos movimientos.
3. **Etapa 3 — Controlador, Interfaz MVC y Navegación:**
   - Implementar `AjustesInventarioController`, `Index.cshtml`, `inventario-ajustes.js` e `inventario-ajustes.css`.
   - Integrar accesos en `_Layout.cshtml`, `Views/Productos/Index.cshtml` y `module-search.js`.
4. **Etapa 4 — Verificación automatizada y validación en entorno aislado:**
   - Implementar y ejecutar `AjustesInventarioChecks` (unitarios sin BD + integración en base temporal `*_ajustes_test`), suite completa de `ControlOperativo.Checks`, `--pos-fixture` si se dispone de base temporal y pruebas en navegador local.

---

## 9. Riesgos, mitigaciones y resguardo de producción (`preservar-datos-produccion`)

| Riesgo identificado | Solución / Mitigación |
|---|---|
| **Doble descuento o doble entrada por reintentos de red o doble clic** | Uso de `OperacionId` único generado al abrir el formulario + índice `UNIQUE` parcial en PostgreSQL + deshabilitación del botón de confirmación durante el envío. |
| **Saldos negativos o condición de carrera con ventas en POS** | Transacción `Serializable` bloqueando `productos FOR UPDATE` seguido de `inventario_existencias FOR UPDATE` (mismo orden que POS) y validación `antes + delta >= 0` dentro del bloqueo. |
| **Diferencias de formato decimal por configuración regional (`es-GT` / `es-ES` / `en-US`)** | Recepción del valor como texto normalizado (`,` → `.`) y parseo explícito con `CultureInfo.InvariantCulture`, rechazando más de 3 decimales o valores `<= 0`. |
| **Colisión con una toma física abierta (`En proceso`)** | Aviso visible en la ficha del producto antes de confirmar; a nivel de base de datos, el cambio de `xmin` en `inventario_existencias` ya obliga de forma segura a `Recontar` ese producto en la toma física abierta. |
| **Incompatibilidad con movimientos históricos o con el backend Node legado** | Mantener `tipo = 'Ajuste'` (diferenciando Entrada/Salida por el signo de `cantidad`) y declarar anulables las nuevas columnas (`existencia_anterior`, `existencia_posterior`, `operacion_id`), sin alterar restricciones existentes. |
| **Despliegue automático no deseado en producción** | Recordatorio explícito: hacer `push` a `main` dispara `.github/workflows/deploy-rest.yml` hacia `rest.sistemi.com.gt`. El desarrollo debe validarse localmente o en rama/PR antes de autorizar cualquier integración a `main`. |
| **Respaldo y reversión en producción** | `deploy/rest/deploy.sh` ejecuta `backup-db.sh` antes de migrar, pero **desde este entorno local no se ha comprobado el estado actual de `/home/deploy/rest/backups/` ni la restauración de un respaldo productivo real**. Antes de desplegar en producción debe verificarse que exista un dump reciente y legible. En caso de requerir reversión del código tras desplegar, el plan seguro es **revertir únicamente la versión de la aplicación conservando las columnas nuevas y los movimientos ya registrados**, nunca restaurar un respaldo antiguo encima de ventas o cierres posteriores. |

---

## 10. Plan de pruebas funcionales y de regresión

1. **Compilación estricta:**
   - `dotnet build backend-dotnet/ControlOperativo.sln --nologo` (`0` errores, `0` advertencias).
2. **Pruebas automatizadas sin base operativa (`ControlOperativo.Checks`):**
   - Validación de `ReglasAjusteInventario`: entradas enteras y decimales (hasta 3 decimales), salidas válidas, rechazo de `0`, negativos, `> 3` decimales, motivo vacío y salidas que exceden existencia.
   - Permisos: rechazo `UnauthorizedAccessException` / `403` para rol `viewer`, `cocina` y `admin` intentando ajustar otra sucursal o `sucursalId = "all"`.
   - Filtros de historial: inversión de fechas (`desde > hasta`), filtro por Entrada (`> 0`) vs Salida (`< 0`), búsqueda por nombre/SKU y compatibilidad con filas históricas donde `existencia_anterior` / `existencia_posterior` son `NULL`.
3. **Pruebas de integración en PostgreSQL aislado (`--ajustes-inventario` en base `*_ajustes_test`):**
   - Repetibilidad de `056_ajustes_inventario_historial.sql` (ejecución doble sin error).
   - Entrada sobre producto sin fila previa en `inventario_existencias` (`0 → +cantidad`).
   - Salida sobre producto sin fila previa o con stock insuficiente (rechazo total sin escribir en kardex ni bitácora).
   - Idempotencia: envío duplicado del mismo `OperacionId` aplica el cambio **una sola vez**.
   - Verificación de `existencia_anterior`, `existencia_posterior`, `actor_uid` y evento en `bitacora`.
   - Compatibilidad de lectura sobre un movimiento histórico insertado con `existencia_anterior = NULL` y `existencia_posterior = NULL`.
4. **Regresión integral del sistema:**
   - Ejecución completa de `dotnet run --project backend-dotnet/ControlOperativo.Checks` y `--conteo-inventario` para confirmar cero regresiones en reportes, recetas, comprobantes, POS y tomas físicas.
