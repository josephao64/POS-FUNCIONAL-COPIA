# Historial de comandas de Cocina y Bebidas

## Acceso

El botón «Historial» abre una ventana de solo lectura en el panel de preparación. Los usuarios con estación asignada solo consultan esa estación y su sucursal. Los usuarios configurados para todas las áreas pueden seleccionar una estación. Administración dispone de «Historial de comandas» en `/historial-comandas`, con filtros por sucursal, estación, orden, mesa, fechas, estado y usuario.

## Periodos y conservación

El periodo predeterminado es el día actual en horario de Guatemala. Administración con permiso de edición de configuración de comandas puede guardar por sucursal un periodo de día actual o las últimas horas, incluidos 12, 24 y 48 horas. La ventana abierta se actualiza cada minuto. La consulta administrativa permite indicar fechas explícitas para auditoría.

La vista de Cocina/Barra presenta las comandas históricas en filas expandibles y compactas. El filtro por producto se ejecuta en servidor junto con sucursal, área, periodo y estado, antes de paginar. La consulta devuelve el total real de coincidencias, compara nombres sin distinguir mayúsculas ni tildes y solo consulta datos, sin modificar la comanda. El detalle se expande en la misma página e incluye todos los productos, cantidades, observaciones, modalidad, estado y marcas de tiempo disponibles.

La conservación mínima en días se configura por separado. Sin valor se considera indefinida. No existe un proceso automático de eliminación y ningún cambio del periodo visible elimina registros. La política de conservación queda registrada para su gestión administrativa.

## Trazabilidad

La migración 109 crea `comanda_traza` y proyecta los eventos existentes. La migración 110 agrega la configuración por sucursal. Cada comanda mantiene su identificador y registra generación, envío, recepción, inicio, lista, entrega y cancelación cuando corresponden.

El envío se registra en el servidor al incorporar cada comanda a la cola de su estación. Cada envío adicional de una mesa tiene su propio registro. Al pulsar «Marcar como lista», se registra la hora de preparación terminada. La entrega posterior conserva su evento independiente. Los horarios se muestran en la zona horaria de Guatemala y la duración se calcula entre envío y lista en minutos y segundos.

El historial de la estación incluye las comandas listas y cerradas. La marca de envío proviene del evento registrado por el servidor o de un envío de mesa histórico identificado por su número de envío. Los eventos antiguos sin evidencia específica del envío conservan su registro y muestran «No registrado» para esa hora. Si falta una marca de envío o de lista, no se calcula la duración. La recepción se muestra cuando existe un evento de confirmación. Las comandas enviadas exclusivamente a impresora no tienen confirmación de pantalla.

## Validación

Generar comandas para Cocina y Bebidas, comprobar la separación de estaciones y revisar productos, fechas y usuarios. Marcar una comanda como lista y entregarla. Verificar que desaparece de las columnas activas y permanece en el historial. Buscar un producto con y sin tilde y confirmar coincidencias distribuidas entre varias páginas, el total correcto y la conservación de filtros al expandir/cerrar filas. Consultar desde tablet en horizontal y vertical, incluyendo el teclado virtual. Cambiar el periodo por sucursal, recargar y comprobar el cambio de día en Guatemala. Interrumpir la conexión antes de confirmar recepción y verificar que aparece sin confirmar hasta el reintento.

La prueba `--cocina-areas` verifica también la separación de envío, preparación y entrega, la conservación de horarios, los envíos sucesivos de una mesa y los registros antiguos sin marcas de tiempo.
