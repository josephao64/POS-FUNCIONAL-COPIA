namespace ControlOperativo.Domain.Entities;

public sealed class Liquidacion
{
    public string Id { get; set; } = "";
    public string CierreId { get; set; } = "";
    public string SucursalId { get; set; } = "";
    public string? TurnoId { get; set; }
    public DateOnly FechaCierre { get; set; }
    public string Tipo { get; set; } = "";
    public decimal Monto { get; set; }
    public DateTime FechaAt { get; set; }
    public string Banco { get; set; } = "";
    public string Referencia { get; set; } = "";
    public string Recibio { get; set; } = "";
    public string Beneficiario { get; set; } = "";
    public string TipoPago { get; set; } = "";
    public string Descripcion { get; set; } = "";
    public string? FormaPago { get; set; }
    public string? ProveedorId { get; set; }
    public string ArchivoUrl { get; set; } = "";
    public string Observacion { get; set; } = "";
    public string DetalleJson { get; set; } = "{}";
    public string Estado { get; set; } = "Registrado";
    public string CreatedByJson { get; set; } = "{}";
    public DateTime CreatedAt { get; set; }
    public string? AnuladoPorJson { get; set; }
    public DateTime? AnuladoAt { get; set; }
    public string? AnuladoMotivo { get; set; }
    public string? CuentaBancariaId { get; set; }
}

public sealed class CierreLiquidacionEstado
{
    public string CierreId { get; set; } = "";
    public string SucursalId { get; set; } = "";
    public DateOnly Fecha { get; set; }
    public string? TurnoId { get; set; }
    public string Username { get; set; } = "";
    public DateTime? CierreAt { get; set; }
    public string? Estado { get; set; }
    public decimal Efectivo { get; set; }
    public decimal Aplicado { get; set; }
    public decimal Pendiente { get; set; }
    public string EstadoLiquidacion { get; set; } = "Pendiente";
}

public sealed class InstruccionLiquidacion
{
    public string Id { get; set; } = "";
    public string CierreId { get; set; } = "";
    public int Orden { get; set; }
    public string Tipo { get; set; } = "";
    public string Destino { get; set; } = "";
    public decimal Monto { get; set; }
    public string Banco { get; set; } = "";
    public string Cuenta { get; set; } = "";
    public string Referencia { get; set; } = "";
    public string CreatedByJson { get; set; } = "{}";
    public DateTime CreatedAt { get; set; }
    public string? UpdatedByJson { get; set; }
    public DateTime UpdatedAt { get; set; }
    public string Estado { get; set; } = "Pendiente";
    public string? LiquidacionId { get; set; }
    public string? ConfirmadoPorJson { get; set; }
    public DateTime? ConfirmadoAt { get; set; }
    public string ArchivoUrl { get; set; } = "";
    public string NoRealizadoMotivo { get; set; } = "";
    public string? NoRealizadoPorJson { get; set; }
    public DateTime? NoRealizadoAt { get; set; }
    public string? CuentaBancariaId { get; set; }
    public string? ProveedorId { get; set; }
    public string? ProveedorCuentaId { get; set; }
    public string? CuentaPorPagarId { get; set; }
    public string Factura { get; set; } = "";
}

public sealed class ArchivoComprobante
{
    public string Id { get; set; } = "";
    public string Nombre { get; set; } = "";
    public string Mime { get; set; } = "application/octet-stream";
    public int SizeBytes { get; set; }
    public byte[] Data { get; set; } = [];
    public DateTime CreatedAt { get; set; }
    public bool Retener { get; set; } = true;
    public DateTime? EliminadoAt { get; set; }
    public string? SucursalId { get; set; }
}
