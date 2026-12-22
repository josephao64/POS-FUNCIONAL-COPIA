using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

internal static class VentasAnulacionChecks
{
    public static async Task RunAsync(string connectionString)
    {
        var options = new DbContextOptionsBuilder<ControlOperativoDbContext>().UseNpgsql(connectionString).Options;
        await RunAsync(options);
    }

    public static async Task RunAsync(DbContextOptions<ControlOperativoDbContext> options)
    {
        const string branch = "que-taco-2";
        const string otherBranch = "que-taco-1";
        const string adminUid = "qa-va-superadmin";
        const string openShiftId = "qa-apertura-anulacion-venta";
        const string closedClosureId = "qa-cierre-anulacion-venta";

        const string carneId = "qa-va-carne";
        const string tomateId = "qa-va-tomate";
        const string salsaId = "qa-va-salsa";
        const string tortitaId = "qa-va-tortita";
        const string burgerId = "qa-va-burger";
        const string sodaId = "qa-va-soda";

        var prodIds = new[] { carneId, tomateId, salsaId, tortitaId, burgerId, sodaId };
        var today = FechaOperativa.Hoy;

        var origNoStock = false;
        await using (var preDb = new ControlOperativoDbContext(options))
        {
            origNoStock = await preDb.Sucursales.AsNoTracking()
                .Where(s => s.Id == branch)
                .Select(s => s.PermitirVentaSinExistenciasPos)
                .FirstOrDefaultAsync();
        }

        await CleanupAsync(options, branch, adminUid, prodIds, openShiftId, closedClosureId, origNoStock);
        try
        {
            await using (var db = new ControlOperativoDbContext(options))
            {
                var now = DateTime.UtcNow;
                var sucInit = await db.Sucursales.SingleAsync(s => s.Id == branch);
                if (sucInit.PermitirVentaSinExistenciasPos) sucInit.ConfigurarVentaSinExistenciasPos(false);
                db.Usuarios.Add(new UsuarioCuenta
                {
                    Uid = adminUid, Username = "superadmin-va-qa", Email = "superadmin-va-qa@example.invalid",
                    EmailLower = "superadmin-va-qa@example.invalid", Role = "superadmin", Disabled = false,
                    CreatedAt = now, UpdatedAt = now
                });
                db.Productos.AddRange(
                    new Producto { Id = carneId, Codigo = "QA-VA-CARNE", CodigoBarras = "", Nombre = "Carne molida QA", Unidad = "lb", Categoria = "INSUMOS", PrecioVenta = 0m, CostoUnitario = 20m, StockMinimo = 1m, Vendible = false, Activo = true, Tipo = "Insumo", UpdatedAt = now },
                    new Producto { Id = tomateId, Codigo = "QA-VA-TOMATE", CodigoBarras = "", Nombre = "Tomate QA", Unidad = "lb", Categoria = "INSUMOS", PrecioVenta = 0m, CostoUnitario = 5m, StockMinimo = 1m, Vendible = false, Activo = true, Tipo = "Insumo", UpdatedAt = now },
                    new Producto { Id = salsaId, Codigo = "QA-VA-SALSA", CodigoBarras = "", Nombre = "Salsa fresca QA", Unidad = "porcion", Categoria = "INSUMOS", PrecioVenta = 0m, CostoUnitario = 5m, StockMinimo = 1m, Vendible = false, Activo = true, Tipo = "Insumo", UpdatedAt = now },
                    new Producto { Id = tortitaId, Codigo = "QA-VA-TORTITA", CodigoBarras = "", Nombre = "Tortita elaborada QA", Unidad = "unidad", Categoria = "INSUMOS", PrecioVenta = 0m, CostoUnitario = 12m, StockMinimo = 1m, Vendible = false, Activo = true, Tipo = "Transformado", UpdatedAt = now },
                    new Producto { Id = burgerId, Codigo = "QA-VA-BURGER", CodigoBarras = "", Nombre = "Hamburguesa QA Anulación", Unidad = "unidad", Categoria = "HAMBURGUESAS", PrecioVenta = 35m, CostoUnitario = 17m, StockMinimo = 1m, Vendible = true, Activo = true, Tipo = "Transformado", RequiereCocina = true, UpdatedAt = now },
                    new Producto { Id = sodaId, Codigo = "QA-VA-SODA", CodigoBarras = "", Nombre = "Refresco sellado QA", Unidad = "unidad", Categoria = "BEBIDAS", PrecioVenta = 10m, CostoUnitario = 4m, StockMinimo = 1m, Vendible = true, Activo = true, Tipo = "NoTransformado", RequiereCocina = false, UpdatedAt = now });
                await db.SaveChangesAsync();

                var recSalsa = new Receta { Id = "qa-va-rec-salsa", ProductoId = salsaId, Codigo = "QA-VA-RS", Nombre = "Subreceta salsa QA", Rendimiento = 1m, ModoConsumo = "venta", EsSubreceta = true, Activa = true, UpdatedAt = now };
                var recTortita = new Receta { Id = "qa-va-rec-tortita", ProductoId = tortitaId, Codigo = "QA-VA-RT", Nombre = "Receta tortita lote QA", Rendimiento = 1m, ModoConsumo = "produccion", EsSubreceta = true, Activa = true, UpdatedAt = now };
                var recBurger = new Receta { Id = "qa-va-rec-burger", ProductoId = burgerId, Codigo = "QA-VA-RB", Nombre = "Receta burger QA", Rendimiento = 1m, ModoConsumo = "venta", EsSubreceta = false, Activa = true, UpdatedAt = now };
                db.Recetas.AddRange(recSalsa, recTortita, recBurger);
                await db.SaveChangesAsync();

                db.RecetaIngredientes.AddRange(
                    new RecetaIngrediente { RecetaId = recSalsa.Id, ProductoId = tomateId, Cantidad = 1m, ModalidadConsumo = RecetaReglas.ModalidadInsumo },
                    new RecetaIngrediente { RecetaId = recTortita.Id, ProductoId = carneId, Cantidad = 1m, ModalidadConsumo = RecetaReglas.ModalidadInsumo },
                    new RecetaIngrediente { RecetaId = recBurger.Id, ProductoId = tortitaId, Cantidad = 1m, ModalidadConsumo = RecetaReglas.ModalidadInsumo },
                    new RecetaIngrediente { RecetaId = recBurger.Id, ProductoId = salsaId, Cantidad = 1m, ModalidadConsumo = RecetaReglas.ModalidadSubrecetaMomento });

                db.ExistenciasInventario.AddRange(
                    new InventarioExistencia { SucursalId = branch, ProductoId = carneId, Cantidad = 10m, UpdatedAt = now },
                    new InventarioExistencia { SucursalId = branch, ProductoId = tomateId, Cantidad = 10m, UpdatedAt = now },
                    new InventarioExistencia { SucursalId = branch, ProductoId = tortitaId, Cantidad = 5m, UpdatedAt = now },
                    new InventarioExistencia { SucursalId = branch, ProductoId = sodaId, Cantidad = 6m, UpdatedAt = now });

                db.AperturasCaja.Add(new AperturaCaja
                {
                    Id = openShiftId, Fecha = today, SucursalId = branch, TurnoId = "dia",
                    UsuarioUid = adminUid, Username = "superadmin-qa", InicioAt = now,
                    EfectivoInicial = 500m, Estado = "Abierto", CreatedAt = now, UpdatedAt = now
                });
                db.CierresCaja.Add(new CierreCaja
                {
                    Id = closedClosureId, Fecha = today.AddDays(-2), SucursalId = branch, TurnoId = "dia",
                    UsuarioUid = adminUid, Username = "superadmin-qa", Estado = "Cerrado",
                    InicioAt = now.AddDays(-2), CierreAt = now.AddDays(-2),
                    TotalesJson = "{}", ArqueoJson = "[]", CierreJson = "[]", GastosJson = "[]",
                    CategoriasJson = "[]", CreatedByJson = "{}", ExtrasJson = "{}", CreatedAt = now, UpdatedAt = now
                });
                await db.SaveChangesAsync();
            }

            // 1. Venta normal (SÍ descuenta existencias al vender): 1 Hamburguesa (Q 35) + 1 Refresco sellado (Q 10) = Q 45 en Efectivo.
            string sale1Id;
            long burgerItem1Id, sodaItem1Id;
            await using (var db = new ControlOperativoDbContext(options))
            {
                var repo = new PosRepository(db);
                var sold = await repo.RegistrarVentaAsync(
                    new NuevaPosVenta(Guid.NewGuid().ToString(), "Efectivo", 50m, "Cliente QA",
                        [new(burgerId, 1m, 35m), new(sodaId, 1m, 10m)]),
                    adminUid, "superadmin-qa", "superadmin", branch, "127.0.0.1", default);
                sale1Id = sold.Id;

                var items = await db.PosVentaItems.AsNoTracking().Where(x => x.VentaId == sale1Id).OrderBy(x => x.Id).ToListAsync();
                burgerItem1Id = items.Single(x => x.ProductoId == burgerId).Id;
                sodaItem1Id = items.Single(x => x.ProductoId == sodaId).Id;

                var sTortita = await StockAsync(db, branch, tortitaId);
                var sTomate = await StockAsync(db, branch, tomateId);
                var sCarne = await StockAsync(db, branch, carneId);
                var sSoda = await StockAsync(db, branch, sodaId);
                if (sTortita != 4m || sTomate != 9m || sCarne != 10m || sSoda != 5m)
                    throw new Exception($"Stock tras venta inesperado: tortita={sTortita}, tomate={sTomate}, carne={sCarne}, soda={sSoda}");

                // Validar rechazo por rol, sucursal y motivo
                await ExpectAsync<UnauthorizedAccessException>(() =>
                    repo.AnularVentaAsync(sale1Id, new("Devuelto por cliente", [new(burgerItem1Id, "Merma"), new(sodaItem1Id, "Devolucion")]),
                        "cajero-qa", "cajero", "viewer", branch, "127.0.0.1", default),
                    "Cajero no puede anular ventas");
                await ExpectAsync<UnauthorizedAccessException>(() =>
                    repo.AnularVentaAsync(sale1Id, new("Devuelto por cliente", [new(burgerItem1Id, "Merma"), new(sodaItem1Id, "Devolucion")]),
                        "admin-otra", "admin", "admin", otherBranch, "127.0.0.1", default),
                    "Admin de otra sucursal no puede anular venta");
                await ExpectAsync<InvalidOperationException>(() =>
                    repo.AnularVentaAsync(sale1Id, new("  ", [new(burgerItem1Id, "Merma"), new(sodaItem1Id, "Devolucion")]),
                        adminUid, "superadmin-qa", "superadmin", branch, "127.0.0.1", default),
                    "Motivo obligatorio en anulación");
            }

            // 2. Anular venta #1: Hamburguesa -> Merma (reclasifica SIN descontar de nuevo), Refresco -> Devolucion (+1 stock).
            await using (var db = new ControlOperativoDbContext(options))
            {
                var repo = new PosRepository(db);
                var res = await repo.AnularVentaAsync(
                    sale1Id,
                    new AnularPosVentaSolicitud("Hamburguesa devuelta fría; refresco sellado intacto",
                        [new(burgerItem1Id, "Merma"), new(sodaItem1Id, "Devolucion")]),
                    adminUid, "superadmin-qa", "superadmin", branch, "127.0.0.1", default);

                if (res.ItemsMerma != 1 || res.ItemsDevolucion != 1 || res.MovimientosReclasificados != 2 || res.MovimientosMermaNuevos != 0 || res.MovimientosDevolucion != 1)
                    throw new Exception($"Resumen de anulación inesperado: merma={res.ItemsMerma}, dev={res.ItemsDevolucion}, recl={res.MovimientosReclasificados}, nuevos={res.MovimientosMermaNuevos}, devMov={res.MovimientosDevolucion}");

                // Existencias: tortita sigue en 4, tomate sigue en 9, carne sigue en 10 (sin doble descuento), soda regresa a 6.
                var sTortita = await StockAsync(db, branch, tortitaId);
                var sTomate = await StockAsync(db, branch, tomateId);
                var sCarne = await StockAsync(db, branch, carneId);
                var sSoda = await StockAsync(db, branch, sodaId);
                if (sTortita != 4m || sTomate != 9m || sCarne != 10m || sSoda != 6m)
                    throw new Exception($"Stock tras anulación incorrecto: tortita={sTortita}, tomate={sTomate}, carne={sCarne}, soda={sSoda}");

                // Kardex: 2 movimientos reclasificados a Merma (sin duplicar), 1 Devolucion para soda.
                var mermas = await db.MovimientosInventario.AsNoTracking()
                    .Where(m => m.SucursalId == branch && m.Referencia == sale1Id && m.Tipo == "Merma")
                    .ToListAsync();
                if (mermas.Count != 2 || !mermas.Any(m => m.ProductoId == tortitaId && m.Cantidad == -1m) || !mermas.Any(m => m.ProductoId == tomateId && m.Cantidad == -1m))
                    throw new Exception("Los consumos de la hamburguesa no se reclasificaron exactamente como Merma en Kardex.");
                if (mermas.Any(m => !(m.Observacion ?? "").Contains("superadmin-qa", StringComparison.OrdinalIgnoreCase) || !(m.Observacion ?? "").Contains("Hamburguesa devuelta fría", StringComparison.OrdinalIgnoreCase)))
                    throw new Exception("La observación de Merma en Kardex debe conservar usuario y motivo.");

                var sale1Row = await db.PosVentas.AsNoTracking().SingleAsync(v => v.Id == sale1Id);
                if (sale1Row.Estado != "Anulada" || sale1Row.CreatedBy != adminUid || sale1Row.AnuladaPor != adminUid || sale1Row.AnuladaAt is null || !sale1Row.AnuladaMotivo.Contains("Hamburguesa devuelta", StringComparison.Ordinal))
                    throw new Exception("No se persistió la auditoría de anulación en pos_ventas.");
                var burgerItemRow = await db.PosVentaItems.AsNoTracking().SingleAsync(i => i.Id == burgerItem1Id);
                var sodaItemRow = await db.PosVentaItems.AsNoTracking().SingleAsync(i => i.Id == sodaItem1Id);
                if (burgerItemRow.DestinoAnulacion != "Merma" || sodaItemRow.DestinoAnulacion != "Devolucion" || burgerItemRow.AnuladoAt is null)
                    throw new Exception("No se persistió destino_anulacion en pos_venta_items.");

                var cancelledComandas = await db.Database.SqlQuery<string>($"SELECT estado AS \"Value\" FROM comandas WHERE venta_id = {sale1Id}").ToListAsync();
                if (cancelledComandas.Count == 0 || cancelledComandas.Any(e => e != "Cancelado"))
                    throw new Exception("La comanda activa en cocina no se canceló al anular la venta.");

                var devoluciones = await db.MovimientosInventario.AsNoTracking()
                    .Where(m => m.SucursalId == branch && m.Referencia == sale1Id && m.Tipo == "Devolucion")
                    .ToListAsync();
                if (devoluciones.Count != 1 || devoluciones[0].ProductoId != sodaId || devoluciones[0].Cantidad != 1m)
                    throw new Exception("La devolución del producto recuperable no se registró en Kardex.");

                // Caja: totales del turno abierto excluyen los Q 45 anulados.
                var ctx = await repo.ContextoAsync(adminUid, default)
                    ?? throw new Exception("No se pudo leer el contexto de caja abierta.");
                if (ctx.Efectivo != 0m || ctx.VentasTotal != 0m || ctx.CantidadVentas != 0 || ctx.EfectivoInicial != 500m)
                    throw new Exception($"La caja del turno no revirtió el efectivo de la venta anulada: efectivo={ctx.Efectivo}, total={ctx.VentasTotal}, cant={ctx.CantidadVentas}");

                // Segundo intento de anulación debe bloquearse.
                await ExpectAsync<InvalidOperationException>(() =>
                    repo.AnularVentaAsync(sale1Id, new("Segundo intento", [new(burgerItem1Id, "Merma"), new(sodaItem1Id, "Devolucion")]),
                        adminUid, "superadmin-qa", "superadmin", branch, "127.0.0.1", default),
                    "No se puede anular una venta dos veces");
            }

            // 3. Venta SIN descuento previo de inventario (modo pruebas activo) -> al anular como Merma descuenta 1 SOLA vez sin duplicar.
            string sale2Id;
            long burgerItem2Id;
            await using (var db = new ControlOperativoDbContext(options))
            {
                var suc = await db.Sucursales.SingleAsync(s => s.Id == branch);
                suc.ConfigurarVentaSinExistenciasPos(true);
                await db.SaveChangesAsync();

                var repo = new PosRepository(db);
                var sold2 = await repo.RegistrarVentaAsync(
                    new NuevaPosVenta(Guid.NewGuid().ToString(), "Tarjeta", 35m, "Cliente Tarjeta",
                        [new(burgerId, 1m, 35m)], TipoTarjeta: "Debito"),
                    adminUid, "superadmin-qa", "superadmin", branch, "127.0.0.1", default);
                sale2Id = sold2.Id;
                burgerItem2Id = (await db.PosVentaItems.AsNoTracking().SingleAsync(x => x.VentaId == sale2Id)).Id;

                suc.ConfigurarVentaSinExistenciasPos(false);
                await db.SaveChangesAsync();

                // Antes de anular, stock no debió moverse (4 tortitas, 9 tomates, 10 carne)
                if (await StockAsync(db, branch, tortitaId) != 4m || await StockAsync(db, branch, tomateId) != 9m || await StockAsync(db, branch, carneId) != 10m)
                    throw new Exception("La venta en modo sin existencias modificó stock cuando no debía.");

                var res2 = await repo.AnularVentaAsync(
                    sale2Id,
                    new AnularPosVentaSolicitud("Error en cocina, pedido desechado", [new(burgerItem2Id, "Merma")]),
                    adminUid, "superadmin-qa", "superadmin", branch, "127.0.0.1", default);

                if (res2.MovimientosReclasificados != 0 || res2.MovimientosMermaNuevos != 2 || !res2.RequiereGestionExterna)
                    throw new Exception($"Anulación de venta sin descuento previo inesperada: nuevos={res2.MovimientosMermaNuevos}, ext={res2.RequiereGestionExterna}");

                // Descontó UNA SOLA VEZ: tortita=3, tomate=8, carne=10 (no expandió materia prima de tortita pre-elaborada!).
                if (await StockAsync(db, branch, tortitaId) != 3m || await StockAsync(db, branch, tomateId) != 8m || await StockAsync(db, branch, carneId) != 10m)
                    throw new Exception("La merma nueva no descontó exactamente una vez o duplicó consumo en producto elaborado.");
            }

            // 4. Bloquear anulación de venta perteneciente a cierre de caja registrado.
            await using (var db = new ControlOperativoDbContext(options))
            {
                var closedSaleId = "qa-va-venta-cerrada";
                db.PosVentas.Add(new PosVenta
                {
                    Id = closedSaleId, SucursalId = branch, AperturaId = openShiftId, CierreId = closedClosureId,
                    Estado = "Completada", Subtotal = 10m, Total = 10m, FormaPago = "Efectivo", Recibido = 10m,
                    OperacionId = Guid.NewGuid().ToString(), CreatedBy = adminUid, CreatedAt = DateTime.UtcNow
                });
                await db.SaveChangesAsync();
                var closedItem = new PosVentaItem
                {
                    VentaId = closedSaleId, ProductoId = sodaId, ProductoNombre = "Refresco sellado QA",
                    Cantidad = 1m, PrecioUnitario = 10m, CostoUnitario = 4m, Subtotal = 10m
                };
                db.PosVentaItems.Add(closedItem);
                await db.SaveChangesAsync();

                await ExpectAsync<InvalidOperationException>(() =>
                    new PosRepository(db).AnularVentaAsync(closedSaleId,
                        new("Intentar anular venta cerrada", [new(closedItem.Id, "Merma")]),
                        adminUid, "superadmin-qa", "superadmin", branch, "127.0.0.1", default),
                    "No se permite anular venta de un cierre de caja cerrado");
            }

            Console.WriteLine("OK: anulación de ventas con merma, reclasificación sin doble descuento, devolución recuperable, caja y bloqueo por cierre.");
        }
        finally
        {
            await CleanupAsync(options, branch, adminUid, prodIds, openShiftId, closedClosureId, origNoStock);
        }
    }

    private static async Task<decimal> StockAsync(ControlOperativoDbContext db, string branch, string productId) =>
        await db.ExistenciasInventario.AsNoTracking()
            .Where(x => x.SucursalId == branch && x.ProductoId == productId)
            .Select(x => x.Cantidad)
            .FirstOrDefaultAsync();

    private static async Task ExpectAsync<TException>(Func<Task> action, string description) where TException : Exception
    {
        try { await action(); }
        catch (TException) { return; }
        throw new Exception($"Se esperaba {typeof(TException).Name}: {description}");
    }

    private static async Task CleanupAsync(
        DbContextOptions<ControlOperativoDbContext> options,
        string branch,
        string adminUid,
        string[] prodIds,
        string openShiftId,
        string closedClosureId,
        bool origNoStock)
    {
        await using var db = new ControlOperativoDbContext(options);
        var suc = await db.Sucursales.FirstOrDefaultAsync(s => s.Id == branch);
        if (suc is not null && suc.PermitirVentaSinExistenciasPos != origNoStock)
        {
            suc.ConfigurarVentaSinExistenciasPos(origNoStock);
            await db.SaveChangesAsync();
        }
        var saleIds = await db.PosVentas.AsNoTracking()
            .Where(v => v.AperturaId == openShiftId || v.Id == "qa-va-venta-cerrada")
            .Select(v => v.Id)
            .ToArrayAsync();
        if (saleIds.Length > 0)
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM comanda_traza WHERE comanda_id IN (SELECT id FROM comandas WHERE venta_id = ANY({saleIds}))");
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM comanda_eventos WHERE comanda_id IN (SELECT id FROM comandas WHERE venta_id = ANY({saleIds}))");
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM comanda_items WHERE comanda_id IN (SELECT id FROM comandas WHERE venta_id = ANY({saleIds}))");
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM comandas WHERE venta_id = ANY({saleIds})");
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM comprobante_ventas WHERE venta_id = ANY({saleIds})");
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM pos_tickets_pdf WHERE venta_id = ANY({saleIds})");
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM pos_incidencias WHERE venta_id = ANY({saleIds})");
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM inventario_movimientos WHERE referencia = ANY({saleIds})");
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM pos_venta_items WHERE venta_id = ANY({saleIds})");
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM pos_ventas WHERE id = ANY({saleIds})");
        }
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM bitacora WHERE usuario_uid = {adminUid} OR entidad_id = ANY({saleIds})");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM inventario_movimientos WHERE sucursal_id = {branch} AND producto_id = ANY({prodIds})");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM inventario_existencias WHERE sucursal_id = {branch} AND producto_id = ANY({prodIds})");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM receta_ingredientes WHERE receta_id IN ('qa-va-rec-salsa', 'qa-va-rec-tortita', 'qa-va-rec-burger')");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM recetas WHERE id IN ('qa-va-rec-salsa', 'qa-va-rec-tortita', 'qa-va-rec-burger')");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM productos WHERE id = ANY({prodIds})");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM aperturas WHERE id = {openShiftId}");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM cierres WHERE id = {closedClosureId}");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM usuarios WHERE uid = {adminUid}");
    }
}
