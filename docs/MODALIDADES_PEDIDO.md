# Modalidades de pedido

En el POS se elige Consumo en mesa, Pedido para llevar o PedidosYa antes de
enviar la comanda. Si la sucursal no utiliza mesas, el origen se selecciona
en el pedido del POS. El origen se guarda con la cuenta y la venta y se muestra
en cocina, bebidas, comprobantes e historial de ventas.

PedidosYa identifica el origen del pedido y selecciona automáticamente el método
de pago PedidosYa al abrir el cobro. El servidor valida esa correspondencia al
registrar la venta. Las cortesías autorizadas al 100 % conservan el método
Cortesía y total cero. Mesa y para llevar mantienen la selección habitual.
Los importes de PedidosYa se incluyen en su medio de pago y se excluyen del
efectivo esperado. Esta selección no conecta el sistema con la plataforma.

La migración 111 clasifica como PedidosYa las ventas históricas sin mesa cuyo
medio de pago registrado fue PedidosYa y sus cuentas vinculadas. Los pedidos
anteriores sin información de origen permanecen como pedidos para llevar.
Las comandas impresas en papel térmico identifican la modalidad mediante texto.

La identificación visual usa azul para mesa (con su número), naranja para pedido
para llevar y rojo para PedidosYa. Se muestra como texto y color en el POS,
las comandas pendientes de cocina y bebidas, las comandas listas para entregar
y el historial de comandas. La franja lateral de las tarjetas indica la
modalidad; los estados de preparación, entrega y pago conservan sus indicadores
independientes. Al cambiar la modalidad de una orden, las vistas consultan su
origen actualizado. Los pedidos antiguos sin origen registrado se presentan
como pedidos para llevar.
