using System.Security.Claims;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Infrastructure.Security;
using ControlOperativo.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles = "superadmin,admin,encargado")]
[Route("usuarios")]
public sealed class UsuariosController(
    ListarUsuarios listarUsuarios,
    ICocinaConfiguracionRepository cocinaConfig,
    GestionarDescuentosPos descuentosPos,
    PinAdministradorService pins,
    ILogger<UsuariosController> logger) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(string? q, string estado = "active", string? rol = null, string? codigoPos = null, CancellationToken cancellationToken = default)
    {
        var role = User.FindFirstValue(ClaimTypes.Role) ?? "";
        var actorBranch = User.FindFirst("sucursal_id")?.Value;
        var users = await listarUsuarios.EjecutarAsync(role, actorBranch, cancellationToken);
        var branches = await listarUsuarios.SucursalesAsync(cancellationToken);
        var userUids = users.Select(u => u.Uid).ToArray();
        var discountStates = await descuentosPos.ListarEstadoPorUsuariosAsync(userUids, cancellationToken);
        var pinStates = await pins.ListarEstadoPinAsync(userUids, cancellationToken);
        var codeFilter = (codigoPos ?? "").Trim().ToLowerInvariant();
        var filteredUsers = users
            .Where(u => string.IsNullOrWhiteSpace(q) || u.Usuario.Contains(q.Trim(), StringComparison.OrdinalIgnoreCase) || u.Uid.Contains(q.Trim(), StringComparison.OrdinalIgnoreCase))
            .Where(u => estado == "all" || (estado == "disabled" ? u.Deshabilitado : !u.Deshabilitado))
            .Where(u => string.IsNullOrWhiteSpace(rol) || u.Rol == rol)
            .Where(u =>
            {
                if (string.IsNullOrEmpty(codeFilter)) return true;
                var st = discountStates.GetValueOrDefault(u.Uid);
                var eligible = u.Rol is "superadmin" or "admin" or "viewer";
                return codeFilter switch
                {
                    "con_codigo" => st is { TieneDescuento: true, PermiteCodigo: true },
                    "solo_usuario" => st is { TieneDescuento: true, PermiteCodigo: false },
                    "sin_codigo" => eligible && (st is null || !st.TieneDescuento),
                    _ => true
                };
            })
            .ToList();
        var model = new UsuariosIndexViewModel
        {
            Query = q?.Trim() ?? "", Estado = estado, Rol = rol ?? "", CodigoPos = codeFilter,
            EsSuperadmin = role == "superadmin",
            ActorUid = ActorUid(),
            SucursalActor = actorBranch,
            Sucursales = branches.ToDictionary(x => x.Id, x => x.Nombre),
            Usuarios = filteredUsers,
            DescuentosPorUsuario = discountStates,
            PinesPorUsuario = pinStates
        };
        return View(model);
    }

    [HttpPost("{uid}/descuento-pos")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> GuardarDescuentoPos(string uid, [FromBody] GuardarDescuentoUsuarioSolicitud? input, CancellationToken cancellationToken)
    {
        if (input is null)
            return BadRequest(new { ok = false, message = "Completa los datos de configuración." });

        var isSuperadmin = User.IsInRole("superadmin");
        var branch = User.FindFirst("sucursal_id")?.Value;
        var username = User.Identity?.Name ?? "";
        var role = User.FindFirstValue(ClaimTypes.Role) ?? "";
        var ip = HttpContext.Connection.RemoteIpAddress?.ToString();

        try
        {
            var saved = await descuentosPos.GuardarDescuentoUsuarioAsync(uid, input, branch, isSuperadmin, ActorUid(), username, role, ip, cancellationToken);
            var msg = !saved.TieneDescuento
                ? "Descuento y código POS deshabilitados para el usuario."
                : saved.PermiteCodigo
                    ? $"Código {saved.Codigo} ({saved.Porcentaje:0.##}%) habilitado correctamente."
                    : $"Descuento ({saved.Porcentaje:0.##}%) habilitado solo por usuario y contraseña.";
            return Ok(new { ok = true, data = saved, message = msg });
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(403, new { ok = false, message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { ok = false, message = ex.Message });
        }
    }

    public sealed record GuardarPinUsuarioSolicitud(string? Pin, bool Quitar = false);

    [HttpGet("pin/sugerir")]
    public async Task<IActionResult> SugerirPin(CancellationToken cancellationToken)
    {
        try
        {
            var suggested = await pins.SugerirPinUnicoAsync(cancellationToken);
            return Ok(new { ok = true, pin = suggested });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { ok = false, message = ex.Message });
        }
    }

    [HttpPost("{uid}/pin")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> GuardarPin(string uid, [FromBody] GuardarPinUsuarioSolicitud? input, CancellationToken cancellationToken)
    {
        if (input is null)
            return BadRequest(new { ok = false, message = "Completa los datos del PIN." });

        var user = await listarUsuarios.ObtenerAsync(uid, cancellationToken);
        if (user is null) return NotFound(new { ok = false, message = "Usuario no encontrado." });
        if (!PuedeGestionarPin(user)) return StatusCode(403, new { ok = false, message = "No tienes permiso para configurar el PIN de esta cuenta." });

        if (input.Quitar)
        {
            await pins.QuitarDesdeAdministracionAsync(uid, ActorUid(), cancellationToken);
            return Ok(new { ok = true, tienePin = false, message = $"Se quitó el PIN de {user.Usuario}." });
        }

        var pin = (input.Pin ?? "").Trim();
        if (!PinAdministradorService.EsPinValido(pin))
            return BadRequest(new { ok = false, message = "El PIN debe tener de 4 a 6 dígitos y no repetir el mismo número (ej. 1111)." });

        var result = await pins.EstablecerDesdeAdministracionAsync(uid, pin, ActorUid(), cancellationToken);
        return result switch
        {
            PinResultado.Guardado => Ok(new { ok = true, tienePin = true, message = $"PIN único guardado para {user.Usuario}." }),
            PinResultado.PinDuplicado => Conflict(new { ok = false, message = "Ese PIN ya está asignado a otro usuario. Elige un PIN único." }),
            PinResultado.PinInvalido => BadRequest(new { ok = false, message = "El PIN debe tener de 4 a 6 dígitos y no repetir el mismo número." }),
            _ => StatusCode(403, new { ok = false, message = "No se pudo actualizar el PIN para esta cuenta." })
        };
    }

    private bool PuedeGestionarPin(UsuarioResumen user) =>
        User.IsInRole("superadmin") || user.Uid == ActorUid() || PuedeGestionar(user);

    [HttpGet("{uid}")]
    public async Task<IActionResult> Detalle(string uid, CancellationToken cancellationToken)
    {
        var user = await listarUsuarios.ObtenerAsync(uid, cancellationToken);
        if (user is null) return NotFound();
        if (!PuedeGestionar(user)) return Forbid();
        var branches = await listarUsuarios.SucursalesAsync(cancellationToken);
        return View(new UsuarioDetalleViewModel(user, branches.FirstOrDefault(x => x.Id == user.SucursalId)?.Nombre ?? user.SucursalId ?? "Todas",
            await listarUsuarios.AuditoriaAsync(uid, cancellationToken)));
    }

    [HttpGet("{uid}/contrasena")]
    public async Task<IActionResult> RestablecerContrasena(string uid, CancellationToken cancellationToken)
    {
        var user = await listarUsuarios.ObtenerAsync(uid, cancellationToken);
        if (user is null) return NotFound();
        if (!PuedeGestionar(user)) return Forbid();
        return View("RestablecerContrasena", new RestablecerContrasenaViewModel { Uid = uid, Usuario = user.Usuario });
    }

    [HttpPost("{uid}/contrasena")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RestablecerContrasena(string uid, RestablecerContrasenaViewModel model, CancellationToken cancellationToken)
    {
        var user = await listarUsuarios.ObtenerAsync(uid, cancellationToken);
        if (user is null) return NotFound();
        if (!PuedeGestionar(user)) return Forbid();
        model.Uid = uid; model.Usuario = user.Usuario;
        if (string.IsNullOrWhiteSpace(model.Password) || model.Password.Length < 10 || model.Password.Length > 256 || string.IsNullOrWhiteSpace(model.Password.Trim()))
            ModelState.AddModelError(nameof(model.Password), "Usa una contraseña de 10 a 256 caracteres que no sea solo espacios.");
        if (model.Password != model.Confirmacion)
            ModelState.AddModelError(nameof(model.Confirmacion), "Las contraseñas no coinciden.");
        if (!ModelState.IsValid) return View("RestablecerContrasena", model);
        await listarUsuarios.ActualizarAsync(new UsuarioActualizar(uid, user.Usuario, user.Rol, user.SucursalId,
            user.Deshabilitado, model.Password, model.DebeCambiarContrasena, user.AreaPreparacionId), ActorUid(), cancellationToken);
        TempData["Success"] = $"Se restableció la contraseña de {user.Usuario}.";
        return RedirectToAction(nameof(Detalle), new { uid });
    }

    [HttpGet("nuevo")]
    public async Task<IActionResult> Nuevo(CancellationToken cancellationToken)
    {
        var model = new UsuarioFormViewModel
        {
            Sucursales = await listarUsuarios.SucursalesAsync(cancellationToken),
            AreasPreparacion = await cocinaConfig.ListarAreasAsync(null, soloActivas: true, cancellationToken),
            AreaPreparacionId = ControlOperativo.Domain.Entities.AreaPreparacionConstantes.CocinaGeneralId
        };
        if (!User.IsInRole("superadmin")) model.SucursalId = User.FindFirst("sucursal_id")?.Value;
        return View("Formulario", model);
    }

    [HttpPost("nuevo")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Nuevo(UsuarioFormViewModel model, CancellationToken cancellationToken)
    {
        model.Sucursales = await listarUsuarios.SucursalesAsync(cancellationToken);
        model.AreasPreparacion = await cocinaConfig.ListarAreasAsync(null, soloActivas: true, cancellationToken);
        var superadmin = User.IsInRole("superadmin");
        if (!superadmin)
        {
            if (model.Rol is not ("viewer" or "cocina")) model.Rol = "viewer";
            model.SucursalId = User.FindFirst("sucursal_id")?.Value;
        }
        await ValidateUserAsync(model, superadmin, isNew: true, cancellationToken);
        if (!ModelState.IsValid) return ReturnForm(model);
        try
        {
            var user = await listarUsuarios.CrearAsync(new UsuarioCrear(model.Usuario.Trim(), model.Rol, model.SucursalId,
                model.Deshabilitado, model.Password!, model.DebeCambiarContrasena, model.AreaPreparacionId), ActorUid(), cancellationToken);
            if (!string.IsNullOrWhiteSpace(model.Pin))
            {
                await pins.EstablecerDesdeAdministracionAsync(user.Uid, model.Pin.Trim(), ActorUid(), cancellationToken);
            }
            TempData["Success"] = !string.IsNullOrWhiteSpace(model.Pin)
                ? $"La cuenta {user.Usuario} fue creada con su PIN único."
                : $"La cuenta {user.Usuario} fue creada.";
            return RedirectToAction(nameof(Index));
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg)
        {
            var message = pg.ConstraintName == "usuarios_email_lower_uq"
                ? "La base de datos aún tiene un correo vacío registrado como único. Ejecuta la migración 025_usuario_email_opcional.sql y vuelve a intentar."
                : "Ese nombre de usuario ya está en uso.";
            ModelState.AddModelError(nameof(model.Usuario), message);
            return ReturnForm(model);
        }
        catch (DbUpdateException ex)
        {
            logger.LogError(ex, "No se pudo guardar la cuenta nueva para {Username}.", model.Usuario);
            var pg = ex.InnerException as PostgresException;
            var message = pg?.SqlState == PostgresErrorCodes.ForeignKeyViolation
                ? "La sucursal seleccionada ya no está disponible. Recarga la página y selecciona una sucursal activa."
                : pg?.SqlState == PostgresErrorCodes.NotNullViolation && pg.ColumnName is "email" or "email_lower"
                    ? "La base de datos aún requiere un correo. Ejecuta la migración 025_usuario_email_opcional.sql."
                    : "No se pudo guardar la cuenta. El error quedó registrado para que soporte pueda identificar la columna o restricción que falta.";
            ModelState.AddModelError(string.Empty, message);
            return ReturnForm(model);
        }
    }

    [HttpGet("{uid}/editar")]
    public async Task<IActionResult> Editar(string uid, CancellationToken cancellationToken)
    {
        var user = await listarUsuarios.ObtenerAsync(uid, cancellationToken);
        if (user is null) return NotFound();
        if (!PuedeGestionar(user)) return Forbid();
        var model = new UsuarioFormViewModel
        {
            Uid = user.Uid, Usuario = user.Usuario, Rol = user.Rol, SucursalId = user.SucursalId,
            AreaPreparacionId = user.AreaPreparacionId,
            Deshabilitado = user.Deshabilitado, DebeCambiarContrasena = true,
            TienePin = await pins.TienePinAsync(uid, cancellationToken),
            Sucursales = await listarUsuarios.SucursalesAsync(cancellationToken),
            AreasPreparacion = await cocinaConfig.ListarAreasAsync(null, soloActivas: true, cancellationToken)
        };
        return EsSolicitudModal() ? PartialView("_FormularioModal", model) : View("Formulario", model);
    }

    [HttpPost("{uid}/editar")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Editar(string uid, UsuarioFormViewModel model, CancellationToken cancellationToken)
    {
        var current = await listarUsuarios.ObtenerAsync(uid, cancellationToken);
        if (current is null) return NotFound();
        if (!PuedeGestionar(current)) return Forbid();
        var superadmin = User.IsInRole("superadmin");
        model.Sucursales = await listarUsuarios.SucursalesAsync(cancellationToken);
        model.AreasPreparacion = await cocinaConfig.ListarAreasAsync(null, soloActivas: true, cancellationToken);
        if (!superadmin)
        {
            if (model.Rol is not ("viewer" or "cocina")) model.Rol = "viewer";
            model.SucursalId = User.FindFirst("sucursal_id")?.Value;
        }
        model.Uid = uid;
        await ValidateUserAsync(model, superadmin, isNew: false, cancellationToken);
        if (uid == ActorUid() && (model.Deshabilitado || model.Rol != current.Rol))
            ModelState.AddModelError(string.Empty, "No puedes deshabilitar tu propia cuenta ni cambiar tu propio rol.");
        if (!ModelState.IsValid) return ReturnForm(model);
        try
        {
            await listarUsuarios.ActualizarAsync(new UsuarioActualizar(uid, model.Usuario.Trim(), model.Rol, model.SucursalId,
                model.Deshabilitado, string.IsNullOrWhiteSpace(model.Password) ? null : model.Password,
                model.DebeCambiarContrasena, model.AreaPreparacionId), ActorUid(), cancellationToken);
            if (!string.IsNullOrWhiteSpace(model.Pin))
            {
                await pins.EstablecerDesdeAdministracionAsync(uid, model.Pin.Trim(), ActorUid(), cancellationToken);
            }
            if (EsSolicitudModal()) return Json(new { ok = true });
            TempData["Success"] = !string.IsNullOrWhiteSpace(model.Pin)
                ? "La cuenta y su PIN único fueron actualizados."
                : "La cuenta fue actualizada.";
            return RedirectToAction(nameof(Index));
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            ModelState.AddModelError(nameof(model.Usuario), "Ese nombre de usuario ya está en uso.");
            return ReturnForm(model);
        }
        catch (DbUpdateException ex)
        {
            logger.LogError(ex, "No se pudo actualizar la cuenta {UserUid}.", uid);
            ModelState.AddModelError(string.Empty, "No se pudieron guardar los cambios. Revisa la sucursal y los datos e inténtalo de nuevo.");
            return ReturnForm(model);
        }
    }

    [HttpPost("{uid}/desbloquear")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Desbloquear(string uid, CancellationToken cancellationToken)
    {
        var user = await listarUsuarios.ObtenerAsync(uid, cancellationToken);
        if (user is null) return NotFound();
        if (!PuedeGestionar(user)) return Forbid();
        await listarUsuarios.DesbloquearAsync(uid, ActorUid(), cancellationToken);
        TempData["Success"] = $"La cuenta {user.Usuario} fue desbloqueada.";
        return RedirectToAction(nameof(Index));
    }

    private bool PuedeGestionar(UsuarioResumen user)
    {
        if (User.IsInRole("superadmin")) return true;
        var branch = User.FindFirst("sucursal_id")?.Value;
        if (user.Rol is not ("viewer" or "cocina") || branch is null) return false;
        try
        {
            var branches = System.Text.Json.JsonSerializer.Deserialize<string[]>(user.SucursalesAccesoJson) ?? [];
            return branches.Contains(branch, StringComparer.Ordinal) || user.SucursalId == branch;
        }
        catch (System.Text.Json.JsonException) { return user.SucursalId == branch; }
    }
    private string ActorUid() => User.FindFirstValue(ClaimTypes.NameIdentifier)!;

    private async Task ValidateUserAsync(UsuarioFormViewModel model, bool superadmin, bool isNew, CancellationToken cancellationToken)
    {
        var allowedRoles = superadmin ? new[] { "superadmin", "admin", "viewer", "cocina", "inventario", "abastecimiento", "encargado", "produccion" } : new[] { "viewer", "cocina" };
        if (!allowedRoles.Contains(model.Rol)) ModelState.AddModelError(nameof(model.Rol), "No tienes permiso para asignar ese rol.");
        if (model.Rol is "superadmin" or "inventario") model.SucursalId = null;
        else if (string.IsNullOrWhiteSpace(model.SucursalId)) ModelState.AddModelError(nameof(model.SucursalId), "La sucursal es obligatoria para este rol.");
        else
        {
            // Normalize the posted option to the canonical active ID before saving.
            // HTML form values can arrive with casing/whitespace differences from legacy rows.
            var selectedBranch = model.Sucursales.FirstOrDefault(x =>
                string.Equals(x.Id.Trim(), model.SucursalId.Trim(), StringComparison.OrdinalIgnoreCase));
            if (selectedBranch is null || !await listarUsuarios.SucursalActivaAsync(selectedBranch.Id, cancellationToken))
                ModelState.AddModelError(nameof(model.SucursalId), "La sucursal ya no está activa. Recarga la página y selecciona una sucursal activa.");
            else
                model.SucursalId = selectedBranch.Id;
        }
        if (model.Rol != "cocina")
        {
            model.AreaPreparacionId = null;
        }
        else if (!string.IsNullOrWhiteSpace(model.AreaPreparacionId))
        {
            var selectedArea = model.AreasPreparacion.FirstOrDefault(a =>
                string.Equals(a.Id, model.AreaPreparacionId.Trim(), StringComparison.Ordinal));
            if (selectedArea is null || !selectedArea.Activa)
                ModelState.AddModelError(nameof(model.AreaPreparacionId), "El área de preparación seleccionada no está activa. Recarga la página y elige un área activa.");
            else
                model.AreaPreparacionId = selectedArea.Id;
        }
        else
        {
            model.AreaPreparacionId = null;
        }
        if (isNew && string.IsNullOrWhiteSpace(model.Password)) ModelState.AddModelError(nameof(model.Password), "La contraseña es obligatoria.");
        if (!string.IsNullOrEmpty(model.Password) && (model.Password.Length < 10 || model.Password.Length > 256 || string.IsNullOrWhiteSpace(model.Password)))
            ModelState.AddModelError(nameof(model.Password), "Usa una contraseña de 10 a 256 caracteres que no sea solo espacios.");
        if (!string.IsNullOrWhiteSpace(model.Pin))
        {
            var pinClean = model.Pin.Trim();
            if (!PinAdministradorService.EsPinValido(pinClean))
                ModelState.AddModelError(nameof(model.Pin), "El PIN debe tener de 4 a 6 dígitos y no repetir el mismo número.");
            else if (await pins.PinEnUsoPorOtroAsync(model.Uid, pinClean, cancellationToken))
                ModelState.AddModelError(nameof(model.Pin), "Ese PIN ya está asignado a otro usuario. Elige un PIN único.");
        }
    }

    private IActionResult ReturnForm(UsuarioFormViewModel model) => EsSolicitudModal()
        ? PartialView("_FormularioModal", model)
        : View("Formulario", model);

    private bool EsSolicitudModal() =>
        string.Equals(Request.Headers["X-Requested-With"], "XMLHttpRequest", StringComparison.OrdinalIgnoreCase);
}
