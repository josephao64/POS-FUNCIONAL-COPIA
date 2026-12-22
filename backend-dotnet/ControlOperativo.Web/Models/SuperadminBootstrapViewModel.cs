using System.ComponentModel.DataAnnotations;

namespace ControlOperativo.Web.Models;

public sealed class SuperadminBootstrapViewModel
{
    [Required, DataType(DataType.Password), StringLength(256)]
    public string Token { get; set; } = string.Empty;

    [Required, DataType(DataType.Password), MinLength(10), StringLength(256)]
    public string Contrasena { get; set; } = string.Empty;

    [Required, DataType(DataType.Password), Compare(nameof(Contrasena))]
    public string ConfirmarContrasena { get; set; } = string.Empty;
}
