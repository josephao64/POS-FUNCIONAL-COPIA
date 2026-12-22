using Microsoft.AspNetCore.Razor.TagHelpers;

namespace ControlOperativo.Web.Services;

[HtmlTargetElement("form")]
[HtmlTargetElement("input", Attributes = "asp-for")]
[HtmlTargetElement("input", Attributes = "type=search")]
[HtmlTargetElement("input", Attributes = "type=tel")]
[HtmlTargetElement("input", Attributes = "type=email")]
[HtmlTargetElement("textarea", Attributes = "asp-for")]
public sealed class BrowserAutocompleteTagHelper : TagHelper
{
    public override int Order => 1000;

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        if (output.Attributes.ContainsName("autocomplete"))
            return;

        if (output.TagName == "input" && output.Attributes.TryGetAttribute("type", out var type) &&
            type.Value?.ToString()?.ToLowerInvariant() is "hidden" or "checkbox" or "radio" or "file" or
                "button" or "submit" or "reset" or "image" or "range" or "color")
            return;

        output.Attributes.SetAttribute("autocomplete", "off");
    }
}
