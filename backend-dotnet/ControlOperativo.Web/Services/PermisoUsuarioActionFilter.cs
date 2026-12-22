using System.Security.Claims;
using ControlOperativo.Application.Abstractions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;

namespace ControlOperativo.Web.Services;

public sealed class PermisoUsuarioActionFilter(IUsuariosRepository usuarios, PermisosSistema catalogo) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var principal = context.HttpContext.User;
        var role = principal.FindFirstValue(ClaimTypes.Role);
        var uid = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(uid) || string.IsNullOrWhiteSpace(role) || role == "superadmin")
        {
            await next();
            return;
        }

        var permissionState = await usuarios.PermisosAsync(uid, context.HttpContext.RequestAborted);
        if (permissionState is null)
        {
            context.Result = new ForbidResult();
            return;
        }

        var roleDefaults = catalogo.PermisosBase(role);
        ApplyPermissionClaims(principal, permissionState, roleDefaults);
        if (!permissionState.Personalizados)
        {
            await next();
            return;
        }

        if (context.ActionDescriptor is not ControllerActionDescriptor descriptor || descriptor.ControllerName is "Cuenta" or "Home")
        {
            await next();
            return;
        }

        var method = context.HttpContext.Request.Method;
        var permission = catalogo.Clave(descriptor, method);
        if (permission is null || !roleDefaults.Contains(permission) || !permissionState.Permisos.Contains(permission))
        {
            context.Result = new ForbidResult();
            return;
        }

        await next();
    }

    private static void ApplyPermissionClaims(ClaimsPrincipal principal, EstadoPermisosUsuario state, IReadOnlySet<string> roleDefaults)
    {
        var identity = principal.Identities.FirstOrDefault(x => x.IsAuthenticated);
        if (identity is null) return;
        foreach (var claim in identity.FindAll(PermisosClaimsExtensions.CustomClaim).ToArray()) identity.RemoveClaim(claim);
        foreach (var claim in identity.FindAll(PermisosClaimsExtensions.PermissionClaim).ToArray()) identity.RemoveClaim(claim);
        if (!state.Personalizados) return;
        identity.AddClaim(new Claim(PermisosClaimsExtensions.CustomClaim, "true"));
        foreach (var permission in state.Permisos.Intersect(roleDefaults, StringComparer.Ordinal))
            identity.AddClaim(new Claim(PermisosClaimsExtensions.PermissionClaim, permission));
    }
}
