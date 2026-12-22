using ControlOperativo.Application.Abstractions;
using ControlOperativo.Web.Controllers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using Microsoft.EntityFrameworkCore;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Infrastructure.Persistence;

internal static class TrasladosInventarioChecks
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception("Fallo check traslados: " + message);
        Console.WriteLine("OK: Traslados · " + message);
    }

    private static void Reject<TException>(Action action, string message) where TException : Exception
    {
        try { action(); }
        catch (TException) { Console.WriteLine("OK: Traslados · " + message); return; }
        throw new Exception("No se rechazó: " + message);
    }

    public static Task RunUnitAsync()
    {
        ReglasTrasladoInventario.ValidarUbicaciones("Bodega", null, "Sucursal", "s1");
        ReglasTrasladoInventario.ValidarUbicaciones("Sucursal", "s1", "Sucursal", "s2");
        Check(true, "acepta bodega a sucursal y sucursal a sucursal");
        Reject<InvalidOperationException>(() => ReglasTrasladoInventario.ValidarUbicaciones("Sucursal", "s1", "Sucursal", "s1"), "rechaza traslado a la misma sucursal");
        Reject<InvalidOperationException>(() => ReglasTrasladoInventario.ValidarUbicaciones("Bodega", "bodega", "Sucursal", "s1"), "bodega se representa fuera de las sucursales");
        ReglasTrasladoInventario.ValidarItems([new("p1", 1.125m), new("p2", 2m)]);
        Reject<InvalidOperationException>(() => ReglasTrasladoInventario.ValidarItems([new("p1", 1m), new("p1", 2m)]), "rechaza productos duplicados");
        Reject<InvalidOperationException>(() => ReglasTrasladoInventario.ValidarItems([new("p1", 0m)]), "rechaza cantidades cero");
        Reject<InvalidOperationException>(() => ReglasTrasladoInventario.ValidarItems([new("p1", 1.0001m)]), "rechaza más de tres decimales");
        ReglasTrasladoInventario.ValidarTexto(Guid.NewGuid().ToString("D"), "Reposición");
        Reject<InvalidOperationException>(() => ReglasTrasladoInventario.ValidarTexto("no-guid", "Reposición"), "exige identificador de operación idempotente");
        Reject<InvalidOperationException>(() => ReglasTrasladoInventario.ValidarTexto(Guid.NewGuid().ToString("D"), " "), "exige motivo del movimiento");
        Check(ReglasTrasladoInventario.Descontar(5m, 1.125m) == 3.875m, "descuenta cantidades decimales exactas al despachar");
        Check(ReglasTrasladoInventario.Acreditar(2m, 1.125m) == 3.125m, "acredita cantidades decimales al recibir");
        ReglasTrasladoInventario.ValidarRecepcion([("p1", 2m, 1.5m)]);
        Check(true, "acepta recepción real menor a lo enviado y registra faltante");
        Reject<InvalidOperationException>(() => ReglasTrasladoInventario.ValidarRecepcion([("p1", 2m, 2.001m)]), "rechaza recibir más de lo enviado");
        Reject<InvalidOperationException>(() => ReglasTrasladoInventario.ValidarRecepcion([("p1", 2m, -0.001m)]), "rechaza recepción negativa");
        Reject<InvalidOperationException>(() => ReglasTrasladoInventario.Descontar(2m, 3m), "impide salidas mayores que el saldo");
        Reject<InvalidOperationException>(() => ReglasTrasladoInventario.Acreditar(ReglasTrasladoInventario.Maximo, 1m), "impide desbordar la existencia destino");

        var auth = typeof(TrasladosInventarioController).GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>().Single();
        Check(auth.Roles?.Split(',').ToHashSet(StringComparer.Ordinal).SetEquals(["superadmin", "inventario"]) == true,
            "servidor autoriza el módulo únicamente a administración y encargado de traslados");
        var actionRoles = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ProductosSucursal"] = "admin,abastecimiento,superadmin,encargado",
            ["ProductoRapido"] = "admin,abastecimiento,superadmin,encargado",
            ["EnviarTraslado"] = "admin,abastecimiento,superadmin,encargado",
            ["CrearPedido"] = "superadmin,admin,abastecimiento,encargado",
            ["CancelarPedido"] = "superadmin,inventario"
        };
        foreach (var (actionName, expectedRoles) in actionRoles)
        {
            var action = typeof(AbastecimientoController).GetMethod(actionName)!;
            var actionAuth = action.GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>().SingleOrDefault();
            Check(actionAuth?.Roles == expectedRoles,
                $"endpoint {actionName} limita roles además de la autorización del controlador");
        }
        Check(typeof(TrasladosInventarioController).GetCustomAttributes(typeof(RouteAttribute), true).Cast<RouteAttribute>().Any(x => x.Template == "inventario/traslados"),
            "módulo publicado bajo /inventario/traslados");
        var cashRoles = typeof(CajaController).GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>().Single().Roles ?? "";
        Check(!cashRoles.Split(',').Contains("inventario", StringComparer.Ordinal), "rol de traslados no puede abrir el módulo de caja");
        ReglasConteoInventario.Autorizar(UbicacionInventario.BodegaCentralId, new("u1", "operador", "inventario", null, null));
        Reject<UnauthorizedAccessException>(() => ReglasConteoInventario.Autorizar("s1", new("u1", "operador", "inventario", null, null)), "operador de bodega no puede tomar inventario de una sucursal");
        Reject<UnauthorizedAccessException>(() => ReglasConteoInventario.Autorizar(UbicacionInventario.BodegaCentralId, new("u1", "admin", "admin", "s1", null)), "administrador de sucursal no puede contar bodega central");
        Check(ReglasCatalogoProductos.NormalizarTipoMovimiento("traslado") == "Traslado", "Kardex permite filtrar los movimientos de traslado");
        return Task.CompletedTask;
    }

    public static async Task RunPostgresAsync(string connection)
    {
        var cs = new NpgsqlConnectionStringBuilder(connection);
        if (cs.Database?.EndsWith("_traslados_test", StringComparison.Ordinal) != true || cs.Host is not ("localhost" or "127.0.0.1"))
            throw new InvalidOperationException("Solo se permite una base de pruebas local terminada en _traslados_test.");

        var options = new DbContextOptionsBuilder<ControlOperativoDbContext>().UseNpgsql(connection).Options;
        await using var db = new ControlOperativoDbContext(options);
        if (!await db.Database.EnsureCreatedAsync()) throw new InvalidOperationException("La base de traslados debe ser nueva y vacía.");
        var migrationPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../backend/db/migrations/060_traslados_inventario.sql"));
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(migrationPath));
        var receiptMigrationPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../backend/db/migrations/061_recepcion_cantidades_traslado.sql"));
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(receiptMigrationPath));
        var warehouseMigrationPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../backend/db/migrations/062_bodega_compras.sql"));
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(warehouseMigrationPath));
        db.Sucursales.AddRange(
            Sucursal.Crear("s1", "Sucursal Norte", "", "", null, true, 0, 0, "turnos", "{}"),
            Sucursal.Crear("s2", "Sucursal Sur", "", "", null, true, 0, 0, "turnos", "{}"));
        db.Usuarios.AddRange(new UsuarioCuenta { Uid = "u1", Username = "operador1", Role = "inventario", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow },
            new UsuarioCuenta { Uid = "u2", Username = "operador2", Role = "inventario", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });
        db.Proveedores.Add(new Proveedor { Id = "proveedor-bodega-qa", Nombre = "Proveedor bodega QA", DiasCredito = 15, Activo = true, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });
        db.Productos.Add(new Producto { Id = "p1", Nombre = "Producto QA", Unidad = "Unidad", Categoria = "QA", Activo = true, Vendible = false, Tipo = "Insumo", CostoUnitario = 2m, UpdatedAt = DateTime.UtcNow });
        db.ExistenciasInventario.Add(new InventarioExistencia { SucursalId = "s1", ProductoId = "p1", Cantidad = 10m, UpdatedAt = DateTime.UtcNow });
        db.ExistenciasBodega.Add(new InventarioBodegaExistencia { ProductoId = "p1", Cantidad = 5m, CostoPromedio = 2m, UpdatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();

        // EnsureCreated crea las columnas actuales sin los DEFAULT de la migración 102.
        // Reproducirlos solo en esta base local de pruebas antes de validar la carga de la 094.
        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE inventario_bodega_productos
                ALTER COLUMN abastecimiento SET DEFAULT 'Inventario',
                ALTER COLUMN fraccionable SET DEFAULT true,
                ALTER COLUMN factor_maestro SET DEFAULT 1;
            """);

        // La migración habilita en el catálogo los productos con existencias previas en bodega.
        var catalogMigration = Path.Combine(Path.GetDirectoryName(migrationPath)!, "094_bodega_central_catalogo_empaques.sql");
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(catalogMigration));
        Check(await db.ProductosBodega.AnyAsync(p => p.ProductoId == "p1" && p.Habilitado
                && p.Abastecimiento == "Inventario" && p.Fraccionable && p.FactorMaestro == 1m),
            "la migración habilita el producto con existencias y conserva los valores iniciales de bodega");

        // Parte de Bodega Central no está en el modelo de EF: sus tablas solo las crean estas migraciones.
        foreach (var file in new[]
                 {
                     "096_bodega_central_costo_por_ubicacion.sql",
                     "097_bodega_devoluciones.sql",
                     "098_bodega_revaluaciones.sql",
                     "099_bodega_equipos_autorizados.sql",
                     "100_bodega_pedido_presentaciones.sql",
                     "101_bodega_devoluciones_transito.sql",
                     "102_bodega_control_inventario.sql",
                     "103_bodega_costeo_valorizacion.sql",
                     "104_bodega_compras_encargo_devoluciones.sql",
                     "105_bodega_credito_anulacion_abonos.sql",
                     "106_bodega_credito_saldo_inicial.sql",
                     "107_bodega_conciliacion_contenido_variable.sql",
                     "108_bodega_reservas_encargo.sql",
                 })
            await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(Path.Combine(Path.GetDirectoryName(migrationPath)!, file)));

        var actor = new ActorInventario("u1", "operador1", "inventario", null, "127.0.0.1");
        var repository = new TrasladosInventarioRepository(db);
        var initialPage = await repository.PrepararAsync(default);
        Check(initialPage.ProductosBodega.Count == 1 && initialPage.Historial.Count == 0,
            "carga el panel principal de bodega con inventario y sin traslados iniciales");
        Check((await repository.BuscarProductosAsync("Bodega", null, "Producto QA", true, default)) is [{ Id: "p1", Existencia: 5m }]
            && (await repository.BuscarProductosAsync("Sucursal", "s2", "Producto QA", true, default)).Count == 0
            && (await repository.BuscarProductosAsync("Sucursal", "s2", "Producto QA", false, default)).Single().Existencia == 0m
            && (await repository.ConsultarExistenciasSucursalAsync("s2", "Producto QA", default)).Single().Existencia == 0m,
            "búsqueda pagina después de filtrar stock y permite entradas sin existencia previa");

        var transferRequest = new CrearTrasladoDatos(Guid.NewGuid().ToString("D"), "Bodega", null, "Sucursal", "s2", "Reposición de prueba", [new("p1", 3m)]);
        var transferId = await repository.DespacharAsync(transferRequest, actor, default);
        Check(await repository.DespacharAsync(transferRequest, actor, default) == transferId, "reintento exacto de despacho devuelve el traslado existente");
        var changedReplayRejected = false;
        try { await repository.DespacharAsync(transferRequest with { Items = [new("p1", 2m)] }, actor, default); }
        catch (InvalidOperationException) { changedReplayRejected = true; }
        Check(changedReplayRejected && await db.ExistenciasBodega.Where(x => x.ProductoId == "p1").Select(x => x.Cantidad).SingleAsync() == 2m,
            "mismo id de despacho con cantidad distinta se rechaza sin cambiar stock");
        Check(await db.ExistenciasBodega.Where(x => x.ProductoId == "p1").Select(x => x.Cantidad).SingleAsync() == 2m
            && !await db.ExistenciasInventario.AnyAsync(x => x.SucursalId == "s2" && x.ProductoId == "p1"), "despacho descuenta bodega y mantiene destino en tránsito");
        await repository.RecibirAsync(transferId, [new("p1", 3m)], new ActorInventario("u2", "operador2", "inventario", null, "127.0.0.1"), default);
        await repository.RecibirAsync(transferId, [new("p1", 0m)], actor, default);
        Check(await db.ExistenciasInventario.Where(x => x.SucursalId == "s2" && x.ProductoId == "p1").Select(x => x.Cantidad).SingleAsync() == 3m
            && await db.MovimientosBodega.CountAsync(x => x.TrasladoId == transferId && x.Tipo == "TrasladoSalida") == 1
            && await db.MovimientosInventario.CountAsync(x => x.TrasladoId == transferId && x.Tipo == "TrasladoEntrada") == 1,
            "recepción actualiza destino, registra ambas trazas y es idempotente");
        Check(await db.TrasladosInventario.Where(x => x.Id == transferId).Select(x => x.ActorRecepcionUid).SingleAsync() == "u2",
            "conserva responsable de la recepción");

        var branchTransfer = await repository.DespacharAsync(new CrearTrasladoDatos(Guid.NewGuid().ToString("D"), "Sucursal", "s1", "Sucursal", "s2", "Redistribución", [new("p1", 4m)]), actor, default);
        Check(await db.ExistenciasInventario.Where(x => x.SucursalId == "s1" && x.ProductoId == "p1").Select(x => x.Cantidad).SingleAsync() == 6m,
            "traslado sucursal a sucursal descuenta origen al despachar");
        await repository.RecibirAsync(branchTransfer, [new("p1", 4m)], actor, default);
        Check(await db.ExistenciasInventario.Where(x => x.SucursalId == "s2" && x.ProductoId == "p1").Select(x => x.Cantidad).SingleAsync() == 7m,
            "traslado sucursal a sucursal suma en destino al recibir");

        var entryOp = Guid.NewGuid().ToString("D");
        var entry = new RegistrarEntradaBodegaDatos(entryOp, "Compra recibida QA", [new("p1", 2m)]);
        await repository.RegistrarEntradaBodegaAsync(entry, actor, default);
        await repository.RegistrarEntradaBodegaAsync(entry, actor, default);
        Check(await db.ExistenciasBodega.Where(x => x.ProductoId == "p1").Select(x => x.Cantidad).SingleAsync() == 4m
            && await db.MovimientosBodega.CountAsync(x => x.OperacionId == entryOp) == 1, "entrada directa a bodega conserva existencias e idempotencia");
        var changedEntryRejected = false;
        try { await repository.RegistrarEntradaBodegaAsync(entry with { Items = [new("p1", 3m)] }, actor, default); }
        catch (InvalidOperationException) { changedEntryRejected = true; }
        Check(changedEntryRejected && await db.ExistenciasBodega.Where(x => x.ProductoId == "p1").Select(x => x.Cantidad).SingleAsync() == 4m,
            "mismo id de entrada con cantidad distinta se rechaza sin cambiar stock");

        var shortageTransfer = await repository.DespacharAsync(new CrearTrasladoDatos(Guid.NewGuid().ToString("D"), "Bodega", null, "Sucursal", "s2", "Recepción con faltante", [new("p1", 2m)]), actor, default);
        await repository.RecibirAsync(shortageTransfer, [new("p1", 1.25m)], actor, default);
        var shortageDetail = await repository.ObtenerAsync(shortageTransfer, default);
        Check(shortageDetail?.Traslado.Estado == "RecibidoConDiferencia" && shortageDetail.Items.Single().CantidadRecibida == 1.25m
            && shortageDetail.Items.Single().Cantidad - shortageDetail.Items.Single().CantidadRecibida == 0.75m
            && await db.ExistenciasInventario.Where(x => x.SucursalId == "s2" && x.ProductoId == "p1").Select(x => x.Cantidad).SingleAsync() == 8.25m,
            "recepción menor acredita solo lo recibido y conserva faltante en el historial");

        var rejected = false;
        try { await repository.DespacharAsync(new CrearTrasladoDatos(Guid.NewGuid().ToString("D"), "Bodega", null, "Sucursal", "s1", "Stock insuficiente", [new("p1", 99m)]), actor, default); }
        catch (InvalidOperationException) { rejected = true; }
        Check(rejected && !await db.TrasladosInventario.AnyAsync(x => x.Motivo == "Stock insuficiente"), "existencia insuficiente revierte el traslado completo");

        var counts = new TomasInventarioRepository(db);
        var countId = await counts.CrearAsync(UbicacionInventario.BodegaCentralId, "Conteo bodega QA", "QA", actor, default);
        var count = await counts.ObtenerAsync(countId, actor, default);
        var countItem = count.Items.Single();
        await counts.IniciarAsync(countId, countItem.Id, actor, default);
        count = await counts.ObtenerAsync(countId, actor, default);
        countItem = count.Items.Single();
        var actualStock = await db.ExistenciasBodega.Where(x => x.ProductoId == "p1").Select(x => x.Cantidad).SingleAsync();
        await counts.ContarAsync(countId, countItem.Id, countItem.Revision, actualStock + 1.5m, "conteo físico", actor, default);
        await counts.FinalizarAsync(countId, actor, default);
        Check(await db.ExistenciasBodega.Where(x => x.ProductoId == "p1").Select(x => x.Cantidad).SingleAsync() == actualStock + 1.5m
            && await db.MovimientosBodega.AnyAsync(x => x.Referencia == $"TOMA:{countId}" && x.Tipo == "Ajuste" && x.Cantidad == 1.5m)
            && !await db.ExistenciasInventario.AnyAsync(x => x.SucursalId == UbicacionInventario.BodegaCentralId && x.ProductoId == "p1"),
            "toma física de bodega ajusta únicamente stock y movimientos de bodega");

        var stockBeforePurchase = await db.ExistenciasBodega.Where(x => x.ProductoId == "p1").Select(x => x.Cantidad).SingleAsync();
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));
        var purchaseId = await new ComprasRepository(db).CrearAsync(
            new NuevaCompraDatos(UbicacionInventario.BodegaCentralId, "proveedor-bodega-qa", "FAC-BODEGA-QA", today,
                "Crédito", null, "Compra de integración", [new("p1", 1.25m, 3.5m)], ArchivoUrl: "/api/data/archivos/qa-bodega-factura"),
            "u1", "operador1", "inventario", null, "127.0.0.1", default);
        var purchase = await db.Compras.AsNoTracking().SingleAsync(x => x.Id == purchaseId);
        Check(purchase.SucursalId == UbicacionInventario.BodegaCentralId && purchase.Tipo == "Crédito" && purchase.ArchivoUrl == "/api/data/archivos/qa-bodega-factura"
            && purchase.CuentaPorPagarId is not null
            && await db.CuentasPorPagar.AnyAsync(x => x.Id == purchase.CuentaPorPagarId && x.Total == 4.38m && x.Pagado == 0m)
            && await db.ExistenciasBodega.Where(x => x.ProductoId == "p1").Select(x => x.Cantidad).SingleAsync() == stockBeforePurchase + 1.25m
            && await db.MovimientosBodega.AnyAsync(x => x.Referencia == purchaseId && x.Tipo == "Compra" && x.Cantidad == 1.25m),
            "compra de bodega conserva factura, crea cuenta por pagar y aumenta stock con movimiento trazable");
    }
}
