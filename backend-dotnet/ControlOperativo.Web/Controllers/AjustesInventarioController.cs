using System.Globalization;
using System.Security.Claims;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles = "superadmin,admin")]
[Route("inventario/movimientos")]
[Route("inventario/ajustes")]
public sealed class AjustesInventarioController(GestionarAjustesInventario ajustes) : Controller
{
    private ActorInventario Actor() => new(
        User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "",
        User.Identity?.Name ?? "",
        User.FindFirstValue(ClaimTypes.Role) ?? "",
        User.FindFirstValue("sucursal_id"),
        HttpContext.Connection.RemoteIpAddress?.ToString());

    [HttpGet("")]
    public async Task<IActionResult> Index(
        string? sucursalId,
        DateOnly? desde,
        DateOnly? hasta,
        string? tipo,
        string? q,
        int pagina = 1,
        int tamano = ReglasAjusteInventario.TamanoPaginaPorDefecto,
        string? orden = "fecha",
        string? dir = "desc",
        CancellationToken ct = default)
    {
        var actor = Actor();
        var isSuper = actor.Rol == "superadmin";
        var branches = await ajustes.SucursalesActivasAsync(ct);

        string filtroSucursal;
        string registroSucursal;
        if (isSuper)
        {
            if (!string.IsNullOrWhiteSpace(sucursalId) && sucursalId != "all" && branches.All(b => b.Id != sucursalId))
                return NotFound();
            filtroSucursal = string.IsNullOrWhiteSpace(sucursalId) ? "all" : sucursalId;
            registroSucursal = filtroSucursal == "all"
                ? ""
                : filtroSucursal;
        }
        else
        {
            if (string.IsNullOrWhiteSpace(actor.SucursalId)) return Forbid();
            if (!string.IsNullOrWhiteSpace(sucursalId) && sucursalId != actor.SucursalId) return Forbid();
            filtroSucursal = actor.SucursalId;
            registroSucursal = actor.SucursalId;
        }

        var hoy = FechaOperativa.Hoy;
        var desdeFinal = desde ?? new DateOnly(hoy.Year, hoy.Month, 1);
        var hastaFinal = hasta ?? hoy;
        var tipoFinal = (tipo ?? "").Trim();
        var consultaFinal = (q ?? "").Trim();

        var model = new AjustesInventarioPageViewModel
        {
            EsSuperadmin = isSuper,
            Sucursales = isSuper ? branches : branches.Where(b => b.Id == actor.SucursalId).ToArray(),
            SucursalRegistroId = registroSucursal,
            SucursalFiltroId = filtroSucursal,
            Desde = desdeFinal,
            Hasta = hastaFinal,
            Hoy = hoy,
            TipoMovimientoFiltro = tipoFinal,
            ConsultaHistorial = consultaFinal,
            Pagina = Math.Max(1, pagina),
            TamanoPagina = ReglasAjusteInventario.NormalizarTamanoPagina(tamano),
            OrdenarPor = ReglasAjusteInventario.NormalizarOrden(orden),
            Direccion = ReglasAjusteInventario.NormalizarDireccion(dir),
            Formulario = new RegistrarAjusteForm
            {
                SucursalId = registroSucursal,
                TipoMovimiento = "Entrada",
                OperacionId = Guid.NewGuid().ToString("D")
            }
        };

        await CargarHistorialAsync(model, actor, ct);
        return View(model);
    }

    [HttpGet("historial")]
    public async Task<IActionResult> Historial(
        string? sucursalId,
        DateOnly? desde,
        DateOnly? hasta,
        string? tipo,
        string? q,
        int pagina = 1,
        int tamano = ReglasAjusteInventario.TamanoPaginaPorDefecto,
        string? orden = "fecha",
        string? dir = "desc",
        CancellationToken ct = default)
    {
        var actor = Actor();
        var isSuper = actor.Rol == "superadmin";
        string filtroSucursal;
        if (isSuper)
        {
            var requestedBranch = (sucursalId ?? "").Trim();
            if (!string.IsNullOrEmpty(requestedBranch) && requestedBranch != "all")
            {
                var branches = await ajustes.SucursalesActivasAsync(ct);
                if (branches.All(b => b.Id != requestedBranch))
                    return NotFound(new { ok = false, error = "Sucursal no encontrada." });
            }
            filtroSucursal = string.IsNullOrEmpty(requestedBranch) ? "all" : requestedBranch;
        }
        else
        {
            if (string.IsNullOrWhiteSpace(actor.SucursalId)) return Forbid();
            if (!string.IsNullOrWhiteSpace(sucursalId) && sucursalId.Trim() != actor.SucursalId) return Forbid();
            filtroSucursal = actor.SucursalId;
        }

        var hoy = FechaOperativa.Hoy;
        var filtro = new FiltroHistorialAjustes(
            desde ?? new DateOnly(hoy.Year, hoy.Month, 1),
            hasta ?? hoy,
            filtroSucursal,
            (tipo ?? "").Trim(),
            (q ?? "").Trim(),
            Math.Max(1, pagina),
            ReglasAjusteInventario.NormalizarTamanoPagina(tamano),
            ReglasAjusteInventario.NormalizarOrden(orden),
            ReglasAjusteInventario.NormalizarDireccion(dir));

        try
        {
            var res = await ajustes.ConsultarHistorialAsync(filtro, actor, ct);
            var inv = CultureInfo.InvariantCulture;
            var totalPaginas = Math.Max(1, (int)Math.Ceiling(res.TotalRegistros / (double)res.TamanoPagina));
            var desdeRegistro = res.TotalRegistros == 0 ? 0 : ((res.Pagina - 1) * res.TamanoPagina) + 1;
            var hastaRegistro = res.TotalRegistros == 0 ? 0 : Math.Min(res.TotalRegistros, res.Pagina * res.TamanoPagina);

            return Json(new
            {
                ok = true,
                historial = new
                {
                    filas = res.Filas.Select(row => new
                    {
                        id = row.Id,
                        fechaHoraTexto = row.FechaHora.AddHours(-6).ToString("dd/MM/yyyy HH:mm", inv),
                        sucursalId = row.SucursalId,
                        sucursalNombre = row.SucursalNombre,
                        productoId = row.ProductoId,
                        productoNombre = row.ProductoNombre,
                        codigo = row.Codigo,
                        unidad = row.Unidad,
                        esEntrada = row.Cantidad > 0,
                        cantidadTexto = row.Cantidad.ToString("+0.###;-0.###;0", inv),
                        existenciaAnteriorTexto = row.ExistenciaAnterior?.ToString("0.###", inv) ?? "—",
                        existenciaPosteriorTexto = row.ExistenciaPosterior?.ToString("0.###", inv) ?? "—",
                        origen = ReglasAjusteInventario.FormatearOrigen(row.Referencia),
                        observacion = string.IsNullOrWhiteSpace(row.Observacion) ? "—" : row.Observacion,
                        usuarioResponsable = row.UsuarioResponsable
                    }),
                    totalRegistros = res.TotalRegistros,
                    pagina = res.Pagina,
                    tamanoPagina = res.TamanoPagina,
                    totalPaginas,
                    desdeRegistro,
                    hastaRegistro,
                    totalEntradas = res.TotalEntradas,
                    totalSalidas = res.TotalSalidas,
                    ordenarPor = res.OrdenarPor,
                    direccion = res.Direccion
                }
            });
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (InvalidOperationException ex) { return BadRequest(new { ok = false, error = ex.Message }); }
        catch (Exception)
        {
            return StatusCode(503, new { ok = false, error = "No se pudo consultar el historial de ajustes en este momento. Intenta de nuevo." });
        }
    }

    [HttpGet("productos")]
    public async Task<IActionResult> Productos(string? sucursalId, string? q, CancellationToken ct = default)
    {
        var actor = Actor();
        var targetBranch = actor.Rol == "superadmin" ? (sucursalId ?? "").Trim() : (actor.SucursalId ?? "");
        if (actor.Rol != "superadmin" && !string.IsNullOrWhiteSpace(sucursalId) && sucursalId.Trim() != actor.SucursalId)
            return Forbid();
        if (string.IsNullOrWhiteSpace(targetBranch) || targetBranch == "all")
            return BadRequest(new { ok = false, error = "Selecciona una sucursal válida." });

        try
        {
            var items = await ajustes.BuscarProductosAsync(targetBranch, q ?? "", actor, ct);
            return Json(new
            {
                ok = true,
                items = items.Select(p => new
                {
                    id = p.Id,
                    nombre = p.Nombre,
                    codigo = p.Codigo,
                    codigoBarras = p.CodigoBarras,
                    unidad = p.Unidad,
                    categoria = p.Categoria,
                    tipo = p.Tipo,
                    existencia = p.Existencia,
                    stockMinimo = p.StockMinimo,
                    tieneTomaAbierta = p.TieneTomaAbierta,
                    recetaConsumoVenta = p.RecetaConsumoVenta
                })
            });
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (InvalidOperationException ex) { return BadRequest(new { ok = false, error = ex.Message }); }
    }

    [HttpPost("")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Registrar(
        [Bind(Prefix = "Formulario")] RegistrarAjusteForm form,
        string? filtroSucursalId,
        DateOnly? filtroDesde,
        DateOnly? filtroHasta,
        string? filtroTipo,
        string? filtroQ,
        int? filtroTamano = null,
        string? filtroOrden = null,
        string? filtroDir = null,
        CancellationToken ct = default)
    {
        var actor = Actor();
        var isSuper = actor.Rol == "superadmin";
        if (!isSuper)
        {
            if (string.IsNullOrWhiteSpace(actor.SucursalId)) return Forbid();
            if (!string.IsNullOrWhiteSpace(form.SucursalId) && form.SucursalId != actor.SucursalId) return Forbid();
            form.SucursalId = actor.SucursalId;
        }

        var tamanoFinal = ReglasAjusteInventario.NormalizarTamanoPagina(filtroTamano ?? ReglasAjusteInventario.TamanoPaginaPorDefecto);
        var ordenFinal = ReglasAjusteInventario.NormalizarOrden(filtroOrden);
        var dirFinal = ReglasAjusteInventario.NormalizarDireccion(filtroDir);

        decimal cantidad = 0m;
        var rawQty = (form.CantidadTexto ?? "").Trim().Replace(',', '.');
        if (string.IsNullOrEmpty(rawQty) ||
            !decimal.TryParse(rawQty, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out cantidad))
        {
            ModelState.AddModelError("Formulario.CantidadTexto", "Ingresa una cantidad numérica válida mayor a cero (hasta tres decimales).");
        }

        if (ModelState.IsValid)
        {
            try
            {
                var result = await ajustes.RegistrarAsync(
                    new RegistrarAjusteDatos(
                        form.SucursalId,
                        form.ProductoId,
                        form.TipoMovimiento,
                        cantidad,
                        form.Observacion,
                        form.OperacionId),
                    actor,
                    ct);

                TempData["Success"] = result.Duplicado
                    ? $"Este ajuste sobre {result.ProductoNombre} ya había sido registrado anteriormente (no se duplicó)."
                    : $"Ajuste registrado: {result.TipoMovimiento} de {result.Cantidad:0.###} {result.Unidad} en {result.ProductoNombre}. Existencia: {result.ExistenciaAnterior:0.###} → {result.ExistenciaPosterior:0.###} {result.Unidad}.";

                return RedirectToAction(nameof(Index), new
                {
                    sucursalId = isSuper ? (filtroSucursalId ?? form.SucursalId) : actor.SucursalId,
                    desde = filtroDesde?.ToString("yyyy-MM-dd"),
                    hasta = filtroHasta?.ToString("yyyy-MM-dd"),
                    tipo = filtroTipo,
                    q = filtroQ,
                    tamano = tamanoFinal,
                    orden = ordenFinal,
                    dir = dirFinal
                });
            }
            catch (UnauthorizedAccessException) { return Forbid(); }
            catch (InvalidOperationException ex)
            {
                ModelState.AddModelError(string.Empty, ex.Message);
            }
            catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected)
            {
                ModelState.AddModelError(string.Empty, "Hubo una operación simultánea sobre este producto. Verifica la existencia actual e intenta nuevamente.");
            }
        }

        var branches = await ajustes.SucursalesActivasAsync(ct);
        var hoy = FechaOperativa.Hoy;
        var model = new AjustesInventarioPageViewModel
        {
            EsSuperadmin = isSuper,
            Sucursales = isSuper ? branches : branches.Where(b => b.Id == actor.SucursalId).ToArray(),
            SucursalRegistroId = string.IsNullOrWhiteSpace(form.SucursalId) ? "" : form.SucursalId,
            SucursalFiltroId = isSuper ? (string.IsNullOrWhiteSpace(filtroSucursalId) ? "all" : filtroSucursalId) : (actor.SucursalId ?? ""),
            Desde = filtroDesde ?? new DateOnly(hoy.Year, hoy.Month, 1),
            Hasta = filtroHasta ?? hoy,
            Hoy = hoy,
            TipoMovimientoFiltro = (filtroTipo ?? "").Trim(),
            ConsultaHistorial = (filtroQ ?? "").Trim(),
            Pagina = 1,
            TamanoPagina = tamanoFinal,
            OrdenarPor = ordenFinal,
            Direccion = dirFinal,
            Formulario = form
        };
        if (string.IsNullOrWhiteSpace(model.Formulario.OperacionId))
            model.Formulario.OperacionId = Guid.NewGuid().ToString("D");

        await CargarHistorialAsync(model, actor, ct);
        return View(nameof(Index), model);
    }

    private async Task CargarHistorialAsync(AjustesInventarioPageViewModel model, ActorInventario actor, CancellationToken ct)
    {
        try
        {
            model.Historial = await ajustes.ConsultarHistorialAsync(
                new FiltroHistorialAjustes(
                    model.Desde,
                    model.Hasta,
                    model.SucursalFiltroId,
                    model.TipoMovimientoFiltro,
                    model.ConsultaHistorial,
                    model.Pagina,
                    model.TamanoPagina,
                    model.OrdenarPor,
                    model.Direccion),
                actor,
                ct);
            model.Pagina = model.Historial.Pagina;
            model.TamanoPagina = model.Historial.TamanoPagina;
            model.OrdenarPor = model.Historial.OrdenarPor;
            model.Direccion = model.Historial.Direccion;
        }
        catch (InvalidOperationException ex)
        {
            model.ErrorConsulta = ex.Message;
            model.Historial = null;
        }
        catch (Exception)
        {
            Response.StatusCode = 503;
            model.ErrorConsulta = "No se pudo consultar el historial de ajustes en este momento. Intenta de nuevo.";
            model.Historial = null;
        }
    }
}
