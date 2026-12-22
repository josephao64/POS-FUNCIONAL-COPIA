using ControlOperativo.Web.Controllers;
using Microsoft.AspNetCore.Http;
using SkiaSharp;

internal static class ProductoFotoChecks
{
    public static async Task RunAsync()
    {
        foreach (var format in new[] { SKEncodedImageFormat.Jpeg, SKEncodedImageFormat.Png, SKEncodedImageFormat.Webp })
        {
            using var bitmap = new SKBitmap(1600, 800);
            using var canvas = new SKCanvas(bitmap);
            canvas.Clear(SKColors.Coral);
            using var image = SKImage.FromBitmap(bitmap);
            using var encoded = image.Encode(format, 90);
            using var input = new MemoryStream(encoded.ToArray());
            var file = new FormFile(input, 0, input.Length, "Foto", "foto");
            var result = await ProductoFotoProcesador.ProcesarAsync(file, default);
            using var codec = SKCodec.Create(new MemoryStream(result));
            if (codec is null || codec.EncodedFormat != SKEncodedImageFormat.Webp || codec.Info.Width != 1200 || codec.Info.Height != 600)
                throw new Exception($"No se procesó correctamente {format}.");
            Console.WriteLine($"OK: {format} comprimido y ajustado a 1200 × 600");
        }
        using var invalid = new MemoryStream(new byte[] { 1, 2, 3 });
        try { await ProductoFotoProcesador.ProcesarAsync(new FormFile(invalid, 0, invalid.Length, "Foto", "falso.jpg"), default); }
        catch (InvalidOperationException) { Console.WriteLine("OK: archivo inválido rechazado"); return; }
        throw new Exception("Se aceptó un archivo que no es imagen.");
    }
}
