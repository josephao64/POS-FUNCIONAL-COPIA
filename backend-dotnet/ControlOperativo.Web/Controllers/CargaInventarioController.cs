using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles = "superadmin,admin")]
[Route("inventario/cargas")]
public sealed class CargaInventarioController(GestionarCargaInventario cargas) : Controller
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    [HttpGet("")]
    public async Task<IActionResult> Index(string? sucursalId, string? tab, CancellationToken ct)
    {
        try
        {
            var ctx = await cargas.PrepararAsync(sucursalId, CurrentActor(), ct);
            var form = new CargaInventarioForm
            {
                SucursalId = ctx.SucursalId,
                Modalidad = "Reposicion",
                OperacionId = Guid.NewGuid().ToString("D"),
                Filas = []
            };
            return View(BuildViewModel(ctx, form, ReglasCargaInventario.NormalizarPestana(tab)));
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (InvalidOperationException ex)
        {
            TempData["Error"] = ex.Message;
            return RedirectToAction("Index", "Productos");
        }
    }

    [HttpGet("plantilla")]
    public async Task<IActionResult> Plantilla(string? sucursalId, CancellationToken ct)
    {
        IReadOnlyList<string>? cats = null;
        try
        {
            var ctx = await cargas.PrepararAsync(sucursalId, CurrentActor(), ct);
            cats = ctx.CategoriasActivas;
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (InvalidOperationException) { }

        return File(
            ReglasCargaInventario.GenerarPlantillaCsv(cats),
            "text/csv; charset=utf-8",
            "plantilla-carga-inventario.csv");
    }

    [HttpGet("plantilla-xlsx")]
    public async Task<IActionResult> PlantillaXlsx(string? sucursalId, CancellationToken ct)
    {
        IReadOnlyList<string>? cats = null;
        try
        {
            var ctx = await cargas.PrepararAsync(sucursalId, CurrentActor(), ct);
            cats = ctx.CategoriasActivas;
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (InvalidOperationException) { }

        return File(
            ReglasCargaInventario.GenerarPlantillaXlsx(cats),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            "plantilla-carga-inventario.xlsx");
    }

    [HttpPost("reporte-errores")]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(2_000_000)]
    public IActionResult ReporteErrores(ReporteErroresCargaForm form)
    {
        List<CargaInventarioErrorCelda> errores;
        try
        {
            errores = JsonSerializer.Deserialize<List<CargaInventarioErrorCelda>>(form?.ErroresJson ?? "[]", JsonOpts) ?? [];
        }
        catch (JsonException)
        {
            errores = [];
        }

        if (errores.Count == 0)
        {
            TempData["Error"] = "No hay errores disponibles para exportar.";
            return RedirectToAction(nameof(Index), new { tab = "importar" });
        }

        var bytes = ReglasCargaInventario.GenerarReporteErroresXlsx(errores, form?.NombreArchivo);
        return File(
            bytes,
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            "reporte-errores-carga-inventario.xlsx");
    }

    [HttpPost("producto-rapido")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CrearProductoRapido(ProductoRapidoCargaForm form, CancellationToken ct)
    {
        form ??= new ProductoRapidoCargaForm();

        if (!TryParseDecimalOrZero(form.PrecioVenta, 2, out var precio))
            return BadRequest(new { ok = false, error = "El precio de venta debe ser un número mayor o igual a cero con hasta 2 decimales." });

        if (!TryParseDecimalOrZero(form.CostoUnitario, 2, out var costo))
            return BadRequest(new { ok = false, error = "El costo unitario debe ser un número mayor o igual a cero con hasta 2 decimales." });

        try
        {
            var creado = await cargas.CrearProductoRapidoAsync(
                new CrearProductoRapidoCargaDatos(
                    form.SucursalId,
                    form.Nombre,
                    form.Tipo,
                    form.Unidad,
                    form.Categoria ?? "",
                    form.Codigo ?? "",
                    form.CodigoBarras ?? "",
                    precio,
                    costo,
                    form.Vendible),
                CurrentActor(),
                ct);

            return Json(new
            {
                ok = true,
                producto = new
                {
                    id = creado.Id,
                    nombre = creado.Nombre,
                    codigo = creado.Codigo,
                    codigoBarras = creado.CodigoBarras,
                    unidad = creado.Unidad,
                    tipo = creado.Tipo,
                    existencia = creado.Existencia,
                    costo = creado.CostoUnitario,
                    categoria = creado.Categoria
                }
            });
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { ok = false, error = ex.Message });
        }
    }

    private static bool TryParseDecimalOrZero(string? raw, int maxDecimals, out decimal value)
    {
        var clean = (raw ?? "").Trim().Replace(',', '.');
        if (clean.Length == 0)
        {
            value = 0m;
            return true;
        }
        if (!decimal.TryParse(clean, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value))
            return false;
        return value >= 0m && value <= ReglasCargaInventario.MaximoValorNumerico && decimal.Round(value, maxDecimals) == value;
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> Detalle(string id, CancellationToken ct)
    {
        try
        {
            var detalle = await cargas.ObtenerDetalleAsync(id, CurrentActor(), ct);
            if (detalle is null) return NotFound();
            return View(detalle);
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
    }

    [HttpPost("vista-previa")]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(3_000_000)]
    public async Task<IActionResult> VistaPrevia(CargaInventarioForm form, CancellationToken ct)
    {
        form ??= new CargaInventarioForm();
        form.OperacionId = Guid.NewGuid().ToString("D");

        CargaInventarioContexto ctx;
        try
        {
            ctx = await cargas.PrepararAsync(form.SucursalId, CurrentActor(), ct);
            form.SucursalId = ctx.SucursalId;
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (InvalidOperationException ex)
        {
            TempData["Error"] = ex.Message;
            return RedirectToAction(nameof(Index));
        }

        var desdeArchivo = string.Equals(form.Origen, "importar", StringComparison.OrdinalIgnoreCase);

        if (desdeArchivo)
        {
            if (form.Archivo is null || form.Archivo.Length == 0)
            {
                var vmVacio = BuildViewModel(ctx, form, "importar");
                vmVacio.Errores.Add("Selecciona o arrastra un archivo Excel (.xlsx) o CSV (.csv) antes de validar.");
                return View("Index", vmVacio);
            }

            await using var stream = form.Archivo.OpenReadStream();
            var analisis = await ReglasCargaInventario.AnalizarArchivoAsync(
                stream,
                form.Archivo.FileName,
                form.Archivo.Length,
                form.Modalidad,
                ctx.Productos,
                ctx.CategoriasActivas,
                ct);

            form.NombreArchivo = analisis.NombreArchivo;
            var vmImport = BuildViewModel(ctx, form, "importar");
            vmImport.AnalisisArchivo = analisis;
            vmImport.VistaPrevia = analisis.FilasValidas;
            vmImport.Confirmable = analisis.EsConfirmable;
            vmImport.VistaPreviaGenerada = true;
            return View("Index", vmImport);
        }

        var entradas = (form.Filas ?? [])
            .Select(f => new CargaInventarioFilaEntrada(f.Producto, f.Cantidad, f.Costo))
            .ToArray();

        var validacion = ReglasCargaInventario.ValidarFilas(
            form.Modalidad,
            form.OperacionId,
            entradas,
            ctx.Productos,
            exigirExistenciaVistaPrevia: false);

        var vm = BuildViewModel(ctx, form, "manual");
        vm.VistaPrevia = validacion.FilasValidas;
        vm.Errores = [.. validacion.Errores];
        vm.Confirmable = validacion.EsConfirmable;
        vm.VistaPreviaGenerada = true;
        return View("Index", vm);
    }

    [HttpPost("confirmar")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Confirmar(CargaInventarioForm form, CancellationToken ct)
    {
        form ??= new CargaInventarioForm();
        var actor = CurrentActor();

        try
        {
            var datos = new ConfirmarCargaInventarioDatos(
                form.SucursalId,
                form.Modalidad,
                form.OperacionId,
                (form.Filas ?? [])
                    .Select(f => new CargaInventarioFilaEntrada(f.Producto, f.Cantidad, f.Costo, f.ExistenciaVistaPrevia))
                    .ToArray(),
                form.NombreArchivo);

            var resultado = await cargas.ConfirmarAsync(datos, actor, ct);
            var origenTexto = string.IsNullOrWhiteSpace(form.NombreArchivo)
                ? ""
                : $" desde «{Path.GetFileName(form.NombreArchivo)}»";
            TempData["Success"] = resultado.Repetida
                ? $"La carga #{resultado.CargaId[..8]} ya había sido registrada ({resultado.CantidadProductos} producto(s)). No se aplicaron duplicados."
                : $"Importación #{resultado.CargaId[..8]} completada{origenTexto}: {resultado.CantidadProductos} registro(s) importado(s) correctamente y {resultado.MovimientosKardex} movimiento(s) en Kardex.";
            TempData["UltimaCargaId"] = resultado.CargaId;
            return RedirectToAction(nameof(Index), new { sucursalId = form.SucursalId, tab = "historial" });
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (Exception ex) when (ex is InvalidOperationException or PostgresException or Microsoft.EntityFrameworkCore.DbUpdateException)
        {
            var message = ex is InvalidOperationException
                ? ex.Message
                : "No se pudo completar la carga por un cambio concurrente o error de validación. Genera una nueva vista previa.";

            try
            {
                var ctx = await cargas.PrepararAsync(form.SucursalId, actor, ct);
                form.SucursalId = ctx.SucursalId;
                form.OperacionId = Guid.NewGuid().ToString("D");
                var entradas = (form.Filas ?? [])
                    .Select(f => new CargaInventarioFilaEntrada(f.Producto, f.Cantidad, f.Costo))
                    .ToArray();
                var validacion = ReglasCargaInventario.ValidarFilas(form.Modalidad, form.OperacionId, entradas, ctx.Productos, false);
                var tabFallback = string.Equals(form.Origen, "importar", StringComparison.OrdinalIgnoreCase) ? "importar" : "manual";
                var vm = BuildViewModel(ctx, form, tabFallback);
                vm.VistaPrevia = validacion.FilasValidas;
                vm.Errores = [message, .. validacion.Errores];
                vm.Confirmable = false;
                vm.VistaPreviaGenerada = true;
                return View("Index", vm);
            }
            catch
            {
                TempData["Error"] = message;
                return RedirectToAction(nameof(Index), new { sucursalId = form.SucursalId });
            }
        }
    }

    private ActorInventario CurrentActor() => new(
        User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "",
        User.Identity?.Name ?? "",
        User.FindFirstValue(ClaimTypes.Role) ?? "",
        User.FindFirstValue("sucursal_id"),
        HttpContext.Connection.RemoteIpAddress?.ToString());

    private static CargaInventarioPageViewModel BuildViewModel(CargaInventarioContexto ctx, CargaInventarioForm form, string pestanaActiva = "manual")
    {
        var cats = ctx.CategoriasActivas ?? [];
        return new()
        {
            Form = form,
            SucursalId = ctx.SucursalId,
            PestanaActiva = ReglasCargaInventario.NormalizarPestana(pestanaActiva),
            EsSuperadmin = ctx.EsSuperadmin,
            Sucursales = ctx.Sucursales,
            Productos = ctx.Productos,
            CategoriasActivas = cats,
            EspecificacionColumnas = ReglasCargaInventario.ObtenerEspecificacionColumnas(cats),
            Historial = ctx.Historial
        };
    }
}
