# Matriz de regresión

**Leyenda:** `Auto local` = checks sin BD del repositorio; `Auto CI` = workflow con PostgreSQL efímero; `Browser parcial` = script de navegador para una pantalla o componente; `Manual` = recorrido pendiente de automatizar. La disponibilidad de un escenario automatizado no implica cobertura integral del módulo.

| ID | Módulo / flujo | Escenario principal y resultado esperado | Prioridad | Cobertura actual |
| --- | --- | --- | --- | --- |
| QA-001 | Login y sesión | Usuario activo entra; credenciales inválidas no autentican; cuenta inactiva/bloqueada no obtiene sesión; cambio obligatorio de contraseña se respeta. | P0 | Manual |
| QA-002 | Roles y sucursales | Admin/cajero no consulta ni altera otra sucursal manipulando URL, formulario o identificador; superadmin conserva el alcance autorizado. | P0 | Auto local parcial; manual transversal |
| QA-003 | Dashboard | Totales/alertas concuerdan con el período y sucursal seleccionados; error de consulta no aparece como ceros válidos. | P1 | Auto local parcial; Manual |
| QA-004 | POS | Venta válida registra una sola vez; repetición idempotente no duplica ticket; falta de stock o caja cerrada impide registrar; inventario, kardex y venta concilian. | P0 | Auto CI parcial; Manual E2E |
| QA-005 | Complementos POS | Complemento agotado no se selecciona; selección válida se conserva en ticket y descuenta inventario correcto. | P0 | Auto CI / Manual según flujo |
| QA-006 | Cocina | Comanda transita pendiente → preparación → lista; estados y sonido no duplican pedidos. | P1 | Manual |
| QA-007 | Caja y arqueo | Apertura única por usuario/turno según reglas; denominaciones y confirmaciones requeridas; cierre calcula diferencia correctamente y bloquea nuevas ventas. | P0 | Auto local parcial; Auto CI en cierre; Manual UI |
| QA-008 | Compras | Compra contado/crédito crea líneas, pago o cuenta por pagar, stock, kardex y bitácora de forma atómica. | P0 | Auto CI parcial; Manual adjuntos |
| QA-009 | Gastos y comprobantes | Gasto válido conserva archivo y registra egreso según forma de pago; fecha futura se rechaza; falla de guardado no deja movimiento parcial. | P1 | Auto local parcial; Manual |
| QA-010 | Productos y categorías | Crear/editar/activar; nombres duplicados rechazados; categoría con productos asociados no se elimina; filtro y conteo coherentes. | P1 | Auto local / DB específico |
| QA-011 | Inventario manual/Kardex | Entrada y salida reflejan saldo anterior/posterior; salida superior al stock se rechaza; retry idempotente no duplica. | P0 | Auto CI parcial; DB específico |
| QA-012 | Bodega y recepción | Compra aumenta stock de bodega; pedido/traslado conserva origen/destino y trazabilidad; recepción registra cantidad real y diferencia por faltante. | P0 | Auto CI: `--bodega-central` |
| QA-013 | Traslado entre sucursales | Lote de varios productos valida stock al despachar; descuenta origen; destino aumenta al recibir; recepción cierra con diferencia por faltantes y conserva movimientos/auditoría. | P0 | Auto CI: `--traslados-inventario` y `--bodega-central` |
| QA-014 | Pedidos de sucursal | Rol de abastecimiento lista solo su sucursal, no abre pedidos ajenos, no aprueba estados y no puede falsificar origen/destino del envío. | P0 | Auto local + Auto CI: `--bodega-central` |
| QA-015 | Recetas y producción | Producción consume ingredientes e ingresa producto terminado; error en una línea revierte el lote completo. | P0 | Auto local parcial; Manual/DB |
| QA-016 | Finanzas y conciliación | Compras, gastos, ventas, pagos, caja y bancos cuadran por sucursal/periodo; anulaciones revertibles no duplican ni borran históricos. | P0 | Auto CI conciliación parcial |
| QA-017 | Reportes/exportaciones | Filtros mantienen alcance; datos y totales coinciden con fuente; CSV protege fórmulas; error de consulta no muestra reporte vacío engañoso. | P1 | Auto local + CI parcial; Browser parcial |
| QA-018 | UI responsive/accesibilidad | Navegación por teclado, foco visible, etiquetas accesibles, sin scroll horizontal accidental a 390/768/1366 px. | P2 | Browser parcial |
| QA-019 | Migraciones/despliegue | Esquema limpio más migraciones aplica en orden; app responde `/health`; despliegue se detiene si falla validación. | P0 | Auto CI |

## Registro de ejecución

Copiar esta tabla por release o PR y completar resultado/evidencia; no sobrescribir la matriz maestra.

| Fecha / commit | IDs ejecutados | Aprobados | Fallidos | Bloqueados/no ejecutados | Evidencia / incidencia |
| --- | --- | --- | --- | --- | --- |
|  |  |  |  |  |  |
