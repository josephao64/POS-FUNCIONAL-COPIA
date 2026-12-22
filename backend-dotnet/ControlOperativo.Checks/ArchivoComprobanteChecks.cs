using System.Reflection;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Web.Controllers;
using Microsoft.AspNetCore.Authorization;

public static class ArchivoComprobanteChecks
{
    public static void Run()
    {
        static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
            Console.WriteLine("OK: " + message);
        }

        var png = new byte[] { 137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 0 };
        var jpg = new byte[] { 0xff, 0xd8, 0xff, 0xe0, 0, 0 };
        var pdf = "%PDF-1.7\n"u8.ToArray();
        var webp = "RIFF\0\0\0\0WEBPVP8 "u8.ToArray();
        Check(ComprobanteReglas.DetectarMime(png) == "image/png", "Un PNG se reconoce por su contenido");
        Check(ComprobanteReglas.DetectarMime(jpg) == "image/jpeg", "Un JPG se reconoce por su contenido");
        Check(ComprobanteReglas.DetectarMime(pdf) == "application/pdf", "Un PDF se reconoce por su contenido");
        Check(ComprobanteReglas.DetectarMime(webp) == "image/webp", "Un WEBP se reconoce por su contenido");
        Check(ComprobanteReglas.DetectarMime("<html><script>alert(1)</script></html>"u8) is null, "Un HTML disfrazado de imagen se rechaza");
        Check(ComprobanteReglas.DetectarMime("MZ\x90\0"u8) is null, "Un ejecutable se rechaza");
        Check(ComprobanteReglas.DetectarMime(ReadOnlySpan<byte>.Empty) is null, "Un archivo vacío se rechaza");

        Check(ComprobanteReglas.PuedeLeer(true, null, null), "Administración lee un archivo sin sucursal");
        Check(!ComprobanteReglas.PuedeLeer(false, "que-taco-1", null), "Un cajero no lee archivos sin sucursal");
        Check(ComprobanteReglas.PuedeLeer(false, "que-taco-1", "que-taco-1"), "Un cajero lee los archivos de su sucursal");
        Check(!ComprobanteReglas.PuedeLeer(false, "que-taco-1", "que-taco-2"), "Un cajero no lee archivos de otra sucursal");
        Check(!ComprobanteReglas.PuedeLeer(false, null, "que-taco-2"), "Un usuario sin sucursal no lee archivos de una sucursal");
        Check(ComprobanteReglas.PuedeLeer(false, "que-taco-1", ComprobanteReglas.Compartido), "El logo compartido lo lee cualquier rol autenticado");

        var controller = typeof(ComprobantesController);
        var roles = controller.GetCustomAttribute<AuthorizeAttribute>()?.Roles ?? "";
        Check(roles.Split(',').Order().SequenceEqual(["admin", "inventario", "superadmin", "viewer"]), "Los comprobantes se restringen a roles autorizados, incluido el encargado de bodega");
        Check(controller.GetCustomAttribute<AllowAnonymousAttribute>() is null
            && controller.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .All(m => m.GetCustomAttribute<AllowAnonymousAttribute>() is null),
            "Ninguna ruta de comprobantes permite acceso anónimo");
    }
}
