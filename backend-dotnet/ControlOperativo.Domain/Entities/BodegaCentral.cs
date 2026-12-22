namespace ControlOperativo.Domain.Entities;

public sealed class InventarioBodegaCompraMeta
{
    public string CompraId { get; set; } = "";
    public string EmpresaCompradora { get; set; } = "";
    public string Moneda { get; set; } = "GTQ";
    public DateOnly? VencimientoCredito { get; set; }
    public string EstadoRecepcion { get; set; } = "Completa";
    public DateTime UpdatedAt { get; set; }
}

public sealed class InventarioCompraRecepcion
{
    public string Id { get; set; } = "";
    public string CompraId { get; set; } = "";
    public string OperacionId { get; set; } = "";
    public string SolicitudHash { get; set; } = "";
    public string ActorUid { get; set; } = "";
    public string Observacion { get; set; } = "";
    public DateTime RecibidoAt { get; set; }
}

public sealed class InventarioCompraRecepcionItem
{
    public long Id { get; set; }
    public string RecepcionId { get; set; } = "";
    public long CompraItemId { get; set; }
    public string ProductoId { get; set; } = "";
    public decimal CantidadRecibida { get; set; }
    public string LoteCodigo { get; set; } = "";
    public DateOnly? FechaVencimiento { get; set; }
    // Decisión 03: empaques recibidos y contenido real por empaque (vacío si solo se registró el total).
    public decimal? EmpaquesRecibidos { get; set; }
    public string ContenidoRealDetalle { get; set; } = "";
}

public sealed class InventarioBodegaLote
{
    public long Id { get; set; }
    public string ProductoId { get; set; } = "";
    public string CodigoLote { get; set; } = "";
    public DateOnly? FechaVencimiento { get; set; }
    public decimal CantidadInicial { get; set; }
    public decimal CantidadDisponible { get; set; }
    public decimal CostoUnitario { get; set; }
    /// <summary>El lote ingresó sin costo conocido y aún no se ha valorizado.</summary>
    public bool CostoPendiente { get; set; }
    public string? CompraId { get; set; }
    public string ActorUid { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class InventarioMinimoUbicacion
{
    public string UbicacionId { get; set; } = "";
    public string ProductoId { get; set; } = "";
    public decimal StockMinimo { get; set; }
    public string? ActorUid { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class InventarioPedido
{
    public string Id { get; set; } = "";
    public string Folio { get; set; } = "";
    public string SucursalId { get; set; } = "";
    public string Estado { get; set; } = "Solicitado";
    public string Observacion { get; set; } = "";
    public string MotivoCierre { get; set; } = "";
    public string SolicitadoPor { get; set; } = "";
    public string? RevisadoPor { get; set; }
    public string? EditadoPor { get; set; }
    public DateTime? EditadoAt { get; set; }
    public DateTime CreadoAt { get; set; }
    public DateTime ActualizadoAt { get; set; }
}

public sealed class InventarioPedidoItem
{
    public long Id { get; set; }
    public string PedidoId { get; set; } = "";
    public string ProductoId { get; set; } = "";
    public decimal CantidadSolicitada { get; set; }
    public decimal? CantidadAprobada { get; set; }
    public decimal CantidadDespachada { get; set; }
    public string PresentacionNombre { get; set; } = "";
    public decimal? CantidadPresentacion { get; set; }
    public decimal? FactorConversion { get; set; }
}

public sealed class InventarioTrasladoRecepcion
{
    public string Id { get; set; } = "";
    public string? EquipoId { get; set; }
    public string TrasladoId { get; set; } = "";
    public string OperacionId { get; set; } = "";
    public string SolicitudHash { get; set; } = "";
    public string ActorUid { get; set; } = "";
    public string Observacion { get; set; } = "";
    public string EvidenciaUrl { get; set; } = "";
    public DateTime RecibidoAt { get; set; }
}

public sealed class InventarioTrasladoRecepcionItem
{
    public long Id { get; set; }
    public string RecepcionId { get; set; } = "";
    public string ProductoId { get; set; } = "";
    public decimal CantidadAceptada { get; set; }
    public decimal CantidadFaltante { get; set; }
    public decimal CantidadDanada { get; set; }
    public decimal CantidadSobrante { get; set; }
    public decimal ValorUnitarioInterno { get; set; }
    public string MotivoDiferencia { get; set; } = "";
    public string SobranteEstado { get; set; } = "Ninguno";
    public string? SobranteResueltoPor { get; set; }
    public DateTime? SobranteResueltoAt { get; set; }
    public string FaltanteResolucion { get; set; } = "Ninguno";
    public string? FaltanteResueltoPor { get; set; }
    public DateTime? FaltanteResueltoAt { get; set; }
}

public sealed class InventarioCreditoConfigSucursal
{
    public string SucursalId { get; set; } = "";
    public int? DiasVencimiento { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class InventarioCreditoCargo
{
    public string Id { get; set; } = "";
    public string SucursalId { get; set; } = "";
    /// <summary>Nulo en el cargo de deuda inicial, que no proviene de una recepción.</summary>
    public string? TrasladoId { get; set; }
    public string? RecepcionId { get; set; }
    public string Folio { get; set; } = "";
    public DateOnly Fecha { get; set; }
    public DateOnly? FechaVencimiento { get; set; }
    public decimal MontoOriginal { get; set; }
    public decimal MontoAjustado { get; set; }
    public decimal MontoAbonado { get; set; }
    public string Estado { get; set; } = "Pendiente";
    public string ActorUid { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public decimal SaldoPendiente => Math.Max(0m, decimal.Round(MontoOriginal + MontoAjustado - MontoAbonado, 2, MidpointRounding.AwayFromZero));
}

public sealed class InventarioCreditoAbono
{
    public string Id { get; set; } = "";
    public string SucursalId { get; set; } = "";
    public string OperacionId { get; set; } = "";
    public DateOnly Fecha { get; set; }
    public decimal Monto { get; set; }
    public string MetodoPago { get; set; } = "Transferencia";
    public string Referencia { get; set; } = "";
    public string Observacion { get; set; } = "";
    public string ComprobanteUrl { get; set; } = "";
    public string ActorUid { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

public sealed class InventarioCreditoAbonoAplicacion
{
    public long Id { get; set; }
    public string AbonoId { get; set; } = "";
    public string CargoId { get; set; } = "";
    public decimal Monto { get; set; }
}

public sealed class InventarioCreditoAjuste
{
    public string Id { get; set; } = "";
    public string CargoId { get; set; } = "";
    public string SucursalId { get; set; } = "";
    public string OperacionId { get; set; } = "";
    public string Tipo { get; set; } = "Devolucion";
    public decimal Monto { get; set; }
    public string Motivo { get; set; } = "";
    public string ActorUid { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

public sealed class InventarioBodegaProducto
{
    [System.ComponentModel.DataAnnotations.Schema.Column("abastecimiento")] public string Abastecimiento { get; set; } = "Inventario";
    [System.ComponentModel.DataAnnotations.Schema.Column("fraccionable")] public bool Fraccionable { get; set; } = true;
    [System.ComponentModel.DataAnnotations.Schema.Column("factor_maestro")] public decimal FactorMaestro { get; set; } = 1m;
    public string ProductoId { get; set; } = "";
    public bool Habilitado { get; set; } = true;
    public string CategoriaBodega { get; set; } = "";
    public string UnidadBase { get; set; } = "Unidad";
    public decimal? CostoUnitarioBodega { get; set; }
    public string? ProveedorId { get; set; }
    public string Observaciones { get; set; } = "";
    public string? ActualizadoPor { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class InventarioBodegaUnidad
{
    public string Id { get; set; } = "";
    public string Nombre { get; set; } = "";
    public string Abreviatura { get; set; } = "";
    public bool PermiteDecimales { get; set; } = true;
    public bool Activa { get; set; } = true;
    public int Orden { get; set; } = 100;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class InventarioBodegaCategoria
{
    public string Id { get; set; } = "";
    public string Nombre { get; set; } = "";
    public bool Activa { get; set; } = true;
    public int Orden { get; set; } = 100;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class InventarioProductoPresentacion
{
    [System.ComponentModel.DataAnnotations.Schema.Column("contenido_variable")] public bool ContenidoVariable { get; set; }
    public long Id { get; set; }
    public string ProductoId { get; set; } = "";
    public string Nombre { get; set; } = "";
    public string UnidadEmpaque { get; set; } = "";
    public decimal FactorConversion { get; set; } = 1m;
    public string CodigoBarras { get; set; } = "";
    public decimal? CostoReferencia { get; set; }
    public bool EsCompra { get; set; } = true;
    public bool EsDespacho { get; set; } = true;
    public bool EsPredeterminadaCompra { get; set; }
    public bool EsPredeterminadaDespacho { get; set; }
    public bool Activa { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}


/// <summary>
/// Saldo inicial de la cuenta de una sucursal con Bodega Central. La deuda se materializa como un cargo sin traslado
/// (CargoId); el saldo a favor queda disponible para compensar cargos. Sin efecto en inventario ni costos.
/// </summary>
public sealed class InventarioCreditoSaldoInicial
{
    public string Id { get; set; } = "";
    public string SucursalId { get; set; } = "";
    public string OperacionId { get; set; } = "";
    public string Tipo { get; set; } = "Deuda";
    public decimal Monto { get; set; }
    public DateOnly FechaCorte { get; set; }
    public string Observaciones { get; set; } = "";
    public string? CargoId { get; set; }
    public decimal Disponible { get; set; }
    public string Estado { get; set; } = "Activo";
    public string ActorUid { get; set; } = "";
    public DateTime Creado { get; set; }
    public string? CorregidoPorUid { get; set; }
    public DateTime? CorregidoAt { get; set; }
    public string? AnuladoPor { get; set; }
    public DateTime? AnuladoAt { get; set; }
    public string? MotivoAnulacion { get; set; }
}

/// <summary>
/// Decisión 12 · Capa de mercadería comprada por encargo con su costo específico de compra.
/// Con PedidoItemId y asignación activa está reservada para esa línea de pedido; sin ellas (o con el pedido cerrado)
/// es un sobrante de encargo que conserva su costo de origen hasta que se resuelva su destino.
/// </summary>
public sealed class InventarioBodegaEncargoCapa
{
    public long Id { get; set; }
    public string CompraId { get; set; } = "";
    public string ProductoId { get; set; } = "";
    public long? PedidoItemId { get; set; }
    public string? AsignacionId { get; set; }
    public long? CapaOrigenId { get; set; }
    public decimal CostoUnitario { get; set; }
    /// <summary>Cantidad física disponible en la capa.</summary>
    public decimal Cantidad { get; set; }
    /// <summary>Cantidad que ha ingresado a la capa (recepción, reclasificación o reasignación).</summary>
    public decimal CantidadIngresada { get; set; }
    public DateTime CreadoAt { get; set; }
    public DateTime ActualizadoAt { get; set; }
}

/// <summary>Decisión 12 · Movimientos de las capas de encargo (entradas, despachos, retornos y resoluciones de sobrantes).</summary>
public sealed class InventarioBodegaEncargoMovimiento
{
    public long Id { get; set; }
    public long CapaId { get; set; }
    public string Tipo { get; set; } = "";
    public decimal Cantidad { get; set; }
    public decimal CostoUnitario { get; set; }
    public string Referencia { get; set; } = "";
    public string? TrasladoId { get; set; }
    public long? PedidoItemDestinoId { get; set; }
    public string? OperacionId { get; set; }
    public string Motivo { get; set; } = "";
    public string ActorUid { get; set; } = "";
    public DateTime CreadoAt { get; set; }
}

/// <summary>
/// Decisión 12 · Desglose por origen de un producto despachado: inventario ordinario (promedio) o capa de encargo
/// (costo específico). Lo aceptado y las diferencias se asignan al origen identificable o, si no, en proporción.
/// </summary>
public sealed class InventarioTrasladoItemOrigen
{
    public long Id { get; set; }
    public string TrasladoId { get; set; } = "";
    public string ProductoId { get; set; } = "";
    public string Origen { get; set; } = "Inventario";
    public long? CapaId { get; set; }
    public decimal Cantidad { get; set; }
    public decimal CostoUnitario { get; set; }
    public decimal CantidadAceptada { get; set; }
    public decimal CantidadDiferencia { get; set; }
    public decimal CantidadDevuelta { get; set; }
    public string Criterio { get; set; } = "";
    public DateTime CreadoAt { get; set; }
    public DateTime ActualizadoAt { get; set; }
}
