namespace ControlOperativo.Domain.Entities;

public sealed class Deposito
{
    public string Id { get; set; } = "";
    public string SucursalId { get; set; } = "";
    public string? AperturaId { get; set; }
    public DateTime FechaAt { get; set; }
    public decimal Monto { get; set; }
    public string UsuarioUid { get; set; } = "";
    public string Username { get; set; } = "";
    public string Referencia { get; set; } = "";
    public string Observacion { get; set; } = "";
    public string Estado { get; set; } = "Registrado";
    public string? AnuladoPor { get; set; }
    public DateTime? AnuladoAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public string? LiquidacionId { get; set; }
    public string? CuentaBancariaId { get; set; }
}
