using System.Globalization;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Infrastructure.Persistence;

internal static class LotesProduccion
{
    public static Task<List<InventarioSucursalLote>> CargarAsync(ControlOperativoDbContext db, string sucursal,
        string[] productos, CancellationToken ct) =>
        db.LotesSucursal.FromSqlInterpolated($"""
            SELECT * FROM inventario_sucursal_lotes
            WHERE sucursal_id={sucursal} AND producto_id=ANY({productos}) AND disponible > 0 AND NOT anulado
            ORDER BY producto_id, fecha_ingreso, id
            FOR UPDATE
            """).ToListAsync(ct);

    public static Task<List<InventarioSucursalLote>> CargarParaDevolucionAsync(ControlOperativoDbContext db,
        string sucursal, string[] ids, CancellationToken ct) =>
        db.LotesSucursal.FromSqlInterpolated($"""
            SELECT * FROM inventario_sucursal_lotes
            WHERE sucursal_id={sucursal} AND id=ANY({ids}) AND NOT anulado
            ORDER BY producto_id, fecha_ingreso, id
            FOR UPDATE
            """).ToListAsync(ct);

    public static string AgregarDetalleKardex(string observacion, IReadOnlyList<LoteProduccionConsumido> lotes)
    {
        if (lotes.Count == 0) return observacion;
        var detalle = string.Join(", ", lotes.Select(x => $"{x.Codigo} ({x.Cantidad.ToString("0.###", CultureInfo.InvariantCulture)})"));
        return string.IsNullOrWhiteSpace(observacion) ? $"Lotes: {detalle}" : $"{observacion} · Lotes: {detalle}";
    }

    public static IReadOnlyList<LoteProduccionConsumido> Consumir(IReadOnlyList<InventarioSucursalLote> lotes,
        InventarioExistencia stock, decimal cantidad, string nombre, bool exigirConciliacion)
    {
        if (lotes.Count == 0) return [];
        if (lotes.Sum(x => x.Disponible) != stock.Cantidad)
        {
            if (exigirConciliacion)
                throw new InvalidOperationException($"Los lotes de {nombre} no concilian con el saldo de inventario de la sucursal.");
            return [];
        }

        var hoy = FechaOperativa.Hoy;
        var elegibles = lotes.Where(x => x.FechaVencimiento is null || x.FechaVencimiento >= hoy)
            .OrderBy(x => x.FechaIngreso).ThenBy(x => x.Id, StringComparer.Ordinal).ToArray();
        if (elegibles.Sum(x => x.Disponible) < cantidad)
            throw new InvalidOperationException($"Los lotes vigentes de {nombre} no cubren la cantidad solicitada.");

        var restantes = cantidad;
        var consumidos = new List<LoteProduccionConsumido>();
        foreach (var lote in elegibles)
        {
            var uso = Math.Min(lote.Disponible, restantes);
            if (uso == 0) break;
            lote.Disponible -= uso;
            restantes -= uso;
            consumidos.Add(new LoteProduccionConsumido(lote.Id, lote.Codigo, uso, lote.CostoUnitario));
        }
        return consumidos;
    }

    public static async Task AjustarExistenciasVigentesAsync(
        ControlOperativoDbContext db,
        string sucursal,
        Dictionary<string, decimal> stocks,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(sucursal) || stocks.Count == 0) return;
        var lotes = await db.LotesSucursal.AsNoTracking()
            .Where(x => x.SucursalId == sucursal && x.Disponible > 0 && !x.Anulado)
            .Select(x => new { x.ProductoId, x.Disponible, x.FechaVencimiento })
            .ToListAsync(ct);
        if (lotes.Count == 0) return;

        var hoy = FechaOperativa.Hoy;
        foreach (var group in lotes.GroupBy(x => x.ProductoId, StringComparer.Ordinal))
        {
            if (!stocks.TryGetValue(group.Key, out var stockActual)) continue;
            var totalLotes = group.Sum(x => x.Disponible);
            if (totalLotes != stockActual) continue;
            var vigente = group.Where(x => x.FechaVencimiento is null || x.FechaVencimiento >= hoy).Sum(x => x.Disponible);
            if (vigente < stockActual) stocks[group.Key] = vigente;
        }
    }
}
