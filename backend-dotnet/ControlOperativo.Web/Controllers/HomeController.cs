using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;

namespace ControlOperativo.Web.Controllers;

[Authorize]
public sealed class HomeController : Controller
{
    public IActionResult Index() => User.IsInRole("produccion")
        ? Redirect("/inventario/produccion")
        : User.IsInRole("encargado")
        ? Redirect("/caja/cierres")
        : User.IsInRole("inventario")
        ? Redirect("/inventario/traslados")
        : User.IsInRole("abastecimiento")
        ? Redirect("/inventario/abastecimiento")
        : User.IsInRole("cocina")
        ? Redirect("/cocina")
        : User.IsInRole("superadmin") || User.IsInRole("admin")
        ? Redirect("/finanzas/dashboard") : Redirect("/pos");

    [AllowAnonymous]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public IActionResult Error()
    {
        ViewData["RequestId"] = System.Diagnostics.Activity.Current?.Id ?? HttpContext.TraceIdentifier;
        return View();
    }
}
