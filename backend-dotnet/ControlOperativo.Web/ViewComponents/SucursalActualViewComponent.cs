using ControlOperativo.Application.Abstractions;
using Microsoft.AspNetCore.Mvc;

namespace ControlOperativo.Web.ViewComponents;

public sealed class SucursalActualViewComponent(GestionarProductos productos) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync()
    {
        var branchId = HttpContext.User.FindFirst("sucursal_id")?.Value;
        var branch = string.IsNullOrWhiteSpace(branchId)
            ? null
            : (await productos.SucursalesAsync(HttpContext.RequestAborted))
                .FirstOrDefault(x => x.Id == branchId);

        return View("Default", branch?.Nombre ?? "Sucursal asignada");
    }
}
