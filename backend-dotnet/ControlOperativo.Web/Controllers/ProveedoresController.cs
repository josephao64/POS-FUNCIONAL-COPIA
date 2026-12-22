using System.Security.Claims;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles = "superadmin,admin")]
[Route("proveedores")]
public sealed class ProveedoresController(GestionarProveedores gestionarProveedores, ListarUsuarios listarUsuarios, GestionarBancos bancos) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(string? sucursalId, string? q, string? situacion, bool inactivos = false, CancellationToken cancellationToken = default)
    {
        var superadmin = User.IsInRole("superadmin");
        var branch = superadmin ? (string.IsNullOrWhiteSpace(sucursalId) ? "all" : sucursalId) : User.FindFirst("sucursal_id")?.Value;
        if (string.IsNullOrWhiteSpace(branch)) return Forbid();
        var options = await listarUsuarios.SucursalesAsync(cancellationToken);
        if (superadmin && branch != "all" && options.All(x => x.Id != branch)) return NotFound();
        var all = await gestionarProveedores.ListarAsync(branch, cancellationToken);
        var visible = all.Where(p => (inactivos || p.Activo)
            && (string.IsNullOrWhiteSpace(situacion) || (situacion == "saldo" ? p.Saldo > 0 : situacion == "vencido" && p.Vencido > 0))
            && (string.IsNullOrWhiteSpace(q) || string.Join(" ", p.Nombre,p.NombreComercial,p.Nit,p.Contacto).Contains(q.Trim(),StringComparison.CurrentCultureIgnoreCase))).ToArray();
        var summary = all.Where(p => inactivos || p.Activo).ToArray();
        return View(new ProveedoresIndexViewModel
        {
            Proveedores = all,
            Sucursales = options,
            SucursalId = branch,
            EsSuperadmin = superadmin, Consulta = q ?? "", Situacion = situacion is "saldo" or "vencido" ? situacion : "",
            IncluirInactivos = inactivos, Visibles = visible, TotalActivos = summary.Length,
            ConSaldo = summary.Count(x => x.Saldo > 0), SaldoTotal = summary.Sum(x => x.Saldo), SaldoVencido = summary.Sum(x => x.Vencido)
        });
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> Detalle(string id, string? sucursalId, CancellationToken ct)
    {
        var super = User.IsInRole("superadmin");
        var branch = super ? (string.IsNullOrWhiteSpace(sucursalId) ? "all" : sucursalId) : User.FindFirst("sucursal_id")?.Value;
        if (string.IsNullOrWhiteSpace(branch)) return Forbid();
        var options = await listarUsuarios.SucursalesAsync(ct);
        if (super && branch != "all" && options.All(x => x.Id != branch)) return NotFound();
        var detail = await gestionarProveedores.DetalleAsync(id, branch, ct);
        if (detail is null) return NotFound();
        var accounts = await bancos.CuentasAsync(branch, true, super ? null : branch, ct);
        return View(new ProveedorDetalleViewModel { Data = detail, SucursalId = branch, EsSuperadmin = super, Sucursales = options,
            CuentasBancarias = accounts });
    }

    [HttpGet("nuevo")]
    public IActionResult Nuevo() => View("Formulario", new ProveedorFormViewModel());

    [HttpGet("nuevo/modal")]
    public IActionResult NuevoModal() => PartialView("_FormularioModalContent", new ProveedorFormViewModel());

    [HttpPost("nuevo")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Nuevo(ProveedorFormViewModel model,
        [FromForm(Name = "vendor_entry_a7")] string? nombre,
        [FromForm(Name = "vendor_entry_b4")] string? nombreComercial,
        [FromForm(Name = "vendor_entry_c9")] string? nit,
        [FromForm(Name = "vendor_entry_d2")] string? telefono,
        [FromForm(Name = "vendor_entry_e8")] string? contacto,
        [FromForm(Name = "vendor_entry_f5")] string? direccion,
        CancellationToken cancellationToken)
    {
        ApplyProfileFields(model, nombre, nombreComercial, nit, telefono, contacto, direccion);
        Normalize(model);
        ModelState.Clear();
        TryValidateModel(model);
        if (!ModelState.IsValid)
        {
            if (IsAjaxRequest())
            {
                Response.StatusCode = StatusCodes.Status422UnprocessableEntity;
                return PartialView("_FormularioModalContent", model);
            }
            return View("Formulario", model);
        }
        try
        {
            var id = await gestionarProveedores.CrearAsync(ToDatos(model), ActorUid(), User.Identity?.Name ?? "", Role(), Branch(), HttpContext.Connection.RemoteIpAddress?.ToString(), cancellationToken);
            if (IsAjaxRequest()) return Ok(new { id, nombre = model.Nombre });
            TempData["Success"] = $"Proveedor {model.Nombre} creado.";
            return RedirectToAction(nameof(Index));
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            ModelState.AddModelError(nameof(model.Nombre), "Ya existe un proveedor con ese nombre.");
            if (IsAjaxRequest())
            {
                Response.StatusCode = StatusCodes.Status422UnprocessableEntity;
                return PartialView("_FormularioModalContent", model);
            }
            return View("Formulario", model);
        }
    }

    [HttpGet("nuevo-rapido")]
    public IActionResult Rapido(string? sucursalId) => View("Rapido", new ProveedorRapidoViewModel { SucursalId = sucursalId });

    [HttpGet("nuevo-rapido/modal")]
    public IActionResult RapidoModal(string? sucursalId) => PartialView("_RapidoForm", new ProveedorRapidoViewModel { SucursalId = sucursalId });

    [HttpPost("nuevo-rapido")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Rapido(ProveedorRapidoViewModel model, CancellationToken cancellationToken)
    {
        model.Nombre = model.Nombre?.Trim() ?? "";
        var branch = User.IsInRole("superadmin") ? model.SucursalId : Branch();
        if (User.IsInRole("superadmin") && !string.IsNullOrWhiteSpace(branch))
        {
            var branches = await listarUsuarios.SucursalesAsync(cancellationToken);
            if (branches.All(x => x.Id != branch)) ModelState.AddModelError(nameof(model.SucursalId), "Selecciona una sucursal válida.");
        }
        if (!ModelState.IsValid) return IsAjaxRequest() ? ValidationProblem(ModelState) : View("Rapido", model);
        try
        {
            var id = await gestionarProveedores.CrearAsync(new ProveedorDatos(model.Nombre, "", "", "", "", "",
                    "Pendiente de completar datos", 0, true), ActorUid(), User.Identity?.Name ?? "", Role(), Branch(),
                HttpContext.Connection.RemoteIpAddress?.ToString(), cancellationToken);
            if (IsAjaxRequest()) return Ok(new { id, nombre = model.Nombre, diasCredito = 0, estado = "Datos pendientes" });
            TempData["Success"] = $"Proveedor {model.Nombre} creado. Completa sus datos cuando los tengas.";
            return RedirectToAction("Nueva", "Compras", new { sucursalId = branch, proveedorId = id });
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            ModelState.AddModelError(nameof(model.Nombre), "Ya existe un proveedor con ese nombre.");
            if (IsAjaxRequest())
            {
                Response.StatusCode = StatusCodes.Status409Conflict;
                return ValidationProblem(ModelState);
            }
            return View("Rapido", model);
        }
    }

    [HttpGet("{id}/editar")]
    public async Task<IActionResult> Editar(string id, CancellationToken cancellationToken)
    {
        var item = await gestionarProveedores.ObtenerAsync(id, "all", cancellationToken);
        if (item is null) return NotFound();
        return View("Formulario", new ProveedorFormViewModel
        {
            Id = item.Id, Nombre = item.Nombre, NombreComercial = item.NombreComercial, Nit = item.Nit,
            Telefono = item.Telefono, Contacto = item.Contacto, Direccion = item.Direccion,
            Observaciones = item.Observaciones, DiasCredito = item.DiasCredito, Activo = item.Activo
        });
    }

    [HttpPost("{id}/editar")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Editar(string id, ProveedorFormViewModel model,
        [FromForm(Name = "vendor_entry_a7")] string? nombre,
        [FromForm(Name = "vendor_entry_b4")] string? nombreComercial,
        [FromForm(Name = "vendor_entry_c9")] string? nit,
        [FromForm(Name = "vendor_entry_d2")] string? telefono,
        [FromForm(Name = "vendor_entry_e8")] string? contacto,
        [FromForm(Name = "vendor_entry_f5")] string? direccion,
        CancellationToken cancellationToken)
    {
        ApplyProfileFields(model, nombre, nombreComercial, nit, telefono, contacto, direccion);
        Normalize(model);
        model.Id = id;
        ModelState.Clear();
        TryValidateModel(model);
        if (!ModelState.IsValid) return View("Formulario", model);
        try
        {
            var updated = await gestionarProveedores.ActualizarAsync(id, ToDatos(model), ActorUid(), User.Identity?.Name ?? "", Role(), Branch(), HttpContext.Connection.RemoteIpAddress?.ToString(), cancellationToken);
            if (!updated) return NotFound();
            TempData["Success"] = $"Proveedor {model.Nombre} actualizado.";
            return RedirectToAction(nameof(Index));
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            ModelState.AddModelError(nameof(model.Nombre), "Ya existe un proveedor con ese nombre.");
            return View("Formulario", model);
        }
    }

    private static void Normalize(ProveedorFormViewModel model)
    {
        model.Nombre = model.Nombre?.Trim() ?? "";
        model.NombreComercial = model.NombreComercial?.Trim() ?? "";
        model.Nit = model.Nit?.Trim() ?? "";
        model.Telefono = model.Telefono?.Trim() ?? "";
        model.Contacto = model.Contacto?.Trim() ?? "";
        model.Direccion = model.Direccion?.Trim() ?? "";
        model.Observaciones = model.Observaciones?.Trim() ?? "";
    }
    private static void ApplyProfileFields(ProveedorFormViewModel model, string? nombre, string? nombreComercial,
        string? nit, string? telefono, string? contacto, string? direccion)
    {
        // Keep compatibility with existing clients that still post the original model field names.
        model.Nombre = nombre ?? model.Nombre;
        model.NombreComercial = nombreComercial ?? model.NombreComercial;
        model.Nit = nit ?? model.Nit;
        model.Telefono = telefono ?? model.Telefono;
        model.Contacto = contacto ?? model.Contacto;
        model.Direccion = direccion ?? model.Direccion;
    }
    private static ProveedorDatos ToDatos(ProveedorFormViewModel model) => new(model.Nombre, model.NombreComercial ?? "", model.Nit ?? "", model.Telefono ?? "", model.Contacto ?? "", model.Direccion ?? "", model.Observaciones ?? "", model.DiasCredito, model.Activo);
    private string ActorUid() => User.FindFirstValue(ClaimTypes.NameIdentifier)!;
    private string Role() => User.FindFirstValue(ClaimTypes.Role) ?? "";
    private string? Branch() => User.FindFirst("sucursal_id")?.Value;
    private bool IsAjaxRequest() => string.Equals(Request.Headers["X-Requested-With"], "XMLHttpRequest", StringComparison.OrdinalIgnoreCase);
}
