using System.Security.Claims;

namespace ControlOperativo.Web.Security;

public static class ComprobanteAlcance
{
    /// <summary>Sucursal con la que se guarda un archivo subido por el usuario; superadmin no queda atado a una.</summary>
    public static string? SucursalDeArchivo(this ClaimsPrincipal user) =>
        user.IsInRole("superadmin") ? null : user.IsInRole("inventario")
            ? ControlOperativo.Domain.Entities.UbicacionInventario.BodegaCentralId : user.FindFirst("sucursal_id")?.Value;

    public static bool PuedeLeerArchivo(this ClaimsPrincipal user, string? sucursalArchivo) => user.IsInRole("inventario")
        ? ControlOperativo.Domain.Entities.UbicacionInventario.EsBodega(sucursalArchivo)
        : ControlOperativo.Domain.Entities.ComprobanteReglas.PuedeLeer(
            user.IsInRole("superadmin") || user.IsInRole("admin"), user.FindFirst("sucursal_id")?.Value, sucursalArchivo);
}
