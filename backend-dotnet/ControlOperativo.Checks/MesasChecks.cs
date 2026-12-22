using System.Reflection;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Infrastructure.Persistence;
using ControlOperativo.Infrastructure.Printing;
using ControlOperativo.Infrastructure.Security;
using ControlOperativo.Web.Controllers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

internal static class MesasChecks
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception("Fallo check Mesas: " + message);
        Console.WriteLine("OK: Mesas · " + message);
    }

    private static void Reject<TException>(Action action, string message) where TException : Exception
    {
        try { action(); }
        catch (TException) { Console.WriteLine("OK: Mesas · " + message); return; }
        throw new Exception("No se rechazó: " + message);
    }

    private static async Task RejectAsync<TException>(Func<Task> action, string message) where TException : Exception
    {
        try { await action(); }
        catch (TException) { Console.WriteLine("OK: Mesas · " + message); return; }
        throw new Exception("No se rechazó: " + message);
    }

    public static Task RunUnitAsync()
    {
        // 1. Normalización de códigos, nombres, formas y capacidad
        Check(ReglasMesas.NormalizarCodigo(" m01 ") == "M01", "Normaliza código de mesa a mayúsculas sin espacios");
        Check(ControlOperativo.Infrastructure.Security.PinAdministradorService.EsPinValido("4827")
            && ControlOperativo.Infrastructure.Security.PinAdministradorService.EsPinValido("482715"),
            "PIN de administrador acepta de 4 a 6 dígitos");
        Check(!ControlOperativo.Infrastructure.Security.PinAdministradorService.EsPinValido("1111")
            && !ControlOperativo.Infrastructure.Security.PinAdministradorService.EsPinValido("123")
            && !ControlOperativo.Infrastructure.Security.PinAdministradorService.EsPinValido("1234567")
            && !ControlOperativo.Infrastructure.Security.PinAdministradorService.EsPinValido("48a7")
            && !ControlOperativo.Infrastructure.Security.PinAdministradorService.EsPinValido(null),
            "PIN de administrador rechaza dígitos repetidos, longitud incorrecta y letras");
        Reject<InvalidOperationException>(() => ReglasMesas.NormalizarCodigo(""), "Rechaza código vacío");
        Reject<InvalidOperationException>(() => ReglasMesas.NormalizarCodigo("MESA 1!"), "Rechaza caracteres inválidos en código");
        Check(ReglasMesas.NormalizarForma("redonda") == "Redonda" && ReglasMesas.NormalizarForma("rectangular") == "Rectangular", "Normaliza formas válidas");
        Reject<InvalidOperationException>(() => ReglasMesas.NormalizarForma("Triangular"), "Rechaza forma desconocida");
        Reject<InvalidOperationException>(() => ReglasMesas.ValidarCapacidad(0), "Rechaza capacidad cero");

        // 2. Generación de lotes atómicos (sin límite fijo por restaurante)
        var batch = ReglasMesas.GenerarCodigosLote("m", 1, 20, 2, "Mesa");
        Check(batch.Count == 20 && batch[0].Codigo == "M01" && batch[19].Codigo == "M20" && batch[0].Nombre == "Mesa 1",
            "Genera lote de 20 mesas M01..M20 con ceros a la izquierda");
        Reject<InvalidOperationException>(() => ReglasMesas.GenerarCodigosLote("M", 1, 0, 2), "Rechaza lote de cantidad 0");
        Reject<InvalidOperationException>(() => ReglasMesas.GenerarCodigosLote("M", 0, 5, 2), "Rechaza número inicial < 1");

        // 3. Validación geométrica del plano en backend (límites, rotación y superposiciones)
        var map = new Dictionary<string, string> { ["t1"] = "M01", ["t2"] = "M02" };
        var validLayout = ReglasMesas.ValidarDistribucion(1200, 760,
            [new MesaPosicionDto("t1", 40, 40, 120, 90, 0, "Cuadrada"), new MesaPosicionDto("t2", 200, 40, 140, 80, 90, "Rectangular")], map);
        Check(validLayout.Count == 2, "Acepta plano válido sin superposiciones");

        Reject<InvalidOperationException>(() => ReglasMesas.ValidarDistribucion(1200, 760,
            [new MesaPosicionDto("t1", 40, 40, 120, 90, 0, "Cuadrada"), new MesaPosicionDto("t2", 150, 80, 120, 90, 0, "Cuadrada")], map),
            "Rechaza mesas superpuestas en el plano");

        Reject<InvalidOperationException>(() => ReglasMesas.ValidarDistribucion(1200, 760,
            [new MesaPosicionDto("t1", 1120, 40, 120, 90, 0, "Cuadrada")], map),
            "Rechaza mesa fuera de los límites del plano");

        Reject<InvalidOperationException>(() => ReglasMesas.ValidarDistribucion(1200, 760,
            [new MesaPosicionDto("t1", 40, 40, 120, 90, 45, "Cuadrada")], map),
            "Rechaza orientación distinta de 0/90/180/270");

        Reject<InvalidOperationException>(() => ReglasMesas.ValidarDistribucion(1200, 760,
            [new MesaPosicionDto("otra", 40, 40, 120, 90, 0, "Cuadrada")], map),
            "Rechaza mesa que no pertenece a la zona/sucursal");

        // 4. Distribución automática en cuadrícula
        var grid = ReglasMesas.CalcularCuadricula([("t1", "Cuadrada"), ("t2", "Redonda")], 2, 110, 90, 24, 30, 30, 1200, 760);
        Check(grid.Count == 2 && grid[0].X == 30 && grid[1].X == 164, "Calcula cuadrícula sin superposiciones");

        // 5. Políticas aprobadas (Decisión #2 y #3)
        Check(ReglasMesas.EvaluarAccionConsumoCancelacion(true, "Pendiente", false, true) == "ReversionFisica",
            "Permite reversión física autorizada antes de iniciar preparación");
        Check(ReglasMesas.EvaluarAccionConsumoCancelacion(true, "En proceso", false, true) == "Merma"
            && ReglasMesas.EvaluarAccionConsumoCancelacion(true, "Listo para entregar", false, true) == "Merma"
            && ReglasMesas.EvaluarAccionConsumoCancelacion(true, "Completado", false, true) == "Merma"
            && ReglasMesas.EvaluarAccionConsumoCancelacion(true, "Entregada", false, true) == "Merma",
            "Impide devolución automática de stock cuando cocina ya inició o terminó preparación (Merma)");
        Check(ReglasMesas.EvaluarAccionConsumoCancelacion(false, null, false, true) == "ReversionFisica"
            && ReglasMesas.EvaluarAccionConsumoCancelacion(false, null, true, true) == "Merma",
            "Artículos directos permiten reversión solo si no han sido entregados");
        Check(ReglasMesas.DebeMantenerMesaOcupadaAlCobrar(true) && ReglasMesas.DebeMantenerMesaOcupadaAlCobrar(false)
            && !ReglasMesas.DebeMantenerMesaOcupadaAlCobrar(false, false),
            "La mesa permanece ocupada hasta finalizar la atención; para llevar se libera al cobrar");

        var discount = new DescuentoMesaSnapshot("qa", new PosDescuentoVerificado("d", "D10", "Descuento", 10m, false, "u", "u", ""),
            new() { [1] = 2m }, new() { [1] = 1m });
        Check(PagosMesa.CantidadDescontable(discount, 1, 2m, 5m) == 1m && PagosMesa.CantidadDescontable(discount, 2, 0m, 3m) == 0m,
            "El descuento conserva el alcance inicial después de cobros y productos nuevos");
        Check(PagosMesa.Importe(0.01m, 0m, 0.5m) + PagosMesa.Importe(0.01m, 0.5m, 0.5m) == 0.01m
            && PagosMesa.Descuento(0m, 0.05m, 10m) + PagosMesa.Descuento(0.05m, 0.05m, 10m) == 0.01m,
            "El redondeo acumulado conserva los importes al dividir cantidades y descuentos");

        // 5b. Validación de modalidad de consumo antes de confirmar venta o comanda
        Check(ReglasMesas.ValidarModalidadVentaDirecta(null) == "ParaLlevar"
            && ReglasMesas.ValidarModalidadVentaDirecta("ParaLlevar") == "ParaLlevar"
            && ReglasMesas.ValidarModalidadVentaDirecta("Llevar") == "ParaLlevar",
            "Acepta modalidad Pedido para llevar en venta directa");
        Reject<InvalidOperationException>(() => ReglasMesas.ValidarModalidadVentaDirecta(""), "Rechaza venta directa con modalidad vacía");
        Reject<InvalidOperationException>(() => ReglasMesas.ValidarModalidadVentaDirecta("SinDefinir"), "Rechaza venta directa con modalidad sin definir");
        Reject<InvalidOperationException>(() => ReglasMesas.ValidarModalidadVentaDirecta("Mesa"), "Rechaza venta directa marcada como Mesa sin cuenta de mesa");
        Reject<InvalidOperationException>(() => ReglasMesas.ValidarModalidadVentaDirecta("OtroTipo"), "Rechaza modalidad de consumo desconocida");
        Reject<InvalidOperationException>(() => ReglasMesas.ValidarModalidadMesa(""), "Rechaza pedido en mesa sin mesa asignada");
        ReglasMesas.ValidarModalidadMesa("mesa-1");
        Console.WriteLine("OK: Mesas · Acepta pedido en mesa cuando tiene mesa asignada");

        // 6. Preservación de mayúsculas/minúsculas en ControlOperativoDbContext
        var field = typeof(ControlOperativoDbContext).GetField("PreserveStringCasing", BindingFlags.NonPublic | BindingFlags.Static);
        var preserved = field?.GetValue(null) as HashSet<string>;
        Check(preserved is not null
            && preserved.Contains("Forma")
            && preserved.Contains("VistaPosDefault")
            && preserved.Contains("PoliticaConsumo")
            && preserved.Contains("PoliticaLiberacion")
            && preserved.Contains("PoliticaCierreTurno")
            && preserved.Contains("PoliticaPrecioEnviado")
            && preserved.Contains("AccionConsumoCancelacion"),
            "ControlOperativoDbContext preserva casing exacto de todas las columnas con CHECK de Mesas");

        // 7. Atributos de autorización en controladores
        var adminAuth = typeof(MesasController).GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>().Single();
        Check(adminAuth.Roles?.Split(',').ToHashSet(StringComparer.Ordinal).SetEquals(["admin", "superadmin", "encargado"]) == true,
            "MesasController restringido a administración y encargado de sucursal");
        var posAuth = typeof(PosMesasController).GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>().Single();
        Check(posAuth.Roles?.Split(',').ToHashSet(StringComparer.Ordinal).SetEquals(["viewer", "superadmin"]) == true,
            "PosMesasController restringido a viewer y superadmin");
        var posHistAuth = typeof(PosMesasController).GetMethod(nameof(PosMesasController.Historial))!
            .GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>().Single();
        Check(posHistAuth.Roles?.Split(',').ToHashSet(StringComparer.Ordinal).SetEquals(["admin", "superadmin"]) == true,
            "PosMesasController.Historial restringido a admin y superadmin (cajero/viewer bloqueado)");
        var adminHistAuth = typeof(MesasController).GetMethod(nameof(MesasController.Historial))!
            .GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>();
        Check(!adminHistAuth.Any() && adminAuth.Roles!.Contains("admin") && adminAuth.Roles.Contains("superadmin"),
            "MesasController.Historial conserva acceso para admin y superadmin");

        Check(!ReglasMesas.PuedeConsultarHistorialPos("viewer")
            && ReglasMesas.PuedeConsultarHistorialPos("admin")
            && ReglasMesas.PuedeConsultarHistorialPos("superadmin"),
            "ReglasMesas distingue acceso de historial entre cajero, admin y superadmin");
        Check(!ReglasMesas.EsCuentaHistorica("Abierta", true, null)
            && !ReglasMesas.EsCuentaHistorica("Pagada", true, null)
            && ReglasMesas.EsCuentaHistorica("Pagada", false, DateTime.UtcNow)
            && ReglasMesas.EsCuentaHistorica("Cancelada", false, null),
            "ReglasMesas permite cuentas activas/por finalizar y clasifica pagadas finalizadas o canceladas como históricas");

        // 8. Formato de impresión de comanda y ticket con identificación de mesa
        var kitchenLines = TicketPrinterService.BuildComandaLines(new ImpresionTicketComanda(
            "cmd-1", 42, "Sucursal Norte", "cajero1", "Juan", "Sin picante", DateTime.UtcNow,
            [new ImpresionComandaItem("Tacos", 2m, "Bien dorados", [], "")],
            "M04", "Mesa 4", 2, 42, "TRASLADO: M01 → M04"));
        Check(kitchenLines.Any(l => l.Contains("MESA: M04")) && kitchenLines.Any(l => l.Contains("ENVIO #2")) && kitchenLines.Any(l => l.Contains("TRASLADO")),
            "Ticket de cocina imprime mesa, número de envío y aviso de traslado");

        var saleLines = TicketPrinterService.BuildVentaLines(new ImpresionTicketVenta(
            "v-1", 99, "Sucursal Norte", "cajero1", "Juan", "CF", "Ticket", "Efectivo", 50m, 50m, 0m, DateTime.UtcNow,
            [new ImpresionVentaItem("Tacos", 2m, 25m, 50m)], null, "M04", "Mesa 4"));
        Check(saleLines.Any(l => l.Contains("Mesa") && l.Contains("M04")), "Ticket de venta imprime identificación de mesa");

        // 9. DTO de cuenta y detalle conservan modificaciones e información de pago al reabrir una mesa
        var itemWithExcl = new CuentaMesaItemDto(
            1, "env-1", 1, "p-1", "Tacos", 1m, 30m, 30m, 30m, "Sin picante", null, null,
            ["ing-cebolla"], true, true, "Enviado", "Ninguna", "", null, "", ["Cebolla"]);
        Check(itemWithExcl.ExcluidosNombres?.SingleOrDefault() == "Cebolla",
            "CuentaMesaItemDto conserva nombres de modificaciones excluidas");
        var paidDetalle = new CuentaMesaDetalleDto(
            "c-1", 10, "s-1", "m-1", "M01", "Mesa 1", "Salón", "u-1", "cajero1", "cajero1",
            "Pagada", true, 3, "Nota mesa", "Ana", "CF", "v-1", 55, "cajero1",
            DateTime.UtcNow, DateTime.UtcNow, null, null, "", 0m, 30m, 30m, true,
            [itemWithExcl], [], [], [], "Efectivo", 50m, 20m, "Ticket");
        Check(paidDetalle.FormaPagoCobro == "Efectivo" && paidDetalle.MontoRecibidoCobro == 50m && paidDetalle.CambioCobro == 20m && paidDetalle.TipoComprobanteCobro == "Ticket",
            "CuentaMesaDetalleDto conserva resumen de pago registrado mientras la mesa sigue ocupada");

        return Task.CompletedTask;
    }

    public static async Task RunPostgresAsync(string connectionString)
    {
        var tag = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var branch1 = $"qa-mesas-s1-{tag}";
        var branch2 = $"qa-mesas-s2-{tag}";
        var turnoId = "dia";
        var todayGt = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));
        var adminUid = $"qa-admin-{tag}";
        var cajero1Uid = $"qa-caj1-{tag}";
        var cajero2Uid = $"qa-caj2-{tag}";
        var adminPass = "AdminMesasQa2026*";

        var prodCocinaId = $"qa-taco-{tag}";
        var ingCarneId = $"qa-carne-{tag}";
        var ingCebollaId = $"qa-cebolla-{tag}";
        var prodBebidaId = $"qa-agua-{tag}";
        var prodPagoId = $"qa-pago-{tag}";
        var prodCompId = $"qa-limon-{tag}";
        var recetaId = $"qa-rec-{tag}";
        var descuentoId = $"qa-desc-{tag}";

        DbContextOptions<ControlOperativoDbContext> BuildOpts()
            => new DbContextOptionsBuilder<ControlOperativoDbContext>().UseNpgsql(connectionString).Options;

        ControlOperativoDbContext NewDb() => new(BuildOpts());
        MesasRepository NewRepo(ControlOperativoDbContext ctx) => new(ctx, new PosRepository(ctx));

        try
        {
        await using (var setup = NewDb())
        {
            setup.Sucursales.AddRange(
                Sucursal.Crear(branch1, $"Sucursal Mesas QA 1 {tag}", "QA Corp", "Zona 1", null, true, 0, 0, "turnos", "{}"),
                Sucursal.Crear(branch2, $"Sucursal Mesas QA 2 {tag}", "QA Corp", "Zona 2", null, true, 0, 0, "turnos", "{}"));
            await setup.SaveChangesAsync();

            var hash = PasswordHashService.Hash(adminPass);
            setup.Usuarios.AddRange(
                new UsuarioCuenta { Uid = adminUid, Username = $"adm_m_{tag}", Email = $"adm_{tag}@qa.local", EmailLower = $"adm_{tag}@qa.local", Role = "admin", SucursalId = branch1, PasswordHash = hash, TokenVersion = 1, CreatedAt = DateTime.UtcNow },
                new UsuarioCuenta { Uid = cajero1Uid, Username = $"caj1_{tag}", Email = $"c1_{tag}@qa.local", EmailLower = $"c1_{tag}@qa.local", Role = "viewer", SucursalId = branch1, PasswordHash = hash, TokenVersion = 1, CreatedAt = DateTime.UtcNow },
                new UsuarioCuenta { Uid = cajero2Uid, Username = $"caj2_{tag}", Email = $"c2_{tag}@qa.local", EmailLower = $"c2_{tag}@qa.local", Role = "viewer", SucursalId = branch1, PasswordHash = hash, TokenVersion = 1, CreatedAt = DateTime.UtcNow });

            if (!await setup.TurnosCaja.AnyAsync(t => t.Id == turnoId))
                setup.TurnosCaja.Add(new TurnoCaja { Id = turnoId, Nombre = "Día", Orden = 1, Activo = true });

            setup.Productos.AddRange(
                new Producto { Id = ingCarneId, Codigo = $"CRN-{tag}", CodigoBarras = "", Nombre = $"CARNE QA {tag}", Unidad = "porcion", Categoria = "Insumos", Activo = true, Vendible = false, Tipo = "Insumo", PrecioVenta = 0, CostoUnitario = 4m, UpdatedAt = DateTime.UtcNow },
                new Producto { Id = ingCebollaId, Codigo = $"CBL-{tag}", CodigoBarras = "", Nombre = $"CEBOLLA QA {tag}", Unidad = "porcion", Categoria = "Insumos", Activo = true, Vendible = false, Tipo = "Insumo", PrecioVenta = 0, CostoUnitario = 1m, UpdatedAt = DateTime.UtcNow },
                new Producto { Id = prodCompId, Codigo = $"LMN-{tag}", CodigoBarras = "", Nombre = $"LIMON QA {tag}", Unidad = "unidad", Categoria = "Extras", Activo = true, Vendible = true, Tipo = "NoTransformado", PrecioVenta = 0, CostoUnitario = 0.5m, RequiereCocina = false, UpdatedAt = DateTime.UtcNow },
                new Producto { Id = prodCocinaId, Codigo = $"TCO-{tag}", CodigoBarras = "", Nombre = $"TACOS QA {tag}", Unidad = "plato", Categoria = "Cocina", Activo = true, Vendible = true, Tipo = "Transformado", PrecioVenta = 30m, CostoUnitario = 5m, RequiereCocina = true, TiempoEstimadoMinutos = 10, UpdatedAt = DateTime.UtcNow },
                new Producto { Id = prodBebidaId, Codigo = $"BBD-{tag}", CodigoBarras = "", Nombre = $"BEBIDA QA {tag}", Unidad = "unidad", Categoria = "Bebidas", Activo = true, Vendible = true, Tipo = "NoTransformado", PrecioVenta = 12m, CostoUnitario = 4m, RequiereCocina = false, UpdatedAt = DateTime.UtcNow },
                new Producto { Id = prodPagoId, Codigo = $"PAG-{tag}", CodigoBarras = "", Nombre = $"PRODUCTO PAGO QA {tag}", Unidad = "unidad", Categoria = "Bebidas", Activo = true, Vendible = true, Tipo = "NoTransformado", PrecioVenta = 12m, CostoUnitario = 4m, RequiereCocina = false, UpdatedAt = DateTime.UtcNow });
            await setup.SaveChangesAsync();

            setup.Recetas.Add(new Receta { Id = recetaId, ProductoId = prodCocinaId, Codigo = $"REC-{tag}", Nombre = $"REC TACOS {tag}", Rendimiento = 1m, ModoConsumo = "venta", Activa = true, Version = 1, Preparacion = "Asar y servir", UpdatedAt = DateTime.UtcNow });
            await setup.SaveChangesAsync();

            setup.RecetaIngredientes.AddRange(
                new RecetaIngrediente { RecetaId = recetaId, ProductoId = ingCarneId, Cantidad = 2m, EsOpcional = false },
                new RecetaIngrediente { RecetaId = recetaId, ProductoId = ingCebollaId, Cantidad = 1m, EsOpcional = true });
            setup.ProductoComplementos.Add(new ProductoComplemento { ProductoId = prodCocinaId, ComplementoId = prodCompId });

            setup.ExistenciasInventario.AddRange(
                new InventarioExistencia { SucursalId = branch1, ProductoId = ingCarneId, Cantidad = 20m, UpdatedAt = DateTime.UtcNow },
                new InventarioExistencia { SucursalId = branch1, ProductoId = ingCebollaId, Cantidad = 20m, UpdatedAt = DateTime.UtcNow },
                new InventarioExistencia { SucursalId = branch1, ProductoId = prodBebidaId, Cantidad = 10m, UpdatedAt = DateTime.UtcNow },
                new InventarioExistencia { SucursalId = branch1, ProductoId = prodPagoId, Cantidad = 100m, UpdatedAt = DateTime.UtcNow },
                new InventarioExistencia { SucursalId = branch1, ProductoId = prodCompId, Cantidad = 10m, UpdatedAt = DateTime.UtcNow });

            await setup.SaveChangesAsync();

            var caja = new CajaRepository(setup);
            var cashbox1=$"qa-mesas-caja1-{tag}";var cashbox2=$"qa-mesas-caja2-{tag}";
            setup.CajasFisicas.AddRange(
                new CajaFisica{Id=cashbox1,SucursalId=branch1,Nombre=$"Caja Mesas 1 {tag}",Terminal=$"MESA1-{tag}",Activa=true,CreatedAt=DateTime.UtcNow,UpdatedAt=DateTime.UtcNow},
                new CajaFisica{Id=cashbox2,SucursalId=branch1,Nombre=$"Caja Mesas 2 {tag}",Terminal=$"MESA2-{tag}",Activa=true,CreatedAt=DateTime.UtcNow,UpdatedAt=DateTime.UtcNow});
            await setup.SaveChangesAsync();
            await caja.AbrirAsync(CajaArqueoFixture.Apertura(todayGt,branch1,turnoId,cashbox1,100m), cajero1Uid, $"caj1_{tag}", "viewer", "127.0.0.1", default);
            await caja.AbrirAsync(CajaArqueoFixture.Apertura(todayGt,branch1,turnoId,cashbox2,100m), cajero2Uid, $"caj2_{tag}", "viewer", "127.0.0.1", default);
        }
            // ── 5.5.1 Configuración, zonas y creación en lote atómica + idempotencia ──
            string zone1Id, zone2Id;
            IReadOnlyList<MesaResumen> created20;
            MesaResumen branch2Table;

            await using (var db = NewDb())
            {
                var repo = NewRepo(db);
                var z1 = await repo.CrearZonaAsync(branch1, new GuardarZonaMesaSolicitud("Salón", 1, true), adminUid, $"adm_m_{tag}", "admin", "127.0.0.1", default);
                zone1Id = z1.Id;
                var z2 = await repo.CrearZonaAsync(branch2, new GuardarZonaMesaSolicitud("Terraza B2", 1, true), adminUid, $"adm_m_{tag}", "admin", "127.0.0.1", default);
                zone2Id = z2.Id;
                branch2Table = await repo.CrearMesaAsync(branch2, new CrearMesaSolicitud(zone2Id, "M01", "Mesa B2 1", 4, "Cuadrada", 1), adminUid, $"adm_m_{tag}", "admin", "127.0.0.1", default);

                await repo.GuardarConfiguracionAsync(branch1, new GuardarMesaConfiguracionSolicitud(true, "Plano", zone1Id), adminUid, $"adm_m_{tag}", "admin", "127.0.0.1", default);

                var batchOp = $"batch-20-{tag}";
                var batchRes = await repo.CrearMesasLoteAsync(branch1, new CrearMesasLoteSolicitud(zone1Id, "M", 1, 20, 2, 4, "Cuadrada", "Mesa", batchOp), adminUid, $"adm_m_{tag}", "admin", "127.0.0.1", default);
                Check(batchRes.Creadas.Count == 20 && !batchRes.Repetida && batchRes.Creadas[0].Codigo == "M01" && batchRes.Creadas[19].Codigo == "M20",
                    "5.5.1 · Lote atómico crea 20 mesas M01..M20");
                created20 = batchRes.Creadas;

                var batchReplay = await repo.CrearMesasLoteAsync(branch1, new CrearMesasLoteSolicitud(zone1Id, "M", 1, 20, 2, 4, "Cuadrada", "Mesa", batchOp), adminUid, $"adm_m_{tag}", "admin", "127.0.0.1", default);
                Check(batchReplay.Repetida && batchReplay.Creadas.Count == 20, "5.5.1 · Reintento idempotente de lote retorna mismas 20 mesas sin duplicar");

                await RejectAsync<InvalidOperationException>(() =>
                    repo.CrearMesasLoteAsync(branch1, new CrearMesasLoteSolicitud(zone1Id, "M", 15, 10, 2, 4, "Cuadrada", "Mesa", $"batch-dup-{tag}"), adminUid, $"adm_m_{tag}", "admin", "127.0.0.1", default),
                    "5.5.1 · Lote con código duplicado se rechaza completo (atomicidad)");

                var totalCount = await db.Mesas.CountAsync(m => m.SucursalId == branch1);
                Check(totalCount == 20, "5.5.1 · Fallo de lote duplicado dejó exactamente 20 mesas (0 parciales)");
            }

            var mesa1 = created20.First(m => m.Codigo == "M01");
            var mesa2 = created20.First(m => m.Codigo == "M02");
            var mesa3 = created20.First(m => m.Codigo == "M03");
            var mesa20 = created20.First(m => m.Codigo == "M20");

            // ── 5.5.2 Plano: superposición rechazada y edición concurrente con versión ──
            await using (var db = NewDb())
            {
                var repo = NewRepo(db);
                await RejectAsync<InvalidOperationException>(() => repo.PublicarDistribucionAsync(branch1,
                    new GuardarDistribucionSolicitud(zone1Id, 1200, 760, 0, [
                        new MesaPosicionDto(mesa1.Id, 40, 40, 120, 90, 0, "Cuadrada"),
                        new MesaPosicionDto(mesa2.Id, 100, 60, 120, 90, 0, "Cuadrada")
                    ]), adminUid, $"adm_m_{tag}", "admin", "127.0.0.1", default),
                    "5.5.2 · Backend rechaza publicación de plano con mesas superpuestas");
            }

            var pubTasks = Enumerable.Range(0, 2).Select(idx => Task.Run(async () =>
            {
                await using var c = NewDb();
                var r = NewRepo(c);
                try
                {
                    await r.PublicarDistribucionAsync(branch1,
                        new GuardarDistribucionSolicitud(zone1Id, 1200, 760, 0, [
                            new MesaPosicionDto(mesa1.Id, 40 + idx * 10, 40, 120, 90, 0, "Cuadrada"),
                            new MesaPosicionDto(mesa2.Id, 240, 40, 120, 90, 0, "Redonda")
                        ]), adminUid, $"adm_m_{tag}", "admin", "127.0.0.1", default);
                    return "ok";
                }
                catch (Exception ex) { return ex.GetType().Name; }
            })).ToArray();
            var pubResults = await Task.WhenAll(pubTasks);
            Check(pubResults.Count(x => x == "ok") == 1 && pubResults.Count(x => x != "ok") == 1,
                "5.5.2 · Dos editores simultáneos del plano: exactamente uno publica y el otro detecta conflicto");

            // ── 5.5.4 Desactivar mesa libre conserva historial y código único ──
            await using (var db = NewDb())
            {
                var repo = NewRepo(db);
                var deactivated = await repo.CambiarEstadoMesasAsync(branch1, new DesactivarMesasSolicitud([mesa20.Id], false), adminUid, $"adm_m_{tag}", "admin", "127.0.0.1", default);
                Check(deactivated == 1, "5.5.4 · Desactivar mesa libre M20 reduce activas a 19");
                await RejectAsync<InvalidOperationException>(() =>
                    repo.CrearMesaAsync(branch1, new CrearMesaSolicitud(zone1Id, "M20", "Otra 20", 4), adminUid, $"adm_m_{tag}", "admin", "127.0.0.1", default),
                    "5.5.4 · Código de mesa inactiva sigue reservado (obliga a reactivar)");
                await repo.CambiarEstadoMesasAsync(branch1, new DesactivarMesasSolicitud([mesa20.Id], true), adminUid, $"adm_m_{tag}", "admin", "127.0.0.1", default);
            }

            // ── 13.1 & 13.2 Apertura simultánea de la misma mesa por 2 sesiones concurrentes ──
            var openTasks = new[] { cajero1Uid, cajero2Uid }.Select((u, idx) => Task.Run(async () =>
            {
                await using var c = NewDb();
                var r = NewRepo(c);
                try
                {
                    var acc = await r.AbrirCuentaAsync(branch1, new AbrirCuentaMesaSolicitud(mesa2.Id, "", "", "CF", $"open-race-{idx}-{tag}"), u, $"caj{idx + 1}_{tag}", "viewer", "127.0.0.1", default);
                    return (Ok: true, Account: (CuentaMesaDetalleDto?)acc);
                }
                catch { return (Ok: false, Account: (CuentaMesaDetalleDto?)null); }
            })).ToArray();
            var openResults = await Task.WhenAll(openTasks);
            Check(openResults.Count(x => x.Ok) == 1 && openResults.Count(x => !x.Ok) == 1,
                "13.2 · Dos aperturas simultáneas en M02: exactamente una abre cuenta y la otra falla por restricción de BD");
            var cuentaM2 = openResults.First(x => x.Ok).Account!;

            // ── 5.5.3 Mesa ocupada bloquea desactivación y renombrado; mover en plano NO traslada cuenta ──
            CuentaMesaDetalleDto cuentaM1;
            await using (var db = NewDb())
            {
                var repo = NewRepo(db);
                cuentaM1 = await repo.AbrirCuentaAsync(branch1, new AbrirCuentaMesaSolicitud(mesa1.Id, "Mesa VIP", "Ana", "CF", $"open-m1-{tag}"), cajero1Uid, $"caj1_{tag}", "viewer", "127.0.0.1", default);

                await RejectAsync<InvalidOperationException>(() =>
                    repo.CambiarEstadoMesasAsync(branch1, new DesactivarMesasSolicitud([mesa1.Id], false), adminUid, $"adm_m_{tag}", "admin", "127.0.0.1", default),
                    "5.5.3 · Bloquea desactivar mesa ocupada");

                await RejectAsync<InvalidOperationException>(() =>
                    repo.ActualizarMesaAsync(branch1, mesa1.Id, new ActualizarMesaSolicitud(zone1Id, "M99", "Renombrada", 4, "Cuadrada", 1), adminUid, $"adm_m_{tag}", "admin", "127.0.0.1", default),
                    "5.5.3 · Bloquea cambiar código/nombre de mesa ocupada");

                await repo.PublicarDistribucionAsync(branch1,
                    new GuardarDistribucionSolicitud(zone1Id, 1200, 760, 1, [
                        new MesaPosicionDto(mesa1.Id, 500, 300, 120, 90, 0, "Cuadrada"),
                        new MesaPosicionDto(mesa2.Id, 240, 40, 120, 90, 0, "Redonda")
                    ]), adminUid, $"adm_m_{tag}", "admin", "127.0.0.1", default);

                var afterMove = (await repo.ObtenerCuentaDetalleAsync(branch1, cuentaM1.Id, default))!;
                Check(afterMove.MesaId == mesa1.Id && afterMove.MesaCodigo == "M01",
                    "5.5.3 · Mover el dibujo en el plano NO traslada ni altera la cuenta activa");
            }

            // ── 13.3 Pedidos sucesivos, exclusión de ingrediente, complemento, idempotencia de envío ──
            string comanda1Id, comanda2Id;
            long itemCocina1Id, itemCocina2Id;
            await using (var db = NewDb())
            {
                var repo = NewRepo(db);
                // Verificar que un ingrediente obligatorio (Carne) NO se puede excluir en pendientes
                await RejectAsync<InvalidOperationException>(() =>
                    repo.GuardarPendientesAsync(branch1, cuentaM1.Id, new GuardarPendientesCuentaSolicitud(
                        cuentaM1.Version, "", "", "CF", [
                            new CuentaMesaItemBorradorSolicitud(prodCocinaId, 1m, 30m, false, "", prodCompId, [ingCarneId])
                        ]), cajero1Uid, $"caj1_{tag}", "viewer", "127.0.0.1", default),
                    "13.3 · Mesas rechaza excluir ingrediente obligatorio (carne) al guardar pendientes");

                // Envío #1: 2x Tacos (SIN cebolla, con complemento limón) + 1x Bebida directa
                cuentaM1 = await repo.GuardarPendientesAsync(branch1, cuentaM1.Id, new GuardarPendientesCuentaSolicitud(
                    cuentaM1.Version, "Sin picante", "Ana", "CF", [
                        new CuentaMesaItemBorradorSolicitud(prodCocinaId, 2m, 30m, false, "Bien dorados", prodCompId, [ingCebollaId]),
                        new CuentaMesaItemBorradorSolicitud(prodBebidaId, 1m, 12m)
                    ]), cajero1Uid, $"caj1_{tag}", "viewer", "127.0.0.1", default);

                // Recuperar cuenta (simula recarga de pantalla)
                var reloaded = (await repo.ObtenerCuentaDetalleAsync(branch1, cuentaM1.Id, default))!;
                Check(reloaded.Items.Count == 2 && reloaded.Items.All(i => i.Estado == "Pendiente"), "13.3 · Cuenta persistente recupera pendientes tras recarga");

                var send1Op = $"send1-{tag}";
                var send1 = await repo.EnviarPedidoAsync(branch1, cuentaM1.Id, new EnviarPedidoMesaSolicitud(reloaded.Version, "Primera ronda", "", false, send1Op, "Impresion"), cajero1Uid, $"caj1_{tag}", "viewer", "127.0.0.1", default);
                Check(!send1.Repetida && send1.Envio.NumeroEnvio == 1 && !string.IsNullOrEmpty(send1.ComandaId), "13.3 · Envío #1 genera comanda y descuenta stock");
                comanda1Id = send1.ComandaId!;
                var salida = await db.Database.SqlQuery<string>($"SELECT salida_orden AS \"Value\" FROM comandas WHERE id={comanda1Id}").SingleAsync();
                var directosEnComanda = await db.Database.SqlQuery<int>($"SELECT COUNT(*)::int AS \"Value\" FROM comanda_items WHERE comanda_id={comanda1Id} AND producto_id={prodBebidaId}").SingleAsync();
                Check(salida == "Pantalla" && directosEnComanda == 0, "La configuración predeterminada prevalece sobre el canal del cliente y excluye la entrega directa");
                cuentaM1 = send1.Cuenta;
                itemCocina1Id = cuentaM1.Items.First(i => i.ProductoId == prodCocinaId).Id;

                // Verificar stock exacto: Carne 20 - (2*2)=16, Cebolla=20 (EXCLUIDA!), Limón 10 - 2 = 8, Bebida 10 - 1 = 9
                var stockCarne = (await db.ExistenciasInventario.AsNoTracking().SingleAsync(x => x.SucursalId == branch1 && x.ProductoId == ingCarneId)).Cantidad;
                var stockCebolla = (await db.ExistenciasInventario.AsNoTracking().SingleAsync(x => x.SucursalId == branch1 && x.ProductoId == ingCebollaId)).Cantidad;
                var stockLimon = (await db.ExistenciasInventario.AsNoTracking().SingleAsync(x => x.SucursalId == branch1 && x.ProductoId == prodCompId)).Cantidad;
                var stockBebida = (await db.ExistenciasInventario.AsNoTracking().SingleAsync(x => x.SucursalId == branch1 && x.ProductoId == prodBebidaId)).Cantidad;
                Check(stockCarne == 16m && stockCebolla == 20m && stockLimon == 8m && stockBebida == 9m,
                    "13.3 · Descuento exacto al enviar respetando exclusión de cebolla y complemento limón");

                // Reintento idéntico de Envío #1 -> sin duplicar comanda ni stock
                var send1Replay = await repo.EnviarPedidoAsync(branch1, cuentaM1.Id, new EnviarPedidoMesaSolicitud(reloaded.Version, "Primera ronda", "", false, send1Op, "Impresion"), cajero1Uid, $"caj1_{tag}", "viewer", "127.0.0.1", default);
                Check(send1Replay.Repetida && send1Replay.ComandaId == comanda1Id, "13.3 · Doble envío con mismo OperacionId es idempotente");

                // Envío #2: 1x Tacos adicionales (con complemento requerido)
                cuentaM1 = await repo.GuardarPendientesAsync(branch1, cuentaM1.Id, new GuardarPendientesCuentaSolicitud(
                    cuentaM1.Version, "Sin picante", "Ana", "CF", [
                        new CuentaMesaItemBorradorSolicitud(prodCocinaId, 1m, 30m, false, "", prodCompId)
                    ]), cajero1Uid, $"caj1_{tag}", "viewer", "127.0.0.1", default);

                // Reutilizar send1Op con contenido nuevo -> rechazado
                await RejectAsync<MesasIdempotenciaException>(() =>
                    repo.EnviarPedidoAsync(branch1, cuentaM1.Id, new EnviarPedidoMesaSolicitud(cuentaM1.Version, "Segunda ronda", "", false, send1Op), cajero1Uid, $"caj1_{tag}", "viewer", "127.0.0.1", default),
                    "13.3 · Rechaza reutilizar mismo OperacionId con contenido distinto");

                var send2 = await repo.EnviarPedidoAsync(branch1, cuentaM1.Id, new EnviarPedidoMesaSolicitud(cuentaM1.Version, "Segunda ronda", "", false, $"send2-{tag}"), cajero1Uid, $"caj1_{tag}", "viewer", "127.0.0.1", default);
                comanda2Id = send2.ComandaId!;
                cuentaM1 = send2.Cuenta;
                itemCocina2Id = cuentaM1.Items.Where(i => i.ProductoId == prodCocinaId).OrderBy(i => i.Id).Last().Id;
                var cmd2ItemsCount = await db.Database.SqlQuery<int>($"SELECT COUNT(*)::int AS \"Value\" FROM comanda_items WHERE comanda_id = {comanda2Id}").FirstAsync();
                Check(send2.Envio.NumeroEnvio == 2 && comanda2Id != comanda1Id && cmd2ItemsCount == 1,
                    "13.3 · Envío #2 crea comanda separada sin repetir artículos del Envío #1");
            }

            // ── 13.4 Cambio de stock durante envío -> rollback atómico ──
            await using (var db = NewDb())
            {
                var repo = NewRepo(db);
                cuentaM1 = await repo.GuardarPendientesAsync(branch1, cuentaM1.Id, new GuardarPendientesCuentaSolicitud(
                    cuentaM1.Version, "Sin picante", "Ana", "CF", [
                        new CuentaMesaItemBorradorSolicitud(prodBebidaId, 50m, 12m) // solo quedan 9!
                    ]), cajero1Uid, $"caj1_{tag}", "viewer", "127.0.0.1", default);

                var stockBeforeFail = (await db.ExistenciasInventario.AsNoTracking().SingleAsync(x => x.SucursalId == branch1 && x.ProductoId == prodBebidaId)).Cantidad;
                await RejectAsync<MesasConfirmacionRequeridaException>(() =>
                    repo.EnviarPedidoAsync(branch1, cuentaM1.Id, new EnviarPedidoMesaSolicitud(cuentaM1.Version, "", "", false, $"send-short-{tag}"), cajero1Uid, $"caj1_{tag}", "viewer", "127.0.0.1", default),
                    "13.4 · Envío con stock insuficiente sin motivo se rechaza atómicamente");

                var stockAfterFail = (await db.ExistenciasInventario.AsNoTracking().SingleAsync(x => x.SucursalId == branch1 && x.ProductoId == prodBebidaId)).Cantidad;
                Check(stockAfterFail == stockBeforeFail, "13.4 · Rollback atómico preserva stock exacto tras rechazo");

                // Limpiar pendiente de 50 bebidas
                cuentaM1 = await repo.GuardarPendientesAsync(branch1, cuentaM1.Id, new GuardarPendientesCuentaSolicitud(
                    cuentaM1.Version, "Sin picante", "Ana", "CF", []), cajero1Uid, $"caj1_{tag}", "viewer", "127.0.0.1", default);
            }

            // ── 13.5 Cambio de mesa + aislamiento por sucursal + aviso a cocina ──
            await using (var db = NewDb())
            {
                var repo = NewRepo(db);
                await RejectAsync<InvalidOperationException>(() =>
                    repo.CambiarMesaAsync(branch1, cuentaM1.Id, new CambiarMesaCuentaSolicitud(mesa2.Id, cuentaM1.Version, "A ocupada", $"mv-occ-{tag}"), cajero1Uid, $"caj1_{tag}", "viewer", "127.0.0.1", default),
                    "13.5 · Rechaza traslado a mesa ocupada");

                await RejectAsync<InvalidOperationException>(() =>
                    repo.CambiarMesaAsync(branch1, cuentaM1.Id, new CambiarMesaCuentaSolicitud(branch2Table.Id, cuentaM1.Version, "Otra sucursal", $"mv-b2-{tag}"), cajero1Uid, $"caj1_{tag}", "viewer", "127.0.0.1", default),
                    "13.5 · Rechaza traslado a mesa de otra sucursal (aislamiento)");

                cuentaM1 = await repo.CambiarMesaAsync(branch1, cuentaM1.Id, new CambiarMesaCuentaSolicitud(mesa3.Id, cuentaM1.Version, "Cliente cambió de lugar", $"mv-m3-{tag}"), cajero1Uid, $"caj1_{tag}", "viewer", "127.0.0.1", default);
                var avisoCocina = await db.Database.SqlQuery<string>($"SELECT aviso_mesa AS \"Value\" FROM comandas WHERE id = {comanda1Id}").FirstAsync();
                Check(cuentaM1.MesaId == mesa3.Id && cuentaM1.MesaCodigo == "M03" && avisoCocina.Contains("M01") && avisoCocina.Contains("M03"),
                    "13.5 · Traslado a mesa libre M03 actualiza cuenta y notifica a comandas activas en cocina");
            }

            // ── 13.6 Política de cancelación: pre-preparación revierte; en proceso = merma ──
            await using (var db = NewDb())
            {
                var repo = NewRepo(db);
                var adminAuth = new PosAutorizacionSolicitud($"adm_m_{tag}", adminPass, "Cliente canceló antes de cocinar");

                // Item 1 (comanda1 sigue Pendiente): pide reversión física -> restaura 4 carne + 2 limón
                var carneBefore1 = (await db.ExistenciasInventario.AsNoTracking().SingleAsync(x => x.SucursalId == branch1 && x.ProductoId == ingCarneId)).Cantidad;
                cuentaM1 = await repo.CancelarItemEnviadoAsync(branch1, cuentaM1.Id, new CancelarItemMesaSolicitud(itemCocina1Id, cuentaM1.Version, true, "Cliente cambió opinión", adminAuth, $"canc1-{tag}"), cajero1Uid, $"caj1_{tag}", "viewer", "127.0.0.1", default);
                var carneAfter1 = (await db.ExistenciasInventario.AsNoTracking().SingleAsync(x => x.SucursalId == branch1 && x.ProductoId == ingCarneId)).Cantidad;
                var item1State = cuentaM1.Items.First(i => i.Id == itemCocina1Id);
                Check(item1State.Estado == "Cancelado" && item1State.AccionConsumoCancelacion == "ReversionFisica" && carneAfter1 == carneBefore1 + 4m,
                    "13.6 · Cancelación pre-preparación autorizada revierte stock exacto");
                var cancellationAudit = await db.CuentaMesaItems.AsNoTracking().SingleAsync(x => x.Id == itemCocina1Id);
                var cancellationEvent = await db.CuentasMesaEventos.AsNoTracking().SingleAsync(x => x.OperacionId == $"canc1-{tag}");
                Check(cancellationAudit.CanceladoPorUid == cajero1Uid && cancellationAudit.AutorizadoPorUid == adminUid
                    && cancellationAudit.CanceladoMotivo == "Cliente cambió opinión" && cancellationAudit.CanceladoAt is not null
                    && cancellationEvent.ActorUid == cajero1Uid && cancellationEvent.AutorizadoPorUid == adminUid
                    && cancellationEvent.Motivo == "Cliente cambió opinión" && cancellationEvent.CreatedAt != default,
                    "13.6 · La auditoría separa cajero solicitante y administrador autorizador sin alterar la autoría original");

                // Avanzar comanda2 a 'En proceso' en cocina
                await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE comandas SET estado = 'En proceso' WHERE id = {comanda2Id}");

                // Decisión #5: editar precio de artículo enviado requiere admin
                await RejectAsync<UnauthorizedAccessException>(() =>
                    repo.EditarPrecioItemEnviadoAsync(branch1, cuentaM1.Id, new EditarPrecioItemEnviadoSolicitud(itemCocina2Id, 25m, cuentaM1.Version, "Descuento", null, $"prc-noauth-{tag}"), cajero1Uid, $"caj1_{tag}", "viewer", "127.0.0.1", default),
                    "13.7 · Editar precio de artículo enviado sin autorización admin es rechazado");

                cuentaM1 = await repo.EditarPrecioItemEnviadoAsync(branch1, cuentaM1.Id, new EditarPrecioItemEnviadoSolicitud(itemCocina2Id, 28m, cuentaM1.Version, "Cortesía autorizada", adminAuth, $"prc-ok-{tag}"), cajero1Uid, $"caj1_{tag}", "viewer", "127.0.0.1", default);
                Check(cuentaM1.Items.First(i => i.Id == itemCocina2Id).PrecioUnitario == 28m, "13.7 · Cambio de precio con autorización admin se aplica y audita");

                // Cancelar ítem ya en preparación: aunque pida reversión, servidor fuerza Merma con 0 devolución de stock
                var carneBefore2 = (await db.ExistenciasInventario.AsNoTracking().SingleAsync(x => x.SucursalId == branch1 && x.ProductoId == ingCarneId)).Cantidad;
                cuentaM1 = await repo.CancelarItemEnviadoAsync(branch1, cuentaM1.Id, new CancelarItemMesaSolicitud(itemCocina2Id, cuentaM1.Version, true, "Plato quemado", adminAuth, $"canc2-{tag}"), cajero1Uid, $"caj1_{tag}", "viewer", "127.0.0.1", default);
                var carneAfter2 = (await db.ExistenciasInventario.AsNoTracking().SingleAsync(x => x.SucursalId == branch1 && x.ProductoId == ingCarneId)).Cantidad;
                var item2State = cuentaM1.Items.First(i => i.Id == itemCocina2Id);
                Check(item2State.AccionConsumoCancelacion == "Merma" && carneAfter2 == carneBefore2,
                    "13.6 · Cancelar comida ya en preparación NO devuelve inventario automáticamente (Merma auditada)");
            }

            // ── 13.8 Cobro sin doble consumo, doble cobro concurrente y Decisión #3 liberación ──
            // Cuenta M1 (ahora en M03) tiene 1x Bebida (Q 12.00) enviada con entrega directa PENDIENTE.
            int movesBeforeCharge, comandasBeforeCharge;
            decimal bebidaBeforeCharge;
            await using (var snap = NewDb())
            {
                movesBeforeCharge = await snap.MovimientosInventario.CountAsync(m => m.SucursalId == branch1);
                comandasBeforeCharge = await snap.Database.SqlQuery<int>($"SELECT COUNT(*)::int AS \"Value\" FROM comandas WHERE sucursal_id = {branch1}").FirstAsync();
                bebidaBeforeCharge = (await snap.ExistenciasInventario.AsNoTracking().SingleAsync(x => x.SucursalId == branch1 && x.ProductoId == prodBebidaId)).Cantidad;
            }

            var chargeTasks = Enumerable.Range(0, 2).Select(idx => Task.Run(async () =>
            {
                await using var c = NewDb();
                var r = NewRepo(c);
                try
                {
                    var res = await r.CobrarCuentaAsync(branch1, cuentaM1.Id,
                        new CobrarCuentaMesaSolicitud(cuentaM1.Version, "Efectivo", "", 20m, "Ana", "CF", "", "", $"pay-{idx}-{tag}"),
                        cajero1Uid, $"caj1_{tag}", "viewer", "127.0.0.1", default);
                    return (Ok: true, Res: (CobrarCuentaMesaResultado?)res);
                }
                catch { return (Ok: false, Res: (CobrarCuentaMesaResultado?)null); }
            })).ToArray();
            var chargeResults = await Task.WhenAll(chargeTasks);
            Check(chargeResults.Count(x => x.Ok) == 1 && chargeResults.Count(x => !x.Ok) == 1,
                "13.8 · Dos cobros concurrentes sobre la misma cuenta generan exactamente 1 venta");

            var chargeOk = chargeResults.First(x => x.Ok).Res!;
            Check(chargeOk.Venta.Total == 12m && chargeOk.Venta.Cambio == 8m && !chargeOk.MesaLiberada && chargeOk.Cuenta.Estado == "Pagada" && chargeOk.Cuenta.MesaOcupada,
                "13.8 · Decisión #3: cobro antes de entregar bebida mantiene mesa ocupada en estado Pagada");

            await using (var verify = NewDb())
            {
                var movesAfterCharge = await verify.MovimientosInventario.CountAsync(m => m.SucursalId == branch1);
                var comandasAfterCharge = await verify.Database.SqlQuery<int>($"SELECT COUNT(*)::int AS \"Value\" FROM comandas WHERE sucursal_id = {branch1}").FirstAsync();
                var bebidaAfterCharge = (await verify.ExistenciasInventario.AsNoTracking().SingleAsync(x => x.SucursalId == branch1 && x.ProductoId == prodBebidaId)).Cantidad;
                Check(movesAfterCharge == movesBeforeCharge && bebidaAfterCharge == bebidaBeforeCharge && comandasAfterCharge == comandasBeforeCharge,
                    "13.8 · Cobrar NO vuelve a descontar inventario ni crea comandas duplicadas");

                // Finalizar atención libera M03
                var repo = NewRepo(verify);
                var fin = await repo.FinalizarAtencionAsync(branch1, cuentaM1.Id, new FinalizarAtencionMesaSolicitud(chargeOk.Cuenta.Version, true, $"fin-{tag}"), cajero1Uid, $"caj1_{tag}", "viewer", "127.0.0.1", default);
                Check(!fin.MesaOcupada && fin.FinalizadaAt is not null, "13.8 · Finalizar atención libera la mesa pagada");

                // Impresión de comanda de mesa (venta_id NULL) sin duplicar envíos
                var cocinaRepo = new CocinaConfiguracionRepository(verify);
                var printCmd = await cocinaRepo.ObtenerComandaParaImpresionAsync(comanda1Id, porVentaId: false, branch1, default);
                Check(printCmd is not null && printCmd.MesaCodigo == "M03", "13.8 · Reimpresión lee comanda de mesa con venta_id NULL sin duplicar nada");
            }

            // ── 13.9 Cierre de turno bloqueado con cuenta activa y liberado tras transferencia ──
            await using (var db = NewDb())
            {
                var repo = NewRepo(db);
                var caja = new CajaRepository(db);
                var ownerUid = cuentaM2.ResponsableUid;
                var otherUid = ownerUid == cajero1Uid ? cajero2Uid : cajero1Uid;
                var ownerOpening = await db.AperturasCaja.AsNoTracking().FirstAsync(a => a.UsuarioUid == ownerUid && a.Estado == "Abierto");

                await RejectAsync<InvalidOperationException>(() =>
                    caja.CerrarAsync(new CerrarCajaSolicitud(ownerOpening.Id, 100m, 0m, true, true, ownerUid == cajero1Uid ? 112m : 100m, CajaArqueoFixture.Contar(ownerUid == cajero1Uid ? 112m : 100m)), ownerUid, ownerUid, "", "viewer", "127.0.0.1", default),
                    "13.9 · Decisión #4: Cierre de turno bloqueado mientras el cajero tiene cuentas activas");

                var adminAuth = new PosAutorizacionSolicitud($"adm_m_{tag}", adminPass, "Fin de turno cajero");
                cuentaM2 = await repo.TransferirResponsableAsync(branch1, cuentaM2.Id,
                    new TransferirResponsableCuentaSolicitud(otherUid, cuentaM2.Version, "Cambio de turno", adminAuth, $"tr-resp-{tag}"),
                    ownerUid, ownerUid, "viewer", "127.0.0.1", default);
                Check(cuentaM2.ResponsableUid == otherUid, "13.9 · Transferencia autorizada de responsabilidad actualiza dueño");

                var closure = await caja.CerrarAsync(new CerrarCajaSolicitud(ownerOpening.Id, 100m, 0m, true, true, ownerUid == cajero1Uid ? 112m : 100m, CajaArqueoFixture.Contar(ownerUid == cajero1Uid ? 112m : 100m)), ownerUid, ownerUid, "", "viewer", "127.0.0.1", default);
                Check(closure.Id.Length > 0, "13.9 · Tras transferir sus mesas, el cajero cierra turno correctamente");
            }

            // ── 13.10 Compatibilidad 100% con venta directa sin mesa y validación de modalidad ──
            await using (var db = NewDb())
            {
                var pos = new PosRepository(db);
                var repo = NewRepo(db);
                var activeCashierUid = cuentaM2.ResponsableUid;
                await RejectAsync<InvalidOperationException>(() =>
                    pos.RegistrarVentaAsync(new NuevaPosVenta(
                        Guid.NewGuid().ToString(), "Efectivo", 50m, "Cliente Mostrador",
                        [new PosVentaLineaSolicitud(prodCocinaId, 1m, 30m, false, null, prodCompId)],
                        ModalidadConsumo: "SinDefinir"),
                        activeCashierUid, activeCashierUid, "viewer", branch1, "127.0.0.1", default),
                    "13.10 · Venta directa rechaza modalidad SinDefinir en backend");
                await RejectAsync<InvalidOperationException>(() =>
                    pos.RegistrarVentaAsync(new NuevaPosVenta(
                        Guid.NewGuid().ToString(), "Efectivo", 50m, "Cliente Mostrador",
                        [new PosVentaLineaSolicitud(prodCocinaId, 1m, 30m, false, null, prodCompId)],
                        ModalidadConsumo: "Mesa"),
                        activeCashierUid, activeCashierUid, "viewer", branch1, "127.0.0.1", default),
                    "13.10 · Venta directa rechaza modalidad Mesa sin cuenta de mesa en backend");
                var directSale = await pos.RegistrarVentaAsync(new NuevaPosVenta(
                    Guid.NewGuid().ToString(), "Efectivo", 50m, "Cliente Mostrador",
                    [new PosVentaLineaSolicitud(prodCocinaId, 1m, 30m, false, null, prodCompId)],
                    ModalidadConsumo: "ParaLlevar"),
                    activeCashierUid, activeCashierUid, "viewer", branch1, "127.0.0.1", default);
                Check(directSale.Id.Length > 0 && directSale.Total == 30m, "13.10 · Venta directa (Pedido para llevar) continúa funcionando intacta");
                var cocinaRepo = new CocinaConfiguracionRepository(db);
                var directCmd = await cocinaRepo.ObtenerComandaParaImpresionAsync(directSale.Id, porVentaId: true, branch1, default);
                Check(directCmd is not null && directCmd.MesaCodigo == "", "13.10 · Comanda de venta directa imprime sin etiqueta de mesa");

                // Los métodos no efectivo deben completar el mismo flujo y aceptar un reintento
                // con el identificador original sin volver a registrar la venta.
                foreach (var (method, cardType) in new[] { ("Tarjeta", "Credito"), ("PedidosYa", "") })
                {
                    var operationId = Guid.NewGuid().ToString("D");
                    var request = new NuevaPosVenta(operationId, method, 0m, "Cliente Mostrador",
                        [new PosVentaLineaSolicitud(prodPagoId, 1m, 12m, false, null)],
                        TipoTarjeta: cardType, ModalidadConsumo: "ParaLlevar");
                    var sale = await pos.RegistrarVentaAsync(request, activeCashierUid, activeCashierUid,
                        "viewer", branch1, "127.0.0.1", default);
                    var retry = await pos.RegistrarVentaAsync(request, activeCashierUid, activeCashierUid,
                        "viewer", branch1, "127.0.0.1", default);
                    Check(sale.Id == retry.Id && retry.Repetida && sale.FormaPago == method,
                        $"13.10 · Para llevar con {method} confirma y reintenta sin duplicar");
                }

                // Cobro de cuenta de mesa con los métodos disponibles y reintento idempotente.
                foreach (var (method, cardType) in new[] { ("Efectivo", ""), ("Tarjeta", "Debito"), ("PedidosYa", "") })
                {
                    var account = await repo.AbrirCuentaAsync(branch1,
                        new AbrirCuentaMesaSolicitud(mesa20.Id, "", "Cliente QA", "CF", $"pay-open-{method}-{tag}"),
                        activeCashierUid, activeCashierUid, "viewer", "127.0.0.1", default);
                    account = await repo.GuardarPendientesAsync(branch1, account.Id,
                        new GuardarPendientesCuentaSolicitud(account.Version, "", "Cliente QA", "CF", [
                            new CuentaMesaItemBorradorSolicitud(prodPagoId, 1m, 12m)
                        ]), activeCashierUid, activeCashierUid, "viewer", "127.0.0.1", default);
                    var sent = await repo.EnviarPedidoAsync(branch1, account.Id,
                        new EnviarPedidoMesaSolicitud(account.Version, "", "", false, $"pay-send-{method}-{tag}"),
                        activeCashierUid, activeCashierUid, "viewer", "127.0.0.1", default);
                    account = await repo.ConfirmarEntregaDirectoAsync(branch1, account.Id,
                        new ConfirmarEntregaDirectoSolicitud(sent.Envio.Id, $"pay-deliver-{method}-{tag}"),
                        activeCashierUid, activeCashierUid, "viewer", "127.0.0.1", default);
                    var payment = new CobrarCuentaMesaSolicitud(account.Version, method, cardType,
                        method == "Efectivo" ? 20m : 0m, "Cliente QA", "CF", "", "", $"mesa-pay-{method}-{tag}");
                    var paid = await repo.CobrarCuentaAsync(branch1, account.Id, payment,
                        activeCashierUid, activeCashierUid, "viewer", "127.0.0.1", default);
                    var retry = await repo.CobrarCuentaAsync(branch1, account.Id, payment,
                        activeCashierUid, activeCashierUid, "viewer", "127.0.0.1", default);
                    Check(paid.Venta.Id == retry.Venta.Id && retry.Venta.Repetida && paid.Venta.FormaPago == method,
                        $"13.10 · Mesa con {method} confirma y reintenta sin duplicar");
                    await repo.FinalizarAtencionAsync(branch1, account.Id,
                        new FinalizarAtencionMesaSolicitud(paid.Cuenta.Version, true, $"pay-finish-{method}-{tag}"),
                        activeCashierUid, activeCashierUid, "viewer", null, default);
                }
            }

            // ── 13.11 Flujo multi-mesa e independiente (salir con Nueva orden, crear otra mesa + Para llevar, volver sin mezclar ni duplicar) ──
            await using (var db = NewDb())
            {
                var repo = NewRepo(db);
                var pos = new PosRepository(db);
                var cashierUid = cuentaM2.ResponsableUid;

                // 1) Abrir Mesa M01 (Carlos), enviar 1x Tacos (sin cebolla) + guardar 1x Bebida pendiente sin enviar todavía
                var cuentaA = await repo.AbrirCuentaAsync(branch1,
                    new AbrirCuentaMesaSolicitud(mesa1.Id, "Mesa 1 terraza", "Carlos", "1234567", $"m1-open-{tag}"),
                    cashierUid, cashierUid, "viewer", "127.0.0.1", default);
                cuentaA = await repo.GuardarPendientesAsync(branch1, cuentaA.Id,
                    new GuardarPendientesCuentaSolicitud(cuentaA.Version, "Mesa 1 terraza", "Carlos", "1234567", [
                        new CuentaMesaItemBorradorSolicitud(prodCocinaId, 1m, 30m, false, "Bien cocido", prodCompId, [ingCebollaId])
                    ]), cashierUid, cashierUid, "viewer", "127.0.0.1", default);
                var sendA1 = await repo.EnviarPedidoAsync(branch1, cuentaA.Id,
                    new EnviarPedidoMesaSolicitud(cuentaA.Version, "Envío mesa 1", "", false, $"m1-s1-{tag}"),
                    cashierUid, cashierUid, "viewer", "127.0.0.1", default);
                cuentaA = sendA1.Cuenta;

                // Agregar bebida pendiente en M01 y "salir" de M01 con Nueva orden (solo guardando pendientes)
                cuentaA = await repo.GuardarPendientesAsync(branch1, cuentaA.Id,
                    new GuardarPendientesCuentaSolicitud(cuentaA.Version, "Mesa 1 terraza", "Carlos", "1234567", [
                        new CuentaMesaItemBorradorSolicitud(prodBebidaId, 1m, 12m)
                    ]), cashierUid, cashierUid, "viewer", "127.0.0.1", default);

                // 2) Abrir Mesa M03 independiente (Lucía) con directos entregados
                var cuentaB = await repo.AbrirCuentaAsync(branch1,
                    new AbrirCuentaMesaSolicitud(mesa3.Id, "Mesa 3 interior", "Lucía", "CF", $"m3-open-{tag}"),
                    cashierUid, cashierUid, "viewer", "127.0.0.1", default);
                cuentaB = await repo.GuardarPendientesAsync(branch1, cuentaB.Id,
                    new GuardarPendientesCuentaSolicitud(cuentaB.Version, "Mesa 3 interior", "Lucía", "CF", [
                        new CuentaMesaItemBorradorSolicitud(prodBebidaId, 2m, 12m)
                    ]), cashierUid, cashierUid, "viewer", "127.0.0.1", default);
                var sendB1 = await repo.EnviarPedidoAsync(branch1, cuentaB.Id,
                    new EnviarPedidoMesaSolicitud(cuentaB.Version, "", "", false, $"m3-s1-{tag}"),
                    cashierUid, cashierUid, "viewer", "127.0.0.1", default);
                cuentaB = await repo.ConfirmarEntregaDirectoAsync(branch1, cuentaB.Id,
                    new ConfirmarEntregaDirectoSolicitud(sendB1.Envio.Id, $"m3-dir-{tag}"),
                    cashierUid, cashierUid, "viewer", "127.0.0.1", default);

                // 3) Venta directa independiente ParaLlevar mientras M01 y M03 siguen ocupadas
                var directIndependent = await pos.RegistrarVentaAsync(new NuevaPosVenta(
                    Guid.NewGuid().ToString(), "Efectivo", 15m, "Cliente Llevar",
                    [new PosVentaLineaSolicitud(prodBebidaId, 1m, 12m, false, null)],
                    ModalidadConsumo: "ParaLlevar"),
                    cashierUid, cashierUid, "viewer", branch1, "127.0.0.1", default);
                Check(directIndependent.Total == 12m, "13.11 · Venta directa ParaLlevar se registra independiente con mesas ocupadas");

                // 4) Recuperar Mesa M01 y verificar aislamiento completo (sin mezclar Lucía/M03/ParaLlevar)
                var recoveredA = (await repo.ObtenerCuentaDetalleAsync(branch1, cuentaA.Id, default))!;
                var recoveredB = (await repo.ObtenerCuentaDetalleAsync(branch1, cuentaB.Id, default))!;
                Check(recoveredA.Cliente == "Carlos" && recoveredA.Nit == "1234567" && recoveredA.Nota == "Mesa 1 terraza"
                    && recoveredA.Items.Count == 2
                    && recoveredA.Items.Count(i => i.Estado == "Enviado" && i.ProductoId == prodCocinaId && (i.ExcluidosNombres?.Any(n => n.Contains("CEBOLLA")) ?? false)) == 1
                    && recoveredA.Items.Count(i => i.Estado == "Pendiente" && i.ProductoId == prodBebidaId) == 1
                    && recoveredB.Cliente == "Lucía" && recoveredB.Items.Count == 1 && recoveredB.Envios.Single().EntregadoDirecto,
                    "13.11 · Reabrir Mesa M01 recupera exclusivamente su cuenta (envíos, modificaciones, pendientes, cliente y nota) sin mezclar con M03 ni ParaLlevar");

                // 5) Enviar pendiente de M01 (Envío #2) no duplica comanda #1 ni re-descuenta Carne
                var carneBeforeS2 = (await db.ExistenciasInventario.AsNoTracking().SingleAsync(x => x.SucursalId == branch1 && x.ProductoId == ingCarneId)).Cantidad;
                var comandasBeforeS2 = await db.Database.SqlQuery<int>($"SELECT COUNT(*)::int AS \"Value\" FROM comandas WHERE cuenta_mesa_id = {cuentaA.Id}").FirstAsync();
                var sendA2 = await repo.EnviarPedidoAsync(branch1, cuentaA.Id,
                    new EnviarPedidoMesaSolicitud(recoveredA.Version, "Bebida pendiente", "", false, $"m1-s2-{tag}"),
                    cashierUid, cashierUid, "viewer", "127.0.0.1", default);
                var carneAfterS2 = (await db.ExistenciasInventario.AsNoTracking().SingleAsync(x => x.SucursalId == branch1 && x.ProductoId == ingCarneId)).Cantidad;
                var comandasAfterS2 = await db.Database.SqlQuery<int>($"SELECT COUNT(*)::int AS \"Value\" FROM comandas WHERE cuenta_mesa_id = {cuentaA.Id}").FirstAsync();
                Check(carneAfterS2 == carneBeforeS2 && comandasAfterS2 == comandasBeforeS2 && sendA2.Envio.NumeroEnvio == 2,
                    "13.11 · Enviar pendientes de M01 tras regresar no duplica comandas ni vuelve a descontar insumos previos");

                // 6) Cobrar M01 (con comanda aún pendiente -> Pagada · Por finalizar), cambiar a M03 y volver a M01 conservando resumen de pago y bloqueando dobles cobros/pendientes
                var paidA = await repo.CobrarCuentaAsync(branch1, cuentaA.Id,
                    new CobrarCuentaMesaSolicitud(sendA2.Cuenta.Version, "Efectivo", "", 60m, "Carlos", "1234567", "", "", $"m1-pay-{tag}"),
                    cashierUid, cashierUid, "viewer", "127.0.0.1", default);
                Check(!paidA.MesaLiberada && paidA.Cuenta.Estado == "Pagada" && paidA.Cuenta.FormaPagoCobro == "Efectivo"
                    && paidA.Cuenta.MontoRecibidoCobro == 60m && paidA.Cuenta.CambioCobro == 18m && paidA.Cuenta.TipoComprobanteCobro == "Ticket",
                    "13.11 · Cuenta M01 pagada conserva detalle de pago al consultarse nuevamente");
                Check(paidA.Venta.Items.Count == 2
                    && paidA.Venta.Items.Any(i => string.Equals(i.Producto, $"TACOS QA {tag}", StringComparison.OrdinalIgnoreCase))
                    && paidA.Venta.Items.Any(i => string.Equals(i.Producto, $"BEBIDA QA {tag}", StringComparison.OrdinalIgnoreCase)),
                    "13.11 · Comprobante de mesa conserva todos los productos de envíos distintos");
                var receipt = await new CocinaConfiguracionRepository(db).ObtenerVentaParaImpresionAsync(paidA.Venta.Id, branch1, default);
                var receiptLines = receipt is null ? [] : TicketPrinterService.BuildVentaLines(receipt);
                Check(receipt is not null && receipt.MesaCodigo == "M01" && receipt.Items.Count == 2
                    && receiptLines.Any(line => line.Contains($"TACOS QA {tag}", StringComparison.OrdinalIgnoreCase))
                    && receiptLines.Any(line => line.Contains($"BEBIDA QA {tag}", StringComparison.OrdinalIgnoreCase)),
                    "13.11 · Reimpresión del comprobante muestra mesa y todos sus envíos");

                await RejectAsync<InvalidOperationException>(() =>
                    repo.GuardarPendientesAsync(branch1, cuentaA.Id,
                        new GuardarPendientesCuentaSolicitud(paidA.Cuenta.Version, "", "Carlos", "1234567", []),
                        cashierUid, cashierUid, "viewer", "127.0.0.1", default),
                    "13.11 · Cuenta ya pagada rechaza agregar o editar pendientes");
                await RejectAsync<InvalidOperationException>(() =>
                    repo.CobrarCuentaAsync(branch1, cuentaA.Id,
                        new CobrarCuentaMesaSolicitud(paidA.Cuenta.Version, "Efectivo", "", 60m, "Carlos", "1234567", "", "", $"m1-pay-dup-{tag}"),
                        cashierUid, cashierUid, "viewer", "127.0.0.1", default),
                    "13.11 · Cuenta ya pagada rechaza doble cobro");
            }

            await using (var db = NewDb())
            {
                var repo = NewRepo(db);
                var cashier = cuentaM2.ResponsableUid;
                var directMesa = created20.First(m => m.Codigo == "M04");
                var cuenta = await repo.AbrirCuentaAsync(branch1,
                    new AbrirCuentaMesaSolicitud(directMesa.Id, "", "Entrega directa", "CF", $"direct-open-{tag}"),
                    cashier, cashier, "viewer", "127.0.0.1", default);
                cuenta = await repo.GuardarPendientesAsync(branch1, cuenta.Id,
                    new GuardarPendientesCuentaSolicitud(cuenta.Version, "", "Entrega directa", "CF",
                        [new CuentaMesaItemBorradorSolicitud(prodBebidaId, 1m, 12m)]),
                    cashier, cashier, "viewer", "127.0.0.1", default);
                var stock = db.ExistenciasInventario.AsNoTracking().Where(e => e.SucursalId == branch1 && e.ProductoId == prodBebidaId);
                var before = await stock.Select(e => e.Cantidad).SingleAsync();
                var payment = new CobrarCuentaMesaSolicitud(cuenta.Version, "Efectivo", "", 20m, "Entrega directa", "CF", "", "", $"direct-pay-{tag}");
                var paid = await repo.CobrarCuentaAsync(branch1, cuenta.Id, payment, cashier, cashier, "viewer", "127.0.0.1", default);
                var replay = await repo.CobrarCuentaAsync(branch1, cuenta.Id, payment, cashier, cashier, "viewer", "127.0.0.1", default);
                Check(paid.Venta.Total == 12m && !paid.MesaLiberada && paid.Cuenta.Envios.All(e => !e.RequiereCocina)
                    && replay.Venta.Id == paid.Venta.Id && await stock.Select(e => e.Cantidad).SingleAsync() == before - 1m,
                    "Mesa de entrega directa cobra sin comanda y consume existencias una sola vez");
                var finished = await repo.FinalizarAtencionAsync(branch1, cuenta.Id,
                    new FinalizarAtencionMesaSolicitud(paid.Cuenta.Version, true, $"direct-finish-{tag}"), cashier, cashier, "viewer", null, default);
                Check(!finished.MesaOcupada, "La mesa directa se libera al confirmar la finalización");
            }
            // Los cobros parciales comparten una cuenta y consumen inventario únicamente al enviar.
            await using (var db = NewDb())
            {
                var protector = new HmacPosDescuentoTokenProtector();
                var discounts = new DescuentosPosRepository(db, protector);
                var repo = new MesasRepository(db, new PosRepository(db), descuentos: discounts);
                var cashier = cuentaM2.ResponsableUid;
                db.PosDescuentos.Add(new PosDescuento { Id = descuentoId, SucursalId = branch1, Codigo = "QA10",
                    Nombre = "Descuento QA", Porcentaje = 10m, Activo = true, PermiteCodigo = true,
                    CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });
                await db.SaveChangesAsync();
                var openingId = await db.AperturasCaja.Where(a => a.UsuarioUid == cashier && a.SucursalId == branch1 && a.Estado == "Abierto")
                    .Select(a => a.Id).SingleAsync();
                var token = protector.Protect(System.Text.Json.JsonSerializer.Serialize(new {
                    sucursalId = branch1, aperturaId = openingId, descuentoId, codigo = "QA10", nombre = "Descuento QA",
                    porcentaje = 10m, esCortesia = false, autorizadoPorUid = cashier, autorizadoPorNombre = cashier,
                    motivo = "", modo = "codigo" }), TimeSpan.FromMinutes(5));
                var mesa = created20.First(m => m.Codigo == "M19");
                var account = await repo.AbrirCuentaAsync(branch1, new AbrirCuentaMesaSolicitud(mesa.Id, "", "Grupo", "CF", $"split-open-{tag}"),
                    cashier, cashier, "viewer", null, default);
                account = await repo.GuardarPendientesAsync(branch1, account.Id, new GuardarPendientesCuentaSolicitud(account.Version, "", "Grupo", "CF", [
                    new CuentaMesaItemBorradorSolicitud(prodBebidaId, 3m, 12m, ClaveBorrador: Guid.NewGuid().ToString()),
                    new CuentaMesaItemBorradorSolicitud(prodCocinaId, 1m, 30m, Nota: "Sin cebolla", ComplementoId: prodCompId, Excluidos: [ingCebollaId], ClaveBorrador: Guid.NewGuid().ToString())
                ]), cashier, cashier, "viewer", null, default);
                account = await repo.AplicarDescuentoMesaAsync(branch1, account.Id, new DescuentoMesaSolicitud(account.Version, token), cashier, "viewer", default);
                var drink = account.Items.Single(i => i.ProductoId == prodBebidaId);
                var food = account.Items.Single(i => i.ProductoId == prodCocinaId);
                Check(account.SaldoPendiente == 59.4m && drink.CantidadDescontable == 3m, "Descuento conserva alcance de los productos existentes");
                var firstRequest = new CobrarCuentaMesaSolicitud(account.Version, "Efectivo", "", 20m, "Grupo", "CF", "", "", $"split-1-{tag}",
                    Items: [new CobrarMesaItemSolicitud(drink.Id, 1m)]);
                var first = await repo.CobrarCuentaAsync(branch1, account.Id, firstRequest, cashier, cashier, "viewer", null, default);
                var replay = await repo.CobrarCuentaAsync(branch1, account.Id, firstRequest, cashier, cashier, "viewer", null, default);
                Check(first.Venta.Total == 10.8m && first.Cuenta.SaldoPendiente == 48.6m && first.Cuenta.MesaOcupada
                    && first.Cuenta.Estado == "Abierta" && replay.Venta.Id == first.Venta.Id,
                    "Primer cobro parcial conserva la mesa y el reintento reutiliza la venta");
                await RejectAsync<UnauthorizedAccessException>(() => repo.CobrarCuentaAsync(branch1, account.Id, firstRequest,
                    cashier == cajero1Uid ? cajero2Uid : cajero1Uid, "otro", "viewer", null, default),
                    "Solo el cajero que registró el cobro puede recuperar su confirmación");
                var stockAfterSend = await db.ExistenciasInventario.AsNoTracking().Where(e => e.SucursalId == branch1 && e.ProductoId == prodBebidaId).Select(e => e.Cantidad).SingleAsync();
                var commandsAfterSend = await db.Database.SqlQuery<int>($"SELECT COUNT(*)::int AS \"Value\" FROM comandas WHERE cuenta_mesa_id = {account.Id}").SingleAsync();
                account = await repo.GuardarPendientesAsync(branch1, account.Id,
                    new GuardarPendientesCuentaSolicitud(first.Cuenta.Version, "", "Grupo", "CF", [
                        new CuentaMesaItemBorradorSolicitud(prodBebidaId, 1m, 12m, ClaveBorrador: Guid.NewGuid().ToString())
                    ]), cashier, cashier, "viewer", null, default);
                Check(account.SaldoPendiente == 60.6m && account.Items.Single(i => i.Estado == "Pendiente").CantidadDescontable == 0m,
                    "Los productos agregados después del descuento conservan su precio completo");
                var second = await repo.CobrarCuentaAsync(branch1, account.Id,
                    new CobrarCuentaMesaSolicitud(account.Version, "Tarjeta", "Credito", 0m, "Grupo", "CF", "", "", $"split-2-{tag}",
                        Items: [new CobrarMesaItemSolicitud(food.Id, 1m)]), cashier, cashier, "viewer", null, default);
                Check(second.Venta.Total == 27m && second.Cuenta.SaldoPendiente == 33.6m && second.Cuenta.Pagos!.Count == 2,
                    "Cobro con tarjeta registra solo los productos elegidos y el saldo exacto");
                await RejectAsync<InvalidOperationException>(() => repo.CobrarCuentaAsync(branch1, account.Id,
                    new CobrarCuentaMesaSolicitud(second.Cuenta.Version, "Efectivo", "", 100m, "Grupo", "CF", "", "", $"split-over-{tag}",
                        Items: [new CobrarMesaItemSolicitud(drink.Id, 3m)]), cashier, cashier, "viewer", null, default),
                    "Rechaza cantidades ya cobradas o superiores al saldo");
                db.ChangeTracker.Clear();
                var final = await repo.CobrarCuentaAsync(branch1, account.Id,
                    new CobrarCuentaMesaSolicitud(second.Cuenta.Version, "Efectivo", "", 50m, "Grupo", "CF", "", "", $"split-3-{tag}"),
                    cashier, cashier, "viewer", null, default);
                Check(final.Venta.Total == 33.6m && final.Cuenta.TotalPagado == 71.4m && final.Cuenta.SaldoPendiente == 0m
                    && final.Cuenta.MesaOcupada && final.Cuenta.Estado == "Pagada" && final.Cuenta.Pagos!.Count == 3,
                    "Tres cobros conservan el total, el historial y la ocupación hasta finalizar");
                Check(await db.ExistenciasInventario.AsNoTracking().Where(e => e.SucursalId == branch1 && e.ProductoId == prodBebidaId).Select(e => e.Cantidad).SingleAsync() == stockAfterSend - 1m
                    && await db.Database.SqlQuery<int>($"SELECT COUNT(*)::int AS \"Value\" FROM comandas WHERE cuenta_mesa_id = {account.Id}").SingleAsync() == commandsAfterSend,
                    "Los cobros no duplican inventario ni comandas");
                Check(await db.PosVentas.CountAsync(v => v.CuentaMesaId == account.Id && v.PagoDividido && v.Estado == "Completada") == 3,
                    "Cada cobro genera una venta individual para caja y reportes");
                var finished = await repo.FinalizarAtencionAsync(branch1, account.Id,
                    new FinalizarAtencionMesaSolicitud(final.Cuenta.Version, true, $"split-finish-{tag}"), cashier, cashier, "viewer", null, default);
                Check(!finished.MesaOcupada, "La mesa dividida se libera solo al confirmar la finalización");
            }
            var takeoutCashier = cuentaM2.ResponsableUid;
            // Para llevar conserva envíos y cobra antes de la preparación, sin mesa ni segundo consumo.
            await using (var db = NewDb())
            {
                var repo = NewRepo(db);
                foreach (var productId in new[] { ingCarneId, ingCebollaId, prodBebidaId, prodCompId })
                {
                    var stock = await db.ExistenciasInventario.SingleAsync(x => x.SucursalId == branch1 && x.ProductoId == productId);
                    stock.Cantidad = 100m;
                }
                await db.SaveChangesAsync();
                var opening = new AbrirCuentaMesaSolicitud(null, "Pedido sin hielo", "Cliente para llevar", "CF", $"takeout-open-{tag}", "ParaLlevar",
                    [new CuentaMesaItemBorradorSolicitud(prodCocinaId, 2m, 30m, Nota: "Sin cebolla", ComplementoId: prodCompId, Excluidos: [ingCebollaId]),
                     new CuentaMesaItemBorradorSolicitud(prodBebidaId, 1m, 12m, Nota: "Sin hielo")], "PedidosYa");
                var account = await repo.AbrirCuentaAsync(branch1, opening, takeoutCashier, takeoutCashier, "viewer", null, default);
                var replay = await repo.AbrirCuentaAsync(branch1, opening, takeoutCashier, takeoutCashier, "viewer", null, default);
                Check(account.Id == replay.Id && account.MesaId is null && !account.MesaOcupada && replay.Items.Count == 2,
                    "Para llevar abre una cuenta idempotente sin ocupar mesa");
                Check(account.OrigenPedido == "PedidosYa" && replay.OrigenPedido == "PedidosYa",
                    "El origen PedidosYa se conserva antes del cobro");
                account = await repo.GuardarPendientesAsync(branch1, account.Id,
                    new GuardarPendientesCuentaSolicitud(account.Version, opening.Nota, opening.Cliente, opening.Nit,
                    [new CuentaMesaItemBorradorSolicitud(prodCocinaId, 2m, 30m, Nota: "Sin cebolla", ComplementoId: prodCompId, Excluidos: [ingCebollaId]),
                     new CuentaMesaItemBorradorSolicitud(prodBebidaId, 1m, 12m, Nota: "Sin hielo")]),
                    takeoutCashier, takeoutCashier, "viewer", null, default);
            }
            // Envío mixto manual conserva compatibilidad y no duplica comandas ni inventario al cobrar.
            await using (var db = NewDb())
            {
                var repo = NewRepo(db);
                var accountEntity = await db.CuentasMesa.SingleAsync(c => c.OperacionAperturaId == $"takeout-open-{tag}");
                var account = (await repo.ObtenerCuentaDetalleAsync(branch1, accountEntity.Id, default))!;
                var send = new EnviarPedidoMesaSolicitud(account.Version, account.Nota, null, false, $"takeout-send-{tag}");
                var sent = await repo.EnviarPedidoAsync(branch1, account.Id, send, takeoutCashier, takeoutCashier, "viewer", null, default);
                var sentAgain = await repo.EnviarPedidoAsync(branch1, account.Id, send, takeoutCashier, takeoutCashier, "viewer", null, default);
                Check(sentAgain.Repetida && sent.Cuenta.Items.Count(i => i.Estado == "Pendiente") == 1,
                    "Orden mixta envía solo preparación y permite reintentar con productos directos pendientes");
                Check(sent.Cuenta.Items.Single(i => i.ProductoId == prodCocinaId).Cantidad == 2m
                    && sent.Cuenta.Items.Single(i => i.ProductoId == prodCocinaId).ComplementoId == prodCompId
                    && sent.Cuenta.Items.Single(i => i.ProductoId == prodCocinaId).Nota == "Sin cebolla",
                    "Envío conserva cantidades, complementos y observaciones");
                var movementsBeforePay = await db.MovimientosInventario.CountAsync(m => m.CuentaMesaItemId != null && m.SucursalId == branch1);
                var kitchenBeforePay = await db.Database.SqlQuery<int>($"SELECT COUNT(*)::int AS \"Value\" FROM comandas WHERE cuenta_mesa_id = {account.Id}").SingleAsync();
                var charge = new CobrarCuentaMesaSolicitud(sent.Cuenta.Version, "PedidosYa", "", 0m, "Cliente", "CF", account.Nota, "Ticket", $"takeout-pay-{tag}");
                try
                {
                    await repo.CobrarCuentaAsync(branch1, account.Id, charge with { FormaPago = "Efectivo", Recibido = 100m }, takeoutCashier, takeoutCashier, "viewer", null, default);
                    throw new Exception("Se aceptó efectivo para un pedido PedidosYa.");
                }
                catch (InvalidOperationException ex) when (ex.Message.Contains("PedidosYa", StringComparison.Ordinal)) { }
                var paid = await repo.CobrarCuentaAsync(branch1, account.Id, charge, takeoutCashier, takeoutCashier, "viewer", null, default);
                var paidAgain = await repo.CobrarCuentaAsync(branch1, account.Id, charge, takeoutCashier, takeoutCashier, "viewer", null, default);
                Check(paid.Venta.Total == 72m && paidAgain.Repetida && paidAgain.Venta.Id == paid.Venta.Id && paid.MesaLiberada,
                    "Para llevar cobra el total sin esperar a cocina y reintenta sin duplicar la venta");
                Check(paid.Venta.ModalidadPedido == "PedidosYa" && paidAgain.Venta.ModalidadPedido == "PedidosYa",
                    "El cobro y su reintento conservan el origen PedidosYa");
                Check(paid.Venta.FormaPago == "PedidosYa" && paid.Venta.Recibido == 72m && paid.Venta.Cambio == 0m,
                    "El importe de PedidosYa queda registrado en su medio sin efectivo ni cambio");
                Check(await db.Database.SqlQuery<int>($"SELECT COUNT(*)::int AS \"Value\" FROM comandas WHERE cuenta_mesa_id = {account.Id}").SingleAsync() == kitchenBeforePay,
                    "El cobro no duplica las comandas enviadas");
                Check(await db.MovimientosInventario.CountAsync(m => m.CuentaMesaItemId != null && m.SucursalId == branch1) == movementsBeforePay + 1,
                    "El cobro consume únicamente el producto directo pendiente");
                Check(await db.ExistenciasInventario.Where(x => x.SucursalId == branch1 && x.ProductoId == ingCarneId).Select(x => x.Cantidad).SingleAsync() == 96m
                    && await db.ExistenciasInventario.Where(x => x.SucursalId == branch1 && x.ProductoId == ingCebollaId).Select(x => x.Cantidad).SingleAsync() == 100m,
                    "Inventario preparado se descuenta una vez y respeta las exclusiones");

                // Cobro previo a cocina en Mesa: paga primero y genera la comanda automáticamente al confirmar el pago.
                var payFirstMesa = created20.First(m => m.Codigo == "M05");
                var payFirstAcc = await repo.AbrirCuentaAsync(branch1,
                    new AbrirCuentaMesaSolicitud(payFirstMesa.Id, "Pagar primero", "Cliente Mesa", "CF", $"pf-open-{tag}"),
                    takeoutCashier, takeoutCashier, "viewer", null, default);
                payFirstAcc = await repo.GuardarPendientesAsync(branch1, payFirstAcc.Id,
                    new GuardarPendientesCuentaSolicitud(payFirstAcc.Version, "Pagar primero", "Cliente Mesa", "CF",
                    [new CuentaMesaItemBorradorSolicitud(prodCocinaId, 1m, 30m, Nota: "Bien cocido", ComplementoId: prodCompId),
                     new CuentaMesaItemBorradorSolicitud(prodBebidaId, 1m, 12m)]),
                    takeoutCashier, takeoutCashier, "viewer", null, default);
                var payFirstReq = new CobrarCuentaMesaSolicitud(payFirstAcc.Version, "Efectivo", "", 50m, "Cliente Mesa", "CF", "Pagar primero", "Ticket", $"pf-pay-{tag}");
                var payFirstRes = await repo.CobrarCuentaAsync(branch1, payFirstAcc.Id, payFirstReq, takeoutCashier, takeoutCashier, "viewer", null, default);
                var pfComandas = await db.Database.SqlQuery<int>($"SELECT COUNT(*)::int AS \"Value\" FROM comandas WHERE cuenta_mesa_id = {payFirstAcc.Id}").SingleAsync();
                Check(payFirstRes.Venta.Total == 42m && !string.IsNullOrEmpty(payFirstRes.EnvioMesaGeneradoId) && pfComandas == 1 && !payFirstRes.MesaLiberada,
                    "Cobro previo a cocina en mesa cobra primero y genera la comanda automáticamente al pagar");
            }
            await using (var db = NewDb())
            {
                // Validación de PIN único por usuario (unicidad global + autorización para admin y encargado)
                var pinSvc = new ControlOperativo.Infrastructure.Security.PinAdministradorService(db);
                var posAuth = new PosRepository(db);
                var pinSet = await pinSvc.EstablecerDesdeAdministracionAsync(adminUid, "7391", adminUid, default);
                var pinDup = await pinSvc.EstablecerDesdeAdministracionAsync(cajero1Uid, "7391", adminUid, default);
                Check(pinSet == ControlOperativo.Infrastructure.Security.PinResultado.Guardado
                    && pinDup == ControlOperativo.Infrastructure.Security.PinResultado.PinDuplicado,
                    "PIN único rechaza duplicados entre usuarios distintos");
                var pinOk = await posAuth.AutorizarExcepcionAsync(new PosAutorizacionSolicitud("", "", "Prueba PIN único", "7391"), branch1, cajero1Uid, default, "mesas:eliminar");
                Check(pinOk.Uid == adminUid, "Autorización con PIN único identifica al administrador correcto");

                var user = await db.Usuarios.SingleAsync(u => u.Uid == adminUid);
                var users = new UsuariosRepository(db);
                foreach (var role in new[] { "encargado", "produccion" })
                {
                    user.Role = role;
                    await db.SaveChangesAsync();
                    if (role == "encargado")
                    {
                        var pinEnc = await posAuth.AutorizarExcepcionAsync(new PosAutorizacionSolicitud("", "", "Prueba PIN encargado", "7391"), branch1, cajero1Uid, default, "mesas:eliminar");
                        Check(pinEnc.Uid == adminUid, "PIN único también autoriza con rol encargado de sucursal");
                    }
                    await RejectAsync<InvalidOperationException>(() => users.GuardarPermisosAsync(adminUid, [], [branch1, branch2], adminUid, default),
                        $"Rol {role} rechaza permisos para varias sucursales");
                    Check(await users.GuardarPermisosAsync(adminUid, [], [branch1], adminUid, default),
                        $"Rol {role} admite su sucursal asignada");
                }
                user.Role = "admin";
                await db.SaveChangesAsync();
            }
            Console.WriteLine("OK: Mesas · Suite completa PostgreSQL (Secciones 5.5 y 13) aprobada.");
        }
        finally
        {
            // Limpieza total aislada para no dejar residuos en ninguna BD
            try
            {
            await using var clean = NewDb();
            await clean.Database.ExecuteSqlInterpolatedAsync($"""
                DELETE FROM comanda_traza WHERE comanda_id IN (SELECT id FROM comandas WHERE sucursal_id IN ({branch1}, {branch2}));
                DELETE FROM comanda_eventos WHERE comanda_id IN (SELECT id FROM comandas WHERE sucursal_id IN ({branch1}, {branch2}));
                DELETE FROM comanda_items WHERE comanda_id IN (SELECT id FROM comandas WHERE sucursal_id IN ({branch1}, {branch2}));
                DELETE FROM inventario_movimientos WHERE sucursal_id IN ({branch1}, {branch2});
                DELETE FROM pos_tickets_pdf WHERE venta_id IN (SELECT id FROM pos_ventas WHERE sucursal_id IN ({branch1}, {branch2}));
                DELETE FROM comprobante_ventas WHERE sucursal_id IN ({branch1}, {branch2});
                DELETE FROM pos_incidencias WHERE sucursal_id IN ({branch1}, {branch2});
                DELETE FROM cuenta_mesa_pago_items WHERE venta_id IN (SELECT id FROM pos_ventas WHERE sucursal_id IN ({branch1}, {branch2}));
                DELETE FROM pos_venta_items WHERE venta_id IN (SELECT id FROM pos_ventas WHERE sucursal_id IN ({branch1}, {branch2}));
                DELETE FROM cuentas_mesa_operaciones WHERE sucursal_id IN ({branch1}, {branch2});
                DELETE FROM cuentas_mesa_eventos WHERE sucursal_id IN ({branch1}, {branch2});
                UPDATE envios_mesa SET comanda_id = NULL WHERE sucursal_id IN ({branch1}, {branch2});
                DELETE FROM comandas WHERE sucursal_id IN ({branch1}, {branch2});
                DELETE FROM cuenta_mesa_items WHERE cuenta_id IN (SELECT id FROM cuentas_mesa WHERE sucursal_id IN ({branch1}, {branch2}));
                DELETE FROM envios_mesa WHERE sucursal_id IN ({branch1}, {branch2});
                UPDATE cuentas_mesa SET venta_id = NULL WHERE sucursal_id IN ({branch1}, {branch2});
                DELETE FROM pos_ventas WHERE sucursal_id IN ({branch1}, {branch2});
                DELETE FROM pos_descuentos WHERE id = {descuentoId};
                DELETE FROM cuentas_mesa WHERE sucursal_id IN ({branch1}, {branch2});
                DELETE FROM distribuciones_mesas WHERE sucursal_id IN ({branch1}, {branch2});
                DELETE FROM mesas_lotes_operaciones WHERE sucursal_id IN ({branch1}, {branch2});
                UPDATE mesas_configuracion SET zona_inicial_id = NULL WHERE sucursal_id IN ({branch1}, {branch2});
                DELETE FROM mesas WHERE sucursal_id IN ({branch1}, {branch2});
                DELETE FROM mesas_configuracion WHERE sucursal_id IN ({branch1}, {branch2});
                DELETE FROM zonas_mesas WHERE sucursal_id IN ({branch1}, {branch2});
                UPDATE aperturas SET estado = 'Abierto', cierre_at = NULL, cierre_id = NULL WHERE sucursal_id IN ({branch1}, {branch2});
                DELETE FROM cierre_eventos WHERE cierre_id IN (SELECT id FROM cierres WHERE sucursal_id IN ({branch1}, {branch2}));
                DELETE FROM cierres WHERE sucursal_id IN ({branch1}, {branch2});
                DELETE FROM aperturas WHERE sucursal_id IN ({branch1}, {branch2});
                DELETE FROM cajas_fisicas WHERE sucursal_id IN ({branch1}, {branch2});
                DELETE FROM inventario_existencias WHERE sucursal_id IN ({branch1}, {branch2});
                DELETE FROM producto_complementos WHERE producto_id = {prodCocinaId};
                DELETE FROM receta_ingredientes WHERE receta_id = {recetaId};
                DELETE FROM recetas WHERE id = {recetaId};
                DELETE FROM productos WHERE id IN ({prodCocinaId}, {ingCarneId}, {ingCebollaId}, {prodBebidaId}, {prodPagoId}, {prodCompId});
                DELETE FROM bitacora WHERE sucursal_id IN ({branch1}, {branch2});
                DELETE FROM usuario_auditoria WHERE usuario_uid IN ({adminUid}, {cajero1Uid}, {cajero2Uid}) OR actor_uid IN ({adminUid}, {cajero1Uid}, {cajero2Uid});
                DELETE FROM usuarios WHERE uid IN ({adminUid}, {cajero1Uid}, {cajero2Uid});
                DELETE FROM sucursales WHERE id IN ({branch1}, {branch2});
                """);
            }
            catch (Exception cleanupEx) { Console.Error.WriteLine("Cleanup warning: " + cleanupEx.Message); }
        }
    }
}
