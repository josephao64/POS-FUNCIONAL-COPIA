namespace ControlOperativo.Domain.Entities;

public sealed class ZonaMesa
{
    public string Id { get; set; } = "";
    public string SucursalId { get; set; } = "";
    public string Nombre { get; set; } = "";
    public int Orden { get; set; }
    public bool Activa { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class MesaConfiguracionSucursal
{
    public string SucursalId { get; set; } = "";
    public bool Habilitado { get; set; }
    public string VistaPosDefault { get; set; } = "Plano";
    public string? ZonaInicialId { get; set; }
    public bool PoliticaPrepararAntesPago { get; set; } = true;
    public string PoliticaConsumo { get; set; } = "AlEnviar";
    public string PoliticaLiberacion { get; set; } = "PagoYEntrega";
    public string PoliticaCierreTurno { get; set; } = "BloquearConPendientes";
    public string PoliticaPrecioEnviado { get; set; } = "AutorizacionAdmin";
    public int VersionPolitica { get; set; } = 1;
    public string? UpdatedBy { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class Mesa
{
    public string Id { get; set; } = "";
    public string SucursalId { get; set; } = "";
    public string ZonaId { get; set; } = "";
    public string Codigo { get; set; } = "";
    public string Nombre { get; set; } = "";
    public int? Capacidad { get; set; }
    public string Forma { get; set; } = "Cuadrada";
    public int Orden { get; set; }
    public bool Activa { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class MesaLoteOperacion
{
    public string OperacionId { get; set; } = "";
    public string SucursalId { get; set; } = "";
    public string SolicitudHash { get; set; } = "";
    public string ResultadoJson { get; set; } = "[]";
    public string? ActorUid { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class DistribucionMesas
{
    public string Id { get; set; } = "";
    public string SucursalId { get; set; } = "";
    public string ZonaId { get; set; } = "";
    public string Estado { get; set; } = "Borrador";
    public int AnchoRef { get; set; } = 1200;
    public int AltoRef { get; set; } = 760;
    public int Version { get; set; } = 1;
    public string PosicionesJson { get; set; } = "[]";
    public string? AutorUid { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class CuentaMesa
{
    public string? DescuentoSnapshot { get; set; }
    public string Id { get; set; } = "";
    public long Numero { get; set; }
    public string SucursalId { get; set; } = "";
    public string? MesaId { get; set; }
    public string OrigenPedido { get; set; } = PedidoModalidad.Restaurante;
    public string MesaCodigoHistorico { get; set; } = "";
    public string MesaNombreHistorico { get; set; } = "";
    public string ZonaNombreHistorico { get; set; } = "";
    public string ResponsableUid { get; set; } = "";
    public string CreadoPorUid { get; set; } = "";
    public string? AperturaOrigenId { get; set; }
    public string Estado { get; set; } = "Abierta";
    public bool MesaOcupada { get; set; } = true;
    public int Version { get; set; } = 1;
    public string Nota { get; set; } = "";
    public string Cliente { get; set; } = "";
    public string Nit { get; set; } = "CF";
    public string PoliticaSnapshotJson { get; set; } = "{}";
    public string? VentaId { get; set; }
    public string? CobradoPorUid { get; set; }
    public string? AperturaCobroId { get; set; }
    public string OperacionAperturaId { get; set; } = "";
    public string? OperacionCobroId { get; set; }
    public DateTime AbiertaAt { get; set; }
    public DateTime? PagadaAt { get; set; }
    public DateTime? FinalizadaAt { get; set; }
    public DateTime? CanceladaAt { get; set; }
    public string? CanceladaPorUid { get; set; }
    public string CancelacionMotivo { get; set; } = "";
    public DateTime UpdatedAt { get; set; }
}

public sealed class EnvioMesa
{
    public string Id { get; set; } = "";
    public string CuentaId { get; set; } = "";
    public string SucursalId { get; set; } = "";
    public int NumeroEnvio { get; set; }
    public string OperacionId { get; set; } = "";
    public string SolicitudHash { get; set; } = "";
    public string ActorUid { get; set; } = "";
    public string Nota { get; set; } = "";
    public string? ComandaId { get; set; }
    public bool RequiereCocina { get; set; }
    public bool TieneDirectos { get; set; }
    public bool EntregadoDirecto { get; set; }
    public DateTime? EntregadoAt { get; set; }
    public string? EntregadoPorUid { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class CuentaMesaItem
{
    public string? ClaveBorrador { get; set; }
    public long Id { get; set; }
    public string CuentaId { get; set; } = "";
    public string? EnvioId { get; set; }
    public string ProductoId { get; set; } = "";
    public string ProductoNombre { get; set; } = "";
    public decimal Cantidad { get; set; }
    public decimal PrecioUnitario { get; set; }
    public decimal PrecioCatalogo { get; set; }
    public decimal CostoUnitario { get; set; }
    public decimal Subtotal { get; set; }
    public string Nota { get; set; } = "";
    public string? ComplementoId { get; set; }
    public string? ComplementoNombre { get; set; }
    public string ExcluidosJson { get; set; } = "[]";
    public string RecetaSnapshot { get; set; } = "[]";
    public string PreparacionSnapshot { get; set; } = "";
    public string ConsumoSnapshot { get; set; } = "[]";
    public string FaltantesSnapshot { get; set; } = "[]";
    public bool InventarioConsumido { get; set; }
    public bool RequiereCocina { get; set; }
    public string Estado { get; set; } = "Pendiente";
    public string AccionConsumoCancelacion { get; set; } = "";
    public string? CanceladoPorUid { get; set; }
    public string CanceladoMotivo { get; set; } = "";
    public DateTime? CanceladoAt { get; set; }
    public string? AutorizadoPorUid { get; set; }
    public string AutorizacionMotivo { get; set; } = "";
    public string CreatedByUid { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class CuentaMesaPagoItem
{
    public string VentaId { get; set; } = "";
    public long ItemId { get; set; }
    public decimal Cantidad { get; set; }
    public decimal Subtotal { get; set; }
    public string? DescuentoSnapshotId { get; set; }
    public decimal SubtotalDescontable { get; set; }
}

public sealed class CuentaMesaOperacion
{
    public string OperacionId { get; set; } = "";
    public string Tipo { get; set; } = "";
    public string SucursalId { get; set; } = "";
    public string? CuentaId { get; set; }
    public string SolicitudHash { get; set; } = "";
    public string ResultadoJson { get; set; } = "{}";
    public string? ActorUid { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class CuentaMesaEvento
{
    public long Id { get; set; }
    public string CuentaId { get; set; } = "";
    public string SucursalId { get; set; } = "";
    public string Tipo { get; set; } = "";
    public string? MesaAnteriorId { get; set; }
    public string MesaAnteriorLabel { get; set; } = "";
    public string? MesaNuevaId { get; set; }
    public string MesaNuevaLabel { get; set; } = "";
    public string? ResponsableAnteriorUid { get; set; }
    public string? ResponsableNuevoUid { get; set; }
    public string ActorUid { get; set; } = "";
    public string? AutorizadoPorUid { get; set; }
    public string Motivo { get; set; } = "";
    public string OperacionId { get; set; } = "";
    public string DetalleJson { get; set; } = "{}";
    public DateTime CreatedAt { get; set; }
}
