using System.Security.Claims;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Web.Models;
using ControlOperativo.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles = "viewer,superadmin")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("pos/bodega")]
public sealed class PosPedidosController(GestionarPos pos, GestionarBodegaCentral bodega, GestionarProductos productos, GestionarLiquidaciones liquidaciones) : Controller
{
    private async Task<ActorInventario?> OperadorAsync(CancellationToken ct)
    {
        var uid = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var caja = await pos.ContextoAsync(uid, ct);
        if (caja is null || string.IsNullOrWhiteSpace(caja.AperturaId)) return null;
        ViewData["BodegaPos"] = true;
        ViewData["SucursalPos"] = caja.Sucursal;
        ViewData["ClavePos"] = $"pedido-pos:{uid}:{caja.SucursalId}";
        return new ActorInventario(uid, caja.Username, User.FindFirstValue(ClaimTypes.Role) ?? "",
            caja.SucursalId, HttpContext.Connection.RemoteIpAddress?.ToString()) { PedidoDesdePos = true, EquipoLlave = EquipoBodegaCookie.Leer(Request) };
    }

    [HttpGet("")]
    public async Task<IActionResult> Index(string? tab, string? editarPedido, string? repetirPedido, CancellationToken ct)
    {
        var actor = await OperadorAsync(ct);
        if (actor is null) return Forbid();
        var sucursal = actor.SucursalId!;
        var historial = tab == "recepciones";
        var entregas = tab is "recibir" or "historial";
        ViewData["TabPos"] = historial || entregas ? tab : "pedido";
        var modelo = new AbastecimientoSucursalViewModel
        {
            SucursalId = sucursal, SucursalNombre = (string)ViewData["SucursalPos"]!,
            ActiveTab = historial || entregas ? "recepciones" : "pedidos"
        };
        try
        {
            if (entregas)
                modelo.TrasladosEntrantes = await bodega.ListarTrasladosFiltradosAsync(new FiltroTraslados(sucursal), actor, ct);
            else if (historial)
                modelo.Pedidos = await bodega.ListarPedidosAsync(new FiltroPedidos(sucursal), actor, ct);
            else
            {
                if ((editarPedido ?? repetirPedido) is string id)
                {
                    var detalle = await bodega.ObtenerPedidoAsync(id, actor, ct);
                    if (detalle is null) return NotFound();
                    if (editarPedido is not null)
                    {
                        ReglasBodegaCentral.ValidarEdicionPedido(detalle.Pedido.Estado, sucursal, actor);
                        modelo.PedidoAEditar = detalle;
                    }
                    else modelo.PedidoARepetir = detalle;
                }
                var disponibles = (await bodega.ListarProductosBodegaAsync(new FiltroProductosBodega(Estado: "activos"), ct))
                    .Select(p => p.ProductoId).ToHashSet(StringComparer.Ordinal);
                modelo.CatalogoProductos = (await productos.ListarAsync(sucursal, "", false, ct)).Where(p => disponibles.Contains(p.Id)).ToArray();
                modelo.AlertasStock = await bodega.ListarAlertasStockAsync(sucursal, ct);
                modelo.PresentacionesDespacho = (await bodega.ListarPresentacionesEmpaqueAsync(null, true, ct))
                    .Where(x => x.EsDespacho).GroupBy(x => x.ProductoId)
                    .ToDictionary(g => g.Key, g => (IReadOnlyList<PresentacionEmpaqueFila>)g.ToArray());
                modelo.ProximoFolioPedido = await bodega.ObtenerProximoFolioPedidoAsync(ct);
            }
            return View("~/Views/Abastecimiento/Index.cshtml", modelo);
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (InvalidOperationException ex) when (editarPedido is not null)
        {
            TempData["Error"] = ex.Message;
            return RedirectToAction(nameof(Detalle), new { id = editarPedido });
        }
    }

    [HttpGet("pedidos/{id}")]
    public async Task<IActionResult> Detalle(string id, CancellationToken ct)
    {
        var actor = await OperadorAsync(ct);
        if (actor is null) return Forbid();
        try
        {
            var detalle = await bodega.ObtenerPedidoAsync(id, actor, ct);
            if (detalle is null) return NotFound();
            ViewData["TabPos"] = "recepciones";
            ViewData["EsVistaSucursal"] = true;
            return View("~/Views/TrasladosInventario/PedidoDetalle.cshtml", detalle);
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
    }

    [HttpGet("traslados/{id}")]
    public async Task<IActionResult> Entrega(string id, CancellationToken ct)
    {
        var actor = await OperadorAsync(ct);
        if (actor is null) return Forbid();
        try
        {
            var detalle = await bodega.ObtenerTrasladoCompletoAsync(id, actor, ct);
            if (detalle is null) return NotFound();
            ViewData["EsVistaSucursal"] = true;
            ViewData["TabPos"] = Request.Query["vista"] != "historial" && detalle.Traslado.TienePendienteRecepcion && detalle.Traslado.Estado != "RecibidoConDiferencia"
                ? "recibir" : "historial";
            return View("~/Views/TrasladosInventario/Detalle.cshtml", detalle);
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
    }

    [HttpPost("traslados/{id}/recibir-parcial"), ValidateAntiForgeryToken, RequestSizeLimit(11 * 1024 * 1024)]
    public async Task<IActionResult> Recibir(string id, RecepcionParcialForm form, CancellationToken ct)
    {
        var actor = await OperadorAsync(ct);
        if (actor is null || !User.PuedeAcceder("pedidos-pos", "ver")) return Forbid();
        try
        {
            if (!ModelState.IsValid) throw new InvalidOperationException("Revisa las cantidades y los motivos de diferencia.");
            var entrega = await bodega.ObtenerTrasladoCompletoAsync(id, actor, ct);
            if (entrega is null) return NotFound();
            var evidencia = "";
            if (form.Evidencia is { Length: > 0 } archivo)
            {
                if (archivo.Length > 10 * 1024 * 1024) throw new InvalidOperationException("La evidencia supera los 10 MB.");
                using var buffer = new MemoryStream();
                await archivo.CopyToAsync(buffer, ct);
                evidencia = await liquidaciones.GuardarComprobanteAsync(archivo.FileName, archivo.ContentType,
                    buffer.ToArray(), ct, sucursalId: actor.SucursalId);
            }
            await bodega.RegistrarRecepcionParcialAsync(new RegistrarRecepcionTrasladoDatos(
                id, form.OperacionId, form.Observacion ?? "", evidencia, form.CerrarConDiferencia,
                form.Items.Select(x => new RecepcionParcialItemEntrada(x.ProductoId, x.CantidadAceptada,
                    x.CantidadFaltante, x.CantidadDanada, x.CantidadSobrante, x.MotivoDiferencia)).ToArray()), actor, ct);
            TempData["Success"] = "Recepción registrada. Las cantidades aceptadas ingresaron al inventario de la sucursal.";
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (KeyNotFoundException) { return NotFound(); }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Entrega), new { id });
    }

    [HttpPost("pedidos/crear"), HttpPost("pedidos/{id}/editar"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Guardar([FromRoute] string? id, CrearPedidoForm form, Guid operacionPos, CancellationToken ct)
    {
        var actor = await OperadorAsync(ct);
        if (actor is null || form.SucursalId != actor.SucursalId || !User.PuedeAcceder("pedidos-pos", "ver")) return Forbid();
        if (!ModelState.IsValid || operacionPos == Guid.Empty) return BadRequest(new { error = "Revisa las cantidades y la observación." });
        var items = form.Items.Select(i => new PedidoItemEntrada(i.ProductoId, i.Cantidad, i.PresentacionId)).ToArray();
        try
        {
            if (id is null)
                id = await bodega.CrearPedidoAsync(new CrearPedidoDatos(actor.SucursalId, form.Observacion ?? "", items)
                    { OperacionPos = operacionPos }, actor, ct);
            else
                await bodega.EditarPedidoAsync(new EditarPedidoDatos(id, form.Observacion ?? "", items), actor, ct);
            return Json(new { id });
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (KeyNotFoundException) { return NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }
}
