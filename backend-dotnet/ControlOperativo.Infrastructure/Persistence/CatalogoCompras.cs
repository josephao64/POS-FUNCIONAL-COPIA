using ControlOperativo.Domain.Entities;

namespace ControlOperativo.Infrastructure.Persistence;

internal static class CatalogoCompras
{
    public static IQueryable<Producto> ProductosAdquiribles(this ControlOperativoDbContext db) =>
        db.Productos.Where(p => p.Activo && (p.Tipo == "Insumo" || p.Tipo == "NoTransformado")
            && !db.Recetas.Any(r => r.ProductoId == p.Id && r.Activa));
}
