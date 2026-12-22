using System.Security.Claims;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Web.Models;
using ControlOperativo.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles = "superadmin,inventario")]
[Route("inventario/traslados")]
public sealed class TrasladosInventarioController(
    GestionarTrasladosInventario traslados,
    GestionarBodegaCentral bodega,
    GestionarProductos productos,
    GestionarProveedores proveedores,
    GestionarLiquidaciones liquidaciones,
    GestionarCuentasPorPagar cuentasPorPagar,
    GetDashboardPreference dashboardPreferences,
    ColaEscrituras colaEscrituras) : Controller
{
    private ActorInventario Actor() => new(
        User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "",
        User.Identity?.Name ?? "",
        User.FindFirstValue(ClaimTypes.Role) ?? "",
        User.FindFirst("sucursal_id")?.Value,
        HttpContext.Connection.RemoteIpAddress?.ToString())
        { DesdeBodegaCentral = true, EquipoLlave = EquipoBodegaCookie.Leer(Request) };

    [HttpPost("revaluar"), ValidateAntiForgeryToken, Authorize(Roles = "superadmin")]
    public async Task<IActionResult> Revaluar(string producto, decimal costo, string motivo, CancellationToken ct)
    {
        try
        {
            if (!ModelState.IsValid) throw new InvalidOperationException("Revisa los datos de la revaluación.");
            await bodega.RevaluarAsync(producto, costo, motivo, Actor(), ct);
            TempData["Success"] = "Costo promedio actualizado. Se conservan las cantidades y los costos originales de los lotes.";
        }
        catch (InvalidOperationException e) { TempData["Error"] = e.Message; }
        return RedirectToAction(nameof(Index), new { tab = "inventario", subtab = "existencias" });
    }

    /// <summary>Valoriza existencia de Bodega Central que ingresó sin costo conocido. Distinta de la revaluación.</summary>
    [HttpPost("valorizar-pendiente"), ValidateAntiForgeryToken, Authorize(Roles = "superadmin")]
    public async Task<IActionResult> ValorizarPendiente(Guid id, string producto, decimal cantidad, decimal? costo, decimal? importe,
        long? loteId, string? documento, string motivo, CancellationToken ct)
    {
        try
        {
            if (!ModelState.IsValid) throw new InvalidOperationException("Revisa los datos de la valorización.");
            await bodega.ValorizarPendienteAsync(id, producto, cantidad, costo, importe, loteId, documento ?? "", motivo, Actor(), ct);
            TempData["Success"] = "Existencia valorizada. El costo promedio incorpora la cantidad valorizada.";
        }
        catch (InvalidOperationException e) { TempData["Error"] = e.Message; }
        return RedirectToAction(nameof(Index), new { tab = "reportes", subtab = "valoracion" });
    }

    /// <summary>Bodega Central anula una devolución en tránsito: la existencia vuelve a la sucursal, sin nota de crédito.</summary>
    [HttpPost("devoluciones/{id}/anular"), ValidateAntiForgeryToken]
    public async Task<IActionResult> AnularDevolucion(string id, string traslado, string motivo, CancellationToken ct)
    {
        try
        {
            await bodega.AnularDevolucionAsync(id, motivo, Actor(), ct);
            TempData["Success"] = "Devolución anulada. La existencia volvió a la sucursal y no se emitió nota de crédito.";
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (KeyNotFoundException) { return NotFound(); }
        catch (InvalidOperationException e) { TempData["Error"] = e.Message; }
        return string.IsNullOrWhiteSpace(traslado)
            ? RedirectToAction(nameof(Index), new { tab = "reportes", subtab = "devoluciones" })
            : RedirectToAction(nameof(Detalle), new { id = traslado });
    }

    /// <summary>Bodega Central confirma la recepción física de una devolución en tránsito y emite la nota de crédito.</summary>
    [HttpPost("devoluciones/{id}/recibir"), ValidateAntiForgeryToken]
    public async Task<IActionResult> RecibirDevolucion(string id, string traslado, CancellationToken ct)
    {
        try
        {
            await bodega.RecibirDevolucionAsync(id, Actor(), ct);
            TempData["Success"] = "Devolución recibida. Se emitió la nota de crédito al costo original del despacho.";
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (KeyNotFoundException) { return NotFound(); }
        catch (InvalidOperationException e) { TempData["Error"] = e.Message; }
        return string.IsNullOrWhiteSpace(traslado)
            ? RedirectToAction(nameof(Index), new { tab = "reportes", subtab = "devoluciones" })
            : RedirectToAction(nameof(Detalle), new { id = traslado });
    }

    [HttpPost("cuentas-pagar/{id}/pago"), ValidateAntiForgeryToken, Authorize(Roles = "superadmin,inventario")]
    public async Task<IActionResult> PagoCentral(string id, decimal monto, string banco, CancellationToken ct)
    {
        var actor = Actor();
        try
        {
            if (!ModelState.IsValid || string.IsNullOrWhiteSpace(banco) || monto <= 0m || decimal.Round(monto, 2) != monto)
                throw new InvalidOperationException("Selecciona el banco y un monto válido.");
            var proveedor = await cuentasPorPagar.PagarAsync(id, UbicacionInventario.BodegaCentralId, monto, banco,
                "", actor.Uid, actor.Nombre, actor.Rol, HttpContext.Connection.RemoteIpAddress?.ToString(), ct);
            if (proveedor is null) return NotFound();
            TempData["Success"] = "Pago bancario registrado en Bodega Central.";
        }
        catch (InvalidOperationException e) { TempData["Error"] = e.Message; }
        return RedirectToAction(nameof(Index), new { tab = "cuentas-pagar", subtab = "facturas" });
    }

    [HttpGet("")]
    public async Task<IActionResult> Index(
        string? tab = null,
        string? subtab = null,
        string? sucursalId = null,
        string? estado = null,
        string? tipo = null,
        string? categoria = null,
        string? buscar = null,
        string? folio = null,
        string? producto = null,
        DateOnly? desde = null,
        DateOnly? hasta = null,
        bool pagadas = false,
        string? desdePedido = null,
        string? editarBorrador = null,
        CancellationToken ct = default)
    {
        var rawTab = (tab ?? "").Trim().ToLowerInvariant();
        if (rawTab == "inventario" && string.Equals(subtab?.Trim(), "compras", StringComparison.OrdinalIgnoreCase))
            return RedirectToAction(nameof(Index), new { tab = "cuentas-pagar", subtab = "compras", estado, buscar, sucursalId });

        var activeTab = !string.IsNullOrWhiteSpace(desdePedido) || !string.IsNullOrWhiteSpace(editarBorrador)
            ? "traslados"
            : ReglasBodegaCentral.NormalizarPestanaBodega(rawTab);

        string resolvedSubTab;
        if (activeTab == "inventario")
        {
            resolvedSubTab = (subtab ?? "").Trim().ToLowerInvariant() switch
            {
                "lotes" => "lotes",
                _ => "existencias"
            };
        }
        else if (activeTab == "productos")
        {
            resolvedSubTab = (subtab ?? "").Trim().ToLowerInvariant() switch
            {
                "categorias" => "categorias",
                "unidades" => "unidades",
                _ => "catalogo"
            };
        }
        else if (activeTab == "cuentas-pagar")
        {
            resolvedSubTab = (subtab ?? "").Trim().ToLowerInvariant() switch
            {
                "compras" => "compras",
                "encargos" => "encargos",
                "facturas" => "facturas",
                _ => rawTab == "compras" ? "compras" : "facturas"
            };
        }
        else if (activeTab == "reportes")
        {
            resolvedSubTab = subtab?.Trim().ToLowerInvariant() switch
            {
                "valoracion" => "valoracion",
                "devoluciones" => "devoluciones",
                _ => "seguimiento"
            };
        }
        else if (activeTab == "traslados")
        {
            if (!string.IsNullOrWhiteSpace(desdePedido) || !string.IsNullOrWhiteSpace(editarBorrador))
                resolvedSubTab = "historial";
            else
            {
                resolvedSubTab = (subtab ?? "").Trim().ToLowerInvariant() switch
                {
                    "pedidos" => "pedidos",
                    "nuevo" => "historial",
                    "historial" => "historial",
                    _ => rawTab == "pedidos" ? "pedidos"
                        : "historial"
                };
            }
        }
        else
        {
            resolvedSubTab = "";
        }

        var actor = Actor();
        var context = await traslados.PrepararAsync(ct);
        var sucursalFiltro = !string.IsNullOrWhiteSpace(sucursalId)
                             && !string.Equals(sucursalId, "all", StringComparison.OrdinalIgnoreCase)
                             && context.Sucursales.Any(s => s.Id == sucursalId)
            ? sucursalId
            : null;

        DashboardBodegaResumen? dashboard = activeTab == "dashboard"
            ? await bodega.ObtenerDashboardBodegaAsync(actor, ct)
            : null;

        IReadOnlyList<MovimientoBodegaDetalleFila> movimientosDetalle = activeTab == "movimientos"
            ? await bodega.ListarMovimientosBodegaAsync(new FiltroMovimientosBodega(producto ?? buscar, tipo, desde, hasta, 300, Request.Query["kardex"].ToString()), ct)
            : [];

        IReadOnlyList<ExistenciaUbicacionDetalle> existenciasBodegaDetalle = activeTab == "inventario"
            ? await bodega.ConsultarExistenciasUbicacionAsync(UbicacionInventario.BodegaCentralId, "", ct)
            : [];

        IReadOnlyList<ProductoBodegaFila> catalogoBodega = [];
        IReadOnlyList<UnidadBodegaFila> unidadesBodega = [];
        IReadOnlyList<CategoriaBodegaFila> categoriasBodega = [];
        IReadOnlyList<(string Id, string Nombre)> proveedoresActivos = [];
        IReadOnlyDictionary<string, IReadOnlyList<PresentacionEmpaqueFila>> presentacionesPorProducto =
            new Dictionary<string, IReadOnlyList<PresentacionEmpaqueFila>>();

        if (activeTab == "productos")
        {
            catalogoBodega = await bodega.ListarProductosBodegaAsync(new FiltroProductosBodega(buscar, tipo, categoria, estado), ct);
            unidadesBodega = await bodega.ListarUnidadesBodegaAsync(false, ct);
            categoriasBodega = await bodega.ListarCategoriasBodegaAsync(false, ct);
            proveedoresActivos = (await proveedores.ListarAsync("all", ct)).Where(x => x.Activo)
                .Select(x => (x.Id, x.Nombre)).ToArray();
        }
        else if (activeTab is "inventario" or "traslados")
        {
            presentacionesPorProducto = (await bodega.ListarPresentacionesEmpaqueAsync(null, true, ct))
                .GroupBy(x => x.ProductoId, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<PresentacionEmpaqueFila>)g.ToArray(), StringComparer.Ordinal);
        }
        if (activeTab == "traslados")
        {
            unidadesBodega = await bodega.ListarUnidadesBodegaAsync(true, ct);
            categoriasBodega = await bodega.ListarCategoriasBodegaAsync(true, ct);
        }
        IReadOnlyList<ProductoResumen> catalogoProductos = [];

        IReadOnlyList<LoteBodegaFila> lotes = activeTab is "inventario" or "traslados"
            ? await bodega.ListarLotesBodegaAsync(null, true, ct)
            : [];
        IReadOnlyList<AlertaStockUbicacion> alertasUbicacion = [];
        IReadOnlyList<TrasladoHistorialExtendido> trasladosExt = activeTab == "traslados"
            ? await bodega.ListarTrasladosFiltradosAsync(
                new FiltroTraslados(sucursalFiltro, resolvedSubTab == "historial" ? estado : null, producto, folio, desde, hasta), actor, ct)
            : [];
        IReadOnlyList<CompraBodegaResumen> comprasDet = activeTab == "cuentas-pagar"
            ? await bodega.ListarComprasBodegaAsync(resolvedSubTab == "compras" ? estado : null, resolvedSubTab == "compras" ? buscar : null, ct)
            : [];
        IReadOnlyList<PedidoResumenFila> pedidos = activeTab == "traslados"
            ? await bodega.ListarPedidosAsync(
                new FiltroPedidos(sucursalFiltro, resolvedSubTab == "pedidos" ? estado : null, buscar, desde, hasta), actor, ct)
            : [];
        var estadoCuenta = activeTab == "credito"
            ? await bodega.ObtenerEstadoCuentaCreditoAsync(sucursalFiltro, desde, hasta, estado, actor, ct)
            : null;
        if (activeTab == "reportes" && resolvedSubTab == "devoluciones")
            ViewData["Retornos"] = await bodega.DevolucionesAsync(actor, ct);
        if (activeTab == "reportes" && resolvedSubTab == "valoracion")
        {
            ViewData["Valorizacion"] = await bodega.ValorizacionAsync(actor, ct);
            ViewData["Revaluaciones"] = await bodega.RevaluacionesAsync(actor, ct);
            ViewData["ValorizacionesPendientes"] = await bodega.ValorizacionesPendientesAsync(actor, ct);
        }
        if (activeTab == "cuentas-pagar" && resolvedSubTab == "compras" && comprasDet.Count > 0)
            ViewData["DestinosDirectos"] = (await bodega.SeguimientoComprasAsync(actor, ct)).Asignaciones;
        if (activeTab == "cuentas-pagar" && resolvedSubTab == "encargos")
        {
            ViewData["Reservas"] = await bodega.EncargosAsync(actor, ct);
            ViewData["SeguimientoCompras"] = await bodega.SeguimientoComprasAsync(actor, ct);
            ViewData["RetencionesCentral"] = (await bodega.RetencionesAsync(actor, ct)).Retenciones.Where(r => r.Pendiente > 0m).ToList();
        }
        var reportes = activeTab == "reportes" && resolvedSubTab == "seguimiento"
            ? await bodega.ObtenerReportesBodegaAsync(new FiltroReportesBodega(sucursalFiltro, producto, folio, estado, desde, hasta), actor, ct)
            : null;
        IReadOnlyList<AuditoriaBodegaFila> auditoria = activeTab == "auditoria"
            ? await bodega.ListarAuditoriaBodegaAsync(new FiltroAuditoriaBodega(desde, hasta, estado, buscar, 300), ct)
            : [];
        IReadOnlyList<CuentaProveedorItem> cuentasPagar = [];
        if (activeTab == "cuentas-pagar")
        {
            if (User.IsInRole("superadmin") || User.IsInRole("inventario")) ViewData["BancosCentral"] = await bodega.BancosBodegaAsync(actor, ct);
            var rawCxp = await cuentasPorPagar.ListarAsync(UbicacionInventario.BodegaCentralId, pagadas, ct);
            var qCxp = (buscar ?? "").Trim();
            cuentasPagar = string.IsNullOrEmpty(qCxp)
                ? rawCxp
                : rawCxp.Where(c =>
                    c.Proveedor.Contains(qCxp, StringComparison.OrdinalIgnoreCase)
                    || c.Referencia.Contains(qCxp, StringComparison.OrdinalIgnoreCase)).ToArray();
        }

        var categorias = categoriasBodega.Count > 0
            ? categoriasBodega.Where(c => c.Activa).Select(c => c.Nombre).ToArray()
            : (await productos.CategoriasAsync(ct)).Select(c => c.Nombre).ToArray();

        PedidoDetalle? pedidoParaTraslado = null;
        if (!string.IsNullOrWhiteSpace(desdePedido))
            pedidoParaTraslado = await bodega.ObtenerPedidoAsync(desdePedido, actor, ct);

        TrasladoCompletoDetalle? borradorEditar = null;
        if (!string.IsNullOrWhiteSpace(editarBorrador))
        {
            var candidate = await bodega.ObtenerTrasladoCompletoAsync(editarBorrador, actor, ct);
            if (candidate is not null && candidate.Traslado.Estado == "Borrador")
                borradorEditar = candidate;
        }

        return View(new TrasladosInventarioViewModel
        {
            ActiveTab = activeTab,
            SubTab = resolvedSubTab,
            Dashboard = dashboard,
            DashboardPreference = dashboard is null ? null : await dashboardPreferences.ExecuteAsync(actor.Uid, "bodega", ct),
            Sucursales = context.Sucursales,
            Historial = context.Historial,
            TrasladosExtendidos = trasladosExt,
            ProductosBodega = context.ProductosBodega,
            ExistenciasBodegaDetalle = existenciasBodegaDetalle,
            MovimientosBodega = context.MovimientosBodega,
            MovimientosDetalle = movimientosDetalle,
            CatalogoProductos = catalogoProductos,
            CatalogoBodega = catalogoBodega,
            UnidadesBodega = unidadesBodega,
            CategoriasBodega = categoriasBodega,
            ProveedoresActivos = proveedoresActivos,
            PresentacionesPorProducto = presentacionesPorProducto,
            AuditoriaBodega = auditoria,
            CuentasPorPagarBodega = cuentasPagar,
            AlertasStockBodega = context.AlertasStockBodega,
            AlertasUbicacion = alertasUbicacion,
            LotesBodega = lotes,
            ComprasBodega = [],
            ComprasBodegaDetalle = comprasDet,
            Pedidos = pedidos,
            EstadoCuenta = estadoCuenta,
            Reportes = reportes,
            CategoriasActivas = categorias,
            PedidoParaTraslado = pedidoParaTraslado,
            BorradorAEditar = borradorEditar,
            EsSuperadmin = User.IsInRole("superadmin"),
            EsEncargado = User.IsInRole("inventario"),
            Usuario = User.Identity?.Name ?? "",
            FiltroSucursal = sucursalFiltro,
            FiltroEstado = estado,
            FiltroTipo = tipo,
            FiltroCategoria = categoria,
            FiltroBuscar = buscar,
            FiltroFolio = folio,
            FiltroProducto = producto,
            FiltroDesde = desde,
            FiltroHasta = hasta,
            IncluirPagadas = pagadas
        });
    }

    [HttpGet("productos")]
    public async Task<IActionResult> Productos(string origenTipo, string? origenSucursalId, string q = "", bool soloDisponibles = true, CancellationToken ct = default)
    {
        try { return Json(await traslados.BuscarProductosAsync(origenTipo, origenSucursalId, q.Trim(), soloDisponibles, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpGet("lotes")]
    public async Task<IActionResult> Lotes(string productoId, CancellationToken ct = default)
    {
        var lotes = await bodega.ListarLotesBodegaAsync(productoId, true, ct);
        return Json(lotes);
    }

    [HttpGet("existencias-sucursal")]
    public async Task<IActionResult> ExistenciasSucursal(string sucursalId, string q = "", CancellationToken ct = default)
    {
        try { return Json(await bodega.ConsultarExistenciasUbicacionAsync(sucursalId, q.Trim(), ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    // Legacy endpoint conservado 100% compatible
    [HttpPost("despachar"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Despachar(RegistrarTrasladoForm form, CancellationToken ct)
    {
        try
        {
            var id = await traslados.DespacharAsync(new CrearTrasladoDatos(form.OperacionId, form.OrigenTipo, form.OrigenSucursalId,
                form.DestinoTipo, form.DestinoSucursalId, form.Motivo, form.Items.Select(x => new TrasladoFilaEntrada(x.ProductoId, x.Cantidad)).ToArray()), Actor(), ct);
            TempData["Success"] = "Traslado despachado. El origen ya fue descontado y el inventario de destino se actualizará al recibir.";
            return RedirectToAction(nameof(Detalle), new { id });
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; return RedirectToAction(nameof(Index), new { tab = "traslados" }); }
    }

    [HttpPost("guardar"), ValidateAntiForgeryToken]
    public async Task<IActionResult> GuardarTraslado(GuardarTrasladoExtendidoForm form, CancellationToken ct)
    {
        var desdeModal = Request.GetTypedHeaders().Accept?.Any(value =>
            string.Equals(value.MediaType.Value, "application/json", StringComparison.OrdinalIgnoreCase)) == true;
        if (desdeModal && !ModelState.IsValid)
            return UnprocessableEntity(new { error = "Revisa las cantidades y los datos del traslado." });
        try
        {
            var id = await bodega.GuardarODespacharTrasladoAsync(new GuardarTrasladoDatos(
                form.OperacionId,
                form.OrigenTipo,
                form.OrigenSucursalId,
                form.DestinoTipo,
                form.DestinoSucursalId,
                form.Motivo,
                form.Items.Select(x => new TrasladoItemExtendidoEntrada(x.ProductoId, x.Cantidad,
                    form.OrigenTipo == "Sucursal" && form.DestinoTipo == "Sucursal" ? x.ValorUnitarioInterno : null, x.LoteId, x.PresentacionId)).ToArray(),
                form.GuardarComoBorrador,
                form.PedidoId,
                form.TrasladoIdEditar), Actor(), ct);
            TempData["Success"] = form.GuardarComoBorrador
                ? "Borrador de traslado guardado. Aún no descuenta existencias hasta despacharlo."
                : "Traslado despachado. El origen fue descontado y queda pendiente de recepción en destino.";
            if (desdeModal)
                return Json(new { redirectUrl = Url.Action(nameof(Detalle), new { id }) });
            return RedirectToAction(nameof(Detalle), new { id });
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (KeyNotFoundException) { return NotFound(); }
        catch (InvalidOperationException ex)
        {
            if (desdeModal) return UnprocessableEntity(new { error = ex.Message });
            TempData["Error"] = ex.Message;
            return RedirectToAction(nameof(Index), new { tab = "traslados", subtab = "nuevo", desdePedido = form.PedidoId, editarBorrador = form.TrasladoIdEditar });
        }
    }

    [HttpPost("{id}/despachar-borrador"), ValidateAntiForgeryToken]
    public async Task<IActionResult> DespacharBorrador(string id, CancellationToken ct)
    {
        try
        {
            await bodega.DespacharBorradorAsync(id, Actor(), ct);
            TempData["Success"] = "Borrador despachado a tránsito. Existencias de origen descontadas.";
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (KeyNotFoundException) { return NotFound(); }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Detalle), new { id });
    }

    [HttpPost("{id}/cancelar-borrador"), ValidateAntiForgeryToken]
    public async Task<IActionResult> CancelarBorrador(string id, string motivo, CancellationToken ct)
    {
        try
        {
            await bodega.CancelarTrasladoBorradorAsync(id, motivo, Actor(), ct);
            TempData["Success"] = "Borrador cancelado. El historial quedó conservado.";
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (KeyNotFoundException) { return NotFound(); }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Detalle), new { id });
    }

    [HttpPost("{id}/revertir"), ValidateAntiForgeryToken]
    public async Task<IActionResult> RevertirTraslado(string id, string motivo, CancellationToken ct)
    {
        try
        {
            await bodega.RevertirTrasladoEnTransitoAsync(id, motivo, Actor(), ct);
            TempData["Success"] = "Traslado en tránsito revertido y existencias devueltas al origen.";
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (KeyNotFoundException) { return NotFound(); }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Detalle), new { id });
    }

    [HttpPost("entrada-bodega"), ValidateAntiForgeryToken]
    public async Task<IActionResult> EntradaBodega(RegistrarEntradaBodegaForm form, CancellationToken ct)
    {
        var json = Request.GetTypedHeaders().Accept?.Any(value =>
            string.Equals(value.MediaType.Value, "application/json", StringComparison.OrdinalIgnoreCase)) == true;
        if (json && !ModelState.IsValid)
            return UnprocessableEntity(new { error = "Revisa las cantidades y el motivo de la entrada." });
        try
        {
            using var lease = await colaEscrituras.EsperarEntradaBodegaAsync(ct);
            if (!lease.IsAcquired)
            {
                const string message = "Hay entradas de bodega en espera. Intenta guardar de nuevo en un momento.";
                Response.Headers.RetryAfter = "1";
                if (json) return StatusCode(429, new { code = "REINTENTAR_ENTRADA", error = message });
                TempData["Error"] = message;
                return RedirectToAction(nameof(Index), new { tab = "inventario", subtab = "existencias" });
            }
            var id = await traslados.RegistrarEntradaBodegaAsync(new RegistrarEntradaBodegaDatos(form.OperacionId, form.Motivo,
                form.Items.Select(x => new TrasladoFilaEntrada(x.ProductoId, x.Cantidad)).ToArray()), Actor(), ct);
            if (json) return Ok(new { id });
            TempData["Success"] = "Entrada registrada en la bodega central.";
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (InvalidOperationException ex)
        {
            if (json)
            {
                if (ex.GetBaseException() is PostgresException
                    { SqlState: PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected })
                    return Conflict(new { code = "REINTENTAR_ENTRADA", error = ex.Message });
                return UnprocessableEntity(new { error = ex.Message });
            }
            TempData["Error"] = ex.Message;
        }
        return RedirectToAction(nameof(Index), new { tab = "inventario", subtab = "existencias" });
    }

    /// <summary>Asigna cantidades de una compra de Bodega Central a pedidos por encargo (líneas pedidoItemId:cantidad).</summary>
    [HttpPost("compras/asignar"), ValidateAntiForgeryToken]
    public async Task<IActionResult> AsignarCompra(Guid id, string compraId, string productoId, long[] pedidoItemId, decimal?[] cantidad, CancellationToken ct)
    {
        try
        {
            if (!ModelState.IsValid || pedidoItemId.Length != cantidad.Length) throw new InvalidOperationException("Revisa las cantidades asignadas.");
            var asignaciones = pedidoItemId.Zip(cantidad).Where(x => x.Second is > 0m)
                .Select(x => new AsignacionCompraPedido(x.First, x.Second!.Value)).ToArray();
            await bodega.AsignarCompraAPedidosAsync(id, compraId, productoId, asignaciones, Actor(), ct);
            TempData["Success"] = "Compra asignada a los pedidos. Las existencias provienen de la recepción de la compra.";
        }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index), new { tab = "cuentas-pagar", subtab = "encargos" });
    }

    [HttpPost("compras/asignaciones/{asignacionId}/anular"), ValidateAntiForgeryToken]
    public async Task<IActionResult> AnularAsignacionCompra(string asignacionId, string motivo, CancellationToken ct)
    {
        try
        {
            await bodega.AnularAsignacionCompraAsync(asignacionId, motivo, Actor(), ct);
            TempData["Success"] = "Asignación anulada.";
        }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index), new { tab = "cuentas-pagar", subtab = "encargos" });
    }

    [HttpPost("compras/resolver-sobrante"), ValidateAntiForgeryToken]
    public async Task<IActionResult> ResolverSobrante(Guid id, long capaId, string destino, decimal cantidad,
        long? pedidoItemDestinoId, string? clase, string motivo, string? documento, CancellationToken ct)
    {
        try
        {
            if (!ModelState.IsValid) throw new InvalidOperationException("Revisa los datos de la resolución.");
            var actor = Actor();
            if (destino == "Proveedor")
            {
                var origen = (await bodega.EncargosAsync(actor, ct)).Capas.SingleOrDefault(x => x.CapaId == capaId)
                    ?? throw new InvalidOperationException("El sobrante ya no está disponible.");
                await bodega.DevolverAProveedorAsync(new DevolverProveedorDatos(id, origen.CompraId, origen.ProductoId,
                    cantidad, null, null, documento ?? "", motivo, capaId), actor, ct);
            }
            else
                await bodega.ResolverSobranteEncargoAsync(new(id, capaId, destino, cantidad, pedidoItemDestinoId, clase, motivo), actor, ct);
            TempData["Success"] = "Resolución registrada. El saldo restante queda pendiente.";
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index), new { tab = "cuentas-pagar", subtab = "encargos" });
    }

    [HttpPost("compras/devolver-proveedor"), ValidateAntiForgeryToken]
    public async Task<IActionResult> DevolverProveedor(Guid id, string compraProducto, decimal cantidad, long? loteId,
        string? retencion, string? documento, string motivo, CancellationToken ct)
    {
        try
        {
            var partes = (compraProducto ?? "").Split('|');
            if (!ModelState.IsValid || partes.Length != 2) throw new InvalidOperationException("Revisa los datos de la devolución.");
            var (compraId, productoId) = (partes[0], partes[1]);
            await bodega.DevolverAProveedorAsync(new DevolverProveedorDatos(id, compraId, productoId, cantidad, loteId,
                string.IsNullOrWhiteSpace(retencion) ? null : retencion, documento ?? "", motivo), Actor(), ct);
            TempData["Success"] = "Devolución a proveedor registrada.";
        }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index), new { tab = "cuentas-pagar", subtab = "encargos" });
    }

    [HttpGet("retenidos")]
    public async Task<IActionResult> Retenidos(CancellationToken ct) =>
        View(await bodega.RetencionesAsync(Actor(), ct));

    [HttpPost("retenidos/resolver"), ValidateAntiForgeryToken, Authorize(Roles = "superadmin")]
    public async Task<IActionResult> ResolverRetencion(Guid id, string operacion, decimal cantidad, string destino, string motivo,
        CancellationToken ct)
    {
        try
        {
            if (!ModelState.IsValid) throw new InvalidOperationException("Completa los datos de la resolución.");
            await bodega.ResolverRetencionAsync(id, operacion, cantidad, destino, motivo, Actor(), ct);
            TempData["Success"] = "Resolución registrada.";
        }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Retenidos));
    }

    [HttpPost("ajuste-bodega"), ValidateAntiForgeryToken]
    public async Task<IActionResult> AjusteBodega(AjusteBodegaForm form, CancellationToken ct)
    {
        try
        {
            if (form.Sentido is not ("Entrada" or "Salida"))
                throw new InvalidOperationException("Selecciona el sentido del ajuste.");
            var esSalidaJustificada = !string.IsNullOrWhiteSpace(form.SubtipoSalida);
            var delta = (esSalidaJustificada || string.Equals(form.Sentido, "Salida", StringComparison.OrdinalIgnoreCase))
                ? -Math.Abs(form.Cantidad)
                : Math.Abs(form.Cantidad);
            await bodega.RegistrarAjusteBodegaAsync(new RegistrarAjusteBodegaDatos(
                form.OperacionId, form.ProductoId, delta, form.Motivo, form.CodigoLote, form.FechaVencimiento, form.LoteId, form.PresentacionId, form.SubtipoSalida, form.CostoEntrada, form.ContenidoReal), Actor(), ct);
            TempData["Success"] = esSalidaJustificada
                ? "Salida justificada registrada en Bodega Central con trazabilidad completa."
                : "Ajuste de bodega registrado con trazabilidad completa.";
        }
        catch (UnauthorizedAccessException ex) { TempData["Error"] = ex.Message; }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index), new { tab = "inventario", subtab = "existencias" });
    }

    [HttpPost("minimo"), ValidateAntiForgeryToken]
    public async Task<IActionResult> GuardarMinimo(MinimoUbicacionForm form, CancellationToken ct)
    {
        try
        {
            await bodega.GuardarMinimoUbicacionAsync(new GuardarMinimoUbicacionDatos(form.UbicacionId, form.ProductoId, form.StockMinimo), Actor(), ct);
            TempData["Success"] = "Stock mínimo configurado para el producto en Bodega Central.";
        }
        catch (UnauthorizedAccessException ex) { TempData["Error"] = ex.Message; }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index), new { tab = "inventario", subtab = "existencias" });
    }

    [HttpPost("producto-rapido"), ValidateAntiForgeryToken]
    public async Task<IActionResult> ProductoRapido([FromBody] ProductoRapidoBodegaForm form, CancellationToken ct)
    {
        try
        {
            var created = await bodega.CrearProductoRapidoBodegaAsync(new CrearProductoRapidoCargaDatos(
                UbicacionInventario.BodegaCentralId,
                form.Nombre,
                form.Tipo,
                form.Unidad,
                form.Categoria,
                form.Codigo,
                form.CodigoBarras,
                form.PrecioVenta,
                form.CostoUnitario,
                form.Vendible), Actor(), ct);
            return Json(new { ok = true, producto = created });
        }
        catch (UnauthorizedAccessException ex) { return StatusCode(403, new { ok = false, error = ex.Message }); }
        catch (InvalidOperationException ex) { return BadRequest(new { ok = false, error = ex.Message }); }
    }

    [HttpPost("compras/{compraId}/recibir"), ValidateAntiForgeryToken]
    public async Task<IActionResult> RecibirCompra(string compraId, RecepcionCompraForm form, CancellationToken ct)
    {
        try
        {
            await bodega.ConfirmarRecepcionCompraAsync(new ConfirmarRecepcionCompraDatos(
                compraId,
                form.OperacionId,
                form.Observacion ?? "",
                form.Lineas.Select(x => new RecepcionCompraLineaEntrada(x.CompraItemId, x.CantidadRecibida, x.CodigoLote, x.FechaVencimiento, x.Empaques, x.ContenidoReal, x.AsignacionDirecta)).ToArray()), Actor(), ct);
            TempData["Success"] = form.Lineas.Any(x => !string.IsNullOrWhiteSpace(x.AsignacionDirecta) && (x.CantidadRecibida > 0m || !string.IsNullOrWhiteSpace(x.ContenidoReal)))
                ? "Compra registrada. Las entregas directas quedan en tránsito hasta que la sucursal confirme la recepción."
                : "Recepción física de compra confirmada. Existencias y lotes actualizados en bodega.";
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (KeyNotFoundException) { return NotFound(); }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index), new { tab = "cuentas-pagar", subtab = "compras" });
    }

    [HttpGet("pedidos/{id}")]
    public async Task<IActionResult> DetallePedido(string id, CancellationToken ct)
    {
        try
        {
            var detail = await bodega.ObtenerPedidoAsync(id, Actor(), ct);
            return detail is null ? NotFound() : View("PedidoDetalle", detail);
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
    }

    [HttpPost("pedidos/{id}/estado"), ValidateAntiForgeryToken]
    public async Task<IActionResult> ActualizarPedido(string id, ActualizarPedidoForm form, CancellationToken ct)
    {
        try
        {
            await bodega.ActualizarEstadoPedidoAsync(new ActualizarEstadoPedidoDatos(
                id,
                form.NuevoEstado,
                form.MotivoCierre,
                form.Aprobaciones.Select(x => new PedidoItemAprobacion(x.ProductoId, x.CantidadAprobada, x.EnEmpaque, x.ItemId)).ToArray()), Actor(), ct);
            TempData["Success"] = $"Estado del pedido actualizado a {form.NuevoEstado}.";
        }
        catch (UnauthorizedAccessException ex) { TempData["Error"] = ex.Message; }
        catch (KeyNotFoundException) { return NotFound(); }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(DetallePedido), new { id });
    }

    // Legacy 1-shot receive preserved
    [HttpPost("{id}/recibir"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Recibir(string id, ConfirmarRecepcionForm form, CancellationToken ct)
    {
        try
        {
            await traslados.RecibirAsync(id, form.Items.Select(x => new TrasladoFilaRecepcion(x.ProductoId, x.CantidadRecibida)).ToArray(), Actor(), ct);
            TempData["Success"] = "Recepción registrada con las cantidades físicas confirmadas.";
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (KeyNotFoundException) { return NotFound(); }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Detalle), new { id });
    }

    [HttpPost("{id}/recibir-parcial"), ValidateAntiForgeryToken, RequestSizeLimit(11 * 1024 * 1024)]
    public async Task<IActionResult> RecibirParcial(string id, RecepcionParcialForm form, CancellationToken ct)
    {
        try
        {
            var evidenciaUrl = "";
            if (form.Evidencia is { Length: > 0 })
            {
                if (form.Evidencia.Length > 10 * 1024 * 1024)
                    throw new InvalidOperationException("La evidencia supera el límite de 10 MB.");
                await using var ms = new MemoryStream();
                await form.Evidencia.CopyToAsync(ms, ct);
                evidenciaUrl = await liquidaciones.GuardarComprobanteAsync(form.Evidencia.FileName, form.Evidencia.ContentType,
                    ms.ToArray(), ct, sucursalId: UbicacionInventario.BodegaCentralId);
            }

            await bodega.RegistrarRecepcionParcialAsync(new RegistrarRecepcionTrasladoDatos(
                id,
                form.OperacionId,
                form.Observacion ?? "",
                evidenciaUrl,
                form.CerrarConDiferencia,
                form.Items.Select(x => new RecepcionParcialItemEntrada(
                    x.ProductoId, x.CantidadAceptada, x.CantidadFaltante, x.CantidadDanada, x.CantidadSobrante, x.MotivoDiferencia, x.OrigenDiferenciaId)).ToArray()), Actor(), ct);
            TempData["Success"] = "Recepción registrada. Las unidades aceptadas ingresaron al destino y se actualizó el crédito interno si aplica.";
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (KeyNotFoundException) { return NotFound(); }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Detalle), new { id });
    }

    [HttpPost("{id}/sobrante/{recepcionItemId:long}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> ResolverSobrante(string id, long recepcionItemId, bool aprobar, string motivo, CancellationToken ct)
    {
        try
        {
            await bodega.ResolverSobranteAsync(recepcionItemId, aprobar, motivo, Actor(), ct);
            TempData["Success"] = aprobar
                ? "Sobrante aprobado e ingresado al inventario de destino."
                : "Sobrante rechazado sin alterar inventario.";
        }
        catch (UnauthorizedAccessException ex) { TempData["Error"] = ex.Message; }
        catch (KeyNotFoundException) { return NotFound(); }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Detalle), new { id });
    }

    [HttpPost("{id}/faltante/{recepcionItemId:long}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> ResolverFaltante(string id, long recepcionItemId, string resolucion, string motivo, CancellationToken ct)
    {
        try
        {
            await bodega.ResolverFaltanteAsync(recepcionItemId, resolucion, motivo, Actor(), ct);
            TempData["Success"] = $"Diferencia resuelta mediante {resolucion}.";
        }
        catch (UnauthorizedAccessException ex) { TempData["Error"] = ex.Message; }
        catch (KeyNotFoundException) { return NotFound(); }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Detalle), new { id });
    }

    [HttpPost("credito/abono"), ValidateAntiForgeryToken, RequestSizeLimit(11 * 1024 * 1024)]
    public async Task<IActionResult> RegistrarAbonoCredito(AbonoCreditoForm form, CancellationToken ct)
    {
        try
        {
            var comprobanteUrl = "";
            if (form.Comprobante is { Length: > 0 })
            {
                if (form.Comprobante.Length > 10 * 1024 * 1024)
                    throw new InvalidOperationException("El comprobante supera 10 MB.");
                await using var ms = new MemoryStream();
                await form.Comprobante.CopyToAsync(ms, ct);
                comprobanteUrl = await liquidaciones.GuardarComprobanteAsync(form.Comprobante.FileName, form.Comprobante.ContentType,
                    ms.ToArray(), ct, sucursalId: form.SucursalId);
            }

            await bodega.RegistrarAbonoCreditoAsync(new RegistrarAbonoCreditoDatos(
                form.OperacionId, form.SucursalId, form.Fecha, form.Monto, form.MetodoPago,
                form.Referencia ?? "", form.Observacion ?? "", comprobanteUrl, form.CargoIdEspecifico), Actor(), ct);
            TempData["Success"] = "Abono de crédito interno registrado y aplicado a los cargos pendientes.";
        }
        catch (UnauthorizedAccessException ex) { TempData["Error"] = ex.Message; }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index), new { tab = "credito", sucursalId = form.SucursalId });
    }

    [HttpPost("credito/abonos/{abonoId}/anular"), ValidateAntiForgeryToken, Authorize(Roles = "superadmin")]
    public async Task<IActionResult> AnularAbonoCredito(string abonoId, string motivo, string? sucursalId, CancellationToken ct)
    {
        try
        {
            await bodega.AnularAbonoCreditoAsync(abonoId, motivo, Actor(), ct);
            TempData["Success"] = "Abono anulado. Los cargos recuperaron su saldo pendiente.";
        }
        catch (UnauthorizedAccessException ex) { TempData["Error"] = ex.Message; }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index), new { tab = "credito", sucursalId });
    }

    [HttpPost("credito/saldo-inicial"), ValidateAntiForgeryToken, Authorize(Roles = "superadmin")]
    public async Task<IActionResult> RegistrarSaldoInicial(Guid operacionId, string sucursalId, string tipo, decimal monto,
        DateOnly fechaCorte, string? observaciones, CancellationToken ct)
    {
        try
        {
            await bodega.RegistrarSaldoInicialAsync(new RegistrarSaldoInicialDatos(operacionId, sucursalId, tipo, monto, fechaCorte, observaciones ?? ""), Actor(), ct);
            TempData["Success"] = "Saldo inicial registrado en la cuenta de la sucursal.";
        }
        catch (UnauthorizedAccessException ex) { TempData["Error"] = ex.Message; }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index), new { tab = "credito", sucursalId });
    }

    [HttpPost("credito/saldo-inicial/{id}/corregir"), ValidateAntiForgeryToken, Authorize(Roles = "superadmin")]
    public async Task<IActionResult> CorregirSaldoInicial(string id, decimal monto, DateOnly fechaCorte, string? observaciones,
        string motivo, string? sucursalId, CancellationToken ct)
    {
        try
        {
            await bodega.CorregirSaldoInicialAsync(new CorregirSaldoInicialDatos(id, monto, fechaCorte, observaciones ?? "", motivo), Actor(), ct);
            TempData["Success"] = "Saldo inicial corregido.";
        }
        catch (UnauthorizedAccessException ex) { TempData["Error"] = ex.Message; }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index), new { tab = "credito", sucursalId });
    }

    [HttpPost("credito/saldo-inicial/{id}/anular"), ValidateAntiForgeryToken, Authorize(Roles = "superadmin")]
    public async Task<IActionResult> AnularSaldoInicial(string id, string motivo, string? sucursalId, CancellationToken ct)
    {
        try
        {
            await bodega.AnularSaldoInicialAsync(id, motivo, Actor(), ct);
            TempData["Success"] = "Saldo inicial anulado. El registro se conserva en el historial.";
        }
        catch (UnauthorizedAccessException ex) { TempData["Error"] = ex.Message; }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index), new { tab = "credito", sucursalId });
    }

    [HttpPost("credito/ajuste"), ValidateAntiForgeryToken]
    public async Task<IActionResult> RegistrarAjusteCredito(AjusteCreditoForm form, string? sucursalId, CancellationToken ct)
    {
        try
        {
            await bodega.RegistrarAjusteCreditoAsync(new RegistrarAjusteCreditoDatos(
                form.OperacionId, form.CargoId, form.Tipo, form.Monto, form.Motivo), Actor(), ct);
            TempData["Success"] = "Ajuste de crédito interno aplicado correctamente.";
        }
        catch (UnauthorizedAccessException ex) { TempData["Error"] = ex.Message; }
        catch (KeyNotFoundException) { return NotFound(); }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index), new { tab = "credito", sucursalId });
    }

    [HttpPost("credito/vencimiento"), ValidateAntiForgeryToken]
    public async Task<IActionResult> ConfigurarVencimiento(VencimientoSucursalForm form, CancellationToken ct)
    {
        try
        {
            await bodega.ConfigurarVencimientoSucursalAsync(form.SucursalId, form.DiasVencimiento, Actor(), ct);
            TempData["Success"] = "Configuración de vencimiento interno actualizada.";
        }
        catch (UnauthorizedAccessException ex) { TempData["Error"] = ex.Message; }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index), new { tab = "credito", sucursalId = form.SucursalId });
    }

    [Authorize(Roles = "superadmin")]
    [HttpPost("cuentas-pagar/{id}/vencimiento"), ValidateAntiForgeryToken]
    public async Task<IActionResult> CambiarVencimientoCuentaPagar(string id, DateOnly vencimiento, bool pagadas = false, CancellationToken ct = default)
    {
        var actor = Actor();
        try
        {
            var updated = await cuentasPorPagar.CambiarVencimientoAsync(id, UbicacionInventario.BodegaCentralId, vencimiento,
                actor.Uid, actor.Nombre, actor.Rol, actor.Ip, ct);
            if (!updated) return NotFound();
            TempData["Success"] = "Fecha de vencimiento de factura actualizada.";
        }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index), new { tab = "cuentas-pagar", pagadas });
    }

    [HttpGet("bodega-productos/{id}")]
    public async Task<IActionResult> ObtenerProductoBodega(string id, CancellationToken ct)
    {
        var item = await bodega.ObtenerProductoBodegaAsync(id, ct);
        return item is null ? NotFound(new { ok = false, error = "Producto no encontrado." }) : Json(new { ok = true, producto = item });
    }

    [HttpGet("bodega-productos/maestro-disponibles")]
    public async Task<IActionResult> ProductosMaestroDisponibles(string? buscar = null, CancellationToken ct = default) =>
        Json(new { ok = true, productos = await bodega.ListarProductosMaestroParaHabilitarAsync(buscar, ct) });

    [HttpPost("bodega-productos/guardar"), ValidateAntiForgeryToken]
    public async Task<IActionResult> GuardarProductoBodega([FromBody] GuardarProductoBodegaForm form, CancellationToken ct)
    {
        try
        {
            var id = await bodega.GuardarProductoBodegaAsync(new GuardarProductoBodegaDatos(
                form.ProductoId,
                form.Nombre,
                form.Tipo,
                form.CategoriaBodega,
                form.UnidadBase,
                form.Codigo,
                form.CodigoBarras,
                form.CostoUnitarioBodega,
                form.StockMinimoBodega,
                form.ProveedorId,
                form.Observaciones,
                form.Activo,
                (form.Presentaciones ?? []).Select(p => new GuardarPresentacionEmpaqueDatos(
                    p.Id, p.Nombre, p.UnidadEmpaque, p.FactorConversion, p.CodigoBarras, p.CostoReferencia,
                    p.EsCompra, p.EsDespacho, p.EsPredeterminadaCompra, p.EsPredeterminadaDespacho, p.Activa, p.ContenidoVariable)).ToArray(),
                form.Abastecimiento, form.Fraccionable, form.FactorMaestro),
                Actor(), ct);
            var saved = await bodega.ObtenerProductoBodegaAsync(id, ct);
            return Json(new { ok = true, id, producto = saved, message = string.IsNullOrWhiteSpace(form.ProductoId)
                ? "Producto creado en Bodega Central sin alterar los menús del restaurante."
                : "Configuración operativa de Bodega Central actualizada." });
        }
        catch (UnauthorizedAccessException ex) { return StatusCode(403, new { ok = false, error = ex.Message }); }
        catch (KeyNotFoundException ex) { return NotFound(new { ok = false, error = ex.Message }); }
        catch (InvalidOperationException ex) { return BadRequest(new { ok = false, error = ex.Message }); }
    }

    [HttpPost("bodega-productos/{id}/habilitacion"), ValidateAntiForgeryToken]
    public async Task<IActionResult> CambiarHabilitacionProductoBodega(string id, bool habilitado, CancellationToken ct)
    {
        var json = Request.GetTypedHeaders().Accept?.Any(v => string.Equals(v.MediaType.Value, "application/json", StringComparison.OrdinalIgnoreCase)) == true;
        try
        {
            await bodega.CambiarHabilitacionProductoBodegaAsync(id, habilitado, Actor(), ct);
            var msg = habilitado
                ? "Producto habilitado en el catálogo operativo de Bodega Central sin duplicar registros."
                : "Producto retirado del catálogo operativo de Bodega Central (permanece intacto en restaurantes).";
            if (json) return Json(new { ok = true, message = msg });
            TempData["Success"] = msg;
        }
        catch (UnauthorizedAccessException ex)
        {
            if (json) return StatusCode(403, new { ok = false, error = ex.Message });
            return Forbid();
        }
        catch (KeyNotFoundException ex)
        {
            if (json) return NotFound(new { ok = false, error = ex.Message });
            return NotFound();
        }
        catch (InvalidOperationException ex)
        {
            if (json) return BadRequest(new { ok = false, error = ex.Message });
            TempData["Error"] = ex.Message;
        }
        return RedirectToAction(nameof(Index), new { tab = "productos" });
    }

    [HttpPost("bodega-unidades/guardar"), ValidateAntiForgeryToken]
    public async Task<IActionResult> GuardarUnidadBodega(GuardarUnidadBodegaForm form, CancellationToken ct)
    {
        try
        {
            await bodega.GuardarUnidadBodegaAsync(new GuardarUnidadBodegaDatos(
                form.Id, form.Nombre, form.Abreviatura, form.PermiteDecimales, form.Activa, form.Orden), Actor(), ct);
            TempData["Success"] = "Unidad de medida guardada en Bodega Central.";
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (KeyNotFoundException) { return NotFound(); }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index), new { tab = "productos", subtab = "unidades" });
    }

    [HttpPost("bodega-categorias/guardar"), ValidateAntiForgeryToken]
    public async Task<IActionResult> GuardarCategoriaBodega(GuardarCategoriaBodegaForm form, CancellationToken ct)
    {
        try
        {
            await bodega.GuardarCategoriaBodegaAsync(new GuardarCategoriaBodegaDatos(
                form.Id, form.Nombre, form.Activa, form.Orden), Actor(), ct);
            TempData["Success"] = "Categoría de Bodega Central guardada.";
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (KeyNotFoundException) { return NotFound(); }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index), new { tab = "productos", subtab = "categorias" });
    }

    [HttpPost("salida-justificada"), ValidateAntiForgeryToken]
    public async Task<IActionResult> SalidaJustificada(SalidaJustificadaBodegaForm form, CancellationToken ct)
    {
        try
        {
            await bodega.RegistrarSalidaJustificadaAsync(new RegistrarSalidaJustificadaDatos(
                form.OperacionId, form.ProductoId, form.SubtipoSalida, form.Cantidad, form.Motivo, form.PresentacionId, form.LoteId), Actor(), ct);
            TempData["Success"] = "Salida justificada registrada en Bodega Central (existencia, lotes y kardex actualizados).";
        }
        catch (UnauthorizedAccessException ex) { TempData["Error"] = ex.Message; }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index), new { tab = "inventario", subtab = "existencias" });
    }

    [HttpGet("presentaciones")]
    public async Task<IActionResult> PresentacionesEmpaque(string? productoId = null, CancellationToken ct = default) =>
        Json(await bodega.ListarPresentacionesEmpaqueAsync(productoId, true, ct));

    [HttpGet("{id}")]
    public async Task<IActionResult> Detalle(string id, CancellationToken ct)
    {
        try
        {
            var result = await bodega.ObtenerTrasladoCompletoAsync(id, Actor(), ct);
            if (result is null) return NotFound();
            ViewData["DevolucionesTraslado"] = await bodega.DevolucionesTrasladoAsync(id, Actor(), ct);
            return View(result);
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
    }
}
