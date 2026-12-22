# Manual de usuario · Visibilidad de categorías en el POS

## Ocultar «Abarrotes» en Que Taco 1

1. Entra con tu cuenta de administración y abre **Productos → Categorías**.
2. En **Sucursal**, selecciona **Que Taco 1**. Si tu cuenta administra una sola sucursal, verás únicamente esa opción.
3. Busca **Abarrotes**. En esa fila, apaga el interruptor de la columna **Visibilidad en POS**.
4. Espera el mensaje **«Visibilidad en POS guardada»**. El interruptor guarda el cambio al pulsarlo.
5. Abre el POS de **Que Taco 1** y busca la categoría o uno de sus productos. Ambos quedan ocultos en el catálogo de venta. Si la caja ya estaba abierta, espera su siguiente actualización, normalmente unos cinco segundos.

**Que Taco 2** y **Los Esquites** conservan su propio menú. Para ocultar «Abarrotes» también en Que Taco 2, selecciona esa sucursal y repite los pasos.

## Volver a mostrar una categoría

Selecciona la sucursal, busca la categoría y enciende **Visibilidad en POS**. El menú volverá a mostrar los productos que tengan habilitada la venta en esa sucursal, con los precios y opciones que ya tenían.

## Qué cambia en el sistema

| Control | Para qué sirve |
| --- | --- |
| Visibilidad en POS | Muestra u oculta una categoría y sus productos en el menú de venta de la sucursal seleccionada y sincroniza la vista predeterminada de **Productos**, **Recetas y subrecetas** y **Menú del punto de venta**. |
| Estado | Indica si la categoría está activa o inactiva en el catálogo general. |

Al seleccionar una sucursal de trabajo, los módulos **Productos** (`/productos`), **Recetas y subrecetas** (`/productos/recetas`) y **Menú del punto de venta** (`/productos/menu-pos`) muestran de forma predeterminada únicamente los productos activos y habilitados para la venta en esa sucursal junto con sus recetas asociadas, conservando disponibles los insumos y subrecetas necesarios para su preparación.

Para consultar, administrar o reactivar productos ocultos o inactivos sin afectar el catálogo general, recetas, existencias ni historial de ventas, utiliza el filtro de visibilidad en cada módulo (**Disponibles en sucursal / En caja**, **Ocultos e inactivos** o **Todos**).

Puedes mantener «Abarrotes» o «Insumos» **activas** para seguir utilizándolas en inventario y recetas aunque estén ocultas en el POS. Si al cambiar el interruptor aparece un error, recarga **Categorías**, verifica la sucursal y comprueba en qué posición quedó antes de volver a intentarlo.

## Nota de instalación

Aplicar la migración `072_visibilidad_categorias_pos.sql` antes de desplegar la aplicación. La tabla nueva registra las categorías ocultas por sucursal. Al instalar la actualización, los menús conservan su configuración inicial.
