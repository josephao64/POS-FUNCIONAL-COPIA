using System.Security.Claims;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles = "superadmin,admin,inventario,abastecimiento,encargado")]
[Route("inventario/abastecimiento")]
public sealed class AbastecimientoController(
    GestionarBodegaCentral bodega,
    GestionarProductos productos,
    GestionarTrasladosInventario trasladosService,
    GestionarCargaInventario cargas,
    ListarSucursales sucursales,
    GestionarLiquidaciones liquidaciones) : Controller
{
    private ActorInventario Actor() => new(
        User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "",
        User.Identity?.Name ?? "",
        User.FindFirstValue(ClaimTypes.Role) ?? "",
        User.FindFirst("sucursal_id")?.Value,
        HttpContext.Connection.RemoteIpAddress?.ToString()) { EquipoLlave = EquipoBodegaCookie.Leer(Request) };

    [HttpGet("")]
    public async Task<IActionResult> Index(string? tab = null, string? sucursalId = null, string? repetirPedido = null, string? editarPedido = null, CancellationToken ct = default)
    {
        var actor = Actor();
        var activeTab = (tab ?? "").Trim().ToLowerInvariant() switch
        {
            "envios" when actor.Rol is "admin" or "encargado" or "abastecimiento" => "envios",
            "recepciones" => "recepciones",
            "credito" when actor.Rol != "abastecimiento" => "credito",
            _ => "pedidos"
        };

        var allBranches = (await sucursales.EjecutarAsync(ct))
            .Where(s => s.Activa)
            .Select(s => new SucursalOpcion(s.Id, s.Nombre))
            .ToArray();

        string resolvedBranch;
        var isBranchOperator = actor.Rol is "admin" or "encargado" or "abastecimiento";
        if (isBranchOperator)
        {
            if (string.IsNullOrWhiteSpace(actor.SucursalId)) return Forbid();
            if (!string.IsNullOrWhiteSpace(sucursalId) && !string.Equals(sucursalId, actor.SucursalId, StringComparison.Ordinal))
                return Forbid();
            resolvedBranch = actor.SucursalId;
        }
        else
        {
            resolvedBranch = !string.IsNullOrWhiteSpace(sucursalId) && allBranches.Any(b => b.Id == sucursalId)
                ? sucursalId
                : "all";
        }

        PedidoDetalle? pedidoAEditar = null;
        if (activeTab == "pedidos" && !string.IsNullOrWhiteSpace(editarPedido))
        {
            try
            {
                var found = await bodega.ObtenerPedidoAsync(editarPedido.Trim(), actor, ct);
                if (found is null) return NotFound();
                ReglasBodegaCentral.ValidarEdicionPedido(found.Pedido.Estado, found.Pedido.SucursalId, actor);
                pedidoAEditar = found;
                if (!isBranchOperator && allBranches.Any(b => b.Id == pedidoAEditar.Pedido.SucursalId))
                    resolvedBranch = pedidoAEditar.Pedido.SucursalId;
            }
            catch (UnauthorizedAccessException) { return Forbid(); }
            catch (InvalidOperationException ex)
            {
                TempData["Error"] = ex.Message;
                return RedirectToAction(nameof(DetallePedido), new { id = editarPedido.Trim() });
            }
        }

        PedidoDetalle? pedidoARepetir = null;
        if (pedidoAEditar is null && activeTab == "pedidos" && !string.IsNullOrWhiteSpace(repetirPedido))
        {
            try
            {
                pedidoARepetir = await bodega.ObtenerPedidoAsync(repetirPedido.Trim(), actor, ct);
                if (pedidoARepetir is not null && !isBranchOperator && resolvedBranch == "all"
                    && allBranches.Any(b => b.Id == pedidoARepetir.Pedido.SucursalId))
                {
                    resolvedBranch = pedidoARepetir.Pedido.SucursalId;
                }
            }
            catch (UnauthorizedAccessException) { return Forbid(); }
        }

        var branchName = resolvedBranch == "all"
            ? "Todas las sucursales"
            : allBranches.FirstOrDefault(b => b.Id == resolvedBranch)?.Nombre ?? "Sucursal";
        var pedidos = await bodega.ListarPedidosAsync(new FiltroPedidos(resolvedBranch), actor, ct);
        var traslados = await bodega.ListarTrasladosFiltradosAsync(new FiltroTraslados(resolvedBranch), actor, ct);
        var entrantes = traslados
            .Where(t => t.DestinoTipo == "Sucursal" && (resolvedBranch == "all" || t.DestinoSucursalId == resolvedBranch) && t.Estado != "Borrador")
            .ToArray();
        var estadoCuenta = actor.Rol == "abastecimiento" ? null
            : await bodega.ObtenerEstadoCuentaCreditoAsync(resolvedBranch, null, null, null, actor, ct);
        var catalog = await productos.ListarAsync(resolvedBranch, "", false, ct);
        if (activeTab == "pedidos")
        {
            var disponibles = (await bodega.ListarProductosBodegaAsync(new FiltroProductosBodega(Estado: "activos"), ct))
                .Select(p => p.ProductoId).ToHashSet(StringComparer.Ordinal);
            catalog = catalog.Where(p => disponibles.Contains(p.Id)).ToArray();
        }
        var presDespacho = (await bodega.ListarPresentacionesEmpaqueAsync(null, true, ct))
            .Where(x => x.EsDespacho)
            .GroupBy(x => x.ProductoId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<PresentacionEmpaqueFila>)g.ToArray(), StringComparer.Ordinal);
        var categories = (await productos.CategoriasAsync(ct)).Select(c => c.Nombre).ToArray();
        var alertasStock = resolvedBranch != "all"
            ? await bodega.ListarAlertasStockAsync(resolvedBranch, ct)
            : [];
        var proximoFolio = activeTab == "pedidos"
            ? await bodega.ObtenerProximoFolioPedidoAsync(ct)
            : "";

        return View(new AbastecimientoSucursalViewModel
        {
            ActiveTab = activeTab,
            SucursalId = resolvedBranch,
            SucursalNombre = branchName,
            EsSuperadmin = User.IsInRole("superadmin"),
            Sucursales = isBranchOperator ? allBranches.Where(b => b.Id == resolvedBranch).ToArray() : allBranches,
            SucursalesDestino = allBranches.Where(b => b.Id != resolvedBranch).ToArray(),
            Pedidos = pedidos,
            TrasladosEntrantes = entrantes,
            TrasladosSalientes = traslados.Where(t => t.OrigenTipo == "Sucursal" && t.OrigenSucursalId == resolvedBranch).ToArray(),
            EstadoCuenta = estadoCuenta,
            CatalogoProductos = catalog,
            PresentacionesDespacho = presDespacho,
            CategoriasActivas = categories,
            AlertasStock = alertasStock,
            PedidoARepetir = pedidoARepetir,
            PedidoAEditar = pedidoAEditar,
            ProximoFolioPedido = proximoFolio
        });
    }

    [Authorize(Roles = "admin,abastecimiento,superadmin,encargado"), HttpGet("productos-sucursal")]
    public async Task<IActionResult> ProductosSucursal(string q = "", CancellationToken ct = default)
    {
        var actor = Actor();
        if (string.IsNullOrWhiteSpace(actor.SucursalId)) return Forbid();
        try { return Json(await trasladosService.BuscarProductosAsync("Sucursal", actor.SucursalId, q.Trim(), true, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [Authorize(Roles = "admin,abastecimiento,superadmin,encargado"), HttpPost("producto-rapido"), ValidateAntiForgeryToken]
    public async Task<IActionResult> ProductoRapido([FromBody] ProductoRapidoBodegaForm form, CancellationToken ct)
    {
        var actor = Actor();
        try
        {
            var created = await cargas.CrearProductoRapidoAsync(new CrearProductoRapidoCargaDatos(
                actor.SucursalId ?? "", form.Nombre, form.Tipo, form.Unidad, form.Categoria, form.Codigo,
                form.CodigoBarras, form.PrecioVenta, form.CostoUnitario, form.Vendible), actor, ct);
            return Json(new { ok = true, producto = created });
        }
        catch (UnauthorizedAccessException ex) { return StatusCode(403, new { ok = false, error = ex.Message }); }
        catch (InvalidOperationException ex) { return BadRequest(new { ok = false, error = ex.Message }); }
    }

    [Authorize(Roles = "admin,abastecimiento,superadmin,encargado"), HttpPost("traslados/enviar"), ValidateAntiForgeryToken]
    public async Task<IActionResult> EnviarTraslado(RegistrarTrasladoForm form, CancellationToken ct)
    {
        var actor = Actor();
        try
        {
            var id = await trasladosService.DespacharAsync(new CrearTrasladoDatos(
                form.OperacionId, "Sucursal", actor.SucursalId, "Sucursal", form.DestinoSucursalId,
                form.Motivo, form.Items.Select(x => new TrasladoFilaEntrada(x.ProductoId, x.Cantidad)).ToArray()), actor, ct);
            TempData["Success"] = "Envío creado. Se descontó el stock de origen y queda pendiente de recepción en destino.";
            return RedirectToAction(nameof(DetalleTraslado), new { id });
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (KeyNotFoundException) { return NotFound(); }
        catch (InvalidOperationException ex)
        {
            TempData["Error"] = ex.Message;
            return RedirectToAction(nameof(Index), new { tab = "envios" });
        }
    }

    [Authorize(Roles = "superadmin,admin,abastecimiento,encargado"), HttpPost("pedidos/crear"), ValidateAntiForgeryToken]
    public async Task<IActionResult> CrearPedido(CrearPedidoForm form, CancellationToken ct)
    {
        try
        {
            var actor = Actor();
            var id = await bodega.CrearPedidoAsync(new CrearPedidoDatos(
                form.SucursalId,
                form.Observacion ?? "",
                form.Items.Select(x => new PedidoItemEntrada(x.ProductoId, x.Cantidad, x.PresentacionId)).ToArray()), actor, ct);
            var creado = await bodega.ObtenerPedidoAsync(id, actor, ct);
            TempData["Success"] = creado is not null
                ? $"Orden de pedido {creado.Pedido.Folio} generada y enviada a Bodega central."
                : "Orden de pedido generada y enviada a Bodega central.";
            return RedirectToAction(nameof(DetallePedido), new { id });
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (InvalidOperationException ex)
        {
            TempData["Error"] = ex.Message;
            return RedirectToAction(nameof(Index), new { tab = "pedidos", sucursalId = form.SucursalId });
        }
    }

    [Authorize(Roles = "superadmin,admin,abastecimiento,encargado"), HttpPost("pedidos/{id}/editar"), ValidateAntiForgeryToken]
    public async Task<IActionResult> EditarPedido(string id, CrearPedidoForm form, CancellationToken ct)
    {
        try
        {
            var actor = Actor();
            await bodega.EditarPedidoAsync(new EditarPedidoDatos(
                id,
                form.Observacion ?? "",
                form.Items.Select(x => new PedidoItemEntrada(x.ProductoId, x.Cantidad, x.PresentacionId)).ToArray()), actor, ct);
            var actualizado = await bodega.ObtenerPedidoAsync(id, actor, ct);
            TempData["Success"] = actualizado is not null
                ? $"Orden de pedido {actualizado.Pedido.Folio} actualizada correctamente."
                : "Orden de pedido actualizada correctamente.";
            return RedirectToAction(nameof(DetallePedido), new { id });
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (KeyNotFoundException) { return NotFound(); }
        catch (InvalidOperationException ex)
        {
            TempData["Error"] = ex.Message;
            return RedirectToAction(nameof(Index), new { tab = "pedidos", editarPedido = id, sucursalId = form.SucursalId });
        }
    }

    [HttpGet("pedidos/{id}")]
    public async Task<IActionResult> DetallePedido(string id, CancellationToken ct)
    {
        try
        {
            var actor = Actor();
            var detail = await bodega.ObtenerPedidoAsync(id, actor, ct);
            if (detail is null) return NotFound();
            ViewData["EsVistaSucursal"] = actor.Rol is "admin" or "encargado" or "abastecimiento";
            ViewData["OrigenAbastecimiento"] = true;
            return View("~/Views/TrasladosInventario/PedidoDetalle.cshtml", detail);
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
    }

    [Authorize(Roles = "superadmin,inventario"), HttpPost("pedidos/{id}/cancelar"), ValidateAntiForgeryToken]
    public async Task<IActionResult> CancelarPedido(string id, string motivo, string? sucursalId, CancellationToken ct)
    {
        try
        {
            await bodega.ActualizarEstadoPedidoAsync(new ActualizarEstadoPedidoDatos(id, "Cancelado", motivo), Actor(), ct);
            TempData["Success"] = "Pedido cancelado. El historial quedó registrado.";
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (KeyNotFoundException) { return NotFound(); }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index), new { tab = "recepciones", vista = "pedidos", sucursalId });
    }

    [HttpGet("traslados/{id}")]
    public async Task<IActionResult> DetalleTraslado(string id, CancellationToken ct)
    {
        try
        {
            var detail = await bodega.ObtenerTrasladoCompletoAsync(id, Actor(), ct);
            if (detail is null) return NotFound();
            ViewData["EsVistaSucursal"] = Actor().Rol is "admin" or "encargado" or "abastecimiento";
            ViewData["DevolucionesTraslado"] = await bodega.DevolucionesTrasladoAsync(id, Actor(), ct);
            return View("~/Views/TrasladosInventario/Detalle.cshtml", detail);
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
    }

    /// <summary>La sucursal despacha una devolución a Bodega Central; queda en tránsito hasta que Central la reciba.</summary>
    [Authorize(Roles = "superadmin,admin,abastecimiento,encargado"), HttpPost("traslados/{id}/devolver"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Devolver(string id, string operacion, string producto, decimal cantidad, string motivo, CancellationToken ct)
    {
        try
        {
            await bodega.DevolverAsync(operacion, id, producto, cantidad, motivo, Actor(), ct);
            TempData["Success"] = "Devolución despachada. Queda en tránsito hasta que Bodega Central confirme la recepción; la nota de crédito se emite al recibirla.";
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (KeyNotFoundException) { return NotFound(); }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(DetalleTraslado), new { id });
    }

    /// <summary>La sucursal anula su devolución mientras siga en tránsito; la existencia vuelve a su inventario.</summary>
    [Authorize(Roles = "superadmin,admin,abastecimiento,encargado"), HttpPost("traslados/{id}/devoluciones/{devolucionId}/anular"), ValidateAntiForgeryToken]
    public async Task<IActionResult> AnularDevolucion(string id, string devolucionId, string motivo, CancellationToken ct)
    {
        try
        {
            await bodega.AnularDevolucionAsync(devolucionId, motivo, Actor(), ct);
            TempData["Success"] = "Devolución anulada. La existencia volvió a tu sucursal.";
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (KeyNotFoundException) { return NotFound(); }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(DetalleTraslado), new { id });
    }

    [HttpPost("traslados/{id}/recibir-parcial"), ValidateAntiForgeryToken, RequestSizeLimit(11 * 1024 * 1024)]
    public async Task<IActionResult> RecibirParcial(string id, RecepcionParcialForm form, CancellationToken ct)
    {
        try
        {
            // Check destination scope before storing an uploaded receipt attachment.
            // The repository repeats this authorization inside the write transaction.
            if (await bodega.ObtenerTrasladoCompletoAsync(id, Actor(), ct) is null)
                return NotFound();

            var evidenciaUrl = "";
            if (form.Evidencia is { Length: > 0 })
            {
                if (form.Evidencia.Length > 10 * 1024 * 1024)
                    throw new InvalidOperationException("La evidencia supera el límite de 10 MB.");
                await using var ms = new MemoryStream();
                await form.Evidencia.CopyToAsync(ms, ct);
                evidenciaUrl = await liquidaciones.GuardarComprobanteAsync(form.Evidencia.FileName, form.Evidencia.ContentType,
                    ms.ToArray(), ct, sucursalId: User.FindFirst("sucursal_id")?.Value);
            }

            await bodega.RegistrarRecepcionParcialAsync(new RegistrarRecepcionTrasladoDatos(
                id,
                form.OperacionId,
                form.Observacion ?? "",
                evidenciaUrl,
                form.CerrarConDiferencia,
                form.Items.Select(x => new RecepcionParcialItemEntrada(
                    x.ProductoId, x.CantidadAceptada, x.CantidadFaltante, x.CantidadDanada, x.CantidadSobrante, x.MotivoDiferencia)).ToArray()), Actor(), ct);
            TempData["Success"] = "Recepción registrada. Las unidades aceptadas ingresaron al inventario de tu sucursal.";
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (KeyNotFoundException) { return NotFound(); }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(DetalleTraslado), new { id });
    }
}

