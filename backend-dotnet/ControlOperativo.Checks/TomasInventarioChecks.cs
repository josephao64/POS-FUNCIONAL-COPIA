using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

internal static class TomasInventarioChecks
{
    public static async Task RunAsync(string connection)
    {
        var cs = new NpgsqlConnectionStringBuilder(connection);
        if (cs.Database?.EndsWith("_conteo_test", StringComparison.Ordinal) != true || cs.Host is not ("localhost" or "127.0.0.1"))
            throw new InvalidOperationException("Solo una base local aislada terminada en _conteo_test.");
        var options = new DbContextOptionsBuilder<ControlOperativoDbContext>().UseNpgsql(connection).Options;
        ControlOperativoDbContext Context() => new(options);
        var actor = new ActorInventario("admin-test", "Admin", "admin", "s1", null);
        await using (var db = Context())
        {
            if (!await db.Database.EnsureCreatedAsync()) throw new InvalidOperationException("La base de prueba debe ser nueva y vacía.");
            // Replace only these empty test tables to exercise the actual SQL migration.
            await db.Database.ExecuteSqlRawAsync("DROP TABLE inventario_toma_items; DROP TABLE inventario_tomas;");
            var sql = await File.ReadAllTextAsync("backend/db/migrations/055_tomas_inventario.sql");
            await db.Database.ExecuteSqlRawAsync(sql);
            await db.Database.ExecuteSqlRawAsync(sql);
            db.Sucursales.Add(Sucursal.Crear("s1", "QA", "", "", null, true, 0, 0, "turnos", "{}"));
            db.Sucursales.Add(Sucursal.Crear("s2", "Otra", "", "", null, true, 0, 0, "turnos", "{}"));
            db.Usuarios.Add(new UsuarioCuenta { Uid = actor.Uid, Username = "Admin", Role = "admin", SucursalId = "s1" });
            foreach (var p in new[] { "a", "b", "c" }) db.Productos.Add(new Producto { Id = p, Nombre = "Producto " + p, Unidad = "g", Categoria = p, Activo = true, UpdatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
            foreach (var p in new[] { "a", "b" }) db.ExistenciasInventario.Add(new() { SucursalId = "s1", ProductoId = p, Cantidad = 10, UpdatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }
        async Task<T> Call<T>(Func<TomasInventarioRepository, Task<T>> fn) { await using var db = Context(); return await fn(new(db)); }
        async Task Act(Func<TomasInventarioRepository, Task> fn) { await using var db = Context(); await fn(new(db)); }
        async Task Reject(Func<Task> fn, string name) {
            try { await fn(); } catch (InvalidOperationException) { Console.WriteLine("OK: " + name); return; }
            throw new Exception("No se rechazó: " + name);
        }
        void Check(bool condition, string name) { if (!condition) throw new Exception(name); Console.WriteLine("OK: " + name); }
        Check(ReglasConteoInventario.Diferencia(10, 8.125m) == -1.875m, "Faltante decimal exacto");
        await Reject(() => Task.FromResult(ReglasConteoInventario.Diferencia(0, -1)), "Cantidad negativa");
        await Reject(() => Task.FromResult(ReglasConteoInventario.Diferencia(0, .0001m)), "Más de tres decimales");
        try { await Call(r => r.ListarAsync("s2", actor, default)); throw new Exception("Acceso cruzado permitido"); }
        catch (UnauthorizedAccessException) { Console.WriteLine("OK: aislamiento de sucursal"); }
        try { await Call(r => r.CrearAsync("s1", "No permitido", null, actor with { Rol = "viewer" }, default)); throw new Exception("Cajero creó toma"); }
        catch (UnauthorizedAccessException) { Console.WriteLine("OK: rol cajero rechazado"); }
        var id = await Call(r => r.CrearAsync("s1", "Toma QA", null, actor, default));
        await Reject(() => Act(async r => { await r.CrearAsync("s1", "Duplicada", null, actor, default); }), "Participación duplicada");
        var detail = await Call(r => r.ObtenerAsync(id, actor, default));
        var a = detail.Items.Single(x => x.ProductoId == "a");
        Check(a.Referencia == 10m && detail.Items.Single(x => x.ProductoId == "c").Referencia == 0m, "Inventario de sistema cargado al crear la toma");
        await Reject(() => Act(r => r.FinalizarAsync(id, actor, default)), "Finalización con pendientes");
        await Act(r => r.IniciarAsync(id, a.Id, actor, default));
        await using (var db = Context()) {
            await db.Database.ExecuteSqlRawAsync("UPDATE inventario_existencias SET cantidad=9 WHERE producto_id='a'");
            await db.Database.ExecuteSqlRawAsync("UPDATE inventario_existencias SET cantidad=10 WHERE producto_id='a'");
        }
        Check(!await Call(r => r.ContarAsync(id, a.Id, 1, 8, "", actor, default)), "Reconteo por movimientos incluso con saldo igual");
        foreach (var item in detail.Items) {
            await Act(r => r.IniciarAsync(id, item.Id, actor, default));
            var current = (await Call(r => r.ObtenerAsync(id, actor, default))).Items.Single(x => x.Id == item.Id);
            var count = item.ProductoId switch { "a" => 8.125m, "b" => 0m, _ => 2m };
            Check(await Call(r => r.ContarAsync(id, item.Id, current.Revision, count, "QA", actor, default)), "Guardar conteo " + item.ProductoId);
            await Reject(() => Act(async r => { await r.ContarAsync(id, item.Id, current.Revision, 99, "Viejo", actor, default); }), "Reenvío obsoleto");
        }
        var aCounted = (await Call(r => r.ObtenerAsync(id, actor, default))).Items.Single(x => x.ProductoId == "a");
        Check(await Call(r => r.ContarAsync(id, aCounted.Id, aCounted.Revision, 8.125m, "QA nota", actor, default)), "Actualizar comentario sin recontar");
        var aCommented = (await Call(r => r.ObtenerAsync(id, actor, default))).Items.Single(x => x.ProductoId == "a");
        await Reject(() => Act(async r => { await r.ContarAsync(id, aCommented.Id, aCommented.Revision, 7m, "Cambio sin iniciar", actor, default); }), "Cambio de cantidad exige nuevo inicio");
        await using (var db = Context()) {
            Check((await db.ExistenciasInventario.SingleAsync(x => x.ProductoId == "a")).Cantidad == 10, "Guardar conserva existencias");
            await db.Database.ExecuteSqlRawAsync("UPDATE inventario_existencias SET cantidad=9 WHERE producto_id='a'; UPDATE inventario_existencias SET cantidad=1 WHERE producto_id='b';");
        }
        await Reject(() => Act(r => r.FinalizarAsync(id, actor, default)), "No permite saldo negativo");
        await using (var db = Context()) {
            Check((await db.ExistenciasInventario.SingleAsync(x => x.ProductoId == "a")).Cantidad == 9 && !await db.MovimientosInventario.AnyAsync(), "Fallo revierte todos los ajustes");
            await db.Database.ExecuteSqlRawAsync("UPDATE inventario_existencias SET cantidad=10 WHERE producto_id='b'");
        }
        await Task.WhenAll(Act(r => r.FinalizarAsync(id, actor, default)), Act(r => r.FinalizarAsync(id, actor, default)));
        await using (var db = Context()) {
            Check((await db.ExistenciasInventario.SingleAsync(x => x.ProductoId == "a")).Cantidad == 7.125m, "Conserva movimiento posterior al conteo");
            Check((await db.ExistenciasInventario.SingleAsync(x => x.ProductoId == "b")).Cantidad == 0, "Cero físico válido");
            Check((await db.ExistenciasInventario.SingleAsync(x => x.ProductoId == "c")).Cantidad == 2, "Sobrante crea existencia ausente");
            Check(await db.MovimientosInventario.CountAsync() == 3, "Finalización simultánea sin duplicación");
            Check(!await db.TomasInventarioItems.AnyAsync(x => x.Activo), "Libera participación");
        }
        detail = await Call(r => r.ObtenerAsync(id, actor, default));
        Check(detail.Toma.Estado == "Finalizada" && detail.Items.Single(x => x.Id == a.Id).Antes == 9 && detail.Items.Single(x => x.Id == a.Id).Despues == 7.125m, "Historial antes y después");
        await Reject(() => Act(r => r.IniciarAsync(id, a.Id, actor, default)), "Historial cerrado inmutable");
        Console.WriteLine("OK: migración repetible y conteos verificados en PostgreSQL aislado.");
    }
}
