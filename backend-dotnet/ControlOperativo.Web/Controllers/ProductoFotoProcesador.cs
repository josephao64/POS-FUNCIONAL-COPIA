using SkiaSharp;

namespace ControlOperativo.Web.Controllers;

public static class ProductoFotoProcesador
{
    public static async Task<byte[]> ProcesarAsync(IFormFile file, CancellationToken ct)
    {
        if (file.Length <= 0 || file.Length > 5 * 1024 * 1024)
            throw new InvalidOperationException("Selecciona una imagen de hasta 5 MB.");
        await using var input = file.OpenReadStream();
        using var memory = new MemoryStream();
        await input.CopyToAsync(memory, ct);
        if (memory.Length > 5 * 1024 * 1024) throw new InvalidOperationException("La imagen supera 5 MB.");
        memory.Position = 0;
        using var codec = SKCodec.Create(memory);
        if (codec is null || codec.EncodedFormat is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png or SKEncodedImageFormat.Webp))
            throw new InvalidOperationException("Selecciona una imagen JPG, PNG o WEBP válida.");
        var info = codec.Info;
        if (info.Width <= 0 || info.Height <= 0 || (long)info.Width * info.Height > 20000000)
            throw new InvalidOperationException("La imagen debe tener como máximo 20 megapíxeles.");
        using var original = SKBitmap.Decode(codec);
        if (original is null) throw new InvalidOperationException("No se pudo leer la imagen seleccionada.");
        var scale = Math.Min(1d, 1200d / Math.Max(info.Width, info.Height));
        var width = Math.Max(1, (int)Math.Round(info.Width * scale));
        var height = Math.Max(1, (int)Math.Round(info.Height * scale));
        using var resized = original.Resize(new SKImageInfo(width, height), SKSamplingOptions.Default);
        if (resized is null) throw new InvalidOperationException("No se pudo ajustar la imagen seleccionada.");
        using var image = SKImage.FromBitmap(resized);
        using var encoded = image.Encode(SKEncodedImageFormat.Webp, 80);
        return encoded?.ToArray() ?? throw new InvalidOperationException("No se pudo comprimir la imagen seleccionada.");
    }
}
