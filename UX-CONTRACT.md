# Contrato de interfaz: migración MVC

Alcance: reportes de compras por producto, cuentas por pagar y proveedores.
Fuentes funcionales: `backend/routes/reportes.js`,
`backend-dotnet/ControlOperativo.Web/Controllers/ReportesController.cs` y
`backend-dotnet/README.md`. La política de permisos vive en el controlador;
la interfaz muestra filtros según ese alcance y el servidor verifica cada solicitud.

| Capability | Canonical owner | Source of truth | Allowed variants | Verification |
|---|---|---|---|---|
| Select/Listbox | Select nativo MVC | DESIGN.md y vistas MVC existentes | native | prueba de teclado y selección en navegador |
| Date | Input date nativo MVC | DESIGN.md y filtros del historial | native | fechas inválidas, rango invertido y navegador |
| Form | ModelState MVC y Tag Helpers | ReportesController y ComprasProductosViewModel | GET sin mutación | ControlOperativo.Checks y navegador |
| Scrollbar | theme.css y hp-table-wrap | DESIGN.md | desplazamiento de tabla horizontal | ancho estrecho y foco por teclado |

No se modifica información en este reporte. Las consultas quedan en la URL para
volver atrás, recargar o compartir el mismo filtro. Cada dato exportado se obtiene
con los mismos filtros y permisos que la consulta de pantalla. No se totalizan
cantidades entre productos distintos. Un fallo de consulta no equivale a un total cero.

Los errores de fecha se presentan junto al campo y en un resumen enfocado al cargar.
Si no existen filas, se muestra un mensaje para cambiar o restablecer filtros.
La selección de proveedor permanece visible aunque deje de tener compras en el periodo.
La respuesta de error permite volver a consultar conservando las entradas.

Los reportes comparten navegación en `_Navegacion.cshtml` y estilo hp-*.
Cuentas por pagar no presenta filtros de fecha: es una consulta actual e incluye
documentos pagados. El resumen de proveedores separa explícitamente las columnas
de movimientos del periodo y saldos actuales, según `backend/routes/reportes.js`.
Los proveedores inactivos y sin movimientos permanecen visibles.

## Comprobantes de compras y gastos

Los formularios de compra y gasto permiten adjuntar un comprobante opcional en
PDF o imagen JPG, PNG o WEBP de hasta 10 MB. El navegador conserva el selector
nativo y el nombre seleccionado; el servidor valida el contenido real del archivo
y lo guarda bajo el alcance de la sucursal del movimiento. El historial muestra
un enlace al comprobante solo cuando existe, y la descarga mantiene la autorización
por sucursal del endpoint de archivos.

La fecha operativa no puede estar en el futuro. El control nativo limita la fecha
máxima a Guatemala (UTC−6), y los repositorios vuelven a aplicar la misma regla
antes de registrar el movimiento. Un error conserva el resto de los valores del
formulario y señala la fecha junto al campo.

## Login de SISTEMI Restaurante

El acceso usa una composición responsive de dos paneles: fotografía gastronómica
con contraste oscuro y marca a la izquierda, formulario claro a la derecha. La
paleta sigue el logo (azul marino y verde). El inicio de sesión conserva las
credenciales actuales y no muestra accesos sociales. Bajo el formulario se muestra
la atribución “Desarrollado por SISTEMI · sistemi.com.gt” y la versión visible
“1.1.0” acompañada por el prefijo del commit de GitHub usado en el despliegue.

Los reportes bancarios reutilizan la misma navegación y filtros nativos. Su fuente
funcional es `backend/routes/bancos.js` y `armarBancos` de Reportes.jsx. El saldo es
de la cuenta completa (también en cuentas compartidas), no un neto del filtro.
Los totales excluyen anulados; el saldo de un movimiento anulado queda vacío.
Créditos y depósitos siempre consulta entradas. Las cuentas inactivas se conservan
para el historial y las cuentas fuera del alcance no se ofrecen ni se exportan.

## Catálogo: alta y edición de productos

El catálogo reutiliza `Productos/_Formulario.cshtml` y `product-editor.js` dentro
de un diálogo nativo controlado por `product-catalog.js`. Los endpoints existentes
conservan permisos, antiforgery y validación MVC; la cabecera `X-Product-Modal`
solo elige la representación parcial/JSON y no concede acceso adicional.
Los errores 422 se presentan dentro del formulario sin reemplazar los campos ni
el archivo elegido. Se impide enviar dos veces mientras el guardado está pendiente.
Guardar correctamente recarga el catálogo con sus filtros actuales y muestra el
mensaje de éxito. Cancelar o Escape devuelve el foco al disparador; si hay cambios
se ofrece seguir editando o descartarlos. El encabezado y las acciones quedan
fuera del cuerpo desplazable del diálogo, también en móvil.
El listado administrativo no muestra fotografías y usa filas compactas; la imagen
se consulta y modifica al editar un producto. El menú del punto de venta conserva
las imágenes de sus productos.

## Búsqueda global de módulos

La búsqueda compartida pertenece al shell autenticado MVC: `_Layout.cshtml`,
`module-search.js` y `module-search.css`. El botón permanece en el pie de la
navegación lateral y el atajo `Ctrl+K` la abre como un diálogo nativo. El índice se
construye únicamente con los enlaces que el menú ya renderiza para el rol actual;
no inventa rutas ni amplía permisos. La consulta se filtra en el navegador por el
nombre del módulo, su grupo y sinónimos, tolera tildes y no se guarda en la URL.

El foco inicial va al campo de búsqueda; Escape cierra y devuelve el foco al botón.
Flechas arriba/abajo recorren resultados y Enter abre el seleccionado. La búsqueda
no ejecuta durante composición IME. En cero coincidencias se informa que pruebe
otra palabra. El menú visible sigue siendo la alternativa táctil y sin atajos.

El menú lateral presenta sus módulos dentro de secciones plegables nativas. La
sección de la ruta activa inicia abierta; las demás se pueden expandir con teclado
o toque. La búsqueda local conserva sus filtros, alias, Enter, Escape y botón de
limpieza; al buscar expande las secciones con resultados y las vuelve a su estado
anterior al limpiar.

## Preferencias de dashboard

Los dashboards de operación y Bodega muestran únicamente widgets autorizados por
su rol. El panel permite alternar widgets, definir el máximo visible, ordenar con
arrastre o botones de subir/bajar y restaurar el orden/selección predeterminados.
En Bodega, los widgets de inventario pueden ocupar una o dos columnas. Los cambios
se guardan automáticamente en PostgreSQL bajo el UID autenticado y tipo de
dashboard; el servidor filtra widgets y tamaños contra listas permitidas y aplica
antiforgery. El usuario ve estado de guardado o error de conexión.

Las preferencias aún no usan un `empresa_id`: el esquema compartido actual no
asocia empresas con usuarios o sucursales. Por eso la clave personal no se presenta
como aislamiento multiempresa, que requiere un modelo tenant explícito.

El Dashboard de operación presenta ocho widgets compactos en dos columnas: productos
agotados, stock bajo, cuentas vencidas, pagos próximos, ventas de hoy, cajas abiertas,
incidencias y liquidaciones pendientes. Cada tarjeta muestra un contador, filas de
contexto y su destino de seguimiento; se puede contraer, ocultar y reordenar. El
selector inicia en ocho tarjetas visibles. El bloque de resultados del periodo queda
debajo de esas tarjetas y ofrece filtros `desde`/`hasta` de hasta 90 días; el servidor
rechaza rangos invertidos, futuros o mayores a ese límite. Compara ventas, compras,
gastos y pagos a proveedores con el rango anterior de igual duración, y presenta
ventas/gastos por día, gastos por categoría y saldos actuales a proveedores. Los
widgets comparativos no se ocultan con el límite de tarjetas.

## Administración de categorías de productos

El catálogo ofrece un apartado central de categorías con búsqueda por nombre,
conteo de productos asociados (incluye asignaciones del menú POS en cualquier
sucursal y cuenta cada producto una sola vez) y estado. Desde el catálogo o el menú
POS, un diálogo nativo aloja el listado, la búsqueda, el alta, la edición y la
confirmación de estado. Guardar vuelve al listado con los mismos filtros; si hay
un error, el formulario conserva lo ingresado. Los nombres se
recortan, normalizan en mayúsculas y no pueden duplicarse ignorando diferencias
de mayúsculas/minúsculas o espacios, incluso cuando la categoría está inactiva.
Las categorías activas se muestran al crear o editar productos y en el menú POS.
Una categoría con productos asociados no se puede desactivar; primero hay que
reasignar esos productos. Desactivar conserva el registro y permite reactivarlo
después; no se eliminan categorías físicamente.

El reporte de cierres y liquidaciones abierto en el modal mantiene su encabezado
y acciones alineados en escritorio. Los filtros usan columnas con etiquetas sobre
cada control y se reacomodan en tres o dos columnas en pantallas estrechas. El
reporte completo conserva su formato al abrirse fuera del modal y al imprimirse.

## Navegación y densidad visual de administración

El Dashboard se encuentra en la primera sección «Inicio» del menú lateral para
administradores y superadministradores, y conserva la ruta `/finanzas/dashboard`.
El enlace activo refleja esa ruta; Finanzas queda para los módulos financieros y
reportes, sin duplicar el Dashboard.

Las pantallas MVC administrativas comparten una presentación compacta: margen
interior de 12–20 px, campos y acciones de 38 px, filas de tabla reducidas y
filtros en una fila mientras haya espacio. En móvil, filtros y acciones se ajustan
sin desbordar; las tablas anchas mantienen su desplazamiento dentro del contenedor.
El POS conserva su interfaz de operación. El alta y edición breve de clientes se
realizan en un diálogo nativo; se mantienen la misma ruta, validación y guardado.

## Resumen diario del dashboard

El resumen del día respeta la sucursal seleccionada y usa la fecha operativa de
Guatemala para compras y gastos; las ventas se filtran por hora de registro local
y estado completado. La utilidad bruta es una estimación de las líneas vendidas
menos el costo unitario capturado en cada ticket. Si algún producto vendido no
tiene costo registrado, el dashboard muestra la cantidad de productos afectados
junto a la estimación. Los productos más vendidos se ordenan por cantidad; el
estado de caja cuenta únicamente aperturas vigentes dentro del alcance seleccionado.

El Dashboard usa la fecha operativa de Guatemala. Los indicadores de ventas de hoy
incluyen únicamente tickets completados; la utilidad bruta estimada resta el costo
capturado en las líneas vendidas. El listado de stock diferencia existencia cero o
negativa del producto en su mínimo. El análisis del periodo agrupa ventas por fecha
operativa y compras/gastos por su fecha registrada; excluye pagos asociados a cuentas
por pagar del total de gastos para no duplicar valores. Los gastos de turno solo se
incluyen mientras la apertura correspondiente sigue vigente. Los días sin movimiento
aparecen en cero; si no hay datos, se muestra el estado vacío y un error de consulta
no se representa como cero.

## Tarjetas de productos en el POS

Las tarjetas conservan imágenes en proporción 3:2 dentro de un contenedor uniforme.
Las fotos subidas se centran con `object-fit: contain`; no se estiran ni se recortan.
Las filas de tarjetas mantienen igual altura, el indicador de presentaciones y el
botón de detalles permanecen alineados sobre la imagen, y el nombre puede ocupar
las líneas necesarias sin truncarse. Categoría, disponibilidad, alertas y precio
usan separación compacta. En móvil se muestran dos columnas sin desbordamiento.
La tarjeta sigue conservando sus acciones actuales de agregar, elegir presentación
y ver detalle.

## Cierre ciego desde POS

Cerrar turno solicita cantidades físicas por denominación: billetes de Q200, Q100,
Q50, Q20, Q10, Q5 y Q1; monedas únicamente de Q1 y Q0.50.
El total se calcula desde el desglose; nunca se precarga con ventas ni efectivo
esperado. El servidor exige confirmación física, valida el desglose y su total,
y lo persiste en el arqueo del cierre. El endpoint de resumen financiero queda
limitado a administración. El resultado del cuadre se presenta solo al registrar
el cierre; el fondo del próximo turno y el total FEL siguen siendo declaraciones
separadas del efectivo contado.

Al confirmar el cierre, el mismo diálogo muestra un reporte con ventas por medio
de pago, total vendido, efectivo esperado, total contado y diferencia firmada.
Un valor negativo se presenta como faltante y uno positivo como sobrante. Los
importes vienen del cierre registrado; el cliente no estima el efectivo esperado.
El detalle de denominaciones queda disponible en un desplegable del reporte.
