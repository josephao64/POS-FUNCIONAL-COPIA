using ControlOperativo.Web.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

public static class InventarioFormChecks
{
    public static void Run()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddControllersWithViews();
        using var provider = services.BuildServiceProvider();
        var context = new ActionContext(new DefaultHttpContext { RequestServices = provider }, new RouteData(), new ActionDescriptor());

        provider.GetRequiredService<IObjectModelValidator>().Validate(context, null, "",
            new InventarioViewModel { SucursalId = "que-taco-1" });
        if (!context.ModelState.IsValid)
            throw new Exception("La consulta del historial por producto no es válida: " + string.Join(", ", context.ModelState.Where(x => x.Value!.Errors.Count > 0).Select(x => x.Key)));
        Console.WriteLine("OK: La consulta del historial por producto no exige datos de registro");
    }
}
