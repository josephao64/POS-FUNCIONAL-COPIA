---
version: alpha
colors:
  primary: "#2F6F73"
  background: "#F5F7F7"
  surface: "#FFFFFF"
  text: "#1F2933"
  muted: "#5B6B73"
  border: "#D9E2E3"
  danger: "#C65353"
typography:
  sans:
    fontFamily: "Poppins, system-ui, sans-serif"
rounded:
  DEFAULT: "9px"
  panel: "14px"
spacing:
  filter-gap: "10px"
  page-inset: "clamp(12px, 1.5vw, 20px)"
---

# Control Operativo

## Overview

Herramienta operativa para caja, abastecimiento y administración de sucursales.
La referencia visual es el registro de compras: información compacta, totales
alineados y contexto visible de sucursal y periodo. La migración a MVC conserva
la identidad existente; no introduce una nueva marca ni un estilo de landing page.
Interfaz en español, importes en quetzales, fecha operativa de Guatemala (UTC−6).

## Colors

La fuente de verdad es `backend-dotnet/ControlOperativo.Web/wwwroot/theme.css`.
Este documento refleja sus variables: primary → --brand, background → --surface-soft,
surface → --surface, text → --ink, muted → --ink-muted, border → --line, danger → --danger.
El tema actual es claro con navegación lateral oscura. Estados se identifican
también con texto; no comunicar diferencias contables solo mediante color.

## Typography

Poppins se carga en `_Layout.cshtml`. Los reportes usan el patrón hp-* del historial
de pagos; cantidades y dinero se alinean a la derecha con cifras tabulares.
Moneda explícita Q y formato es-GT; fechas visibles dd/MM/yyyy.

## Layout

El shell MVC reutiliza el patrón de Compras y Reportes en los módulos de
administración. `admin-modules.css` define el margen interior de página, el
encabezado con título y acciones, el fondo de los filtros y la cabecera de tabla.
Las vistas Razor adoptan `admin-module`, `admin-module-heading`,
`admin-module-filter` y `admin-module-table` según el contenido. Los formularios
usan `admin-module-form` para limitar el ancho de lectura.
En teléfono las acciones se reordenan y las tablas anchas se desplazan
horizontalmente en su contenedor. La página conserva un solo desplazamiento vertical.
La capa compartida de densidad usa márgenes de 12–20 px, controles de 38 px,
encabezados de página de 22–28 px y filas de tabla compactas. Filtros y acciones
comparten una línea cuando caben y se apilan en teléfono. La vista de creación y
edición usa el diálogo nativo común cuando la tarea es breve; listados y consultas
permanecen en la página. Los tonos y tipografía siguen los tokens existentes.

El catálogo abre altas y ediciones en un diálogo nativo de hasta 1240 px. El
formulario compartido usa dos columnas en escritorio y una en móvil; solo el
cuerpo se desplaza, manteniendo título y acciones visibles. El menú POS es una
acción secundaria; Crear producto es la acción principal y Editar/Stock son
botones compactos con texto.

El dashboard abre con ocho tarjetas operativas compactas en dos columnas, con un
contador, detalle breve y acceso de seguimiento. Debajo presenta los resultados de
un periodo filtrable, comparados con el rango anterior: seis indicadores, barras
diarias de ventas y gastos, gastos por categoría y saldos a proveedores. Los widgets
superiores se pueden ocultar y ordenar individualmente; el análisis del periodo queda
fijo debajo. Todo respeta la sucursal seleccionada, usa datos persistidos y muestra
estados vacíos cuando no hay movimientos. No completa datos faltantes con valores
inventados. Usa los tokens del tema y acompaña los colores de alerta con texto.

La impresión de tickets en el navegador conserva papel térmico de 80 mm, con
contenido de 76 mm, márgenes de 2 mm y tipografía compacta. El POS ofrece un
único botón Imprimir que abre el diálogo del sistema.

Las tarjetas de productos del POS usan una relación de imagen uniforme 3:2,
centrada y contenida para no deformar ni recortar las fotos subidas. Mantienen
alto alineado por fila, etiquetas superpuestas fijas sobre la imagen, información
compacta y nombres completos que pueden ocupar las líneas necesarias. En móvil
conservan dos columnas y la misma proporción de imagen.

### Vista de listas

Toda pantalla que lista registros (recetas y subrecetas, productos e insumos,
ventas, compras, gastos, proveedores, usuarios, sucursales, clientes) usa la vista
de listas compartida: `list-view.css`, `list-view.js` y los parciales
`_ListaHerramientas` (búsqueda en el navegador, filtros rápidos y conteo) y
`_ListaVacia`. La estructura es siempre la misma: encabezado del módulo, pestañas
`lv-tabs` si hay secciones, barra `lv-toolbar`, tabla `lv-table` dentro de
`lv-table-wrap` y acciones `lv-action` alineadas a la derecha en la última columna.
Los filtros con consulta al servidor siguen siendo formularios GET con la clase
`lv-toolbar`. Cada fila `data-lv-row` abre su acción principal `data-lv-open`
con clic o Enter. La edición ocurre en un diálogo (`lv-dialog` o el editor del
módulo) con Guardar y Cancelar; Cancelar, la X y Escape descartan lo escrito.
La búsqueda y el filtro del navegador se recuerdan por pestaña al volver a la lista.

## Components

Controles nativos de fecha y selección, aceptando geometría e interacción del navegador.
Los campos de archivo conservan el selector nativo y el nombre seleccionado.
`admin-modules.css` comparte su botón en verde suave, tipografía heredada y
estados hover, activo, deshabilitado y foco visible con los tokens de `theme.css`.
Consultar confirma filtros en la URL; Restablecer vuelve al mes actual.
Los filtros inválidos conservan entradas y muestran errores; no se presentan totales
de una consulta anterior. CSV e impresión corresponden al resultado confirmado.
La impresión omite navegación y controles. Evitar animaciones en flujos contables.

## Verification

Comparar las pantallas nuevas con Compras y Pagos registrados. Compilar Razor,
ejecutar ControlOperativo.Checks y probar estados de resultados, vacío, error,
teclado, filtros, exportación e impresión a ancho estrecho y escritorio.

## Modalidades de pedido

Las etiquetas del POS, las pantallas de preparación y el historial de ventas
usan azul para Mesa, verde petróleo para Pedido para llevar y violeta para
PedidosYa. El texto identifica siempre la modalidad. La hoja compartida
`pedido-modalidad.css` define los colores de las etiquetas. El PDF conserva el
color del texto y la impresión térmica conserva el nombre en blanco y negro.
