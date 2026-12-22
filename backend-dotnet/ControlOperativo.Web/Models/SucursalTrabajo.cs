using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.EntityFrameworkCore;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Infrastructure.Persistence;
using Microsoft.Extensions.Primitives;
using System.Security.Claims;
using System.Text.Json;

namespace ControlOperativo.Web.Models;

public static class SucursalTrabajo
{
    public const string Cookie = "ControlOperativo.SucursalTrabajo";
    public const string Selector = "sucursalTrabajo";
    public const string SucursalAccesoClaim = "sucursal_acceso";
    public static string Actual(HttpContext context) => context.Request.Cookies[Cookie] ?? "all";
    public static bool PermiteOperacion(HttpContext context, string sucursalId)
    {
        if (context.User.IsInRole("superadmin"))
            return Actual(context) == "all" || Actual(context) == sucursalId || UbicacionInventario.EsBodega(sucursalId);
        var identity = context.User.Identities.FirstOrDefault(x => x.IsAuthenticated);
        var selected = identity?.FindFirst("sucursal_id")?.Value;
        // El middleware valida la membresía de la sucursal contra la cuenta y después
        // establece sucursal_id como el contexto firmado de esta solicitud.
        return selected == sucursalId;
    }

    private static readonly HashSet<string> OperacionesPorSucursal = new(StringComparer.OrdinalIgnoreCase)
    {
        "AjustesInventario", "Caja", "CargaInventario", "CocinaConfiguracion", "Compras",
        "ConfiguracionComprobantes", "CuentasPorPagar", "Depositos", "Gastos",
        "Mesas", "PagosAdministrativos", "TomasInventario"
    };

    public static async Task AplicarAsync(HttpContext context, Func<Task> next)
    {
        var endpoint = context.GetEndpoint();
        if (context.User.Identity?.IsAuthenticated != true
            || endpoint?.Metadata.GetMetadata<ControllerActionDescriptor>() is not { } action
            || endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null
            || action.ControllerName.Equals("Cuenta", StringComparison.OrdinalIgnoreCase)
            || (action.ControllerName.Equals("Home", StringComparison.OrdinalIgnoreCase) && action.ActionName.Equals("Error", StringComparison.OrdinalIgnoreCase)))
        {
            await next();
            return;
        }

        var request = context.Request;
        var db = context.RequestServices.GetRequiredService<ControlOperativoDbContext>();
        var isSuperadmin = context.User.IsInRole("superadmin");
        var isWarehouse = context.User.IsInRole("inventario");
        var uid = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        var permittedBranches = new HashSet<string>(StringComparer.Ordinal);
        string? primaryBranch = context.User.FindFirst("sucursal_id")?.Value;
        if (!isSuperadmin && !isWarehouse && uid is not null)
        {
            var access = await db.Usuarios.AsNoTracking().Where(x => x.Uid == uid)
                .Select(x => new { x.SucursalesAccesoJson, x.SucursalId }).FirstOrDefaultAsync(context.RequestAborted);
            if (access is not null)
            {
                try
                {
                    foreach (var permittedBranch in JsonSerializer.Deserialize<string[]>(access.SucursalesAccesoJson) ?? [])
                        if (!string.IsNullOrWhiteSpace(permittedBranch)) permittedBranches.Add(permittedBranch);
                }
                catch (JsonException) { }
                primaryBranch = access.SucursalId;
                if (context.User.IsInRole("encargado") || context.User.IsInRole("produccion")) permittedBranches.Clear();
                if (permittedBranches.Count == 0 && !string.IsNullOrWhiteSpace(primaryBranch)) permittedBranches.Add(primaryBranch);
            }
        }

        var selection = request.Query[Selector].ToString();
        var branch = isSuperadmin ? Actual(context) : primaryBranch ?? "all";
        if (!isSuperadmin && !isWarehouse)
        {
            if (permittedBranches.Count == 0)
            {
                if (request.Path.StartsWithSegments("/usuarios")) { await next(); return; }
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                context.Response.ContentType = "text/plain; charset=utf-8";
                await context.Response.WriteAsync("Tu cuenta no tiene sucursales autorizadas. Solicita al superadministrador que revise tus accesos.");
                return;
            }
            var savedBranch = Actual(context);
            if (savedBranch != "all" && permittedBranches.Contains(savedBranch)) branch = savedBranch;
            else if (string.IsNullOrWhiteSpace(branch) || branch == "all" || !permittedBranches.Contains(branch))
                branch = permittedBranches.First();
        }

        if (HttpMethods.IsGet(request.Method) && selection.Length != 0)
        {
            var isActive = selection == "all"
                ? isSuperadmin
                : await db.Sucursales.AnyAsync(s => s.Id == selection && s.Activa, context.RequestAborted);
            if (!isActive || (!isSuperadmin && !isWarehouse && !permittedBranches.Contains(selection)))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }
            branch = selection;
            context.Response.Cookies.Append(Cookie, branch, new CookieOptions
            {
                HttpOnly = true, SameSite = SameSiteMode.Lax, Secure = request.IsHttps, Path = "/"
            });
            var query = request.Query.Where(pair => pair.Key != Selector && !pair.Key.Equals("sucursalId", StringComparison.OrdinalIgnoreCase))
                .SelectMany(pair => pair.Value.Select(value => new KeyValuePair<string, string?>(pair.Key, value)));
            var url = request.PathBase.Add(request.Path).ToString();
            context.Response.Redirect(url + QueryString.Create(query.Append(new("sucursalId", branch))));
            return;
        }

        var scopedBranch = isSuperadmin ? branch : !isWarehouse ? branch : null;
        var requestedBranch = request.Query["sucursalId"].ToString();
        if (!isSuperadmin && !isWarehouse && requestedBranch == "all")
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsync("Tu cuenta no tiene acceso a todas las sucursales. Selecciona una sucursal autorizada.");
            return;
        }
        if (!string.IsNullOrWhiteSpace(requestedBranch) && requestedBranch != "all")
        {
            if (!isSuperadmin && !isWarehouse && !permittedBranches.Contains(requestedBranch))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsync("No tienes acceso a la sucursal solicitada.");
                return;
            }
            if (!isSuperadmin && !isWarehouse && scopedBranch is not null && scopedBranch != requestedBranch)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                await context.Response.WriteAsync("La sucursal seleccionada para esta operación no coincide con tu sucursal de trabajo. Cambia primero la sucursal de trabajo y vuelve a intentarlo.");
                return;
            }
            if (!isSuperadmin && !isWarehouse) scopedBranch = requestedBranch;
            else if (isSuperadmin && branch != "all" && requestedBranch != branch &&
                     !UbicacionInventario.EsBodega(requestedBranch) &&
                     action.Parameters.Any(p => p.Name.Equals("sucursalId", StringComparison.OrdinalIgnoreCase)))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                await context.Response.WriteAsync("La sucursal del filtro no coincide con Sucursal de trabajo. Cambia la sucursal activa y vuelve a consultar.");
                return;
            }
        }

        ApplyBranchClaims(context, scopedBranch, isSuperadmin ? [] : permittedBranches);
        if (!isSuperadmin && !isWarehouse && scopedBranch is not null && Actual(context) != scopedBranch)
        {
            context.Response.Cookies.Append(Cookie, scopedBranch, new CookieOptions
            {
                HttpOnly = true, SameSite = SameSiteMode.Lax, Secure = request.IsHttps, Path = "/"
            });
        }

        if (HttpMethods.IsGet(request.Method) && scopedBranch is not null && scopedBranch != "all" &&
            action.Parameters.Any(p => p.Name.Equals("sucursalId", StringComparison.OrdinalIgnoreCase)) &&
            string.IsNullOrWhiteSpace(request.Query["sucursalId"]))
        {
            var query = request.Query.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
            query["sucursalId"] = new StringValues(scopedBranch);
            request.Query = new QueryCollection(query);
        }

        if (HttpMethods.IsPost(request.Method) && request.HasFormContentType)
        {
            var form = await request.ReadFormAsync(context.RequestAborted);
            var targets = form.Where(pair => pair.Key.Equals("SucursalId", StringComparison.OrdinalIgnoreCase) ||
                                             pair.Key.Equals("Formulario.SucursalId", StringComparison.OrdinalIgnoreCase))
                .SelectMany(pair => pair.Value).Where(value => !string.IsNullOrWhiteSpace(value)).Distinct().ToArray();
            var targetsOutOfScope = targets.Any(target => target == "all"
                || (!isSuperadmin && !isWarehouse && !permittedBranches.Contains(target!))
                || (scopedBranch is not null && scopedBranch != "all" && scopedBranch != target
                    && !(isSuperadmin && UbicacionInventario.EsBodega(target))
                    && (isSuperadmin || !isWarehouse)));
            var protectedOperation = OperacionesPorSucursal.Contains(action.ControllerName)
                || (action.ControllerName == "Productos" && request.Path.StartsWithSegments("/productos/menu-pos"));
            var esTomaBodegaSuperadmin = isSuperadmin
                && targets.Length == 0
                && action.ControllerName.Equals("TomasInventario", StringComparison.OrdinalIgnoreCase)
                && request.RouteValues.TryGetValue("id", out var rawTomaId)
                && rawTomaId is string tomaId
                && !string.IsNullOrWhiteSpace(tomaId)
                && await db.TomasInventario.AsNoTracking().AnyAsync(
                    t => t.Id == tomaId && t.SucursalId == UbicacionInventario.BodegaCentralId,
                    context.RequestAborted);
            if (targets.Length > 1 || targetsOutOfScope || (protectedOperation && targets.Length == 0 && !isWarehouse && !esTomaBodegaSuperadmin && scopedBranch == "all"))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                context.Response.ContentType = "text/plain; charset=utf-8";
                await context.Response.WriteAsync("La sucursal de la operación no coincide con tus sucursales autorizadas o con Sucursal de trabajo. Selecciona la sucursal correcta y vuelve a intentarlo.");
                return;
            }
        }

        await next();
    }

    private static void ApplyBranchClaims(HttpContext context, string? selectedBranch, IEnumerable<string> accessibleBranches)
    {
        var identity = context.User.Identities.FirstOrDefault(x => x.IsAuthenticated);
        if (identity is null) return;
        foreach (var claim in identity.FindAll("sucursal_id").ToArray()) identity.RemoveClaim(claim);
        foreach (var claim in identity.FindAll(SucursalAccesoClaim).ToArray()) identity.RemoveClaim(claim);
        if (!string.IsNullOrWhiteSpace(selectedBranch) && selectedBranch != "all")
            identity.AddClaim(new Claim("sucursal_id", selectedBranch));
        foreach (var branch in accessibleBranches.Distinct(StringComparer.Ordinal))
            identity.AddClaim(new Claim(SucursalAccesoClaim, branch));
    }
}
