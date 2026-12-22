namespace ControlOperativo.Domain.Entities;

public sealed class PagoAdministrativo
{
    public string Id { get; set; } = "";
    public DateOnly Fecha { get; set; }
    public string SucursalId { get; set; } = "";
    public string Tipo { get; set; } = "";
    public string Beneficiario { get; set; } = "";
    public string Descripcion { get; set; } = "";
    public decimal Monto { get; set; }
    public string FormaPago { get; set; } = "";
    public string PagadoPor { get; set; } = "Sucursal";
    public string Referencia { get; set; } = "";
    public string ArchivoUrl { get; set; } = "";
    public string Observacion { get; set; } = "";
    public string? CuentaPorPagarId { get; set; }
    public string? AperturaId { get; set; }
    public string? CuentaBancariaId { get; set; }
    public string? PagoId { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

public sealed class CuentaBancaria
{
    public string Id { get; set; } = "";
    public string Banco { get; set; } = "";
    public string Numero { get; set; } = "";
    public string Titular { get; set; } = "";
    public string Nombre { get; set; } = "";
    public string TipoCuenta { get; set; } = "Monetaria";
    public decimal SaldoInicial { get; set; }
    public bool Activa { get; set; }
    public string? CreatedByJson { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class CuentaBancariaSucursal
{
    public string CuentaId { get; set; } = "";
    public string SucursalId { get; set; } = "";
}

public sealed class MovimientoBancario
{
    public string Id { get; set; } = "";
    public string CuentaId { get; set; } = "";
    public DateOnly Fecha { get; set; }
    public string Naturaleza { get; set; } = "salida";
    public string Tipo { get; set; } = "otro_egreso";
    public string Descripcion { get; set; } = "";
    public decimal Monto { get; set; }
    public string Referencia { get; set; } = "";
    public string? SucursalId { get; set; }
    public string Origen { get; set; } = "pago";
    public string? OrigenId { get; set; }
    public string Estado { get; set; } = "Registrado";
    public string? CreatedByJson { get; set; }
    public DateTime CreatedAt { get; set; }
    public string? AnuladoPorJson { get; set; }
    public DateTime? AnuladoAt { get; set; }
    public string? AnuladoMotivo { get; set; }
}

public sealed class AperturaCaja
{
    public string Id { get; set; } = "";
    public DateOnly Fecha { get; set; }
    public string SucursalId { get; set; } = "";
    public string TurnoId { get; set; } = "";
    public string? CajaId { get; set; }
    public string? RelevoDesdeAperturaId { get; set; }
    public string UsuarioUid { get; set; } = "";
    public string Username { get; set; } = "";
    public DateTime InicioAt { get; set; }
    public decimal EfectivoInicial { get; set; }
    public string ArqueoAperturaJson { get; set; } = "[]";
    public string Estado { get; set; } = "";
    public DateTime? CierreAt { get; set; }
    public string? CierreId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public DateTime? AnuladaAt { get; set; }
    public string? AnuladaPorJson { get; set; }
    public string? AnuladaMotivo { get; set; }
}

public sealed class CajaFisica
{
    public string Id { get; set; } = "";
    public string SucursalId { get; set; } = "";
    public string Nombre { get; set; } = "";
    public string? Terminal { get; set; }
    public bool Activa { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class ConfiguracionArqueoCaja
{
    public string Id { get; set; } = "global";
    public string DenominacionesJson { get; set; } = "[]";
    public DateTime UpdatedAt { get; set; }
    public string? UpdatedByUid { get; set; }
}

public sealed class TurnoCaja
{
    public string Id { get; set; } = "";
    public string Nombre { get; set; } = "";
    public int Orden { get; set; }
    public bool Activo { get; set; }
}

public sealed class CierreCaja
{
    public string Id { get; set; } = "";
    public DateOnly Fecha { get; set; }
    public string SucursalId { get; set; } = "";
    public string Username { get; set; } = "";
    public string? CreatedByJson { get; set; }
    public string ArqueoJson { get; set; } = "{}";
    public string CierreJson { get; set; } = "{}";
    public string GastosJson { get; set; } = "[]";
    public string Comentario { get; set; } = "";
    public string CategoriasJson { get; set; } = "[]";
    public decimal FaltantePagado { get; set; }
    public decimal KpiDepositosAtSave { get; set; }
    public string ExtrasJson { get; set; } = "{}";
    public string TotalesJson { get; set; } = "{}";
    public decimal TotalGeneral { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public string? TurnoId { get; set; }
    public string? UsuarioUid { get; set; }
    public DateTime? InicioAt { get; set; }
    public DateTime? CierreAt { get; set; }
    public string? Estado { get; set; }
    public string? AperturaId { get; set; }
    public string? SistemaRegistradoPorJson { get; set; }
    public DateTime? SistemaRegistradoAt { get; set; }
    public decimal? ComisionTarjetaPctAplicada { get; set; }
    public decimal? ComisionPedidosYaPctAplicada { get; set; }
    public decimal VentasEfectivo { get; set; }
    public decimal VentasTarjeta { get; set; }
    public decimal VentasPedidosYa { get; set; }
    public decimal TotalFel { get; set; }
    public decimal ComisionTarjetaMonto { get; set; }
    public decimal ComisionPedidosYaMonto { get; set; }
    public bool VentasConfirmadas { get; set; }
    public bool FelReportado { get; set; }
    public DateTime? ComisionAplicadaAt { get; set; }
}

public sealed class GastoCierre
{
    public string Id { get; set; } = "";
    public string CierreId { get; set; } = "";
    public string SucursalId { get; set; } = "";
    public DateOnly Fecha { get; set; }
    public string Tipo { get; set; } = "";
    public string Beneficiario { get; set; } = "";
    public string Descripcion { get; set; } = "";
    public decimal Monto { get; set; }
    public string FormaPago { get; set; } = "";
    public string Calidad { get; set; } = "Completo";
    public DateTime CreatedAt { get; set; }
}

public sealed class CierreEvento
{
    public long Id { get; set; }
    public string CierreId { get; set; }="";
    public string Accion { get; set; }="";
    public string? ActorUid { get; set; }
    public string ActorNombre { get; set; }="";
    public string DetalleJson { get; set; }="{}";
    public DateTime CreatedAt { get; set; }
}

public sealed class SolicitudCorreccionCierre
{
    public string Id { get; set; }="";
    public string CierreId { get; set; }="";
    public string SucursalId { get; set; }="";
    public string Motivo { get; set; }="";
    public string Estado { get; set; }="Pendiente";
    public string SolicitadoPorJson { get; set; }="{}";
    public DateTime SolicitadoAt { get; set; }
    public string? RespondidoPorJson { get; set; }
    public DateTime? RespondidoAt { get; set; }
    public string ComentarioRespuesta { get; set; }="";
    public string? CorregidoPorJson { get; set; }
    public DateTime? CorregidoAt { get; set; }
    public string? CambiosJson { get; set; }
}

public sealed class GastoTurnoRegistro
{
    public string Id { get; set; } = "";
    public string AperturaId { get; set; } = "";
    public string GastoJson { get; set; } = "{}";
    public string[] PagoIds { get; set; } = [];
    public DateTime CreatedAt { get; set; }
}

public sealed class CierreBancarioMes
{
    public string Id { get; set; } = "";
    public string CuentaId { get; set; } = "";
    public DateOnly Mes { get; set; }
    public decimal SaldoSistema { get; set; }
    public decimal SaldoBanco { get; set; }
    public decimal Diferencia { get; set; }
    public string Observacion { get; set; } = "";
    public string? AjusteMovimientoId { get; set; }
    public string? CreatedByJson { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class TipoGasto
{
    public string Id { get; set; } = "";
    public string Nombre { get; set; } = "";
    public bool Activo { get; set; }
}
