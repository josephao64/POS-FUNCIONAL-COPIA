using System.Security.Claims;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles = "superadmin,inventario")]
[Route("inventario/bodega")]
public sealed class BodegaController(
    GestionarCompras compras,
    GestionarBodegaCentral bodega,
    GestionarProveedores proveedores,
    GestionarLiquidaciones liquidaciones) : Controller
{
    private bool IsModalRequest() =>
        string.Equals(Request.Headers["X-Purchase-Modal"], "true", StringComparison.OrdinalIgnoreCase)
        || string.Equals(Request.Query["modal"], "true", StringComparison.OrdinalIgnoreCase);

    private IActionResult RenderForm(NuevaCompraViewModel model, bool isModal, int statusCode = StatusCodes.Status200OK)
    {
        if (!isModal) return View("~/Views/Compras/Nueva.cshtml", model);
        ViewData["PurchaseModal"] = true;
        Response.StatusCode = statusCode;
        return PartialView("~/Views/Compras/Nueva.cshtml", model);
    }

    [HttpGet("compras/verificar-duplicado")]
    public async Task<IActionResult> VerificarDuplicado(string? proveedorId, DateOnly fecha, decimal total, CancellationToken ct)
    {
        if (fecha == default || total <= 0m) return Json(new { ok = true, duplicados = Array.Empty<object>() });
        var dups = await compras.BuscarPosiblesDuplicadosAsync(UbicacionInventario.BodegaCentralId, proveedorId, null, fecha, total, null, ct);
        return Json(new
        {
            ok = true,
            duplicados = dups.Select(d => new
            {
                id = d.Id,
                proveedor = d.Proveedor,
                documento = string.IsNullOrWhiteSpace(d.Documento) ? "Sin referencia" : d.Documento,
                fecha = d.Fecha.ToString("dd/MM/yyyy"),
                tipo = string.Join(" · ", new[] { d.Tipo, d.FormaPago }.Where(v => !string.IsNullOrWhiteSpace(v))),
                total = d.Total,
                lineas = d.Lineas,
                hora = d.CreatedAt.HoraGuatemala().ToString("dd/MM/yyyy HH:mm"),
                url = $"/compras/{d.Id}"
            })
        });
    }

    [HttpGet("compras/nueva")]
    public async Task<IActionResult> NuevaCompra(CancellationToken ct) =>
        RenderForm(await Form(ct), IsModalRequest());

    [HttpPost("compras/nueva"), ValidateAntiForgeryToken, RequestSizeLimit(11 * 1024 * 1024)]
    public async Task<IActionResult> NuevaCompra(NuevaCompraViewModel model, CancellationToken ct)
    {
        var isModal = IsModalRequest();
        if (model.Fecha > FechaOperativa.Hoy)
            ModelState.AddModelError(nameof(model.Fecha), "La fecha de compra no puede ser futura.");
        if (model.Comprobante is { Length: > 10 * 1024 * 1024 })
            ModelState.AddModelError(nameof(model.Comprobante), "El comprobante supera 10 MB.");
        if (model.Tipo is not ("Contado" or "Crédito"))
            ModelState.AddModelError(nameof(model.Tipo), "Tipo de compra inválido.");
        if (model.Tipo == "Contado" && model.FormaPago is not ("Efectivo" or "Depósito" or "Tarjeta" or "Transferencia" or "Cheque"))
            ModelState.AddModelError(nameof(model.FormaPago), "Selecciona la forma de pago.");
        if (model.Items.Count == 0)
            ModelState.AddModelError(string.Empty, "Agrega al menos un producto.");
        foreach (var item in model.Items)
        {
            if (item.Cantidad <= 0 || decimal.Round(item.Cantidad, 3) != item.Cantidad)
                ModelState.AddModelError(string.Empty, "Las cantidades deben ser positivas y tener hasta tres decimales.");
            if (item.PrecioUnitario < 0 || decimal.Round(item.PrecioUnitario, 2) != item.PrecioUnitario)
                ModelState.AddModelError(string.Empty, "Los precios deben tener hasta dos decimales.");
        }
        if (!ModelState.IsValid)
            return RenderForm(await Form(ct, model), isModal, StatusCodes.Status422UnprocessableEntity);

        var variables = (await bodega.ListarPresentacionesEmpaqueAsync(null, true, ct))
            .Where(p => p.EsCompra && p.ContenidoVariable).Select(p => (p.ProductoId, p.Id)).ToHashSet();
        decimal computedTotal;
        try
        {
            computedTotal = model.Items.Sum(x =>
            {
                var cantidad = x.PresentacionId is long id && variables.Contains((x.ProductoId, id))
                    ? ReglasBodegaCentral.ContenidoReal(x.ContenidoReal ?? "", x.Cantidad) : x.Cantidad;
                return decimal.Round(cantidad * x.PrecioUnitario, 2, MidpointRounding.AwayFromZero);
            });
        }
        catch (InvalidOperationException ex)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
            return RenderForm(await Form(ct, model), isModal, StatusCodes.Status422UnprocessableEntity);
        }
        if (!model.ConfirmarDuplicado && computedTotal > 0m)
        {
            var duplicates = await compras.BuscarPosiblesDuplicadosAsync(UbicacionInventario.BodegaCentralId, model.ProveedorId, null, model.Fecha, computedTotal, null, ct);
            if (duplicates.Count > 0)
            {
                model.PosiblesDuplicados = duplicates;
                return RenderForm(await Form(ct, model), isModal, StatusCodes.Status422UnprocessableEntity);
            }
        }

        try
        {
            var attachment = "";
            if (model.Comprobante is { Length: > 0 })
            {
                await using var stream = new MemoryStream();
                await model.Comprobante.CopyToAsync(stream, ct);
                attachment = await liquidaciones.GuardarComprobanteAsync(model.Comprobante.FileName, model.Comprobante.ContentType,
                    stream.ToArray(), ct, sucursalId: UbicacionInventario.BodegaCentralId);
            }
            if (model.Tipo == "Crédito" && model.VencimientoCreditoManual.HasValue && model.VencimientoCreditoManual.Value < model.Fecha)
            {
                ModelState.AddModelError(nameof(model.VencimientoCreditoManual), "La fecha de vencimiento no puede ser anterior a la fecha de compra.");
                return RenderForm(await Form(ct, model), isModal, StatusCodes.Status422UnprocessableEntity);
            }
            var data = new NuevaCompraDatos(
                UbicacionInventario.BodegaCentralId,
                model.ProveedorId,
                (model.Documento ?? "").Trim(),
                model.Fecha,
                model.Tipo,
                model.Tipo == "Contado" ? model.FormaPago : null,
                (model.Observaciones ?? "").Trim(),
                model.Items.Select(x => new CompraLineaDatos(
                    x.ProductoId, x.Cantidad, x.PrecioUnitario, x.CodigoLote, x.FechaVencimiento, x.PresentacionId,
                    ContenidoReal: x.ContenidoReal)).ToArray(),
                ArchivoUrl: attachment,
                EmpresaCompradora: (model.EmpresaCompradora ?? "").Trim(),
                VencimientoCreditoManual: model.Tipo == "Crédito" ? model.VencimientoCreditoManual : null,
                RecepcionPendiente: model.RecepcionPendiente,
                OperacionId: model.OperacionId);
            await compras.CrearAsync(data, User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "", User.Identity?.Name ?? "",
                User.FindFirstValue(ClaimTypes.Role) ?? "", User.FindFirst("sucursal_id")?.Value,
                HttpContext.Connection.RemoteIpAddress?.ToString(), ct);
            var message = model.RecepcionPendiente
                ? "Compra registrada en bodega central como pendiente de recepción física. Confirma las unidades desde Compras y recepciones cuando llegue la mercadería."
                : "Factura / compra registrada. El documento y las existencias quedaron asociados a la bodega central.";
            TempData["Success"] = message;
            var redirectUrl = model.RecepcionPendiente
                ? "/inventario/traslados?tab=cuentas-pagar&subtab=compras"
                : model.Tipo == "Crédito"
                    ? "/inventario/traslados?tab=cuentas-pagar&subtab=facturas"
                    : "/inventario/traslados?tab=cuentas-pagar&subtab=compras";
            if (isModal)
                return Json(new { ok = true, message, redirectUrl });
            return Redirect(redirectUrl);
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (InvalidOperationException ex)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
            return RenderForm(await Form(ct, model), isModal, StatusCodes.Status422UnprocessableEntity);
        }
    }

    private async Task<NuevaCompraViewModel> Form(CancellationToken ct, NuevaCompraViewModel? model = null)
    {
        model ??= new NuevaCompraViewModel();
        model.SucursalId = UbicacionInventario.BodegaCentralId;
        model.EsSuperadmin = false;
        model.EsBodega = true;
        model.Sucursales = [];
        model.Proveedores = (await proveedores.ListarAsync("all", ct)).Where(x => x.Activo)
            .Select(x => (x.Id, x.Nombre, x.DiasCredito)).ToArray();
        var bodegaProducts = await bodega.ListarProductosBodegaAsync(new FiltroProductosBodega(Estado: "activos"), ct);
        model.Productos = bodegaProducts
            .Where(p => p.Tipo is "Insumo" or "NoTransformado")
            .Select(p => new ProductoCompraOpcion(p.ProductoId, p.Nombre, p.UnidadBase, p.CostoUnitarioBodega))
            .ToArray();
        model.PresentacionesCompra = bodegaProducts
            .ToDictionary(
                p => p.ProductoId,
                p => (IReadOnlyList<PresentacionEmpaqueFila>)p.Presentaciones.Where(pr => pr.Activa && pr.EsCompra).ToArray(),
                StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(model.OperacionId)) model.OperacionId = Guid.NewGuid().ToString("D");
        if (model.Items.Count == 0) model.Items = [new()];
        return model;
    }
}
