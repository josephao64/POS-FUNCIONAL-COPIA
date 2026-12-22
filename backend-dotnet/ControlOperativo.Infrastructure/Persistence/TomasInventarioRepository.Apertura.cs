using System.Text.Json;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Infrastructure.Persistence;

public sealed partial class TomasInventarioRepository
{
    public async Task AbrirInicialAsync(ActorInventario actor, CancellationToken ct)
    {
        var central = UbicacionInventario.BodegaCentralId;
        ReglasConteoInventario.Autorizar(central, actor);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await db.TomasInventario.AnyAsync(t => t.Id == AperturaCentral.Id, ct)) return;
        if (!await db.Sucursales.AnyAsync(s => s.Id == central && !s.Activa, ct))
            throw new InvalidOperationException("Central no está habilitada.");
        var toma = new TomaInventario { Id = AperturaCentral.Id, Nombre = "Inventario inicial · Bodega Central", SucursalId = central, CreadoPorUid = actor.Uid };
        db.TomasInventario.Add(toma);
        Auditar(toma, actor, "Abrir inventario inicial", new { toma.Id });
        await db.SaveChangesAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO inventario_bodega_apertura(toma_id) VALUES ({toma.Id})", ct);
        await tx.CommitAsync(ct);
    }

    private sealed record DatosInicial(int Revision, string Detalle);
    public async Task<AperturaCentral> LeerInicialAsync(ActorInventario actor, CancellationToken ct)
    {
        ReglasConteoInventario.Autorizar(UbicacionInventario.BodegaCentralId, actor);
        var doc = await db.Database.SqlQuery<DatosInicial>($"""
            SELECT revision AS "Revision", detalle::text AS "Detalle" FROM inventario_bodega_apertura WHERE toma_id={AperturaCentral.Id}
            """).SingleAsync(ct);
        return new(doc.Revision, JsonSerializer.Deserialize<List<LineaInicial>>(doc.Detalle)!);
    }

    private async Task VerificarSinSaldo(string id, string nombre, CancellationToken ct)
    {
        var stock = await LockStockAsync(UbicacionInventario.BodegaCentralId, id, ct);
        if ((stock?.Cantidad ?? 0m) != 0m || await db.MovimientosBodega.AnyAsync(m => m.ProductoId == id, ct)
            || await db.LotesBodega.AnyAsync(l => l.ProductoId == id && l.CantidadDisponible > 0, ct))
            throw new InvalidOperationException($"{nombre} ya tiene saldo o movimientos. Usa una toma ordinaria.");
    }

    public async Task GuardarInicialAsync(int revision, List<CapturaInicial> filas, int? quitar, ActorInventario actor, CancellationToken ct)
    {
        var id = AperturaCentral.Id;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var toma = await Bloquear(id, actor, ct);
        if (!AperturaCentral.EsInicial(toma)) throw new UnauthorizedAccessException();
        EnProceso(toma, true);
        var doc = await LeerInicialAsync(actor, ct);
        if (doc.Revision != revision) throw new InvalidOperationException("El borrador cambió. Revisa las cantidades antes de guardar.");
        var lineas = doc.Lineas.ToList();
        var afectados = new HashSet<string>();
        if (quitar is int pos)
        {
            if (pos < 0 || pos >= lineas.Count) throw new InvalidOperationException("Fila no encontrada.");
            afectados.Add(lineas[pos].ProductoId);
            lineas.RemoveAt(pos);
        }
        else
        {
            var catalogo = await (from p in db.Productos.AsNoTracking()
                                  join b in db.ProductosBodega.AsNoTracking() on p.Id equals b.ProductoId
                                  where p.Activo && b.Habilitado && p.Tipo != "Transformado"
                                  select new { p.Id, p.Nombre, p.Codigo, p.CodigoBarras, b.UnidadBase, b.Fraccionable }).ToListAsync(ct);
            var empaques = await db.PresentacionesEmpaque.AsNoTracking().Where(x => x.Activa).ToListAsync(ct);
            foreach (var f in filas)
            {
                var clave = f.Producto.Trim();
                var candidatos = catalogo.Where(p => clave.Length > 0 && (p.Id == clave
                    || string.Equals(p.Codigo, clave, StringComparison.OrdinalIgnoreCase)
                    || p.CodigoBarras == clave || string.Equals(p.Nombre, clave, StringComparison.OrdinalIgnoreCase))).ToArray();
                if (candidatos.Length != 1) throw new InvalidOperationException($"Producto inexistente, ambiguo o no habilitado: {clave}.");
                var p = candidatos[0];
                var empaque = empaques.SingleOrDefault(x => x.ProductoId == p.Id && string.Equals(x.Nombre, f.Empaque.Trim(), StringComparison.OrdinalIgnoreCase));
                if (f.Empaque.Trim().Length > 0 && empaque == null) throw new InvalidOperationException($"Presentación desconocida para {p.Nombre}.");
                if (f.Cantidad <= 0 || f.Cantidad > ReglasBodegaCentral.MaximoCantidad || decimal.Round(f.Cantidad,3) != f.Cantidad
                    || (empaque != null && f.Cantidad % 1 != 0) || f.Lote.Length > 60 || f.Contenido.Length > 4000
                    || f.Costo is decimal costo && (costo <= 0 || costo > ReglasBodegaCentral.MaximoMonto || decimal.Round(costo,4) != costo)
                    || f.Importe is decimal importe && (importe <= 0 || importe > ReglasBodegaCentral.MaximoMonto || decimal.Round(importe,2) != importe)
                    || (f.Costo.HasValue && f.Importe.HasValue))
                    throw new InvalidOperationException($"Revisa cantidad, lote y costo de {p.Nombre}. Indica el costo unitario o el importe total, no ambos.");
                var factor = empaque?.FactorConversion ?? 1m;
                var total = f.Cantidad * factor;
                if (empaque?.ContenidoVariable == true)
                {
                    total = ReglasBodegaCentral.ContenidoReal(f.Contenido, f.Cantidad);
                }
                else if (!string.IsNullOrWhiteSpace(f.Contenido)) throw new InvalidOperationException("Solo los empaques variables admiten contenido real.");
                if (total > ReglasBodegaCentral.MaximoCantidad || decimal.Round(total,3) != total || (!p.Fraccionable && total % 1 != 0))
                    throw new InvalidOperationException($"Cantidad incompatible con la unidad de {p.Nombre}.");
                var fila = new LineaInicial(p.Id,p.Nombre,p.UnidadBase,f with { Producto = p.Id, Empaque = empaque?.Nombre ?? "", Lote = f.Lote.Trim() },factor,total,actor.Uid);
                if (lineas.Any(x => x.Entrada == fila.Entrada || (x.ProductoId == p.Id && fila.Entrada.Lote.Length > 0 &&
                    string.Equals(x.Entrada.Lote, fila.Entrada.Lote, StringComparison.OrdinalIgnoreCase))))
                    throw new InvalidOperationException($"Fila o lote repetido de {p.Nombre}. Agrupa cantidades iguales antes de guardar.");
                lineas.Add(fila);
                afectados.Add(p.Id);
            }
        }
        foreach (var producto in afectados.OrderBy(x => x))
        {
            var grupo = lineas.Where(x => x.ProductoId == producto).ToArray();
            var item = await db.TomasInventarioItems.SingleOrDefaultAsync(i => i.TomaId == id && i.ProductoId == producto, ct);
            if (grupo.Length == 0)
            {
                if (item != null) db.TomasInventarioItems.Remove(item);
                continue;
            }
            var primera = grupo[0];
            await VerificarSinSaldo(producto, primera.Nombre, ct);
            if (item == null)
            {
                if (await db.TomasInventarioItems.AnyAsync(i => i.SucursalId == toma.SucursalId && i.Activo && i.ProductoId == producto, ct))
                    throw new InvalidOperationException($"{primera.Nombre} está en otra toma abierta.");
                item = new TomaInventarioItem { TomaId=id, SucursalId=toma.SucursalId, ProductoId=producto, Nombre=primera.Nombre, Unidad=primera.Unidad, Referencia=0m };
                db.TomasInventarioItems.Add(item);
            }
            var total = grupo.Sum(x => x.Total);
            if (total > ReglasBodegaCentral.MaximoCantidad || grupo.Any(x => AperturaCentral.CostoBase(x) is decimal costoBase
                    && (costoBase <= 0m || costoBase > ReglasBodegaCentral.MaximoMonto)))
                throw new InvalidOperationException("Cantidad o costo fuera de rango.");
            item.Contado = item.Diferencia = total;
            item.Estado="Contado";
            item.ContadoAt=DateTime.UtcNow;
            item.ContadoPorUid=actor.Uid;
            item.Revision++;
        }
        var json = JsonSerializer.Serialize(lineas);
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE inventario_bodega_apertura SET detalle=CAST({json} AS jsonb), revision=revision+1 WHERE toma_id={id}",ct);
        Auditar(toma, actor, "Guardar apertura", new { revision, afectados, quitar, filas });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }
}
