using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Infrastructure.Persistence;
using ControlOperativo.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

static class PosControlChecks
{
    const string Branch = "los-esquite", Cashier = "cajero-controles", Admin = "admin-controles", AdminPassword = "Clave-Controles-1";
    const string Product = "plato-controles", Supply = "insumo-controles";

    public static async Task RunAsync(DbContextOptions<ControlOperativoDbContext> options)
    {
        if (!PosRepository.PuedeAutorizarOperacion(new UsuarioCuenta { Role = "admin", PermisosPersonalizados = false }, "mesas:eliminar"))
            throw new Exception("Un administrador con permisos heredados no pudo autorizar la operación de mesa.");
        if (PosRepository.PuedeAutorizarOperacion(new UsuarioCuenta { Role = "admin", PermisosPersonalizados = true, PermisosJson = "[]" }, "mesas:eliminar"))
            throw new Exception("Un permiso personalizado vacío autorizó la cancelación de mesa.");
        if (!PosRepository.PuedeAutorizarOperacion(new UsuarioCuenta { Role = "admin", PermisosPersonalizados = true, PermisosJson = "[\"mesas:eliminar\"]" }, "mesas:eliminar"))
            throw new Exception("El permiso personalizado de cancelación no fue reconocido.");
        if (!PosRepository.PuedeAutorizarOperacion(new UsuarioCuenta { Role = "superadmin", PermisosPersonalizados = true, PermisosJson = "[]" }, "mesas:eliminar"))
            throw new Exception("El superadministrador perdió su autorización completa.");
        if (PosRepository.PuedeAutorizarEnSucursal(new UsuarioCuenta { Role = "admin", SucursalId = "otra-sucursal" }, Branch))
            throw new Exception("Una cuenta administrativa sin alcance asignado pudo autorizar otra sucursal.");
        if (!PosRepository.PuedeAutorizarEnSucursal(new UsuarioCuenta { Role = "admin", SucursalId = "otra-sucursal", SucursalesAccesoJson = "[\"los-esquite\"]" }, Branch))
            throw new Exception("El acceso explícito a una sucursal no fue reconocido para autorizar.");
        Console.WriteLine("OK: las autorizaciones verifican permiso individual y sucursal, manteniendo acceso completo al superadministrador.");

        ControlOperativoDbContext NewDb() => new(options);
        await using (var db = NewDb())
        {
            var admin = await db.Usuarios.SingleAsync(x => x.Uid == Admin);
            admin.PasswordHash = PasswordHashService.Hash(AdminPassword);
            await db.SaveChangesAsync();
        }

        PosAutorizacionSolicitud Auth(string password = AdminPassword) => new("admin-controles", password, "Autorizado en la prueba");
        async Task<PosVentaResultado> Sale(decimal price, string[]? excluded = null, bool savePrice = false, PosAutorizacionSolicitud? auth = null,
            string reason = "", string nit = "CF", string client = "")
        {
            await using var db = NewDb();
            return await new PosRepository(db).RegistrarVentaAsync(
                new NuevaPosVenta(Guid.NewGuid().ToString(), "Efectivo", 100m, client,
                    [new PosVentaLineaSolicitud(Product, 1, price, savePrice, excluded)], false, reason, auth, "", nit),
                Cashier, Cashier, "viewer", Branch, null, default);
        }
        async Task<decimal> Stock()
        {
            await using var db = NewDb();
            return (await db.ExistenciasInventario.AsNoTracking().SingleAsync(x => x.SucursalId == Branch && x.ProductoId == Supply)).Cantidad;
        }

        // NIT: el nombre solo se comparte dentro de la sucursal que lo registró.
        await Sale(10m, nit: "nit-qa-9", client: "Cliente Controles");
        await using (var db = NewDb())
        {
            var pos = new PosRepository(db);
            if (await pos.NombrePorNitAsync(Branch, "NIT-QA-9", default) != "CLIENTE CONTROLES")
                throw new Exception("El nombre por NIT no se encontró en la sucursal que lo registró.");
            if (await pos.NombrePorNitAsync("que-taco-1", "NIT-QA-9", default) != "")
                throw new Exception("El nombre por NIT se expuso a otra sucursal.");
        }
        Console.WriteLine("OK: el nombre por NIT se limita a la sucursal que lo registró.");

        // Un ingrediente obligatorio no puede retirarse durante la venta.
        var stockBefore = await Stock();
        var mandatoryRejected = false;
        try { await Sale(10m, excluded: [Supply]); }
        catch (InvalidOperationException ex) when (ex.Message.Contains("obligatorio", StringComparison.OrdinalIgnoreCase))
        {
            mandatoryRejected = true;
        }
        if (!mandatoryRejected || await Stock() != stockBefore)
            throw new Exception("Un ingrediente obligatorio pudo retirarse o alteró existencia.");
        Console.WriteLine("OK: los ingredientes obligatorios no pueden retirarse en el POS.");

        // Al configurarlo como opcional en la receta, excluirlo exige motivo/confirmación, no descuenta stock y deja incidencia.
        await using (var db = NewDb())
        {
            var ing = await db.RecetaIngredientes.SingleAsync(x => x.RecetaId == "receta-controles" && x.ProductoId == Supply);
            ing.EsOpcional = true;
            await db.SaveChangesAsync();
        }
        var needsAuth = false;
        try { await Sale(10m, excluded: [Supply]); }
        catch (PosConfirmacionRequeridaException ex)
        {
            needsAuth = ex.Faltantes.Any(f => f.Excluido && f.Insumo == "Insumo controles QA");
        }
        if (!needsAuth || await Stock() != stockBefore) throw new Exception("Excluir un insumo opcional no pidió confirmación o descontó existencia.");
        var excludedSale = await Sale(10m, excluded: [Supply], auth: Auth(), reason: "Cliente sin ingrediente");
        await using (var db = NewDb())
        {
            var incident = await db.PosIncidencias.AsNoTracking().SingleAsync(x => x.VentaId == excludedSale.Id);
            if (!incident.Tipo.Contains("Insumo excluido")) throw new Exception("La incidencia no registra el insumo excluido.");
        }
        if (await Stock() != stockBefore) throw new Exception("Una venta con el insumo opcional excluido descontó ese insumo.");
        Console.WriteLine("OK: excluir un insumo opcional requiere confirmación, no descuenta existencia y queda como incidencia.");

        // Un precio autorizado vale para la sucursal y no cambia el catálogo global.
        await Sale(12m, savePrice: true, auth: Auth(), reason: "Precio de la sucursal");
        await using (var db = NewDb())
        {
            var menu = await db.ProductosMenuSucursal.AsNoTracking().SingleAsync(x => x.SucursalId == Branch && x.ProductoId == Product);
            var global = await db.Productos.AsNoTracking().SingleAsync(x => x.Id == Product);
            if (menu.PrecioVenta != 12m || global.PrecioVenta != 10m) throw new Exception("El precio autorizado cambió el catálogo global o no quedó en la sucursal.");
        }
        var branchSale = await Sale(12m);
        if (branchSale.Total != 12m) throw new Exception("La sucursal no cobró su precio propio.");
        await using (var db = NewDb())
        {
            await new ProductosRepository(db).RestablecerPrecioMenuAsync(Product, Admin, Admin, "admin", Branch, null, default);
            var menu = await db.ProductosMenuSucursal.AsNoTracking().SingleAsync(x => x.SucursalId == Branch && x.ProductoId == Product);
            if (menu.PrecioVenta is not null) throw new Exception("Restablecer el precio no quitó el precio de la sucursal.");
        }
        if ((await Sale(10m)).Total != 10m) throw new Exception("Tras restablecer, la sucursal no volvió al precio global.");
        Console.WriteLine("OK: el precio autorizado es de la sucursal y se puede restablecer al precio global.");

        // Comprobantes: el tipo sale del contenido y queda ligado a la sucursal.
        await using (var db = NewDb())
        {
            var files = new LiquidacionesRepository(db);
            var rejected = false;
            try { await files.GuardarComprobanteAsync("factura.png", "image/png", "<html><script>1</script></html>"u8.ToArray(), default, sucursalId: Branch); }
            catch (InvalidOperationException) { rejected = true; }
            if (!rejected) throw new Exception("Se guardó un HTML disfrazado de imagen.");
            var url = await files.GuardarComprobanteAsync("recibo.exe", "text/html", [137, 80, 78, 71, 13, 10, 26, 10, 0, 0], default, sucursalId: Branch);
            var stored = await files.LeerComprobanteAsync(url[(url.LastIndexOf('/') + 1)..], default);
            if (stored is null || stored.Value.Info.Mime != "image/png" || stored.Value.Info.Nombre != "RECIBO.PNG" || stored.Value.Info.SucursalId != Branch)
                throw new Exception("El comprobante no conservó el tipo detectado, el nombre normalizado o la sucursal.");
        }
        Console.WriteLine("OK: los comprobantes usan el tipo real del archivo y quedan ligados a su sucursal.");

        // Autorizaciones fallidas: bloquean las autorizaciones del POS de ese administrador, no su inicio de sesión.
        for (var attempt = 1; attempt <= 5; attempt++)
        {
            await using var db = NewDb();
            try { await new PosRepository(db).AutorizarExcepcionAsync(Auth("incorrecta"), Branch, $"cajero-bloqueo-{attempt}", default, "caja:crear"); }
            catch (UnauthorizedAccessException) { }
        }
        await using (var db = NewDb())
        {
            var admin = await db.Usuarios.AsNoTracking().SingleAsync(x => x.Uid == Admin);
            if (admin.FailedAttempts != 0 || admin.LockedUntil is not null) throw new Exception("Las autorizaciones fallidas del POS bloquearon el inicio de sesión del administrador.");
            if (admin.PosAuthLockedUntil is null || admin.PosAuthLockedUntil <= DateTime.UtcNow) throw new Exception("Las autorizaciones fallidas no bloquearon al administrador en el POS.");
            var blocked = false;
            try { await new PosRepository(db).AutorizarExcepcionAsync(Auth(), Branch, "cajero-bloqueo-6", default, "caja:crear"); }
            catch (UnauthorizedAccessException) { blocked = true; }
            if (!blocked) throw new Exception("Una cuenta bloqueada en el POS aceptó una autorización.");
        }
        Console.WriteLine("OK: los intentos fallidos en el POS bloquean solo las autorizaciones de ese administrador.");
        await VerificarPagoPedidosYaAsync(options);
        await VerificarComplementosAsync(options);
    }

    private static async Task VerificarPagoPedidosYaAsync(DbContextOptions<ControlOperativoDbContext> options)
    {
        await using var db = new ControlOperativoDbContext(options);
        var sales = db.PosVentas.AsNoTracking().Where(v => v.SucursalId == Branch && v.Estado == "Completada");
        var cashBefore = await sales.Where(v => v.FormaPago == "Efectivo").SumAsync(v => (decimal?)v.Total) ?? 0m;
        var platformBefore = await sales.Where(v => v.FormaPago == "PedidosYa").SumAsync(v => (decimal?)v.Total) ?? 0m;
        var request = new NuevaPosVenta(Guid.NewGuid().ToString(), "Efectivo", 10m, "",
            [new PosVentaLineaSolicitud(Product, 1m, 10m)], OrigenPedido: PedidoModalidad.PedidosYa);
        var repo = new PosRepository(db);
        try
        {
            await repo.RegistrarVentaAsync(request, Cashier, Cashier, "viewer", Branch, null, default);
            throw new Exception("Se registró como efectivo una venta PedidosYa.");
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("PedidosYa", StringComparison.Ordinal)) { }
        var payment = request with { FormaPago = "PedidosYa", Recibido = 0m };
        var sale = await repo.RegistrarVentaAsync(payment, Cashier, Cashier, "viewer", Branch, null, default);
        var replay = await repo.RegistrarVentaAsync(payment, Cashier, Cashier, "viewer", Branch, null, default);
        var cashAfter = await sales.Where(v => v.FormaPago == "Efectivo").SumAsync(v => (decimal?)v.Total) ?? 0m;
        var platformAfter = await sales.Where(v => v.FormaPago == "PedidosYa").SumAsync(v => (decimal?)v.Total) ?? 0m;
        if (sale.FormaPago != "PedidosYa" || sale.Total != 10m || sale.Cambio != 0m || !replay.Repetida
            || replay.Id != sale.Id || cashAfter != cashBefore || platformAfter != platformBefore + sale.Total)
            throw new Exception("La venta PedidosYa alteró el efectivo o no conservó su medio de pago.");
        Console.WriteLine("OK: PedidosYa rechaza efectivo, registra su importe y conserva el cobro al reintentar.");
    }

    private static async Task VerificarComplementosAsync(DbContextOptions<ControlOperativoDbContext> options)
    {
        const string snack = "producto-compra";
        const string otherBranch = "que-taco-1";
        decimal baseStock;
        decimal otherBranchStock;
        await using (var db = new ControlOperativoDbContext(options))
        {
            baseStock = await db.ExistenciasInventario.Where(x => x.SucursalId == Branch && x.ProductoId == Supply)
                .Select(x => x.Cantidad).SingleAsync();
            otherBranchStock = await db.ExistenciasInventario.Where(x => x.SucursalId == otherBranch && x.ProductoId == snack)
                .Select(x => x.Cantidad).SingleAsync();
            db.ExistenciasInventario.Add(new InventarioExistencia
                { SucursalId = Branch, ProductoId = snack, Cantidad = 3, UpdatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
            var repository = new ComplementosRepository(db);
            if (!await repository.GuardarAsync(Product, [snack], "superadmin-prueba", "superadmin-prueba", null, default))
                throw new Exception("No se pudo vincular un producto directo existente.");
            var context = await new PosRepository(db).ContextoAsync(Cashier, default);
            var option = context?.Productos.Single(p => p.Id == Product).Complementos?.Single();
            if (option is not { Id: snack, Existencia: 3m, Disponible: true })
                throw new Exception("El catálogo POS no ofrece el snack vinculado con su existencia de sucursal.");
        }

        async Task<PosVentaResultado> Sale(string operation, params PosVentaLineaSolicitud[] lines)
        {
            await using var db = new ControlOperativoDbContext(options);
            return await new PosRepository(db).RegistrarVentaAsync(
                new NuevaPosVenta(operation, "Efectivo", 100m, "", lines), Cashier, Cashier, "viewer", Branch, null, default);
        }

        async Task Reject(string message, params PosVentaLineaSolicitud[] lines)
        {
            var operation = Guid.NewGuid().ToString();
            try
            {
                await Sale(operation, lines);
                throw new Exception("El POS cobró un pedido con complementos inválidos.");
            }
            catch (InvalidOperationException ex) when (ex.Message.Contains(message, StringComparison.Ordinal)) { }
            await using var db = new ControlOperativoDbContext(options);
            if (await db.PosVentas.AnyAsync(v => v.OperacionId == operation))
                throw new Exception("Un pedido rechazado dejó una venta registrada.");
        }

        await Reject("complemento válido", new PosVentaLineaSolicitud(Product, 1, 10));
        await Reject("complemento válido", new PosVentaLineaSolicitud(Product, 1, 10, ComplementoId: "producto-dotnet"));
        await Reject("Existencias insuficientes", new PosVentaLineaSolicitud(Product, 2, 10, ComplementoId: snack),
            new PosVentaLineaSolicitud(snack, 2, 10));

        var operation = Guid.NewGuid().ToString();
        var line = new PosVentaLineaSolicitud(Product, 2, 10, ComplementoId: snack);
        var sale = await Sale(operation, line);
        var retry = await Sale(operation, line);
        await using var verify = new ControlOperativoDbContext(options);
        var recorded = await verify.PosVentaItems.SingleAsync(x => x.VentaId == sale.Id);
        var stock = await verify.ExistenciasInventario.Where(x => x.ProductoId == snack || x.ProductoId == Supply)
            .ToDictionaryAsync(x => (x.SucursalId, x.ProductoId), x => x.Cantidad);
        if (sale.Total != 20m || !retry.Repetida || retry.Id != sale.Id
            || retry.Items.Single().ComplementoId != snack || string.IsNullOrWhiteSpace(recorded.ComplementoNombre)
            || recorded.ComplementoId != snack || recorded.Cantidad != 2m
            || stock[(Branch, snack)] != 1m || stock[(Branch, Supply)] != baseStock - 2m
            || stock[(otherBranch, snack)] != otherBranchStock
            || !await verify.MovimientosInventario.AnyAsync(x => x.ProductoId == snack && x.Referencia == sale.Id && x.Cantidad == -2m))
            throw new Exception("El combo no conservó el complemento, el precio o los consumos correctos.");
        Console.WriteLine("OK: el POS vincula un producto directo, valida existencias, conserva el complemento y descuenta por unidad una sola vez.");
    }
}
