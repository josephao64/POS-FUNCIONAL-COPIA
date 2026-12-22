using System.Text.Json;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Infrastructure.Persistence;

public sealed class ProveedoresRepository(ControlOperativoDbContext db) : IProveedoresRepository
{
    public async Task<IReadOnlyList<ProveedorResumen>> ListarAsync(string sucursalId, CancellationToken cancellationToken)
    {
        // Correlated aggregates preserve providers without documents: zero balance,
        // and no due date. No nullable joined aggregate is materialized as a value type.
        var accounts = db.CuentasPorPagarResumen.AsNoTracking()
            .Where(c => sucursalId == "all" || c.SucursalId == sucursalId);
        return await db.Proveedores.AsNoTracking()
            .OrderByDescending(p => p.Activo).ThenBy(p => p.Nombre.ToLower())
            .Select(p => new ProveedorResumen(p.Id, p.Nombre, p.NombreComercial, p.Nit, p.Telefono, p.Contacto,
                p.Direccion, p.Observaciones, p.DiasCredito, p.Activo,
                accounts.Where(c => c.ProveedorId == p.Id && c.Saldo > 0).Sum(c => (decimal?)c.Saldo) ?? 0m,
                accounts.Where(c => c.ProveedorId == p.Id && c.Estado == "Vencida").Sum(c => (decimal?)c.Saldo) ?? 0m,
                accounts.Where(c => c.ProveedorId == p.Id && c.Saldo > 0).Min(c => (DateOnly?)c.Vencimiento)))
            .ToListAsync(cancellationToken);
    }
    public async Task<ProveedorResumen?> ObtenerAsync(string id, string sucursalId, CancellationToken cancellationToken)
    {
        var p = await db.Proveedores.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        return p is null ? null : new ProveedorResumen(p.Id, p.Nombre, p.NombreComercial, p.Nit, p.Telefono,
            p.Contacto, p.Direccion, p.Observaciones, p.DiasCredito, p.Activo, 0, 0, null);
    }

    public async Task<ProveedorDetalle?> DetalleAsync(string id, string sucursalId, CancellationToken ct)
    {
        var provider = await db.Proveedores.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (provider is null) return null;
        var docs = await db.CuentasPorPagarResumen.AsNoTracking().Where(c => c.ProveedorId == id
                && (sucursalId == "all" || c.SucursalId == sucursalId))
            .OrderBy(c => c.Estado == "Anulada").ThenByDescending(c => c.Saldo > 0).ThenBy(c => c.Vencimiento).ThenByDescending(c => c.Fecha)
            .Select(c => new ProveedorDocumentoItem(c.Id, c.SucursalId, c.Tipo, c.Referencia, c.Fecha, c.Vencimiento, c.VencimientoManual,
                c.Total, c.Pagado, c.Saldo, c.Estado, c.DiasParaVencer)).ToListAsync(ct);
        var accountIds = docs.Select(x => x.Id).ToArray();
        var purchases = await db.Compras.AsNoTracking()
            .Where(x => x.ProveedorId == id && x.CuentaPorPagarId != null && accountIds.Contains(x.CuentaPorPagarId))
            .Select(x => new { x.CuentaPorPagarId, x.Id, x.SucursalId, x.AperturaId, x.CierreId, x.PagoId, x.Tipo, x.Estado, x.AnuladaAt, x.AnuladaPorNombre, x.AnuladaMotivo })
            .ToListAsync(ct);
        var openingIds = purchases.Where(x => x.AperturaId != null).Select(x => x.AperturaId!).Distinct().ToArray();
        var openShifts = openingIds.Length == 0
            ? new HashSet<string>(StringComparer.Ordinal)
            : (await db.AperturasCaja.AsNoTracking().Where(a => openingIds.Contains(a.Id) && a.Estado == "Abierto").Select(a => a.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var linked = purchases.ToLookup(x => (x.CuentaPorPagarId, x.SucursalId));
        docs = docs.Select(doc =>
        {
            var matches = linked[(doc.Id, doc.SucursalId)].ToArray();
            if (matches.Length != 1) return doc;
            var purchase = matches[0];
            var active = purchase.Estado != "Anulada" && doc.Estado != "Anulada";
            var shiftClosed = purchase.CierreId != null || (purchase.AperturaId != null && !openShifts.Contains(purchase.AperturaId));
            return doc with
            {
                CompraId = purchase.Id,
                PuedeEditarCompra = active && purchase.Tipo == "Crédito"
                    && purchase.AperturaId == null && purchase.CierreId == null && purchase.PagoId == null
                    && purchase.SucursalId != UbicacionInventario.BodegaCentralId,
                PuedeAnularCompra = active && !shiftClosed && doc.Pagado == 0m,
                AnuladaAt = purchase.AnuladaAt,
                AnuladaPor = purchase.AnuladaPorNombre,
                AnuladaMotivo = purchase.AnuladaMotivo
            };
        }).ToList();
        var payments = await (from payment in db.PagosProveedor.AsNoTracking()
                              join account in db.CuentasPorPagar.AsNoTracking() on payment.CuentaPorPagarId equals account.Id
                              join liquidation0 in db.Liquidaciones.AsNoTracking() on payment.LiquidacionId equals liquidation0.Id into liquidations
                              from liquidation in liquidations.DefaultIfEmpty()
                              where account.ProveedorId == id && (sucursalId == "all" || account.SucursalId == sucursalId)
                              orderby payment.CreatedAt descending
                              select new { Payment = payment, account.Referencia, LiquidationFile = liquidation == null ? null : liquidation.ArchivoUrl }).ToListAsync(ct);
        var paymentRows = payments.Select(x => new ProveedorPagoItem(x.Payment.Id, x.Payment.Fecha, x.Payment.CreatedAt,
            x.Payment.TotalUtilizado, x.Referencia, JsonName(x.Payment.CreatedByJson), JsonFileUrl(x.Payment.ItemsJson) ?? x.LiquidationFile ?? "")).ToArray();
        var activeDocs = docs.Where(x => x.Estado != "Anulada").ToArray();
        var outstanding = activeDocs.Where(x => x.Saldo > 0).ToArray();
        var totals = new ProveedorTotales(activeDocs.Sum(x => x.Total), activeDocs.Sum(x => x.Pagado), outstanding.Sum(x => x.Saldo),
            activeDocs.Where(x => x.Estado == "Vencida").Sum(x => x.Saldo), outstanding.Where(x => x.Vencimiento is not null).MinBy(x => x.Vencimiento)?.Vencimiento);
        var summary = new ProveedorResumen(provider.Id, provider.Nombre, provider.NombreComercial, provider.Nit, provider.Telefono,
            provider.Contacto, provider.Direccion, provider.Observaciones, provider.DiasCredito, provider.Activo, totals.Saldo,
            totals.Vencido, totals.ProximoVencimiento);
        return new ProveedorDetalle(summary, totals, docs, paymentRows);
    }

    private static string JsonName(string? json)
    {
        try { using var document = JsonDocument.Parse(json ?? "{}"); return document.RootElement.TryGetProperty("username", out var name) ? name.GetString() ?? "" : ""; }
        catch (JsonException) { return ""; }
    }
    private static string? JsonFileUrl(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind == JsonValueKind.Array && document.RootElement.GetArrayLength() > 0
                && document.RootElement[0].TryGetProperty("fileUrl", out var url)) return url.GetString();
        }
        catch (JsonException) { }
        return null;
    }

    public async Task<string> CrearAsync(ProveedorDatos datos, string actorUid, string actorNombre, string actorRol, string? sucursal, string? ip, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var provider = new Proveedor { Id = Guid.NewGuid().ToString(), CreatedBy = actorUid, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };
        Apply(provider, datos);
        db.Proveedores.Add(provider);
        await db.SaveChangesAsync(cancellationToken);
        AddAudit(actorUid, actorNombre, actorRol, sucursal, ip, "Crear", provider.Id, null, datos);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return provider.Id;
    }

    public async Task<bool> ActualizarAsync(string id, ProveedorDatos datos, string actorUid, string actorNombre, string actorRol, string? sucursal, string? ip, CancellationToken cancellationToken)
    {
        var provider = await db.Proveedores.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (provider is null) return false;
        var before = Snapshot(provider);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        Apply(provider, datos);
        provider.UpdatedAt = DateTime.UtcNow;
        var action = before.Activo == datos.Activo ? "Modificar" : datos.Activo ? "Habilitar" : "Deshabilitar";
        AddAudit(actorUid, actorNombre, actorRol, sucursal, ip, action, id, before, datos);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private void AddAudit(string uid, string name, string role, string? branch, string? ip, string action, string id, object? before, object after) =>
        db.Bitacora.Add(new BitacoraEvento
        {
            UsuarioUid = uid, UsuarioNombre = name, Rol = role, SucursalId = branch,
            Modulo = "Proveedores", Accion = action, Entidad = "Proveedor", EntidadId = id,
            Descripcion = $"{action} proveedor: {((ProveedorDatos)after).Nombre}", Resultado = "Exitoso",
            DatosAnteriores = before is null ? null : JsonSerializer.Serialize(before),
            DatosNuevos = JsonSerializer.Serialize(after), Ruta = "/proveedores", Ip = ip
        });

    private static void Apply(Proveedor p, ProveedorDatos d)
    {
        p.Nombre = d.Nombre; p.NombreComercial = d.NombreComercial; p.Nit = d.Nit; p.Telefono = d.Telefono;
        p.Contacto = d.Contacto; p.Direccion = d.Direccion; p.Observaciones = d.Observaciones;
        p.DiasCredito = d.DiasCredito; p.Activo = d.Activo;
    }

    private static ProveedorDatos Snapshot(Proveedor p) => new(p.Nombre, p.NombreComercial, p.Nit, p.Telefono,
        p.Contacto, p.Direccion, p.Observaciones, p.DiasCredito, p.Activo);
}
