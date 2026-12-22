using System.Globalization;
using System.Security.Claims;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles = "admin,superadmin,inventario")]
[Route("inventario/tomas")]
public sealed class TomasInventarioController(ITomasInventarioRepository tomas, GestionarProductos productos, GestionarBodegaCentral bodega) : Controller
{
    private ActorInventario Actor() => new(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "", User.Identity?.Name ?? "",
        User.FindFirstValue(ClaimTypes.Role) ?? "", User.FindFirstValue("sucursal_id"), HttpContext.Connection.RemoteIpAddress?.ToString());

    private bool EsJson() => Request.Headers.Accept.ToString().Contains("application/json", StringComparison.OrdinalIgnoreCase);

    [HttpGet("")]
    public async Task<IActionResult> Index(string? sucursalId, CancellationToken ct)
    {
        var actor = Actor();
        var esBodega = actor.Rol == "inventario"
            || (actor.Rol == "superadmin" && UbicacionInventario.EsBodega(sucursalId));
        var sucursales = esBodega
            ? new[] { new SucursalOpcion(UbicacionInventario.BodegaCentralId, "Bodega central") }
            : await productos.SucursalesAsync(ct);
        if (actor.Rol == "admin") sucursales = sucursales.Where(x => x.Id == actor.SucursalId).ToArray();
        if (actor.Rol == "superadmin" && sucursalId is null or "all")
            return View("SeleccionarSucursal", sucursales);
        var branch = esBodega ? UbicacionInventario.BodegaCentralId : sucursalId ?? actor.SucursalId;
        if (branch == null || !sucursales.Any(x => x.Id == branch)) return Forbid();
        try
        {
            var categorias = esBodega
                ? (await bodega.ListarCategoriasBodegaAsync(true, ct)).Select(c => new CategoriaOpcion(c.Id, c.Nombre, c.Orden)).ToArray()
                : await productos.CategoriasAsync(ct);
            return View(new TomasInventarioViewModel { SucursalId = branch, Sucursales = sucursales, EsBodega = esBodega,
                Categorias = categorias, Tomas = await tomas.ListarAsync(branch, actor, ct) });
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> Detalle(string id, CancellationToken ct)
    {
        try
        {
            var detalle = await tomas.ObtenerAsync(id, Actor(), ct);
            if (!AperturaCentral.EsInicial(detalle.Toma))
            {
                if (detalle.Toma.Estado == "En proceso" && UbicacionInventario.EsBodega(detalle.Toma.SucursalId))
                    ViewData["EmpaquesConteo"] = (await bodega.ListarPresentacionesEmpaqueAsync(null, true, ct)).ToLookup(x => x.ProductoId);
                return View(detalle);
            }
            ViewData["Apertura"] = await tomas.LeerInicialAsync(Actor(), ct);
            if (detalle.Toma.Estado == "En proceso")
            {
                ViewData["Catalogo"] = await bodega.ListarProductosBodegaAsync(new FiltroProductosBodega(), ct);
                ViewData["Disponibles"] = await bodega.ListarProductosBodegaAsync(new FiltroProductosBodega(Estado: "deshabilitados"), ct);
            }
            return View("Apertura", detalle);
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (KeyNotFoundException) { return NotFound(); }
    }

    [Authorize(Roles = "superadmin,inventario"), HttpPost("apertura"), ValidateAntiForgeryToken]
    public async Task<IActionResult> AbrirInicial(CancellationToken ct)
    {
        try { await tomas.AbrirInicialAsync(Actor(), ct); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }) { }
        catch (InvalidOperationException ex)
        {
            TempData["Error"] = ex.Message;
            return RedirectToAction(nameof(Index), new { sucursalId = UbicacionInventario.BodegaCentralId });
        }
        return RedirectToAction(nameof(Detalle), new { id = AperturaCentral.Id });
    }

    [Authorize(Roles = "superadmin,inventario"), HttpGet("apertura/plantilla")]
    public IActionResult PlantillaInicial() => File(ReglasCargaInventario.PlantillaInicial(),
        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "inventario-inicial.xlsx");

    [Authorize(Roles = "superadmin,inventario"), HttpPost("apertura/habilitar"), ValidateAntiForgeryToken]
    public Task<IActionResult> HabilitarInicial(string productoId, CancellationToken ct) =>
        Ejecutar(AperturaCentral.Id, async () =>
        {
            var toma = await tomas.ObtenerAsync(AperturaCentral.Id, Actor(), ct);
            if (!AperturaCentral.EsInicial(toma.Toma) || toma.Toma.Estado != "En proceso")
                throw new InvalidOperationException("La apertura está cerrada.");
            await bodega.CambiarHabilitacionProductoBodegaAsync(productoId, true, Actor(), ct);
            TempData["Success"] = "Producto habilitado. Selecciónalo para registrar el conteo.";
        });

    [Authorize(Roles = "superadmin,inventario"), HttpPost("apertura/lineas"), ValidateAntiForgeryToken, RequestSizeLimit(2500000)]
    public Task<IActionResult> RegistrarInicial(int revision, string? productoId, string? empaque, decimal cantidad,
        string? contenido, decimal? costo, string? lote, DateOnly? vence, int? quitar, IFormFile? archivo, CancellationToken ct, decimal? importe = null) =>
        Ejecutar(AperturaCentral.Id, async () =>
        {
            if (!ModelState.IsValid || !Request.Form.ContainsKey("revision")) throw new InvalidOperationException("Revisa cantidades, costos y fechas.");
            List<CapturaInicial> filas = [];
            if (archivo != null)
            {
                if (archivo.Length > 2097152 || !archivo.FileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Usa un archivo .xlsx de hasta 2 MB.");
                using var stream = archivo.OpenReadStream();
                try { filas = ReglasCargaInventario.LeerInicial(stream); }
                catch (InvalidDataException ex) { throw new InvalidOperationException(ex.Message); }
            }
            else if (quitar == null)
                filas.Add(new(productoId ?? "", empaque ?? "", cantidad, contenido ?? "", costo, lote ?? "", vence, importe));
            await tomas.GuardarInicialAsync(revision, filas, quitar, Actor(), ct);
            TempData["Success"] = "Borrador guardado. Las existencias no han cambiado.";
        });

    [HttpPost("crear"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Crear(CrearTomaForm form, CancellationToken ct)
    {
        if (!ModelState.IsValid) { TempData["Error"] = "Indica un nombre válido y una sucursal."; return RedirectToAction(nameof(Index), new { form.SucursalId }); }
        try { return RedirectToAction(nameof(Detalle), new { id = await tomas.CrearAsync(form.SucursalId, form.Nombre, form.Categoria, Actor(), ct) }); }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        { TempData["Error"] = "Otro usuario creó una toma para estos productos. Revisa las tomas pendientes."; }
        return RedirectToAction(nameof(Index), new { form.SucursalId });
    }

    [HttpPost("{id}/iniciar/{itemId}"), ValidateAntiForgeryToken]
    public Task<IActionResult> Iniciar(string id, string itemId, CancellationToken ct) => EjecutarItem(id, itemId, async () =>
    {
        await tomas.IniciarAsync(id, itemId, Actor(), ct);
        return (true, "Referencia capturada. Cuenta el producto y guarda su cantidad física.");
    }, ct);

    [HttpPost("{id}/contar/{itemId}"), ValidateAntiForgeryToken]
    public Task<IActionResult> Contar(string id, string itemId, ContarTomaForm form, CancellationToken ct) => EjecutarItem(id, itemId, async () =>
    {
        var raw = form.Contado?.Trim();
        if (string.IsNullOrEmpty(raw))
            throw new InvalidOperationException("Ingresa la cantidad contada. Cero significa que no hay existencias; vacío no es cero.");
        if ((form.Comentario?.Length ?? 0) > 500)
            throw new InvalidOperationException("El comentario admite hasta 500 caracteres.");
        var normalized = raw.Replace(',', '.');
        if (!decimal.TryParse(normalized, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var contado))
            throw new InvalidOperationException("Ingresa una cantidad numérica válida con hasta tres decimales.");
        var saved = await tomas.ContarAsync(id, itemId, form.Revision, contado, form.Comentario, Actor(), ct);
        return saved
            ? (true, "Conteo guardado. Las existencias se ajustan únicamente al finalizar la toma.")
            : (false, "Hubo movimientos durante el conteo. Verifica la existencia y vuelve a ingresar la cantidad.");
    }, ct);

    [HttpPost("{id}/finalizar"), ValidateAntiForgeryToken]
    public Task<IActionResult> Finalizar(string id, Dictionary<string, decimal?>? costos, CancellationToken ct, int? revisionInicial = null) => Ejecutar(id, async () =>
    {
        // Los costos de entrada solo se aplican a tomas de Bodega Central; en sucursales se ignoran (el repositorio lo garantiza).
        await tomas.FinalizarAsync(id, Actor(), ct, costos, revisionInicial);
        TempData["Success"] = "Toma finalizada. Diferencias aplicadas una sola vez y registradas en el kardex.";
    });

    private async Task<IActionResult> EjecutarItem(string id, string itemId, Func<Task<(bool Saved, string Message)>> action, CancellationToken ct)
    {
        try
        {
            var (saved, message) = await action();
            if (EsJson())
            {
                var detalle = await tomas.ObtenerAsync(id, Actor(), ct);
                var item = detalle.Items.Single(x => x.Id == itemId);
                return Json(new
                {
                    ok = true,
                    saved,
                    message,
                    item = new
                    {
                        id = item.Id,
                        estado = item.Estado,
                        revision = item.Revision,
                        referencia = item.Referencia,
                        contado = item.Contado,
                        diferencia = item.Diferencia,
                        comentario = item.Comentario,
                        contadoAt = item.ContadoAt?.AddHours(-6).ToString("dd/MM/yyyy HH:mm")
                    },
                    summary = new
                    {
                        total = detalle.Items.Count,
                        pendientes = detalle.Items.Count(x => x.Estado != "Contado"),
                        correctos = detalle.Items.Count(x => x.Diferencia == 0),
                        faltantes = detalle.Items.Count(x => x.Diferencia < 0),
                        sobrantes = detalle.Items.Count(x => x.Diferencia > 0)
                    }
                });
            }
            TempData[saved ? "Success" : "Error"] = message;
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (KeyNotFoundException) { return NotFound(); }
        catch (InvalidOperationException ex)
        {
            if (EsJson()) return BadRequest(new { ok = false, error = ex.Message });
            TempData["Error"] = ex.Message;
        }
        catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected)
        {
            const string msg = "Hubo una operación simultánea. Actualiza la toma e intenta nuevamente.";
            if (EsJson()) return Conflict(new { ok = false, error = msg });
            TempData["Error"] = msg;
        }
        return RedirectToAction(nameof(Detalle), new { id });
    }

    private async Task<IActionResult> Ejecutar(string id, Func<Task> action)
    {
        try { await action(); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        { TempData["Error"] = "Ya hay otra toma activa para este producto. Revisa el conteo."; }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (KeyNotFoundException) { return NotFound(); }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected)
        { TempData["Error"] = "Hubo una operación simultánea. Actualiza la toma e intenta nuevamente."; }
        return RedirectToAction(nameof(Detalle), new { id });
    }

    /// <summary>Solo Bodega Central: crea un insumo y lo agrega a la toma abierta de Central.</summary>
    [HttpPost("{id}/nuevo-insumo"), ValidateAntiForgeryToken]
    public Task<IActionResult> NuevoInsumo(string id, string nombre, string unidad, string? codigo, CancellationToken ct) =>
        Ejecutar(id, async () =>
        {
            await bodega.CrearProductoRapidoBodegaAsync(new CrearProductoRapidoCargaDatos(
                ControlOperativo.Domain.Entities.UbicacionInventario.BodegaCentralId, nombre, "Insumo", unidad,
                "", codigo ?? "", "", 0m, 0m, false, id), Actor(), ct);
            TempData["Success"] = "Insumo incorporado al catálogo y a la toma.";
        });
}
