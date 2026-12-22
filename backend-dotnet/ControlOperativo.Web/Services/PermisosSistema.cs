using System.Reflection;
using ControlOperativo.Application.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.Routing;

namespace ControlOperativo.Web.Services;

public static class PermisoAccion
{
    public const string Ver = "ver";
    public const string Crear = "crear";
    public const string Editar = "editar";
    public const string Eliminar = "eliminar";
    public const string Autorizar = "autorizar";
    public const string Exportar = "exportar";

    public static readonly IReadOnlyList<(string Key, string Label)> Todas =
    [
        (Ver, "Visualizar"), (Crear, "Crear"), (Editar, "Editar"),
        (Eliminar, "Eliminar"), (Autorizar, "Autorizar"), (Exportar, "Exportar")
    ];
}

public sealed record PermisoModuloOpcion(string Key, string Nombre, IReadOnlySet<string> AccionesBase);
public sealed record PermisosUsuarioViewModel(string Uid, string Usuario, string Rol, bool EsSuperadmin,
    bool Personalizados, IReadOnlySet<string> Permisos, IReadOnlyList<PermisoModuloOpcion> Modulos,
    IReadOnlyList<SucursalOpcion> Sucursales, IReadOnlyList<string> SucursalesSeleccionadas);

/// <summary>
/// Proyecta las autorizaciones de rutas actuales como plantilla heredada por rol.
/// Los permisos individuales se guardan como una selección que solo puede restringir
/// las operaciones que el rol ya posee.
/// </summary>
public sealed class PermisosSistema(IActionDescriptorCollectionProvider descriptors)
{
    private sealed record AuthorizationMetadata(bool RequiresAuthentication, bool HasAnonymous,
        IReadOnlyList<string> Roles, Func<string, bool> RolesPermitidos);

    private static readonly IReadOnlyDictionary<string, (string Key, string Label)> ModuleLabels =
        new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase)
        {
            ["Abastecimiento"] = ("abastecimiento", "Abastecimiento"),
            ["Agenda"] = ("agenda", "Agenda"),
            ["AjustesInventario"] = ("ajustes-inventario", "Ajustes de inventario"),
            ["Mermas"] = ("mermas", "Mermas de inventario"),
            ["Bancos"] = ("bancos", "Bancos"), ["Bitacora"] = ("bitacora", "Bitácora"),
            ["Bodega"] = ("bodega", "Bodega central"), ["EquiposBodega"] = ("equipos-bodega", "Equipos autorizados de bodega"),
            ["Caja"] = ("caja", "Caja y cuadres"),
            ["CajaDocumentos"] = ("caja", "Caja y cuadres"),
            ["CargaInventario"] = ("cargas-inventario", "Cargas de inventario"),
            ["Clientes"] = ("clientes", "Clientes"), ["Cocina"] = ("cocina", "Cocina"),
            ["CocinaConfiguracion"] = ("cocina-configuracion", "Configuración de cocina"),
            ["Compras"] = ("compras-gastos", "Compras y gastos"),
            ["Gastos"] = ("compras-gastos", "Compras y gastos"),
            ["ReporteComprasGastos"] = ("compras-gastos", "Compras y gastos"),
            ["Comprobantes"] = ("comprobantes", "Comprobantes"),
            ["ConfiguracionComprobantes"] = ("comprobantes", "Comprobantes"),
            ["CuentasPorPagar"] = ("cuentas-por-pagar", "Cuentas por pagar"),
            ["Dashboard"] = ("dashboard", "Dashboard"), ["DashboardPreferences"] = ("dashboard", "Dashboard"),
            ["Depositos"] = ("depositos", "Depósitos"), ["Descuentos"] = ("descuentos", "Descuentos y cortesías"),
            ["HistorialPagos"] = ("historial-pagos", "Historial de pagos"),
            ["Liquidaciones"] = ("liquidaciones", "Liquidaciones"), ["Mesas"] = ("mesas", "Mesas"),
            ["PagosAdministrativos"] = ("pagos-administrativos", "Pagos administrativos"),
            ["PosPedidos"] = ("pedidos-pos", "Pedidos a bodega desde POS"),
            ["Pos"] = ("punto-venta", "Punto de venta"), ["PosComandas"] = ("punto-venta", "Punto de venta"),
            ["PosMesas"] = ("punto-venta", "Punto de venta"), ["PosGuias"] = ("punto-venta", "Punto de venta"),
            ["Productos"] = ("productos", "Productos y menú POS"), ["Presentaciones"] = ("productos", "Productos y menú POS"),
            ["ProductoFotos"] = ("productos", "Productos y menú POS"), ["Complementos"] = ("productos", "Productos y menú POS"),
            ["Proveedores"] = ("proveedores", "Proveedores"), ["Recetas"] = ("recetas", "Recetas y producción"),
            ["Reportes"] = ("reportes", "Reportes"), ["Resultados"] = ("reportes", "Reportes"),
            ["ReporteMensual"] = ("reporte-mensual", "Reporte mensual financiero"),
            ["ReportesBancarios"] = ("reportes", "Reportes"), ["Ventas"] = ("ventas", "Ventas recientes"),
            ["HistorialComandas"] = ("ventas", "Ventas recientes"), ["HistorialComandasConfiguracion"] = ("cocina-configuracion", "Configuración de comandas"), ["TicketsPdf"] = ("ventas", "Ventas recientes"), ["Sucursales"] = ("sucursales", "Sucursales"),
            ["TomasInventario"] = ("inventario", "Inventario"), ["TrasladosInventario"] = ("inventario", "Inventario"),
            ["Usuarios"] = ("usuarios", "Usuarios")
        };

    public IReadOnlyList<PermisoModuloOpcion> ParaRol(string role)
    {
        var permissions = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var descriptor in descriptors.ActionDescriptors.Items.OfType<ControllerActionDescriptor>())
        {
            var metadata = RolesDe(descriptor);
            if (metadata.HasAnonymous || !metadata.RequiresAuthentication || !metadata.RolesPermitidos(role)) continue;
            var module = Modulo(descriptor.ControllerName);
            if (module is null) continue;
            foreach (var method in MetodosHttp(descriptor))
            {
                var action = Operacion(descriptor.ActionName, method, descriptor.AttributeRouteInfo?.Template);
                if (!permissions.TryGetValue(module.Value.Key, out var allowed))
                    permissions[module.Value.Key] = allowed = new HashSet<string>(StringComparer.Ordinal);
                allowed.Add(action);
            }
        }

        return permissions.Select(pair =>
            {
                var label = ModuleLabels.Values.FirstOrDefault(x => x.Key == pair.Key).Label ?? pair.Key;
                return new PermisoModuloOpcion(pair.Key, label, pair.Value);
            })
            .OrderBy(x => x.Nombre, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
    }

    public string? Clave(ControllerActionDescriptor descriptor, string? method = null)
    {
        var module = Modulo(descriptor.ControllerName);
        if (module is null) return null;
        method ??= MetodosHttp(descriptor).FirstOrDefault() ?? "GET";
        return $"{module.Value.Key}:{Operacion(descriptor.ActionName, method, descriptor.AttributeRouteInfo?.Template)}";
    }

    public string? Clave(string controller, string action, string method = "GET")
    {
        var descriptor = descriptors.ActionDescriptors.Items.OfType<ControllerActionDescriptor>()
            .FirstOrDefault(candidate => candidate.ControllerName.Equals(controller, StringComparison.OrdinalIgnoreCase)
                && candidate.ActionName.Equals(action, StringComparison.OrdinalIgnoreCase)
                && MetodosHttp(candidate).Contains(method, StringComparer.OrdinalIgnoreCase));
        if (descriptor is not null) return Clave(descriptor, method);
        var module = Modulo(controller);
        return module is null ? null : $"{module.Value.Key}:{Operacion(action, method)}";
    }

    public IReadOnlySet<string> PermisosBase(string role) => ParaRol(role)
        .SelectMany(module => module.AccionesBase.Select(action => $"{module.Key}:{action}"))
        .ToHashSet(StringComparer.Ordinal);

    public IReadOnlySet<string> CatalogoCompleto() => descriptors.ActionDescriptors.Items
        .OfType<ControllerActionDescriptor>()
        .SelectMany(descriptor => MetodosHttp(descriptor).Select(method => Clave(descriptor, method)))
        .Where(key => key is not null)
        .Select(key => key!)
        .ToHashSet(StringComparer.Ordinal);

    public static string Operacion(string action, string method, string? routeTemplate = null)
    {
        var name = action.ToLowerInvariant();
        var route = (routeTemplate ?? "").ToLowerInvariant();
        var routeAction = route.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .LastOrDefault(segment => !segment.StartsWith('{') && segment.Length > 0) ?? "";
        var operation = $"{routeAction} {name}";
        if (Contiene(operation, "excel", "csv", "pdf", "export", "descargar", "imprimir", "reimprimir")) return PermisoAccion.Exportar;
        if (Contiene(operation, "buscar", "verificar", "validar", "datos", "resumen", "consulta", "opciones", "contexto", "impresoras", "listas", "estadoactual")) return PermisoAccion.Ver;
        if (Contiene(operation, "anular", "eliminar", "borrar", "cancelar", "desactivar", "deshabilitar", "descartar", "revertir", "desvincular")) return PermisoAccion.Eliminar;
        if (Contiene(operation, "autorizar", "aprobar", "revisar", "liquidar", "conciliar", "decidir", "confirmar", "aceptar", "rechazar", "resolver", "cerrar", "finalizar", "completar", "publicar", "recibir", "entregar", "despachar")) return PermisoAccion.Autorizar;
        if (Contiene(operation, "editar", "actualizar", "modificar", "configurar", "asignar", "cambiar", "restablecer", "desbloquear", "reordenar", "precio", "ajustar", "preferencias", "sonido", "enrutamiento", "vencimiento", "transferir", "corregir")) return PermisoAccion.Editar;
        if (Contiene(operation, "crear", "nuevo", "nueva", "registrar", "agregar", "abrir", "iniciar", "preparar", "producir", "enviar", "importar", "cargar", "accion-masiva", "borrador", "contar")) return PermisoAccion.Crear;
        if (name.Contains("pagar", StringComparison.Ordinal) && !method.Equals("GET", StringComparison.OrdinalIgnoreCase)) return PermisoAccion.Crear;
        if (method.Equals("GET", StringComparison.OrdinalIgnoreCase) || method.Equals("HEAD", StringComparison.OrdinalIgnoreCase)) return PermisoAccion.Ver;
        return method.Equals("POST", StringComparison.OrdinalIgnoreCase) || method.Equals("PUT", StringComparison.OrdinalIgnoreCase)
            || method.Equals("PATCH", StringComparison.OrdinalIgnoreCase) || method.Equals("DELETE", StringComparison.OrdinalIgnoreCase)
            ? PermisoAccion.Editar : PermisoAccion.Ver;
    }

    private static bool Contiene(string value, params string[] parts) => parts.Any(value.Contains);

    private static (string Key, string Label)? Modulo(string controller) =>
        ModuleLabels.TryGetValue(controller, out var module) ? module : null;

    private static IEnumerable<string> MetodosHttp(ControllerActionDescriptor descriptor)
    {
        var attributes = descriptor.MethodInfo.GetCustomAttributes(true).OfType<IActionHttpMethodProvider>().ToArray();
        var methods = attributes.SelectMany(x => x.HttpMethods).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return methods.Length == 0 ? ["GET"] : methods;
    }

    private static AuthorizationMetadata RolesDe(ControllerActionDescriptor descriptor)
    {
        var controller = descriptor.ControllerTypeInfo;
        var data = controller.GetCustomAttributes(true).OfType<IAuthorizeData>()
            .Concat(descriptor.MethodInfo.GetCustomAttributes(true).OfType<IAuthorizeData>()).ToArray();
        var anonymous = controller.GetCustomAttributes<AllowAnonymousAttribute>(true).Any()
            || descriptor.MethodInfo.GetCustomAttributes<AllowAnonymousAttribute>(true).Any();
        var roles = data.Where(x => !string.IsNullOrWhiteSpace(x.Roles))
            .Select(x => x.Roles!.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .SelectMany(x => x)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return new AuthorizationMetadata(data.Length > 0, anonymous, roles,
            role => data.Where(x => !string.IsNullOrWhiteSpace(x.Roles))
                .All(x => x.Roles!.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Contains(role, StringComparer.OrdinalIgnoreCase))
                && (roles.Length == 0 || roles.Contains(role, StringComparer.OrdinalIgnoreCase)));
    }
}

public static class PermisosClaimsExtensions
{
    public const string CustomClaim = "permisos_personalizados";
    public const string PermissionClaim = "permiso_usuario";

    public static bool PuedeAcceder(this System.Security.Claims.ClaimsPrincipal principal, string module, string action)
    {
        if (principal.IsInRole("superadmin")) return true;
        var identity = principal.Identity as System.Security.Claims.ClaimsIdentity;
        if (identity?.FindFirst(CustomClaim)?.Value != "true") return true;
        var key = $"{module}:{action}";
        return identity.FindAll(PermissionClaim).Any(x => string.Equals(x.Value, key, StringComparison.Ordinal));
    }
}
