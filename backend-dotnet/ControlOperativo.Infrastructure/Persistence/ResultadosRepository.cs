using ControlOperativo.Domain.Entities;
using System.Text.Json;
using ControlOperativo.Application.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Infrastructure.Persistence;

public sealed class ResultadosRepository(ControlOperativoDbContext db) : IResultadosRepository
{
    private static readonly string[] IncomeKeys = ["ventasEfectivo", "ventasTarjeta", "ventasPedidosYa", "otrosIngresos"];
    private static readonly string[] CostKeys = ["compras", "gastos", "pagosOperativos", "comisionTarjeta", "comisionPedidosYa", "otrosEgresos"];
    private sealed class Bucket
    {
        public decimal ventasEfectivo, ventasTarjeta, ventasPedidosYa, otrosIngresos, compras, gastos, pagosOperativos, comisionTarjeta, comisionPedidosYa, otrosEgresos;
        public void Add(string key, decimal amount) { if (amount == 0) return; Set(key, Round(Get(key) + Round(amount))); }
        public decimal Get(string key) => key switch { "ventasEfectivo" => ventasEfectivo, "ventasTarjeta" => ventasTarjeta, "ventasPedidosYa" => ventasPedidosYa, "otrosIngresos" => otrosIngresos, "compras" => compras, "gastos" => gastos, "pagosOperativos" => pagosOperativos, "comisionTarjeta" => comisionTarjeta, "comisionPedidosYa" => comisionPedidosYa, "otrosEgresos" => otrosEgresos, _ => 0 };
        private void Set(string key, decimal value) { switch (key) { case "ventasEfectivo": ventasEfectivo=value; break; case "ventasTarjeta": ventasTarjeta=value; break; case "ventasPedidosYa": ventasPedidosYa=value; break; case "otrosIngresos": otrosIngresos=value; break; case "compras": compras=value; break; case "gastos": gastos=value; break; case "pagosOperativos": pagosOperativos=value; break; case "comisionTarjeta": comisionTarjeta=value; break; case "comisionPedidosYa": comisionPedidosYa=value; break; case "otrosEgresos": otrosEgresos=value; break; } }
        public ResultadoTotales Close() { var income=IncomeKeys.Sum(Get); var costs=CostKeys.Sum(Get); return new(ventasEfectivo,ventasTarjeta,ventasPedidosYa,otrosIngresos,compras,gastos,pagosOperativos,comisionTarjeta,comisionPedidosYa,otrosEgresos,Round(income),Round(costs),Round(income-costs),income==0?null:Round((income-costs)/income*100)); }
    }
    private sealed record Row(DateOnly Fecha, string SucursalId, string Sucursal, string Clave, string Tipo, decimal Monto);
    private sealed record Item(decimal Monto, string? Categoria);

    public async Task<ReporteResultados> ConsultarAsync(string sucursalId, DateOnly desde, DateOnly hasta, CancellationToken ct)
    {
        var branchEntities=await db.Sucursales.AsNoTracking().OrderBy(x=>x.Nombre).ToListAsync(ct);
        var branches = branchEntities.ToDictionary(x=>x.Id,x=>x.Nombre);
        if(sucursalId!="all"&&!branches.ContainsKey(sucursalId)) throw new ArgumentException("Sucursal inválida.");
        if(desde>hasta)throw new ArgumentException("El período de consulta no es válido.");
        // La fecha del reporte es la fecha de registro del hecho económico:
        // compra/factura, gasto, movimiento bancario o cierre de turno.
        var closureRows=await db.CierresCaja.AsNoTracking().Where(x=>x.Fecha>=desde&&x.Fecha<=hasta&&(sucursalId=="all"||x.SucursalId==sucursalId))
            .GroupBy(x=>new{x.Fecha,x.SucursalId}).Select(g=>new
            {
                g.Key.Fecha,g.Key.SucursalId,
                Cash=g.Sum(x=>x.VentasEfectivo),Card=g.Sum(x=>x.VentasTarjeta),Delivery=g.Sum(x=>x.VentasPedidosYa),
                CardFees=g.Sum(x=>x.ComisionTarjetaMonto),DeliveryFees=g.Sum(x=>x.ComisionPedidosYaMonto),
                FelSales=g.Where(x=>x.FelReportado).Sum(x=>x.VentasEfectivo+x.VentasTarjeta+x.VentasPedidosYa),
                FelTotal=g.Where(x=>x.FelReportado).Sum(x=>x.TotalFel),FelClosures=g.Count(x=>x.FelReportado),
                Estimated=g.Count(x=>!x.VentasConfirmadas)
            }).ToListAsync(ct);
        var rows=new List<Row>(); var fel=new Dictionary<string,(decimal ventas,decimal amount,int cierres)>();
        void Add(DateOnly date,string branch,string key,string type,decimal amount){var value=Round(amount);if(value==0)return;rows.Add(new(date,branch,branches.GetValueOrDefault(branch,branch),key,type,value));}
        foreach(var close in closureRows)
        {
            Add(close.Fecha,close.SucursalId,"ventasEfectivo","Ventas en efectivo",close.Cash);
            Add(close.Fecha,close.SucursalId,"ventasTarjeta","Ventas con tarjeta",close.Card);
            Add(close.Fecha,close.SucursalId,"ventasPedidosYa","PedidosYa",close.Delivery);
            Add(close.Fecha,close.SucursalId,"comisionTarjeta","Comisión de tarjeta",close.CardFees);
            Add(close.Fecha,close.SucursalId,"comisionPedidosYa","Comisión de PedidosYa",close.DeliveryFees);
            if(close.FelClosures>0)
            {
                fel[close.SucursalId]=(close.FelSales,close.FelTotal,close.FelClosures);
                var existing=fel.GetValueOrDefault("total");fel["total"]=(existing.ventas+close.FelSales,existing.amount+close.FelTotal,existing.cierres+close.FelClosures);
            }
        }
        var estimates=closureRows.Sum(x=>x.Estimated);

        var purchaseRows=await db.Compras.AsNoTracking().Where(x=>x.Estado!="Anulada"&&x.Fecha>=desde&&x.Fecha<=hasta&&(sucursalId=="all"||x.SucursalId==sucursalId))
            .GroupBy(x=>new{x.Fecha,x.SucursalId,x.ProveedorNombre}).Select(g=>new{g.Key.Fecha,g.Key.SucursalId,g.Key.ProveedorNombre,Monto=g.Sum(x=>x.Total)}).ToListAsync(ct);
        foreach(var row in purchaseRows)Add(row.Fecha,row.SucursalId,"compras",$"Compra · {row.ProveedorNombre}",row.Monto);

        var invoiceRows=await db.CuentasPorPagar.AsNoTracking().Where(x=>x.Estado!="Anulada"&&x.Fecha>=desde&&x.Fecha<=hasta&&(sucursalId=="all"||x.SucursalId==sucursalId)
                &&!db.Compras.Any(p=>p.CuentaPorPagarId==x.Id))
            .GroupBy(x=>new{x.Fecha,x.SucursalId,x.Proveedor}).Select(g=>new{g.Key.Fecha,g.Key.SucursalId,g.Key.Proveedor,Monto=g.Sum(x=>x.Total)}).ToListAsync(ct);
        foreach(var row in invoiceRows)Add(row.Fecha,row.SucursalId,"compras",$"Factura · {row.Proveedor}",row.Monto);

        // Los abonos a cuentas por pagar ya están reflejados en compras/facturas;
        // excluirlos evita duplicar el egreso y mantiene paridad con el reporte legado.
        var adminRows=await db.PagosAdministrativos.AsNoTracking().Where(x=>x.Fecha>=desde&&x.Fecha<=hasta&&(sucursalId=="all"||x.SucursalId==sucursalId)&&x.CuentaPorPagarId==null)
            .GroupBy(x=>new{x.Fecha,x.SucursalId,x.Tipo,x.PagadoPor}).Select(g=>new{g.Key.Fecha,g.Key.SucursalId,g.Key.Tipo,g.Key.PagadoPor,Monto=g.Sum(x=>x.Monto)}).ToListAsync(ct);
        foreach(var row in adminRows)Add(row.Fecha,row.SucursalId,"gastos",$"{row.Tipo} · {row.PagadoPor}",row.Monto);

        // Un gasto del turno a crédito ya figura como factura por su cuenta por pagar; se cuenta una sola vez.
        var expenseRows=await db.GastosCierre.AsNoTracking().Where(x=>x.Fecha>=desde&&x.Fecha<=hasta&&(sucursalId=="all"||x.SucursalId==sucursalId)
                &&!EF.Functions.ILike(x.Tipo,"Pago a proveedor")&&x.Monto>0&&x.FormaPago!=MedioPagoTurno.Credito)
            .GroupBy(x=>new{x.Fecha,x.SucursalId,x.Tipo}).Select(g=>new{g.Key.Fecha,g.Key.SucursalId,g.Key.Tipo,Monto=g.Sum(x=>x.Monto)}).ToListAsync(ct);
        foreach(var row in expenseRows)Add(row.Fecha,row.SucursalId,"gastos",string.IsNullOrWhiteSpace(row.Tipo)?"Gasto · histórico":"Gasto · "+row.Tipo,row.Monto);
        var incompleteExpenses=await db.GastosCierre.AsNoTracking().CountAsync(x=>x.Fecha>=desde&&x.Fecha<=hasta
            &&(sucursalId=="all"||x.SucursalId==sucursalId)&&x.Calidad=="Incompleto",ct);

        var payments=await db.PagosProveedor.AsNoTracking().Where(x=>x.Fecha>=desde&&x.Fecha<=hasta&&(sucursalId=="all"||x.SucursalId==sucursalId)
            &&x.CuentaPorPagarId==null&&x.PagoAdministrativoId==null&&(x.AperturaId==null||x.OrigenCierreId==null)
            &&!db.Compras.Any(c=>c.PagoId==x.Id)).Select(x=>new{x.Fecha,x.SucursalId,x.ItemsJson}).ToListAsync(ct);
        var bankRows=await db.MovimientosBancarios.AsNoTracking().Where(x=>x.Fecha>=desde&&x.Fecha<=hasta&&(sucursalId=="all"||x.SucursalId==sucursalId)
                &&x.Estado=="Registrado"&&x.Origen=="manual"&&x.SucursalId!=null&&new[]{"otro_ingreso","pago_servicio","otro_egreso"}.Contains(x.Tipo))
            .GroupBy(x=>new{x.Fecha,x.SucursalId,x.Tipo,x.Descripcion}).Select(g=>new{g.Key.Fecha,g.Key.SucursalId,g.Key.Tipo,g.Key.Descripcion,Monto=g.Sum(x=>x.Monto)}).ToListAsync(ct);
        foreach(var row in bankRows)
            Add(row.Fecha,row.SucursalId!,row.Tipo=="otro_ingreso"?"otrosIngresos":"otrosEgresos",
                string.IsNullOrWhiteSpace(row.Descripcion)?(row.Tipo=="otro_ingreso"?"Otro ingreso":"Egreso bancario"):row.Descripcion,row.Monto);
        foreach(var p in payments)
            foreach(var item in ParseItems(p.ItemsJson))Add(p.Fecha,p.SucursalId,"pagosOperativos",item.Categoria??"Pago operativo",item.Monto);
        var total=Sum(rows);var days=rows.GroupBy(x=>new{x.Fecha,x.SucursalId,x.Sucursal}).Select(g=>new ResultadoPeriodo(g.Key.Fecha,g.Key.SucursalId,g.Key.Sucursal,Sum(g))).OrderBy(x=>x.Fecha).ThenBy(x=>x.Sucursal).ToArray();
        var sites=rows.GroupBy(x=>new{x.SucursalId,x.Sucursal}).Select(g=>new ResultadoSucursal(g.Key.SucursalId,g.Key.Sucursal,Sum(g))).OrderBy(x=>x.Sucursal).ToArray();
        var types=rows.GroupBy(x=>new{x.Clave,x.Tipo}).Select(g=>new ResultadoTipo(g.Key.Clave,g.Key.Tipo,Round(g.Sum(x=>x.Monto)))).OrderBy(x=>x.Clave).ThenByDescending(x=>x.Monto).ToArray();
        ResultadoFel? felReport=fel.TryGetValue("total",out var grand)?new(grand.ventas,grand.amount,Round(grand.ventas-grand.amount),grand.cierres,fel.Where(x=>x.Key!="total").Select(x=>new ResultadoFelSucursal(x.Key,branches.GetValueOrDefault(x.Key,x.Key),x.Value.ventas,x.Value.amount,Round(x.Value.ventas-x.Value.amount),x.Value.cierres)).OrderBy(x=>x.Sucursal).ToArray()):null;
        return new(desde,hasta,total,days,sites,types,estimates,incompleteExpenses,felReport);
    }
    private static ResultadoTotales Sum(IEnumerable<Row> rows){var b=new Bucket();foreach(var x in rows)b.Add(x.Clave,x.Monto);return b.Close();}
    private static decimal Round(decimal n)=>decimal.Round(n,2,MidpointRounding.AwayFromZero);
    private static List<Item> ParseItems(string json){try{return JsonSerializer.Deserialize<List<Item>>(json,new JsonSerializerOptions(JsonSerializerDefaults.Web))??[];}catch(JsonException){return[];}}
}
