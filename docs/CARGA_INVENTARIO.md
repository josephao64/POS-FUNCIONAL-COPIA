# Carga de inventario

Módulo independiente `/inventario/cargas`, accesible desde el apartado **INVENTARIO → Carga de inventario** del menú principal y desde las pestañas unificadas del módulo **INVENTARIO** (**Kardex**, **Movimientos de inventario**, **Tomas físicas**, **Carga de inventario**). Disponible para `admin` (exclusivamente en su sucursal) y `superadmin` (con selección de cualquier sucursal activa).

## Organización por pestañas y modalidades de registro

La pantalla principal de `/inventario/cargas` está segmentada en tres pestañas con selector de sucursal en el encabezado:

1. **Carga manual:** muestra una lista buscable de productos e insumos activos (filtrable por nombre, código interno, SKU/código de barras y tipo) donde hacer clic agrega el producto directamente a la tabla editable sin duplicados, e incluye el modal **«+ Producto rápido»** (`POST /inventario/cargas/producto-rapido`) para crear un producto directo o insumo al instante y agregarlo automáticamente a la carga. Valida en vivo y antes de enviar: lista vacía, productos inválidos o duplicados, cantidades vacías, negativas, `<= 0` en Reposición, más de 3 decimales, costos negativos o con más de 2 decimales y límites numéricos (`<= 999,999,999`).
2. **Importar Excel / CSV:**
   - Botón **«Descargar plantilla de inventario»** (`/inventario/cargas/plantilla-xlsx`) que genera un `.xlsx` estilizado con dos hojas: **`CargaInventario`** (encabezados `codigo_o_sku`, `producto`, `cantidad`, `unidad_medida`, `categoria`, `costo_unitario` en la fila 1 y fila 2 de ejemplo resaltada en color ámbar, excluida automáticamente al importar; los registros reales inician en la fila 3) y **`Instrucciones`** (generada dinámicamente con descripciones, obligatoriedad, longitudes máximas, unidades válidas y categorías activas reales del sistema).
   - Área drag & drop o selector de archivo (máx. **500 registros** y **2 MB**), cuadro informativo de instrucciones/limitaciones y botón **«Validar archivo»**.
   - Validación en una sola pasada de estructura, encabezados, campos vacíos, tipos, negativos/rangos, duplicados en archivo y sistema, unidades y categorías inexistentes y longitudes máximas, ignorando filas vacías y excluyendo automáticamente la fila de ejemplo.
   - Resumen cuantitativo (total encontrados, válidos, con errores, duplicados, filas vacías omitidas, fila de ejemplo excluida), tabla detallada de errores (`Fila`, `Columna`, `Campo`, `Valor`, `Error`, `Cómo corregir`) con botón **«Descargar reporte de errores»** (`POST /inventario/cargas/reporte-errores`), vista previa y confirmación explícita en modal (**«Confirmar importación»**) bloqueada mientras exista cualquier error.
   - Auditoría completa en `bitacora_eventos` con usuario responsable, fecha y hora de Guatemala, nombre del archivo y cantidad de registros importados.
3. **Historial de cargas:** presenta KPIs de la sucursal, filtro rápido por responsable/modalidad/ID y el listado de cargas registradas con fecha y hora de Guatemala (`UTC-6`) y enlace al detalle de movimientos en `/inventario/cargas/{id}`.

## Modalidades de carga

- **Reposición de inventario (`Reposicion`):** suma cantidades positivas (`> 0`, hasta 3 decimales) a las existencias actuales sin reemplazarlas.
- **Carga inicial (`Inicial`):** establece la existencia exacta a partir de un conteo inicial autorizado (admite `0`, hasta 3 decimales). Si un producto no cambia de saldo (`0 → 0` o igual al saldo previo), conserva su registro en `inventario_carga_items` sin violar `CHECK (cantidad <> 0)` en `inventario_movimientos`.

## Integridad, trazabilidad y concurrencia

- **Vista previa obligatoria:** valida productos activos, duplicados, cantidades, costos (hasta 2 decimales) y fija el saldo observado (`ExistenciaVistaPrevia`) junto a un `OperacionId` (GUID único por lote).
- **Transacción serializable:** al confirmar, `CargaInventarioRepository` bloquea `productos` e `inventario_existencias` en orden ascendente por `producto_id` (`FOR UPDATE`), verifica que ningún saldo cambió desde la vista previa, actualiza existencias (y `costo_unitario` cuando se indicó explícitamente), genera los movimientos individuales en Kardex (`inventario_movimientos.carga_id`), registra cada renglón en `inventario_carga_items` y guarda el evento en `bitacora_eventos`.
- **Protección contra duplicados y cambios concurrentes:** cualquier cambio concurrente revierte todo el lote sin actualizaciones parciales; el `id` único de `inventario_cargas` hace idempotente la confirmación.
- **Historial y detalle:** muestra fecha y hora de Guatemala (`UTC-6`), sucursal, responsable, modalidad, cantidad de productos, identificador de carga y el detalle de cada producto en `/inventario/cargas/{id}`.

## Migración de base de datos

La migración aditiva e idempotente `backend/db/migrations/059_cargas_inventario.sql` crea `inventario_cargas` e `inventario_carga_items` y agrega la columna opcional `inventario_movimientos.carga_id`. No elimina ni modifica datos históricos.
