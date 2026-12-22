using ControlOperativo.Web.Models;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace ControlOperativo.Web.Services;

/// <summary>
/// Oculta enlaces y formularios cuya operación no está habilitada para la cuenta actual.
/// La autorización del servidor sigue siendo aplicada por PermisoUsuarioActionFilter.
/// </summary>
[HtmlTargetElement(Attributes = "asp-action")]
[HtmlTargetElement(Attributes = "asp-permiso")]
public sealed class PermisoVisibilidadTagHelper(PermisosSistema catalogo) : TagHelper
{
    [HtmlAttributeName("asp-permiso")]
    public string? Permiso { get; set; }

    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; } = default!;

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        output.Attributes.RemoveAll("asp-permiso");
        string? permission = Permiso;
        if (string.IsNullOrWhiteSpace(permission))
        {
            var action = context.AllAttributes["asp-action"].Value?.ToString();
            var controller = context.AllAttributes.TryGetAttribute("asp-controller", out var controllerAttribute)
                ? controllerAttribute.Value?.ToString()
                : ViewContext.RouteData.Values["controller"]?.ToString();
            var method = context.AllAttributes.TryGetAttribute("method", out var methodAttribute)
                ? methodAttribute.Value?.ToString()
                : "GET";
            if (string.IsNullOrWhiteSpace(action) || string.IsNullOrWhiteSpace(controller)) return;
            permission = catalogo.Clave(controller, action, method?.ToUpperInvariant() ?? "GET");
        }

        if (permission is null) return;
        var parts = permission.Split(':', 2, StringSplitOptions.TrimEntries);
        if (parts.Length == 2 && !ViewContext.HttpContext.User.PuedeAcceder(parts[0], parts[1]))
            output.SuppressOutput();
    }
}
