# Consulta y edición de compras desde proveedores

En **Proveedores → Documentos**, una factura enlazada a una compra muestra **Ver compra**. Las compras administrativas de sucursal a crédito muestran también **Editar compra**. El administrador accede únicamente a su sucursal. El superadministrador puede consultar las compras de las sucursales autorizadas.

La edición conserva el proveedor, el tipo de compra, el documento original como entidad y su cuenta por pagar. Se pueden corregir la referencia, las observaciones, los productos, las cantidades y los precios. La fecha puede modificarse mientras no haya abonos y respete el vencimiento registrado. Con abonos, el total corregido debe cubrir el monto pagado. Los pagos y sus movimientos de banco o caja se conservan.

La corrección registra la diferencia de existencias en el kardex y actualiza los lotes disponibles de los renglones modificados. Si ya se consumieron lotes o no puede verificarse que el saldo histórico esté disponible, el sistema rechaza el cambio de renglones. La compra, la cuenta por pagar, el inventario y la bitácora se actualizan en una transacción.

Las compras vinculadas a caja o Bodega Central conservan su flujo de corrección. Una cuenta por pagar sin compra asociada conserva las opciones de pago y vencimiento.
