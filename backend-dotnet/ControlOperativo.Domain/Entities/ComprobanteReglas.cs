namespace ControlOperativo.Domain.Entities;

public static class ComprobanteReglas
{
    /// <summary>Archivos que cualquier rol autenticado puede leer, como el logo de una sucursal.</summary>
    public const string Compartido = "*";

    /// <summary>Tipo real del archivo según su contenido: PDF, JPG, PNG o WEBP. Cualquier otro devuelve null.</summary>
    public static string? DetectarMime(ReadOnlySpan<byte> b)
    {
        if (b.Length >= 5 && b[0] == '%' && b[1] == 'P' && b[2] == 'D' && b[3] == 'F' && b[4] == '-') return "application/pdf";
        if (b.Length >= 3 && b[0] == 0xff && b[1] == 0xd8 && b[2] == 0xff) return "image/jpeg";
        if (b.Length >= 8 && b[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) return "image/png";
        if (b.Length >= 12 && b[..4].SequenceEqual("RIFF"u8) && b.Slice(8, 4).SequenceEqual("WEBP"u8)) return "image/webp";
        return null;
    }

    public static string Extension(string mime) => mime switch
    {
        "application/pdf" => ".pdf",
        "image/jpeg" => ".jpg",
        "image/png" => ".png",
        "image/webp" => ".webp",
        _ => ""
    };

    /// <summary>Administración lee cualquier archivo; el cajero solo los de su sucursal o los compartidos.</summary>
    public static bool PuedeLeer(bool esAdministrador, string? sucursalUsuario, string? sucursalArchivo)
    {
        if (esAdministrador) return true;
        if (string.IsNullOrEmpty(sucursalArchivo)) return false;
        return sucursalArchivo == Compartido || (!string.IsNullOrEmpty(sucursalUsuario) && sucursalArchivo == sucursalUsuario);
    }
}
