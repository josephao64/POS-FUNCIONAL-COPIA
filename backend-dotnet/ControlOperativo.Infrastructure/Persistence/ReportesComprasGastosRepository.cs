using ControlOperativo.Application.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Infrastructure.Persistence;

public sealed partial class ReportesRepository
{
    public async Task<ReporteComprasGastos> ComprasGastosAsync(FiltroReporteComprasGastos filtro, CancellationToken ct)
    {
        if (filtro.Desde > filtro.Hasta) throw new ArgumentException("El periodo consultado no es válido.");

        var termino = (filtro.ProveedorBeneficiario ?? "").Trim();
        var compras = db.Compras.AsNoTracking().Where(x => x.Estado != "Anulada"
            && x.Fecha >= filtro.Desde && x.Fecha <= filtro.Hasta
            && (filtro.SucursalId == "all" || x.SucursalId == filtro.SucursalId));
        if (filtro.TipoMovimiento == "gasto") compras = compras.Where(_ => false);
        if (termino.Length > 0)
            compras = compras.Where(x => EF.Functions.ILike(x.ProveedorNombre, $"%{termino}%")
                || EF.Functions.ILike(x.Documento, $"%{termino}%")
                || EF.Functions.ILike(x.Observaciones, $"%{termino}%"));
        if (!string.IsNullOrWhiteSpace(filtro.FormaPago))
        {
            if (filtro.FormaPago == "Crédito") compras = compras.Where(x => x.Tipo == "Crédito");
            else if (filtro.FormaPago == "No especificado")
                compras = compras.Where(x => x.Tipo != "Crédito" && (x.FormaPago == null || x.FormaPago == ""));
            else compras = compras.Where(x => x.Tipo != "Crédito" && x.FormaPago == filtro.FormaPago);
        }

        var purchaseRows = await (from x in compras
                                  join s in db.Sucursales.AsNoTracking() on x.SucursalId equals s.Id
                                  orderby x.Fecha, s.Nombre, x.CreatedAt, x.Id
                                  select new
                                  {
                                      x.Id, x.Fecha, x.SucursalId, Sucursal = s.Nombre, x.ProveedorNombre,
                                      x.Documento, x.Observaciones, x.Tipo, x.FormaPago, x.Total, x.CreatedAt
                                  }).ToListAsync(ct);
        var purchaseIds = purchaseRows.Select(x => x.Id).ToArray();
        var productRows = await (from item in db.ItemsCompra.AsNoTracking()
                                 where purchaseIds.Contains(item.CompraId)
                                 join product in db.Productos.AsNoTracking() on item.ProductoId equals product.Id into products
                                 from product in products.DefaultIfEmpty()
                                 orderby item.Id
                                 select new
                                 {
                                     item.CompraId,
                                     Producto = string.IsNullOrWhiteSpace(item.Producto)
                                         ? (product == null ? "Producto eliminado" : product.Nombre) : item.Producto,
                                     Unidad = product == null ? "" : product.Unidad,
                                     item.Cantidad, item.PrecioUnitario, item.Subtotal
                                 }).ToListAsync(ct);
        var productsByPurchase = productRows.GroupBy(x => x.CompraId).ToDictionary(x => x.Key,
            x => (IReadOnlyList<CompraGastoProducto>)x.Select(i => new CompraGastoProducto(i.Producto, i.Cantidad,
                i.Unidad, i.PrecioUnitario, i.Subtotal)).ToArray());

        var movimientos = new List<MovimientoCompraGastoReporte>(purchaseRows.Count);
        foreach (var x in purchaseRows)
        {
            var esCredito = x.Tipo == "Crédito";
            var productos = productsByPurchase.GetValueOrDefault(x.Id, Array.Empty<CompraGastoProducto>());
            var descripcion = productos.Count == 0
                ? (string.IsNullOrWhiteSpace(x.Observaciones) ? "Compra registrada" : x.Observaciones)
                : string.Join("; ", productos.Select(p => $"{p.Producto}: {p.Cantidad:0.###} {p.Unidad} × Q {p.PrecioUnitario:N2}"));
            movimientos.Add(new($"compra:{x.Id}", x.Fecha, x.SucursalId, x.Sucursal, "compra",
                esCredito ? "Compra a crédito" : "Compra de contado", x.ProveedorNombre, descripcion,
                x.Documento, esCredito ? "Crédito" : string.IsNullOrWhiteSpace(x.FormaPago) ? "No especificado" : x.FormaPago,
                esCredito ? "Pendiente de pago" : "Sucursal", x.Total, esCredito ? 0m : x.Total,
                "Compras", x.CreatedAt, productos));
        }

        if (filtro.TipoMovimiento != "compra")
        {
            if (filtro.TipoMovimiento == "todos")
            {
                var pagosAdministrativosProveedor = db.PagosAdministrativos.AsNoTracking()
                    .Where(x => x.CuentaPorPagarId != null && x.Monto > 0
                        && x.Fecha >= filtro.Desde && x.Fecha <= filtro.Hasta
                        && (filtro.SucursalId == "all" || x.SucursalId == filtro.SucursalId));
                if (!string.IsNullOrWhiteSpace(filtro.FormaPago))
                    pagosAdministrativosProveedor = filtro.FormaPago == "No especificado"
                        ? pagosAdministrativosProveedor.Where(x => x.FormaPago == null || x.FormaPago == "")
                        : filtro.FormaPago == "Crédito" ? pagosAdministrativosProveedor.Where(_ => false)
                        : pagosAdministrativosProveedor.Where(x => x.FormaPago == filtro.FormaPago);
                if (termino.Length > 0)
                    pagosAdministrativosProveedor = pagosAdministrativosProveedor.Where(x =>
                        EF.Functions.ILike(x.Beneficiario, $"%{termino}%")
                        || EF.Functions.ILike(x.Referencia, $"%{termino}%")
                        || EF.Functions.ILike(x.Descripcion, $"%{termino}%")
                        || db.CuentasPorPagar.Any(debt => debt.Id == x.CuentaPorPagarId
                            && (EF.Functions.ILike(debt.Proveedor, $"%{termino}%")
                                || EF.Functions.ILike(debt.Referencia, $"%{termino}%"))));

                movimientos.AddRange(await (from x in pagosAdministrativosProveedor
                                            join s in db.Sucursales.AsNoTracking() on x.SucursalId equals s.Id
                                            join debt in db.CuentasPorPagar.AsNoTracking() on x.CuentaPorPagarId equals debt.Id
                                            orderby x.Fecha, s.Nombre, x.CreatedAt, x.Id
                                            select new MovimientoCompraGastoReporte($"pago-proveedor:{x.Id}", x.Fecha, x.SucursalId,
                                                s.Nombre, "pago", "Abono a proveedor",
                                                string.IsNullOrWhiteSpace(debt.Proveedor) ? x.Beneficiario : debt.Proveedor,
                                                string.IsNullOrWhiteSpace(x.Descripcion) ? $"Abono a factura {debt.Referencia}" : x.Descripcion,
                                                string.IsNullOrWhiteSpace(x.Referencia) ? debt.Referencia : x.Referencia,
                                                string.IsNullOrWhiteSpace(x.FormaPago) ? "No especificado" : x.FormaPago,
                                                x.PagadoPor, x.Monto, x.Monto, "Pago administrativo", x.CreatedAt,
                                                Array.Empty<CompraGastoProducto>())).ToListAsync(ct));

                var pagosCredito = db.PagosProveedor.AsNoTracking().Where(x => x.CuentaPorPagarId != null
                    && x.PagoAdministrativoId == null && x.TotalUtilizado > 0
                    && x.Fecha >= filtro.Desde && x.Fecha <= filtro.Hasta
                    && (filtro.SucursalId == "all" || x.SucursalId == filtro.SucursalId));
                if (!string.IsNullOrWhiteSpace(filtro.FormaPago))
                    pagosCredito = filtro.FormaPago == "No especificado"
                        ? pagosCredito.Where(x => x.FormaPago == null || x.FormaPago == "")
                        : filtro.FormaPago == "Crédito" ? pagosCredito.Where(_ => false)
                        : pagosCredito.Where(x => x.FormaPago == filtro.FormaPago);
                if (termino.Length > 0)
                    pagosCredito = pagosCredito.Where(x => db.CuentasPorPagar.Any(debt =>
                        debt.Id == x.CuentaPorPagarId && (EF.Functions.ILike(debt.Proveedor, $"%{termino}%")
                            || EF.Functions.ILike(debt.Referencia, $"%{termino}%"))));

                movimientos.AddRange(await (from x in pagosCredito
                                            join s in db.Sucursales.AsNoTracking() on x.SucursalId equals s.Id
                                            join debt in db.CuentasPorPagar.AsNoTracking() on x.CuentaPorPagarId equals debt.Id
                                            orderby x.Fecha, s.Nombre, x.CreatedAt, x.Id
                                            select new MovimientoCompraGastoReporte($"pago-proveedor:{x.Id}", x.Fecha, x.SucursalId,
                                                s.Nombre, "pago", "Abono a proveedor", debt.Proveedor,
                                                $"Abono a factura {debt.Referencia}", debt.Referencia,
                                                string.IsNullOrWhiteSpace(x.FormaPago) ? "No especificado" : x.FormaPago,
                                                "Sucursal", x.TotalUtilizado, x.TotalUtilizado, "Cuentas por pagar", x.CreatedAt,
                                                Array.Empty<CompraGastoProducto>())).ToListAsync(ct));
            }

            var administrativos = db.PagosAdministrativos.AsNoTracking().Where(x => x.CuentaPorPagarId == null
                && x.Monto > 0 && x.Fecha >= filtro.Desde && x.Fecha <= filtro.Hasta
                && (filtro.SucursalId == "all" || x.SucursalId == filtro.SucursalId));
            if (!string.IsNullOrWhiteSpace(filtro.FormaPago))
                administrativos = filtro.FormaPago == "No especificado"
                    ? administrativos.Where(x => x.FormaPago == null || x.FormaPago == "")
                    : filtro.FormaPago == "Crédito" ? administrativos.Where(_ => false)
                    : administrativos.Where(x => x.FormaPago == filtro.FormaPago);
            if (termino.Length > 0)
                administrativos = administrativos.Where(x => EF.Functions.ILike(x.Tipo, $"%{termino}%")
                    || EF.Functions.ILike(x.Beneficiario, $"%{termino}%")
                    || EF.Functions.ILike(x.Descripcion, $"%{termino}%")
                    || EF.Functions.ILike(x.Referencia, $"%{termino}%"));

            movimientos.AddRange(await (from x in administrativos
                                        join s in db.Sucursales.AsNoTracking() on x.SucursalId equals s.Id
                                        orderby x.Fecha, s.Nombre, x.CreatedAt, x.Id
                                        select new MovimientoCompraGastoReporte($"gasto:{x.Id}", x.Fecha, x.SucursalId,
                                            s.Nombre, "gasto", x.Tipo, x.Beneficiario,
                                            string.IsNullOrWhiteSpace(x.Descripcion) ? "Gasto registrado" : x.Descripcion,
                                            x.Referencia, string.IsNullOrWhiteSpace(x.FormaPago) ? "No especificado" : x.FormaPago,
                                            x.PagadoPor, x.Monto, x.Monto, "Gasto administrativo", x.CreatedAt,
                                            Array.Empty<CompraGastoProducto>())).ToListAsync(ct));

            var cierreGastos = db.GastosCierre.AsNoTracking().Where(x => x.Monto > 0
                && !EF.Functions.ILike(x.Tipo, "Pago a proveedor")
                && x.Fecha >= filtro.Desde && x.Fecha <= filtro.Hasta
                && (filtro.SucursalId == "all" || x.SucursalId == filtro.SucursalId));
            if (!string.IsNullOrWhiteSpace(filtro.FormaPago))
                cierreGastos = filtro.FormaPago == "No especificado"
                    ? cierreGastos.Where(x => x.FormaPago == null || x.FormaPago == "")
                    : filtro.FormaPago == "Crédito" ? cierreGastos.Where(_ => false)
                    : cierreGastos.Where(x => x.FormaPago == filtro.FormaPago);
            if (termino.Length > 0)
                cierreGastos = cierreGastos.Where(x => EF.Functions.ILike(x.Tipo, $"%{termino}%")
                    || EF.Functions.ILike(x.Beneficiario, $"%{termino}%")
                    || EF.Functions.ILike(x.Descripcion, $"%{termino}%"));

            movimientos.AddRange(await (from x in cierreGastos
                                        join s in db.Sucursales.AsNoTracking() on x.SucursalId equals s.Id
                                        orderby x.Fecha, s.Nombre, x.CreatedAt, x.Id
                                        select new MovimientoCompraGastoReporte($"cierre-gasto:{x.Id}", x.Fecha, x.SucursalId,
                                            s.Nombre, "gasto", x.Tipo, x.Beneficiario, x.Descripcion, "",
                                            string.IsNullOrWhiteSpace(x.FormaPago) ? "No especificado" : x.FormaPago,
                                            "Sucursal", x.Monto, x.Monto, "Cierre de caja", x.CreatedAt,
                                            Array.Empty<CompraGastoProducto>())).ToListAsync(ct));
        }

        return new(movimientos.OrderBy(x => x.Fecha)
            .ThenBy(x => x.Sucursal, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(x => x.RegistradoAt).ThenBy(x => x.Id, StringComparer.Ordinal).ToArray());
    }
}
