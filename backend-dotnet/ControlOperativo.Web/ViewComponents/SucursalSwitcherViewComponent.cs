using ControlOperativo.Application.Abstractions;
using ControlOperativo.Web.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using System.Security.Claims;

namespace ControlOperativo.Web.ViewComponents;

public sealed class SucursalSwitcherViewComponent(GestionarProductos productos):ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync()
    {
        var request=HttpContext.Request;
        var allBranches=await productos.SucursalesAsync(HttpContext.RequestAborted);
        var principal = (ClaimsPrincipal)HttpContext.User;
        var isSuperadmin = principal.IsInRole("superadmin");
        var allowed = principal.FindAll(SucursalTrabajo.SucursalAccesoClaim).Select(x => x.Value).ToHashSet(StringComparer.Ordinal);
        var branches = isSuperadmin ? allBranches : allBranches.Where(x => allowed.Contains(x.Id)).ToArray();
        var selected = request.Cookies[SucursalTrabajo.Cookie]
            ?? principal.FindFirst("sucursal_id")?.Value ?? (isSuperadmin ? "all" : "");
        if(selected!="all"&&branches.All(x=>x.Id!=selected))selected=principal.FindFirst("sucursal_id")?.Value??"";
        var query=request.Query.ToDictionary(x=>x.Key,x=>(string?)x.Value.ToString(),StringComparer.OrdinalIgnoreCase);
        string UrlFor(string branch)
        {
            query.Remove("sucursalId");
            query[SucursalTrabajo.Selector] = branch;
            return QueryHelpers.AddQueryString($"{request.PathBase}{request.Path}",query);
        }
        var items=branches.Select(x=>new SucursalSwitcherItem(x.Id,x.Nombre,UrlFor(x.Id),selected==x.Id)).ToArray();
        var currentName = selected == "all" && isSuperadmin ? "Todas las sucursales" : branches.FirstOrDefault(x => x.Id == selected)?.Nombre ?? "Selecciona sucursal";
        var allUrl = isSuperadmin ? UrlFor("all") : items.FirstOrDefault()?.Url ?? request.Path.ToString();
        var manageUrl = isSuperadmin ? "/sucursales" : "";
        var model=new SucursalSwitcherViewModel(currentName,items,allUrl,manageUrl,isSuperadmin);
        return View("Default",model);
    }
}
