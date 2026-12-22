using System.ComponentModel.DataAnnotations;

namespace ControlOperativo.Web.Models;

public sealed class LoginViewModel
{
    [Required, StringLength(80)] public string Usuario { get; set; } = string.Empty;
    [Required, DataType(DataType.Password), StringLength(256)] public string Contrasena { get; set; } = string.Empty;
    public string? ReturnUrl { get; set; }
    public bool SuperadminBootstrapDisponible { get; set; }
}

public sealed class PinAdministradorViewModel
{
    [Required(ErrorMessage = "Escribe tu contraseña actual."), DataType(DataType.Password)] public string Actual { get; set; } = string.Empty;
    [Required(ErrorMessage = "Escribe el PIN nuevo."), RegularExpression(@"^\d{4,6}$", ErrorMessage = "El PIN debe tener de 4 a 6 dígitos.")] public string Nuevo { get; set; } = string.Empty;
    [Required(ErrorMessage = "Confirma el PIN."), Compare(nameof(Nuevo), ErrorMessage = "Los PIN no coinciden.")] public string Confirmar { get; set; } = string.Empty;
    public bool TienePin { get; set; }
}

public sealed class CambiarContrasenaViewModel
{
    [Required, DataType(DataType.Password)] public string Actual { get; set; } = string.Empty;
    [Required, DataType(DataType.Password), MinLength(10), StringLength(256)] public string Nueva { get; set; } = string.Empty;
    [Required, DataType(DataType.Password), Compare(nameof(Nueva))] public string Confirmar { get; set; } = string.Empty;
}
