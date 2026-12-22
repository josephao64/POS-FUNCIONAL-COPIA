using System.Security.Claims;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Infrastructure.Security;
using ControlOperativo.Web.Services;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Authorization;
using ControlOperativo.Web.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;

namespace ControlOperativo.Web.Controllers;

[Route("cuenta")]
public sealed class CuentaController(
    IAccesoService accesoService,
    ISuperadminBootstrapService bootstrap,
    PinAdministradorService pins,
    SsoAdminService ssoAdmins,
    IOptions<SsoOptions> sso,
    ILogger<CuentaController> logger,
    IConfiguration configuration) : Controller
{
    [HttpGet("denegado")]
    public IActionResult Denegado() => View();

    [HttpGet("ingresar")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Ingresar(string? returnUrl = null, CancellationToken cancellationToken = default)
    {
        ViewBag.BootstrapSuccess = TempData["BootstrapSuccess"];
        return await MostrarIngresoAsync(new LoginViewModel { ReturnUrl = returnUrl }, cancellationToken);
    }

    [HttpPost("ingresar")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Ingresar(LoginViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return await MostrarIngresoAsync(model, cancellationToken);
        var cuenta = await accesoService.AutenticarAsync(model.Usuario, model.Contrasena, cancellationToken);
        if (cuenta is null)
        {
            ModelState.AddModelError(string.Empty, "Usuario o contraseña incorrectos, cuenta deshabilitada o bloqueada.");
            return await MostrarIngresoAsync(model, cancellationToken);
        }
        Response.Cookies.Delete(SucursalTrabajo.Cookie, new CookieOptions { Path = "/" });
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
            CrearPrincipal(cuenta), new AuthenticationProperties { IsPersistent = false, AllowRefresh = true });
        return RedirigirTrasIngreso(cuenta, model.ReturnUrl);
    }

    private IActionResult RedirigirTrasIngreso(CuentaAcceso cuenta, string? returnUrl)
    {
        if (cuenta.DebeCambiarContrasena) return RedirectToAction(nameof(CambiarContrasena));
        if (cuenta.Rol == "produccion") return Redirect("/inventario/produccion");
        if (cuenta.Rol == "encargado") return Redirect("/caja/cierres");
        if (cuenta.Rol == "inventario") return Redirect("/inventario/traslados");
        if (cuenta.Rol == "abastecimiento") return Redirect("/inventario/abastecimiento");
        if(cuenta.Rol=="cocina")return RedirectToAction("Index","Cocina");
        if(cuenta.Rol=="viewer")return RedirectToAction("Index","Pos");
        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl)) return LocalRedirect(returnUrl);
        return cuenta.Rol switch
        {
            "superadmin" => RedirectToAction("Index", "Sucursales"),
            "admin" => RedirectToAction("Index", "Usuarios"),
            _ => RedirectToAction("Index", "Pos")
        };
    }

    /// <summary>Inicia el SSO de administradores: manda al proveedor (Keycloak); el regreso llega a <see cref="SsoCallback"/>.</summary>
    [HttpPost("sso")]
    [ValidateAntiForgeryToken]
    public IActionResult SsoLogin(string? returnUrl = null)
    {
        if (!sso.Value.IsConfigured) return NotFound();
        var properties = new AuthenticationProperties
        {
            RedirectUri = Url.Action(nameof(SsoCallback), new { returnUrl = Url.IsLocalUrl(returnUrl) ? returnUrl : null })
        };
        return Challenge(properties, SsoOptions.Scheme);
    }

    /// <summary>
    /// Regreso del SSO. Solo entra quien ya existe aquí como administrador activo, identificado por el mismo nombre de usuario que en el SSO
    /// o, si no coincide, por su correo verificado. Nunca se crea un usuario ni se asignan permisos desde el proveedor.
    /// </summary>
    [HttpGet("sso-callback")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> SsoCallback(string? returnUrl = null, CancellationToken cancellationToken = default)
    {
        if (!sso.Value.IsConfigured) return NotFound();
        var external = await HttpContext.AuthenticateAsync(SsoOptions.ExternalScheme);
        await HttpContext.SignOutAsync(SsoOptions.ExternalScheme);
        var identity = external.Principal;
        if (!external.Succeeded || identity is null)
            return await SsoDenegadoAsync("No se pudo completar el inicio de sesión único.", returnUrl, cancellationToken);

        var email = identity.FindFirstValue("email");
        var ssoUserName = identity.FindFirstValue("preferred_username");
        var emailVerified = string.Equals(identity.FindFirstValue("email_verified"), "true", StringComparison.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(ssoUserName) && (string.IsNullOrWhiteSpace(email) || !emailVerified))
            return await SsoDenegadoAsync("Su cuenta del SSO no trae un nombre de usuario ni un correo verificado.", returnUrl, cancellationToken);
        if (sso.Value.RequiredGroup is { Length: > 0 } group
            && !identity.FindAll("groups").Any(x => string.Equals(x.Value.TrimStart('/'), group.TrimStart('/'), StringComparison.OrdinalIgnoreCase)))
        {
            logger.LogWarning("SSO rechazado: {SsoUser} no pertenece al grupo {Group}.", ssoUserName ?? email, group);
            return await SsoDenegadoAsync("Su cuenta no pertenece al grupo de administradores.", returnUrl, cancellationToken);
        }

        var match = await ssoAdmins.BuscarAdministradorAsync(ssoUserName, email, emailVerified, cancellationToken);
        if (match.Estado == SsoAdminEstado.DebeCambiarContrasena)
            return await SsoDenegadoAsync("Su cuenta local debe cambiar la contraseña primero: inicie sesión con su usuario y contraseña.", returnUrl, cancellationToken);
        var cuenta = match.Estado == SsoAdminEstado.Permitido && match.Uid is not null
            ? await accesoService.ObtenerActivaAsync(match.Uid, cancellationToken) : null;
        if (cuenta is null)
        {
            logger.LogWarning("SSO rechazado: {SsoUser} no corresponde a un administrador activo de esta aplicación.", ssoUserName ?? email);
            return await SsoDenegadoAsync("Su cuenta del SSO no corresponde a un administrador de esta aplicación.", returnUrl, cancellationToken);
        }

        Response.Cookies.Delete(SucursalTrabajo.Cookie, new CookieOptions { Path = "/" });
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
            CrearPrincipal(cuenta), new AuthenticationProperties { IsPersistent = false, AllowRefresh = true });
        logger.LogInformation("Inicio de sesión por SSO: {UserName}.", cuenta.Usuario);
        return RedirigirTrasIngreso(cuenta, returnUrl);
    }

    private async Task<IActionResult> SsoDenegadoAsync(string message, string? returnUrl, CancellationToken cancellationToken)
    {
        ModelState.AddModelError(string.Empty, message);
        return await MostrarIngresoAsync(new LoginViewModel { ReturnUrl = returnUrl }, cancellationToken);
    }

    [HttpGet("crear-superadmin")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> CrearSuperadmin(CancellationToken cancellationToken)
    {
        if (!await bootstrap.PuedeCrearAsync(cancellationToken)) return NotFound();
        return View(new SuperadminBootstrapViewModel());
    }

    [HttpPost("crear-superadmin")]
    [ValidateAntiForgeryToken]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> CrearSuperadmin(SuperadminBootstrapViewModel model, CancellationToken cancellationToken)
    {
        if (!await bootstrap.PuedeCrearAsync(cancellationToken)) return NotFound();
        if (!ModelState.IsValid) return View(model);

        var result = await bootstrap.CrearAsync(model.Token, model.Contrasena, cancellationToken);
        switch (result)
        {
            case SuperadminBootstrapResult.Created:
                TempData["BootstrapSuccess"] = "Cuenta superadmin creada. Ya puedes iniciar sesión.";
                return RedirectToAction(nameof(Ingresar));
            case SuperadminBootstrapResult.InvalidToken:
                ModelState.AddModelError(nameof(model.Token), "El código de inicialización no es válido.");
                break;
            case SuperadminBootstrapResult.InvalidPassword:
                ModelState.AddModelError(nameof(model.Contrasena), "Usa una contraseña de entre 10 y 256 caracteres.");
                break;
            case SuperadminBootstrapResult.UsernameTaken:
                ModelState.AddModelError(string.Empty, "El nombre superadmin ya está ocupado. Contacta al administrador del sistema.");
                break;
            case SuperadminBootstrapResult.Disabled:
            case SuperadminBootstrapResult.AlreadyExists:
                return NotFound();
        }

        return View(model);
    }

    [HttpGet("cambiar-contrasena")]
    public async Task<IActionResult> CambiarContrasena(CancellationToken cancellationToken)
    {
        if (!await PuedeCambiarContrasenaAsync(cancellationToken)) return Forbid();
        return View(new CambiarContrasenaViewModel());
    }

    [HttpPost("cambiar-contrasena")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CambiarContrasena(CambiarContrasenaViewModel model, CancellationToken cancellationToken)
    {
        if (!await PuedeCambiarContrasenaAsync(cancellationToken)) return Forbid();
        if (!ModelState.IsValid) return View(model);
        var uid = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (uid is null) return Challenge(CookieAuthenticationDefaults.AuthenticationScheme);
        if (!await accesoService.CambiarContrasenaAsync(uid, model.Actual, model.Nueva, cancellationToken))
        {
            ModelState.AddModelError(string.Empty, "Verifica la contraseña actual y usa una contraseña nueva distinta.");
            return View(model);
        }
        var current = await accesoService.ObtenerActivaAsync(uid, cancellationToken);
        if (current is null) return Challenge(CookieAuthenticationDefaults.AuthenticationScheme);
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, CrearPrincipal(current),
            new AuthenticationProperties { IsPersistent = false, AllowRefresh = true });
        var currentRole = User.FindFirstValue(ClaimTypes.Role);
        return currentRole switch
        {
            "cocina" => RedirectToAction("Index", "Cocina"),
            "inventario" => Redirect("/inventario/traslados"),
            "abastecimiento" => Redirect("/inventario/abastecimiento"),
            "superadmin" => RedirectToAction("Index", "Sucursales"),
            "admin" => RedirectToAction("Index", "Usuarios"),
            _ => RedirectToAction("Index", "Pos")
        };
    }

    [Authorize]
    [HttpGet("pin")]
    public async Task<IActionResult> Pin(CancellationToken cancellationToken)
    {
        var uid = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (uid is null) return Challenge(CookieAuthenticationDefaults.AuthenticationScheme);
        return View(new PinAdministradorViewModel { TienePin = await pins.TienePinAsync(uid, cancellationToken) });
    }

    [Authorize]
    [HttpPost("pin")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Pin(PinAdministradorViewModel model, CancellationToken cancellationToken)
    {
        var uid = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (uid is null) return Challenge(CookieAuthenticationDefaults.AuthenticationScheme);
        model.TienePin = await pins.TienePinAsync(uid, cancellationToken);
        if (!ModelState.IsValid) return View(model);
        if (!PinAdministradorService.EsPinValido(model.Nuevo))
        {
            ModelState.AddModelError(nameof(model.Nuevo), "Elige un PIN de 4 a 6 dígitos que no repita el mismo número.");
            return View(model);
        }
        var result = await pins.EstablecerAsync(uid, model.Actual, model.Nuevo, cancellationToken);
        switch (result)
        {
            case PinResultado.Guardado:
                TempData["PinGuardado"] = model.TienePin ? "PIN único actualizado correctamente." : "PIN único creado correctamente.";
                return RedirectToAction(nameof(Pin));
            case PinResultado.PinDuplicado:
                ModelState.AddModelError(nameof(model.Nuevo), "Ese PIN ya está asignado a otro usuario. Elige un PIN único.");
                break;
            case PinResultado.Bloqueado:
                ModelState.AddModelError(string.Empty, "Demasiados intentos con la contraseña. Espera 15 minutos e inténtalo de nuevo.");
                break;
            case PinResultado.SinAcceso:
                return Forbid();
            default:
                ModelState.AddModelError(nameof(model.Actual), "La contraseña actual no es correcta.");
                break;
        }
        return View(model);
    }

    private async Task<bool> PuedeCambiarContrasenaAsync(CancellationToken cancellationToken)
    {
        if (User.IsInRole("admin") || User.IsInRole("superadmin") || User.IsInRole("inventario") || User.IsInRole("abastecimiento")) return true;
        var uid = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return uid is not null && (await accesoService.ObtenerActivaAsync(uid, cancellationToken))?.DebeCambiarContrasena == true;
    }

    [HttpPost("salir")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Salir()
    {
        Response.Cookies.Delete(SucursalTrabajo.Cookie, new CookieOptions { Path = "/" });
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return RedirectToAction(nameof(Ingresar));
    }

    public static ClaimsPrincipal CrearPrincipal(CuentaAcceso cuenta)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, cuenta.Uid),
            new(ClaimTypes.Name, cuenta.Usuario),
            new(ClaimTypes.Role, cuenta.Rol),
            new("empresa_id", cuenta.EmpresaId),
            new("token_version", cuenta.TokenVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        };
        if (!string.IsNullOrWhiteSpace(cuenta.SucursalId)) claims.Add(new Claim("sucursal_id", cuenta.SucursalId));
        if (!string.IsNullOrWhiteSpace(cuenta.AreaPreparacionId)) claims.Add(new Claim("area_preparacion_id", cuenta.AreaPreparacionId));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));
    }

    private async Task<IActionResult> MostrarIngresoAsync(LoginViewModel model, CancellationToken cancellationToken)
    {
        var version = configuration["APP_VERSION"];
        ViewBag.AppVersion = string.IsNullOrWhiteSpace(version)
            ? "local"
            : version[..Math.Min(version.Length, 7)];
        try
        {
            model.SuperadminBootstrapDisponible = await bootstrap.PuedeCrearAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "No se pudo consultar el estado de creación del superadmin inicial.");
            model.SuperadminBootstrapDisponible = false;
        }
        return View("Ingresar", model);
    }
}
