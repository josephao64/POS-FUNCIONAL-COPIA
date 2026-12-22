using System.Security.Claims;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Web.Models;
using ControlOperativo.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles = "superadmin")]
[Route("usuarios/{uid}/permisos")]
public sealed class PermisosController(ListarUsuarios usuarios, IUsuariosRepository repository, PermisosSistema catalogo) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(string uid, CancellationToken ct)
    {
        var user = await usuarios.ObtenerAsync(uid, ct);
        if (user is null) return NotFound();
        var state = await repository.PermisosAsync(uid, ct);
        if (state is null) return NotFound();
        var branches = await usuarios.SucursalesAsync(ct);
        var rolePermissions = user.Rol == "superadmin"
            ? catalogo.CatalogoCompleto()
            : catalogo.PermisosBase(user.Rol);
        var selectedPermissions = user.Rol == "superadmin"
            ? rolePermissions
            : state.Personalizados ? state.Permisos.Intersect(rolePermissions).ToHashSet(StringComparer.Ordinal) : rolePermissions;
        return View("Index", new PermisosUsuarioViewModel(user.Uid, user.Usuario, user.Rol, user.Rol == "superadmin",
            state.Personalizados, selectedPermissions, catalogo.ParaRol(user.Rol), branches, state.Sucursales));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Guardar(string uid, GuardarPermisosUsuarioViewModel model, CancellationToken ct)
    {
        if (!string.Equals(uid, model.Uid, StringComparison.Ordinal)) return BadRequest();
        var user = await usuarios.ObtenerAsync(uid, ct);
        if (user is null) return NotFound();
        if (user.Rol == "superadmin") return Forbid();

        var defaults = catalogo.PermisosBase(user.Rol);
        var requested = model.Permisos.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim())
            .Distinct(StringComparer.Ordinal).ToArray();
        if (requested.Any(permission => !defaults.Contains(permission)))
        {
            ModelState.AddModelError(nameof(model.Permisos), "No puedes habilitar operaciones fuera de los permisos base del rol.");
            return await ViewAgain(uid, user, model, ct);
        }

        IReadOnlyCollection<string> branches;
        if (user.Rol is "superadmin" or "inventario") branches = [];
        else
        {
            var allBranches = await usuarios.SucursalesAsync(ct);
            branches = model.Sucursales.Select(x => x.Trim()).Where(x => x.Length > 0)
                .Distinct(StringComparer.Ordinal).ToArray();
            if (branches.Count == 0)
            {
                ModelState.AddModelError(nameof(model.Sucursales), "Asigna por lo menos una sucursal a esta cuenta.");
                return await ViewAgain(uid, user, model, ct);
            }
            if ((user.Rol is "encargado" or "produccion") &&
                (branches.Count != 1 || !branches.Contains(user.SucursalId ?? "", StringComparer.Ordinal)))
            {
                ModelState.AddModelError(nameof(model.Sucursales), "Este rol opera únicamente en su sucursal asignada. Cambia la asignación desde Editar usuario.");
                return await ViewAgain(uid, user, model, ct);
            }
            foreach (var branch in branches)
            {
                var active = allBranches.Any(option => option.Id == branch)
                    && await usuarios.SucursalActivaAsync(branch, ct);
                if (!active)
                {
                    ModelState.AddModelError(nameof(model.Sucursales), "Una de las sucursales elegidas ya no está activa. Actualiza la página y vuelve a intentarlo.");
                    return await ViewAgain(uid, user, model, ct);
                }
            }
        }

        await repository.GuardarPermisosAsync(uid, requested, branches, User.FindFirstValue(ClaimTypes.NameIdentifier)!, ct);
        TempData["Success"] = $"Permisos y sucursales de {user.Usuario} guardados. Se aplican en la siguiente solicitud.";
        return RedirectToAction(nameof(Index), new { uid });
    }

    [HttpPost("restablecer")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Restablecer(string uid, CancellationToken ct)
    {
        var user = await usuarios.ObtenerAsync(uid, ct);
        if (user is null) return NotFound();
        if (user.Rol == "superadmin") return Forbid();
        await repository.RestablecerPermisosAsync(uid, User.FindFirstValue(ClaimTypes.NameIdentifier)!, ct);
        TempData["Success"] = $"Los permisos de {user.Usuario} ahora siguen la configuración base del rol {user.Rol}.";
        return RedirectToAction(nameof(Index), new { uid });
    }

    private async Task<IActionResult> ViewAgain(string uid, UsuarioResumen user, GuardarPermisosUsuarioViewModel posted, CancellationToken ct)
    {
        var state = await repository.PermisosAsync(uid, ct);
        var branches = await usuarios.SucursalesAsync(ct);
        var defaults = user.Rol == "superadmin" ? catalogo.CatalogoCompleto() : catalogo.PermisosBase(user.Rol);
        var selected = ModelState.ContainsKey(nameof(posted.Permisos))
            ? posted.Permisos.Where(x => !string.IsNullOrWhiteSpace(x)).ToHashSet(StringComparer.Ordinal)
            : state?.Personalizados == true ? state.Permisos.Intersect(defaults).ToHashSet(StringComparer.Ordinal) : defaults;
        var selectedBranches = posted.Sucursales.Count > 0 ? posted.Sucursales : state?.Sucursales ?? [];
        return View("Index", new PermisosUsuarioViewModel(user.Uid, user.Usuario, user.Rol, user.Rol == "superadmin",
            state?.Personalizados ?? false, selected, catalogo.ParaRol(user.Rol), branches, selectedBranches));
    }
}
