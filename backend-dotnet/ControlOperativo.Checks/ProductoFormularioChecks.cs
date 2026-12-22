using System.Globalization;
using System.Reflection;
using ControlOperativo.Web.Controllers;
using ControlOperativo.Web.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;

internal static class ProductoFormularioChecks
{
    public static async Task RunAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddControllersWithViews();
        await using var app = builder.Build();
        using var scope = app.Services.CreateScope();
        foreach (var tipo in new[] { "NoTransformado", "Insumo", "Transformado" })
        foreach (var emptyRow in new[] { false, true })
        foreach (var active in tipo == "Transformado" ? new[] { false, true } : new[] { false })
        {
            var values = new Dictionary<string, StringValues>
            {
                ["Nombre"] = "Producto de prueba", ["Tipo"] = tipo, ["Unidad"] = "cucharada",
                ["PrecioVenta"] = "10", ["Rendimiento"] = "1", ["RecetaActiva"] = active.ToString()
            };
            if (emptyRow)
            {
                values["Ingredientes[0].ProductoId"] = "";
                values["Ingredientes[0].Cantidad"] = "1";
            }
            var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
            var action = new ActionContext(http, new RouteData(), new ControllerActionDescriptor());
            var metadata = scope.ServiceProvider.GetRequiredService<IModelMetadataProvider>().GetMetadataForType(typeof(ProductoFormViewModel));
            var binder = scope.ServiceProvider.GetRequiredService<IModelBinderFactory>().CreateBinder(new ModelBinderFactoryContext { Metadata = metadata });
            var binding = DefaultModelBindingContext.CreateBindingContext(action,
                new FormValueProvider(BindingSource.Form, new FormCollection(values), CultureInfo.InvariantCulture), metadata, null, "");
            await binder.BindModelAsync(binding);
            var model = (ProductoFormViewModel)binding.Result.Model!;
            scope.ServiceProvider.GetRequiredService<IObjectModelValidator>().Validate(action, null, "", model);
            var controller = new ProductosController(null!, null!, null!, null!) { ControllerContext = new ControllerContext(action) };
            await (Task)typeof(ProductosController).GetMethod("ValidateForm", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(controller, [model, CancellationToken.None])!;
            http.Request.Headers["X-Product-Modal"] = "true";
            var modalResult = typeof(ProductosController).GetMethod("ProductForm", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(controller, [model]);
            if (active && modalResult is not UnprocessableEntityObjectResult { StatusCode: 422 })
                throw new Exception("Los errores del modal deben conservar el formulario y responder con 422.");
            if (!active && modalResult is not PartialViewResult { ViewName: "_Formulario" })
                throw new Exception("El catálogo debe recibir el formulario parcial, sin otro shell de navegación.");
            http.Request.Headers.Remove("X-Product-Modal");
            var standaloneResult = typeof(ProductosController).GetMethod("ProductForm", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(controller, [model]);
            if (standaloneResult is not ViewResult { ViewName: "Formulario" })
                throw new Exception("Los enlaces directos al formulario deben conservar su vista completa.");
            if (active)
            {
                if (action.ModelState.IsValid || !action.ModelState[nameof(model.Ingredientes)]!.Errors.Any(e => e.ErrorMessage == "Agrega ingredientes antes de activar la receta."))
                    throw new Exception("Se permitió activar una receta sin ingredientes.");
                Console.WriteLine("OK: el formulario MVC mantiene obligatorios los ingredientes de una receta activa.");
                continue;
            }
            if (!action.ModelState.IsValid)
                throw new Exception($"Formulario {tipo} (fila vacía: {emptyRow}): " + string.Join("; ", action.ModelState.Where(x => x.Value!.Errors.Count > 0).Select(x => x.Key + ": " + string.Join(", ", x.Value!.Errors.Select(e => e.ErrorMessage)))));
            Console.WriteLine($"OK: formulario MVC {tipo} sin ingrediente obligatorio (fila vacía: {emptyRow}).");
        }
    }
}
