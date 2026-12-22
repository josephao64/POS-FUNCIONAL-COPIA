namespace ControlOperativo.Domain.Entities;

/// <summary>Preferencias de presentación personales para un dashboard.</summary>
public sealed class DashboardPreferencia
{
    public string UsuarioUid { get; set; } = "";
    public string Dashboard { get; set; } = "";
    public string ConfiguracionJson { get; set; } = "{}";
    public DateTime UpdatedAt { get; set; }
}
