using ControlOperativo.Application.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Infrastructure.Persistence;

public sealed partial class ReportesRepository(ControlOperativoDbContext db) : IReportesRepository
{
    public async Task<IReadOnlyList<CuentaPorPagarReporte>> CuentasPorPagarAsync(string sucursalId, CancellationToken ct)
        => await (from c in db.CuentasPorPagarResumen.AsNoTracking()
                  join s in db.Sucursales.AsNoTracking() on c.SucursalId equals s.Id
                  where c.Estado != "Anulada" && (sucursalId == "all" || c.SucursalId == sucursalId)
                  orderby c.Saldo > 0 descending, c.Vencimiento == null, c.Vencimiento, c.Fecha, c.Id
                  select new CuentaPorPagarReporte(c.Id, c.Proveedor, c.Referencia, s.Nombre, c.Fecha,
                      c.Vencimiento, c.Total, c.Pagado, c.Saldo, c.Estado, c.DiasParaVencer)).ToListAsync(ct);

    public async Task<IReadOnlyList<ProveedorReporte>> ProveedoresAsync(string sucursalId, DateOnly desde, DateOnly hasta, CancellationToken ct)
    {
        // Paridad con reportes.js: pagos ligados a una factura; no sumar nuevamente pagos administrativos.
        var compras = db.Compras.AsNoTracking().Where(c => c.Estado != "Anulada" && c.Fecha >= desde && c.Fecha <= hasta
            && (sucursalId == "all" || c.SucursalId == sucursalId));
        var pagos = from p in db.PagosProveedor.AsNoTracking()
                    join c in db.CuentasPorPagar.AsNoTracking() on p.CuentaPorPagarId equals c.Id
                    where p.Fecha >= desde && p.Fecha <= hasta && (sucursalId == "all" || p.SucursalId == sucursalId)
                    select new { c.ProveedorId, p.TotalUtilizado };
        var cuentas = db.CuentasPorPagarResumen.AsNoTracking().Where(c => sucursalId == "all" || c.SucursalId == sucursalId);
        return await db.Proveedores.AsNoTracking().OrderBy(p => p.Nombre.ToLower()).ThenBy(p => p.Id)
            .Select(p => new ProveedorReporte(p.Id, p.Nombre, p.Activo,
                compras.Where(c => c.ProveedorId == p.Id).Sum(c => (decimal?)c.Total) ?? 0,
                pagos.Where(c => c.ProveedorId == p.Id).Sum(c => (decimal?)c.TotalUtilizado) ?? 0,
                cuentas.Where(c => c.ProveedorId == p.Id && c.Saldo > 0).Sum(c => (decimal?)c.Saldo) ?? 0,
                cuentas.Where(c => c.ProveedorId == p.Id && c.Estado == "Vencida").Sum(c => (decimal?)c.Saldo) ?? 0))
            .ToListAsync(ct);
    }

    public async Task<ReporteComprasProductos> ComprasProductosAsync(FiltroComprasProductos filtro, CancellationToken ct)
    {
        var compras = db.Compras.AsNoTracking().Where(c => c.Estado != "Anulada" && c.Fecha >= filtro.Desde && c.Fecha <= filtro.Hasta
            && (filtro.SucursalId == "all" || c.SucursalId == filtro.SucursalId));
        // Las opciones dependen del periodo y sucursal, no del proveedor/tipo seleccionado.
        var proveedores = await compras.Select(c => c.ProveedorNombre).Where(p => p != "")
            .Distinct().OrderBy(p => p).ToListAsync(ct);
        if (!string.IsNullOrEmpty(filtro.Proveedor)) compras = compras.Where(c => c.ProveedorNombre == filtro.Proveedor);
        if (!string.IsNullOrEmpty(filtro.Tipo)) compras = compras.Where(c => c.Tipo == filtro.Tipo);

        var lineas = from compra in compras
                     join item in db.ItemsCompra.AsNoTracking() on compra.Id equals item.CompraId
                     select new { compra.Id, compra.ProveedorNombre, item.Producto, item.Cantidad, item.Subtotal, item.PrecioUnitario };
        var grupos = lineas.GroupBy(x => x.Producto.Trim().ToLower());
        var totales = await grupos.Select(g => new
        {
            Clave = g.Key, Producto = g.Min(x => x.Producto.Trim()), Cantidad = g.Sum(x => x.Cantidad),
            Total = g.Sum(x => x.Subtotal), Compras = g.Select(x => x.Id).Distinct().Count(),
            Min = g.Min(x => x.PrecioUnitario), Max = g.Max(x => x.PrecioUnitario)
        }).OrderByDescending(x => x.Total).ThenBy(x => x.Producto).ToListAsync(ct);
        var nombres = await lineas.Select(x => new { Clave = x.Producto.Trim().ToLower(), x.ProveedorNombre })
            .Distinct().ToListAsync(ct);
        var porProducto = nombres.GroupBy(x => x.Clave).ToDictionary(g => g.Key,
            g => string.Join(", ", g.Select(x => x.ProveedorNombre).OrderBy(x => x)));
        return new(totales.Select(x => new CompraProductoReporte(x.Producto!, x.Cantidad, x.Total, x.Compras,
            x.Cantidad == 0 ? 0 : decimal.Round(x.Total / x.Cantidad, 2, MidpointRounding.AwayFromZero),
            x.Min, x.Max, porProducto.GetValueOrDefault(x.Clave, ""))).ToArray(), proveedores);
    }
}
