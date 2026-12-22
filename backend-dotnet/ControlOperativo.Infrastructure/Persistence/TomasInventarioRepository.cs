using System.Text.Json;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Infrastructure.Persistence;

public sealed partial class TomasInventarioRepository(ControlOperativoDbContext db) : ITomasInventarioRepository
{
    public async Task<IReadOnlyList<TomaInventario>> ListarAsync(string branch, ActorInventario actor, CancellationToken ct)
    {
        ReglasConteoInventario.Autorizar(branch, actor);
        return await db.TomasInventario.AsNoTracking().Where(x => x.SucursalId == branch).OrderByDescending(x => x.CreadoAt).ToListAsync(ct);
    }

    public async Task<TomaInventarioDetalle> ObtenerAsync(string id, ActorInventario actor, CancellationToken ct)
    {
        var toma = await db.TomasInventario.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new KeyNotFoundException("Toma no encontrada.");
        ReglasConteoInventario.Autorizar(toma.SucursalId, actor);
        var items = await db.TomasInventarioItems.AsNoTracking().Where(x => x.TomaId == id).OrderBy(x => x.Nombre).ToListAsync(ct);
        if (toma.Estado == "En proceso" && items.Any(x => x.Referencia == null))
        {
            var sinRef = await db.TomasInventarioItems.Where(x => x.TomaId == id && x.Referencia == null).ToListAsync(ct);
            if (sinRef.Count > 0)
            {
                var existencias = await ExistenciasConVersionAsync(toma.SucursalId, sinRef.Select(x => x.ProductoId).ToArray(), ct);
                foreach (var item in sinRef)
                {
                    existencias.TryGetValue(item.ProductoId, out var stock);
                    item.Referencia = stock?.Cantidad ?? 0m;
                    item.VersionStock = stock?.VersionStock ?? "0";
                }
                await db.SaveChangesAsync(ct);
                items = await db.TomasInventarioItems.AsNoTracking().Where(x => x.TomaId == id).OrderBy(x => x.Nombre).ToListAsync(ct);
            }
        }
        return new(toma, items);
    }

    public async Task<string> CrearAsync(string branch, string nombre, string? categoria, ActorInventario actor, CancellationToken ct)
    {
        ReglasConteoInventario.Autorizar(branch, actor);
        if (string.IsNullOrWhiteSpace(nombre) || nombre.Trim().Length > 200)
            throw new InvalidOperationException("Escribe un nombre de hasta 200 caracteres para la toma.");
        var ubicacionValida = UbicacionInventario.EsBodega(branch)
            ? await db.Sucursales.AnyAsync(x => x.Id == branch && !x.Activa, ct)
            : await db.Sucursales.AnyAsync(x => x.Id == branch && x.Activa, ct);
        if (!ubicacionValida)
            throw new InvalidOperationException("La sucursal no está disponible.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var esBodega = UbicacionInventario.EsBodega(branch);
        var rawProductos = await db.Productos.AsNoTracking().Where(x => x.Activo).OrderBy(x => x.Id).ToListAsync(ct);
        var bpMap = esBodega
            ? await db.ProductosBodega.AsNoTracking().ToDictionaryAsync(x => x.ProductoId, StringComparer.Ordinal, ct)
            : new Dictionary<string, InventarioBodegaProducto>(StringComparer.Ordinal);
        var productos = rawProductos
            .Where(x =>
            {
                if (esBodega)
                {
                    bpMap.TryGetValue(x.Id, out var bp);
                    if (!ReglasBodegaCentral.EstaHabilitadoEnBodega(x.Tipo, bp?.Habilitado)) return false;
                    var cat = !string.IsNullOrWhiteSpace(bp?.CategoriaBodega) ? bp!.CategoriaBodega : (x.Categoria ?? "");
                    return string.IsNullOrEmpty(categoria) || string.Equals(cat, categoria, StringComparison.OrdinalIgnoreCase);
                }
                return string.IsNullOrEmpty(categoria) || x.Categoria == categoria;
            })
            .ToList();
        if (productos.Count == 0) throw new InvalidOperationException("No hay productos activos en el alcance seleccionado.");
        var ids = productos.Select(x => x.Id).ToArray();
        if (await db.TomasInventarioItems.AnyAsync(x => x.SucursalId == branch && x.Activo && ids.Contains(x.ProductoId), ct))
            throw new InvalidOperationException("Hay productos en otra toma pendiente de esta sucursal. Finalízala antes de crear otra.");
        var existencias = await ExistenciasConVersionAsync(branch, ids, ct);
        var toma = new TomaInventario { SucursalId = branch, Nombre = nombre.Trim(), CreadoPorUid = actor.Uid };
        db.TomasInventario.Add(toma);
        // Save parent before children; the foreign key also protects independent clients.
        await db.SaveChangesAsync(ct);
        foreach (var p in productos)
        {
            existencias.TryGetValue(p.Id, out var stock);
            bpMap.TryGetValue(p.Id, out var bp);
            var unit = esBodega && !string.IsNullOrWhiteSpace(bp?.UnidadBase) ? bp!.UnidadBase : p.Unidad;
            var cat = esBodega && !string.IsNullOrWhiteSpace(bp?.CategoriaBodega) ? bp!.CategoriaBodega : (p.Categoria ?? "");
            db.TomasInventarioItems.Add(new()
            {
                TomaId = toma.Id,
                SucursalId = branch,
                ProductoId = p.Id,
                Nombre = p.Nombre,
                Unidad = unit,
                Categoria = cat,
                Referencia = stock?.Cantidad ?? 0m,
                VersionStock = stock?.VersionStock ?? "0"
            });
        }
        Auditar(toma, actor, "Crear toma", new { Productos = productos.Count });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return toma.Id;
    }

    private async Task<TomaInventario> Bloquear(string id, ActorInventario actor, CancellationToken ct)
    {
        var toma = await db.TomasInventario.FromSqlInterpolated($"SELECT * FROM inventario_tomas WHERE id={id} FOR UPDATE").SingleOrDefaultAsync(ct)
            ?? throw new KeyNotFoundException("Toma no encontrada.");
        ReglasConteoInventario.Autorizar(toma.SucursalId, actor);
        return toma;
    }
    private static void EnProceso(TomaInventario toma, bool permitirInicial = false)
    {
        if (AperturaCentral.EsInicial(toma) && !permitirInicial) throw new InvalidOperationException("Utiliza el formulario de inventario inicial.");
        if (toma.Estado != "En proceso") throw new InvalidOperationException("La toma ya está finalizada y su historial no puede editarse.");
    }
    private async Task<TomaInventarioItem> Item(string id, string itemId, CancellationToken ct) =>
        await db.TomasInventarioItems.SingleOrDefaultAsync(x => x.Id == itemId && x.TomaId == id, ct)
        ?? throw new KeyNotFoundException("Producto de la toma no encontrado.");

    private async Task<StockSnapshot?> LockStockAsync(string branch, string product, CancellationToken ct)
    {
        // Same lock order as POS, purchases and manual adjustments; absent stocks are protected by the product lock.
        await db.Productos.FromSqlInterpolated($"SELECT * FROM productos WHERE id={product} FOR UPDATE").SingleAsync(ct);
        if (UbicacionInventario.EsBodega(branch))
        {
            var stock = await db.ExistenciasBodega.FromSqlInterpolated($"SELECT * FROM inventario_bodega_existencias WHERE producto_id={product} FOR UPDATE").SingleOrDefaultAsync(ct);
            var version = stock is null ? "0" : await db.Database.SqlQuery<string>($"SELECT xmin::text AS \"Value\" FROM inventario_bodega_existencias WHERE producto_id={product}").SingleAsync(ct);
            return new(stock?.Cantidad ?? 0m, version, null, stock);
        }
        var branchStock = await db.ExistenciasInventario.FromSqlInterpolated($"SELECT * FROM inventario_existencias WHERE sucursal_id={branch} AND producto_id={product} FOR UPDATE").SingleOrDefaultAsync(ct);
        var branchVersion = branchStock is null ? "0" : await db.Database.SqlQuery<string>($"SELECT xmin::text AS \"Value\" FROM inventario_existencias WHERE sucursal_id={branch} AND producto_id={product}").SingleAsync(ct);
        return new(branchStock?.Cantidad ?? 0m, branchVersion, branchStock, null);
    }

    public async Task IniciarAsync(string id, string itemId, ActorInventario actor, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var toma = await Bloquear(id, actor, ct);
        EnProceso(toma);
        var item = await Item(id, itemId, ct);
        var stock = await LockStockAsync(toma.SucursalId, item.ProductoId, ct);
        item.Referencia = stock?.Cantidad ?? 0;
        item.VersionStock = stock?.VersionStock ?? "0";
        item.Revision++;
        item.Estado = "Pendiente";
        item.Contado = item.Diferencia = null;
        item.ContadoAt = null;
        item.ContadoPorUid = null;
        item.Comentario = "";
        Auditar(toma, actor, "Iniciar conteo", new { item.ProductoId, item.Referencia, item.Revision });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<bool> ContarAsync(string id, string itemId, int revision, decimal contado, string? comentario, ActorInventario actor, CancellationToken ct)
    {
        ReglasConteoInventario.Diferencia(0, contado);
        if (comentario?.Length > 500) throw new InvalidOperationException("El comentario admite hasta 500 caracteres.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var toma = await Bloquear(id, actor, ct);
        EnProceso(toma);
        var item = await Item(id, itemId, ct);
        if (UbicacionInventario.EsBodega(toma.SucursalId) && contado % 1 != 0 &&
            await db.ProductosBodega.AnyAsync(b => b.ProductoId == item.ProductoId && !b.Fraccionable, ct))
            throw new InvalidOperationException("Este producto se cuenta en unidades enteras.");
        var soloComentario = item.Estado == "Contado" && item.Contado == contado;
        if (item.Referencia == null || item.Revision != revision || (item.Estado != "Pendiente" && !soloComentario))
            throw new InvalidOperationException("Inicia o reinicia el conteo antes de guardar. Otro usuario pudo actualizar esta fila.");
        if (soloComentario)
        {
            item.Revision++;
            item.Comentario = comentario?.Trim() ?? "";
            Auditar(toma, actor, "Guardar conteo", new { item.ProductoId, item.Referencia, item.Contado, item.Diferencia });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return true;
        }
        var actual = await LockStockAsync(toma.SucursalId, item.ProductoId, ct);
        var vigente = item.VersionStock == (actual?.VersionStock ?? "0");
        item.Revision++;
        item.Estado = vigente ? "Contado" : "Recontar";
        item.Comentario = comentario?.Trim() ?? "";
        if (vigente)
        {
            item.Contado = contado;
            item.Diferencia = ReglasConteoInventario.Diferencia(item.Referencia.Value, contado);
            item.ContadoAt = DateTime.UtcNow;
            item.ContadoPorUid = actor.Uid;
        }
        Auditar(toma, actor, vigente ? "Guardar conteo" : "Reconteo requerido", new { item.ProductoId, item.Referencia, item.Contado, item.Diferencia });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return vigente;
    }

    public async Task FinalizarAsync(string id, ActorInventario actor, CancellationToken ct, IReadOnlyDictionary<string, decimal?>? costos = null, int? revisionInicial = null)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var toma = await Bloquear(id, actor, ct);
        if (toma.Estado == "Finalizada") return; // Repeated submission never reapplies differences.
        EnProceso(toma, true);
        var apertura = AperturaCentral.EsInicial(toma) ? await LeerInicialAsync(actor, ct) : null;
        if (apertura != null && revisionInicial != apertura.Revision)
            throw new InvalidOperationException("La apertura cambió. Revisa el borrador actualizado antes de confirmar.");
        var items = await db.TomasInventarioItems.Where(x => x.TomaId == id).OrderBy(x => x.ProductoId).ToListAsync(ct);
        if (items.Count == 0 || items.Any(x => x.Estado != "Contado" || x.Diferencia == null))
            throw new InvalidOperationException("Completa todos los productos pendientes o con reconteo antes de finalizar.");
        foreach (var item in items)
        {
            var stock = await LockStockAsync(toma.SucursalId, item.ProductoId, ct);
            var before = stock?.Cantidad ?? 0;
            var difference = item.Diferencia!.Value;
            var after = ReglasConteoInventario.Aplicar(before, difference);
            item.Antes = before;
            item.Despues = after;
            item.Activo = false;
            // Solo las tomas de Bodega Central valorizan entradas; las sucursales conservan su comportamiento.
            var desglose = apertura?.Lineas.Where(l => l.ProductoId == item.ProductoId).ToArray();
            if (desglose != null)
            {
                await VerificarSinSaldo(item.ProductoId, item.Nombre, ct);
                var cfg = await db.ProductosBodega.AsNoTracking().SingleAsync(x => x.ProductoId == item.ProductoId, ct);
                if (!cfg.Habilitado || !await db.Productos.AnyAsync(p => p.Id == item.ProductoId && p.Activo, ct)
                    || desglose.Length == 0 || desglose.Sum(x => x.Total) != difference
                    || desglose.Any(x => x.Unidad != cfg.UnidadBase || (!cfg.Fraccionable && x.Total % 1 != 0)))
                    throw new InvalidOperationException($"Revisa las unidades y el desglose de {item.Nombre}.");
            }
            // El costo capturado en una toma ordinaria aplica solo a sobrantes de Bodega Central; la apertura usa su desglose.
            var valor = desglose == null && UbicacionInventario.EsBodega(toma.SucursalId) ? costos?.GetValueOrDefault(item.Id) : null;
            if (valor.HasValue && (difference <= 0m || valor <= 0m || valor > ReglasBodegaCentral.MaximoMonto || decimal.Round(valor.Value, 4) != valor))
                throw new InvalidOperationException($"Revise el costo de {item.Nombre}. Solo se valorizan entradas positivas.");
            if (difference == 0) continue;
            if (UbicacionInventario.EsBodega(toma.SucursalId))
            {
                var nowUtc = DateTime.UtcNow;
                var warehouseStock = stock?.Bodega ?? new InventarioBodegaExistencia { ProductoId = item.ProductoId };
                if (stock?.Bodega is null) db.ExistenciasBodega.Add(warehouseStock);
                decimal costoMovimiento;
                var sinCosto = 0m;
                if (desglose != null)
                {
                    // Apertura: la parte con costo entra valorizada a su promedio y la parte sin costo queda pendiente.
                    var promedio = AperturaCentral.Promedio(desglose);
                    var cantidadValorizada = difference - AperturaCentral.CantidadPendiente(desglose);
                    if (cantidadValorizada > 0m && promedio.HasValue)
                        ReglasBodegaCentral.AplicarEntradaCentral(warehouseStock, before, cantidadValorizada, promedio);
                    sinCosto = difference - (promedio.HasValue ? cantidadValorizada : 0m);
                    if (sinCosto > 0m)
                        ReglasBodegaCentral.AplicarEntradaCentral(warehouseStock, before + difference - sinCosto, sinCosto, null, pendiente: true);
                    costoMovimiento = promedio ?? 0m;
                    foreach (var linea in desglose.Where(x => x.Entrada.Lote != "" || x.Entrada.Vence.HasValue))
                    {
                        var f = linea.Entrada;
                        var costoLinea = AperturaCentral.CostoBase(linea);
                        db.LotesBodega.Add(new InventarioBodegaLote {
                            ProductoId = item.ProductoId, CodigoLote = f.Lote.Length > 0 ? f.Lote : $"INI-{Guid.NewGuid():N}",
                            CantidadInicial = linea.Total, CantidadDisponible = linea.Total, FechaVencimiento = f.Vence,
                            CostoUnitario = costoLinea ?? 0m, CostoPendiente = !costoLinea.HasValue,
                            ActorUid = actor.Uid, CreatedAt = nowUtc, UpdatedAt = nowUtc });
                    }
                }
                else if (difference > 0m)
                {
                    // Sobrante: con costo capturado entra valorizado; sin costo, al promedio vigente o pendiente.
                    (costoMovimiento, sinCosto) = ReglasBodegaCentral.AplicarEntradaCentral(warehouseStock, before, difference, valor);
                }
                else
                {
                    // Faltante: consume primero la parte pendiente de valorización.
                    sinCosto = ReglasBodegaCentral.AplicarSalidaCentral(warehouseStock, before, -difference, pendientePrimero: true);
                    costoMovimiento = -difference > sinCosto ? warehouseStock.CostoPromedio : 0m;
                }
                warehouseStock.Cantidad = after;
                warehouseStock.UpdatedAt = nowUtc;
                if (difference < 0m)
                {
                    var activeLots = await db.LotesBodega
                        .FromSqlInterpolated($"SELECT * FROM inventario_bodega_lotes WHERE producto_id={item.ProductoId} AND cantidad_disponible > 0 ORDER BY fecha_vencimiento ASC NULLS LAST, id ASC FOR UPDATE")
                        .ToListAsync(ct);
                    var lotMap = activeLots.ToDictionary(l => l.Id);
                    var deductions = ReglasBodegaCentral.CalcularDescuentoExcedenteLotesFefo(
                        after, activeLots.Select(l => (l.Id, l.CantidadDisponible)).ToArray());
                    foreach (var (lotId, qtyOut) in deductions)
                    {
                        var l = lotMap[lotId];
                        l.CantidadDisponible = decimal.Round(l.CantidadDisponible - qtyOut, 3, MidpointRounding.AwayFromZero);
                        l.UpdatedAt = nowUtc;
                    }
                }
                var product = await db.Productos.AsNoTracking().SingleAsync(x => x.Id == item.ProductoId, ct);
                db.MovimientosBodega.Add(new InventarioBodegaMovimiento {
                    ProductoId = item.ProductoId, Tipo = "Ajuste", Cantidad = difference, ExistenciaAnterior = before,
                    ExistenciaPosterior = after, CostoUnitario = costoMovimiento, CantidadSinCosto = sinCosto, Referencia = $"TOMA:{toma.Id}",
                    Observacion = $"Conteo físico {toma.Nombre}: sistema {item.Referencia}; contado {item.Contado}; diferencia {difference}. {item.Comentario}",
                    ActorUid = actor.Uid, CreatedAt = nowUtc
                });
            }
            else
            {
                var branchStock = stock?.Sucursal ?? new InventarioExistencia { SucursalId = toma.SucursalId, ProductoId = item.ProductoId };
                if (stock?.Sucursal is null) db.ExistenciasInventario.Add(branchStock);
                branchStock.Cantidad = after;
                branchStock.UpdatedAt = DateTime.UtcNow;
                db.MovimientosInventario.Add(new InventarioMovimiento {
                    Id = Guid.NewGuid().ToString(), SucursalId = toma.SucursalId, ProductoId = item.ProductoId, Tipo = "Ajuste",
                    Cantidad = difference, Referencia = $"TOMA:{toma.Id}", ActorUid = actor.Uid, CreatedAt = DateTime.UtcNow,
                    ExistenciaAnterior = before, ExistenciaPosterior = after,
                    Observacion = $"Conteo físico {toma.Nombre}: sistema {item.Referencia}; contado {item.Contado}; diferencia {difference}. {item.Comentario}"
                });
            }
        }
        toma.Estado = "Finalizada";
        toma.FinalizadoAt = DateTime.UtcNow;
        toma.FinalizadoPorUid = actor.Uid;
        Auditar(toma, actor, "Finalizar toma", items.Select(x => new { x.ProductoId, x.Referencia, x.Contado, x.Diferencia, x.Antes, x.Despues }));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private Task<Dictionary<string, ExistenciaConVersion>> ExistenciasConVersionAsync(string branch, string[] ids, CancellationToken ct) =>
        UbicacionInventario.EsBodega(branch)
            ? db.Database.SqlQuery<ExistenciaConVersion>($"""
                SELECT producto_id AS "ProductoId", cantidad AS "Cantidad", xmin::text AS "VersionStock"
                FROM inventario_bodega_existencias WHERE producto_id = ANY({ids})
                """).ToDictionaryAsync(x => x.ProductoId, ct)
            : db.Database.SqlQuery<ExistenciaConVersion>($"""
                SELECT producto_id AS "ProductoId", cantidad AS "Cantidad", xmin::text AS "VersionStock"
                FROM inventario_existencias
                WHERE sucursal_id = {branch} AND producto_id = ANY({ids})
                """).ToDictionaryAsync(x => x.ProductoId, ct);

    private sealed record ExistenciaConVersion(string ProductoId, decimal Cantidad, string VersionStock);
    private sealed record StockSnapshot(decimal Cantidad, string VersionStock, InventarioExistencia? Sucursal, InventarioBodegaExistencia? Bodega);

    private void Auditar(TomaInventario toma, ActorInventario actor, string accion, object datos) => db.Bitacora.Add(new BitacoraEvento {
        UsuarioUid = actor.Uid, UsuarioNombre = actor.Nombre, Rol = actor.Rol, SucursalId = toma.SucursalId,
        Modulo = "Inventario", Accion = accion, Entidad = "Toma física", EntidadId = toma.Id,
        Descripcion = $"{accion}: {toma.Nombre}", Resultado = "Exitoso", DatosNuevos = JsonSerializer.Serialize(datos),
        Ruta = "/inventario/tomas", Ip = actor.Ip
    });
}
