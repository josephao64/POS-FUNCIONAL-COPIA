using System.Reflection;
using ControlOperativo.Application.Abstractions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.Routing;
using System.Security.Claims;
using ControlOperativo.Web.Models;
using ControlOperativo.Web.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Controllers;

public static class PermisosChecks
{
    public static void Run()
    {
        Verify(PermisosSistema.Operacion("Index", "GET") == PermisoAccion.Ver,
            "La consulta de un módulo se clasifica como visualización");
        Verify(PermisosSistema.Operacion("Editar", "GET") == PermisoAccion.Editar,
            "La apertura de un formulario de edición requiere permiso de edición");
        Verify(PermisosSistema.Operacion("Nuevo", "GET") == PermisoAccion.Crear,
            "La apertura de un formulario de alta requiere permiso de creación");
        Verify(PermisosSistema.Operacion("ExportarExcel", "GET") == PermisoAccion.Exportar,
            "Las descargas se clasifican como exportación");
        Verify(PermisosSistema.Operacion("Crear", "POST") == PermisoAccion.Crear,
            "Las altas se clasifican como creación");
        Verify(PermisosSistema.Operacion("Editar", "POST") == PermisoAccion.Editar,
            "Los cambios se clasifican como edición");
        Verify(PermisosSistema.Operacion("Anular", "POST") == PermisoAccion.Eliminar,
            "Las anulaciones se clasifican como eliminación");
        Verify(PermisosSistema.Operacion("Liquidar", "POST") == PermisoAccion.Autorizar,
            "Las liquidaciones se clasifican como autorización");
        Verify(PermisosSistema.Operacion("Guardar", "POST", "nueva") == PermisoAccion.Crear,
            "La ruta de alta se clasifica como creación aunque la acción se llame Guardar");
        Verify(PermisosSistema.Operacion("Guardar", "POST", "{id}/editar") == PermisoAccion.Editar,
            "La ruta de edición se clasifica como edición aunque la acción se llame Guardar");

        var customUser = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(ClaimTypes.Role, "admin"),
            new Claim(PermisosClaimsExtensions.CustomClaim, "true"),
            new Claim(PermisosClaimsExtensions.PermissionClaim, "compras-gastos:ver"),
            new Claim(PermisosClaimsExtensions.PermissionClaim, "compras-gastos:crear")
        ], "checks"));
        Verify(customUser.PuedeAcceder("compras-gastos", "crear"),
            "El usuario personalizado conserva la acción marcada en su cuenta");
        Verify(!customUser.PuedeAcceder("compras-gastos", "eliminar"),
            "El usuario personalizado no obtiene acciones que no tiene marcadas");

        var superadmin = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(ClaimTypes.Role, "superadmin"),
            new Claim(PermisosClaimsExtensions.CustomClaim, "true")
        ], "checks"));
        Verify(superadmin.PuedeAcceder("compras-gastos", "eliminar"),
            "El superadministrador conserva acceso completo sin restricciones individuales");

        var descriptors = typeof(ControlOperativo.Web.Controllers.PosController).Assembly.GetTypes()
            .Where(type => typeof(ControllerBase).IsAssignableFrom(type) && !type.IsAbstract)
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(method => method.GetCustomAttributes().OfType<IActionHttpMethodProvider>().Any())
                .Select(method => (ActionDescriptor)new ControllerActionDescriptor
                {
                    ControllerName = type.Name.Replace("Controller", ""), ControllerTypeInfo = type.GetTypeInfo(),
                    ActionName = method.Name, MethodInfo = method,
                    AttributeRouteInfo = new() { Template = method.GetCustomAttributes().OfType<IRouteTemplateProvider>().FirstOrDefault()?.Template }
                })).ToArray();
        var catalog = new PermisosSistema(new CheckActionDescriptors(descriptors));
        var production = catalog.PermisosBase("produccion");
        Verify(production.Count > 0 && production.All(key => key.StartsWith("recetas:", StringComparison.Ordinal) || key.StartsWith("mermas:", StringComparison.Ordinal))
            && production.Contains("mermas:ver") && production.Contains("mermas:crear")
            && !production.Contains("recetas:editar") && !production.Contains("recetas:eliminar"),
            "Producción accede a insumos y mermas sin vender ni editar recetas maestras");
        var manager = catalog.PermisosBase("encargado");
        Verify(manager.Contains("compras-gastos:ver") && manager.Contains("caja:ver")
            && !manager.Any(key => key.StartsWith("punto-venta:") || key.StartsWith("bancos:") || key.StartsWith("sucursales:") || key.StartsWith("bitacora:")),
            "Encargado administra operaciones de sucursal sin vender ni administrar configuraciones globales");
        Verify(catalog.CatalogoCompleto().IsSubsetOf(catalog.PermisosBase("superadmin")),
            "Superadmin conserva todas las operaciones del catálogo de permisos");
        Verify(!ReglasMesas.EsCuentaHistorica("Abierta", false, null, esParaLlevar: true)
            && ReglasMesas.EsCuentaHistorica("Pagada", false, DateTime.UtcNow, esParaLlevar: true),
            "Para llevar abierto puede recuperarse sin permiso de consulta de históricos");
        Verify(!ReglasMesas.DebeMantenerMesaOcupadaAlCobrar(true, tieneMesa: false)
            && ReglasMesas.DebeMantenerMesaOcupadaAlCobrar(true),
            "El cobro para llevar permite nueva orden y conserva la política de ocupación de mesas");

        var nuevaCuenta = new ControlOperativo.Domain.Entities.UsuarioCuenta();
        Verify(nuevaCuenta.PermisosJson == "[]" && nuevaCuenta.SucursalesAccesoJson == "[]",
            "Las cuentas nuevas inicializan permisos_json y sucursales_acceso_json como arreglo JSON no nulo");

        var anonLoginCtx = new DefaultHttpContext();
        anonLoginCtx.Request.Path = "/cuenta/ingresar";
        anonLoginCtx.SetEndpoint(new Endpoint(_ => Task.CompletedTask,
            new EndpointMetadataCollection(new ControllerActionDescriptor { ControllerName = "Cuenta", ActionName = "Ingresar" }),
            "Cuenta.Ingresar"));
        var anonPassed = false;
        SucursalTrabajo.AplicarAsync(anonLoginCtx, () => { anonPassed = true; return Task.CompletedTask; }).GetAwaiter().GetResult();
        Verify(anonPassed && anonLoginCtx.Response.StatusCode == StatusCodes.Status200OK,
            "SucursalTrabajo permite acceder a /cuenta/ingresar sin iniciar sesión");

        var authLogoutCtx = new DefaultHttpContext();
        authLogoutCtx.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "admin")], "checks"));
        authLogoutCtx.Request.Path = "/cuenta/salir";
        authLogoutCtx.SetEndpoint(new Endpoint(_ => Task.CompletedTask,
            new EndpointMetadataCollection(new ControllerActionDescriptor { ControllerName = "Cuenta", ActionName = "Salir" }),
            "Cuenta.Salir"));
        var logoutPassed = false;
        SucursalTrabajo.AplicarAsync(authLogoutCtx, () => { logoutPassed = true; return Task.CompletedTask; }).GetAwaiter().GetResult();
        Verify(logoutPassed && authLogoutCtx.Response.StatusCode == StatusCodes.Status200OK,
            "SucursalTrabajo permite cerrar sesión y acceder al controlador Cuenta sin bloquear por sucursal");
    }

    private sealed class CheckActionDescriptors(IReadOnlyList<ActionDescriptor> items) : IActionDescriptorCollectionProvider
    {
        public ActionDescriptorCollection ActionDescriptors { get; } = new(items, 1);
    }

    private static void Verify(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException(description);
        Console.WriteLine($"OK: {description}");
    }
}
