using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

internal static class ComprasAnulacionChecks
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
        const string providerId = "qa-prov-anulacion-chino";
        const string productId = "qa-prod-anulacion-carne";
        const string openShiftId = "qa-apertura-anulacion";
        const string closedClosureId = "qa-cierre-anulacion";
        const string adminUid = "superadmin-prueba";
        var today = FechaOperativa.Hoy;
        var createdPurchases = new List<string>();
        var createdAccounts = new List<string>();
        var createdPayments = new List<string>();

        await CleanupAsync(options, branch, providerId, productId, openShiftId, closedClosureId);
        try
        {
            await using (var db = new ControlOperativoDbContext(options))
            {
                db.Proveedores.Add(new Proveedor
                {
                    Id = providerId, Nombre = "Carnicería El Chino QA", DiasCredito = 0, Activo = true,
                    CreatedBy = adminUid, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
                });
                db.Productos.Add(new Producto
                {
                    Id = productId, Codigo = "QA-ANUL-CARNE", CodigoBarras = "", Nombre = "Carne QA Anulación", Unidad = "lb", Categoria = "INSUMOS",
                    PrecioVenta = 0m, CostoUnitario = 64.60m, StockMinimo = 1m, Vendible = false, Activo = true,
                    Tipo = "Insumo", UpdatedAt = DateTime.UtcNow
                });
                await db.SaveChangesAsync();
                db.ExistenciasInventario.Add(new InventarioExistencia
                {
                    SucursalId = branch, ProductoId = productId, Cantidad = 0m, UpdatedAt = DateTime.UtcNow
                });
                db.AperturasCaja.Add(new AperturaCaja
                {
                    Id = openShiftId, Fecha = today, SucursalId = branch, TurnoId = "dia",
                    UsuarioUid = adminUid, Username = "superadmin-qa", InicioAt = DateTime.UtcNow,
                    EfectivoInicial = 1000m, Estado = "Abierto", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
                });
                db.CierresCaja.Add(new CierreCaja
                {
                    Id = closedClosureId, Fecha = today.AddDays(-2), SucursalId = branch, TurnoId = "dia",
                    UsuarioUid = adminUid, Username = "superadmin-qa", Estado = "Cerrado",
                    InicioAt = DateTime.UtcNow.AddDays(-2), CierreAt = DateTime.UtcNow.AddDays(-2),
                    TotalesJson = "{}", ArqueoJson = "[]", CierreJson = "[]", GastosJson = "[]",
                    CategoriasJson = "[]", ExtrasJson = "{}", CreatedAt = DateTime.UtcNow.AddDays(-2), UpdatedAt = DateTime.UtcNow.AddDays(-2)
                });
                await db.SaveChangesAsync();
            }

            // 1. Idempotencia: mismo OperacionId no debe duplicar la compra ni el inventario
            var opId = Guid.NewGuid().ToString("D");
            string p1;
            await using (var db = new ControlOperativoDbContext(options))
            {
                var repo = new ComprasRepository(db);
                var data = new NuevaCompraDatos(branch, providerId, "FAC-646", today, "Crédito", null, "Compra original",
                    [new CompraLineaDatos(productId, 10m, 64.60m)], OperacionId: opId);
                p1 = await repo.CrearAsync(data, adminUid, "admin-qa", "superadmin", branch, "127.0.0.1", default);
                var p1Retry = await repo.CrearAsync(data, adminUid, "admin-qa", "superadmin", branch, "127.0.0.1", default);
                if (p1 != p1Retry) throw new Exception("La idempotencia por OperacionId generó un segundo registro de compra.");
                createdPurchases.Add(p1);
            }

            // 2. Prevención de duplicados: detecta compra activa con mismo proveedor, sucursal, fecha e importe
            string p2;
            await using (var db = new ControlOperativoDbContext(options))
            {
                var repo = new ComprasRepository(db);
                var dups = await repo.BuscarPosiblesDuplicadosAsync(branch, providerId, null, today, 646m, null, default);
                if (dups.Count != 1 || dups[0].Id != p1)
                    throw new Exception("No se detectó la posible compra duplicada con mismo proveedor, sucursal, fecha e importe.");

                // Confirmar segunda compra igual (con distinto OperacionId) simulando el caso Carnicería El Chino
                var data2 = new NuevaCompraDatos(branch, providerId, "FAC-646", today, "Crédito", null, "Duplicada por error",
                    [new CompraLineaDatos(productId, 10m, 64.60m)], OperacionId: Guid.NewGuid().ToString("D"));
                p2 = await repo.CrearAsync(data2, adminUid, "admin-qa", "superadmin", branch, "127.0.0.1", default);
                createdPurchases.Add(p2);
            }

            // Verificar existencias acumuladas = 20 y saldo proveedor = 1292
            await using (var db = new ControlOperativoDbContext(options))
            {
                var stock = await db.ExistenciasInventario.AsNoTracking().SingleAsync(x => x.SucursalId == branch && x.ProductoId == productId);
                if (stock.Cantidad != 20m) throw new Exception($"Existencia esperada 20, actual {stock.Cantidad}.");
                var det = await new ProveedoresRepository(db).DetalleAsync(providerId, branch, default)
                    ?? throw new Exception("No se encontró el proveedor QA.");
                if (det.Totales.Comprado != 1292m || det.Totales.Saldo != 1292m)
                    throw new Exception($"Saldo inicial esperado 1292.00, actual {det.Totales.Saldo}.");
            }

            // 3. Validaciones de permisos y motivo obligatorio al anular
            await using (var db = new ControlOperativoDbContext(options))
            {
                var repo = new ComprasRepository(db);
                await ExpectThrowsAsync<UnauthorizedAccessException>(() =>
                    repo.AnularAsync(p2, "Duplicada", "cajero-prueba", "cajero", "viewer", branch, "127.0.0.1", default),
                    "Un cajero (viewer) no debe poder anular compras.");
                await ExpectThrowsAsync<UnauthorizedAccessException>(() =>
                    repo.AnularAsync(p2, "Duplicada", "admin-prueba", "admin1", "admin", otherBranch, "127.0.0.1", default),
                    "Un admin de otra sucursal no debe poder anular compras ajenas.");
                await ExpectThrowsAsync<InvalidOperationException>(() =>
                    repo.AnularAsync(p2, "  ", adminUid, "admin-qa", "superadmin", branch, "127.0.0.1", default),
                    "Debe exigirse motivo obligatorio al anular.");
            }

            // 4. Anular compra duplicada p2 y comprobar reversión integral + preservación histórica
            await using (var db = new ControlOperativoDbContext(options))
            {
                var repo = new ComprasRepository(db);
                await repo.AnularAsync(p2, "Compra registrada por duplicado", adminUid, "admin-qa", "superadmin", branch, "127.0.0.1", default);

                var voided = await db.Compras.AsNoTracking().SingleAsync(x => x.Id == p2);
                if (voided.Estado != "Anulada" || voided.AnuladaAt is null || voided.AnuladaPorUid != adminUid
                    || voided.AnuladaPorNombre != "admin-qa" || voided.AnuladaMotivo != "Compra registrada por duplicado")
                    throw new Exception("La compra anulada no conservó su estado y metadatos completos de auditoría.");
                if (voided.CuentaPorPagarId is not null) createdAccounts.Add(voided.CuentaPorPagarId);

                var stock = await db.ExistenciasInventario.AsNoTracking().SingleAsync(x => x.SucursalId == branch && x.ProductoId == productId);
                if (stock.Cantidad != 10m) throw new Exception($"El inventario debió revertirse a 10, actual {stock.Cantidad}.");

                var lotsP2 = await db.LotesSucursal.AsNoTracking().Where(x => x.CompraId == p2).ToListAsync();
                if (lotsP2.Any(l => !l.Anulado || l.Disponible != 0m))
                    throw new Exception("Los lotes de la compra anulada deben quedar anulados con disponible en 0.");

                var kardexReversal = await db.MovimientosInventario.AsNoTracking()
                    .FirstOrDefaultAsync(m => m.Referencia == p2 && m.Tipo == "Ajuste" && m.Cantidad == -10m);
                if (kardexReversal is null) throw new Exception("No se registró el movimiento de reversión en el kardex.");

                var audit = await db.Bitacora.AsNoTracking()
                    .FirstOrDefaultAsync(b => b.Entidad == "Compra" && b.EntidadId == p2 && b.Accion == "Anular");
                if (audit is null) throw new Exception("No se registró el evento de anulación en la bitácora.");

                // Saldos de proveedor, Compras y gastos, Cuentas por pagar y Reportes excluyen p2
                var provDetalle = await new ProveedoresRepository(db).DetalleAsync(providerId, branch, default)!;
                if (provDetalle!.Totales.Comprado != 646m || provDetalle.Totales.Saldo != 646m)
                    throw new Exception($"El detalle del proveedor no actualizó el saldo a 646.00 (actual: {provDetalle.Totales.Saldo}).");
                var docP2 = provDetalle.Documentos.Single(d => d.CompraId == p2);
                if (docP2.Estado != "Anulada" || docP2.Saldo != 0m || docP2.PuedeAnularCompra || docP2.PuedeEditarCompra)
                    throw new Exception("El documento anulado debe mostrarse como Anulada, saldo 0 y sin acciones de pago/edición/anulación.");

                var cg = await repo.ResumenComprasGastosAsync(branch, today, today, "Carnicería El Chino QA", "compra", default);
                if (cg.Movimientos.Count != 2 || !cg.Movimientos.Any(m => m.Id == p2 && m.Estado == "Anulada"))
                    throw new Exception("El historial de Compras y gastos debe conservar la fila anulada con estado Anulada.");

                var repProv = await new ReportesRepository(db).ProveedoresAsync(branch, today, today, default);
                var repChino = repProv.Single(x => x.Id == providerId);
                if (repChino.Comprado != 646m || repChino.Saldo != 646m)
                    throw new Exception($"El reporte de proveedores incluyó la compra anulada (comprado={repChino.Comprado}, saldo={repChino.Saldo}).");

                var dupsAfterVoid = await repo.BuscarPosiblesDuplicadosAsync(branch, providerId, null, today, 646m, null, default);
                if (dupsAfterVoid.Count != 1 || dupsAfterVoid[0].Id != p1)
                    throw new Exception("La compra anulada no debe contarse como duplicado activo.");

                // 5. Impedir doble anulación, edición y pago sobre cuenta anulada
                await ExpectThrowsAsync<InvalidOperationException>(() =>
                    repo.AnularAsync(p2, "Segundo intento", adminUid, "admin-qa", "superadmin", branch, "127.0.0.1", default),
                    "No se debe permitir anular una compra más de una vez.");
                await ExpectThrowsAsync<InvalidOperationException>(() =>
                    repo.EditarDocumentoAsync(p2, new NuevaCompraDatos(branch, providerId, "FAC-X", today, "Crédito", null, "",
                        [new CompraLineaDatos(productId, 10m, 64.60m)]), adminUid, "admin-qa", "superadmin", branch, "127.0.0.1", default),
                    "No se debe permitir editar una compra anulada.");
                await ExpectThrowsAsync<InvalidOperationException>(() =>
                    new CuentasPorPagarRepository(db).PagarAsync(voided.CuentaPorPagarId!, branch, 10m, null, "", adminUid, "admin-qa", "superadmin", "127.0.0.1", default),
                    "No se debe permitir abonar una cuenta por pagar anulada.");
            }

            // 6. Bloquear anulación si hay abonos registrados en cuenta por pagar
            await using (var db = new ControlOperativoDbContext(options))
            {
                var c1 = await db.Compras.AsNoTracking().SingleAsync(x => x.Id == p1);
                if (c1.CuentaPorPagarId is not null) createdAccounts.Add(c1.CuentaPorPagarId);
                await new CuentasPorPagarRepository(db).PagarAsync(c1.CuentaPorPagarId!, branch, 100m, null, "", adminUid, "admin-qa", "superadmin", "127.0.0.1", default);
                await ExpectThrowsAsync<InvalidOperationException>(() =>
                    new ComprasRepository(db).AnularAsync(p1, "Intentar anular con abono", adminUid, "admin-qa", "superadmin", branch, "127.0.0.1", default),
                    "No se debe permitir anular una compra con pagos/abonos registrados.");
            }

            // 7. Bloquear anulación si el inventario/lote ya fue consumido
            await using (var db = new ControlOperativoDbContext(options))
            {
                var repo = new ComprasRepository(db);
                var pConsumed = await repo.CrearAsync(new NuevaCompraDatos(branch, providerId, "FAC-CONS", today, "Crédito", null, "",
                    [new CompraLineaDatos(productId, 5m, 10m)], OperacionId: Guid.NewGuid().ToString("D")),
                    adminUid, "admin-qa", "superadmin", branch, "127.0.0.1", default);
                createdPurchases.Add(pConsumed);
                var lot = await db.LotesSucursal.FirstAsync(l => l.CompraId == pConsumed);
                lot.Disponible = 3m;
                await db.SaveChangesAsync();
                await ExpectThrowsAsync<InvalidOperationException>(() =>
                    repo.AnularAsync(pConsumed, "Intentar anular con inventario consumido", adminUid, "admin-qa", "superadmin", branch, "127.0.0.1", default),
                    "No se debe permitir anular una compra cuyo lote ya fue consumido.");
            }

            // 8. Compra de contado en caja abierta: anular revierte efectivo esperado; en cierre cerrado: bloquea
            await using (var db = new ControlOperativoDbContext(options))
            {
                var repo = new ComprasRepository(db);
                var pCash = await repo.CrearAsync(new NuevaCompraDatos(branch, providerId, "FAC-CASH", today, "Contado", "Efectivo", "",
                    [new CompraLineaDatos(productId, 2m, 25m)], AperturaId: openShiftId, OperacionId: Guid.NewGuid().ToString("D")),
                    adminUid, "admin-qa", "superadmin", branch, "127.0.0.1", default);
                createdPurchases.Add(pCash);
                var cashBefore = await new PosOperacionRepository(db).ResumenAsync(openShiftId, adminUid, default);
                await repo.AnularAsync(pCash, "Error en compra contado", adminUid, "admin-qa", "superadmin", branch, "127.0.0.1", default);
                var cashAfter = await new PosOperacionRepository(db).ResumenAsync(openShiftId, adminUid, default);
                if (cashAfter.EfectivoEsperado - cashBefore.EfectivoEsperado != 50m)
                    throw new Exception($"Al anular compra contado en caja abierta el efectivo esperado debió subir Q 50.00 (delta actual: {cashAfter.EfectivoEsperado - cashBefore.EfectivoEsperado}).");

                var pClosed = await repo.CrearAsync(new NuevaCompraDatos(branch, providerId, "FAC-CERR", today, "Crédito", null, "",
                    [new CompraLineaDatos(productId, 1m, 15m)], OperacionId: Guid.NewGuid().ToString("D")),
                    adminUid, "admin-qa", "superadmin", branch, "127.0.0.1", default);
                createdPurchases.Add(pClosed);
                var closedEntity = await db.Compras.SingleAsync(x => x.Id == pClosed);
                closedEntity.CierreId = closedClosureId;
                await db.SaveChangesAsync();
                await ExpectThrowsAsync<InvalidOperationException>(() =>
                    repo.AnularAsync(pClosed, "Intentar anular compra cerrada", adminUid, "admin-qa", "superadmin", branch, "127.0.0.1", default),
                    "No se debe permitir anular una compra perteneciente a un cierre de caja.");
            }

            Console.WriteLine("OK: anulación de compras (reversión de inventario/lotes/kardex/CxP/caja, bloqueos de seguridad, duplicados e idempotencia).");
        }
        finally
        {
            await CleanupAsync(options, branch, providerId, productId, openShiftId, closedClosureId);
        }
    }

    private static async Task ExpectThrowsAsync<TEx>(Func<Task> action, string message) where TEx : Exception
    {
        try
        {
            await action();
        }
        catch (TEx)
        {
            return;
        }
        throw new Exception(message);
    }

    private static async Task CleanupAsync(DbContextOptions<ControlOperativoDbContext> options,
        string branch, string providerId, string productId, string openShiftId, string closedClosureId)
    {
        await using var db = new ControlOperativoDbContext(options);
        var purchaseIds = await db.Compras.Where(x => x.ProveedorId == providerId).Select(x => x.Id).ToListAsync();
        var accountIds = await db.CuentasPorPagar.Where(x => x.ProveedorId == providerId).Select(x => x.Id).ToListAsync();
        var paymentIds = await db.Compras.Where(x => x.ProveedorId == providerId && x.PagoId != null).Select(x => x.PagoId!).ToListAsync();

        db.LotesSucursal.RemoveRange(db.LotesSucursal.Where(x => x.ProductoId == productId || (x.CompraId != null && purchaseIds.Contains(x.CompraId))));
        db.MovimientosInventario.RemoveRange(db.MovimientosInventario.Where(x => x.ProductoId == productId));
        db.ItemsCompra.RemoveRange(db.ItemsCompra.Where(x => purchaseIds.Contains(x.CompraId)));
        db.Compras.RemoveRange(db.Compras.Where(x => purchaseIds.Contains(x.Id)));
        await db.SaveChangesAsync();

        db.PagosProveedor.RemoveRange(db.PagosProveedor.Where(x =>
            paymentIds.Contains(x.Id) || (x.CuentaPorPagarId != null && accountIds.Contains(x.CuentaPorPagarId)) || x.AperturaId == openShiftId));
        db.CuentasPorPagar.RemoveRange(db.CuentasPorPagar.Where(x => accountIds.Contains(x.Id)));
        db.ExistenciasInventario.RemoveRange(db.ExistenciasInventario.Where(x => x.SucursalId == branch && x.ProductoId == productId));
        db.Bitacora.RemoveRange(db.Bitacora.Where(x => (x.Entidad == "Compra" && purchaseIds.Contains(x.EntidadId ?? ""))
            || (x.Entidad == "Cuenta por pagar" && accountIds.Contains(x.EntidadId ?? ""))));
        await db.SaveChangesAsync();

        db.AperturasCaja.RemoveRange(db.AperturasCaja.Where(x => x.Id == openShiftId));
        db.CierresCaja.RemoveRange(db.CierresCaja.Where(x => x.Id == closedClosureId));
        db.Productos.RemoveRange(db.Productos.Where(x => x.Id == productId));
        db.Proveedores.RemoveRange(db.Proveedores.Where(x => x.Id == providerId));
        await db.SaveChangesAsync();
    }
}
