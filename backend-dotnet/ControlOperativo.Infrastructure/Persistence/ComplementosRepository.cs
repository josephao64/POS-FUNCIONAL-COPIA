using System.Data;
using System.Text.Json;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Infrastructure.Persistence;

public sealed class ComplementosRepository(ControlOperativoDbContext db) : IComplementosRepository
{
    public async Task<ComplementosProducto?> ObtenerAsync(string id, CancellationToken ct)
    {
        var principal = await db.Productos.AsNoTracking().Where(p => p.Id == id && p.Tipo != "Insumo")
            .Select(p => new { p.Id, p.Nombre }).SingleOrDefaultAsync(ct);
        if (principal is null) return null;

        var ids = await db.ProductoComplementos.AsNoTracking().Where(x => x.ProductoId == id)
            .Select(x => x.ComplementoId).ToArrayAsync(ct);
        var opciones = await db.Productos.AsNoTracking()
            .Where(p => p.Id != id && (ids.Contains(p.Id) || (p.Activo && p.Tipo == "NoTransformado")))
            .OrderByDescending(p => ids.Contains(p.Id)).ThenBy(p => p.Nombre).ThenBy(p => p.Id)
            .Select(p => new ComplementoCatalogo(p.Id, p.Nombre, p.Unidad, p.Activo && p.Tipo == "NoTransformado", ids.Contains(p.Id)))
            .ToListAsync(ct);
        return new(principal.Id, principal.Nombre, opciones);
    }

    public async Task<bool> GuardarAsync(string id, IReadOnlyList<string> opciones, string actor, string usuario, string? ip, CancellationToken ct)
    {
        var ids = opciones.Distinct(StringComparer.Ordinal).ToArray();
        if (ids.Length > 100 || ids.Length != opciones.Count || ids.Contains(id))
            throw new InvalidOperationException("Selecciona hasta 100 productos distintos del producto principal.");

        await using var tx = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct) : null;
        var principal = await db.Productos.FromSqlInterpolated($"SELECT * FROM productos WHERE id={id} FOR UPDATE").SingleOrDefaultAsync(ct);
        if (principal is null || principal.Tipo == "Insumo") return false;
        if (await db.Productos.CountAsync(p => ids.Contains(p.Id) && p.Activo && p.Tipo == "NoTransformado", ct) != ids.Length)
            throw new InvalidOperationException("Solo puedes vincular productos directos activos.");
        if (await (from recipe in db.Recetas
                   join ingredient in db.RecetaIngredientes on recipe.Id equals ingredient.RecetaId
                   where recipe.ProductoId == id && ids.Contains(ingredient.ProductoId)
                   select ingredient.Id).AnyAsync(ct))
            throw new InvalidOperationException("Retira de la receta base los productos que se eligen como complemento.");

        var actuales = await db.ProductoComplementos.Where(x => x.ProductoId == id).ToListAsync(ct);
        var anteriores = actuales.Select(x => x.ComplementoId).Order(StringComparer.Ordinal).ToArray();
        var nuevos = ids.Order(StringComparer.Ordinal).ToArray();
        if (!anteriores.SequenceEqual(nuevos))
        {
            db.ProductoComplementos.RemoveRange(actuales.Where(x => !ids.Contains(x.ComplementoId)));
            db.ProductoComplementos.AddRange(ids.Except(anteriores).Select(x => new ProductoComplemento { ProductoId = id, ComplementoId = x }));
            db.Bitacora.Add(new BitacoraEvento
            {
                UsuarioUid = actor, UsuarioNombre = usuario, Rol = "superadmin", Modulo = "Productos",
                Accion = "Configurar complementos", Entidad = "Producto", EntidadId = id,
                Descripcion = principal.Nombre, Resultado = "Exitoso", Ruta = "/productos/complementos", Ip = ip,
                DatosAnteriores = JsonSerializer.Serialize(anteriores), DatosNuevos = JsonSerializer.Serialize(nuevos)
            });
            await db.SaveChangesAsync(ct);
        }
        if (tx is not null) await tx.CommitAsync(ct);
        return true;
    }
}
