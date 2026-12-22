using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

internal static class MermasChecks
{
    private static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception("Fallo mermas: " + name);
        Console.WriteLine("OK: Mermas: " + name);
    }
    private static void Reject<T>(Action action) where T : Exception
    {
        try { action(); } catch (T) { return; }
        throw new Exception("Se esperaba " + typeof(T).Name);
    }
    public static void RunUnit()
    {
        foreach (var unit in new[] { "kg", "Litro", "ML", "LIBRA", "Galón", "g" }) ReglasMerma.ValidarCantidad(1.125m, unit);
        foreach (var unit in new[] { "Unidad", "Caja", "Paquete", "Docena" }) Reject<InvalidOperationException>(() => ReglasMerma.ValidarCantidad(.5m, unit));
        foreach (var qty in new[] { 0m, -1m, .0001m }) Reject<InvalidOperationException>(() => ReglasMerma.ValidarCantidad(qty, "KG"));
        foreach (var role in new[] { "superadmin", "encargado", "produccion" }) ReglasMerma.Autorizar("s1", new("u", "qa", role, "s1", null));
        ReglasMerma.Autorizar(UbicacionInventario.BodegaCentralId, new("u", "qa", "inventario", null, null));
        foreach (var role in new[] { "admin", "viewer", "cocina", "abastecimiento" }) Reject<UnauthorizedAccessException>(() => ReglasMerma.Autorizar("s1", new("u", "qa", role, "s1", null)));
        Reject<UnauthorizedAccessException>(() => ReglasMerma.Autorizar("s2", new("u", "qa", "produccion", "s1", null)));
        Reject<UnauthorizedAccessException>(() => ReglasMerma.Autorizar("s1", new("u", "qa", "inventario", "s1", null)));
        Check(true, "cantidades, unidades y límites de roles aprobados");
    }

    public static async Task RunPostgresAsync(string connection)
    {
        var cs = new NpgsqlConnectionStringBuilder(connection);
        if (cs.Database?.EndsWith("_mermas_test", StringComparison.Ordinal) != true || cs.Host is not ("localhost" or "127.0.0.1"))
            throw new InvalidOperationException("Solo una base local nueva y aislada terminada en _mermas_test.");
        var options = new DbContextOptionsBuilder<ControlOperativoDbContext>().UseNpgsql(connection).Options;
        ControlOperativoDbContext Context() => new(options);
        var actor = new ActorInventario("qa-mermas", "qa-mermas", "produccion", "qa-merma-s1", "127.0.0.1");
        await using (var db = Context())
        {
            if (await db.Database.SqlQueryRaw<int>("SELECT count(*)::int AS \"Value\" FROM information_schema.tables WHERE table_schema='public'").SingleAsync() != 0)
                throw new InvalidOperationException("La base de prueba debe estar vacía.");
            await using var setup = new NpgsqlConnection(connection);
            await setup.OpenAsync();
            async Task Apply(string file)
            {
                await using var command = new NpgsqlCommand(await File.ReadAllTextAsync(file), setup);
                await command.ExecuteNonQueryAsync();
            }
            await Apply("backend/db/schema.sql");
            foreach (var file in Directory.GetFiles("backend/db/migrations", "*.sql").OrderBy(f => f, StringComparer.Ordinal))
                await Apply(file);
            await Apply("backend/db/migrations/088_registro_mermas.sql");
            db.Sucursales.Add(Sucursal.Crear(actor.SucursalId!, "Sucursal QA mermas", "", "", null, true, 0, 0, "turnos", "{}"));
            await db.SaveChangesAsync();
            var user = new UsuarioCuenta { Uid = actor.Uid, Username = actor.Nombre, Role = actor.Rol, SucursalId = actor.SucursalId, SucursalesAccesoJson = "[\"qa-merma-s1\"]", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };
            user.PasswordHash = new PasswordHasher<UsuarioCuenta>().HashPassword(user, "QaMermas2026*");
            db.Usuarios.Add(user);
            foreach (var (id, unit, qty) in new[] { ("qa-pan", "Unidad", 20m), ("qa-liquido", "KG", 10m) })
            {
                db.Productos.Add(new Producto { Id = id, Nombre = id, Codigo = id, CodigoBarras = "", Unidad = unit, Tipo = "Insumo", Activo = true, UpdatedAt = DateTime.UtcNow, CostoUnitario = 5, CreatedByJson = "{}" });
            }
            await db.SaveChangesAsync();
            db.ExistenciasInventario.AddRange(
                new InventarioExistencia { ProductoId = "qa-pan", SucursalId = actor.SucursalId!, Cantidad = 20, UpdatedAt = DateTime.UtcNow },
                new InventarioExistencia { ProductoId = "qa-liquido", SucursalId = actor.SucursalId!, Cantidad = 10, UpdatedAt = DateTime.UtcNow });
            await db.Database.ExecuteSqlRawAsync("INSERT INTO compras(id,sucursal_id,proveedor_nombre,fecha,tipo,total) VALUES('qa-compra-mermas','qa-merma-s1','Proveedor QA',CURRENT_DATE,'Crédito',100)");
            db.LotesSucursal.AddRange(
                new InventarioSucursalLote { Id = "qa-lote-exp", Codigo = "VENCIDO", SucursalId = actor.SucursalId!, ProductoId = "qa-liquido", CompraId = "qa-compra-mermas", CantidadInicial = 3, Disponible = 3, CostoUnitario = 5, FechaIngreso = DateTime.UtcNow, FechaVencimiento = FechaOperativa.Hoy.AddDays(-1) },
                new InventarioSucursalLote { Id = "qa-lote-ok", Codigo = "VIGENTE", SucursalId = actor.SucursalId!, ProductoId = "qa-liquido", CompraId = "qa-compra-mermas", CantidadInicial = 5, Disponible = 5, CostoUnitario = 5, FechaIngreso = DateTime.UtcNow, FechaVencimiento = FechaOperativa.Hoy.AddDays(5) });
            db.ExistenciasBodega.Add(new() { ProductoId = "qa-pan", Cantidad = 10, UpdatedAt = DateTime.UtcNow });
            db.LotesBodega.Add(new() { ProductoId = "qa-pan", CodigoLote = "BODEGA-VENCIDO", CantidadInicial = 4, CantidadDisponible = 4, CostoUnitario = 5, ActorUid = actor.Uid, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow, FechaVencimiento = FechaOperativa.Hoy.AddDays(-1) });
            await db.SaveChangesAsync();
        }
        RegistrarMermaDatos Data(string product, decimal qty, string unit, string? lot = null) => new(actor.SucursalId!, product, qty, unit.ToUpperInvariant(), "Producto dañado QA", Guid.NewGuid().ToString("D"), lot);
        async Task<MermaResultado> Save(RegistrarMermaDatos data, ActorInventario? user = null)
        {
            await using var db = Context();
            return await new MermasRepository(db).RegistrarAsync(data, user ?? actor, default);
        }
        async Task Fail(RegistrarMermaDatos data, ActorInventario? user = null)
        {
            try { await Save(data, user); }
            catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException) { return; }
            throw new Exception("Merma inválida fue aceptada");
        }
        var expiration = Data("qa-liquido", 2.25m, "KG", "qa-lote-exp");
        var first = await Save(expiration);
        Check(first.Merma.ExistenciaPosterior == 7.75m && !first.Duplicado, "descuenta decimal de producto vencido");
        Check((await Save(expiration)).Duplicado, "reintento confirmado no descuenta otra vez");
        await Fail(expiration with { Cantidad = 1m });
        await Fail(Data("qa-pan", .5m, "Unidad"));
        await Fail(Data("qa-pan", 1, "KG"));
        await Fail(Data("qa-pan", 100, "Unidad"));
        await Fail(Data("qa-liquido", 3, "KG"));
        await Fail(Data("qa-pan", 1, "Unidad", "qa-lote-exp"));
        await Fail(Data("qa-pan", 1, "Unidad") with { UbicacionId = "otra-sucursal" });
        await Fail(Data("qa-pan", 1, "Unidad"), actor with { Rol = "admin" });
        Check(true, "rechaza exceso, fracciones, unidad adulterada, lote ajeno y accesos no autorizados");
        var concurrent = Data("qa-pan", 1, "Unidad");
        Check((await Task.WhenAll(Save(concurrent), Save(concurrent))).Count(r => r.Duplicado) == 1, "solicitudes simultáneas de la misma merma generan un descuento");
        async Task<bool> Competing()
        {
            try { await Save(Data("qa-pan", 15, "Unidad")); return true; }
            catch (InvalidOperationException) { return false; }
        }
        Check((await Task.WhenAll(Competing(), Competing())).Count(r => r) == 1, "salidas concurrentes no permiten inventario negativo");
        await using (var db = Context())
        {
            var bodegaLot = await db.LotesBodega.SingleAsync(l => l.CodigoLote == "BODEGA-VENCIDO");
            var warehouseData = Data("qa-pan", 2, "Unidad", bodegaLot.Id.ToString()) with { UbicacionId = UbicacionInventario.BodegaCentralId };
            var warehouseActor = actor with { Rol = "inventario", SucursalId = null };
            await Save(warehouseData, warehouseActor);
            Check((await Save(warehouseData, warehouseActor)).Duplicado, "Bodega Central también protege reintentos");
        }
        await using (var db = Context())
        {
            Check((await db.LotesSucursal.SingleAsync(l => l.Id == "qa-lote-exp")).Disponible == .75m && (await db.LotesSucursal.SingleAsync(l => l.Id == "qa-lote-ok")).Disponible == 5, "descuenta solamente el lote seleccionado");
            Check((await db.ExistenciasInventario.SingleAsync(s => s.ProductoId == "qa-pan")).Cantidad == 4, "sucursal conserva saldo correcto tras concurrencia");
            Check((await db.ExistenciasBodega.SingleAsync()).Cantidad == 8 && (await db.LotesBodega.SingleAsync()).CantidadDisponible == 2, "bodega actualiza saldo y lote sin afectar sucursal");
            Check(await db.Mermas.CountAsync() == 4 && await db.MovimientosInventario.CountAsync(m => m.Referencia.StartsWith("MERMA:")) == 3 && await db.MovimientosBodega.CountAsync(m => m.Referencia.StartsWith("MERMA:")) == 1, "cada merma tiene exactamente un movimiento de Kardex");
            Check(!await db.PosVentas.AnyAsync() && !await db.EntradasCaja.AnyAsync(), "no genera ventas ni movimientos de caja");
            var history = await new MermasRepository(db).HistorialAsync(actor.SucursalId!, 1, actor, default);
            Check(history.Total == 3 && history.Filas.All(m => m.ActorUid == actor.Uid && m.Motivo.Length > 0 && m.Unidad.Length > 0), "historial conserva responsable, unidad y motivo");
        }
    }
}
