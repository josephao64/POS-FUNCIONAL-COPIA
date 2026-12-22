# Informe de Auditoría Técnica y Funcional — Módulo de Ajustes de Inventario

- **Fecha de auditoría:** 25/11/2026
- **Documento de referencia:** `PLAN_AJUSTE_INVENTARIO.md`, `AGENTS.md`, `DESIGN.md`, `UX-CONTRACT.md` y skill `preservar-datos-produccion`
- **Alcance auditado:** Migración `056_ajustes_inventario_historial.sql`, `IAjustesInventarioRepository.cs`, `AjustesInventarioRepository.cs`, `AjustesInventarioController.cs`, `AjustesInventarioViewModels.cs`, `Views/AjustesInventario/Index.cshtml`, `inventario-ajustes.css`, `inventario-ajustes.js`, `ProductosRepository.cs`, `TomasInventarioRepository.cs`, `_Layout.cshtml`, `Views/Productos/Index.cshtml`, `module-search.js` y `AjustesInventarioChecks.cs`.
- **Estado del código durante la auditoría:** Sin modificaciones sobre el código fuente ni sobre la base operativa local (`taqueria`). Todas las pruebas destructivas, de concurrencia y de regresión se ejecutaron sobre bases efímeras aisladas (`qa_audit_ajustes_test`) eliminadas al finalizar.

---

## 1. Resumen ejecutivo

La implementación cumple la arquitectura en capas del monolito .NET 10, protege la integridad contable mediante transacciones `Serializable` con el mismo orden de bloqueo que el POS (`productos FOR UPDATE` → `inventario_existencias FOR UPDATE`), mantiene intacta la compatibilidad con el historial previo y con el backend Node legado, y supera las suites de regresión de ventas POS, compras, gastos, cierres de caja, Estado de Resultados, recetas y tomas físicas.

Sin embargo, la auditoría profunda de código y pruebas adversarias identificó **9 hallazgos** (**0 Críticos**, **2 Altos**, **4 Medios**, **3 Bajos**) que no son evidentes con solo compilar o probar el «camino feliz»:

- **0 Críticos:** No existen vulnerabilidades de inyección SQL, escalación de privilegios entre sucursales, saldos negativos, corrupción de kardex ni alteración de costos o reportes financieros.
- **2 Altos (`H-01`, `H-02`):**
  1. La verificación de idempotencia por `OperacionId` no comprueba que el producto, sucursal y cantidad coincidan con el movimiento original (riesgo de falso positivo silencioso si se reutiliza un formulario en caché / botón *Atrás* del navegador).
  2. Cuando el `POST` falla en servidor (por ejemplo, por salida mayor al stock actualizado o por contención `40001 SerializationFailure` con una venta simultánea en POS), la vista re-renderizada busca el texto combinado `"NOMBRE (CODIGO)"` y pierde la selección del producto en JavaScript, impidiendo reintentar sin volver a buscar manualmente.
- **4 Medios (`H-03` a `H-06`):** Sensibilidad a tildes y `Take(40)` previo al ordenamiento por SKU exacto en el buscador; ruta antigua `/productos/{id}/inventario` sin `OperacionId` ni validación de tope numérico; visualización de UUID crudo en reversiones de compra y doble `COUNT(*)` en historial; falta de actualización de `UX-CONTRACT.md` y botón sin degradación sin JS.
- **3 Bajos (`H-07` a `H-09`):** Colores hexadecimales fijos y alturas de `44px` vs `38px` en `inventario-ajustes.css`; falta de manejo de `res.redirected` (sesión expirada) y retorno de foco en `<dialog>`; y restricción SQL opcional `existencia_posterior = existencia_anterior + cantidad`.

**Veredicto general:** **APTO CONDICIONADO — NO DESPLEGAR A PRODUCCIÓN TODAVÍA.** Se recomienda corregir primero los hallazgos **Altos (`H-01` y `H-02`)** y **Medios (`H-03` a `H-06`)** antes de integrar a `main` (recordando que `push` a `main` dispara despliegue automático en `rest.sistemi.com.gt`).

---

## 2. Cumplimiento del plan original (`PLAN_AJUSTE_INVENTARIO.md`)

| Requisito aprobado en el plan | Estado | Observaciones verificadas |
|---|---|---|
| Buscador dinámico por nombre, código/SKU y código de barras | **Parcial (con observaciones)** | Busca en tiempo real por `Nombre`, `Codigo` y `CodigoBarras`, pero no ignora tildes (`"azucar"` no halla `"AZÚCAR"`) y aplica `Take(40)` antes de priorizar SKU exacto (`H-03`). |
| Mostrar existencias actuales y unidad al seleccionar producto | **Cumple** | Muestra existencia en la sucursal activa, unidad, categoría, tipo y alertas de toma abierta o receta de venta. |
| Selección de sucursal según estructura actual | **Cumple** | Selector activo para `superadmin`; sucursal fija e inmutable validada en backend para `admin`. (Confirmado: no existen bodegas separadas en el sistema). |
| Selector Entrada / Salida + cantidad + motivo | **Cumple** | Selector explícito `+ Entrada` / `− Salida`, decimales hasta 3 posiciones y motivo obligatorio (1–300 caracteres). |
| Vista previa `Existencia actual → Existencia resultante` y confirmación | **Parcial (con observaciones)** | Funciona correctamente en captura inicial; tras un error de servidor al enviar, se pierde el estado seleccionado en JS (`H-02`). |
| Prevención de duplicados e inconsistencias | **Parcial (con observaciones)** | Evita duplicar el mismo envío (`OperacionId` + índice `UNIQUE`), pero no valida equivalencia de parámetros en reenvíos con distinto producto/cantidad (`H-01`). |
| Integración con kardex (`inventario_movimientos`) y `bitacora` | **Cumple** | Transacción `Serializable`, respeta `tipo = 'Ajuste'` y `CHECK` existentes, registra `existencia_anterior`, `existencia_posterior` y evento en `bitacora`. |
| Historial con fecha/hora, producto, tipo, cantidad, antes/después, sucursal, motivo y usuario + filtros | **Cumple (con mejora menor)** | Todos los campos y filtros (`desde`, `hasta`, `sucursalId`, `tipo`, `q`) operan; reversiones de compras editadas muestran el UUID de la compra como subtítulo de origen (`H-05`). |
| Migración `056_ajustes_inventario_historial.sql` aditiva y compatible con históricos | **Cumple** | Probada doble ejecución idempotente y lectura de históricos con `NULL` sin errores. |
| Actualización documental (`backend-dotnet/README.md` y `UX-CONTRACT.md`) | **Incompleto** | Se actualizó `backend-dotnet/README.md`, pero se omitió actualizar `UX-CONTRACT.md` (`H-06`). |

---

## 3. Resultados de las pruebas ejecutadas

Todas las pruebas siguientes **fueron ejecutadas realmente** durante esta auditoría:

| ID | Prueba ejecutada | Entorno / Método | Resultado | Evidencia obtenida |
|---|---|---|---|---|
| **P-01** | Compilación completa de la solución .NET 10 | `dotnet build ControlOperativo.sln --nologo` | **EXITOSA** | `0 Advertencia(s), 0 Errores`. |
| **P-02** | Entradas válidas (enteras, decimales de 3 dígitos y producto sin fila previa en `inventario_existencias`) | `--ajustes-inventario` en base aislada `qa_aj_ajustes_test` | **EXITOSA** | `0 → 5.250 KG`, `existencia_anterior = 0`, `existencia_posterior = 5.250`, registro en kardex y bitácora. |
| **P-03** | Salidas válidas y descuento exacto | `--ajustes-inventario` en `qa_aj_ajustes_test` | **EXITOSA** | `5.250 → 3.000 KG`, `cantidad = -2.250`, `existencia_anterior = 5.250`, `existencia_posterior = 3.000`. |
| **P-04** | Cantidades inválidas (`0`, `-5`, `1.2345` con 4 decimales) | Unitarias + `POST /inventario/ajustes` en vivo (`audit-http-security.cjs`) | **EXITOSA** | Rechazadas con HTTP `200` (vista con error `Ingresa una cantidad mayor a cero con hasta tres decimales.`), sin escribir en BD. |
| **P-05** | Salida superior a existencias disponibles (`999999` sobre stock menor) | PostgreSQL aislado + `POST /inventario/ajustes` en vivo | **EXITOSA** | Rechazada con `La salida excede la existencia actual. No se permiten existencias negativas.`; saldo intacto. |
| **P-06** | Producto inexistente (`producto-inexistente-9999`) e inactivo (`activo = false`) | PostgreSQL aislado + `POST /inventario/ajustes` en vivo | **EXITOSA** | Rechazado con `El producto seleccionado no existe o está inactivo.`. |
| **P-07** | Búsqueda de producto con tilde escribiendo sin tilde (`"azucar"` vs `"AZÚCAR MORENA"`, `SKU-099`) | PostgreSQL aislado (`audit-db-part2.cjs`) | **FALLO DETECTADO (`H-03`)** | `AUDIT_ACCENT_ONLY_NAME: matches=0` (PostgreSQL `ILIKE` no ignora tildes). |
| **P-08** | 6 movimientos de salida simultáneos (`6 × -3.000` sobre stock `10.000` bajo `SERIALIZABLE`) | PostgreSQL aislado (`audit-db-concurrency.cjs`) | **INTEGRIDAD OK / UX MEJORABLE (`H-02`)** | `succeeded=1`, `failedCodes=["40001",x5]`, `stock=7.000`, `sumKardex=7.000`, `exactMatch=true`. Cero corrupción, pero los contendientes reciben `40001` que activa `H-02` al recargar el formulario. |
| **P-09** | Doble confirmación con mismo `OperacionId` | `--ajustes-inventario` en `qa_aj_ajustes_test` | **PARCIAL (`H-01`)** | Mismo payload no duplica (`Duplicado = true`, stock permanece en `5.250`), pero la revisión de código demostró que no valida coincidencia de producto/cantidad/sucursal. |
| **P-10** | Corte abrupto de conexión TCP a mitad de transacción antes de `COMMIT` | Destrucción de socket TCP (`dropClient.connection.stream.destroy()`) en `qa_audit_ajustes_test` | **EXITOSA** | `AUDIT_TCP_DROP_ROLLBACK: before=15.000, after=15.000, atomic=true`. Rollback completo en PostgreSQL. |
| **P-11** | Accesos sin autorización (anónimo, sin CSRF token, `admin` cruzando a otra sucursal, rol `viewer`) | `audit-http-security.cjs` + `AjustesInventarioChecks` | **EXITOSA** | Anónimo → `302` a `/cuenta/ingresar`; POST sin CSRF → `400`; `admin` hacia `los-esquite` → `302` a `/cuenta/denegado`; `viewer` → `UnauthorizedAccessException` / `403`. |
| **P-12** | Regresión integral de Ventas POS, Compras, Gastos, Cierres, Resultados, Tomas Físicas y Recetas Node/.NET con migración `056` | `ControlOperativo.Checks`, `--pos-fixture`, `--conteo-inventario` y `npm run test:recetas` sobre `qa_audit_ajustes_test` | **EXITOSA** | 100 % de pruebas en verde: conciliación contable `Q 30.00 - Q 11.00 = Q 19.00`, ventas simultáneas POS, compras a crédito, tomas físicas y 9 pruebas de recetas en Node legado. |

### Pruebas que no pudieron ejecutarse y motivo
1. **Verificación de respaldos reales y prueba de restauración del servidor productivo (`rest.sistemi.com.gt`):** No ejecutada porque desde este entorno local no se tiene acceso autorizado ni mandato para conectarse por SSH a `/home/deploy/rest/backups/`.
2. **Pruebas de traslados entre sucursales/bodegas:** No aplican porque el sistema actual no posee tablas ni endpoints de traslados de inventario (verificado en esquema PostgreSQL y código).
3. **Recorrido visual automatizado con navegador headless (Playwright):** No se ejecutó contra la vista de ajustes en esta fase para no insertar movimientos de prueba adicionales sobre la base local `taqueria` durante la auditoría; la validación HTTP y DOM se realizó de forma no mutante contra `http://localhost:5001`.

---

## 4. Hallazgos detallados, evidencias y propuestas de corrección

### H-01 — [ALTO] Idempotencia por `OperacionId` no valida equivalencia de producto, sucursal ni cantidad
- **Archivos y líneas afectados:**
  - `backend-dotnet/ControlOperativo.Infrastructure/Persistence/AjustesInventarioRepository.cs` (líneas `112-115` y `308-328`).
- **Evidencia:**
  En `RegistrarAsync` (líneas `112-115`):
  ```csharp
  var existing = await db.MovimientosInventario.AsNoTracking()
      .SingleOrDefaultAsync(m => m.OperacionId == operacionId, ct);
  if (existing is not null)
      return await BuildDuplicateResultAsync(existing, actor, ct);
  ```
  `BuildDuplicateResultAsync` solo valida el permiso de sucursal del actor, pero **no comprueba** que `existing.SucursalId == datos.SucursalId`, `existing.ProductoId == datos.ProductoId` ni `existing.Cantidad == delta`.
- **Riesgo:** Si el usuario retrocede con el botón *Atrás* del navegador (*bfcache* conservando el `OperacionId` anterior en el DOM oculto) y selecciona otro producto o cantidad, el sistema responderá con banner verde de éxito indicando que el ajuste sobre el primer producto ya estaba registrado, **sin aplicar el nuevo ajuste ni alertar la discrepancia**.
- **Propuesta de corrección:**
  En `BuildDuplicateResultAsync`, comparar `prior.SucursalId == datos.SucursalId && prior.ProductoId == datos.ProductoId && prior.Cantidad == delta`. Si alguno difiere, lanzar `InvalidOperationException("Este formulario ya fue utilizado en un ajuste anterior. Recarga la página e intenta nuevamente.")`, y en el controlador asignar un nuevo `OperacionId = Guid.NewGuid().ToString("D")` al devolver la vista con error.

---

### H-02 — [ALTO] Pérdida del producto seleccionado al re-renderizar el formulario tras un error de servidor o contención `40001`
- **Archivos y líneas afectados:**
  - `backend-dotnet/ControlOperativo.Web/wwwroot/inventario-ajustes.js` (líneas `138`, `219-224` y `368-370`).
  - `backend-dotnet/ControlOperativo.Web/Controllers/AjustesInventarioController.cs` (líneas `179-209`).
  - `backend-dotnet/ControlOperativo.Infrastructure/Persistence/AjustesInventarioRepository.cs` (líneas `108-127`).
- **Evidencia:**
  1. Al elegir un producto con código, `inventario-ajustes.js:138` asigna al input:
     `searchInput.value = item.codigo ? `${item.nombre} (${item.codigo})` : item.nombre;` (ej. `"TOMATE ROMA (SKU-TOM-01)"`).
  2. Si `POST /inventario/ajustes` falla en servidor (por ejemplo, otro usuario o caja POS vendió stock mientras el modal estaba abierto, o ocurrió `40001 SerializationFailure` demostrado en la prueba **P-08**), el controlador re-renderiza `Index.cshtml` con `Formulario.ProductoId = "p1"` y `Formulario.ProductoTexto = "TOMATE ROMA (SKU-TOM-01)"`.
  3. Al cargar la página, `inventario-ajustes.js:369` invoca `triggerSearch("TOMATE ROMA (SKU-TOM-01)", false)`. En `AjustesInventarioRepository.cs:31-34`, ni `p.Nombre` ni `p.Codigo` contienen la cadena combinada `"TOMATE ROMA (SKU-TOM-01)"`, por lo que `BuscarProductosAsync` devuelve `0` filas, `selectedProduct` queda en `null`, `#aj-selected-card` permanece oculto y al intentar confirmar nuevamente aparece `"Busca y selecciona un producto del catálogo"`.
- **Riesgo:** Bloqueo de usabilidad y confusión operativa justo cuando ocurre una validación de concurrencia o de stock insuficiente en servidor; además, un único reintento interno ante `40001 SerializationFailure` en `RegistrarAsync` evitaría fallos innecesarios cuando coincide exactamente con un cobro en POS.
- **Propuesta de corrección:**
  1. En `AjustesInventarioController.Productos` / `IAjustesInventarioRepository`, permitir parámetro opcional `productoId` (o precargar en el `AjustesInventarioPageViewModel` el `ProductoAjusteOpcion` actual cuando `form.ProductoId` viene informado tras un error de `POST` y serializarlo en `data-initial-product` del formulario).
  2. En `AjustesInventarioRepository.RegistrarAsync`, agregar hasta **2 reintentos automáticos breves** (ej. 40–80 ms con limpieza del `ChangeTracker`) exclusivamente cuando PostgreSQL arroje `40001` (`SerializationFailure`), reevaluando la existencia real antes de fallar.

---

### H-03 — [MEDIO] Búsqueda de productos sensible a tildes, sin escape de comodines `ILIKE` y con `Take(40)` previo a priorizar SKU exacto
- **Archivos y líneas afectados:**
  - `backend-dotnet/ControlOperativo.Infrastructure/Persistence/AjustesInventarioRepository.cs` (líneas `26-51`, `72-78` y `265-274`).
- **Evidencia:**
  - **Prueba empírica P-07:** Con el producto `"AZÚCAR MORENA"` (`codigo = 'SKU-099'`), la consulta con `q = "azucar"` devolvió **`0` resultados**.
  - En líneas `37-39`, `.OrderBy(p => p.Nombre).Take(40)` se ejecuta en SQL **antes** del `.OrderByDescending(p => string.Equals(p.Codigo, term, ...))` en memoria (líneas `73-76`). Si más de 40 productos contienen el término en el nombre, el producto con SKU exacto alfabéticamente posterior al lugar 40 nunca llega a memoria.
  - `var pattern = $"%{term}%";` no escapa `\` / `%` / `_` para `ILIKE`.
- **Riesgo:** Operadores que escriben rápido sin tildes (`"limon"`, `"maiz"`, `"jamon"`, `"azucar"`) no encontrarán insumos existentes o pensarán que no están dados de alta.
- **Propuesta de corrección:**
  - Usar `translate(lower(...), 'áéíóúüñ', 'aeiouun')` en SQL o, dado el tamaño acotado del catálogo activo por restaurante, proyectar los campos ligeros de productos activos y filtrar en memoria con normalización Unicode `FormD` (exactamente igual que `product-editor.js`, `module-search.js` e `inventario-tomas.js`), ordenando primero por coincidencia exacta de `Codigo`/`CodigoBarras`, luego prefijo de nombre y luego coincidencia parcial antes de aplicar `.Take(40)`. Aplicar la misma normalización o escape de comodines en `ConsultarHistorialAsync`.

---

### H-04 — [MEDIO] Código duplicado y validaciones asimétricas en la ruta individual existente `/productos/{id}/inventario`
- **Archivos y líneas afectados:**
  - `backend-dotnet/ControlOperativo.Web/Controllers/ProductosController.cs` (líneas `280-293`).
  - `backend-dotnet/ControlOperativo.Infrastructure/Persistence/ProductosRepository.cs` (líneas `234-258`).
- **Evidencia:**
  `ProductosController.Inventario` mantiene su propia implementación paralela (`ProductosRepository.AjustarExistenciaAsync`) en vez de delegar en `GestionarAjustesInventario`:
  - No incluye `OperacionId` (vulnerable a doble clic en esa pantalla individual).
  - En `ProductosController.cs:286-288` no valida el rango máximo de `numeric(14,3)` (`99,999,999,999.999`); enviar un número mayor produce desbordamiento en PostgreSQL (`22003`) sin captura controlada.
  - Registra en bitácora la acción `"Ajustar existencias"` con ruta `"/productos"`, distinta a `"Ajuste de entrada"` / `"Ajuste de salida"` de `AjustesInventarioRepository`.
- **Riesgo:** Dos puntos del sistema escriben ajustes manuales con reglas ligeramente distintas y mantenimiento duplicado.
- **Propuesta de corrección:**
  Unificar la lógica haciendo que `ProductosRepository.AjustarExistenciaAsync` reutilice `ReglasAjusteInventario` (y soporte `OperacionId` en `InventarioViewModel` / `Inventario.cshtml`), o redirigir los enlaces de ajuste del catálogo a `/inventario/ajustes?productoId={id}&sucursalId={sucursalId}` conservando compatibilidad.

---

### H-05 — [MEDIO] Visualización de UUID crudo en reversiones de compra y consultas `COUNT` redundantes en el historial
- **Archivos y líneas afectados:**
  - `backend-dotnet/ControlOperativo.Web/Views/AjustesInventario/Index.cshtml` (líneas `277-281`).
  - `backend-dotnet/ControlOperativo.Infrastructure/Persistence/AjustesInventarioRepository.cs` (líneas `239` y `276-278`).
  - Referencia cruzada: `backend-dotnet/ControlOperativo.Infrastructure/Persistence/ComprasRepository.cs` (línea `144`).
- **Evidencia:**
  1. Cuando se edita una compra de turno (`ComprasRepository.cs:144`), se inserta un `InventarioMovimiento` con `Tipo = "Ajuste"`, `Observacion = "Reversión por edición de factura"` y `Referencia = oldPurchase.Id` (un UUID). En `Index.cshtml:277-281`, como `Referencia` no empieza con `"TOMA:"` ni `"AJUSTE:"` ni está vacía, se imprime el UUID completo debajo del badge `Salida`.
  2. En `AjustesInventarioRepository.cs:276-278`, se ejecutan dos consultas `CountAsync` independientes sobre `baseQuery` antes de la consulta paginada (`3` viajes a PostgreSQL por carga).
- **Riesgo:** Menor claridad visual en auditoría cuando existen ediciones de compras y carga SQL innecesaria al crecer el historial.
- **Propuesta de corrección:**
  1. Clasificar explícitamente el origen en el modelo/vista: `TOMA:*` → `"Toma física"`, `AJUSTE:*` o vacío → `"Ajuste manual"`, y cualquier otro con observación de reversión / UUID → `"Reversión de compra"`, agregando opcionalmente un selector de origen (`Todos`, `Ajustes manuales`, `Tomas físicas`).
  2. Consolidar `total` y `entradas` en una sola consulta `GroupBy(_ => 1)` antes de paginar.

---

### H-06 — [MEDIO] Omisión de actualización en `UX-CONTRACT.md` y botón de envío dependiente de JavaScript
- **Archivos y líneas afectados:**
  - `UX-CONTRACT.md` (no modificado, pese a figurar en la sección 7 de `PLAN_AJUSTE_INVENTARIO.md`).
  - `backend-dotnet/ControlOperativo.Web/Views/AjustesInventario/Index.cshtml` (línea `182`).
  - `backend-dotnet/ControlOperativo.Web/wwwroot/inventario-ajustes.js` (líneas `331-366`).
- **Evidencia:**
  - `UX-CONTRACT.md` no documenta aún el contrato de interfaz de `/inventario/ajustes`.
  - En `Index.cshtml:182`, `#aj-open-confirm` está declarado como `<button type="button">`, por lo que si `inventario-ajustes.js` aún no termina de cargar o falla, el formulario no puede enviarse aunque el controlador MVC soporta `POST` completo con `ModelState`.
- **Riesgo:** Desalineación documental respecto a `AGENTS.md` y ausencia de degradación progresiva estándar MVC.
- **Propuesta de corrección:**
  Documentar la sección «Ajustes de inventario» en `UX-CONTRACT.md` y cambiar `#aj-open-confirm` a `type="submit"`, interceptando el evento `submit` del formulario en `inventario-ajustes.js` para mostrar el `<dialog>` de confirmación cuando aún no ha sido confirmado.

---

### H-07 — [BAJO] Colores hexadecimales fijos, altura de controles (`44px` vs `38px`) y uso de `!important` en CSS
- **Archivos y líneas afectados:**
  - `backend-dotnet/ControlOperativo.Web/wwwroot/inventario-ajustes.css` (líneas `8`, `70`, `91`, `230`, `252`, `259`, `272`, `281-291`, `340`, `362-383`, `425-431`, `463`, `467`, `492-496`, `585`).
- **Evidencia:**
  - `theme.css` línea `5` indica no colocar colores hexadecimales manuales fuera de las variables globales; `inventario-ajustes.css` usa `#25643e`, `#a13030`, `#a53232`, `#9e2d2d`, `#edf2f2`, `#f4f9f9`, `#f8fbfb`.
  - `admin-density.css` y `DESIGN.md` estandarizan controles administrativos en `var(--admin-control-height)` (`38px`), mientras que `inventario-ajustes.css` fija `44px`.
  - Se utilizan declaraciones `!important` en `aj-qty-wrap input` y `.aj-num` que pueden resolverse por especificidad limpia `.admin-panel .admin-module .aj-page ...`.
- **Propuesta de corrección:**
  Sustituir los colores fijos por `var(--ok)`, `var(--danger)`, `var(--line)`, `var(--brand-soft)` / `var(--surface-soft)`, usar `min-height: var(--admin-control-height, 38px)` y reemplazar los `!important` de controles por selectores con el prefijo del shell administrativo.

---

### H-08 — [BAJO] Falta detección de redirección por sesión expirada en `fetchProducts` y retorno de foco al cerrar `<dialog>`
- **Archivos y líneas afectados:**
  - `backend-dotnet/ControlOperativo.Web/wwwroot/inventario-ajustes.js` (líneas `209-212` y `352-357`).
- **Evidencia:**
  - En `fetchProducts` (línea `209`), si la sesión expira tras horas de inactividad, el servidor responde `302` hacia `/cuenta/ingresar` (`200 OK` HTML). Como no se comprueba `if (res.redirected)`, `await res.json()` lanza `SyntaxError` exponiendo un error técnico de parseo en pantalla (a diferencia de `product-catalog.js:51`, que sí comprueba `response.redirected`).
  - Al cerrar `#aj-confirm-dialog` con *Volver a revisar* o `Escape`, no se enfoca explícitamente `openConfirmBtn`, ni se enfoca `confirmSubmitBtn` al abrir el diálogo (`UX-CONTRACT.md` línea `71`).
- **Propuesta de corrección:**
  Verificar `if (res.redirected) throw new Error('Tu sesión expiró. Recarga la página para volver a ingresar.');` en `fetchProducts`, enfocar `confirmSubmitBtn` tras `dialog.showModal()` y devolver el foco a `openConfirmBtn` en el evento `close` del `<dialog>`.

---

### H-09 — [BAJO] Restricción SQL adicional de consistencia aritmética en `inventario_movimientos`
- **Archivos y líneas afectados:**
  - `backend/db/migrations/056_ajustes_inventario_historial.sql` (líneas `6-13`).
- **Evidencia:**
  La migración valida `CHECK (existencia_posterior IS NULL OR existencia_posterior >= 0)`, pero no exige en base de datos que cuando `existencia_anterior` y `existencia_posterior` estén presentes se cumpla `existencia_posterior = existencia_anterior + cantidad`.
- **Riesgo:** Bajo (el repositorio .NET siempre calcula `after = before + delta`), pero agregar el `CHECK` protege la tabla ante scripts futuros o escrituras externas.
- **Propuesta de corrección:**
  En una migración complementaria aditiva (si `056` ya se aplicó en entornos locales), añadir con `NOT VALID` + `VALIDATE CONSTRAINT` la regla `CHECK (existencia_anterior IS NULL OR existencia_posterior IS NULL OR existencia_posterior = existencia_anterior + cantidad)`.

---

## 5. Evaluación de integración transversal

- **Ventas POS (`PosRepository.cs`):** Sin regresiones (comprobado en **P-12**). Comparte el orden exacto de bloqueo `productos` → `inventario_existencias`.
- **Compras y Cuentas por Pagar (`ComprasRepository.cs`):** Sin regresiones (comprobado en **P-12**). Los ajustes no alteran facturas, pagos ni proveedores.
- **Costos y Utilidad Bruta (`HomeDashboardRepository.cs`):** Sin impacto negativo; `productos.costo_unitario` permanece inalterado (comprobado en `--ajustes-inventario` y **P-12**).
- **Kardex y Tomas Físicas (`TomasInventarioRepository.cs`):** Integrados correctamente; un ajuste sobre un producto con toma abierta cambia `xmin` en `inventario_existencias`, activando la protección existente de `Recontar` (y mostrando aviso preventivo en Ajustes).
- **Traslados:** No existen en el sistema actual; no se introdujeron tablas ni supuestos no aprobados.
- **Reportes administrativos y Estado de Resultados (`ReportesController`, `ResultadosRepository`):** 100 % de checks de reportes, exportaciones CSV y conciliación financiera en verde.

---

## 6. Plan de correcciones priorizado

1. **Prioridad 1 — Integridad funcional y recuperación ante errores (Altos: `H-01`, `H-02`):**
   - Validar equivalencia exacta de `SucursalId`, `ProductoId` y `Cantidad` cuando `OperacionId` ya exista en `AjustesInventarioRepository`, regenerando `OperacionId` en errores de validación.
   - Conservar y rehidratar el producto seleccionado (`data-initial-product` / búsqueda por `productoId`) cuando `POST /inventario/ajustes` devuelva la vista con errores, e incorporar hasta 2 reintentos cortos ante `40001 SerializationFailure`.
2. **Prioridad 2 — Búsqueda, unificación de código e historial (Medios: `H-03`, `H-04`, `H-05`, `H-06`):**
   - Hacer insensible a tildes y comodines el buscador de productos e historial, priorizando SKU/código de barras exacto antes de truncar a 40 resultados.
   - Alinear `/productos/{id}/inventario` con `ReglasAjusteInventario` y `OperacionId` (y acceso rápido hacia `/inventario/ajustes?productoId=...`).
   - Etiquetar `"Reversión de compra"` en el historial, consolidar los `COUNT` en una sola consulta, cambiar `#aj-open-confirm` a `type="submit"` progresivo y documentar el módulo en `UX-CONTRACT.md`.
3. **Prioridad 3 — Pulido visual, accesibilidad y blindaje DDL (Bajos: `H-07`, `H-08`, `H-09`):**
   - Ajustar `inventario-ajustes.css` a tokens puros de `theme.css`, altura `var(--admin-control-height)` (`38px`) y sin `!important` innecesarios.
   - Manejar `res.redirected` en `fetchProducts`, gestionar el foco al abrir/cerrar `<dialog>` y añadir el `CHECK` aritmético complementario.

---

## 7. Veredicto de preparación para producción

**VEREDICTO: NO LISTO PARA PRODUCCIÓN SIN APLICAR LA PRIORIDAD 1 (`H-01` y `H-02`) — BASE ARQUITECTÓNICA Y TRANSACCIONAL SÓLIDA.**

- La capa de datos, permisos por rol/sucursal, no negatividad de stock, atomicidad ante caídas de red y compatibilidad con el resto del POS **son sólidas y fueron comprobadas empíricamente**.
- No obstante, como auditor senior no recomiendo desplegar en `rest.sistemi.com.gt` hasta corregir al menos **`H-01` y `H-02`** (y preferiblemente **`H-03` a `H-08`**, que son cambios puntuales y de bajo riesgo) y comprobar previamente la existencia de un respaldo reciente en `/home/deploy/rest/backups/`.
