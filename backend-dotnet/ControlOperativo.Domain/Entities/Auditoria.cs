namespace ControlOperativo.Domain.Entities;

public sealed class UsuarioAuditoria
{
    public long Id { get; set; }
    public string UsuarioUid { get; set; } = "";
    public string? ActorUid { get; set; }
    public string Accion { get; set; } = "";
    public string Detalle { get; set; } = "{}";
    public DateTime CreatedAt { get; set; }
}

public sealed class BitacoraEvento
{
    public long Id { get; set; }
    public DateTime FechaHora { get; set; }
    public string? UsuarioUid { get; set; }
    public string UsuarioNombre { get; set; } = "";
    public string? Rol { get; set; }
    public string? SucursalId { get; set; }
    public string Modulo { get; set; } = "";
    public string Accion { get; set; } = "";
    public string Entidad { get; set; } = "";
    public string? EntidadId { get; set; }
    public string Descripcion { get; set; } = "";
    public string Resultado { get; set; } = "Exitoso";
    public string? DatosAnteriores { get; set; }
    public string? DatosNuevos { get; set; }
    public string Ruta { get; set; } = "";
    public string? Ip { get; set; }
}

public sealed class CuentaPorPagarResumen
{
    public int? DiasParaVencer { get; set; }
    public string Id { get; set; } = "";
    public string? ProveedorId { get; set; }
    public string Proveedor { get; set; } = "";
    public string Tipo { get; set; } = "";
    public string Referencia { get; set; } = "";
    public DateOnly Fecha { get; set; }
    public string SucursalId { get; set; } = "";
    public DateOnly? Vencimiento { get; set; }
    public bool VencimientoManual { get; set; }
    public decimal Total { get; set; }
    public decimal Pagado { get; set; }
    public decimal Saldo { get; set; }
    public string Estado { get; set; } = "";
}

public sealed class CuentaPorPagar
{
    public string Id { get; set; } = "";
    public string SucursalId { get; set; } = "";
    public string Proveedor { get; set; } = "";
    public string? ProveedorId { get; set; }
    public string Tipo { get; set; } = "credito_proveedor";
    public string Referencia { get; set; } = "";
    public DateOnly Fecha { get; set; }
    public DateOnly? Vencimiento { get; set; }
    public bool VencimientoManual { get; set; }
    public decimal Total { get; set; }
    public decimal Pagado { get; set; }
    public string? CreatedBy { get; set; }
    public DateTime UpdatedAt { get; set; }
    public string Estado { get; set; } = "Activa";
    public DateTime? AnuladaAt { get; set; }
    public string? AnuladaPorUid { get; set; }
    public string AnuladaMotivo { get; set; } = "";
}

public sealed class PagoProveedor
{
    public string Id { get; set; } = "";
    public DateOnly Fecha { get; set; }
    public string SucursalId { get; set; } = "";
    public string ItemsJson { get; set; } = "[]";
    public decimal TotalUtilizado { get; set; }
    public string? CreatedByJson { get; set; }
    public DateTime CreatedAt { get; set; }
    public string? AperturaId { get; set; }
    public string? TurnoId { get; set; }
    public string? UsuarioUid { get; set; }
    public string? CuentaPorPagarId { get; set; }
    public string? PagoAdministrativoId { get; set; }
    public string FormaPago { get; set; } = "Efectivo";
    public string? OrigenCierreId { get; set; }
    public string? LiquidacionId { get; set; }
}
