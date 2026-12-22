using System.Text.Json;
using ControlOperativo.Application.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Infrastructure.Persistence;

public sealed class HistorialPagosRepository(ControlOperativoDbContext db) : IHistorialPagosRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private sealed record Item(decimal Monto, string? Categoria, string? Ref, string? FileUrl, string? Descripcion);
    private sealed record Gasto(decimal Cantidad, string? Tipo, string? Categoria, string? Beneficiario, string? Descripcion,
        string? FormaPago, string? Referencia, string? Ref, string? Observacion, string? FileUrl, DateTime? RegistradoAt);
    private sealed record Actor(string? Username);

    public async Task<IReadOnlyList<MovimientoPago>> ListarAsync(string sucursalId, DateOnly desde, DateOnly hasta, CancellationToken ct)
    {
        var branches = await db.Sucursales.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Nombre, ct);
        var debts = await db.CuentasPorPagar.AsNoTracking().ToDictionaryAsync(x => x.Id, ct);
        var users = await db.Usuarios.AsNoTracking().ToDictionaryAsync(x => x.Uid, x => x.Username, ct);
        var pagos = await db.PagosProveedor.AsNoTracking().Where(x => x.Fecha >= desde && x.Fecha <= hasta && x.PagoAdministrativoId == null
            && (sucursalId == "all" || x.SucursalId == sucursalId)).ToListAsync(ct);
        var cierres = await db.CierresCaja.AsNoTracking().Where(x => x.Fecha >= desde && x.Fecha <= hasta
            && (sucursalId == "all" || x.SucursalId == sucursalId)).ToListAsync(ct);
        var administrativos = await db.PagosAdministrativos.AsNoTracking().Where(x => x.Fecha >= desde && x.Fecha <= hasta
            && (sucursalId == "all" || x.SucursalId == sucursalId)).ToListAsync(ct);
        var liquidaciones = await db.Liquidaciones.AsNoTracking().Where(x => x.FechaCierre >= desde && x.FechaCierre <= hasta
            && (sucursalId == "all" || x.SucursalId == sucursalId)).ToDictionaryAsync(x => x.Id, ct);
        var result = new List<MovimientoPago>();

        foreach (var p in administrativos)
        {
            debts.TryGetValue(p.CuentaPorPagarId ?? "", out var debt);
            result.Add(new($"adm:{p.Id}", p.Fecha, p.CreatedAt, p.SucursalId, branches.GetValueOrDefault(p.SucursalId, ""),
                p.CuentaPorPagarId is null ? "gasto" : "proveedor", p.Tipo, p.Beneficiario, p.Descripcion, p.FormaPago, p.PagadoPor,
                p.Monto, string.IsNullOrWhiteSpace(p.Referencia) ? debt?.Referencia ?? "" : p.Referencia, p.ArchivoUrl, p.Observacion,
                "Pago administrativo", "", users.GetValueOrDefault(p.CreatedBy, p.CreatedBy)));
        }

        foreach (var p in pagos)
        {
            debts.TryGetValue(p.CuentaPorPagarId ?? "", out var debt);
            liquidaciones.TryGetValue(p.LiquidacionId ?? "", out var liq);
            var items = ParseList<Item>(p.ItemsJson);
            for (var i = 0; i < items.Count; i++)
            {
                var it = items[i]; if (it.Monto <= 0) continue;
                var forma = string.IsNullOrWhiteSpace(p.FormaPago) ? "Efectivo" : p.FormaPago;
                var pagadoPor = forma is "Transferencia" or "Cheque" ? "Cuenta bancaria del negocio" : "Sucursal";
                string grupo, tipo, beneficiario, descripcion, referencia, origen, observacion = "", archivo = it.FileUrl ?? "";
                if (p.LiquidacionId is not null)
                {
                    observacion = liq?.Observacion ?? ""; referencia = liq?.Referencia ?? it.Ref ?? ""; archivo = liq?.ArchivoUrl ?? archivo;
                    if (p.CuentaPorPagarId is not null) { grupo = "proveedor"; tipo = "Pago a proveedor"; beneficiario = debt?.Proveedor ?? it.Descripcion ?? ""; descripcion = $"Pago factura {debt?.Referencia ?? it.Ref ?? "s/ref."}"; }
                    else { grupo = "otro"; tipo = liq?.TipoPago is { Length: > 0 } tp ? tp : "Otro pago autorizado"; beneficiario = liq?.Beneficiario ?? ""; descripcion = liq?.Descripcion ?? it.Descripcion ?? ""; }
                    origen = "Liquidación de cierre";
                }
                else if (p.CuentaPorPagarId is not null)
                {
                    grupo = "proveedor"; tipo = "Pago a proveedor"; beneficiario = debt?.Proveedor ?? it.Descripcion ?? "";
                    referencia = it.Ref ?? debt?.Referencia ?? ""; descripcion = $"Pago factura {debt?.Referencia ?? it.Ref ?? "s/ref."}";
                    origen = p.OrigenCierreId is null ? "Cuentas por pagar" : "Cierre de caja";
                }
                else if (p.OrigenCierreId is not null && it.Categoria == "Compras")
                {
                    var parts = (it.Descripcion ?? "").Split(" · ", 2); grupo = "proveedor"; tipo = "Compra de contado"; beneficiario = parts[0];
                    descripcion = parts.Length > 1 ? parts[1] : "Compra de contado"; referencia = it.Ref ?? ""; origen = "Cierre de caja";
                }
                else { grupo = "gasto"; tipo = it.Categoria ?? "Gasto"; beneficiario = ""; descripcion = it.Descripcion ?? ""; referencia = it.Ref ?? ""; origen = "Pagos del turno"; }
                Actor? actor = Parse<Actor>(p.CreatedByJson);
                result.Add(new($"{p.Id}:{i}", p.Fecha, p.CreatedAt, p.SucursalId, branches.GetValueOrDefault(p.SucursalId, ""), grupo, tipo,
                    beneficiario, descripcion, forma, pagadoPor, it.Monto, referencia, archivo, observacion, origen, TurnoName(p.TurnoId), actor?.Username ?? ""));
            }
        }

        foreach (var c in cierres)
        {
            var gastos = ParseList<Gasto>(c.GastosJson);
            for (var i = 0; i < gastos.Count; i++)
            {
                var g = gastos[i]; if (g.Cantidad <= 0 || g.Tipo == "Pago a proveedor") continue;
                var forma = string.IsNullOrWhiteSpace(g.FormaPago) ? "Efectivo" : g.FormaPago;
                result.Add(new($"{c.Id}:g{i}", c.Fecha, g.RegistradoAt ?? c.CierreAt ?? c.CreatedAt, c.SucursalId,
                    branches.GetValueOrDefault(c.SucursalId, ""), "gasto", g.Tipo ?? g.Categoria ?? "Gasto", g.Beneficiario ?? "",
                    g.Descripcion ?? "", forma, forma is "Transferencia" or "Cheque" ? "Cuenta bancaria del negocio" : "Sucursal",
                    g.Cantidad, g.Referencia ?? g.Ref ?? "", g.FileUrl ?? "", g.Observacion ?? "", "Cierre de caja", TurnoName(c.TurnoId), c.Username));
            }
        }

        var yaVinculadas = pagos.Where(p => p.LiquidacionId is not null).Select(p => p.LiquidacionId!).ToHashSet();
        foreach (var liq in liquidaciones.Values)
        {
            if (liq.Estado != "Registrado" || liq.Monto <= 0 || yaVinculadas.Contains(liq.Id)) continue;
            var (grupo, tipo, beneficiario, descripcion, forma) = liq.Tipo switch
            {
                "deposito" => ("otro", "Depósito de liquidación", liq.Banco, liq.Observacion, "Efectivo"),
                "duena" => ("otro", "Entrega de liquidación", liq.Recibio, liq.Observacion, "Efectivo"),
                "reserva" => ("otro", "Reserva de liquidación", "", liq.Observacion, "Efectivo"),
                "caja_fuerte" => ("otro", "Caja fuerte", "", liq.Observacion, "Efectivo"),
                _ => ("otro", "Liquidación", liq.Beneficiario, liq.Descripcion.Length > 0 ? liq.Descripcion : liq.Observacion, string.IsNullOrWhiteSpace(liq.FormaPago) ? "Efectivo" : liq.FormaPago)
            };
            Actor? actor = Parse<Actor>(liq.CreatedByJson);
            result.Add(new($"liq:{liq.Id}", liq.FechaCierre, liq.FechaAt, liq.SucursalId, branches.GetValueOrDefault(liq.SucursalId, ""),
                grupo, tipo, beneficiario, descripcion, forma, "Sucursal", liq.Monto, liq.Referencia, liq.ArchivoUrl, liq.Observacion,
                "Liquidación de cierre", TurnoName(liq.TurnoId), actor?.Username ?? ""));
        }
        return result.OrderBy(x => x.FechaAt).ToArray();
    }

    private static List<T> ParseList<T>(string json) { try { return JsonSerializer.Deserialize<List<T>>(json, JsonOptions) ?? []; } catch (JsonException) { return []; } }
    private static T? Parse<T>(string? json) { try { return string.IsNullOrWhiteSpace(json) ? default : JsonSerializer.Deserialize<T>(json, JsonOptions); } catch (JsonException) { return default; } }
    private static string TurnoName(string? turno) => turno switch { "dia" => "Día", "noche" => "Noche", "dia_completo" => "Día completo", _ => "" };
}
