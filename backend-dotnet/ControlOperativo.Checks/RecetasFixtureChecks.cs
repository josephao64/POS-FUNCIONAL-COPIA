using ControlOperativo.Application.Abstractions;
using ControlOperativo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

static class RecetasFixtureChecks
{
    public static async Task RunAsync(DbContextOptions<ControlOperativoDbContext> options)
    {
        const string sucursal = "que-taco-1";
        async Task<T> Run<T>(Func<RecetasRepository, Task<T>> action)
        {
            await using var db = new ControlOperativoDbContext(options);
            return await action(new RecetasRepository(db));
        }
        Task Save(string product, bool sub, bool active, string mode, params (string Id, decimal Qty)[] items) =>
            Run(async r => { await r.GuardarAsync(new GuardarReceta(product, 10m, mode, active, [],
                items.Select(x => new IngredienteRecetaEntrada(x.Id, x.Qty)).ToArray(), null, sub), "admin-prueba", "admin-prueba", "admin", null, default); return 0; });
        async Task Rejects(Func<Task> action, string message)
        {
            try { await action(); }
            catch (InvalidOperationException) { return; }
            throw new Exception(message);
        }
        Task Plan(decimal quantity) =>
            Run(async r => { await r.CrearOrdenAsync(new NuevaOrdenProduccion(sucursal,
                (await r.ListarAsync(default)).Single(x => x.ProductoId == "receta-sub-qa").Id, quantity, "QA"),
                "admin-prueba", "admin-prueba", "admin", null, default); return 0; });
        Task<OrdenProduccionItem> Pending() =>
            Run(async r => (await r.ListarOrdenesAsync(sucursal, default)).Single(x => x.ProductoId == "receta-sub-qa" && x.Estado == "Pendiente"));
        Task Complete(string id, decimal quantity) =>
            Run(async r => { await r.CompletarOrdenAsync(id, sucursal, quantity, "", "admin-prueba", "admin-prueba", "admin", null, default); return 0; });

        // Nueva subreceta con modo venta: se guarda como producción y el producto queda como insumo no vendible.
        await Save("receta-sub-qa", true, true, "venta", ("receta-base-qa", 2m));
        await using (var db = new ControlOperativoDbContext(options))
        {
            var recipe = await db.Recetas.AsNoTracking().SingleAsync(x => x.ProductoId == "receta-sub-qa");
            var product = await db.Productos.AsNoTracking().SingleAsync(x => x.Id == "receta-sub-qa");
            if (!recipe.EsSubreceta || recipe.ModoConsumo != "produccion" || product.Tipo != "Insumo" || product.Vendible)
                throw new Exception("La subreceta no conservó indicador, modo producción o producto insumo no vendible.");
        }
        Console.WriteLine("OK: recetas .NET guarda una subreceta nueva con modo producción e insumo no vendible.");

        await Save("receta-sub-inactiva-qa", true, false, "produccion", ("receta-base-qa", 1m));
        await Rejects(() => Save("receta-plato-qa", false, true, "venta", ("receta-sub-inactiva-qa", 1m)),
            "Una receta de producto aceptó una subreceta inactiva.");
        await Save("receta-plato-qa", false, true, "venta", ("receta-base-qa", 1m), ("receta-sub-qa", 1m));
        await Rejects(() => Save("receta-sub-inactiva-qa", true, false, "produccion", ("receta-sub-qa", 1m)),
            "Una subreceta aceptó otra subreceta como ingrediente.");
        Console.WriteLine("OK: recetas .NET valida ingredientes de subrecetas y recetas de producto.");

        await Rejects(() => Save("receta-sub-qa", true, false, "produccion", ("receta-base-qa", 2m)),
            "Se desactivó una subreceta usada por otra receta.");
        await Rejects(() => Save("receta-sub-qa", false, true, "venta", ("receta-base-qa", 2m)),
            "Se convirtió en producto una subreceta usada por otra receta.");
        await Rejects(() => Save("receta-base-qa", false, true, "venta", ("receta-sub-inactiva-qa", 1m)),
            "Un insumo usado como ingrediente se aceptó como producto de una receta.");
        Console.WriteLine("OK: recetas .NET protege subrecetas e insumos que ya son ingredientes.");

        // Producir 8 de un lote planeado de 10: descuenta ingredientes de 8 (8/10 x 2 = 1.6) y suma 8.
        await Plan(10m);
        await Complete((await Pending()).Id, 8m);
        await using (var db = new ControlOperativoDbContext(options))
        {
            var baseStock = await db.ExistenciasInventario.SingleAsync(x => x.SucursalId == sucursal && x.ProductoId == "receta-base-qa");
            var subStock = await db.ExistenciasInventario.SingleAsync(x => x.SucursalId == sucursal && x.ProductoId == "receta-sub-qa");
            if (baseStock.Cantidad != 8.4m || subStock.Cantidad != 8m)
                throw new Exception($"Completar 8 de 10 dejó insumo {baseStock.Cantidad} (esperado 8.4) y producido {subStock.Cantidad} (esperado 8).");
        }
        Console.WriteLine("OK: recetas .NET descuenta ingredientes según la cantidad producida realmente.");

        // Un consumo que redondea a cero se rechaza y la orden sigue pendiente.
        await Plan(0.001m);
        var tiny = await Pending();
        await Rejects(() => Complete(tiny.Id, 0.001m), "Se completó una orden cuyo consumo redondea a cero.");
        Console.WriteLine("OK: recetas .NET rechaza una producción cuyo consumo redondea a cero.");

        // Flujo desacoplado: crear receta por nombre y/o código sin producto, asignar, duplicar y desasignar.
        await using (var db = new ControlOperativoDbContext(options))
        {
            foreach (var (id, nombre) in new[] { ("receta-asignable-1-qa", "Plato asignable 1 QA"), ("receta-asignable-2-qa", "Plato asignable 2 QA") })
            {
                if (!await db.Productos.AnyAsync(p => p.Id == id))
                {
                    db.Productos.Add(new ControlOperativo.Domain.Entities.Producto
                    {
                        Id = id, Nombre = nombre, Unidad = "Unidad", Categoria = "QA", Activo = true,
                        Codigo = id.ToUpperInvariant(), CodigoBarras = "", PrecioVenta = 25m, CostoUnitario = 0m,
                        StockMinimo = 0m, Vendible = true, Tipo = "Transformado", UpdatedAt = DateTime.UtcNow
                    });
                }
            }
            await db.SaveChangesAsync();
        }

        await Run(async r =>
        {
            await r.GuardarAsync(new GuardarReceta("", 1m, "venta", true, [],
                [new IngredienteRecetaEntrada("receta-base-qa", 1m), new IngredienteRecetaEntrada("receta-sub-qa", 0.5m)],
                "ARMAR Y SERVIR", false, null, null, DesdeCatalogoRecetas: true, RecetaId: null,
                NombreReceta: "Hamburguesa Libre QA", CodigoReceta: "REC-QA-01"),
                "admin-prueba", "admin-prueba", "admin", null, default);
            return 0;
        });

        await Run(async r =>
        {
            await r.GuardarAsync(new GuardarReceta("", 1m, "venta", true, [],
                [new IngredienteRecetaEntrada("receta-base-qa", 0.5m)],
                "", false, null, null, DesdeCatalogoRecetas: true, RecetaId: null,
                NombreReceta: "", CodigoReceta: "REC-QA-02"),
                "admin-prueba", "admin-prueba", "admin", null, default);
            return 0;
        });

        await Rejects(() => Run(async r =>
        {
            await r.GuardarAsync(new GuardarReceta("", 1m, "venta", true, [],
                [new IngredienteRecetaEntrada("receta-base-qa", 1m)],
                "", false, null, null, DesdeCatalogoRecetas: true, RecetaId: null,
                NombreReceta: "Duplicada", CodigoReceta: "REC-QA-01"),
                "admin-prueba", "admin-prueba", "admin", null, default);
            return 0;
        }), "Se permitió guardar una receta con un código duplicado.");

        var listed = await Run(r => r.ListarAsync(default));
        var free1 = listed.Single(x => x.Codigo == "REC-QA-01");
        var free2 = listed.Single(x => x.Codigo == "REC-QA-02");
        if (!string.IsNullOrEmpty(free1.ProductoId) || free1.Nombre != "HAMBURGUESA LIBRE QA" || free2.Nombre != "REC-QA-02")
            throw new Exception("Las recetas desacopladas no conservaron código, nombre o estado sin producto.");

        await Run(r => r.AsignarProductoAsync(free1.Id, "receta-asignable-1-qa", false, "admin-prueba", "admin-prueba", "admin", null, default));
        var clonedId = await Run(r => r.AsignarProductoAsync(free1.Id, "receta-asignable-2-qa", true, "admin-prueba", "admin-prueba", "admin", null, default));
        var afterAssign = await Run(r => r.ListarAsync(default));
        var assignedOrig = afterAssign.Single(x => x.Id == free1.Id);
        var assignedClone = afterAssign.Single(x => x.Id == clonedId);
        if (assignedOrig.ProductoId != "receta-asignable-1-qa" || assignedClone.ProductoId != "receta-asignable-2-qa"
            || assignedClone.Ingredientes.Count != 2 || string.IsNullOrWhiteSpace(assignedClone.Codigo))
            throw new Exception("La asignación o duplicación de receta hacia productos no conservó los datos esperados.");

        await Rejects(() => Run(r => r.AsignarProductoAsync(free2.Id, "receta-asignable-1-qa", false,
            "admin-prueba", "admin-prueba", "admin", null, default)),
            "Se reemplazó una receta sin confirmar la asignación anterior.");
        await Run(r => r.AsignarProductoAsync(free2.Id, "receta-asignable-1-qa", false,
            "admin-prueba", "admin-prueba", "admin", null, default, free1.Id));
        await using (var verify = new ControlOperativoDbContext(options))
        {
            var previous = await verify.Recetas.SingleAsync(x => x.Id == free1.Id);
            var replacement = await verify.Recetas.SingleAsync(x => x.Id == free2.Id);
            var prepared = await verify.Productos.SingleAsync(x => x.Id == "receta-asignable-1-qa");
            if (previous.ProductoId is not null || replacement.ProductoId != prepared.Id || prepared.Tipo != "Transformado")
                throw new Exception("El reemplazo perdió la receta anterior o cambió la clasificación del preparado.");
        }
        await Rejects(() => Run(r => r.AsignarProductoAsync(clonedId, "receta-asignable-1-qa", true,
            "admin-prueba", "admin-prueba", "admin", null, default, free1.Id)),
            "Se aceptó reemplazar con una confirmación desactualizada.");
        Console.WriteLine("OK: preparados admiten reemplazo confirmado, conservan clasificación e historial y rechazan confirmaciones desactualizadas.");

        await Run(r => r.AsignarProductoAsync(clonedId, null, false, "admin-prueba", "admin-prueba", "admin", null, default));
        var unassigned = (await Run(r => r.ListarAsync(default))).Single(x => x.Id == clonedId);
        if (!string.IsNullOrEmpty(unassigned.ProductoId))
            throw new Exception("La desasignación de receta no limpió el producto asignado.");
        Console.WriteLine("OK: recetas .NET permite crear recetas con nombre/código sin producto, asignar, duplicar y desasignar.");
    }
}
