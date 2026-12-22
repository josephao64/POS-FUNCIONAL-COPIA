using System.ComponentModel.DataAnnotations;
using ControlOperativo.Application.Abstractions;

namespace ControlOperativo.Web.Models;

public sealed class UsuarioFormViewModel
{
    public string? Uid { get; set; }
    [Required, StringLength(80)] public string Usuario { get; set; } = "";
    [Required] public string Rol { get; set; } = "viewer";
    public string? SucursalId { get; set; }
    public string? AreaPreparacionId { get; set; }
    public bool Deshabilitado { get; set; }
    public bool DebeCambiarContrasena { get; set; } = true;
    [DataType(DataType.Password), StringLength(256, MinimumLength = 10)] public string? Password { get; set; }
    [DataType(DataType.Password), StringLength(6)] public string? Pin { get; set; }
    public bool TienePin { get; set; }
    public IReadOnlyList<SucursalOpcion> Sucursales { get; set; } = [];
    public IReadOnlyList<AreaPreparacionResumen> AreasPreparacion { get; set; } = [];
}

public sealed class UsuariosIndexViewModel
{
    public string Query { get; set; } = "";
    public string Estado { get; set; } = "active";
    public string Rol { get; set; } = "";
    public string CodigoPos { get; set; } = "";
    public bool EsSuperadmin { get; set; }
    public string ActorUid { get; set; } = "";
    public string? SucursalActor { get; set; }
    public IReadOnlyDictionary<string, string> Sucursales { get; set; } = new Dictionary<string, string>();
    public IReadOnlyList<UsuarioResumen> Usuarios { get; set; } = [];
    public IReadOnlyDictionary<string, UsuarioDescuentoEstado> DescuentosPorUsuario { get; set; } = new Dictionary<string, UsuarioDescuentoEstado>();
    public IReadOnlyDictionary<string, DateTime?> PinesPorUsuario { get; set; } = new Dictionary<string, DateTime?>();
}

public sealed record UsuarioDetalleViewModel(UsuarioResumen Usuario, string Sucursal, IReadOnlyList<UsuarioAuditoriaItem> Auditoria);

public sealed class RestablecerContrasenaViewModel
{
    public string Uid { get; set; } = "";
    public string Usuario { get; set; } = "";
    [Required, DataType(DataType.Password), StringLength(256, MinimumLength = 10)] public string Password { get; set; } = "";
    [Required, DataType(DataType.Password), Compare(nameof(Password), ErrorMessage = "Las contraseñas no coinciden.")] public string Confirmacion { get; set; } = "";
    public bool DebeCambiarContrasena { get; set; } = true;
}
