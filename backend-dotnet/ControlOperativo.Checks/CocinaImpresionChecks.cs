using System.Reflection;
using System.Security.Claims;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Infrastructure.Persistence;
using ControlOperativo.Infrastructure.Printing;
using ControlOperativo.Infrastructure.Security;
using ControlOperativo.Web.Controllers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;

public static class CocinaImpresionChecks
{
    private static void VerificarVentana(Action<bool, string> check)
    {
        var instante = new DateTime(2026, 12, 18, 5, 59, 0, DateTimeKind.Utc);
        var dia = ControlOperativo.Web.Services.HistorialComandasService.Ventana(new(), instante);
        var horas = ControlOperativo.Web.Services.HistorialComandasService.Ventana(
            new() { Periodo = "Horas", Horas = 12 }, instante);
        check(DateTime.Parse(dia.Desde).ToUniversalTime() == new DateTime(2026, 12, 17, 6, 0, 0, DateTimeKind.Utc)
            && DateTime.Parse(dia.Hasta).ToUniversalTime() == new DateTime(2026, 12, 18, 6, 0, 0, DateTimeKind.Utc),
            "Historial usa el día de Guatemala incluso antes del cambio de fecha UTC");
        check(DateTime.Parse(horas.Desde).ToUniversalTime() == instante.AddHours(-12),
            "Historial admite ventanas móviles de horas");
        check(ControlOperativo.Web.Models.TiempoHistorialComanda.DuracionSegundos(instante, instante.AddSeconds(1205)) == 1205
            && ControlOperativo.Web.Models.TiempoHistorialComanda.DuracionSegundos(null, instante) is null
            && ControlOperativo.Web.Models.TiempoHistorialComanda.DuracionSegundos(instante, null) is null
            && ControlOperativo.Web.Models.TiempoHistorialComanda.DuracionSegundos(instante, instante.AddSeconds(-1)) is null,
            "Historial calcula segundos y omite duraciones sin marcas válidas");
    }

    public static async Task RunAsync(Action<bool, string> check)
    {
        VerificarVentana(check);
        check(PedidoModalidad.Etiqueta("03", null) == "Mesa 03"
            && PedidoModalidad.Etiqueta("", null) == "Pedido para llevar"
            && PedidoModalidad.Etiqueta("", PedidoModalidad.PedidosYa) == "PedidosYa"
            && PedidoModalidad.Clase("", PedidoModalidad.PedidosYa) == "pedidosya",
            "Las modalidades distinguen mesa, retiro y PedidosYa");
        var rejected = false;
        try { PedidoModalidad.ValidarOrigen(PedidoModalidad.PedidosYa, true); }
        catch (InvalidOperationException) { rejected = true; }
        check(rejected, "Una mesa no admite origen PedidosYa");
        PedidoModalidad.ValidarFormaPago(PedidoModalidad.PedidosYa, "PedidosYa");
        PedidoModalidad.ValidarFormaPago(PedidoModalidad.PedidosYa, ReglasDescuentosPos.FormaPagoCortesia);
        PedidoModalidad.ValidarFormaPago(PedidoModalidad.Restaurante, "Efectivo");
        PedidoModalidad.ValidarFormaPago(PedidoModalidad.Restaurante, "Tarjeta");
        rejected = false;
        try { PedidoModalidad.ValidarFormaPago(PedidoModalidad.PedidosYa, "Efectivo"); }
        catch (InvalidOperationException) { rejected = true; }
        check(rejected, "PedidosYa rechaza efectivo y admite su medio de pago o una cortesía verificada");
        var initial = new CocinaImpresionConfig("que-taco-1");
        check(initial.SonidoNuevaOrden, "La configuración inicial de cocina mantiene el sonido automático encendido");
        check(initial.MetodoEntrega == "Pantalla", "La configuración inicial de cocina inicia en modo Pantalla");
        check(initial.ImpresoraVentasModo == "Navegador", "La configuración inicial de ventas conserva el diálogo del navegador");

        var comandaLines = TicketPrinterService.BuildComandaLines(new ImpresionTicketComanda(
            "c1", 42, "Que Taco 1", "cajero.demo", "Carlos", "Mesa 3",
            new DateTime(2026, 11, 23, 18, 30, 0, DateTimeKind.Utc),
            [new ImpresionComandaItem("Tacos al Pastor", 2m, "Bien dorados",
                [new ImpresionComandaIngrediente("Cebolla", 1m, "unidad", true)],
                "Servir caliente")]));
        var comandaText = string.Join("\n", comandaLines);
        var platformComanda = string.Join("\n", TicketPrinterService.BuildComandaLines(new ImpresionTicketComanda(
            "platform", 44, "Que Taco 1", "cajero", "", "", DateTime.UtcNow,
            [new ImpresionComandaItem("Tacos", 1m, "", [], "")], ModalidadPedido: "PedidosYa")));
        check(platformComanda.Contains("PEDIDOSYA"), "La comanda impresa identifica PedidosYa");
        check(comandaText.Contains("COMANDA DE COCINA") && comandaText.Contains("PEDIDO #42")
            && comandaText.Contains("** SIN CEBOLLA **") && comandaText.Contains("NOTA: Mesa 3"),
            "Formato 80mm de comanda incluye encabezado, pedido, nota y exclusiones");

        var barLines = TicketPrinterService.BuildComandaLines(new ImpresionTicketComanda(
            "c2", 43, "Que Taco 1", "cajero.demo", "Ana", "",
            new DateTime(2026, 11, 23, 18, 35, 0, DateTimeKind.Utc),
            [new ImpresionComandaItem("Limonada Hierbabuena", 1m, "Sin azúcar", [], "")],
            AreaId: "barra-1", AreaNombre: "Barra de preparación"));
        var barText = string.Join("\n", barLines);
        check(barText.Contains("COMANDA · BARRA DE PREPARACIÓN") && barText.Contains("Limonada Hierbabuena"),
            "Formato 80mm de comanda muestra el nombre del área personalizada en encabezado");

        var ventaLines = TicketPrinterService.BuildVentaLines(new ImpresionTicketVenta(
            "v1", 105, "Que Taco 1", "cajero.demo", "Consumidor final", "CF", "Ticket", "Efectivo",
            50m, 100m, 50m, new DateTime(2026, 12, 8, 5, 30, 0, DateTimeKind.Utc),
            [new ImpresionVentaItem("Tacos al Pastor", 2m, 25m, 50m)]));
        var ventaText = string.Join("\n", ventaLines);
        check(ventaText.Contains("COMPROBANTE DE VENTA") && ventaText.Contains("#105")
            && ventaText.Contains("Q 50.00") && ventaText.Contains("Q 100.00"),
            "Formato 80mm de venta incluye total, recibido y vuelto");
        check(ventaText.Contains("07/12/2026 23:30"), "El ticket impreso conserva el día anterior al cruzar medianoche en UTC");

        var cuentaLines = string.Join("\n", TicketPrinterService.BuildVentaLines(new ImpresionTicketVenta(
            "c1", 99, "Que Taco 1", "cajero.demo", "", "CF", TicketPrinterService.TipoPrecuenta, "NO PAGADO",
            45m, 0m, 0m, new DateTime(2026, 12, 8, 5, 30, 0, DateTimeKind.Utc),
            [new ImpresionVentaItem("Tacos al Pastor", 2m, 25m, 50m), new ImpresionVentaItem("Limonada", 1m, 5m, 5m)],
            MesaCodigo: "M03", MesaNombre: "Mesa 3", Subtotal: 55m, DescuentoPorcentaje: 10m, DescuentoMonto: 5.5m)));
        check(cuentaLines.Contains("CUENTA NO PAGADA") && cuentaLines.Contains("*** NO PAGADO ***") && cuentaLines.Contains("#99")
            && cuentaLines.Contains("M03") && cuentaLines.Contains("Tacos al Pastor") && cuentaLines.Contains("Limonada") && cuentaLines.Contains("Q 45.00"),
            "Cuenta no pagada 80mm lista todos los artículos, total y la leyenda NO PAGADO");
        check(!cuentaLines.Contains("COMPROBANTE DE VENTA") && !cuentaLines.Contains("Forma de pago") && !cuentaLines.Contains("Recibido") && !cuentaLines.Contains("Gracias por tu compra"),
            "Cuenta no pagada no se presenta como comprobante ni muestra forma de pago");

        var (host, port) = TicketPrinterService.ParseHostPort("192.168.1.55");
        check(host == "192.168.1.55" && port == 9100, "Impresora TCP asigna puerto 9100 por defecto");
        var (badHost, badPort) = TicketPrinterService.ParseHostPort("192.168.1.55:99999");
        check(badHost == "" && badPort == 0, "Impresora TCP rechaza puertos fuera de rango");

        var printer = new TicketPrinterService();
        var detectedPrinters = printer.ListarImpresorasDisponibles();
        check(detectedPrinters is not null, $"Listado de impresoras ejecutado sin error ({detectedPrinters!.Count} detectadas)");
        var navResult = await printer.ImprimirPruebaAsync("venta", "Que Taco 1", "", "Navegador", default);
        check(navResult.Ok && navResult.UsarNavegador, "Modo Navegador delega impresión al navegador");

        var badTcp = await printer.ImprimirPruebaAsync("cocina", "Que Taco 1", ":99999", "Tcp9100", default);
        check(!badTcp.Ok, "Impresión TCP inválida devuelve error controlado sin lanzar excepción");

        // Simula impresora térmica TCP local recibiendo múltiples copias/tickets consecutivos y recuperación tras fallo
        using (var tcpListener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0))
        {
            tcpListener.Start();
            var assignedPort = ((System.Net.IPEndPoint)tcpListener.LocalEndpoint).Port;
            var receivedJobs = 0;
            var acceptTask = Task.Run(async () =>
            {
                while (receivedJobs < 3)
                {
                    using var conn = await tcpListener.AcceptTcpClientAsync();
                    using var stream = conn.GetStream();
                    var buf = new byte[1024];
                    var totalBytes = 0;
                    while (await stream.ReadAsync(buf) is > 0 and var n) totalBytes += n;
                    if (totalBytes > 0) Interlocked.Increment(ref receivedJobs);
                }
            });

            var tcpVenta = new ImpresionTicketVenta(
                "v-seq", 201, "Que Taco 1", "cajero.demo", "Consumidor final", "CF", "Ticket", "Efectivo",
                25m, 50m, 25m, new DateTime(2026, 12, 12, 16, 0, 0, DateTimeKind.Utc),
                [new ImpresionVentaItem("Tacos", 1m, 25m, 25m)]);
            var job1 = await printer.ImprimirVentaAsync(tcpVenta, $"127.0.0.1:{assignedPort}", "Tcp9100", default);
            var job2 = await printer.ImprimirVentaAsync(tcpVenta, $"127.0.0.1:{assignedPort}", "Tcp9100", default);
            var job3 = await printer.ImprimirVentaAsync(tcpVenta with { VentaId = "v-seq-2", Numero = 202 }, $"127.0.0.1:{assignedPort}", "Tcp9100", default);
            await acceptTask.WaitAsync(TimeSpan.FromSeconds(5));
            check(job1.Ok && job2.Ok && job3.Ok && receivedJobs == 3,
                "Impresora TCP permite múltiples copias y ventas consecutivas sin bloquear");

            tcpListener.Stop();
            var failed = await printer.ImprimirVentaAsync(tcpVenta, $"127.0.0.1:{assignedPort}", "Tcp9100", default);
            check(!failed.Ok && failed.Mensaje.Contains("127.0.0.1", StringComparison.Ordinal),
                "Impresora TCP desconectada devuelve error específico sin bloquear futuras impresiones");
        }

        var productoConTiempo = new ProductoDatos("Gringa Especial", "Unidad", "Antojitos", "ANT-01", "", 35m, 15m, 0m, true, true, "Transformado", null, true, 12);
        check(productoConTiempo.RequiereCocina && productoConTiempo.TiempoEstimadoMinutos == 12,
            "ProductoDatos conserva envío a cocina y tiempo estimado en minutos");

        // ── Reglas puras de áreas e impresoras (precedencia de 4 niveles) ───
        check(ReglasCocinaAreasImpresion.NormalizarNombreArea("  Barra de preparación  ") == "Barra de preparación",
            "NormalizarNombreArea recorta espacios y preserva legibilidad");
        var rejectedEmpty = false;
        try { ReglasCocinaAreasImpresion.NormalizarNombreArea("A"); } catch (InvalidOperationException) { rejectedEmpty = true; }
        check(rejectedEmpty, "NormalizarNombreArea rechaza nombres menores a 2 caracteres");

        var generalCfg = new CocinaImpresionConfig("s1", true, "Ambos", "EPSON-GENERAL", "Windows", "Pos");
        var screenOnlyArea = ReglasCocinaAreasImpresion.ResolverConfigEfectivaArea(
            generalCfg,
            new AreaPreparacionSucursalConfig("s1", "barra", "", "", "Pantalla", "", null));
        check(screenOnlyArea.MetodoEntrega == "Pantalla" && screenOnlyArea.OrigenImpresion == "Pos",
            "La configuración por área reemplaza el método general sin alterar el origen heredado");
        var inheritedArea = ReglasCocinaAreasImpresion.ResolverConfigEfectivaArea(
            generalCfg,
            new AreaPreparacionSucursalConfig("s1", "barra", "", "", "", "", null));
        check(inheritedArea.MetodoEntrega == "Ambos" && inheritedArea.OrigenImpresion == "Pos",
            "El área conserva el método general cuando está configurada para heredar");
        var areaCfg = new AreaPreparacionSucursalConfig("s1", "barra", "192.168.1.60:9100", "Tcp9100");
        var prodGlobal = new ProductoImpresoraConfig("EPSON-GLOBAL-PROD", "EscPosRaw");
        var prodBranch = new ProductoImpresoraSucursalConfig("EPSON-PARRILLA-S1", "Windows", UsarHerencia: false);
        var prodBranchInherit = new ProductoImpresoraSucursalConfig("", "", UsarHerencia: true);

        var r1 = ReglasCocinaAreasImpresion.ResolverDestinoImpresoraItem(generalCfg, areaCfg, prodGlobal, prodBranch);
        check(r1.Impresora == "EPSON-PARRILLA-S1" && r1.Modo == "Windows" && r1.Origen == "ProductoSucursal",
            "Precedencia 1: impresora individual de producto en sucursal prevalece sobre global, área y general");

        var r2 = ReglasCocinaAreasImpresion.ResolverDestinoImpresoraItem(generalCfg, areaCfg, prodGlobal, null);
        check(r2.Impresora == "EPSON-GLOBAL-PROD" && r2.Modo == "EscPosRaw" && r2.Origen == "ProductoGlobal",
            "Precedencia 2: impresora individual global del producto prevalece sobre área y general");

        var r3 = ReglasCocinaAreasImpresion.ResolverDestinoImpresoraItem(generalCfg, areaCfg, prodGlobal, prodBranchInherit);
        check(r3.Impresora == "192.168.1.60:9100" && r3.Modo == "Tcp9100" && r3.Origen == "Area",
            "Precedencia 3: herencia explícita en sucursal omite global y usa impresora del área");

        var r4 = ReglasCocinaAreasImpresion.ResolverDestinoImpresoraItem(generalCfg, null, null, null);
        check(r4.Impresora == "EPSON-GENERAL" && r4.Modo == "Windows" && r4.Origen == "General",
            "Precedencia 4: sin overrides individuales ni de área, usa impresora general de comandas");

        // Agrupación de ítems de una comanda por destino de impresora
        var mixedComanda = new ImpresionTicketComanda(
            "cmd-mix", 77, "Sucursal 1", "cajero", "Luis", "", DateTime.UtcNow,
            [
                new ImpresionComandaItem("Tacos", 2m, "", [], "", false, "p-tacos"),
                new ImpresionComandaItem("Parrillada", 1m, "", [], "", false, "p-parrilla"),
                new ImpresionComandaItem("Quesadilla", 1m, "", [], "", false, "p-quesa")
            ],
            AreaId: AreaPreparacionConstantes.CocinaGeneralId,
            AreaNombre: "Cocina");

        var lotes = ReglasCocinaAreasImpresion.AgruparComandaPorImpresora(mixedComanda, item =>
            item.ProductoId == "p-parrilla"
                ? new DestinoImpresoraResuelto("EPSON-PARRILLA", "Windows", "ProductoSucursal")
                : new DestinoImpresoraResuelto("EPSON-GENERAL", "Windows", "General"));
        check(lotes.Count == 2
            && lotes[0].Destino.Impresora == "EPSON-GENERAL" && lotes[0].Ticket.Items.Count == 2
            && lotes[1].Destino.Impresora == "EPSON-PARRILLA" && lotes[1].Ticket.Items.Count == 1
            && lotes[1].Ticket.Items[0].Nombre == "Parrillada",
            "AgruparComandaPorImpresora divide una comanda según la impresora individual de cada producto");

        check(ReglasCocinaAreasImpresion.ResumirEstadoComandasEnvio(["Completado", "En proceso"]) == "En proceso"
            && ReglasCocinaAreasImpresion.ResumirEstadoComandasEnvio(["Completado", "Pendiente"]) == "Pendiente"
            && ReglasCocinaAreasImpresion.ResumirEstadoComandasEnvio(["Completado", "Completado"]) == "Completado"
            && ReglasCocinaAreasImpresion.ResumirEstadoComandasEnvio(["Entregada", "Entregada"]) == "Entregada",
            "ResumirEstadoComandasEnvio consolida estados de comandas multi-área de forma determinista");

        // Verificar que ControlOperativoDbContext preserva casing de campos de impresoras y áreas
        var field = typeof(ControlOperativoDbContext).GetField("PreserveStringCasing", BindingFlags.NonPublic | BindingFlags.Static);
        var preserved = field?.GetValue(null) as HashSet<string>;
        check(preserved is not null
            && preserved.Contains("ImpresoraComanda")
            && preserved.Contains("ImpresoraComandaModo")
            && preserved.Contains("Impresora")
            && preserved.Contains("ImpresoraModo")
            && preserved.Contains("AreaPreparacionId"),
            "ControlOperativoDbContext preserva mayúsculas/minúsculas de nombres y modos de impresora");
    }

    public static async Task RunPostgresAsync(string connection)
    {
        if (string.IsNullOrWhiteSpace(connection))
            throw new InvalidOperationException("QA_TEST_CONNECTION es obligatorio.");
        var builder = new Npgsql.NpgsqlConnectionStringBuilder(connection);
        if (string.IsNullOrWhiteSpace(builder.Database) || !builder.Database.EndsWith("_test", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("La prueba --cocina-areas solo puede ejecutarse sobre una base temporal terminada en _test.");

        var options = new DbContextOptionsBuilder<ControlOperativoDbContext>().UseNpgsql(connection).Options;
        ControlOperativoDbContext NewDb() => new(options);

        static void Check(bool cond, string msg)
        {
            if (!cond) throw new Exception("Fallo check CocinaAreas PG: " + msg);
            Console.WriteLine("OK: CocinaAreas PG · " + msg);
        }

        static async Task RejectAsync<TEx>(Func<Task> act, string msg) where TEx : Exception
        {
            try { await act(); }
            catch (TEx) { Console.WriteLine("OK: CocinaAreas PG · " + msg); return; }
            throw new Exception("No se rechazó: " + msg);
        }

        VerificarVentana(Check);
        var tag = Guid.NewGuid().ToString("N")[..6];
        var branchId = $"suc-area-{tag}";
        var adminUid = $"adm-area-{tag}";
        var cashierUid = $"caj-area-{tag}";
        var comboId = $"combo-{tag}";
        var prodTacosId = $"p-tacos-{tag}";
        var prodParrillaId = $"p-parr-{tag}";
        var prodLimonadaId = $"p-lim-{tag}";
        var prodAguaId = $"p-agua-{tag}";
        string barraAreaId = "";
        string cocinaUserUid = "";
        string barraUserUid = "";
        string generalUserUid = "";

        try
        {
            // 1. Seed aislado de sucursal, usuarios, turno, caja y productos
            await using (var db = NewDb())
            {
                var now = DateTime.UtcNow;
                db.Sucursales.Add(Sucursal.Crear(branchId, $"Sucursal Areas {tag}", "SISTEMI QA", "GT", null, true, 0, 0, "turnos", "{}"));
                db.Usuarios.AddRange(
                    new UsuarioCuenta { Uid = adminUid, Username = $"adm_a_{tag}", Role = "admin", SucursalId = branchId, PasswordHash = PasswordHashService.Hash("Admin-Qa-2026!"), CreatedAt = now, UpdatedAt = now },
                    new UsuarioCuenta { Uid = cashierUid, Username = $"caj_a_{tag}", Role = "viewer", SucursalId = branchId, PasswordHash = PasswordHashService.Hash("Caj-Qa-2026!"), CreatedAt = now, UpdatedAt = now });
                db.Productos.AddRange(
                    new Producto { Id = prodTacosId, Codigo = $"TAC-{tag}", CodigoBarras = "", Nombre = $"TACOS AREA {tag}", Unidad = "Unidad", Categoria = "COMIDA", Activo = true, Vendible = true, Tipo = "NoTransformado", PrecioVenta = 25m, CostoUnitario = 8m, RequiereCocina = true, TiempoEstimadoMinutos = 10, UpdatedAt = now },
                    new Producto { Id = prodParrillaId, Codigo = $"PAR-{tag}", CodigoBarras = "", Nombre = $"PARRILLADA AREA {tag}", Unidad = "Unidad", Categoria = "COMIDA", Activo = true, Vendible = true, Tipo = "NoTransformado", PrecioVenta = 65m, CostoUnitario = 20m, RequiereCocina = true, TiempoEstimadoMinutos = 18, UpdatedAt = now },
                    new Producto { Id = prodLimonadaId, Codigo = $"LIM-{tag}", CodigoBarras = "", Nombre = $"LIMONADA BARRA {tag}", Unidad = "Unidad", Categoria = "BEBIDAS", Activo = true, Vendible = true, Tipo = "NoTransformado", PrecioVenta = 15m, CostoUnitario = 3m, RequiereCocina = false, UpdatedAt = now },
                    new Producto { Id = prodAguaId, Codigo = $"AGU-{tag}", CodigoBarras = "", Nombre = $"AGUA DIRECTA {tag}", Unidad = "Unidad", Categoria = "BEBIDAS", Activo = true, Vendible = true, Tipo = "NoTransformado", PrecioVenta = 8m, CostoUnitario = 2m, RequiereCocina = false, UpdatedAt = now });
                await db.SaveChangesAsync();

                db.ExistenciasInventario.AddRange(
                    new InventarioExistencia { SucursalId = branchId, ProductoId = prodTacosId, Cantidad = 20m, UpdatedAt = now },
                    new InventarioExistencia { SucursalId = branchId, ProductoId = prodParrillaId, Cantidad = 20m, UpdatedAt = now },
                    new InventarioExistencia { SucursalId = branchId, ProductoId = prodLimonadaId, Cantidad = 20m, UpdatedAt = now },
                    new InventarioExistencia { SucursalId = branchId, ProductoId = prodAguaId, Cantidad = 20m, UpdatedAt = now });
                await db.SaveChangesAsync();

                var turnoId = await db.TurnosCaja.AsNoTracking().Select(t => t.Id).FirstOrDefaultAsync();
                if (string.IsNullOrEmpty(turnoId))
                {
                    turnoId = $"turno-{tag}";
                    db.TurnosCaja.Add(new TurnoCaja { Id = turnoId, Nombre = "Día", Orden = 1, Activo = true });
                    await db.SaveChangesAsync();
                }
                var cashboxId=$"qa-cocina-caja-{tag}";
                db.CajasFisicas.Add(new CajaFisica{Id=cashboxId,SucursalId=branchId,Nombre=$"Caja Cocina {tag}",Terminal=$"COC-{tag}",Activa=true,CreatedAt=DateTime.UtcNow,UpdatedAt=DateTime.UtcNow});
                await db.SaveChangesAsync();
                await new CajaRepository(db).AbrirAsync(CajaArqueoFixture.Apertura(FechaOperativa.Hoy, branchId, turnoId, cashboxId, 100m), cashierUid, $"caj_a_{tag}", "viewer", "127.0.0.1", default);
            }

            // 2. Configurar impresora general + crear área "Barra de preparación" con su impresora propia + impresora individual en Parrillada
            await using (var db = NewDb())
            {
                var cocinaRepo = new CocinaConfiguracionRepository(db);
                await cocinaRepo.GuardarCocinaAsync(branchId, true, "Ambos", "EPSON-GENERAL-QA", "Windows", "Pos", default);

                var barra = await cocinaRepo.GuardarAreaAsync(
                    new GuardarAreaPreparacionDatos(null, $"Barra de preparación {tag}", "Bebidas y licuados", 20, true, "192.168.10.60:9100", "Tcp9100", "Ambos", "Pos", true),
                    branchId, adminUid, $"adm_a_{tag}", "admin", "127.0.0.1", default);
                barraAreaId = barra.Id;
                Check(!string.IsNullOrEmpty(barraAreaId) && barra.Nombre == $"Barra de preparación {tag}" && barra.ImpresoraSucursal == "192.168.10.60:9100",
                    "Crea área 'Barra de preparación' preservando texto e impresora propia de sucursal");

                // Protege desactivación del área predeterminada Cocina
                await RejectAsync<InvalidOperationException>(
                    () => cocinaRepo.CambiarEstadoAreaAsync(AreaPreparacionConstantes.CocinaGeneralId, false, adminUid, $"adm_a_{tag}", "admin", "127.0.0.1", default),
                    "Impide desactivar el área predeterminada Cocina");

                // Parrillada: área Cocina, pero con impresora individual por producto en sucursal
                await cocinaRepo.GuardarEnrutamientoProductoAsync(branchId, prodParrillaId,
                    new GuardarEnrutamientoProductoDatos(true, AreaPreparacionConstantes.CocinaGeneralId, "EPSON-PARRILLA-QA", "Windows", UsarHerencia: false),
                    adminUid, $"adm_a_{tag}", "admin", "127.0.0.1", default);

                // Limonada: área Barra de preparación (hereda impresora del área Barra)
                await cocinaRepo.GuardarEnrutamientoProductoAsync(branchId, prodLimonadaId,
                    new GuardarEnrutamientoProductoDatos(true, barraAreaId, "", "", UsarHerencia: true),
                    adminUid, $"adm_a_{tag}", "admin", "127.0.0.1", default);

                var routing = await cocinaRepo.ListarEnrutamientoProductosAsync(branchId, default);
                var rTacos = routing.Single(x => x.Id == prodTacosId);
                var rParr = routing.Single(x => x.Id == prodParrillaId);
                var rLim = routing.Single(x => x.Id == prodLimonadaId);
                Check(rTacos.DestinoEfectivo.Impresora == "EPSON-GENERAL-QA" && rTacos.DestinoEfectivo.Origen == "General"
                    && rParr.DestinoEfectivo.Impresora == "EPSON-PARRILLA-QA" && rParr.DestinoEfectivo.Origen == "ProductoSucursal"
                    && rLim.AreaId == barraAreaId && rLim.DestinoEfectivo.Impresora == "192.168.10.60:9100" && rLim.DestinoEfectivo.Origen == "Area",
                    "Enrutamiento por producto resuelve General (Tacos), Producto individual (Parrillada) y Área Barra (Limonada)");
            }

            // 3. Crear usuarios con rol 'cocina' asignados a Cocina, Barra y Todas las áreas
            await using (var db = NewDb())
            {
                var usersRepo = new UsuariosRepository(db);
                var uCocina = await usersRepo.CrearAsync(new UsuarioCrear($"u_coc_{tag}", "cocina", branchId, false, "Cocina-Qa-2026!", false, AreaPreparacionConstantes.CocinaGeneralId), adminUid, default);
                var uBarra = await usersRepo.CrearAsync(new UsuarioCrear($"u_bar_{tag}", "cocina", branchId, false, "Barra-Qa-2026!", false, barraAreaId), adminUid, default);
                var uGeneral = await usersRepo.CrearAsync(new UsuarioCrear($"u_all_{tag}", "cocina", branchId, false, "AllAreas-Qa-2026!", false, null), adminUid, default);
                cocinaUserUid = uCocina.Uid;
                barraUserUid = uBarra.Uid;
                generalUserUid = uGeneral.Uid;

                var auth = new AccesoLegacyPostgres(db);
                var loginBarra = await auth.AutenticarAsync($"u_bar_{tag}", "Barra-Qa-2026!", default);
                Check(uCocina.AreaPreparacionId == AreaPreparacionConstantes.CocinaGeneralId
                    && uBarra.AreaPreparacionId == barraAreaId && uBarra.AreaPreparacionNombre == $"Barra de preparación {tag}"
                    && uGeneral.AreaPreparacionId is null
                    && loginBarra is not null && loginBarra.AreaPreparacionId == barraAreaId,
                    "Usuarios de cocina guardan, listan y autentican con su área asignada (Cocina, Barra o Todas)");
            }

            // 4. Venta directa POS con los 4 productos -> 2 comandas (Cocina + Barra) y 3 lotes de impresión distintos
            string saleId;
            string cocinaComandaId;
            string barraComandaId;
            var saleOperationId = Guid.NewGuid().ToString();
            var rejectedOperationId = Guid.NewGuid().ToString();
            await using (var db = NewDb())
            {
                var comandasAntes = await db.Database.SqlQuery<long>($"SELECT COUNT(*)::bigint AS \"Value\" FROM comandas").SingleAsync();
                await RejectAsync<InvalidOperationException>(
                    () => new PosRepository(db).RegistrarVentaAsync(new NuevaPosVenta(
                        rejectedOperationId, "Efectivo", 0m, "Cliente Mixto",
                        [
                            new PosVentaLineaSolicitud(prodTacosId, 2m, 25m),
                            new PosVentaLineaSolicitud(prodParrillaId, 1m, 65m),
                            new PosVentaLineaSolicitud(prodLimonadaId, 1m, 15m),
                            new PosVentaLineaSolicitud(prodAguaId, 1m, 8m)
                        ], ModalidadConsumo: "ParaLlevar"),
                        cashierUid, $"caj_a_{tag}", "viewer", branchId, "127.0.0.1", default),
                    "Rechaza pago insuficiente del pedido para llevar");
                Check(!await db.PosVentas.AnyAsync(v => v.OperacionId == rejectedOperationId)
                    && await db.Database.SqlQuery<long>($"SELECT COUNT(*)::bigint AS \"Value\" FROM comandas").SingleAsync() == comandasAntes,
                    "Pago rechazado para llevar no guarda venta ni comanda");
            }
            await using (var db = NewDb())
            {
                var pos = new PosRepository(db);
                var sale = await pos.RegistrarVentaAsync(new NuevaPosVenta(
                    saleOperationId, "PedidosYa", 0m, "Cliente Mixto",
                    [
                        new PosVentaLineaSolicitud(prodTacosId, 2m, 25m),
                        new PosVentaLineaSolicitud(prodParrillaId, 1m, 65m),
                        new PosVentaLineaSolicitud(prodLimonadaId, 1m, 15m),
                        new PosVentaLineaSolicitud(prodAguaId, 1m, 8m)
                    ],
                    ModalidadConsumo: "ParaLlevar", OrigenPedido: "PedidosYa"),
                    cashierUid, $"caj_a_{tag}", "viewer", branchId, "127.0.0.1", default);
                saleId = sale.Id;
                Check(sale.Total == 138m, "Venta directa POS con productos multi-área conserva total exacto (Q 138.00)");
                Check(sale.ModalidadPedido == "PedidosYa" && await db.PosVentas.Where(v => v.Id == sale.Id)
                    .Select(v => v.OrigenPedido).SingleAsync() == "PedidosYa", "El origen de plataforma se conserva en la venta");

                var cocinaRepo = new CocinaConfiguracionRepository(db);
                var comandas = await cocinaRepo.ObtenerComandasParaImpresionAsync(saleId, porVentaId: true, porEnvioMesaId: false, branchId, default);
                Check(comandas.Count == 2, "Venta directa genera exactamente 2 comandas independientes (Cocina y Barra) y omite Agua directa");
                Check(comandas.All(c => c.ModalidadPedido == "PedidosYa")
                    && (await cocinaRepo.ObtenerVentaParaImpresionAsync(saleId, branchId, default))?.ModalidadPedido == "PedidosYa",
                    "Comandas y comprobante recuperan el origen guardado");

                var cmdCocina = comandas.Single(c => c.AreaId == AreaPreparacionConstantes.CocinaGeneralId);
                var cmdBarra = comandas.Single(c => c.AreaId == barraAreaId);
                cocinaComandaId = cmdCocina.ComandaId;
                barraComandaId = cmdBarra.ComandaId;
                Check(cmdCocina.Items.Count == 2 && cmdBarra.Items.Count == 1 && cmdBarra.Items[0].Nombre.StartsWith("LIMONADA"),
                    "Cada comanda contiene exclusivamente los productos de su área");

                // Probar despacho de impresión con servicio de impresora simulado (sin hardware físico)
                var fakePrinter = new FakePrinterService();
                var dispatcher = new DespacharImpresionComandas(cocinaRepo, fakePrinter);
                var despacho = await dispatcher.ImprimirDeVentaAsync(saleId, branchId, soloSiAutoDesdePos: true, default);
                Check(despacho is not null && despacho.Impresa && fakePrinter.Sent.Count == 3
                    && fakePrinter.Sent.Any(s => s.Printer == "EPSON-GENERAL-QA" && s.Mode == "Windows" && s.Ticket.Items.Count == 1 && s.Ticket.Items[0].ProductoId == prodTacosId)
                    && fakePrinter.Sent.Any(s => s.Printer == "EPSON-PARRILLA-QA" && s.Mode == "Windows" && s.Ticket.Items.Count == 1 && s.Ticket.Items[0].ProductoId == prodParrillaId)
                    && fakePrinter.Sent.Any(s => s.Printer == "192.168.10.60:9100" && s.Mode == "Tcp9100" && s.Ticket.Items.Count == 1 && s.Ticket.Items[0].ProductoId == prodLimonadaId),
                    "DespacharImpresionComandas envía 3 tickets exactos: Tacos→General, Parrillada→Impresora individual, Limonada→Impresora Barra");
            }

            // Reintentar el mismo cobro debe recuperar la venta ya registrada sin volver a
            // descontar inventario ni crear una segunda comanda de preparación.
            await using (var db = NewDb())
            {
                var replay = await new PosRepository(db).RegistrarVentaAsync(new NuevaPosVenta(
                    saleOperationId, "PedidosYa", 0m, "Cliente Mixto",
                    [
                        new PosVentaLineaSolicitud(prodTacosId, 2m, 25m),
                        new PosVentaLineaSolicitud(prodParrillaId, 1m, 65m),
                        new PosVentaLineaSolicitud(prodLimonadaId, 1m, 15m),
                        new PosVentaLineaSolicitud(prodAguaId, 1m, 8m)
                    ], ModalidadConsumo: "ParaLlevar", OrigenPedido: "PedidosYa"),
                    cashierUid, $"caj_a_{tag}", "viewer", branchId, "127.0.0.1", default);
                var persistedComandas = await new CocinaConfiguracionRepository(db)
                    .ObtenerComandasParaImpresionAsync(saleId, porVentaId: true, porEnvioMesaId: false, branchId, default);
                Check(replay.Repetida && replay.Id == saleId && persistedComandas.Count == 2
                    && await db.PosVentas.CountAsync(v => v.OperacionId == saleOperationId) == 1,
                    "Reintento de cobro para llevar devuelve la venta existente sin duplicar comandas ni registros");
            }

            // 5. Aislamiento en CocinaController: usuario de Barra solo ve y modifica su área; no puede tocar comandas de Cocina
            await using (var db = NewDb())
            {
                CocinaController MakeController(string uid, string username)
                {
                    var cocinaRepo = new CocinaConfiguracionRepository(db);
                    var dispatcher = new DespacharImpresionComandas(cocinaRepo, new FakePrinterService());
                    var claims = new List<Claim>
                    {
                        new(ClaimTypes.NameIdentifier, uid),
                        new(ClaimTypes.Name, username),
                        new(ClaimTypes.Role, "cocina"),
                        new("sucursal_id", branchId),
                        new("empresa_id", "empresa-principal")
                    };
                    return new CocinaController(db, cocinaRepo, dispatcher)
                    {
                        ControllerContext = new ControllerContext
                        {
                            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "qa")) }
                        }
                    };
                }

                var barraCtrl = MakeController(barraUserUid, $"u_bar_{tag}");
                var configCtrl = new HistorialComandasConfiguracionController(db)
                {
                    TempData = new TempDataDictionary(new DefaultHttpContext(), new TempDataPrueba()),
                    ControllerContext = new ControllerContext
                    {
                        HttpContext = new DefaultHttpContext
                        {
                            User = new ClaimsPrincipal(new ClaimsIdentity([
                                new Claim(ClaimTypes.NameIdentifier, adminUid), new Claim(ClaimTypes.Role, "admin"),
                                new Claim("sucursal_id", branchId), new Claim("empresa_id", "empresa-principal")
                            ], "qa"))
                        }
                    }
                };
                var guardada = await configCtrl.EditarConfiguracion(branchId, "Horas", 12, 30, default);
                var configHistorial = await new ControlOperativo.Web.Services.HistorialComandasService(db).ConfigAsync(branchId, default);
                Check(guardada is RedirectToActionResult && configHistorial.Periodo == "Horas"
                    && configHistorial.Horas == 12 && configHistorial.ConservacionDias == 30
                    && await configCtrl.EditarConfiguracion("otra-sucursal", "Dia", 24, null, default) is ForbidResult,
                    "Configuración de periodo y conservación persiste por sucursal y rechaza otra sucursal");
                var barraData = (JsonResult)await barraCtrl.Datos(default);
                var barraJson = System.Text.Json.JsonSerializer.Serialize(barraData.Value);
                Check(barraJson.Contains(barraComandaId) && !barraJson.Contains(cocinaComandaId),
                    "Usuario de Barra solo consulta comandas de Barra de preparación");

                var forbiddenChange = await barraCtrl.Cambiar(cocinaComandaId, new CocinaController.CambioEstado("En proceso"), default);
                Check(forbiddenChange is ConflictObjectResult, "Usuario de Barra no puede cambiar estado de una comanda de Cocina");

                var allowedChange = await barraCtrl.Cambiar(barraComandaId, new CocinaController.CambioEstado("En proceso"), default);
                Check(allowedChange is OkObjectResult, "Usuario de Barra puede avanzar su propia comanda de Barra");
                var allCtrl = MakeController(generalUserUid, $"u_all_{tag}");
                var allData = (JsonResult)await allCtrl.Datos(default);
                var allJson = System.Text.Json.JsonSerializer.Serialize(allData.Value);
                Check(allJson.Contains(barraComandaId) && allJson.Contains(cocinaComandaId),
                    "Usuario con 'Todas las áreas' visualiza comandas de Cocina y de Barra");

                var take = await allCtrl.Cambiar(cocinaComandaId, new CocinaController.CambioEstado("En proceso"), default);
                var ready = await allCtrl.Cambiar(cocinaComandaId, new CocinaController.CambioEstado("Listo para entregar"), default);
                var duplicateReady = await allCtrl.Cambiar(cocinaComandaId, new CocinaController.CambioEstado("Listo para entregar"), default);
                var completed = await db.Database.SqlQuery<string>($"SELECT estado AS \"Value\" FROM comandas WHERE id = {cocinaComandaId}").SingleAsync();
                var readyEvent = await db.Database.SqlQuery<bool>($"SELECT EXISTS (SELECT 1 FROM comanda_eventos WHERE comanda_id = {cocinaComandaId} AND actor_uid = {generalUserUid} AND estado_nuevo = 'Listo para entregar') AS \"Value\"").SingleAsync();
                Check(take is OkObjectResult && ready is OkObjectResult && completed == "Listo para entregar" && readyEvent,
                    "Cocina registra la preparación lista con su responsable");
                Check(duplicateReady is ConflictObjectResult,
                    "Cocina bloquea cambios repetidos de una comanda");
                var historyService = new ControlOperativo.Web.Services.HistorialComandasService(db);
                var historyQuery = new ControlOperativo.Web.Models.HistorialConsulta("empresa-principal", branchId);
                var beforeDelivery = (await historyService.ConsultarAsync(historyQuery, default)).Single(c => c.Id == cocinaComandaId);
                var barBeforeReady = (await historyService.ConsultarAsync(historyQuery, default)).Single(c => c.Id == barraComandaId);
                Check(beforeDelivery.Enviada.HasValue && beforeDelivery.Lista >= beforeDelivery.Enviada
                    && beforeDelivery.DuracionSegundos.HasValue && beforeDelivery.Entregada is null
                    && barBeforeReady.Enviada.HasValue && barBeforeReady.Lista is null && barBeforeReady.DuracionSegundos is null,
                    "Envío y preparación se consultan por estación, antes de la entrega");
                var timestampsMatchEvents = await db.Database.SqlQuery<bool>($"""
                    SELECT EXISTS (SELECT 1 FROM comanda_traza t JOIN comanda_eventos e ON e.id=t.evento_origen_id
                        WHERE t.comanda_id={cocinaComandaId} AND t.tipo='Enviada' AND e.estado_anterior IS NULL
                          AND e.estado_nuevo='Pendiente' AND t.ocurrido_at=e.created_at)
                      AND EXISTS (SELECT 1 FROM comanda_traza t JOIN comanda_eventos e ON e.id=t.evento_origen_id
                        WHERE t.comanda_id={cocinaComandaId} AND t.tipo='Lista' AND e.estado_nuevo='Listo para entregar'
                          AND t.ocurrido_at=e.created_at) AS "Value"
                    """).SingleAsync();
                Check(timestampsMatchEvents, "Las horas proceden de los eventos de envío y preparación registrados");
                var readyHistory = (JsonResult)await allCtrl.Datos(default, historial: true, estado: "Listo para entregar", producto: "tacos");
                using (var json = System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(
                    readyHistory.Value, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))))
                {
                    var order = json.RootElement.GetProperty("orders").EnumerateArray()
                        .Single(o => o.GetProperty("id").GetString() == cocinaComandaId);
                    Check(order.GetProperty("enviadaAt").GetDateTime() == beforeDelivery.Enviada
                        && order.GetProperty("listaAt").GetDateTime() == beforeDelivery.Lista
                        && order.GetProperty("duracionSegundos").GetInt64() == beforeDelivery.DuracionSegundos,
                        "El historial filtrado por producto y estado entrega las marcas y duración a la pantalla");
                }
                var posDelivery = new PosComandasController(db)
                {
                    ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext
                    {
                        User = new ClaimsPrincipal(new ClaimsIdentity([
                            new Claim(ClaimTypes.NameIdentifier, cashierUid), new Claim(ClaimTypes.Role, "viewer"),
                            new Claim("sucursal_id", branchId)
                        ], "qa"))
                    } }
                };
                Check(await posDelivery.Entregar(cocinaComandaId, default) is OkObjectResult,
                    "Caja confirma la entrega de una comanda lista");
                var afterDelivery = (await historyService.ConsultarAsync(historyQuery, default)).Single(c => c.Id == cocinaComandaId);
                Check(afterDelivery.Enviada == beforeDelivery.Enviada && afterDelivery.Lista == beforeDelivery.Lista
                    && afterDelivery.DuracionSegundos == beforeDelivery.DuracionSegundos && afterDelivery.Entregada.HasValue,
                    "La entrega conserva los horarios originales y la duración de preparación");
                var historial = new HistorialComandasController(db)
                {
                    ControllerContext = new ControllerContext
                    {
                        HttpContext = new DefaultHttpContext
                        {
                            User = new ClaimsPrincipal(new ClaimsIdentity([
                                new Claim(ClaimTypes.Role, "admin"), new Claim("sucursal_id", branchId),
                                new Claim("empresa_id", "empresa-principal")
                            ], "qa"))
                        }
                    }
                };
                var historialResult = (ViewResult)await historial.Index(null, null, null, null, null,
                    "Completado", $"u_all_{tag}", 1, cocinaComandaId);
                var historialModel = (ControlOperativo.Web.Models.HistorialComandasModel)historialResult.Model!;
                Check(historialModel.Seleccionada?.Id == cocinaComandaId
                    && historialModel.Eventos.Any(e => e.Tipo == "Lista" && e.Usuario == $"u_all_{tag}")
                    && historialModel.Eventos.Any(e => e.Tipo == "Entregada" && e.Usuario == $"caj_a_{tag}")
                    && historialModel.Eventos.Any(e => e.Tipo == "Enviada")
                    && !historialModel.Eventos.Any(e => e.Tipo == "Recibida"),
                    "Historial administrativo conserva entrega, usuario y ausencia de recepción no confirmada");
                var completedData = (JsonResult)await allCtrl.Datos(default, historial: true);
                var barraHistorial = (JsonResult)await barraCtrl.Datos(default, historial: true);
                var activas = (JsonResult)await allCtrl.Datos(default);
                Check(!System.Text.Json.JsonSerializer.Serialize(barraHistorial.Value).Contains(cocinaComandaId)
                    && !System.Text.Json.JsonSerializer.Serialize(activas.Value).Contains(cocinaComandaId),
                    "La entrega de Cocina queda fuera del historial de Barra y del tablero activo");
                var completedJson = System.Text.Json.JsonSerializer.Serialize(completedData.Value);
                Check(completedJson.Contains(cocinaComandaId) && completedJson.Contains("Completado"),
                    "La comanda completada permanece en el historial sin volver a las columnas activas");

                // Desactivar Barra bloqueado mientras tiene comanda activa
                var cocinaRepo = new CocinaConfiguracionRepository(db);
                await RejectAsync<InvalidOperationException>(
                    () => cocinaRepo.CambiarEstadoAreaAsync(barraAreaId, false, adminUid, $"adm_a_{tag}", "admin", "127.0.0.1", default),
                    "Impide desactivar área con comandas activas sin completar");
                Check(await barraCtrl.Cambiar(barraComandaId, new CocinaController.CambioEstado("Listo para entregar"), default) is OkObjectResult,
                    "Barra confirma su propia preparación");
                var barReady = (await historyService.ConsultarAsync(historyQuery, default)).Single(c => c.Id == barraComandaId);
                Check(barReady.Enviada == barBeforeReady.Enviada && barReady.Lista.HasValue
                    && barReady.DuracionSegundos.HasValue && barReady.Entregada is null,
                    "Barra conserva sus horarios independientes antes de la entrega");
            }

            // 6. Envío en Mesas con productos de Cocina + Barra -> 2 comandas vinculadas al envío, cancelación selectiva y espera hasta entrega
            await using (var db = NewDb())
            {
                var mesasRepo = new MesasRepository(db, new PosRepository(db));
                var zona = await mesasRepo.CrearZonaAsync(branchId, new GuardarZonaMesaSolicitud("Salón Areas", 1, true), adminUid, $"adm_a_{tag}", "admin", "127.0.0.1", default);
                await mesasRepo.GuardarConfiguracionAsync(branchId, new GuardarMesaConfiguracionSolicitud(true, "Lista", zona.Id), adminUid, $"adm_a_{tag}", "admin", "127.0.0.1", default);
                var mesa = await mesasRepo.CrearMesaAsync(branchId, new CrearMesaSolicitud(zona.Id, "MA1", "Mesa Area 1", 4, "Cuadrada", 1), adminUid, $"adm_a_{tag}", "admin", "127.0.0.1", default);
                var cuenta = await mesasRepo.AbrirCuentaAsync(branchId, new AbrirCuentaMesaSolicitud(mesa.Id, "", "Mesa Mix", "CF", $"open-a-{tag}"), cashierUid, $"caj_a_{tag}", "viewer", "127.0.0.1", default);
                cuenta = await mesasRepo.GuardarPendientesAsync(branchId, cuenta.Id, new GuardarPendientesCuentaSolicitud(
                    cuenta.Version, "", "Mesa Mix", "CF", [
                        new CuentaMesaItemBorradorSolicitud(prodTacosId, 1m, 25m),
                        new CuentaMesaItemBorradorSolicitud(prodLimonadaId, 1m, 15m),
                        new CuentaMesaItemBorradorSolicitud(prodAguaId, 1m, 8m)
                    ]), cashierUid, $"caj_a_{tag}", "viewer", "127.0.0.1", default);

                var envRes = await mesasRepo.EnviarPedidoAsync(branchId, cuenta.Id,
                    new EnviarPedidoMesaSolicitud(cuenta.Version, "Mesa multi-área", "", true, $"send-a-{tag}"),
                    cashierUid, $"caj_a_{tag}", "viewer", "127.0.0.1", default);
                Check(envRes.ComandaIds is { Count: 2 } && envRes.Envio.Comandas is { Count: 2 },
                    "Envío de mesa multi-área genera 2 comandas separadas (Cocina y Barra) vinculadas al envío");

                // Cancelar Tacos (de Cocina) cancela la comanda de Cocina sin afectar la comanda de Barra
                var tacosItem = envRes.Cuenta.Items.Single(i => i.ProductoId == prodTacosId);
                var afterCancel = await mesasRepo.CancelarItemEnviadoAsync(branchId, cuenta.Id,
                    new CancelarItemMesaSolicitud(tacosItem.Id, envRes.Cuenta.Version, true, "Cliente cambió de opinión",
                        new PosAutorizacionSolicitud($"adm_a_{tag}", "Admin-Qa-2026!", "Cancelación QA"), $"canc-a-{tag}"),
                    cashierUid, $"caj_a_{tag}", "viewer", "127.0.0.1", default);
                var envAfter = afterCancel.Envios.Single(e => e.Id == envRes.Envio.Id);
                Check(envAfter.Comandas!.Single(c => c.AreaId == AreaPreparacionConstantes.CocinaGeneralId).Estado == "Cancelado"
                    && envAfter.Comandas!.Single(c => c.AreaId == barraAreaId).Estado == "Pendiente",
                    "Cancelar ítem de Cocina en mesa cancela solo la comanda de Cocina y preserva intacta la de Barra");

                var primeraId = envRes.Envio.Comandas!.Single(c => c.AreaId == AreaPreparacionConstantes.CocinaGeneralId).ComandaId;
                var updated = await mesasRepo.GuardarPendientesAsync(branchId, cuenta.Id, new GuardarPendientesCuentaSolicitud(
                    afterCancel.Version, "", "Mesa Mix", "CF", [new CuentaMesaItemBorradorSolicitud(prodTacosId, 1m, 25m)]),
                    cashierUid, $"caj_a_{tag}", "viewer", "127.0.0.1", default);
                var second = await mesasRepo.EnviarPedidoAsync(branchId, cuenta.Id,
                    new EnviarPedidoMesaSolicitud(updated.Version, "Segunda ronda", "", true, $"send-b-{tag}"),
                    cashierUid, $"caj_a_{tag}", "viewer", "127.0.0.1", default);
                var historyService = new ControlOperativo.Web.Services.HistorialComandasService(db);
                var rows = await historyService.ConsultarAsync(new("empresa-principal", branchId), default);
                var firstTrace = rows.Single(c => c.Id == primeraId);
                var secondTrace = rows.Single(c => c.Id == second.ComandaId);
                Check(firstTrace.Enviada.HasValue && secondTrace.Enviada > firstTrace.Enviada
                    && firstTrace.Lista is null && secondTrace.Lista is null,
                    "Cada envío adicional de la misma mesa conserva su hora de envío");

                var legacyId = Guid.NewGuid().ToString();
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO comandas (id,cuenta_mesa_id,sucursal_id,area_preparacion_id,estado)
                    VALUES ({legacyId},{cuenta.Id},{branchId},{AreaPreparacionConstantes.CocinaGeneralId},'Entregada');
                    INSERT INTO comanda_eventos (comanda_id,estado_anterior,estado_nuevo)
                    VALUES ({legacyId},NULL,'Pendiente'), ({legacyId},'En proceso','Listo para entregar'),
                           ({legacyId},'Listo para entregar','Entregada')
                    """);
                var legacy = (await historyService.ConsultarAsync(new("empresa-principal", branchId), default)).Single(c => c.Id == legacyId);
                var legacyEvents = await historyService.EventosAsync(legacyId, default);
                Check(legacy.Enviada is null && legacy.Lista.HasValue && legacy.Entregada.HasValue && legacy.DuracionSegundos is null
                    && legacyEvents.Single(e => e.Tipo == "Enviada").Fecha is null,
                    "Un registro antiguo sin hora fiable de envío conserva los eventos sin inventar la duración");

                var legacyMesaId = Guid.NewGuid().ToString();
                var legacySendTime = new DateTime(2026, 1, 15, 18, 30, 0, DateTimeKind.Utc);
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO comandas (id,cuenta_mesa_id,sucursal_id,area_preparacion_id,estado)
                    VALUES ({legacyMesaId},{cuenta.Id},{branchId},{AreaPreparacionConstantes.CocinaGeneralId},'Pendiente');
                    INSERT INTO comanda_eventos (comanda_id,estado_nuevo,detalle,created_at)
                    VALUES ({legacyMesaId},'Pendiente',jsonb_build_object('envioNumero',3),{legacySendTime})
                    """);
                var legacyMesa = (await historyService.ConsultarAsync(new("empresa-principal", branchId), default)).Single(c => c.Id == legacyMesaId);
                Check(legacyMesa.Enviada == legacySendTime && legacyMesa.Lista is null,
                    "Los envíos históricos de mesa identificados conservan su hora registrada");
            }

            await using (var db = NewDb())
            {
                db.Productos.Add(new Producto { Id = comboId, Codigo = comboId, CodigoBarras = "", Nombre = comboId, Unidad = "Unidad",
                    Categoria = "COMIDA", Activo = true, Vendible = true, Tipo = "Transformado", PrecioVenta = 50m,
                    RequiereCocina = true, UpdatedAt = DateTime.UtcNow });
                var limonada = await db.Productos.FindAsync(prodLimonadaId);
                limonada!.PresentacionNombre = "Pichel";
                var agua = await db.Productos.FindAsync(prodAguaId);
                agua!.PresentacionNombre = "Vaso";
                await db.SaveChangesAsync();
                await new RecetasRepository(db).GuardarAsync(new GuardarReceta(prodLimonadaId, 1m, "venta", true, [],
                    [new IngredienteRecetaEntrada(prodAguaId, 2m)]), adminUid, $"adm_a_{tag}", "admin", null, default);
                db.ChangeTracker.Clear();
                foreach (var mixto in new[] { false, true })
                {
                    var antes = await db.ExistenciasInventario.AsNoTracking().SingleAsync(x => x.ProductoId == prodTacosId && x.SucursalId == branchId);
                    var stockBebida = await db.ExistenciasInventario.AsNoTracking().SingleAsync(x => x.ProductoId == prodAguaId && x.SucursalId == branchId);
                    var partes = new List<IngredienteRecetaEntrada> { new(prodTacosId, 2m, DestinoCombo: "auto") };
                    if (mixto)
                    {
                        partes.Add(new(prodLimonadaId, 1m, DestinoCombo: "auto"));
                        partes.Add(new(prodAguaId, 2m, DestinoCombo: barraAreaId));
                    }
                    await new RecetasRepository(db).GuardarAsync(new GuardarReceta(comboId, 1m, "venta", true, [], partes),
                        adminUid, $"adm_a_{tag}", "admin", null, default);
                    db.ChangeTracker.Clear();
                    var venta = await new PosRepository(db).RegistrarVentaAsync(new NuevaPosVenta(
                        Guid.NewGuid().ToString(), "Efectivo", 100m, "QA", [new PosVentaLineaSolicitud(comboId, 2m, 50m)],
                        ModalidadConsumo: "ParaLlevar"), cashierUid, $"caj_a_{tag}", "viewer", branchId, null, default);
                    var tickets = await new CocinaConfiguracionRepository(db).ObtenerComandasParaImpresionAsync(
                        venta.Id, true, false, branchId, default);
                    var despues = await db.ExistenciasInventario.AsNoTracking().SingleAsync(x => x.ProductoId == prodTacosId && x.SucursalId == branchId);
                    Check(antes.Cantidad - despues.Cantidad == 4m && await db.PosVentaItems.CountAsync(x => x.VentaId == venta.Id) == 1,
                        "Una sola línea de venta y consumo exacto de tacos");
                    Check(venta.Total == 100m && tickets.Count == (mixto ? 2 : 1)
                        && tickets.SelectMany(t => t.Items).Single(i => i.ProductoId == prodTacosId).Cantidad == 4m,
                        "Dos combos conservan un precio y multiplican sus componentes");
                    if (mixto)
                    {
                        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE comandas SET estado='Listo para entregar' WHERE venta_id={venta.Id} AND area_preparacion_id={AreaPreparacionConstantes.CocinaGeneralId}");
                        var parcial = await db.Database.SqlQuery<string>($"""
                            SELECT DISTINCT ec.estado AS "Value" FROM estado_preparacion_combo ec
                            JOIN comanda_items i ON i.combo_ref=ec.combo_ref JOIN comandas c ON c.id=i.comanda_id
                            WHERE c.venta_id={venta.Id}
                            """).SingleAsync();
                        Check(parcial == "En preparación", "Cocina lista no completa el combo de barra pendiente");
                        var saldo = await db.ExistenciasInventario.AsNoTracking().SingleAsync(x => x.ProductoId == prodAguaId && x.SucursalId == branchId);
                        Check(stockBebida.Cantidad - saldo.Cantidad == 8m, "Consumo de receta del pichel y vasos sin duplicar inventario");
                        var bebidas = tickets.Single(t => t.AreaId == barraAreaId).Items;
                        Check(bebidas.Single(i => i.Nombre.Contains("Pichel")).Cantidad == 2m &&
                              bebidas.Single(i => i.Nombre.Contains("Vaso")).Cantidad == 4m, "Barra recibe picheles y vasos");
                    }
                }
            }
            await using (var db = NewDb())
            {
                var mesasRepo = new MesasRepository(db, new PosRepository(db));
                var zona = await mesasRepo.CrearZonaAsync(branchId, new GuardarZonaMesaSolicitud("Salón Combo", 1, true), adminUid, $"adm_a_{tag}", "admin", "127.0.0.1", default);
                await mesasRepo.GuardarConfiguracionAsync(branchId, new GuardarMesaConfiguracionSolicitud(true, "Lista", zona.Id), adminUid, $"adm_a_{tag}", "admin", "127.0.0.1", default);
                var mesa = await mesasRepo.CrearMesaAsync(branchId, new CrearMesaSolicitud(zona.Id, "MC2", "Mesa Combo", 4, "Cuadrada", 1), adminUid, $"adm_a_{tag}", "admin", "127.0.0.1", default);
                var cuenta = await mesasRepo.AbrirCuentaAsync(branchId, new AbrirCuentaMesaSolicitud(mesa.Id, "", "Mesa Mix", "CF", $"open-combo-{tag}"), cashierUid, $"caj_a_{tag}", "viewer", "127.0.0.1", default);
                cuenta = await mesasRepo.GuardarPendientesAsync(branchId, cuenta.Id, new GuardarPendientesCuentaSolicitud(
                    cuenta.Version, "", "Mesa Mix", "CF", [
                        new CuentaMesaItemBorradorSolicitud(comboId, 1m, 50m)
                    ]), cashierUid, $"caj_a_{tag}", "viewer", "127.0.0.1", default);

                var envRes = await mesasRepo.EnviarPedidoAsync(branchId, cuenta.Id,
                    new EnviarPedidoMesaSolicitud(cuenta.Version, "Mesa multi-área", "", true, $"send-combo-{tag}"),
                    cashierUid, $"caj_a_{tag}", "viewer", "127.0.0.1", default);
                Check(envRes.ComandaIds is { Count: 2 } && envRes.Envio.Comandas is { Count: 2 },
                    "Envío de mesa multi-área genera 2 comandas separadas (Cocina y Barra) vinculadas al envío");

                var comboItem = envRes.Cuenta.Items.Single(i => i.ProductoId == comboId);
                var afterCancel = await mesasRepo.CancelarItemEnviadoAsync(branchId, cuenta.Id,
                    new CancelarItemMesaSolicitud(comboItem.Id, envRes.Cuenta.Version, true, "Cliente cambió de opinión",
                        new PosAutorizacionSolicitud($"adm_a_{tag}", "Admin-Qa-2026!", "Cancelación QA"), $"canc-combo-{tag}"),
                    cashierUid, $"caj_a_{tag}", "viewer", "127.0.0.1", default);
                var envAfter = afterCancel.Envios.Single(e => e.Id == envRes.Envio.Id);
                Check(envAfter.Comandas!.Count == 2 && envAfter.Comandas.All(c => c.Estado == "Cancelado"),
                    "Cancelar un combo de mesa cancela las dos estaciones");
            }
            await using (var db = NewDb())
            {
                var menu = new ProductosRepository(db);
                var initial = await new PosRepository(db).ContextoAsync(cashierUid, default);
                await menu.GuardarCategoriaMenuAsync(branchId, null, "Especiales", 1, adminUid, adminUid, "admin", null, default);
                await menu.GuardarCategoriaMenuAsync(branchId, null, "Frías", 2, adminUid, adminUid, "admin", null, default);
                var count = await menu.AplicarAccionMasivaMenuAsync(branchId, [prodTacosId, prodAguaId], "assign-category", " especiales ", adminUid, adminUid, "admin", null, default);
                var catalog = await new PosRepository(db).ContextoAsync(cashierUid, default);
                Check(count == 2 && catalog != null && initial != null && catalog.InventarioVersion != initial.InventarioVersion &&
                    catalog.Productos.Count(p => (p.Id == prodTacosId || p.Id == prodAguaId) && p.Categoria == "ESPECIALES") == 2,
                    "Categorías POS masivas y actualización del catálogo");
                await menu.ActualizarMenuAsync(prodAguaId, "frías", true, adminUid, adminUid, "admin", branchId, null, default);
            }
            await using (var db = NewDb())
            {
                var login = await new AccesoLegacyPostgres(db).AutenticarAsync($"caj_a_{tag}", "Caj-Qa-2026!", default);
                var catalog = await new PosRepository(db).ContextoAsync(cashierUid, default);
                Check(login != null && catalog != null && catalog.Productos.Single(p => p.Id == prodAguaId).Categoria == "FRÍAS" &&
                    catalog.Productos.Single(p => p.Id == prodTacosId).Categoria == "ESPECIALES" &&
                    await db.Productos.AnyAsync(p => p.Id == prodAguaId && p.Categoria == "BEBIDAS"),
                    "Categorías POS persisten al iniciar sesión sin duplicar ni cambiar el producto global");
            }
            Console.WriteLine("OK: CocinaAreas PG · Suite completa de áreas, usuarios e impresoras aprobada.");
        }
        finally
        {
            try
            {
                await using var clean = NewDb();
                await clean.Database.ExecuteSqlInterpolatedAsync($"""
                    DELETE FROM productos_menu_sucursal WHERE sucursal_id = {branchId};
                    DELETE FROM categorias_menu_sucursal WHERE sucursal_id = {branchId};
                    DELETE FROM comanda_historial_config WHERE sucursal_id = {branchId};
                    DELETE FROM comanda_traza WHERE comanda_id IN (SELECT id FROM comandas WHERE sucursal_id = {branchId});
                    DELETE FROM comanda_eventos WHERE comanda_id IN (SELECT id FROM comandas WHERE sucursal_id = {branchId});
                    DELETE FROM comanda_items WHERE comanda_id IN (SELECT id FROM comandas WHERE sucursal_id = {branchId});
                    DELETE FROM inventario_movimientos WHERE sucursal_id = {branchId};
                    DELETE FROM pos_tickets_pdf WHERE venta_id IN (SELECT id FROM pos_ventas WHERE sucursal_id = {branchId});
                    DELETE FROM comprobante_ventas WHERE sucursal_id = {branchId};
                    DELETE FROM pos_incidencias WHERE sucursal_id = {branchId};
                    DELETE FROM pos_venta_items WHERE venta_id IN (SELECT id FROM pos_ventas WHERE sucursal_id = {branchId});
                    DELETE FROM cuentas_mesa_operaciones WHERE sucursal_id = {branchId};
                    DELETE FROM cuentas_mesa_eventos WHERE sucursal_id = {branchId};
                    UPDATE envios_mesa SET comanda_id = NULL WHERE sucursal_id = {branchId};
                    DELETE FROM comandas WHERE sucursal_id = {branchId};
                    DELETE FROM cuenta_mesa_items WHERE cuenta_id IN (SELECT id FROM cuentas_mesa WHERE sucursal_id = {branchId});
                    DELETE FROM envios_mesa WHERE sucursal_id = {branchId};
                    DELETE FROM pos_ventas WHERE sucursal_id = {branchId};
                    DELETE FROM cuentas_mesa WHERE sucursal_id = {branchId};
                    DELETE FROM distribuciones_mesas WHERE sucursal_id = {branchId};
                    DELETE FROM mesas WHERE sucursal_id = {branchId};
                    DELETE FROM mesas_configuracion WHERE sucursal_id = {branchId};
                    DELETE FROM zonas_mesas WHERE sucursal_id = {branchId};
                    DELETE FROM aperturas WHERE sucursal_id = {branchId};
                    DELETE FROM cajas_fisicas WHERE sucursal_id = {branchId};
                    DELETE FROM inventario_existencias WHERE sucursal_id = {branchId};
                    DELETE FROM producto_impresora_comanda WHERE sucursal_id = {branchId};
                    DELETE FROM area_preparacion_sucursal WHERE sucursal_id = {branchId};
                    DELETE FROM cocina_configuracion WHERE sucursal_id = {branchId};
                    DELETE FROM bitacora WHERE sucursal_id = {branchId};
                    DELETE FROM usuario_auditoria WHERE usuario_uid IN ({adminUid}, {cashierUid}, {cocinaUserUid}, {barraUserUid}, {generalUserUid});
                    DELETE FROM usuarios WHERE uid IN ({adminUid}, {cashierUid}, {cocinaUserUid}, {barraUserUid}, {generalUserUid});
                    DELETE FROM receta_ingredientes WHERE receta_id IN (SELECT id FROM recetas WHERE producto_id IN ({comboId},{prodLimonadaId}));
                    DELETE FROM recetas WHERE producto_id IN ({comboId},{prodLimonadaId});
                    DELETE FROM productos WHERE id IN ({comboId}, {prodTacosId}, {prodParrillaId}, {prodLimonadaId}, {prodAguaId});
                    DELETE FROM areas_preparacion WHERE id = {barraAreaId};
                    DELETE FROM sucursales WHERE id = {branchId};
                    """);
            }
            catch { }
        }
    }

    private sealed class TempDataPrueba : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    private sealed class FakePrinterService : ITicketPrinterService
    {
        public List<(string Printer, string Mode, ImpresionTicketComanda Ticket)> Sent { get; } = [];
        public bool SoportaImpresionDirectaWindows => true;
        public IReadOnlyList<string> ListarImpresorasDisponibles() => ["EPSON-GENERAL-QA", "EPSON-PARRILLA-QA"];

        public Task<ImpresionResultado> ImprimirComandaAsync(ImpresionTicketComanda comanda, string impresora, string modo, CancellationToken ct)
        {
            Sent.Add((impresora, modo, comanda));
            return Task.FromResult(new ImpresionResultado(true, false, $"Simulado a {impresora}"));
        }

        public Task<ImpresionResultado> ImprimirVentaAsync(ImpresionTicketVenta venta, string impresora, string modo, CancellationToken ct)
            => Task.FromResult(new ImpresionResultado(true, false, $"Simulado a {impresora}"));

        public Task<ImpresionResultado> ImprimirPruebaAsync(string tipo, string sucursal, string impresora, string modo, CancellationToken ct)
            => Task.FromResult(new ImpresionResultado(true, false, $"Prueba simulada a {impresora}"));
    }
}
