using ControlOperativo.Application.Abstractions;
using ControlOperativo.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles = "superadmin")]
[Route("bitacora")]
public sealed class BitacoraController(ConsultarBitacora consultar) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(BitacoraViewModel model, CancellationToken cancellationToken)
    {
        if (model.Desde.HasValue && model.Hasta.HasValue && model.Desde > model.Hasta)
            ModelState.AddModelError(nameof(model.Hasta), "La fecha final debe ser igual o posterior a la inicial.");
        if (model.Resultado is not null && model.Resultado is not ("Exitoso" or "Fallido" or "Rechazado" or "Error"))
            ModelState.AddModelError(nameof(model.Resultado), "El resultado seleccionado no es válido.");
        model.PorPagina = Math.Clamp(model.PorPagina, 10, 200);
        model.Pagina = Math.Max(1, model.Pagina);
        model.Opciones = await consultar.ObtenerOpcionesAsync(cancellationToken);
        if (ModelState.IsValid)
            model.Datos = await consultar.ListarAsync(new BitacoraFiltro(model.Desde, model.Hasta, model.SucursalId,
                model.UsuarioUid, model.Modulo, model.Accion, model.Resultado, model.Texto, model.Pagina, model.PorPagina), cancellationToken);
        return View(model);
    }
}
