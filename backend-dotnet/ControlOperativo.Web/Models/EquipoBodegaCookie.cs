namespace ControlOperativo.Web.Models;

/// <summary>
/// Llave del equipo autorizado para despachar y recibir mercadería de Bodega Central. Se guarda en una cookie
/// HttpOnly; el backend solo conoce su hash y la valida en cada despacho, recepción y devolución.
/// </summary>
public static class EquipoBodegaCookie
{
    public const string Nombre = "co_equipo_bodega";

    public static string? Leer(HttpRequest request) =>
        request.Cookies.TryGetValue(Nombre, out var valor) && !string.IsNullOrWhiteSpace(valor) ? valor : null;

    public static void Guardar(HttpResponse response, string llave, bool https) =>
        response.Cookies.Append(Nombre, llave, new CookieOptions
        {
            HttpOnly = true, Secure = https, SameSite = SameSiteMode.Strict, Path = "/",
            IsEssential = true, Expires = DateTimeOffset.UtcNow.AddYears(2)
        });

    public static void Quitar(HttpResponse response) => response.Cookies.Delete(Nombre, new CookieOptions { Path = "/" });
}
