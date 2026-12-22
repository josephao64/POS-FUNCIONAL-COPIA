using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

internal static class CategoriasChecks
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
        Console.WriteLine("OK: " + message);
    }

    public static Task RunUnitAsync()
    {
        Check(ReglasCatalogoProductos.NormalizarEstadoCategoria("ACTIVA") == "activa", "CAT regla: normaliza estado activa");
        Check(ReglasCatalogoProductos.NormalizarEstadoCategoria("inactivas") == "inactiva", "CAT regla: normaliza estado inactiva");
        Check(ReglasCatalogoProductos.NormalizarEstadoCategoria("otra") == "", "CAT regla: estado desconocido cae a todos");
        Check(ReglasCatalogoProductos.NormalizarOrdenCategorias("productos") == "productos", "CAT regla: orden por productos");
        Check(ReglasCatalogoProductos.NormalizarOrdenCategorias("estado") == "estado", "CAT regla: orden por estado");
        Check(ReglasCatalogoProductos.NormalizarOrdenCategorias("invalido") == "nombre", "CAT regla: orden inválido cae a nombre");
        Check(ReglasCatalogoProductos.NormalizarTamanoPagina(25) == 25, "CAT regla: tamaño de página permitido");
        Check(ReglasCatalogoProductos.NormalizarTamanoPagina(17) == 10, "CAT regla: tamaño de página inválido cae a 10");
        return Task.CompletedTask;
    }

    public static async Task RunPostgresAsync(string connection)
    {
        var cs = new NpgsqlConnectionStringBuilder(connection);
        if (cs.Database?.EndsWith("_categorias_test", StringComparison.Ordinal) != true || cs.Host is not ("localhost" or "127.0.0.1"))
            throw new InvalidOperationException("Solo una base local aislada terminada en _categorias_test.");

        var options = new DbContextOptionsBuilder<ControlOperativoDbContext>().UseNpgsql(connection).Options;
        ControlOperativoDbContext Context() => new(options);

        await using (var db = Context())
        {
            if (!await db.Database.EnsureCreatedAsync())
                throw new InvalidOperationException("La base de prueba debe ser nueva y vacía.");

            db.Sucursales.Add(Sucursal.Crear("s1", "Sucursal 1", "", "", null, true, 0, 0, "turnos", "{}"));
            db.Usuarios.Add(new UsuarioCuenta { Uid = "u-admin", Username = "Admin", Role = "admin", SucursalId = "s1" });
            db.CategoriasProducto.AddRange(
                new CategoriaProducto { Id = "cat-pan", Nombre = "PANADERÍA", Activa = true, Orden = 0 },
                new CategoriaProducto { Id = "cat-beb", Nombre = "BEBIDAS", Activa = true, Orden = 1 }
            );
            db.Productos.Add(new Producto
            {
                Id = "p-pan-1",
                Nombre = "CONCHA",
                Unidad = "Unidad",
                Categoria = "PANADERÍA",
                Activo = true,
                Vendible = true,
                Tipo = "NoTransformado",
                PrecioVenta = 8m,
                UpdatedAt = DateTime.UtcNow
            });
            db.ProductosMenuSucursal.Add(new ProductoMenuSucursal
            {
                SucursalId = "s1",
                ProductoId = "p-pan-1",
                Categoria = "PANADERÍA",
                Vendible = true,
                ActualizadoAt = DateTime.UtcNow
            });
            for (var i = 1; i <= 10; i++)
            {
                db.CategoriasProducto.Add(new CategoriaProducto
                {
                    Id = $"cat-extra-{i:00}",
                    Nombre = $"EXTRA {i:00}",
                    Activa = i % 2 == 0,
                    Orden = i + 2
                });
            }
            await db.SaveChangesAsync();
        }

        await using (var db = Context())
        {
            db.Sucursales.Add(Sucursal.Crear("s2", "Sucursal 2", "", "", null, true, 0, 0, "turnos", "{}"));
            db.Usuarios.Add(new UsuarioCuenta { Uid = "u2", Username = "Admin2", Role = "admin", SucursalId = "s2" });
            db.CategoriasOcultasPos.Add(new CategoriaOcultaPos { SucursalId = "s1", CategoriaId = "cat-pan" });
            await db.SaveChangesAsync();
            var pos = new PosRepository(db);
            var oculto = await pos.CatalogoCerradoAsync("u-admin", default);
            var visible = await pos.CatalogoCerradoAsync("u2", default);
            Check(oculto != null && oculto.Productos.All(p => p.Id != "p-pan-1") && visible!.Productos.Any(p => p.Id == "p-pan-1"), "CAT PG: la visibilidad depende de la sucursal");
            var repo = new ProductosRepository(db);
            var categoria = (await repo.ConsultarCategoriasAsync(new(Consulta: "panaderia", SucursalId: "s1"), default)).Filas.Single();
            Check(!categoria.VisiblePos && categoria.Activa && categoria.ProductosAsociados == 1, "CAT PG: ocultar conserva estado y asociaciones");
            await db.CategoriasOcultasPos.Where(o => o.SucursalId == "s1").ExecuteDeleteAsync();
            var restaurado = await pos.CatalogoCerradoAsync("u-admin", default);
            Check(restaurado!.Productos.Any(p => p.Id == "p-pan-1"), "CAT PG: volver a mostrar recupera el producto");
        }

        async Task<T> Call<T>(Func<ProductosRepository, Task<T>> fn)
        {
            await using var db = Context();
            return await fn(new ProductosRepository(db));
        }
        async Task Reject(Func<Task> fn, string label)
        {
            try { await fn(); }
            catch (InvalidOperationException) { Console.WriteLine("OK: " + label); return; }
            throw new Exception("No se rechazó: " + label);
        }

        // 1. Crear categoría y rechazar duplicado por case/espacios
        var newId = await Call(r => r.CrearCategoriaAsync("  postres   frios ", "u-admin", "Admin", "admin", "s1", null, default));
        Check(!string.IsNullOrWhiteSpace(newId), "CAT PG: crear categoría nueva");
        await Reject(() => Call(r => r.CrearCategoriaAsync("Postres   Frios", "u-admin", "Admin", "admin", "s1", null, default)),
            "CAT PG: rechaza duplicado con distinta capitalización y espacios");

        // 2. Conteo único de productos asociados (no duplica si coincide producto y menú sucursal)
        var panPage = await Call(r => r.ConsultarCategoriasAsync(new(Consulta: "panaderia"), default));
        Check(panPage.TotalRegistros == 1 && panPage.Filas[0].Nombre == "PANADERÍA" && panPage.Filas[0].ProductosAsociados == 1,
            "CAT PG: búsqueda sin tildes y conteo único de productos asociados");

        // 3. No permite desactivar ni eliminar si tiene productos asociados
        await Reject(() => Call(r => r.DesactivarCategoriaAsync("cat-pan", "u-admin", "Admin", "admin", "s1", null, default)),
            "CAT PG: impide desactivar categoría con productos asociados");
        await Reject(() => Call(r => r.EliminarCategoriaAsync("cat-pan", "u-admin", "Admin", "admin", "s1", null, default)),
            "CAT PG: impide eliminar categoría con productos asociados");

        // 4. Editar / renombrar actualiza los productos del catálogo, no el menú por sucursal (069), y rechaza duplicado
        string menuAntes;
        await using (var db = Context())
            menuAntes = (await db.ProductosMenuSucursal.AsNoTracking().SingleAsync(m => m.ProductoId == "p-pan-1")).Categoria;
        await Reject(() => Call(r => r.RenombrarCategoriaAsync("cat-pan", "bebidas", "u-admin", "Admin", "admin", "s1", null, default)),
            "CAT PG: editar rechaza nombre duplicado");
        Check(await Call(r => r.RenombrarCategoriaAsync("cat-pan", "Repostería", "u-admin", "Admin", "admin", "s1", null, default)),
            "CAT PG: editar renombra categoría");
        await using (var db = Context())
        {
            var prod = await db.Productos.AsNoTracking().SingleAsync(p => p.Id == "p-pan-1");
            var menu = await db.ProductosMenuSucursal.AsNoTracking().SingleAsync(m => m.ProductoId == "p-pan-1");
            Check(prod.Categoria == "REPOSTERÍA" && menu.Categoria == menuAntes,
                "CAT PG: renombrar actualiza productos y conserva la clasificación propia del menú por sucursal");
        }

        // 5. Desactivar, activar y disponibilidad en CategoriasAsync() (solo activas)
        Check(await Call(r => r.DesactivarCategoriaAsync(newId, "u-admin", "Admin", "admin", "s1", null, default)),
            "CAT PG: desactivar categoría sin productos");
        var activas = await Call(r => r.CategoriasAsync(default));
        Check(activas.All(c => c.Id != newId) && activas.Any(c => c.Id == "cat-pan"),
            "CAT PG: CategoriasAsync expone solo activas para productos y POS");
        Check(await Call(r => r.ActivarCategoriaAsync(newId, "u-admin", "Admin", "admin", "s1", null, default)),
            "CAT PG: reactivar categoría");

        // 6. Eliminar categoría sin productos asociados y registrar bitácora
        Check(await Call(r => r.EliminarCategoriaAsync(newId, "u-admin", "Admin", "admin", "s1", null, default)),
            "CAT PG: eliminar categoría sin productos asociados");
        await using (var db = Context())
        {
            Check(!await db.CategoriasProducto.AnyAsync(c => c.Id == newId), "CAT PG: categoría removida físicamente");
            Check(await db.Bitacora.AnyAsync(b => b.Accion == "Eliminar categoría" && b.EntidadId == newId),
                "CAT PG: eliminación auditada en bitácora");
        }

        // 7. Paginación, filtro por estado y ordenamiento
        var p1 = await Call(r => r.ConsultarCategoriasAsync(new(Pagina: 1, TamanoPagina: 10, OrdenarPor: "productos", Direccion: "desc"), default));
        Check(p1.TotalRegistros == 12 && p1.Filas.Count == 10 && p1.Filas[0].Id == "cat-pan",
            "CAT PG: paginación de 10 y orden por productos asociados");
        var inactivas = await Call(r => r.ConsultarCategoriasAsync(new(Estado: "inactiva", TamanoPagina: 25), default));
        Check(inactivas.TotalRegistros == 5 && inactivas.Filas.All(c => !c.Activa),
            "CAT PG: filtro por estado inactiva");
    }
}
