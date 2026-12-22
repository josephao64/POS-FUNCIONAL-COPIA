using Microsoft.Extensions.Configuration;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using System.Text;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Web.Controllers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using ControlOperativo.Web.Models;
using ControlOperativo.Web.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using System.Data.Common;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;

if (args.Contains("--reporte-mensual")) { ReporteMensualChecks.RunUnit(); await ReporteMensualChecks.RunPostgresAsync(Environment.GetEnvironmentVariable("QA_TEST_CONNECTION") ?? throw new InvalidOperationException("QA_TEST_CONNECTION requerido.")); return; }

if (args.Contains("--conteo-inventario")) { await TomasInventarioChecks.RunAsync(Environment.GetEnvironmentVariable("QA_TEST_CONNECTION") ?? throw new InvalidOperationException("QA_TEST_CONNECTION requerido.")); return; }
if (args.Contains("--ajustes-inventario")) { await AjustesInventarioChecks.RunPostgresAsync(Environment.GetEnvironmentVariable("QA_TEST_CONNECTION") ?? throw new InvalidOperationException("QA_TEST_CONNECTION requerido.")); return; }
if (args.Contains("--catalogo-paginado")) { await ProductosPaginacionChecks.RunPostgresAsync(Environment.GetEnvironmentVariable("QA_TEST_CONNECTION") ?? throw new InvalidOperationException("QA_TEST_CONNECTION requerido.")); return; }
if (args.Contains("--categorias")) { await CategoriasChecks.RunPostgresAsync(Environment.GetEnvironmentVariable("QA_TEST_CONNECTION") ?? throw new InvalidOperationException("QA_TEST_CONNECTION requerido.")); return; }
if (args.Contains("--presentaciones")) { await PresentacionesChecks.RunPostgresAsync(Environment.GetEnvironmentVariable("QA_TEST_CONNECTION") ?? throw new InvalidOperationException("QA_TEST_CONNECTION requerido.")); return; }
if (args.Contains("--carga-inventario")) { await CargaInventarioChecks.RunPostgresAsync(Environment.GetEnvironmentVariable("QA_TEST_CONNECTION") ?? throw new InvalidOperationException("QA_TEST_CONNECTION requerido.")); return; }
if (args.Contains("--traslados-inventario")) { await TrasladosInventarioChecks.RunPostgresAsync(Environment.GetEnvironmentVariable("QA_TEST_CONNECTION") ?? throw new InvalidOperationException("QA_TEST_CONNECTION requerido.")); return; }
if (args.Contains("--bodega-central")) { await BodegaCentralChecks.RunPostgresAsync(Environment.GetEnvironmentVariable("QA_TEST_CONNECTION") ?? throw new InvalidOperationException("QA_TEST_CONNECTION requerido.")); return; }
if (args.Contains("--mesas")) { await MesasChecks.RunPostgresAsync(Environment.GetEnvironmentVariable("QA_TEST_CONNECTION") ?? throw new InvalidOperationException("QA_TEST_CONNECTION requerido.")); return; }
if (args.Contains("--receta-opcionales")) { await IngredientesOpcionalesChecks.RunPostgresAsync(Environment.GetEnvironmentVariable("QA_TEST_CONNECTION") ?? throw new InvalidOperationException("QA_TEST_CONNECTION requerido.")); return; }
if (args.Contains("--cocina-areas")) { await CocinaImpresionChecks.RunPostgresAsync(Environment.GetEnvironmentVariable("QA_TEST_CONNECTION") ?? throw new InvalidOperationException("QA_TEST_CONNECTION requerido.")); return; }
if (args.Contains("--dashboard-preferencias")) { await DashboardPreferencesChecks.RunPostgresAsync(Environment.GetEnvironmentVariable("QA_TEST_CONNECTION") ?? throw new InvalidOperationException("QA_TEST_CONNECTION requerido.")); return; }
if (args.Contains("--visibilidad-sucursal")) { await VisibilidadSucursalChecks.RunPostgresAsync(Environment.GetEnvironmentVariable("QA_TEST_CONNECTION") ?? throw new InvalidOperationException("QA_TEST_CONNECTION requerido.")); return; }
if (args.Contains("--insumos-elaborados")) { await InsumosElaboradosChecks.RunPostgresAsync(Environment.GetEnvironmentVariable("QA_TEST_CONNECTION") ?? throw new InvalidOperationException("QA_TEST_CONNECTION requerido.")); return; }
if (args.Contains("--disponibilidad-produccion")) { await DisponibilidadYProduccionChecks.RunPostgresAsync(Environment.GetEnvironmentVariable("QA_TEST_CONNECTION") ?? throw new InvalidOperationException("QA_TEST_CONNECTION requerido.")); return; }
if (args.Contains("--anulacion-compras")) { await ComprasAnulacionChecks.RunAsync(Environment.GetEnvironmentVariable("QA_TEST_CONNECTION") ?? throw new InvalidOperationException("QA_TEST_CONNECTION requerido.")); return; }
if (args.Contains("--anulacion-ventas")) { await VentasAnulacionChecks.RunAsync(Environment.GetEnvironmentVariable("QA_TEST_CONNECTION") ?? throw new InvalidOperationException("QA_TEST_CONNECTION requerido.")); return; }

if(args.Contains("--pos-documents")){await PosDocumentChecks.RunAsync(Environment.GetEnvironmentVariable("QA_TEST_CONNECTION")!);return;}
if (args.Contains("--producto-foto"))
{
    await ProductoFotoChecks.RunAsync();
    return;
}

if (args.Contains("--pos-fixture"))
{
    await PosFixtureChecks.RunAsync(Environment.GetEnvironmentVariable("QA_TEST_CONNECTION")
        ?? throw new InvalidOperationException("QA_TEST_CONNECTION es obligatorio para la base temporal."));
    return;
}

if (args.Contains("--empresa-fixture"))
{
    await EmpresaPertenenciaChecks.RunAsync(Environment.GetEnvironmentVariable("QA_TEST_CONNECTION")
        ?? throw new InvalidOperationException("QA_TEST_CONNECTION requerido."));
    return;
}

if (args.Contains("--sso")) { await SsoChecks.RunPostgresAsync(Environment.GetEnvironmentVariable("QA_TEST_CONNECTION") ?? throw new InvalidOperationException("QA_TEST_CONNECTION requerido.")); return; }
if (args.Contains("--mermas")) { await MermasChecks.RunPostgresAsync(Environment.GetEnvironmentVariable("QA_TEST_CONNECTION") ?? throw new InvalidOperationException("QA_TEST_CONNECTION requerido.")); return; }
MermasChecks.RunUnit();
ReporteMensualChecks.RunUnit();
SsoChecks.RunUnit();
ComprobanteRuleChecks.Run();
PermisosChecks.Run();
foreach (var (ok, message) in AuditoriaYExcelChecks.Run()) Check(ok, message);
foreach (var (ok, message) in ComprasGastosReporteChecks.Run()) Check(ok, message);
ArqueoEfectivoChecks.Run();
DescuentosPosChecks.Run();
await ProductoFormularioChecks.RunAsync();
RecetaReglasChecks.Run();
InsumosElaboradosChecks.RunUnit();
DisponibilidadYProduccionChecks.RunUnit();
ArchivoComprobanteChecks.Run();
await AjustesInventarioChecks.RunUnitAsync();
await ProductosPaginacionChecks.RunUnitAsync();
await CategoriasChecks.RunUnitAsync();
await PresentacionesChecks.RunUnitAsync();
await CargaInventarioChecks.RunUnitAsync();
await TrasladosInventarioChecks.RunUnitAsync();
await BodegaCentralChecks.RunUnitAsync();
await MesasChecks.RunUnitAsync();
await DashboardPreferencesChecks.RunAsync();
await VisibilidadSucursalChecks.RunUnitAsync();

var repository = new ReportesFake();
var branches = new ListarSucursales(new SucursalesFake());
var date = new DateOnly(2026, 11, 3);
ReportesController Controller(string role, string? branch, string path = "/reportes/compras-productos")
{
    var claims = new List<Claim> { new(ClaimTypes.Role, role) };
    if (branch is not null) claims.Add(new("sucursal_id", branch));
    var http = new DefaultHttpContext { User = new(new ClaimsIdentity(claims, "checks")) };
    http.Request.Path = path;
    return new(repository, branches) { ControllerContext = new() { HttpContext = http } };
}
void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
    Console.WriteLine($"OK: {message}");
}
var liquidationAction = typeof(CajaController).GetMethod("RegistrarLiquidacion")!;
var liquidationRoles = liquidationAction.GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>().Single().Roles;
Check(liquidationRoles == "admin,superadmin,encargado", "Registrar liquidación permite administración y encargado de sucursal");
var superContext = new DefaultHttpContext();
superContext.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "superadmin")], "checks"));
superContext.Request.Headers.Cookie = $"{SucursalTrabajo.Cookie}=sucursal-1";
Check(SucursalTrabajo.PermiteOperacion(superContext, "sucursal-1") && !SucursalTrabajo.PermiteOperacion(superContext, "sucursal-2"),
    "Superadmin puede liquidar dentro de la sucursal de trabajo seleccionada y queda aislado de otras sucursales");
var adminContext = new DefaultHttpContext();
adminContext.User = new ClaimsPrincipal(new ClaimsIdentity([
    new Claim(ClaimTypes.Role, "admin"), new Claim("sucursal_id", "sucursal-1")
], "checks"));
Check(SucursalTrabajo.PermiteOperacion(adminContext, "sucursal-1")
    && !SucursalTrabajo.PermiteOperacion(adminContext, "sucursal-2"),
    "Admin opera en la sucursal de trabajo autorizada y queda aislado de las demás");
var admin = Controller("admin", "s1");
Check(await admin.ComprasProductos(date, date, "all", null, null, default) is ForbidResult, "Admin no consulta todas las sucursales");
Check(await admin.ComprasProductos(date, date, "s2", null, null, default) is ForbidResult, "Admin no consulta otra sucursal");
Check(repository.Calls == 0, "Solicitudes prohibidas no consultan datos");
Check(await admin.ComprasProductos(null, date, null, null, null, default) is BadRequestObjectResult, "Fecha inicial obligatoria");
Check(await admin.ComprasProductos(date, date.AddDays(-1), null, null, null, default) is BadRequestObjectResult, "Rango invertido rechazado");
Check(await admin.ComprasProductos(date, date, null, null, "Otro", default) is BadRequestObjectResult, "Tipo inválido rechazado");
Check(await Controller("admin", null).ComprasProductos(date, date, null, null, null, default) is ForbidResult, "Admin sin sucursal rechazado");
Check(await admin.ComprasProductos(date, date, null, "Proveedor", "Crédito", default) is JsonResult
    && repository.Last == new FiltroComprasProductos(date, date, "s1", "Proveedor", "Crédito"), "Admin consulta su sucursal y conserva filtros");
Check(await Controller("superadmin", null).ComprasProductos(date, date, null, null, null, default) is JsonResult
    && repository.Last!.SucursalId == "all", "Superadmin consulta global");
Check(await Controller("superadmin", null).ComprasProductos(date, date, "inexistente", null, null, default) is NotFoundResult, "Sucursal inexistente rechazada");
var file = (FileContentResult)await Controller("admin", "s1", "/reportes/compras-productos.csv")
    .ComprasProductos(date, date, null, null, null, default);
var csv = Encoding.UTF8.GetString(file.FileContents);
Check(file.FileContents.Take(3).SequenceEqual(new byte[] { 239, 187, 191 }), "CSV UTF-8 con BOM");
Check(csv.Contains("\"'=SUM(A1)\"") && csv.Contains("\"Proveedor, \"\"A\"\"\""), "CSV protege fórmulas y escapa comillas y comas");
Check(csv.Contains(",1.5,3.75,1,2.5,"), "CSV usa números invariantes");
var invalid = Controller("admin", "s1");
var beforeInvalid = repository.Calls;
var invalidView = (ViewResult)await invalid.Compras(new() { Desde = date, Hasta = date.AddDays(-1) }, default);
Check(!invalid.ModelState.IsValid && ((ComprasProductosViewModel)invalidView.Model!).Reporte is null
    && repository.Calls == beforeInvalid, "Vista rechaza fechas invertidas sin consultar ni mostrar totales");
var validView = (ViewResult)await admin.Compras(new() { Desde = date, Hasta = date, Proveedor = "Proveedor", Tipo = "Contado" }, default);
Check(((ComprasProductosViewModel)validView.Model!).Reporte?.Filas.Count == 1 && repository.Last!.SucursalId == "s1", "Vista carga reporte con alcance del admin");
Check(await admin.Compras(new() { SucursalId = "all" }, default) is ForbidResult, "Vista impide alcance global para admin");
var failing = Controller("admin", "s1");
var failedView = (ViewResult)await failing.Compras(new() { Proveedor = "Error de prueba" }, default);
Check(failing.Response.StatusCode == 503 && ((ComprasProductosViewModel)failedView.Model!).ErrorConsulta is not null,
    "Vista presenta error recuperable sin exponer detalles de base de datos");
var failingBranches = new ReportesController(repository, new(new SucursalesFake { Fallar = true }))
    { ControllerContext = admin.ControllerContext };
var branchErrorView = (ViewResult)await failingBranches.Compras(new(), default);
Check(((ComprasProductosViewModel)branchErrorView.Model!).ErrorConsulta is not null,
    "Fallo al cargar sucursales también conserva la pantalla y los filtros");
Check(await Controller("admin", "s1").CuentasPorPagar(new() { SucursalId = "all" }, default) is ForbidResult,
    "Cuentas por pagar impide alcance global para admin");
Check(await Controller("admin", "s1").Proveedores(new() { SucursalId = "s2" }, default) is ForbidResult,
    "Proveedores impide consultar otra sucursal");
var accountsView = (ViewResult)await Controller("admin", "s1").CuentasPorPagar(new(), default);
var accounts = ((ReportesFinancierosViewModel)accountsView.Model!).Cuentas!;
Check(accounts.Count == 2 && accounts.Any(c => c.Estado == "Pagada") && accounts.Any(c => c.Vencimiento is null)
    && repository.LastBranch == "s1", "Cuentas incluye pagadas y sin vencimiento dentro de la sucursal");
var providersView = (ViewResult)await Controller("admin", "s1").Proveedores(new() { Desde = date, Hasta = date }, default);
Check(((ReportesFinancierosViewModel)providersView.Model!).Proveedores!.Any(p => !p.Activo && p.Comprado == 0)
    && repository.LastPeriod == (date, date), "Proveedores conserva periodo e incluye inactivos sin movimientos");
Check(await Controller("superadmin", null).ProveedoresDatos(null, date, null, default) is BadRequestObjectResult,
    "Exportación de proveedores exige fechas válidas");
var invalidProviders = Controller("superadmin", null);
var invalidProvidersView = (ViewResult)await invalidProviders.Proveedores(new() { Desde = date, Hasta = date.AddDays(-1) }, default);
Check(!invalidProviders.ModelState.IsValid && ((ReportesFinancierosViewModel)invalidProvidersView.Model!).Proveedores is null,
    "Proveedores rechaza rangos invertidos sin mostrar totales");
var accountsFile = (FileContentResult)await Controller("admin", "s1", "/reportes/cuentas-por-pagar.csv").CuentasPorPagarDatos(null, default);
var accountsCsv = Encoding.UTF8.GetString(accountsFile.FileContents);
Check(accountsCsv.Contains("'=FACTURA") && accountsCsv.Contains(",100,30,70,") && accountsCsv.Contains(",-14"),
    "CSV de cuentas protege documento y conserva importes y días negativos");
var providersFile = (FileContentResult)await Controller("superadmin", null, "/reportes/proveedores.csv").ProveedoresDatos(date, date, null, default);
Check(Encoding.UTF8.GetString(providersFile.FileContents).Contains("Saldo actual") && repository.LastBranch == "all",
    "CSV global de proveedores distingue saldos actuales");
repository.Vacio = true;
var emptyView = (ViewResult)await Controller("admin", "s1").CuentasPorPagar(new(), default);
Check(((ReportesFinancierosViewModel)emptyView.Model!).Cuentas?.Count == 0, "Vista vacía de cuentas se distingue de fallo");
repository.Vacio = false;
repository.FallarFinancieros = true;
var failedFinancialView = (ViewResult)await Controller("admin", "s1").Proveedores(new(), default);
Check(((ReportesFinancierosViewModel)failedFinancialView.Model!).ErrorConsulta is not null
    && ((ReportesFinancierosViewModel)failedFinancialView.Model!).Proveedores is null, "Fallo de proveedores no se muestra como saldo cero");
repository.FallarFinancieros = false;
Check(await Controller("admin", "s1").Bancos(new() { SucursalId = "all" }, default) is ForbidResult,
    "Reporte bancario rechaza alcance global para admin");
Check(await Controller("admin", "s1").BancosDatos(new() { CuentaId = "b3" }, default) is NotFoundResult,
    "CSV bancario rechaza cuentas fuera del alcance");
var bankInvalidDates = Controller("admin", "s1");
Check(await bankInvalidDates.BancosDatos(new() { Desde = null }, default) is BadRequestObjectResult,
    "Datos bancarios rechazan fecha vacía");
Check(await Controller("admin", "s1").BancosDatos(new() { Naturaleza = "invalida" }, default) is BadRequestObjectResult,
    "Reporte bancario rechaza naturaleza inválida");
Check(await Controller("admin", "s1").BancosDatos(new() { Banco = "Banco B", CuentaId = "b1" }, default) is BadRequestObjectResult,
    "Reporte bancario detecta cuenta y banco incompatibles");
var bankView = (ViewResult)await Controller("admin", "s1").Bancos(new() { IncluirAnulados = true }, default);
var bankModel = (ReporteBancosViewModel)bankView.Model!;
Check(bankModel.Reporte!.Movimientos.Count == 3 && bankModel.Reporte.Entradas == 100 && bankModel.Reporte.Salidas == 20
    && bankModel.Reporte.Neto == 80, "Anulados se muestran sin alterar entradas, salidas ni neto");
Check(bankModel.Cuentas.Any(c => !c.Activa) && repository.LastBankFilter!.SucursalId == "s1",
    "Reporte conserva cuentas inactivas para consultas históricas");
var creditsView = (ViewResult)await Controller("admin", "s1").CreditosBancarios(new() { Naturaleza = "salida" }, default);
var creditsReport = ((ReporteBancosViewModel)creditsView.Model!).Reporte!;
Check(creditsReport.Salidas == 0 && repository.LastBankFilter!.Naturaleza == "entrada",
    "Reporte de créditos fuerza entradas aunque se manipule naturaleza");
Check(creditsReport.CreditosPorCategoria is [{ Nombre: "Efectivo liquidado o depositado", Movimientos: 1, Total: 100 }],
    "Reporte clasifica depósitos de caja aparte de otros ingresos bancarios");
var bankFile = (FileContentResult)await Controller("admin", "s1", "/reportes/bancos.csv").BancosDatos(new() { IncluirAnulados = true }, default);
var bankCsv = Encoding.UTF8.GetString(bankFile.FileContents);
Check(bankCsv.Contains("'=REFERENCIA") && bankCsv.Contains(",100,1100") && bankCsv.Contains(",500,\r\n"),
    "CSV bancario protege referencias y conserva saldo vacío de anulados");
repository.Vacio = true;
var emptyBankView = (ViewResult)await Controller("admin", "s1").Bancos(new(), default);
Check(((ReporteBancosViewModel)emptyBankView.Model!).Reporte?.Movimientos.Count == 0, "Bancos distingue reporte vacío de fallo");
repository.Vacio = false;
repository.FallarFinancieros = true;
var failedBankView = (ViewResult)await Controller("admin", "s1").Bancos(new(), default);
Check(((ReporteBancosViewModel)failedBankView.Model!).ErrorConsulta is not null
    && ((ReporteBancosViewModel)failedBankView.Model!).Reporte is null, "Fallo bancario conserva pantalla sin mostrar totales cero");
Check(await Controller("admin", "s1").BancosDatos(new(), default) is ObjectResult { StatusCode: 503 },
    "Exportación bancaria informa indisponibilidad sin generar CSV engañoso");
repository.FallarFinancieros = false;
var providerForm = new ProveedorFormViewModel { Nombre = " Proveedor de prueba ", NombreComercial = null, Nit = null, Telefono = null, Contacto = null, Direccion = null, Observaciones = null };
typeof(ProveedoresController).GetMethod("Normalize", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.Invoke(null, [providerForm]);
Check(providerForm.Nombre == "Proveedor de prueba" && providerForm.Nit == "" && providerForm.Observaciones == "", "Proveedor admite campos opcionales vacíos sin excepción");
var providerErrors = new List<System.ComponentModel.DataAnnotations.ValidationResult>();
Check(System.ComponentModel.DataAnnotations.Validator.TryValidateObject(providerForm, new(providerForm), providerErrors, true), "Proveedor válido con solo nombre y campos opcionales vacíos");
providerForm.Nombre = "";
Check(!System.ComponentModel.DataAnnotations.Validator.TryValidateObject(providerForm, new(providerForm), [], true), "Proveedor mantiene nombre obligatorio");
if (args.Contains("--providers-live"))
{
    var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../ControlOperativo.Web"));
    var config = new Microsoft.Extensions.Configuration.ConfigurationBuilder().SetBasePath(root)
        .AddJsonFile("appsettings.json").AddJsonFile("appsettings.Development.json", optional: true).Build();
    var options = new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<ControlOperativo.Infrastructure.Persistence.ControlOperativoDbContext>()
        .UseNpgsql(config["ConnectionStrings:Postgres"]).Options;
    await using var db = new ControlOperativo.Infrastructure.Persistence.ControlOperativoDbContext(options);
    var providers = new ControlOperativo.Infrastructure.Persistence.ProveedoresRepository(db);
    foreach (var scope in new[] { "all", "los-esquite" })
    {
        var rows = await providers.ListarAsync(scope, default);
        Console.WriteLine($"Listado real {scope}: {rows.Count} proveedores, {rows.Count(x => x.Saldo == 0)} sin saldo.");
    }
}
await QueryChecks.RunAsync(Check);
await CocinaImpresionChecks.RunAsync(Check);
Console.WriteLine("Todas las verificaciones de reportes pasaron.");

// Servidor de pruebas aislado: nunca se registra en el proyecto Web ni utiliza una base real.
if (args.Contains("--serve-fixtures"))
{
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions
    {
        ApplicationName = typeof(ReportesController).Assembly.GetName().Name,
        ContentRootPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../ControlOperativo.Web")),
        EnvironmentName = "Development"
    });
    builder.Services.AddControllersWithViews().AddApplicationPart(typeof(ReportesController).Assembly);
    builder.Services.AddAuthorization();
    builder.Services.AddAuthentication("fixtures").AddScheme<AuthenticationSchemeOptions, FixtureAuth>("fixtures", _ => { });
    builder.Services.AddScoped<ReportesFake>();
    builder.Services.AddScoped<IReportesRepository>(s => s.GetRequiredService<ReportesFake>());
    builder.Services.AddSingleton<ISucursalRepository, SucursalesFake>();
    builder.Services.AddScoped<ListarSucursales>();
    // Vistas de listas: recetas y productos en memoria; liquidaciones solo para construir SucursalesController.
    builder.Services.AddSingleton<ProductosListaFake>();
    builder.Services.AddSingleton<IProductosRepository>(s => s.GetRequiredService<ProductosListaFake>());
    builder.Services.AddSingleton<IRecetasRepository, RecetasListaFake>();
    builder.Services.AddScoped<GestionarProductos>();
    builder.Services.AddScoped<GestionarRecetas>();
    builder.Services.AddSingleton(_ => NoDisponible<ILiquidacionesRepository>.Crear());
    builder.Services.AddScoped<GestionarLiquidaciones>();
    // Opcional: con QA_TEST_CONNECTION (base temporal de --pos-fixture) se sirven las pantallas del turno
    // de caja con los repositorios reales. Nunca usa la cadena de conexión de la aplicación.
    if (Environment.GetEnvironmentVariable("QA_TEST_CONNECTION") is { Length: > 0 } qaConnection)
    {
        builder.Services.AddDbContext<ControlOperativo.Infrastructure.Persistence.ControlOperativoDbContext>(o => o.UseNpgsql(qaConnection));
        builder.Services.AddScoped<IProductosRepository, ControlOperativo.Infrastructure.Persistence.ProductosRepository>();
        builder.Services.AddScoped<GestionarProductos>();
        builder.Services.AddScoped<IProveedoresRepository, ControlOperativo.Infrastructure.Persistence.ProveedoresRepository>();
        builder.Services.AddScoped<GestionarProveedores>();
        builder.Services.AddScoped<IComprasRepository, ControlOperativo.Infrastructure.Persistence.ComprasRepository>();
        builder.Services.AddScoped<GestionarCompras>();
        builder.Services.AddScoped<IGastosRepository, ControlOperativo.Infrastructure.Persistence.GastosRepository>();
        builder.Services.AddScoped<GestionarGastos>();
        builder.Services.AddScoped<ICajaRepository, ControlOperativo.Infrastructure.Persistence.CajaRepository>();
        builder.Services.AddScoped<GestionarCaja>();
        builder.Services.AddScoped<IMovimientosTurnoRepository, ControlOperativo.Infrastructure.Persistence.MovimientosTurnoRepository>();
        builder.Services.AddScoped<GestionarMovimientosTurno>();
        builder.Services.AddScoped<ILiquidacionesRepository, ControlOperativo.Infrastructure.Persistence.LiquidacionesRepository>();
        builder.Services.AddScoped<GestionarLiquidaciones>();
    }
    var app = builder.Build();
    app.UseStaticFiles();
    app.Use(async (context, next) =>
    {
        var fixture = context.RequestServices.GetRequiredService<ReportesFake>();
        fixture.Vacio = context.Request.Headers["X-Fixture-Scenario"] == "empty";
        fixture.FallarFinancieros = context.Request.Headers["X-Fixture-Scenario"] == "error";
        await next();
    });
    app.UseAuthentication();
    app.UseAuthorization();
    app.MapControllers();
    await app.RunAsync("http://127.0.0.1:5088");
}

sealed class ReportesFake : IReportesRepository
{
    public FiltroReporteBancos? LastBankFilter { get; private set; }
    public Task<IReadOnlyList<CuentaReporteOpcion>> CuentasBancariasAsync(string sucursalId, CancellationToken ct)
    {
        if (FallarFinancieros) throw new ConsultaPruebaException();
        var cuentas = new List<CuentaReporteOpcion> { new("b1", "Banco A", "Operación", "001", true), new("b2", "Banco B", "Anterior", "002", false) };
        if (sucursalId == "all") cuentas.Add(new("b3", "Banco C", "Otra sucursal", "003", true));
        return Task.FromResult<IReadOnlyList<CuentaReporteOpcion>>(cuentas);
    }
    public Task<ReporteBancos> BancosAsync(FiltroReporteBancos filtro, CancellationToken ct)
    {
        LastBankFilter = filtro;
        if (FallarFinancieros) throw new ConsultaPruebaException();
        var rows = new MovimientoBancoReporte[] {
            new("m1", filtro.Desde, "b1", "Banco A · 001 · Operación", "Sucursal", "entrada", "deposito_cierre", "Depósito de cierre", "=REFERENCIA", "liquidacion", "Registrado", 100, 1100, "Efectivo liquidado o depositado", 1, 100),
            new("m2", filtro.Desde, "b1", "Banco A · 001 · Operación", "Sucursal", "salida", "pago_proveedor", "Pago de factura", "Factura 2", "pago", "Registrado", 20, 1080, "Otros créditos por conciliar", 0, 0),
            new("m3", filtro.Desde, "b1", "Banco A · 001 · Operación", "Sucursal", "entrada", "otro_ingreso", "Ingreso anulado", "", "manual", "Anulado", 500, null, "Otros créditos por conciliar", 0, 0) };
        return Task.FromResult(new ReporteBancos(Vacio ? [] : rows.Where(m =>
            (filtro.Naturaleza is null || m.Naturaleza == filtro.Naturaleza) &&
            (filtro.IncluirAnulados || m.Estado == "Registrado") &&
            (filtro.CuentaId is null || m.CuentaId == filtro.CuentaId)).ToArray()));
    }
    public Task<ReporteComprasGastos> ComprasGastosAsync(FiltroReporteComprasGastos filtro, CancellationToken ct) =>
        Task.FromResult(new ReporteComprasGastos([]));
    public string? LastBranch { get; private set; }
    public (DateOnly Desde, DateOnly Hasta)? LastPeriod { get; private set; }
    public bool FallarFinancieros { get; set; }
    public bool Vacio { get; set; }
    public Task<IReadOnlyList<CuentaPorPagarReporte>> CuentasPorPagarAsync(string sucursalId, CancellationToken ct)
    {
        if (FallarFinancieros) throw new ConsultaPruebaException();
        LastBranch = sucursalId;
        return Task.FromResult<IReadOnlyList<CuentaPorPagarReporte>>(Vacio ? [] :
            [new("cx1", "Proveedor A", "=FACTURA", "Sucursal", new(2026, 10, 1), null, 100, 30, 70, "Pendiente", null),
             new("cx2", "Proveedor B", "Factura 2", "Sucursal", new(2026, 10, 1), new(2026, 10, 20), 50, 50, 0, "Pagada", -14)]);
    }
    public Task<IReadOnlyList<ProveedorReporte>> ProveedoresAsync(string sucursalId, DateOnly desde, DateOnly hasta, CancellationToken ct)
    {
        if (FallarFinancieros) throw new ConsultaPruebaException();
        LastBranch = sucursalId; LastPeriod = (desde, hasta);
        return Task.FromResult<IReadOnlyList<ProveedorReporte>>(Vacio ? [] :
            [new("p1", "Proveedor A", true, 100, 30, 70, 20), new("p2", "Proveedor inactivo", false, 0, 0, 0, 0)]);
    }
    public int Calls { get; private set; }
    public FiltroComprasProductos? Last { get; private set; }
    public Task<ReporteComprasProductos> ComprasProductosAsync(FiltroComprasProductos filtro, CancellationToken ct)
    {
        Calls++; Last = filtro;
        if (filtro.Proveedor == "Error de prueba") throw new ConsultaPruebaException();
        if (filtro.Proveedor == "Sin compras") return Task.FromResult(new ReporteComprasProductos([], ["Proveedor", "Sin compras", "Error de prueba"]));
        return Task.FromResult(new ReporteComprasProductos(
            [new("=SUM(A1)", 1.5m, 3.75m, 1, 2.5m, 2m, 3m, "Proveedor, \"A\"")], ["Proveedor", "Sin compras", "Error de prueba"]));
    }
}
sealed class ConsultaPruebaException : DbException;
sealed class SucursalesFake : ISucursalRepository
{
    public Task<string> CrearAsync(SucursalDatos datos, CancellationToken ct) => throw new NotSupportedException();
    public Task<bool> ActualizarAsync(string id, SucursalDatos datos, CancellationToken ct) => throw new NotSupportedException();
    public Task<bool> EliminarAsync(string id, CancellationToken ct) => throw new NotSupportedException();
    public bool Fallar { get; init; }
    public Task<IReadOnlyList<SucursalResumen>> ListarAsync(CancellationToken ct) =>
        Fallar ? throw new ConsultaPruebaException() :
            Task.FromResult<IReadOnlyList<SucursalResumen>>([new("s1", "Sucursal", "", "", null, true, 0, 0, 0, 0, "")]);
}
