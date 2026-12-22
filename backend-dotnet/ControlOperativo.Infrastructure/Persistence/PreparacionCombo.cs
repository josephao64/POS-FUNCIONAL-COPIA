using ControlOperativo.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace ControlOperativo.Infrastructure.Persistence;

internal sealed record PreparacionCombo(Producto Producto, string Nombre, decimal Cantidad,
    string Area, string Receta, string Preparacion, string? ComboRef = null)
{
    internal static async Task<Dictionary<string, Producto>> CargarAsync(ControlOperativoDbContext db,
        Dictionary<string, RecetaReglas.RecetaExpansionNodo> recetas, CancellationToken ct)
    {
        var ids = recetas.Values.SelectMany(r => r.Lineas).Where(l => l.DestinoCombo.Length > 0)
            .Select(l => l.ProductoId).Distinct().ToArray();
        if (ids.Length == 0) return [];
        return await db.Productos.AsNoTracking().Where(p => ids.Contains(p.Id) && p.Activo)
            .ToDictionaryAsync(p => p.Id, ct);
    }

    internal static IEnumerable<PreparacionCombo> Distribuir(Producto principal, string nombre, decimal cantidad,
        string receta, string preparacion, Dictionary<string, Producto> productos,
        Dictionary<string, RecetaReglas.RecetaExpansionNodo> recetas, Func<string,string> instrucciones,
        HashSet<string> areas, Func<string,bool> excluido)
    {
        if (!recetas.TryGetValue(principal.Id, out var nodo) || !nodo.Activa ||
            !nodo.Lineas.Any(l => l.DestinoCombo.Length > 0))
        {
            var area = principal.AreaPreparacionId;
            yield return new(principal, nombre, cantidad, area != null && areas.Contains(area)
                ? area : AreaPreparacionConstantes.CocinaGeneralId, receta, preparacion);
            yield break;
        }
        var referencia = Guid.NewGuid().ToString();
        // Una receta existente puede preparar los alimentos con insumos y añadir solo la bebida.
        var baseReceta = nodo.Lineas.Where(l => l.DestinoCombo.Length == 0).ToArray();
        if (baseReceta.Any(l => !excluido(l.ProductoId)))
        {
            var areaBase = principal.AreaPreparacionId;
            var detalleBase = JsonSerializer.Serialize(baseReceta.Select(l => new {
                id = l.ProductoId, nombre = l.Nombre, unidad = l.Unidad,
                cantidad = l.Cantidad / nodo.Rendimiento, excluido = excluido(l.ProductoId)
            }));
            yield return new(principal, nombre, cantidad,
                areaBase != null && areas.Contains(areaBase) ? areaBase : AreaPreparacionConstantes.CocinaGeneralId,
                detalleBase, preparacion, referencia);
        }
        foreach (var linea in nodo.Lineas.Where(l => l.DestinoCombo.Length > 0 && !excluido(l.ProductoId)))
        {
            if (!productos.TryGetValue(linea.ProductoId, out var p))
                throw new InvalidOperationException($"Revisa el componente {linea.Nombre} de {nombre}.");
            var destino = linea.DestinoCombo;
            if (destino == "directo" || (destino == "auto" && !p.RequiereCocina && string.IsNullOrWhiteSpace(p.AreaPreparacionId))) continue;
            if (destino == "auto") destino = string.IsNullOrWhiteSpace(p.AreaPreparacionId)
                ? AreaPreparacionConstantes.CocinaGeneralId : p.AreaPreparacionId;
            if (!areas.Contains(destino))
                throw new InvalidOperationException($"El área de {p.Nombre} no está activa.");
            var etiqueta = string.IsNullOrWhiteSpace(p.PresentacionNombre) ? p.Nombre : $"{p.Nombre} · {p.PresentacionNombre}";
            var detalle = recetas.TryGetValue(p.Id, out var sub) && sub.Activa
                ? JsonSerializer.Serialize(sub.Lineas.Select(i => new { id = i.ProductoId, nombre = i.Nombre,
                    unidad = i.Unidad, cantidad = i.Cantidad / sub.Rendimiento, excluido = false })) : "[]";
            yield return new(p, $"{etiqueta} · Combo: {nombre}", cantidad * linea.Cantidad / nodo.Rendimiento,
                destino, detalle, instrucciones(p.Id), referencia);
        }
    }
}
