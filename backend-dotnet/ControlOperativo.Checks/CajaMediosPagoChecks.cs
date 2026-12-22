using System.Text.Json;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

// Compras, facturas y gastos del turno: efecto de cada medio de pago sobre el efectivo esperado,
// las cuentas por pagar y el inventario. Usa su propio cajero, turno, producto y proveedor, y al final
// retira sus movimientos para no alterar los demás checks ni la comparación de resultados.
static class CajaMediosPagoChecks
{
    const string Cajero = "cajero-medios";
    const string Sucursal = "que-taco-1";
    const string Apertura = "turno-medios-pago";
    const string Producto = "producto-medios-pago";
    const string Proveedor = "proveedor-medios-pago";
    const string TipoGasto = "tipo-gasto-medios-pago";

    public static async Task RunAsync(DbContextOptions<ControlOperativoDbContext> options)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));
        await using (var db = new ControlOperativoDbContext(options))
        {
            await db.Database.ExecuteSqlRawAsync("""
                INSERT INTO usuarios(uid, username, email, email_lower, role, sucursal_id, disabled)
                VALUES ('cajero-medios','cajero-medios','cajero-medios@example.invalid','cajero-medios@example.invalid','viewer','que-taco-1',false)
                ON CONFLICT (uid) DO NOTHING
                """);
            if (!await db.Proveedores.AnyAsync(x => x.Id == Proveedor))
                db.Proveedores.Add(new Proveedor { Id = Proveedor, Nombre = "PROVEEDOR MEDIOS QA", DiasCredito = 15, Activo = true, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });
            if (!await db.TiposGasto.AnyAsync(x => x.Id == TipoGasto))
                db.TiposGasto.Add(new TipoGasto { Id = TipoGasto, Nombre = "Servicios QA medios", Activo = true });
            if (!await db.Productos.AnyAsync(x => x.Id == Producto))
                await db.Database.ExecuteSqlRawAsync("""
                    INSERT INTO productos(id, nombre, unidad, categoria, activo, codigo, codigo_barras, precio_venta, costo_unitario, stock_minimo, vendible, tipo, updated_at)
                    VALUES ('producto-medios-pago','Insumo medios de pago QA','Unidad','QA',true,'QA-MED-1','QA-MED-1',0,1,0,false,'Insumo',now())
                    """);
            if (!await db.AperturasCaja.AnyAsync(x => x.Id == Apertura))
                db.AperturasCaja.Add(new AperturaCaja { Id = Apertura, Fecha = today, SucursalId = Sucursal, TurnoId = "dia", UsuarioUid = Cajero, Username = Cajero,
                    InicioAt = DateTime.UtcNow, EfectivoInicial = 500m, Estado = "Abierto", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }

        async Task<decimal> Expected()
        {
            await using var db = new ControlOperativoDbContext(options);
            return (await new PosOperacionRepository(db).ResumenAsync(Apertura, Cajero, default)).EfectivoEsperado;
        }
        async Task<decimal> Stock()
        {
            await using var db = new ControlOperativoDbContext(options);
            return await db.ExistenciasInventario.Where(x => x.SucursalId == Sucursal && x.ProductoId == Producto).Select(x => (decimal?)x.Cantidad).SingleOrDefaultAsync() ?? 0m;
        }
        async Task<int> Movements()
        {
            await using var db = new ControlOperativoDbContext(options);
            return await db.MovimientosInventario.CountAsync(x => x.SucursalId == Sucursal && x.ProductoId == Producto);
        }
        async Task<string> Purchase(string formaPago, decimal cantidad, decimal precio, string? detalle = null, string archivo = "")
        {
            var credit = formaPago == MedioPagoTurno.Credito;
            await using var db = new ControlOperativoDbContext(options);
            return await new ComprasRepository(db).CrearAsync(new NuevaCompraDatos(Sucursal, Proveedor, $"F-{formaPago}", today, credit ? "Crédito" : "Contado",
                credit ? null : formaPago, "", [new(Producto, cantidad, precio)], Apertura, null, null, archivo, detalle), Cajero, Cajero, "viewer", Sucursal, null, default);
        }
        async Task Expense(string formaPago, decimal monto, string? detalle = null, string? proveedor = null, string archivo = "")
        {
            await using var db = new ControlOperativoDbContext(options);
            await new MovimientosTurnoRepository(db).RegistrarGastoAsync(Apertura, new MovimientoTurnoGasto(TipoGasto, null, proveedor is null ? "Técnico QA" : "", formaPago, monto,
                $"Gasto {formaPago}", $"R-{formaPago}", "", null, proveedor, detalle, archivo), Cajero, Cajero, "viewer", null, default);
        }
        async Task Rejects(Func<Task> action, string message)
        {
            try { await action(); }
            catch (InvalidOperationException) { return; }
            throw new Exception(message);
        }
        void Check(bool condition, string message) { if (!condition) throw new Exception(message); }

        var expected = await Expected();
        Check(expected == 500m, $"El efectivo esperado inicial del turno de medios debía ser Q 500 y fue {expected}.");
        var stock = await Stock();
        var moves = await Movements();
        var createdPurchases = new List<string>();

        // Compra a crédito: cuenta por pagar al proveedor, inventario y kardex, sin tocar la caja.
        var credit = await Purchase(MedioPagoTurno.Credito, 4, 10m, archivo: "/api/data/archivos/qa-foto-credito");
        createdPurchases.Add(credit);
        await using (var db = new ControlOperativoDbContext(options))
        {
            var row = await db.Compras.AsNoTracking().SingleAsync(x => x.Id == credit);
            var account = row.CuentaPorPagarId is null ? null : await db.CuentasPorPagar.AsNoTracking().SingleAsync(x => x.Id == row.CuentaPorPagarId);
            Check(row.PagoId is null && account is { Total: 40m, Pagado: 0m } && account.ProveedorId == Proveedor && account.Vencimiento == today.AddDays(15),
                "La compra a crédito no creó la cuenta por pagar del proveedor con su vencimiento o generó un pago.");
            Check(row.ArchivoUrl == "/api/data/archivos/qa-foto-credito", "La compra del turno no conservó la foto del comprobante.");
        }
        Check(await Expected() == expected, "La compra a crédito cambió el efectivo esperado de la caja.");
        Check(await Stock() == stock + 4 && await Movements() == moves + 1, "La compra a crédito no sumó existencias y kardex.");
        Console.WriteLine("OK: compra del turno a crédito crea cuenta por pagar, suma inventario y no toca la caja.");

        // Transferencia bancaria: pago registrado, inventario, sin tocar la caja.
        createdPurchases.Add(await Purchase(MedioPagoTurno.Transferencia, 2, 15m));
        Check(await Expected() == expected, "La compra por transferencia cambió el efectivo esperado.");
        Check(await Stock() == stock + 6 && await Movements() == moves + 2, "La compra por transferencia no sumó existencias y kardex.");
        Console.WriteLine("OK: compra por transferencia suma inventario y no toca la caja.");

        // Otro medio: exige detalle y no toca la caja.
        await Rejects(() => Purchase(MedioPagoTurno.Otro, 1, 5m), "La compra con Otro medio de pago se aceptó sin detalle.");
        var other = await Purchase(MedioPagoTurno.Otro, 1, 5m, "Tarjeta de la propietaria");
        createdPurchases.Add(other);
        await using (var db = new ControlOperativoDbContext(options))
        {
            var row = await db.Compras.AsNoTracking().SingleAsync(x => x.Id == other);
            var payment = await db.PagosProveedor.AsNoTracking().SingleAsync(x => x.Id == row.PagoId);
            Check(string.Equals(row.FormaPagoDetalle, "Tarjeta de la propietaria", StringComparison.OrdinalIgnoreCase) && payment.FormaPago == MedioPagoTurno.Otro && payment.ItemsJson.Contains("Tarjeta de la propietaria", StringComparison.OrdinalIgnoreCase),
                "La compra con Otro medio no guardó el detalle de cómo se pagó.");
        }
        Check(await Expected() == expected, "La compra con Otro medio de pago cambió el efectivo esperado.");
        Check(await Stock() == stock + 7, "La compra con Otro medio no sumó existencias.");
        Console.WriteLine("OK: compra con Otro medio exige el detalle, suma inventario y no toca la caja.");

        // Efectivo desde caja: única salida que reduce el efectivo esperado.
        createdPurchases.Add(await Purchase(MedioPagoTurno.Efectivo, 3, 20m));
        Check(await Expected() == expected - 60m, "La compra en efectivo no se descontó del efectivo esperado.");
        Check(await Stock() == stock + 10 && await Movements() == moves + 4, "La compra en efectivo no sumó existencias y kardex.");
        expected -= 60m;
        Console.WriteLine("OK: compra en efectivo desde caja reduce el efectivo esperado y suma inventario.");

        // Gastos operativos: nunca mueven inventario; solo el efectivo reduce la caja.
        var accountsBefore = await CountAccounts(options);
        await Rejects(() => Expense(MedioPagoTurno.Credito, 80m), "El gasto a crédito se aceptó sin proveedor.");
        await Expense(MedioPagoTurno.Credito, 80m, proveedor: Proveedor, archivo: "/api/data/archivos/qa-foto-gasto");
        await using (var db = new ControlOperativoDbContext(options))
        {
            var records = await db.GastosTurno.AsNoTracking().Where(x => x.AperturaId == Apertura).ToListAsync();
            var json = records.Select(x => JsonDocument.Parse(x.GastoJson).RootElement).Single(x => x.GetProperty("formaPago").GetString() == MedioPagoTurno.Credito);
            var accountId = json.GetProperty("cuentaPorPagarId").GetString();
            var account = await db.CuentasPorPagar.AsNoTracking().SingleAsync(x => x.Id == accountId);
            Check(account is { Total: 80m, Pagado: 0m, Tipo: "factura_proveedor" } && account.ProveedorId == Proveedor && json.GetProperty("fileUrl").GetString() == "/api/data/archivos/qa-foto-gasto",
                "El gasto a crédito no creó la factura por pagar del proveedor o no guardó su foto.");
        }
        Check(await CountAccounts(options) == accountsBefore + 1, "El gasto a crédito no creó exactamente una cuenta por pagar.");
        Check(await Expected() == expected, "El gasto a crédito cambió el efectivo esperado.");
        Console.WriteLine("OK: gasto a crédito crea la factura por pagar del proveedor y no toca la caja.");

        await Expense(MedioPagoTurno.Transferencia, 25m);
        await Rejects(() => Expense(MedioPagoTurno.Otro, 12m), "El gasto con Otro medio de pago se aceptó sin detalle.");
        await Expense(MedioPagoTurno.Otro, 12m, "Vale de la propietaria");
        Check(await Expected() == expected, "Un gasto por transferencia u Otro medio cambió el efectivo esperado.");
        await Expense(MedioPagoTurno.Efectivo, 30m);
        Check(await Expected() == expected - 30m, "El gasto en efectivo no se descontó del efectivo esperado.");
        Check(await Stock() == stock + 10 && await Movements() == moves + 4, "Un gasto operativo movió el inventario.");
        Console.WriteLine("OK: gastos por transferencia u Otro no tocan la caja; en efectivo la reducen; ningún gasto mueve inventario.");

        // Editar la compra a crédito sin abonos reemplaza su cuenta por pagar en lugar de dejarla en cero.
        await using (var db = new ControlOperativoDbContext(options))
        {
            var old = await db.Compras.AsNoTracking().SingleAsync(x => x.Id == credit);
            await new ComprasRepository(db).CrearAsync(new NuevaCompraDatos(Sucursal, Proveedor, "F-Crédito", today, "Crédito", null, "", [new(Producto, 5, 10m)],
                Apertura, null, credit), Cajero, Cajero, "viewer", Sucursal, null, default);
            var edited = await db.Compras.AsNoTracking().SingleAsync(x => x.Id == credit);
            var account = await db.CuentasPorPagar.AsNoTracking().SingleAsync(x => x.Id == edited.CuentaPorPagarId);
            Check(account.Total == 50m && !await db.CuentasPorPagar.AnyAsync(x => x.Id == old.CuentaPorPagarId) && edited.ArchivoUrl == "/api/data/archivos/qa-foto-credito",
                "Editar la compra a crédito no reemplazó su cuenta por pagar o perdió la foto.");
        }
        Check(await Stock() == stock + 11, "Editar la compra a crédito no ajustó las existencias.");
        Console.WriteLine("OK: editar una compra a crédito sin abonos reemplaza su cuenta por pagar y conserva la foto.");

        await Cleanup(options, createdPurchases);
    }

    static async Task<int> CountAccounts(DbContextOptions<ControlOperativoDbContext> options)
    {
        await using var db = new ControlOperativoDbContext(options);
        return await db.CuentasPorPagar.CountAsync(x => x.ProveedorId == Proveedor);
    }

    static async Task Cleanup(DbContextOptions<ControlOperativoDbContext> options, IReadOnlyList<string> purchases)
    {
        await using var db = new ControlOperativoDbContext(options);
        var compras = await db.Compras.Where(x => purchases.Contains(x.Id)).ToListAsync();
        var paymentIds = compras.Where(x => x.PagoId != null).Select(x => x.PagoId!).ToArray();
        db.MovimientosInventario.RemoveRange(await db.MovimientosInventario.Where(x => x.ProductoId == Producto).ToListAsync());
        await db.SaveChangesAsync();
        db.LotesSucursal.RemoveRange(await db.LotesSucursal.Where(x => x.ProductoId == Producto || (x.CompraId != null && purchases.Contains(x.CompraId))).ToListAsync());
        db.ItemsCompra.RemoveRange(await db.ItemsCompra.Where(x => purchases.Contains(x.CompraId)).ToListAsync());
        db.ExistenciasInventario.RemoveRange(await db.ExistenciasInventario.Where(x => x.ProductoId == Producto).ToListAsync());
        db.GastosTurno.RemoveRange(await db.GastosTurno.Where(x => x.AperturaId == Apertura).ToListAsync());
        await db.SaveChangesAsync();
        db.Compras.RemoveRange(compras);
        await db.SaveChangesAsync();
        db.PagosProveedor.RemoveRange(await db.PagosProveedor.Where(x => paymentIds.Contains(x.Id) || x.AperturaId == Apertura).ToListAsync());
        db.CuentasPorPagar.RemoveRange(await db.CuentasPorPagar.Where(x => x.ProveedorId == Proveedor).ToListAsync());
        var opening = await db.AperturasCaja.SingleAsync(x => x.Id == Apertura);
        opening.Estado = "Anulada"; opening.AnuladaAt = DateTime.UtcNow; opening.AnuladaMotivo = "Check de medios de pago";
        await db.SaveChangesAsync();
    }
}
