using ControlOperativo.Application.Abstractions;
using ControlOperativo.Web.Controllers;
using ControlOperativo.Web.Services;
using Microsoft.AspNetCore.Authentication;
using ControlOperativo.Infrastructure.Persistence;
using ControlOperativo.Infrastructure.Printing;
using ControlOperativo.Infrastructure.Security;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

var builder = WebApplication.CreateBuilder(args);
var connectionString = builder.Configuration.GetConnectionString("Postgres")
    ?? throw new InvalidOperationException("Falta ConnectionStrings:Postgres.");

// Solo se confía en X-Forwarded-* si viene del proxy configurado. Sin configuración se conserva la
// confianza por defecto (loopback). Vaciar las listas dejaría que cualquier par falsifique la IP y el esquema.
var redesReenviadas = builder.Configuration["ForwardedHeaders:KnownNetworks"];
var proxiesReenviados = builder.Configuration["ForwardedHeaders:KnownProxies"];
var hostsProxyReenviados = builder.Configuration["ForwardedHeaders:KnownProxyHosts"];
var proxyConfigurado = !string.IsNullOrWhiteSpace(redesReenviadas) || !string.IsNullOrWhiteSpace(proxiesReenviados) || !string.IsNullOrWhiteSpace(hostsProxyReenviados);
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1;
    if (!proxyConfigurado)
    {
        return;
    }

    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
    static string[] Items(string? value) =>
        (value ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    foreach (var cidr in Items(redesReenviadas))
    {
        options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(cidr));
    }

    foreach (var direccion in Items(proxiesReenviados))
    {
        options.KnownProxies.Add(System.Net.IPAddress.Parse(direccion));
    }

    // Nombre del contenedor del proxy en la red Docker (p. ej. proxy-caddy-1): se resuelve a su IP al iniciar.
    // Es más estricto que confiar en toda la red, que comparten otras aplicaciones del servidor.
    foreach (var host in Items(hostsProxyReenviados))
    {
        try
        {
            foreach (var direccion in System.Net.Dns.GetHostAddresses(host))
            {
                options.KnownProxies.Add(direccion);
            }
        }
        catch (System.Net.Sockets.SocketException)
        {
            Console.Error.WriteLine($"ForwardedHeaders: no se pudo resolver el proxy '{host}'; no se confiará en sus cabeceras.");
        }
    }
});
// Llaves de cookies persistentes entre reinicios del contenedor (volumen en producción).
var keysPath = builder.Configuration["DataProtection:KeysPath"];
if (!string.IsNullOrWhiteSpace(keysPath))
{
    builder.Services.AddDataProtection()
        .PersistKeysToFileSystem(new DirectoryInfo(keysPath))
        .SetApplicationName("control-operativo");
}

builder.Services.AddControllersWithViews(options => options.Filters.Add<PermisoUsuarioActionFilter>());
// La cookie antifalsificación también viaja solo por HTTPS fuera de desarrollo.
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "RequestVerificationToken";
    if (!builder.Environment.IsDevelopment())
    {
        options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    }
});
builder.Services.AddDbContext<ControlOperativoDbContext>(options => options.UseNpgsql(connectionString));
// SSO de administradores (Keycloak): solo se activa con Sso:Enabled=true y su configuración completa.
builder.Services.AddAdminSso(builder.Configuration);
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/cuenta/ingresar";
        options.AccessDeniedPath = "/cuenta/denegado";
        options.Cookie.Name = "control-operativo-dotnet";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        // En desarrollo se permite http://localhost. Fuera de él la cookie solo viaja por HTTPS.
        if (!builder.Environment.IsDevelopment())
        {
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
        }
        options.SlidingExpiration = true;
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.Events.OnValidatePrincipal = async context =>
        {
            var uid = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
            var access = context.HttpContext.RequestServices.GetRequiredService<IAccesoService>();
            var current = uid is null ? null : await access.ObtenerActivaAsync(uid, context.HttpContext.RequestAborted);
            var path = context.HttpContext.Request.Path;
            var changingPassword = path.StartsWithSegments("/cuenta/cambiar-contrasena");
            if (current is null || (current.DebeCambiarContrasena && !changingPassword))
            {
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return;
            }
            var ticketVersion = context.Principal?.FindFirst("token_version")?.Value;
            if (!int.TryParse(ticketVersion, out var parsedVersion) || parsedVersion != current.TokenVersion)
            {
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return;
            }
            var oldRole = context.Principal?.FindFirstValue(ClaimTypes.Role);
            var oldBranch = context.Principal?.FindFirst("sucursal_id")?.Value;
            var oldArea = context.Principal?.FindFirst("area_preparacion_id")?.Value;
            var oldEmpresa = context.Principal?.FindFirst("empresa_id")?.Value;
            if (oldRole != current.Rol || oldBranch != current.SucursalId || oldArea != current.AreaPreparacionId
                || oldEmpresa != current.EmpresaId)
            {
                context.ReplacePrincipal(CuentaController.CrearPrincipal(current));
                context.ShouldRenew = true;
            }
        };
        options.Events.OnRedirectToAccessDenied = context =>
        {
            var req = context.Request;
            var isApi = req.Headers.XRequestedWith == "XMLHttpRequest"
                || string.Equals(req.Headers["Sec-Fetch-Dest"], "empty", StringComparison.OrdinalIgnoreCase)
                || req.Headers.Accept.Any(a => a is not null && a.Contains("application/json", StringComparison.OrdinalIgnoreCase));
            if (isApi)
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                context.Response.ContentType = "application/json; charset=utf-8";
                return context.Response.WriteAsync("{\"ok\":false,\"code\":\"ACCESO_RESTRINGIDO\",\"message\":\"No tienes permiso para acceder a esta información.\"}");
            }
            context.Response.Redirect(context.RedirectUri);
            return Task.CompletedTask;
        };
    });
builder.Services.AddAuthorization();
builder.Services.AddScoped<ISucursalRepository, SucursalRepository>();
builder.Services.AddScoped<ListarSucursales>();
builder.Services.AddScoped<IUsuariosRepository, UsuariosRepository>();
builder.Services.AddScoped<ListarUsuarios>();
builder.Services.AddSingleton<PermisosSistema>();
builder.Services.AddScoped<PermisoUsuarioActionFilter>();
builder.Services.AddScoped<IProveedoresRepository, ProveedoresRepository>();
builder.Services.AddScoped<GestionarProveedores>();
builder.Services.AddScoped<IProductosRepository, ProductosRepository>();
builder.Services.AddScoped<IPresentacionesRepository, PresentacionesRepository>();
builder.Services.AddScoped<GestionarPresentaciones>();
builder.Services.AddScoped<IComplementosRepository, ComplementosRepository>();
builder.Services.AddScoped<ITomasInventarioRepository, TomasInventarioRepository>();
builder.Services.AddScoped<IAjustesInventarioRepository, AjustesInventarioRepository>();
builder.Services.AddScoped<IMermasRepository, MermasRepository>();
builder.Services.AddScoped<GestionarAjustesInventario>();
builder.Services.AddScoped<ICargaInventarioRepository, CargaInventarioRepository>();
builder.Services.AddScoped<GestionarCargaInventario>();
builder.Services.AddScoped<ITrasladosInventarioRepository, TrasladosInventarioRepository>();
builder.Services.AddScoped<GestionarTrasladosInventario>();
builder.Services.AddScoped<IBodegaCentralRepository, BodegaCentralRepository>();
builder.Services.AddScoped<GestionarBodegaCentral>();
builder.Services.AddScoped<GestionarProductos>();
builder.Services.AddScoped<ICuentasPorPagarRepository, CuentasPorPagarRepository>();
builder.Services.AddScoped<GestionarCuentasPorPagar>();
builder.Services.AddScoped<IComprasRepository, ComprasRepository>();
builder.Services.AddScoped<IReportesRepository, ReportesRepository>();
builder.Services.AddScoped<GestionarCompras>();
builder.Services.AddScoped<IGastosRepository, GastosRepository>();
builder.Services.AddScoped<GestionarGastos>();
builder.Services.AddScoped<IPagosAdministrativosRepository, PagosAdministrativosRepository>();
builder.Services.AddScoped<GestionarPagosAdministrativos>();
builder.Services.AddScoped<IHistorialPagosRepository, HistorialPagosRepository>();
builder.Services.AddScoped<GestionarHistorialPagos>();
builder.Services.AddScoped<IResultadosRepository, ResultadosRepository>();
builder.Services.AddScoped<IReporteMensualRepository, ReporteMensualRepository>();
builder.Services.AddScoped<ConsultarResultados>();
builder.Services.AddScoped<IRecetasRepository, RecetasRepository>();
builder.Services.AddScoped<GestionarRecetas>();
builder.Services.AddScoped<ICajaRepository, CajaRepository>();
builder.Services.AddScoped<GestionarCaja>();
builder.Services.AddScoped<IMovimientosTurnoRepository, MovimientosTurnoRepository>();
builder.Services.AddScoped<GestionarMovimientosTurno>();
builder.Services.AddSingleton<IPosDescuentoTokenProtector, DataProtectionPosDescuentoTokenProtector>();
builder.Services.AddScoped<IDescuentosPosRepository, DescuentosPosRepository>();
builder.Services.AddScoped<GestionarDescuentosPos>();
builder.Services.AddScoped<IPosRepository, PosRepository>();
builder.Services.AddScoped<IPosOperacionRepository, PosOperacionRepository>();
builder.Services.AddScoped<GestionarPos>();
builder.Services.AddScoped<IMesasRepository, MesasRepository>();
builder.Services.AddScoped<GestionarMesas>();
builder.Services.AddScoped<ICocinaConfiguracionRepository, CocinaConfiguracionRepository>();
builder.Services.AddScoped<DespacharImpresionComandas>();
builder.Services.AddSingleton<ITicketPrinterService, TicketPrinterService>();
builder.Services.AddSingleton<ColaEscrituras>();
var rabbitHost = builder.Configuration["TicketsPdf:RabbitHost"];
builder.Services.AddSingleton(new OpcionesTicketPdf(!string.IsNullOrWhiteSpace(rabbitHost)));
if (!string.IsNullOrWhiteSpace(rabbitHost))
    builder.Services.AddHostedService<TicketsPdfWorker>();
builder.Services.AddScoped<IAccesoService, AccesoLegacyPostgres>();
builder.Services.AddScoped<ISuperadminBootstrapService, SuperadminBootstrapService>();
builder.Services.AddScoped<PinAdministradorService>();
builder.Services.AddScoped<SsoAdminService>();
builder.Services.AddScoped<IBitacoraRepository, BitacoraRepository>();
builder.Services.AddScoped<ConsultarBitacora>();
builder.Services.AddScoped<IBancosRepository, BancosRepository>();
builder.Services.AddScoped<GestionarBancos>();
builder.Services.AddScoped<IDepositosRepository, DepositosRepository>();
builder.Services.AddScoped<GestionarDepositos>();
builder.Services.AddScoped<ILiquidacionesRepository, LiquidacionesRepository>();
builder.Services.AddScoped<GestionarLiquidaciones>();
builder.Services.AddScoped<IAgendaRepository, AgendaRepository>();
builder.Services.AddScoped<GestionarAgenda>();
builder.Services.AddScoped<IHomeDashboardRepository, HomeDashboardRepository>();
builder.Services.AddScoped<ConsultarHomeDashboard>();
builder.Services.AddScoped<GetDashboardPreference>();
builder.Services.AddScoped<SaveDashboardPreferenceHandler>();
builder.Services.AddScoped<IDashboardPreferencesRepository, DashboardPreferencesRepository>();
builder.Services.AddHostedService<RetencionComprobantesService>();

var app = builder.Build();
if (!app.Environment.IsDevelopment() && !proxyConfigurado)
{
    app.Logger.LogWarning("ForwardedHeaders: no hay proxy de confianza configurado (ForwardedHeaders:KnownProxyHosts, KnownProxies o KnownNetworks). Se ignoran X-Forwarded-For y X-Forwarded-Proto: la IP registrada será la del proxy.");
}
app.UseForwardedHeaders();
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}
app.UseHttpsRedirection();
var staticContentTypes = new Microsoft.AspNetCore.StaticFiles.FileExtensionContentTypeProvider();
staticContentTypes.Mappings[".webmanifest"] = "application/manifest+json; charset=utf-8";
app.UseStaticFiles(new StaticFileOptions
{
    ContentTypeProvider = staticContentTypes,
    OnPrepareResponse = ctx =>
    {
        var reqPath = ctx.Context.Request.Path.Value ?? "";
        if (string.Equals(reqPath, "/sw.js", StringComparison.OrdinalIgnoreCase)
            || string.Equals(reqPath, "/manifest.webmanifest", StringComparison.OrdinalIgnoreCase))
        {
            ctx.Context.Response.Headers["Cache-Control"] = "no-cache, no-store, must-revalidate";
            if (string.Equals(reqPath, "/sw.js", StringComparison.OrdinalIgnoreCase))
                ctx.Context.Response.Headers["Service-Worker-Allowed"] = "/";
        }
    }
});
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.Use(ControlOperativo.Web.Models.SucursalTrabajo.AplicarAsync);
app.MapGet("/health", async (ControlOperativoDbContext db, CancellationToken ct) =>
    await db.Database.CanConnectAsync(ct) ? Results.Ok(new { status = "ok" }) : Results.StatusCode(503));
app.MapControllerRoute(name: "default", pattern: "{controller=Home}/{action=Index}/{id?}");
app.Run();
