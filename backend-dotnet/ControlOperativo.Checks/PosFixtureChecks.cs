using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

static class PosFixtureChecks
{
    private static IReadOnlyList<DenominacionEfectivo> CashBreakdown(decimal amount)
    {
        var remaining=decimal.ToInt64(amount*100m);var result=new List<DenominacionEfectivo>();
        foreach(var d in ArqueoEfectivo.DenominacionesBase)
        {
            var cents=decimal.ToInt64(d.Valor*100m);var quantity=(int)(remaining/cents);remaining%=cents;result.Add(d with{Cantidad=quantity});
        }
        if(remaining!=0)throw new InvalidOperationException("El importe del fixture no se puede representar con las denominaciones aprobadas.");
        return result;
    }
    private static AbrirCajaSolicitud Opening(DateOnly date,string branch,string shift,string box,decimal amount)=>
        new(date,branch,shift,amount,box,CashBreakdown(amount),true);

    public static async Task RunAsync(string connection)
    {
        var options = new DbContextOptionsBuilder<ControlOperativoDbContext>().UseNpgsql(connection).Options;
        await using (var configDb = new ControlOperativoDbContext(options))
        {
            var branch = await configDb.Sucursales.SingleAsync(x => x.Id == "que-taco-1");
            var original = branch.MostrarGuiasPos;
            var others = await configDb.Sucursales.Where(x => x.Id != branch.Id)
                .ToDictionaryAsync(x => x.Id, x => x.MostrarGuiasPos);
            branch.ConfigurarGuiasPos(false);
            await configDb.SaveChangesAsync();
            await using (var reader = new ControlOperativoDbContext(options))
            {
                if (await reader.Sucursales.Where(x => x.Id == branch.Id).Select(x => x.MostrarGuiasPos).SingleAsync())
                    throw new Exception("Las guías de la sucursal no se conservaron al volver a consultar.");
                foreach (var other in await reader.Sucursales.Where(x => x.Id != branch.Id).ToListAsync())
                    if (other.MostrarGuiasPos != others[other.Id]) throw new Exception("Se modificaron guías de otra sucursal.");
            }
            branch.ConfigurarGuiasPos(original);
            var originalNoStock = branch.PermitirVentaSinExistenciasPos;
            var othersNoStock = await configDb.Sucursales.Where(x => x.Id != branch.Id)
                .ToDictionaryAsync(x => x.Id, x => x.PermitirVentaSinExistenciasPos);
            if (originalNoStock) throw new Exception("PermitirVentaSinExistenciasPos debe iniciar desactivado por defecto.");
            branch.ConfigurarVentaSinExistenciasPos(true);
            await configDb.SaveChangesAsync();
            await using (var reader = new ControlOperativoDbContext(options))
            {
                if (!await reader.Sucursales.Where(x => x.Id == branch.Id).Select(x => x.PermitirVentaSinExistenciasPos).SingleAsync())
                    throw new Exception("La configuración de ventas sin existencias no se conservó al volver a consultar.");
                foreach (var other in await reader.Sucursales.Where(x => x.Id != branch.Id).ToListAsync())
                    if (other.PermitirVentaSinExistenciasPos != othersNoStock[other.Id]) throw new Exception("Se modificó el modo sin existencias de otra sucursal.");
            }
            branch.ConfigurarVentaSinExistenciasPos(originalNoStock);
            await configDb.SaveChangesAsync();
            Console.WriteLine("OK: mensajes de guía y modo sin existencias persistidos por sucursal, sin afectar otras sucursales.");
        }
        var today = FechaOperativa.Hoy;
        const string cajero = "cajero-flujo-cuadre";
        string aperturaId;
        await using (var db = new ControlOperativoDbContext(options))
        {
            db.Usuarios.Add(new UsuarioCuenta
            {
                Uid = cajero, Username = cajero, Role = "viewer", SucursalId = "que-taco-1",
                CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
            aperturaId = await new CajaRepository(db).AbrirAsync(Opening(today, "que-taco-1", "dia", "caja-principal-que-taco-1", 0m),
                cajero, cajero, "viewer", null, default);
        }
        async Task<PosVentaResultado> Sale(string operation, string product, decimal amount, decimal received)
        {
            await using var db = new ControlOperativoDbContext(options);
            return await new PosRepository(db).RegistrarVentaAsync(
                new NuevaPosVenta(operation, "Efectivo", received, "", [new(product, amount, 10m)]),
                cajero, cajero, "viewer", "que-taco-1", null, default);
        }

        var first = await Sale(Guid.NewGuid().ToString(), "producto-dotnet", 1, 20);
        if (first.Numero <= 0 || first.Total != 10 || first.Cambio != 10)
            throw new Exception("Ticket, total o cambio incorrecto en POS .NET.");
        await using (var db = new ControlOperativoDbContext(options))
        {
            var stock = await db.ExistenciasInventario.SingleAsync(x => x.SucursalId == "que-taco-1" && x.ProductoId == "producto-dotnet");
            if (stock.Cantidad != 1) throw new Exception("La venta no descontó una unidad.");
        }

        var operation = Guid.NewGuid().ToString();
        var repeatFirst = await Sale(operation, "producto-dotnet", 1, 10);
        var repeat = await Sale(operation, "producto-dotnet", 1, 10);
        if (!repeat.Repetida || repeat.Id != repeatFirst.Id) throw new Exception("Venta repetida no fue idempotente.");
        await using (var db = new ControlOperativoDbContext(options))
        {
            var stock = await db.ExistenciasInventario.SingleAsync(x => x.SucursalId == "que-taco-1" && x.ProductoId == "producto-dotnet");
            if (stock.Cantidad != 0 || await db.PosVentas.CountAsync(x => x.OperacionId == operation) != 1)
                throw new Exception("La venta repetida modificó el inventario o creó duplicado.");
        }

        Console.WriteLine("OK: POS .NET venta, ticket, vuelto, inventario e idempotencia en base temporal.");

        var concurrent = await Task.WhenAll(
            TrySale(Guid.NewGuid().ToString()), TrySale(Guid.NewGuid().ToString()));
        async Task<Exception?> TrySale(string op)
        {
            try { await Sale(op, "producto-concurrente", 1, 10); return null; }
            catch (Exception ex) { return ex; }
        }
        await using (var db = new ControlOperativoDbContext(options))
        {
            var stock = await db.ExistenciasInventario.SingleAsync(x => x.SucursalId == "que-taco-1" && x.ProductoId == "producto-concurrente");
            var count = await db.PosVentaItems.CountAsync(x => x.ProductoId == "producto-concurrente");
            if (stock.Cantidad != 0 || count != 1 || concurrent.Count(x => x is null) != 1)
                throw new Exception("Dos ventas concurrentes descontaron la última unidad o no se registró una sola venta.");
        }
        Console.WriteLine("OK: POS .NET dos ventas simultáneas conservan una sola unidad vendida.");

        const string proveedorId = "qa-proveedor-cuadre";
        string purchaseId;
        await using (var db = new ControlOperativoDbContext(options))
        {
            db.Proveedores.Add(new Proveedor
            {
                Id = proveedorId, Nombre = "Proveedor QA", DiasCredito = 15, Activo = true,
                CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
            purchaseId = await new ComprasRepository(db).CrearAsync(
                new NuevaCompraDatos("que-taco-1", proveedorId, "QA-FACT-1", today, "Crédito", null, "",
                    [new CompraLineaDatos("producto-compra", 2m, 4m)], aperturaId, "Proveedor QA"),
                cajero, cajero, "viewer", "que-taco-1", null, default);
        }
        await using (var db = new ControlOperativoDbContext(options))
        {
            var purchase = await db.Compras.SingleAsync(x => x.Id == purchaseId);
            var stock = await db.ExistenciasInventario.SingleAsync(x => x.SucursalId == "que-taco-1" && x.ProductoId == "producto-compra");
            if (purchase.Total != 8m || purchase.CuentaPorPagarId is null || stock.Cantidad != 2m
                || !await db.MovimientosInventario.AnyAsync(x => x.Referencia == purchaseId && x.Tipo == "Compra")
                || !await db.Bitacora.AnyAsync(x => x.EntidadId == purchaseId && x.Modulo == "Caja"))
                throw new Exception("La compra a crédito no guardó factura, inventario, kardex y bitácora en conjunto.");
        }
        Console.WriteLine("OK: compra a crédito registra factura, inventario, kardex y auditoría.");

        await using (var db = new ControlOperativoDbContext(options))
        {
            await new GastosRepository(db).CrearAsync(
                new NuevoGastoAdministrativo(today, "que-taco-1", "Otro", "Gasto QA", "Prueba de persistencia",
                    3m, "Efectivo", "Propietaria", "", "", null, null),
                cajero, cajero, "viewer", null, default);
        }
        await using (var db = new ControlOperativoDbContext(options))
        {
            if (!await db.PagosAdministrativos.AnyAsync(x => x.Beneficiario == "GASTO QA" && x.Monto == 3m)
                || !await db.Bitacora.AnyAsync(x => x.Modulo == "Gastos" && x.Accion == "Registrar pago" && x.Descripcion.Contains("Q 3.00")))
                throw new Exception("El gasto no quedó persistido junto con su registro de auditoría.");
        }
        Console.WriteLine("OK: gasto administrativo persiste con su evento de auditoría.");

        await using (var db = new ControlOperativoDbContext(options))
        {
            var rejected = false;
            try { await new CajaRepository(db).AnularAsync(aperturaId, "Prueba", cajero, cajero, "viewer", null, default); }
            catch (InvalidOperationException) { rejected = true; }
            if (!rejected) throw new Exception("La apertura con ventas pudo anularse.");
        }
        Console.WriteLine("OK: caja .NET impide anular una apertura con ventas POS.");

        var entryId=Guid.NewGuid().ToString();
        for(var attempt=0;attempt<2;attempt++) {
            await using var db=new ControlOperativoDbContext(options);
            await new PosOperacionRepository(db).EntradaAsync(aperturaId,new(entryId,5m,"Entrada QA",""),cajero,cajero,"viewer","admin-prueba","Fondo autorizado para la prueba",default);
        }
        await using(var db=new ControlOperativoDbContext(options)) {
            var summary=await new PosOperacionRepository(db).ResumenAsync(aperturaId,cajero,default);
            if(summary.Entradas!=5m||summary.EfectivoEsperado!=35m)throw new Exception("Entrada repetida duplicada o resumen incorrecto.");
            var audit=await db.Bitacora.AsNoTracking().SingleAsync(x=>x.EntidadId==entryId&&x.Accion=="Registrar entrada");
            if(audit.DatosNuevos is null||!audit.DatosNuevos.Contains("admin-prueba")||!audit.DatosNuevos.Contains("Fondo autorizado para la prueba"))
                throw new Exception("La bitácora de la entrada no guarda quién autorizó ni el motivo.");
            var denied=false;
            try{await new PosOperacionRepository(db).EntradaAsync(aperturaId,new(Guid.NewGuid().ToString(),9m,"Sin autorizar",""),cajero,cajero,"viewer","","",default);}
            catch(InvalidOperationException){denied=true;}
            if(!denied||await db.EntradasCaja.CountAsync(x=>x.AperturaId==aperturaId)!=1)
                throw new Exception("Se guardó una entrada sin autorización.");
            var forbidden=false;
            try {await new PosOperacionRepository(db).ResumenAsync(aperturaId,"cajero-dos",default);}catch(UnauthorizedAccessException){forbidden=true;}
            if(!forbidden)throw new Exception("Resumen de otro cajero permitido.");
        }
        Console.WriteLine("OK: entrada de caja idempotente, resumen y aislamiento por cajero.");
        string sameBranchOpening;
        await using (var db = new ControlOperativoDbContext(options))
        {
            var caja=new CajaRepository(db);
            var firstOpening=await caja.AperturaActivaAsync(cajero,default);
            if(firstOpening is null)throw new Exception("Falta la caja inicial del primer cajero.");
            sameBranchOpening=await caja.AbrirAsync(Opening(firstOpening.Fecha,firstOpening.SucursalId,firstOpening.TurnoId,"qa-caja-que-taco-1-2",7m),
                "cajero-tres","cajero-tres","viewer",null,default);
            var second=await caja.AperturaActivaAsync("cajero-tres",default);
            var ownState=await caja.EstadoAsync(firstOpening.SucursalId,false,default,"cajero-tres");
            if(second?.Id!=sameBranchOpening || ownState.AperturaId!=sameBranchOpening || ownState.EfectivoInicial!=7m)
                throw new Exception("El segundo cajero no pudo abrir o ver su propia caja.");
            var firstState=await caja.EstadoAsync(firstOpening.SucursalId,false,default,cajero);
            if(firstState.AperturaId!=firstOpening.Id || firstState.EfectivoInicial!=0m)
                throw new Exception("El estado de caja mezcló información de dos cajeros.");
            var forbidden=false;
            try { await new PosOperacionRepository(db).ResumenAsync(firstOpening.Id,"cajero-tres",default); }
            catch(UnauthorizedAccessException){forbidden=true;}
            if(!forbidden)throw new Exception("Un cajero pudo consultar el resumen de otro.");
        }
        await using (var db = new ControlOperativoDbContext(options))
        {
            var secondClosure=await new CajaRepository(db).CerrarAsync(new CerrarCajaSolicitud(sameBranchOpening,7m,0m,true,true,17m,CashBreakdown(17m)),
                "cajero-tres","cajero-tres","","viewer",null,default);
            if(secondClosure.EfectivoEsperado!=7m || secondClosure.EfectivoVentas!=0m || secondClosure.DiferenciaCaja!=10m || secondClosure.EfectivoLiquidar!=10m)
                throw new Exception("El cierre del segundo cajero incluyó movimientos de otra caja.");
            if(await new CajaRepository(db).FondoAnteriorAsync("que-taco-1",cajero,default) is not null)
                throw new Exception("El fondo anterior muestra el cierre de otro cajero.");
            if(await new CajaRepository(db).FondoAnteriorAsync("que-taco-1","cajero-tres",default)!=7m)
                throw new Exception("No se recuperó el fondo del cierre propio.");
        }
        Console.WriteLine("OK: dos cajeros en la misma sucursal y turno abren, consultan y cierran cajas independientes.");

        async Task<Exception?> ConcurrentOpening()
        {
            try { await using var db=new ControlOperativoDbContext(options); await new CajaRepository(db).AbrirAsync(
                Opening(today,"que-taco-1","dia","qa-caja-que-taco-1-3",0m),"cajero-concurrente","cajero-concurrente","viewer",null,default); return null; }
            catch(Exception ex) { return ex; }
        }
        var openingAttempts=await Task.WhenAll(ConcurrentOpening(),ConcurrentOpening());
        await using (var db=new ControlOperativoDbContext(options))
        {
            var openings=await db.AperturasCaja.Where(a=>a.UsuarioUid=="cajero-concurrente"&&a.Estado=="Abierto").ToListAsync();
            if(openings.Count!=1||openingAttempts.Count(x=>x is null)!=1)
                throw new Exception("Los intentos simultáneos permitieron más de una caja para el mismo cajero.");
            await new CajaRepository(db).AnularAsync(openings[0].Id,"Fin de prueba", "cajero-concurrente","cajero-concurrente","viewer",null,default);
        }
        Console.WriteLine("OK: las aperturas simultáneas de un mismo cajero no duplican su caja.");
        async Task<Exception?> OpenDifferentCashier(string user)
        {
            try { await using var db=new ControlOperativoDbContext(options); var box=user=="cajero-cuatro"?"qa-caja-que-taco-1-4":"qa-caja-que-taco-1-5"; await new CajaRepository(db).AbrirAsync(
                Opening(today,"que-taco-1","dia",box,0m),user,user,"viewer",null,default); return null; }
            catch(Exception ex) { return ex; }
        }
        var separateAttempts=await Task.WhenAll(OpenDifferentCashier("cajero-cuatro"),OpenDifferentCashier("cajero-cinco"));
        if(separateAttempts.Any(x=>x is not null))throw new Exception("Aperturas simultáneas de cajeros distintos fallaron.",separateAttempts.First(x=>x is not null));
        await using (var db=new ControlOperativoDbContext(options))
        {
            var openings=await db.AperturasCaja.Where(a=>(a.UsuarioUid=="cajero-cuatro"||a.UsuarioUid=="cajero-cinco")&&a.Estado=="Abierto").ToListAsync();
            if(openings.Count!=2)throw new Exception("No quedaron abiertas las dos cajas independientes.");
            foreach(var opening in openings)await new CajaRepository(db).AnularAsync(opening.Id,"Fin de prueba",opening.UsuarioUid,opening.Username,"viewer",null,default);
        }
        Console.WriteLine("OK: cajeros diferentes pueden abrir simultáneamente en la misma sucursal.");
        await using (var db = new ControlOperativoDbContext(options))
        {
            var secondOpening = await new CajaRepository(db).AbrirAsync(
                Opening(today, "que-taco-2", "dia", "caja-principal-que-taco-2", 15m),
                "cajero-dos", "cajero-dos", "viewer", null, default);
            if (string.IsNullOrWhiteSpace(secondOpening)) throw new Exception("La caja no abrió.");
        }
        await using (var db = new ControlOperativoDbContext(options))
        {
            var rejected = false;
            try { await new CajaRepository(db).AbrirAsync(Opening(today, "que-taco-2", "dia", "caja-principal-que-taco-2", 15m),
                "cajero-dos", "cajero-dos", "viewer", null, default); }
            catch (InvalidOperationException) { rejected = true; }
            if (!rejected) throw new Exception("Se permitió una segunda apertura de la misma caja.");
        }
        Console.WriteLine("OK: caja .NET apertura con fondo y segunda apertura rechazada.");

        CierreCajaItem closure;
        async Task RechazarCuadre(Func<CajaRepository, Task> action, string mensaje)
        {
            await using var db = new ControlOperativoDbContext(options);
            try { await action(new CajaRepository(db)); }
            catch (InvalidOperationException ex) when (ex.Message.Contains(mensaje, StringComparison.Ordinal)) { return; }
            throw new Exception("El cuadre aceptó una operación inválida: " + mensaje);
        }
        await RechazarCuadre(caja => caja.CerrarAsync(
            new(aperturaId, 0m, 0m, true, true),
            cajero, cajero, "", "viewer", null, default), "efectivo contado");
        await RechazarCuadre(caja => caja.CerrarAsync(
            new(aperturaId, 0m, 0m, true, true,30m),
            cajero, cajero, "", "viewer", null, default), "arqueo");
        await RechazarCuadre(caja => caja.CerrarAsync(
            new(aperturaId, 31m, 30m, true, true, 30m, CashBreakdown(30m)),
            cajero, cajero, "", "viewer", null, default), "superar el efectivo contado");
        await using (var db = new ControlOperativoDbContext(options))
            closure = await new CajaRepository(db).CerrarAsync(
                new CerrarCajaSolicitud(aperturaId, 5m, 30m, true, true,30m,CashBreakdown(30m)),
                cajero, cajero, "prueba@example.invalid", "viewer", null, default);
        if (closure.EfectivoVentas != 30m || closure.EfectivoEsperado != 35m || closure.TotalGeneral != 25m)
            throw new Exception("El cierre no concilia ventas en efectivo, efectivo esperado y saldo a liquidar.");
        await using (var db = new ControlOperativoDbContext(options))
        {
            var saved = await db.CierresCaja.SingleAsync(x => x.Id == closure.Id);
            using var json = System.Text.Json.JsonDocument.Parse(saved.ArqueoJson);
            var denominaciones = json.RootElement[0].GetProperty("denominaciones");
            if (denominaciones.GetArrayLength() != ArqueoEfectivo.DenominacionesBase.Count
                || denominaciones.EnumerateArray().Any(x => x.GetProperty("cantidad").GetInt32() < 0
                    || x.GetProperty("valor").GetDecimal() == 0.01m)
                || denominaciones.EnumerateArray().Sum(x => x.GetProperty("valor").GetDecimal() * x.GetProperty("cantidad").GetInt32()) != 30m
                || closure.DiferenciaCaja != -5m)
                throw new Exception("El cierre no conservó el desglose del arqueo físico.");

            var ticket = await db.PosVentas.SingleAsync(v => v.Id == first.Id);
            ticket.CreatedAt = today.AddDays(1).ToDateTime(new TimeOnly(6, 30), DateTimeKind.Utc);
            await db.SaveChangesAsync();
        }
        foreach (var (ventas, esperado, diferenciaCaja, faltante, sobrante, diferenciaVentas) in new[]
                 { (30m, 35m, -5m, 5m, 0m, 0m), (23m, 28m, 2m, 0m, 2m, 7m),
                   (25m, 30m, 0m, 0m, 0m, 5m), (32m, 37m, -7m, 7m, 0m, -2m), (30m, 35m, -5m, 5m, 0m, 0m) })
        {
            await using (var db = new ControlOperativoDbContext(options))
                await new CajaRepository(db).RegistrarSistemaAsync(
                    new RegistrarSistemaCierreSolicitud(closure.Id, ventas, 0m, 0m, "Revisión QA"),
                    "admin-prueba", "admin-prueba", "admin", null, default);
            await using var verify = new ControlOperativoDbContext(options);
            var saved = await verify.CierresCaja.SingleAsync(x => x.Id == closure.Id);
            using var json = System.Text.Json.JsonDocument.Parse(saved.TotalesJson);
            var totals = json.RootElement;
            if (totals.GetProperty("efectivoContado").GetDecimal() != 30m
                || totals.GetProperty("efectivoEsperado").GetDecimal() != esperado
                || totals.GetProperty("diferenciaCaja").GetDecimal() != diferenciaCaja
                || totals.GetProperty("faltanteEfectivo").GetDecimal() != faltante
                || totals.GetProperty("sobranteEfectivo").GetDecimal() != sobrante
                || totals.GetProperty("diferenciaVentasEfectivo").GetDecimal() != diferenciaVentas
                || saved.TotalGeneral != 25m)
                throw new Exception("La revisión administrativa alteró el arqueo u omitió entradas de caja.");

            var caja = new CajaRepository(verify);
            var conciliacion = await caja.ConciliarVentasCierreAsync(closure.Id, "que-taco-1", 999, default);
            if (conciliacion is not { TotalTickets: 3, Pagina: 1, RevisadoAt: not null }
                || conciliacion.FechaTurno != today
                || conciliacion.FormasPago.Single(x => x.FormaPago == "Efectivo") is not { TotalTickets: 30m } efectivo
                || efectivo.TotalCierre != ventas || efectivo.Diferencia != ventas - 30m
                || DateOnly.FromDateTime(FechaOperativa.AHoraGuatemala(conciliacion.Tickets.Single(t => t.Numero == first.Numero).FechaVentaUtc)) != today.AddDays(1)
                || await caja.ConciliarVentasCierreAsync(closure.Id, "que-taco-2", 1, default) is not null)
                throw new Exception("La conciliación del cierre mezcló turnos, sucursales o los importes revisados con los tickets.");
        }
        Console.WriteLine("OK: la conciliación separa tickets, revisión y arqueo, incluso cuando las ventas cruzan medianoche.");
        const string cuentaBanco = "qa-banco-cuadre";
        string facturaId;
        await using (var db = new ControlOperativoDbContext(options))
        {
            var compra = await db.Compras.SingleAsync(x => x.Id == purchaseId);
            facturaId = compra.CuentaPorPagarId!;
            db.CuentasBancarias.Add(new CuentaBancaria
            {
                Id = cuentaBanco, Banco = "Banco QA", Numero = "QA001", Nombre = "Caja QA",
                Titular = "QA", Activa = true, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
            db.CuentasBancariasSucursales.Add(new CuentaBancariaSucursal { CuentaId = cuentaBanco, SucursalId = "que-taco-1" });
            await db.SaveChangesAsync();
        }
        async Task<string> RegistrarLiquidacion(LiquidacionNueva solicitud)
        {
            await using var db = new ControlOperativoDbContext(options);
            return await new LiquidacionesRepository(db).RegistrarAsync(solicitud, "que-taco-1",
                "admin-prueba", "admin-prueba", "admin", "{}", "/caja/cierres", default);
        }
        var deposito = new LiquidacionNueva(closure.Id, "deposito", 20m, DateTime.UtcNow,
            "", "QA-DEP", "", "", "", "", "Efectivo", null, "", cuentaBanco, [], OperacionId: Guid.NewGuid());
        var pago = deposito with
        {
            Tipo = "proveedor", Monto = 4m, Referencia = "QA-PAGO", CuentaBancariaId = null,
            ProveedorId = proveedorId, Aplicaciones = [new(facturaId, 4m)], OperacionId = Guid.NewGuid()
        };
        var depositosRepetidos = await Task.WhenAll(RegistrarLiquidacion(deposito), RegistrarLiquidacion(deposito));
        var depositoId = depositosRepetidos[0];
        var pagoId = await RegistrarLiquidacion(pago);
        if (depositosRepetidos[1] != depositoId || await RegistrarLiquidacion(deposito) != depositoId
            || await RegistrarLiquidacion(pago) != pagoId)
            throw new Exception("El reintento de liquidación no conservó el movimiento original.");
        await using (var db = new ControlOperativoDbContext(options))
        {
            var estado = await db.EstadosLiquidacionCierre.SingleAsync(x => x.CierreId == closure.Id);
            var factura = await db.CuentasPorPagar.SingleAsync(x => x.Id == facturaId);
            if (estado.Efectivo != 25m || estado.Aplicado != 24m || estado.Pendiente != 1m
                || factura.Total != 8m || factura.Pagado != 4m
                || await db.Liquidaciones.CountAsync(x => x.CierreId == closure.Id) != 2
                || await db.Depositos.CountAsync(x => x.LiquidacionId == depositoId && x.Monto == 20m) != 1
                || await db.MovimientosBancarios.CountAsync(x => x.OrigenId == depositoId && x.Monto == 20m && x.Estado == "Registrado") != 1
                || await db.PagosProveedor.CountAsync(x => x.LiquidacionId == pagoId && x.TotalUtilizado == 4m) != 1
                || await db.Bitacora.CountAsync(x => (x.EntidadId == depositoId || x.EntidadId == pagoId) && x.Accion == "Registrar") != 2)
                throw new Exception("La liquidación parcial no concilió caja, banco, proveedor y bitácora.");
        }
        await using (var db = new ControlOperativoDbContext(options))
        {
            var caja = new CajaRepository(db);
            await caja.RegistrarSistemaAsync(new(closure.Id, 28m, 0m, 0m, "Revisión QA"), "admin-prueba", "admin-prueba", "admin", null, default);
            var estado = await db.EstadosLiquidacionCierre.SingleAsync(x => x.CierreId == closure.Id);
            if (estado.Efectivo != 25m || estado.Aplicado != 24m)
                throw new Exception("Revisar ventas cambió el efectivo físico disponible.");
            await caja.RegistrarSistemaAsync(new(closure.Id, 30m, 0m, 0m, "Restaurar revisión QA"), "admin-prueba", "admin-prueba", "admin", null, default);
        }
        await using (var db = new ControlOperativoDbContext(options))
        {
            var caja = new CajaRepository(db);
            await caja.SolicitarCorreccionAsync(new(closure.Id, "Ajustar el fondo"), cajero, cajero, "viewer", null, default);
            var requestId = await db.SolicitudesCorreccionCierre.Where(x => x.CierreId == closure.Id).Select(x => x.Id).SingleAsync();
            await caja.ResolverCorreccionAsync(new(closure.Id, requestId, true, ""), "admin-prueba", "admin-prueba", "admin", null, default);
        }
        await RechazarCuadre(caja => caja.CorregirCierreAsync(new(closure.Id, 31m, 30m),
            cajero, cajero, "viewer", null, default), "superar el efectivo contado");
        await RechazarCuadre(caja => caja.CorregirCierreAsync(new(closure.Id, 7m, 30m),
            cajero, cajero, "viewer", null, default), "menor que el monto ya aplicado");
        await using (var db = new ControlOperativoDbContext(options))
        {
            await new CajaRepository(db).CorregirCierreAsync(new(closure.Id, 6m, 30m),
                cajero, cajero, "viewer", null, default);
            var liquidacion = await db.EstadosLiquidacionCierre.SingleAsync(x => x.CierreId == closure.Id);
            if (liquidacion.Efectivo != 24m || liquidacion.Aplicado != 24m || liquidacion.Pendiente != 0m)
                throw new Exception("La corrección válida no conservó el efectivo aplicado.");
        }
        Console.WriteLine("OK: cierre y corrección protegen el fondo contado y los importes ya liquidados.");
        foreach (var id in new[] { pagoId, depositoId })
        {
            await using var db = new ControlOperativoDbContext(options);
            await new LiquidacionesRepository(db).AnularAsync(id, "que-taco-1", "Anulación QA",
                "admin-prueba", "admin-prueba", "admin", "{}", "/caja/cierres", default);
        }
        await using (var db = new ControlOperativoDbContext(options))
        {
            var estado = await db.EstadosLiquidacionCierre.SingleAsync(x => x.CierreId == closure.Id);
            var factura = await db.CuentasPorPagar.SingleAsync(x => x.Id == facturaId);
            if (estado.Aplicado != 0m || estado.Pendiente != 24m || factura.Pagado != 0m
                || await db.Liquidaciones.CountAsync(x => x.CierreId == closure.Id && x.Estado == "Anulado") != 2
                || await db.Depositos.CountAsync(x => x.LiquidacionId == depositoId && x.Estado == "Anulado" && x.AnuladoPor == "admin-prueba") != 1
                || await db.MovimientosBancarios.CountAsync(x => x.OrigenId == depositoId && x.Estado == "Anulado") != 1
                || await db.PagosProveedor.AnyAsync(x => x.LiquidacionId == pagoId)
                || await db.Bitacora.CountAsync(x => (x.EntidadId == depositoId || x.EntidadId == pagoId) && x.Accion == "Anular") != 2)
                throw new Exception("La anulación no revirtió los importes de banco y proveedor ni restauró el saldo a liquidar.");
        }
        Console.WriteLine("OK: liquidaciones reales, reintentos, conciliación y anulación de banco y proveedor.");
        var cajaFuerteId = await RegistrarLiquidacion(deposito with
        {
            Tipo = "caja_fuerte", Monto = 5m, CuentaBancariaId = null, OperacionId = Guid.NewGuid()
        });
        await using (var db = new ControlOperativoDbContext(options))
        {
            var detalle = await new LiquidacionesRepository(db).CierreAsync(closure.Id, "que-taco-1", default);
            if (detalle is null || detalle.Resumen.Pendiente != 19m
                || !detalle.CuentasBancarias.Any(x => x.Id == cuentaBanco)
                || !detalle.Movimientos.Any(x => x.Id == cajaFuerteId && x.Destino == "Caja fuerte")
                || await db.Depositos.AnyAsync(x => x.LiquidacionId == cajaFuerteId)
                || await db.MovimientosBancarios.AnyAsync(x => x.OrigenId == cajaFuerteId))
                throw new Exception("Caja fuerte no quedó liquidada correctamente.");
            await new LiquidacionesRepository(db).AnularAsync(cajaFuerteId, "que-taco-1", "Anulación de caja fuerte QA",
                "admin-prueba", "admin-prueba", "admin", "{}", "/caja/cierres", default);
        }
        Console.WriteLine("OK: Caja fuerte aplica al cuadre, admite anulación y no afecta bancos.");
        await using (var db = new ControlOperativoDbContext(options))
        {
            var opening = await db.AperturasCaja.SingleAsync(x => x.Id == aperturaId);
            var sales = await db.PosVentas.Where(x => x.AperturaId == aperturaId).ToListAsync();
            if (opening.Estado != "Cerrado" || sales.Count != 3 || sales.Any(x => x.CierreId != closure.Id))
                throw new Exception("El cierre no vinculó correctamente las ventas o dejó abierto el turno.");
            var eventos = await db.Bitacora.Where(x => x.EntidadId == closure.Id && x.SucursalId == "que-taco-1"
                && x.Modulo == "Caja" && x.Resultado == "Exitoso").Select(x => new { x.Accion, x.UsuarioUid }).ToListAsync();
            if (eventos.Count(x => x.Accion == "Cerrar turno" && x.UsuarioUid == cajero) != 1
                || eventos.Count(x => x.Accion == "Revisar venta del sistema" && x.UsuarioUid == "admin-prueba") != 7
                || eventos.Count(x => x.Accion == "Solicitar corrección" && x.UsuarioUid == cajero) != 1
                || eventos.Count(x => x.Accion == "Aprobar corrección" && x.UsuarioUid == "admin-prueba") != 1
                || eventos.Count(x => x.Accion == "Guardar corrección" && x.UsuarioUid == cajero) != 1)
                throw new Exception("La bitácora del cuadre no concilia actor, sucursal y operaciones exitosas.");
        }
        await using (var db = new ControlOperativoDbContext(options))
        {
            var rejected = false;
            try
            {
                await new CajaRepository(db).CerrarAsync(new CerrarCajaSolicitud(aperturaId, 5m, 30m, true, true,30m,CashBreakdown(30m)),
                    cajero, cajero, "prueba@example.invalid", "viewer", null, default);
            }
            catch (InvalidOperationException) { rejected = true; }
            if (!rejected) throw new Exception("Se permitió cerrar dos veces el mismo turno.");
        }
        Console.WriteLine("OK: caja .NET cierre, conciliación, ventas vinculadas y doble cierre rechazado.");

        await using (var db = new ControlOperativoDbContext(options))
        {
            var report = await new ResultadosRepository(db).ConsultarAsync("que-taco-1", closure.Fecha, closure.Fecha, default);
            if (report.Totales.VentasEfectivo != 30m || report.Totales.Compras != 8m || report.Totales.Gastos != 3m
                || report.Totales.TotalIngresos != 30m || report.Totales.TotalEgresos != 11m || report.Totales.Resultado != 19m)
                throw new Exception("El reporte financiero no concilia ventas, compra a crédito y gasto registrados.");
        }
        Console.WriteLine("OK: venta, compra, gasto, cierre e ingresos/egresos concilian: Q 30.00 - Q 11.00 = Q 19.00.");

        var previousDay = today.AddDays(-1);
        await using (var db = new ControlOperativoDbContext(options))
        {
            if (!await db.CierresCaja.AnyAsync(x => x.Id == "paridad-cierre-sucursal-2"))
                db.CierresCaja.Add(new CierreCaja
                {
                    Id = "paridad-cierre-sucursal-2", Fecha = previousDay, SucursalId = "que-taco-2", Username = "qa-paridad",
                    CierreJson = "[{\"efectivo\":40,\"tarjeta\":20,\"pedidosYa\":10}]", ArqueoJson = "[{\"totalFel\":65}]",
                    VentasEfectivo = 40m, VentasTarjeta = 20m, VentasPedidosYa = 10m, TotalFel = 65m,
                    ComisionTarjetaPctAplicada = 0m, ComisionPedidosYaPctAplicada = 0m,
                    VentasConfirmadas = true, FelReportado = true, Estado = "Cerrado", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
                });

            if (!await db.CuentasPorPagar.AnyAsync(x => x.Id == "paridad-factura-sucursal-2"))
                db.CuentasPorPagar.Add(new CuentaPorPagar
                {
                    Id = "paridad-factura-sucursal-2", SucursalId = "que-taco-2", Proveedor = "Proveedor QA paridad",
                    Tipo = "credito_proveedor", Referencia = "QA-PARIDAD-1", Fecha = previousDay, Total = 6m, Pagado = 2m,
                    UpdatedAt = DateTime.UtcNow
                });

            if (!await db.PagosAdministrativos.AnyAsync(x => x.Id == "paridad-gasto-sucursal-2"))
                db.PagosAdministrativos.Add(new PagoAdministrativo
                {
                    Id = "paridad-gasto-sucursal-2", Fecha = previousDay, SucursalId = "que-taco-2", Tipo = "Operación",
                    Beneficiario = "QA Paridad", Descripcion = "Gasto independiente", Monto = 4m, FormaPago = "Efectivo",
                    PagadoPor = "Sucursal", CuentaPorPagarId = null, CreatedBy = "admin-prueba", CreatedAt = DateTime.UtcNow
                });

            if (!await db.CuentasBancarias.AnyAsync(x => x.Id == "paridad-cuenta-bancaria"))
                db.CuentasBancarias.Add(new CuentaBancaria
                {
                    Id = "paridad-cuenta-bancaria", Banco = "QA Paridad", Numero = "QA-0002", Titular = "QA",
                    Nombre = "Cuenta de pruebas de paridad", TipoCuenta = "Monetaria", Activa = true,
                    CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
                });

            if (!await db.MovimientosBancarios.AnyAsync(x => x.Id == "paridad-ingreso-sucursal-2"))
                db.MovimientosBancarios.Add(new MovimientoBancario
                {
                    Id = "paridad-ingreso-sucursal-2", CuentaId = "paridad-cuenta-bancaria", Fecha = previousDay,
                    Naturaleza = "entrada", Tipo = "otro_ingreso", Descripcion = "Ingreso manual QA",
                    Monto = 5m, SucursalId = "que-taco-2", Origen = "manual", Estado = "Registrado", CreatedAt = DateTime.UtcNow
                });
            if (!await db.MovimientosBancarios.AnyAsync(x => x.Id == "paridad-egreso-sucursal-2"))
                db.MovimientosBancarios.Add(new MovimientoBancario
                {
                    Id = "paridad-egreso-sucursal-2", CuentaId = "paridad-cuenta-bancaria", Fecha = previousDay,
                    Naturaleza = "salida", Tipo = "otro_egreso", Descripcion = "Egreso manual QA",
                    Monto = 2m, SucursalId = "que-taco-2", Origen = "manual", Estado = "Registrado", CreatedAt = DateTime.UtcNow
                });
            if (!await db.MovimientosBancarios.AnyAsync(x => x.Id == "paridad-anulado-sucursal-2"))
                db.MovimientosBancarios.Add(new MovimientoBancario
                {
                    Id = "paridad-anulado-sucursal-2", CuentaId = "paridad-cuenta-bancaria", Fecha = previousDay,
                    Naturaleza = "entrada", Tipo = "otro_ingreso", Descripcion = "Movimiento anulado QA",
                    Monto = 99m, SucursalId = "que-taco-2", Origen = "manual", Estado = "Anulado",
                    AnuladoAt = DateTime.UtcNow, AnuladoMotivo = "Fixture de comparación", CreatedAt = DateTime.UtcNow
                });
            await db.SaveChangesAsync();

            if (!await db.PagosAdministrativos.AnyAsync(x => x.Id == "paridad-abono-factura-sucursal-2"))
                db.PagosAdministrativos.Add(new PagoAdministrativo
                {
                    Id = "paridad-abono-factura-sucursal-2", Fecha = previousDay, SucursalId = "que-taco-2", Tipo = "Pago a proveedor",
                    Beneficiario = "Proveedor QA paridad", Descripcion = "Abono no duplicable", Monto = 2m, FormaPago = "Efectivo",
                    PagadoPor = "Sucursal", CuentaPorPagarId = "paridad-factura-sucursal-2", CreatedBy = "admin-prueba", CreatedAt = DateTime.UtcNow
                });
            await db.SaveChangesAsync();

            var report = new ResultadosRepository(db);
            var branchReport = await report.ConsultarAsync("que-taco-2", previousDay, previousDay, default);
            var branchTotals = branchReport.Totales;
            if (branchTotals.VentasEfectivo != 40m || branchTotals.VentasTarjeta != 20m || branchTotals.VentasPedidosYa != 10m
                || branchTotals.OtrosIngresos != 5m || branchTotals.Compras != 6m || branchTotals.Gastos != 4m
                || branchTotals.OtrosEgresos != 2m || branchTotals.TotalIngresos != 75m || branchTotals.TotalEgresos != 12m
                || branchTotals.Resultado != 63m || branchReport.ControlFel is not { Ventas: 70m, Fel: 65m, Diferencia: 5m, Cierres: 1 })
                throw new Exception("El reporte por sucursal/fecha no respetó pagos de factura, movimientos anulados o control FEL.");

            var allBranches = await report.ConsultarAsync("all", previousDay, today, default);
            var totals = allBranches.Totales;
            if (totals.VentasEfectivo != 70m || totals.VentasTarjeta != 20m || totals.VentasPedidosYa != 10m
                || totals.OtrosIngresos != 5m || totals.Compras != 14m || totals.Gastos != 7m || totals.OtrosEgresos != 2m
                || totals.TotalIngresos != 105m || totals.TotalEgresos != 23m || totals.Resultado != 82m
                || allBranches.Dias.Count != 2 || allBranches.Sucursales.Count != 2)
                throw new Exception("El reporte consolidado no agrupó correctamente fechas y sucursales del fixture.");
        }
        Console.WriteLine("OK: resultados por sucursal, rango de fechas, factura parcialmente pagada, movimiento anulado y FEL.");

        await using (var db = new ControlOperativoDbContext(options))
        {
            var reminderStart = DateTime.UtcNow.AddDays(20);
            if (!await db.Tareas.AnyAsync(x => x.Id == "paridad-agenda-alerta-futura"))
                db.Tareas.Add(new Tarea
                {
                    Id = "paridad-agenda-alerta-futura", Titulo = "Alerta fuera del mes visible", Descripcion = "QA agenda",
                    InicioAt = reminderStart, FinAt = reminderStart.AddHours(1), Prioridad = "Media", Estado = "Pendiente",
                    Frecuencia = "Nunca", AlertaJson = "{\"activa\":true,\"momento\":\"3 días antes\",\"canal\":\"Pestaña emergente\"}",
                    Visibilidad = "all", OwnerUid = "superadmin-prueba", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
                });
            await db.SaveChangesAsync();
            var agenda = await new AgendaRepository(db).ListarAsync("que-taco-2", "superadmin-prueba",
                DateTime.UtcNow.AddDays(-2), DateTime.UtcNow.AddDays(2), default);
            if (agenda.Eventos.Count(x => x.Id == "paridad-agenda-alerta-futura") != 1)
                throw new Exception("La agenda no incluyó exactamente una alerta futura que está fuera del periodo visible.");
        }
        Console.WriteLine("OK: agenda recupera recordatorios próximos aunque la fecha no pertenezca al periodo visible.");

        await RecetasFixtureChecks.RunAsync(options);
        await PosControlChecks.RunAsync(options);
        await CajaMediosPagoChecks.RunAsync(options);
        await ComprasAnulacionChecks.RunAsync(options);
        await VentasAnulacionChecks.RunAsync(options);
    }
}
