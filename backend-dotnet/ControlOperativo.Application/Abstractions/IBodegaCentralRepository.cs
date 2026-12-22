using System.Globalization;
using ControlOperativo.Domain.Entities;

namespace ControlOperativo.Application.Abstractions;

// ============================================================================
// 1. Compras de bodega y recepción física desacoplada / parcial
// ============================================================================
public sealed record CompraBodegaLineaEstado(
    long CompraItemId,
    string ProductoId,
    string Producto,
    string Codigo,
    string Unidad,
    decimal CantidadComprada,
    decimal CantidadRecibida,
    decimal CantidadPendiente,
    decimal PrecioUnitario,
    decimal Subtotal,
    string PresentacionNombre = "",
    decimal? CantidadPresentacion = null,
    decimal? FactorConversion = null,
    bool ContenidoVariable = false,
    string ContenidoRealDetalle = "");

public sealed record CompraBodegaRecepcionResumen(
    string Id,
    DateTime RecibidoAt,
    string Responsable,
    string Observacion,
    int Lineas,
    decimal TotalUnidades);

public sealed record CompraBodegaResumen(
    string Id,
    string Proveedor,
    string EmpresaCompradora,
    string Documento,
    DateOnly Fecha,
    string Tipo,
    string Moneda,
    DateOnly? VencimientoCredito,
    decimal Total,
    string EstadoRecepcion,
    string ArchivoUrl,
    decimal UnidadesCompradas,
    decimal UnidadesRecibidas,
    decimal UnidadesPendientes,
    IReadOnlyList<CompraBodegaLineaEstado> Lineas,
    IReadOnlyList<CompraBodegaRecepcionResumen> Recepciones);

public sealed record RecepcionCompraLineaEntrada(
    long CompraItemId,
    decimal CantidadRecibida,
    string? CodigoLote = null,
    DateOnly? FechaVencimiento = null,
    decimal? Empaques = null,
    string? ContenidoReal = null, string? AsignacionDirecta = null);

public sealed record ConfirmarRecepcionCompraDatos(
    string CompraId,
    string OperacionId,
    string Observacion,
    IReadOnlyList<RecepcionCompraLineaEntrada> Lineas);

// ============================================================================
// 2. Lotes (FEFO), mínimos por ubicación, ajustes y existencias con último mov.
// ============================================================================
public sealed record LoteBodegaFila(
    long Id,
    string ProductoId,
    string Producto,
    string Codigo,
    string Unidad,
    string CodigoLote,
    DateOnly? FechaVencimiento,
    decimal CantidadInicial,
    decimal CantidadDisponible,
    decimal CostoUnitario,
    string? CompraId,
    string EstadoVencimiento,
    int? DiasParaVencer);

public sealed record GuardarMinimoUbicacionDatos(
    string UbicacionId,
    string ProductoId,
    decimal StockMinimo);

public sealed record AlertaStockUbicacion(
    string UbicacionId,
    string Ubicacion,
    string ProductoId,
    string Producto,
    string Codigo,
    string Unidad,
    decimal Existencia,
    decimal Minimo,
    bool EsMinimoEspecifico);

public sealed record ExistenciaUbicacionDetalle(
    string UbicacionId,
    string Ubicacion,
    string ProductoId,
    string Producto,
    string Codigo,
    string Unidad,
    decimal Existencia,
    decimal StockMinimo,
    decimal CostoUnitario,
    DateTime? UltimoMovimientoUtc,
    decimal SinCosto = 0m);

public sealed record RegistrarAjusteBodegaDatos(
    string OperacionId,
    string ProductoId,
    decimal CantidadDelta,
    string Motivo,
    string? CodigoLote = null,
    DateOnly? FechaVencimiento = null,
    long? LoteId = null,
    long? PresentacionId = null,
    string? SubtipoSalida = null,
    decimal? CostoEntrada = null, string? ContenidoReal = null);

// ============================================================================
// 3. Pedidos de abastecimiento de sucursal
// ============================================================================
public sealed record PedidoItemEntrada(string ProductoId, decimal Cantidad, long? PresentacionId = null);

public sealed record CrearPedidoDatos(
    string? SucursalId,
    string Observacion,
    IReadOnlyList<PedidoItemEntrada> Items)
{
    public Guid? OperacionPos { get; init; }
}

public sealed record EditarPedidoDatos(
    string PedidoId,
    string Observacion,
    IReadOnlyList<PedidoItemEntrada> Items);

public sealed record PedidoItemAprobacion(string ProductoId, decimal CantidadAprobada, bool EnEmpaque = false, long? ItemId = null);

public sealed record ActualizarEstadoPedidoDatos(
    string PedidoId,
    string NuevoEstado,
    string? MotivoCierre = null,
    IReadOnlyList<PedidoItemAprobacion>? Aprobaciones = null);

public sealed record PedidoResumenFila(
    string Id,
    string Folio,
    string SucursalId,
    string Sucursal,
    string Estado,
    string Observacion,
    string MotivoCierre,
    string SolicitadoPor,
    string? RevisadoPor,
    DateTime CreadoAt,
    DateTime ActualizadoAt,
    int CantidadLineas,
    decimal TotalSolicitado,
    decimal TotalDespachado,
    string? EditadoPor = null,
    DateTime? EditadoAt = null,
    decimal EnTransito = 0m,
    decimal Recibido = 0m,
    decimal PorConciliar = 0m,
    decimal PorDespachar = 0m);

public sealed record PedidoDetalleItem(
    long Id,
    string ProductoId,
    string Producto,
    string Codigo,
    string Unidad,
    decimal CantidadSolicitada,
    decimal? CantidadAprobada,
    decimal CantidadDespachada,
    decimal PendientePorSurtir,
    decimal ExistenciaBodega,
    decimal CostoUnitario,
    string PresentacionNombre = "",
    decimal? CantidadPresentacion = null,
    decimal? FactorConversion = null,
    decimal EnTransito = 0m,
    decimal Recibido = 0m,
    decimal PorConciliar = 0m);

public sealed record PedidoDetalle(
    PedidoResumenFila Pedido,
    IReadOnlyList<PedidoDetalleItem> Items,
    IReadOnlyList<TrasladoHistorialExtendido> TrasladosVinculados,
    IReadOnlyList<PedidoEventoFila>? Historial = null);

/// <summary>Paso del pedido con su responsable: solicitud, revisión, preparación, cierre o compra por encargo asignada.</summary>
public sealed record PedidoEventoFila(DateTime Fecha, string Usuario, string Operacion, string Detalle);

public sealed record FiltroPedidos(
    string? SucursalId = null,
    string? Estado = null,
    string? Buscar = null,
    DateOnly? Desde = null,
    DateOnly? Hasta = null);

// ============================================================================
// 4. Traslados completos (borrador, valor interno, lote FEFO, recepciones parciales)
// ============================================================================
public sealed record TrasladoItemExtendidoEntrada(
    string ProductoId,
    decimal Cantidad,
    decimal? ValorUnitarioInterno = null,
    long? LoteId = null,
    long? PresentacionId = null);

public sealed record GuardarTrasladoDatos(
    string OperacionId,
    string OrigenTipo,
    string? OrigenSucursalId,
    string DestinoTipo,
    string? DestinoSucursalId,
    string Motivo,
    IReadOnlyList<TrasladoItemExtendidoEntrada> Items,
    bool GuardarComoBorrador = false,
    string? PedidoId = null,
    string? TrasladoIdEditar = null);

public sealed record TrasladoHistorialExtendido(
    string Id,
    string Folio,
    string OrigenTipo,
    string? OrigenSucursalId,
    string Origen,
    string DestinoTipo,
    string? DestinoSucursalId,
    string Destino,
    string Estado,
    string Motivo,
    string? PedidoId,
    string? PedidoFolio,
    string ResponsableDespacho,
    string ResponsableRecepcion,
    DateTime DespachadoAt,
    DateTime? RecibidoAt,
    int Productos,
    decimal ValorTotalEnviado,
    decimal ValorTotalRecibido,
    bool TienePendienteRecepcion,
    bool TieneSobrantesPendientes);

public sealed record TrasladoRecepcionItemDetalle(
    long Id,
    string ProductoId,
    string Producto,
    string Codigo,
    string Unidad,
    decimal CantidadAceptada,
    decimal CantidadFaltante,
    decimal CantidadDanada,
    decimal CantidadSobrante,
    decimal ValorUnitarioInterno,
    decimal MontoAceptado,
    string MotivoDiferencia,
    string SobranteEstado,
    string FaltanteResolucion);

public sealed record TrasladoRecepcionDetalle(
    string Id,
    DateTime RecibidoAt,
    string Responsable,
    string Observacion,
    string EvidenciaUrl,
    decimal MontoTotalCargo,
    IReadOnlyList<TrasladoRecepcionItemDetalle> Items);

public sealed record TrasladoItemCompleto(
    string ProductoId,
    string Producto,
    string Codigo,
    string Unidad,
    decimal CantidadEnviada,
    decimal CantidadRecibidaAcumulada,
    decimal CantidadPendiente,
    decimal CostoUnitario,
    decimal ValorUnitarioInterno,
    long? LoteId,
    string LoteCodigo,
    DateOnly? FechaVencimiento,
    decimal OrigenAnterior,
    decimal OrigenPosterior,
    decimal? DestinoAnterior,
    decimal? DestinoPosterior,
    string PresentacionNombre = "",
    decimal? CantidadPresentacion = null,
    decimal? FactorConversion = null, IReadOnlyList<OpcionOrigen>? Origenes = null);

public sealed record OpcionOrigen(long Id, string Origen, long? CapaId, decimal Cantidad, decimal Costo, decimal Aceptado, decimal Diferencia);

public sealed record TrasladoCompletoDetalle(
    TrasladoHistorialExtendido Traslado,
    IReadOnlyList<TrasladoItemCompleto> Items,
    IReadOnlyList<TrasladoRecepcionDetalle> Recepciones,
    IReadOnlyList<CreditoCargoFila> CargosGenerados,
    string? CanceladoPor,
    DateTime? CanceladoAt,
    string MotivoCancelacion);

public sealed record RecepcionParcialItemEntrada(
    string ProductoId,
    decimal CantidadAceptada,
    decimal CantidadFaltante = 0m,
    decimal CantidadDanada = 0m,
    decimal CantidadSobrante = 0m,
    string? MotivoDiferencia = null, long? OrigenDiferenciaId = null);

public sealed record RegistrarRecepcionTrasladoDatos(
    string TrasladoId,
    string OperacionId,
    string Observacion,
    string EvidenciaUrl,
    bool CerrarConDiferencia,
    IReadOnlyList<RecepcionParcialItemEntrada> Items);

public sealed record FiltroTraslados(
    string? SucursalId = null,
    string? Estado = null,
    string? Producto = null,
    string? Folio = null,
    DateOnly? Desde = null,
    DateOnly? Hasta = null);

// ============================================================================
// 5. Crédito interno por sucursal (separado de cuentas_por_pagar)
// ============================================================================
public sealed record CreditoCargoFila(
    string Id,
    string SucursalId,
    string Sucursal,
    string TrasladoId,
    string RecepcionId,
    string Folio,
    DateOnly Fecha,
    DateOnly? FechaVencimiento,
    decimal MontoOriginal,
    decimal MontoAjustado,
    decimal MontoAbonado,
    decimal SaldoPendiente,
    string Estado,
    bool Vencido);

public sealed record CreditoAbonoFila(
    string Id,
    string SucursalId,
    string Sucursal,
    DateOnly Fecha,
    decimal Monto,
    string MetodoPago,
    string Referencia,
    string Observacion,
    string ComprobanteUrl,
    string Responsable,
    DateTime CreatedAt,
    bool Anulado = false);

public sealed record CreditoAjusteFila(
    string Id,
    string CargoId,
    string FolioCargo,
    string SucursalId,
    string Sucursal,
    string Tipo,
    decimal Monto,
    string Motivo,
    string Responsable,
    DateTime CreatedAt);

public sealed record CreditoSucursalSaldo(
    string SucursalId,
    string Sucursal,
    int? DiasVencimiento,
    decimal TotalCargos,
    decimal TotalAjustes,
    decimal TotalAbonos,
    decimal SaldoPendiente,
    decimal SaldoVencido,
    int CargosAbiertos,
    decimal SaldoAFavor = 0m);

public sealed record EstadoCuentaCreditoInterno(
    string SucursalFiltro,
    decimal TotalCargos,
    decimal TotalAjustes,
    decimal TotalAbonos,
    decimal SaldoPendiente,
    decimal SaldoVencido,
    IReadOnlyList<CreditoSucursalSaldo> ResumenSucursales,
    IReadOnlyList<CreditoCargoFila> Cargos,
    IReadOnlyList<CreditoAbonoFila> Abonos,
    IReadOnlyList<CreditoAjusteFila> Ajustes,
    IReadOnlyList<SaldoInicialFila>? SaldosIniciales = null);

/// <summary>Saldo inicial de una sucursal. Pendiente: saldo del cargo (deuda) o crédito aún disponible (a favor).</summary>
public sealed record SaldoInicialFila(string Id, string SucursalId, string Sucursal, string Tipo, decimal Monto, DateOnly FechaCorte,
    string Observaciones, decimal Pendiente, string Estado, string Usuario, DateTime Creado, string? CorregidoPor, DateTime? CorregidoAt,
    string? AnuladoPor, DateTime? AnuladoAt, string? MotivoAnulacion, string? CargoId);
public sealed record RegistrarSaldoInicialDatos(Guid OperacionId, string SucursalId, string Tipo, decimal Monto, DateOnly FechaCorte, string Observaciones);
public sealed record CorregirSaldoInicialDatos(string Id, decimal Monto, DateOnly FechaCorte, string Observaciones, string Motivo);

public sealed record RegistrarAbonoCreditoDatos(
    string OperacionId,
    string SucursalId,
    DateOnly Fecha,
    decimal Monto,
    string MetodoPago,
    string Referencia,
    string Observacion,
    string ComprobanteUrl,
    string? CargoIdEspecifico = null);

public sealed record RegistrarAjusteCreditoDatos(
    string OperacionId,
    string CargoId,
    string Tipo,
    decimal Monto,
    string Motivo);

// ============================================================================
// 6. Reportes de Bodega Central
// ============================================================================
public sealed record DiferenciaRecepcionReporteFila(
    long RecepcionItemId,
    string TrasladoId,
    string Folio,
    DateTime FechaUtc,
    string Sucursal,
    string Producto,
    string Unidad,
    decimal Aceptado,
    decimal Faltante,
    decimal Danado,
    decimal Sobrante,
    string Motivo,
    string SobranteEstado,
    string FaltanteResolucion,
    string EvidenciaUrl);

public sealed record ReportesBodegaResumen(
    IReadOnlyList<TrasladoHistorialExtendido> EnTransito,
    IReadOnlyList<DiferenciaRecepcionReporteFila> Diferencias,
    IReadOnlyList<LoteBodegaFila> LotesEnAlerta,
    IReadOnlyList<PedidoResumenFila> PedidosPendientes,
    IReadOnlyList<CreditoSucursalSaldo> SaldosCredito,
    ReportesBodegaAdicionales? Adicionales = null);

public sealed record CompraAgrupadaFila(string Nombre, int Compras, decimal Cantidad, decimal Total);
public sealed record DistribucionSucursalFila(string Sucursal, string Producto, string Unidad, int Despachos, decimal Cantidad, decimal Valor);
public sealed record DevolucionReporteFila(DateTime Fecha, string Tipo, string Contraparte, string Producto, decimal Cantidad, decimal Importe, string Motivo);
public sealed record PerdidaReporteFila(DateTime Fecha, string Producto, string Clase, decimal Cantidad, decimal Valor, string Motivo, string Usuario);
public sealed record ReportesBodegaAdicionales(
    IReadOnlyList<CompraAgrupadaFila> ComprasPorProveedor,
    IReadOnlyList<CompraAgrupadaFila> ComprasPorProducto,
    IReadOnlyList<DistribucionSucursalFila> Distribucion,
    IReadOnlyList<DevolucionReporteFila> Devoluciones,
    IReadOnlyList<PerdidaReporteFila> Perdidas);

public sealed record FiltroReportesBodega(
    string? SucursalId = null,
    string? Producto = null,
    string? Folio = null,
    string? Estado = null,
    DateOnly? Desde = null,
    DateOnly? Hasta = null);

// ============================================================================
// 7. Dashboard exclusivo, Movimientos unificados y Auditoría de Bodega Central
// ============================================================================
public sealed record FiltroMovimientosBodega(
    string? Producto = null,
    string? Tipo = null,
    DateOnly? Desde = null,
    DateOnly? Hasta = null,
    int Limite = 200, string? ProductoId = null);

public sealed record MovimientoBodegaDetalleFila(
    long Id,
    DateTime FechaUtc,
    string Tipo,
    string ProductoId,
    string Producto,
    string Codigo,
    string Unidad,
    decimal Cantidad,
    decimal ExistenciaAnterior,
    decimal ExistenciaPosterior,
    decimal CostoUnitario,
    string Origen,
    string Destino,
    string Responsable,
    string Referencia,
    string Observacion,
    string? TrasladoId,
    string? FolioTraslado,
    string PresentacionNombre = "",
    decimal? CantidadPresentacion = null,
    decimal? FactorConversion = null,
    string SubtipoSalida = "",
    decimal SinCosto = 0m);

// ============================================================================
// 8. Catálogo operativo independiente, unidades, categorías, empaques y salidas
// ============================================================================
public sealed record UnidadBodegaFila(
    string Id,
    string Nombre,
    string Abreviatura,
    bool PermiteDecimales,
    bool Activa,
    int Orden);

public sealed record GuardarUnidadBodegaDatos(
    string? Id,
    string Nombre,
    string? Abreviatura,
    bool PermiteDecimales = true,
    bool Activa = true,
    int Orden = 100);

public sealed record CategoriaBodegaFila(
    string Id,
    string Nombre,
    bool Activa,
    int Orden,
    int ProductosCount);

public sealed record GuardarCategoriaBodegaDatos(
    string? Id,
    string Nombre,
    bool Activa = true,
    int Orden = 100);

public sealed record PresentacionEmpaqueFila(
    long Id,
    string ProductoId,
    string Nombre,
    string UnidadEmpaque,
    decimal FactorConversion,
    string CodigoBarras,
    decimal? CostoReferencia,
    bool EsCompra,
    bool EsDespacho,
    bool EsPredeterminadaCompra,
    bool EsPredeterminadaDespacho,
    bool Activa, bool ContenidoVariable = false);

public sealed record GuardarPresentacionEmpaqueDatos(
    long? Id,
    string Nombre,
    string UnidadEmpaque,
    decimal FactorConversion,
    string? CodigoBarras = null,
    decimal? CostoReferencia = null,
    bool EsCompra = true,
    bool EsDespacho = true,
    bool EsPredeterminadaCompra = false,
    bool EsPredeterminadaDespacho = false,
    bool Activa = true, bool ContenidoVariable = false);

public sealed record ProductoBodegaFila(
    string ProductoId,
    string Nombre,
    string Codigo,
    string CodigoBarras,
    string Tipo,
    string CategoriaBodega,
    string UnidadBase,
    decimal CostoUnitarioBodega,
    bool TieneCostoPropioBodega,
    decimal StockMinimoBodega,
    decimal ExistenciaBodega,
    string? ProveedorId,
    string ProveedorNombre,
    string Observaciones,
    bool ActivoMaestro,
    bool HabilitadoBodega,
    bool CompartidoConRestaurante,
    IReadOnlyList<PresentacionEmpaqueFila> Presentaciones,
    string Abastecimiento = "Inventario", bool Fraccionable = true, decimal FactorMaestro = 1m, string UnidadMaestra = "");

public sealed record ProductoMaestroDisponibleFila(
    string ProductoId,
    string Nombre,
    string Codigo,
    string Tipo,
    string Categoria,
    string Unidad,
    decimal CostoUnitario,
    bool Activo);

public sealed record FiltroProductosBodega(
    string? Buscar = null,
    string? Tipo = null,
    string? Categoria = null,
    string? Estado = null);

public sealed record GuardarProductoBodegaDatos(
    string? ProductoId,
    string Nombre,
    string Tipo,
    string CategoriaBodega,
    string UnidadBase,
    string? Codigo,
    string? CodigoBarras,
    decimal CostoUnitarioBodega,
    decimal StockMinimoBodega,
    string? ProveedorId,
    string? Observaciones,
    bool Activo,
    IReadOnlyList<GuardarPresentacionEmpaqueDatos> Presentaciones,
    string Abastecimiento = "Inventario", bool Fraccionable = true, decimal FactorMaestro = 1m);

public sealed record RegistrarSalidaJustificadaDatos(
    string OperacionId,
    string ProductoId,
    string SubtipoSalida,
    decimal Cantidad,
    string Motivo,
    long? PresentacionId = null,
    long? LoteId = null);

public sealed record FiltroAuditoriaBodega(
    DateOnly? Desde = null,
    DateOnly? Hasta = null,
    string? Resultado = null,
    string? Texto = null,
    int Limite = 200);

public sealed record AuditoriaBodegaFila(
    long Id,
    DateTime FechaUtc,
    string Usuario,
    string Rol,
    string Modulo,
    string Accion,
    string Entidad,
    string EntidadId,
    string Descripcion,
    string Resultado,
    string? Ruta);

public sealed record DashboardBodegaResumen(
    int TotalProductosConStock,
    int TotalProductosBajos,
    int TotalProductosAgotados,
    int TotalProductosCatalogo,
    decimal EntradasHoy,
    decimal SalidasHoy,
    int MovimientosHoyCantidad,
    int TrasladosPendientes,
    int PedidosPendientes,
    int ComprasPendientesRecepcion,
    int LotesEnAlerta,
    decimal SaldoCreditoInterno,
    decimal SaldoVencidoCreditoInterno,
    decimal SaldoCuentasPorPagar,
    int FacturasPorPagarPendientes,
    decimal SaldoVencidoCuentasPorPagar,
    IReadOnlyList<ExistenciaUbicacionDetalle> ProductosStockBajoTop,
    IReadOnlyList<MovimientoBodegaDetalleFila> MovimientosRecientes,
    decimal ValorInventario = 0m,
    int ProductosPendientesValorizacion = 0,
    int LotesVencidos = 0,
    int RetencionesPendientes = 0,
    decimal ValorNoDisponible = 0m,
    int PedidosEnPreparacion = 0,
    int DespachosEnTransito = 0,
    int DiferenciasPendientes = 0,
    int NecesidadesEncargo = 0,
    decimal SaldoAFavorProveedores = 0m);

// ============================================================================
// Repositorio y Caso de Uso de Bodega Central
// ============================================================================
public sealed record EquipoAutorizadoFila(string Id, string Nombre, string UbicacionId, string Uso, bool Autorizado, bool Activo, DateTime? CodigoExpira, DateTime? UltimoUso, DateTime Creado);
public sealed record EquipoCodigo(string Id, string Codigo, DateTime Expira);
public sealed record ValorizacionBodegaFila(string ProductoId, string Producto, string Unidad, decimal Existencia, decimal CostoPromedio, decimal UltimoCosto, decimal Valor, decimal Pendiente);
public sealed record ValorizacionPendienteFila(DateTime Fecha, string Producto, string? Lote, decimal Cantidad, decimal CostoUnitario, decimal Importe,
    decimal CostoAnterior, decimal CostoNuevo, string Documento, string Motivo, string Usuario);
public sealed record RevaluacionBodegaFila(DateTime Fecha, string Producto, decimal Existencia, decimal CostoAnterior, decimal CostoNuevo, decimal Impacto, string Motivo, string Usuario);
public sealed record DevolucionCentralFila(string Id, string Traslado, string Sucursal, string Producto, decimal Cantidad, decimal Costo, decimal Importe, decimal Disponible, string Motivo, DateTime Fecha, string Estado = "Recibida", DateTime? RecibidoAt = null);

public sealed record RetencionCentral(string Operacion, string ProductoId, string Nombre, string Unidad, string Clase,
    decimal Cantidad, decimal Pendiente, decimal Costo, string Motivo, long? LoteId, string Usuario, DateTime Creado,
    decimal SinCostoPendiente);
public sealed record ResolucionCentral(string Operacion, string Destino, decimal Cantidad, string Motivo, string Usuario, DateTime Creado);
// Etapa 5 · compras por encargo y devoluciones a proveedor.
public sealed record NecesidadEncargoFila(long PedidoItemId, string PedidoId, string Folio, string Sucursal, string ProductoId,
    string Producto, string Unidad, string Abastecimiento, decimal Requerido, decimal Despachado, decimal Asignado, decimal Pendiente);
public sealed record AsignacionCompraPedido(long PedidoItemId, decimal Cantidad);
public sealed record AsignacionCompraFila(string Id, string CompraId, string Documento, string Proveedor, string Folio, string Sucursal,
    string Producto, decimal Cantidad, DateTime Creado, string Usuario, string ProductoId);
public sealed record CompraCentralOpcion(string Id, string Documento, string Proveedor, DateOnly Fecha, string ProductoId, string Producto,
    decimal Cantidad, decimal Asignado, decimal Devuelto);
public sealed record DevolucionProveedorFila(DateTime Fecha, string CompraId, string Documento, string Proveedor, string Producto, string Origen,
    decimal Cantidad, decimal CostoUnitario, decimal Importe, decimal AplicadoCxp, string Referencia, string Motivo, string Usuario);
public sealed record ComprasCentralSeguimiento(IReadOnlyList<NecesidadEncargoFila> Necesidades, IReadOnlyList<CompraCentralOpcion> Compras,
    IReadOnlyList<AsignacionCompraFila> Asignaciones, IReadOnlyList<DevolucionProveedorFila> Devoluciones);
public sealed record DevolverProveedorDatos(Guid Id, string CompraId, string ProductoId, decimal Cantidad, long? LoteId,
    string? RetencionOperacion, string Documento, string Motivo, long? CapaEncargoId = null);

// Decisión 12 · Capas de encargo (reservadas y sobrantes) con costo específico de compra.
public sealed record CapaEncargoFila(long CapaId, string CompraId, string Documento, string? Proveedor, string ProductoId, string Producto,
    string Unidad, decimal Cantidad, decimal CostoUnitario, string? Folio, string? Sucursal, string? EstadoPedido, bool EsSobrante, DateTime Actualizado);
public sealed record MovimientoEncargoFila(DateTime Fecha, long CapaId, string Producto, string Tipo, decimal Cantidad, decimal CostoUnitario,
    string Referencia, string Motivo, string Usuario);
public sealed record EncargosCentral(List<CapaEncargoFila> Capas, List<MovimientoEncargoFila> Historial);
public sealed record ResolverSobranteEncargoDatos(Guid Id, long CapaId, string Destino, decimal Cantidad, long? PedidoItemDestinoId, string? Clase, string Motivo);
public sealed record NoDisponibleCentral(List<RetencionCentral> Retenciones, List<ResolucionCentral> Historial);

public interface IBodegaCentralRepository
{
    Task<NoDisponibleCentral> RetencionesAsync(ActorInventario actor, CancellationToken ct);
    Task ResolverRetencionAsync(Guid id, string operacion, decimal cantidad, string destino, string motivo, ActorInventario actor, CancellationToken ct);
    Task<Dictionary<string, string>> BancosBodegaAsync(ActorInventario actor, CancellationToken ct);
    Task RevaluarAsync(string producto, decimal costo, string motivo, ActorInventario actor, CancellationToken ct);
    Task ValorizarPendienteAsync(Guid id, string producto, decimal cantidad, decimal? costo, decimal? importe, long? loteId, string documento, string motivo, ActorInventario actor, CancellationToken ct);
    Task<IReadOnlyList<ValorizacionPendienteFila>> ValorizacionesPendientesAsync(ActorInventario actor, CancellationToken ct);
    Task<ComprasCentralSeguimiento> SeguimientoComprasAsync(ActorInventario actor, CancellationToken ct);
    Task AsignarCompraAPedidosAsync(Guid id, string compraId, string productoId, IReadOnlyList<AsignacionCompraPedido> asignaciones, ActorInventario actor, CancellationToken ct);
    Task AnularAsignacionCompraAsync(string asignacionId, string motivo, ActorInventario actor, CancellationToken ct);
    Task DevolverAProveedorAsync(DevolverProveedorDatos datos, ActorInventario actor, CancellationToken ct);
    Task<EncargosCentral> EncargosAsync(ActorInventario actor, CancellationToken ct);
    Task ResolverSobranteEncargoAsync(ResolverSobranteEncargoDatos datos, ActorInventario actor, CancellationToken ct);
    Task DevolverAsync(string operacion, string traslado, string producto, decimal cantidad, string motivo, ActorInventario actor, CancellationToken ct);
    Task<IReadOnlyList<DevolucionCentralFila>> DevolucionesAsync(ActorInventario actor, CancellationToken ct);
    Task<IReadOnlyList<DevolucionCentralFila>> DevolucionesTrasladoAsync(string trasladoId, ActorInventario actor, CancellationToken ct);
    Task RecibirDevolucionAsync(string devolucionId, ActorInventario actor, CancellationToken ct);
    Task AnularDevolucionAsync(string devolucionId, string motivo, ActorInventario actor, CancellationToken ct);
    Task<IReadOnlyList<ValorizacionBodegaFila>> ValorizacionAsync(ActorInventario actor, CancellationToken ct);
    Task<IReadOnlyList<EquipoAutorizadoFila>> ListarEquiposAsync(ActorInventario actor, CancellationToken ct);
    Task<EquipoCodigo> RegistrarEquipoAsync(string nombre, string ubicacionId, string uso, ActorInventario actor, CancellationToken ct);
    Task<EquipoCodigo> GenerarCodigoEquipoAsync(string id, ActorInventario actor, CancellationToken ct);
    Task DesactivarEquipoAsync(string id, ActorInventario actor, CancellationToken ct);
    Task HabilitarEquipoAsync(string id, ActorInventario actor, CancellationToken ct);
    Task<IReadOnlyDictionary<string, bool>> ExigenciasEquipoAsync(ActorInventario actor, CancellationToken ct);
    Task ConfigurarExigenciaEquipoAsync(string ubicacionId, bool exigir, ActorInventario actor, CancellationToken ct);
    Task<string> AutorizarEquipoAsync(string codigo, ActorInventario actor, CancellationToken ct);
    Task<EquipoAutorizadoFila?> ObtenerEquipoAsync(string? llave, CancellationToken ct);
    Task<IReadOnlyList<RevaluacionBodegaFila>> RevaluacionesAsync(ActorInventario actor, CancellationToken ct);

    Task<IReadOnlyList<CompraBodegaResumen>> ListarComprasBodegaAsync(string? estadoRecepcion, string? buscar, CancellationToken ct);
    Task<string> ConfirmarRecepcionCompraAsync(ConfirmarRecepcionCompraDatos datos, ActorInventario actor, CancellationToken ct);

    Task<IReadOnlyList<ExistenciaUbicacionDetalle>> ConsultarExistenciasUbicacionAsync(string ubicacionId, string q, CancellationToken ct);
    Task GuardarMinimoUbicacionAsync(GuardarMinimoUbicacionDatos datos, ActorInventario actor, CancellationToken ct);
    Task<IReadOnlyList<AlertaStockUbicacion>> ListarAlertasStockAsync(string? ubicacionId, CancellationToken ct);
    Task<IReadOnlyList<LoteBodegaFila>> ListarLotesBodegaAsync(string? productoId, bool soloConSaldo, CancellationToken ct);
    Task<string> RegistrarAjusteBodegaAsync(RegistrarAjusteBodegaDatos datos, ActorInventario actor, CancellationToken ct);
    Task<TrasladoProductoOpcion> CrearProductoRapidoBodegaAsync(CrearProductoRapidoCargaDatos datos, ActorInventario actor, CancellationToken ct);

    Task<string> CrearPedidoAsync(CrearPedidoDatos datos, ActorInventario actor, CancellationToken ct);
    Task EditarPedidoAsync(EditarPedidoDatos datos, ActorInventario actor, CancellationToken ct) => throw new NotSupportedException();
    Task<string> ObtenerProximoFolioPedidoAsync(CancellationToken ct) => Task.FromResult("PED-0001");
    Task<IReadOnlyList<PedidoResumenFila>> ListarPedidosAsync(FiltroPedidos filtro, ActorInventario actor, CancellationToken ct);
    Task<PedidoDetalle?> ObtenerPedidoAsync(string pedidoId, ActorInventario actor, CancellationToken ct);
    Task ActualizarEstadoPedidoAsync(ActualizarEstadoPedidoDatos datos, ActorInventario actor, CancellationToken ct);

    Task<string> GuardarODespacharTrasladoAsync(GuardarTrasladoDatos datos, ActorInventario actor, CancellationToken ct);
    Task DespacharBorradorAsync(string trasladoId, ActorInventario actor, CancellationToken ct);
    Task CancelarTrasladoBorradorAsync(string trasladoId, string motivo, ActorInventario actor, CancellationToken ct);
    Task RevertirTrasladoEnTransitoAsync(string trasladoId, string motivo, ActorInventario actor, CancellationToken ct);
    Task<string> RegistrarRecepcionParcialAsync(RegistrarRecepcionTrasladoDatos datos, ActorInventario actor, CancellationToken ct);
    Task ResolverSobranteAsync(long recepcionItemId, bool aprobar, string motivo, ActorInventario actor, CancellationToken ct);
    Task ResolverFaltanteAsync(long recepcionItemId, string resolucion, string motivo, ActorInventario actor, CancellationToken ct);
    Task<TrasladoCompletoDetalle?> ObtenerTrasladoCompletoAsync(string trasladoId, ActorInventario actor, CancellationToken ct);
    Task<IReadOnlyList<TrasladoHistorialExtendido>> ListarTrasladosFiltradosAsync(FiltroTraslados filtro, ActorInventario actor, CancellationToken ct);

    Task<EstadoCuentaCreditoInterno> ObtenerEstadoCuentaCreditoAsync(string? sucursalId, DateOnly? desde, DateOnly? hasta, string? estado, ActorInventario actor, CancellationToken ct);
    Task<string> RegistrarAbonoCreditoAsync(RegistrarAbonoCreditoDatos datos, ActorInventario actor, CancellationToken ct);
    Task AnularAbonoCreditoAsync(string abonoId, string motivo, ActorInventario actor, CancellationToken ct);
    Task<string> RegistrarSaldoInicialAsync(RegistrarSaldoInicialDatos datos, ActorInventario actor, CancellationToken ct);
    Task CorregirSaldoInicialAsync(CorregirSaldoInicialDatos datos, ActorInventario actor, CancellationToken ct);
    Task AnularSaldoInicialAsync(string id, string motivo, ActorInventario actor, CancellationToken ct);
    Task<string> RegistrarAjusteCreditoAsync(RegistrarAjusteCreditoDatos datos, ActorInventario actor, CancellationToken ct);
    Task ConfigurarVencimientoSucursalAsync(string sucursalId, int? diasVencimiento, ActorInventario actor, CancellationToken ct);

    Task<ReportesBodegaResumen> ObtenerReportesBodegaAsync(FiltroReportesBodega filtro, ActorInventario actor, CancellationToken ct);
    Task<DashboardBodegaResumen> ObtenerDashboardBodegaAsync(ActorInventario actor, CancellationToken ct);
    Task<IReadOnlyList<MovimientoBodegaDetalleFila>> ListarMovimientosBodegaAsync(FiltroMovimientosBodega filtro, CancellationToken ct);
    Task<IReadOnlyList<AuditoriaBodegaFila>> ListarAuditoriaBodegaAsync(FiltroAuditoriaBodega filtro, CancellationToken ct);

    Task<IReadOnlyList<ProductoBodegaFila>> ListarProductosBodegaAsync(FiltroProductosBodega filtro, CancellationToken ct);
    Task<ProductoBodegaFila?> ObtenerProductoBodegaAsync(string productoId, CancellationToken ct);
    Task<IReadOnlyList<ProductoMaestroDisponibleFila>> ListarProductosMaestroParaHabilitarAsync(string? buscar, CancellationToken ct);
    Task<string> GuardarProductoBodegaAsync(GuardarProductoBodegaDatos datos, ActorInventario actor, CancellationToken ct);
    Task CambiarHabilitacionProductoBodegaAsync(string productoId, bool habilitado, ActorInventario actor, CancellationToken ct);
    Task<IReadOnlyList<UnidadBodegaFila>> ListarUnidadesBodegaAsync(bool soloActivas, CancellationToken ct);
    Task<string> GuardarUnidadBodegaAsync(GuardarUnidadBodegaDatos datos, ActorInventario actor, CancellationToken ct);
    Task<IReadOnlyList<CategoriaBodegaFila>> ListarCategoriasBodegaAsync(bool soloActivas, CancellationToken ct);
    Task<string> GuardarCategoriaBodegaAsync(GuardarCategoriaBodegaDatos datos, ActorInventario actor, CancellationToken ct);
    Task<IReadOnlyList<PresentacionEmpaqueFila>> ListarPresentacionesEmpaqueAsync(string? productoId, bool soloActivas, CancellationToken ct);
    Task<string> RegistrarSalidaJustificadaAsync(RegistrarSalidaJustificadaDatos datos, ActorInventario actor, CancellationToken ct);
}

public sealed class GestionarBodegaCentral(IBodegaCentralRepository repo)
{
    public Task<Dictionary<string, string>> BancosBodegaAsync(ActorInventario actor, CancellationToken ct) => repo.BancosBodegaAsync(actor, ct);
    public Task RevaluarAsync(string producto, decimal costo, string motivo, ActorInventario actor, CancellationToken ct) => repo.RevaluarAsync(producto, costo, motivo, actor, ct);
    public Task ValorizarPendienteAsync(Guid id, string producto, decimal cantidad, decimal? costo, decimal? importe, long? loteId, string documento, string motivo, ActorInventario actor, CancellationToken ct) =>
        repo.ValorizarPendienteAsync(id, producto, cantidad, costo, importe, loteId, documento, motivo, actor, ct);
    public Task<IReadOnlyList<ValorizacionPendienteFila>> ValorizacionesPendientesAsync(ActorInventario actor, CancellationToken ct) => repo.ValorizacionesPendientesAsync(actor, ct);
    public Task<ComprasCentralSeguimiento> SeguimientoComprasAsync(ActorInventario actor, CancellationToken ct) => repo.SeguimientoComprasAsync(actor, ct);
    public Task AsignarCompraAPedidosAsync(Guid id, string compraId, string productoId, IReadOnlyList<AsignacionCompraPedido> asignaciones, ActorInventario actor, CancellationToken ct) =>
        repo.AsignarCompraAPedidosAsync(id, compraId, productoId, asignaciones, actor, ct);
    public Task AnularAsignacionCompraAsync(string asignacionId, string motivo, ActorInventario actor, CancellationToken ct) => repo.AnularAsignacionCompraAsync(asignacionId, motivo, actor, ct);
    public Task DevolverAProveedorAsync(DevolverProveedorDatos datos, ActorInventario actor, CancellationToken ct) => repo.DevolverAProveedorAsync(datos, actor, ct);
    public Task<EncargosCentral> EncargosAsync(ActorInventario actor, CancellationToken ct) => repo.EncargosAsync(actor, ct);
    public Task ResolverSobranteEncargoAsync(ResolverSobranteEncargoDatos datos, ActorInventario actor, CancellationToken ct) => repo.ResolverSobranteEncargoAsync(datos, actor, ct);
    public Task<NoDisponibleCentral> RetencionesAsync(ActorInventario actor, CancellationToken ct) => repo.RetencionesAsync(actor, ct);
    public Task ResolverRetencionAsync(Guid id, string operacion, decimal cantidad, string destino, string motivo, ActorInventario actor, CancellationToken ct) =>
        repo.ResolverRetencionAsync(id, operacion, cantidad, destino, motivo, actor, ct);
    public Task DevolverAsync(string operacion, string traslado, string producto, decimal cantidad, string motivo, ActorInventario actor, CancellationToken ct) => repo.DevolverAsync(operacion, traslado, producto, cantidad, motivo, actor, ct);
    public Task<IReadOnlyList<DevolucionCentralFila>> DevolucionesAsync(ActorInventario actor, CancellationToken ct) => repo.DevolucionesAsync(actor, ct);
    public Task<IReadOnlyList<DevolucionCentralFila>> DevolucionesTrasladoAsync(string trasladoId, ActorInventario actor, CancellationToken ct) => repo.DevolucionesTrasladoAsync(trasladoId, actor, ct);
    public Task RecibirDevolucionAsync(string devolucionId, ActorInventario actor, CancellationToken ct) => repo.RecibirDevolucionAsync(devolucionId, actor, ct);
    public Task AnularDevolucionAsync(string devolucionId, string motivo, ActorInventario actor, CancellationToken ct) => repo.AnularDevolucionAsync(devolucionId, motivo, actor, ct);
    public Task<IReadOnlyList<ValorizacionBodegaFila>> ValorizacionAsync(ActorInventario actor, CancellationToken ct) => repo.ValorizacionAsync(actor, ct);
    public Task<IReadOnlyList<EquipoAutorizadoFila>> ListarEquiposAsync(ActorInventario actor, CancellationToken ct) => repo.ListarEquiposAsync(actor, ct);
    public Task<EquipoCodigo> RegistrarEquipoAsync(string nombre, string ubicacionId, string uso, ActorInventario actor, CancellationToken ct) => repo.RegistrarEquipoAsync(nombre, ubicacionId, uso, actor, ct);
    public Task<EquipoCodigo> GenerarCodigoEquipoAsync(string id, ActorInventario actor, CancellationToken ct) => repo.GenerarCodigoEquipoAsync(id, actor, ct);
    public Task DesactivarEquipoAsync(string id, ActorInventario actor, CancellationToken ct) => repo.DesactivarEquipoAsync(id, actor, ct);
    public Task HabilitarEquipoAsync(string id, ActorInventario actor, CancellationToken ct) => repo.HabilitarEquipoAsync(id, actor, ct);
    public Task<IReadOnlyDictionary<string, bool>> ExigenciasEquipoAsync(ActorInventario actor, CancellationToken ct) => repo.ExigenciasEquipoAsync(actor, ct);
    public Task ConfigurarExigenciaEquipoAsync(string ubicacionId, bool exigir, ActorInventario actor, CancellationToken ct) => repo.ConfigurarExigenciaEquipoAsync(ubicacionId, exigir, actor, ct);
    public Task<string> AutorizarEquipoAsync(string codigo, ActorInventario actor, CancellationToken ct) => repo.AutorizarEquipoAsync(codigo, actor, ct);
    public Task<EquipoAutorizadoFila?> ObtenerEquipoAsync(string? llave, CancellationToken ct) => repo.ObtenerEquipoAsync(llave, ct);
    public Task<IReadOnlyList<RevaluacionBodegaFila>> RevaluacionesAsync(ActorInventario actor, CancellationToken ct) => repo.RevaluacionesAsync(actor, ct);

    public Task<IReadOnlyList<CompraBodegaResumen>> ListarComprasBodegaAsync(string? estadoRecepcion, string? buscar, CancellationToken ct) => repo.ListarComprasBodegaAsync(estadoRecepcion, buscar, ct);
    public Task<string> ConfirmarRecepcionCompraAsync(ConfirmarRecepcionCompraDatos datos, ActorInventario actor, CancellationToken ct) => repo.ConfirmarRecepcionCompraAsync(datos, actor, ct);
    public Task<IReadOnlyList<ExistenciaUbicacionDetalle>> ConsultarExistenciasUbicacionAsync(string ubicacionId, string q, CancellationToken ct) => repo.ConsultarExistenciasUbicacionAsync(ubicacionId, q, ct);
    public Task GuardarMinimoUbicacionAsync(GuardarMinimoUbicacionDatos datos, ActorInventario actor, CancellationToken ct) => repo.GuardarMinimoUbicacionAsync(datos, actor, ct);
    public Task<IReadOnlyList<AlertaStockUbicacion>> ListarAlertasStockAsync(string? ubicacionId, CancellationToken ct) => repo.ListarAlertasStockAsync(ubicacionId, ct);
    public Task<IReadOnlyList<LoteBodegaFila>> ListarLotesBodegaAsync(string? productoId, bool soloConSaldo, CancellationToken ct) => repo.ListarLotesBodegaAsync(productoId, soloConSaldo, ct);
    public Task<string> RegistrarAjusteBodegaAsync(RegistrarAjusteBodegaDatos datos, ActorInventario actor, CancellationToken ct) => repo.RegistrarAjusteBodegaAsync(datos, actor, ct);
    public Task<TrasladoProductoOpcion> CrearProductoRapidoBodegaAsync(CrearProductoRapidoCargaDatos datos, ActorInventario actor, CancellationToken ct) => repo.CrearProductoRapidoBodegaAsync(datos, actor, ct);
    public Task<string> CrearPedidoAsync(CrearPedidoDatos datos, ActorInventario actor, CancellationToken ct) => repo.CrearPedidoAsync(datos, actor, ct);
    public Task EditarPedidoAsync(EditarPedidoDatos datos, ActorInventario actor, CancellationToken ct) => repo.EditarPedidoAsync(datos, actor, ct);
    public Task<string> ObtenerProximoFolioPedidoAsync(CancellationToken ct) => repo.ObtenerProximoFolioPedidoAsync(ct);
    public Task<IReadOnlyList<PedidoResumenFila>> ListarPedidosAsync(FiltroPedidos filtro, ActorInventario actor, CancellationToken ct) => repo.ListarPedidosAsync(filtro, actor, ct);
    public Task<PedidoDetalle?> ObtenerPedidoAsync(string pedidoId, ActorInventario actor, CancellationToken ct) => repo.ObtenerPedidoAsync(pedidoId, actor, ct);
    public Task ActualizarEstadoPedidoAsync(ActualizarEstadoPedidoDatos datos, ActorInventario actor, CancellationToken ct) => repo.ActualizarEstadoPedidoAsync(datos, actor, ct);
    public Task<string> GuardarODespacharTrasladoAsync(GuardarTrasladoDatos datos, ActorInventario actor, CancellationToken ct) => repo.GuardarODespacharTrasladoAsync(datos, actor, ct);
    public Task DespacharBorradorAsync(string trasladoId, ActorInventario actor, CancellationToken ct) => repo.DespacharBorradorAsync(trasladoId, actor, ct);
    public Task CancelarTrasladoBorradorAsync(string trasladoId, string motivo, ActorInventario actor, CancellationToken ct) => repo.CancelarTrasladoBorradorAsync(trasladoId, motivo, actor, ct);
    public Task RevertirTrasladoEnTransitoAsync(string trasladoId, string motivo, ActorInventario actor, CancellationToken ct) => repo.RevertirTrasladoEnTransitoAsync(trasladoId, motivo, actor, ct);
    public Task<string> RegistrarRecepcionParcialAsync(RegistrarRecepcionTrasladoDatos datos, ActorInventario actor, CancellationToken ct) => repo.RegistrarRecepcionParcialAsync(datos, actor, ct);
    public Task ResolverSobranteAsync(long recepcionItemId, bool aprobar, string motivo, ActorInventario actor, CancellationToken ct) => repo.ResolverSobranteAsync(recepcionItemId, aprobar, motivo, actor, ct);
    public Task ResolverFaltanteAsync(long recepcionItemId, string resolucion, string motivo, ActorInventario actor, CancellationToken ct) => repo.ResolverFaltanteAsync(recepcionItemId, resolucion, motivo, actor, ct);
    public Task<TrasladoCompletoDetalle?> ObtenerTrasladoCompletoAsync(string trasladoId, ActorInventario actor, CancellationToken ct) => repo.ObtenerTrasladoCompletoAsync(trasladoId, actor, ct);
    public Task<IReadOnlyList<TrasladoHistorialExtendido>> ListarTrasladosFiltradosAsync(FiltroTraslados filtro, ActorInventario actor, CancellationToken ct) => repo.ListarTrasladosFiltradosAsync(filtro, actor, ct);
    public Task<EstadoCuentaCreditoInterno> ObtenerEstadoCuentaCreditoAsync(string? sucursalId, DateOnly? desde, DateOnly? hasta, string? estado, ActorInventario actor, CancellationToken ct) => repo.ObtenerEstadoCuentaCreditoAsync(sucursalId, desde, hasta, estado, actor, ct);
    public Task<string> RegistrarAbonoCreditoAsync(RegistrarAbonoCreditoDatos datos, ActorInventario actor, CancellationToken ct) => repo.RegistrarAbonoCreditoAsync(datos, actor, ct);
    public Task AnularAbonoCreditoAsync(string abonoId, string motivo, ActorInventario actor, CancellationToken ct) => repo.AnularAbonoCreditoAsync(abonoId, motivo, actor, ct);
    public Task<string> RegistrarSaldoInicialAsync(RegistrarSaldoInicialDatos datos, ActorInventario actor, CancellationToken ct) => repo.RegistrarSaldoInicialAsync(datos, actor, ct);
    public Task CorregirSaldoInicialAsync(CorregirSaldoInicialDatos datos, ActorInventario actor, CancellationToken ct) => repo.CorregirSaldoInicialAsync(datos, actor, ct);
    public Task AnularSaldoInicialAsync(string id, string motivo, ActorInventario actor, CancellationToken ct) => repo.AnularSaldoInicialAsync(id, motivo, actor, ct);
    public Task<string> RegistrarAjusteCreditoAsync(RegistrarAjusteCreditoDatos datos, ActorInventario actor, CancellationToken ct) => repo.RegistrarAjusteCreditoAsync(datos, actor, ct);
    public Task ConfigurarVencimientoSucursalAsync(string sucursalId, int? diasVencimiento, ActorInventario actor, CancellationToken ct) => repo.ConfigurarVencimientoSucursalAsync(sucursalId, diasVencimiento, actor, ct);
    public Task<ReportesBodegaResumen> ObtenerReportesBodegaAsync(FiltroReportesBodega filtro, ActorInventario actor, CancellationToken ct) => repo.ObtenerReportesBodegaAsync(filtro, actor, ct);
    public Task<DashboardBodegaResumen> ObtenerDashboardBodegaAsync(ActorInventario actor, CancellationToken ct) => repo.ObtenerDashboardBodegaAsync(actor, ct);
    public Task<IReadOnlyList<MovimientoBodegaDetalleFila>> ListarMovimientosBodegaAsync(FiltroMovimientosBodega filtro, CancellationToken ct) => repo.ListarMovimientosBodegaAsync(filtro, ct);
    public Task<IReadOnlyList<AuditoriaBodegaFila>> ListarAuditoriaBodegaAsync(FiltroAuditoriaBodega filtro, CancellationToken ct) => repo.ListarAuditoriaBodegaAsync(filtro, ct);
    public Task<IReadOnlyList<ProductoBodegaFila>> ListarProductosBodegaAsync(FiltroProductosBodega filtro, CancellationToken ct) => repo.ListarProductosBodegaAsync(filtro, ct);
    public Task<ProductoBodegaFila?> ObtenerProductoBodegaAsync(string productoId, CancellationToken ct) => repo.ObtenerProductoBodegaAsync(productoId, ct);
    public Task<IReadOnlyList<ProductoMaestroDisponibleFila>> ListarProductosMaestroParaHabilitarAsync(string? buscar, CancellationToken ct) => repo.ListarProductosMaestroParaHabilitarAsync(buscar, ct);
    public Task<string> GuardarProductoBodegaAsync(GuardarProductoBodegaDatos datos, ActorInventario actor, CancellationToken ct) => repo.GuardarProductoBodegaAsync(datos, actor, ct);
    public Task CambiarHabilitacionProductoBodegaAsync(string productoId, bool habilitado, ActorInventario actor, CancellationToken ct) => repo.CambiarHabilitacionProductoBodegaAsync(productoId, habilitado, actor, ct);
    public Task<IReadOnlyList<UnidadBodegaFila>> ListarUnidadesBodegaAsync(bool soloActivas, CancellationToken ct) => repo.ListarUnidadesBodegaAsync(soloActivas, ct);
    public Task<string> GuardarUnidadBodegaAsync(GuardarUnidadBodegaDatos datos, ActorInventario actor, CancellationToken ct) => repo.GuardarUnidadBodegaAsync(datos, actor, ct);
    public Task<IReadOnlyList<CategoriaBodegaFila>> ListarCategoriasBodegaAsync(bool soloActivas, CancellationToken ct) => repo.ListarCategoriasBodegaAsync(soloActivas, ct);
    public Task<string> GuardarCategoriaBodegaAsync(GuardarCategoriaBodegaDatos datos, ActorInventario actor, CancellationToken ct) => repo.GuardarCategoriaBodegaAsync(datos, actor, ct);
    public Task<IReadOnlyList<PresentacionEmpaqueFila>> ListarPresentacionesEmpaqueAsync(string? productoId, bool soloActivas, CancellationToken ct) => repo.ListarPresentacionesEmpaqueAsync(productoId, soloActivas, ct);
    public Task<string> RegistrarSalidaJustificadaAsync(RegistrarSalidaJustificadaDatos datos, ActorInventario actor, CancellationToken ct) => repo.RegistrarSalidaJustificadaAsync(datos, actor, ct);
}

// ============================================================================
// Reglas puras de dominio para Bodega Central (unit-testable sin DB)
// ============================================================================
public static class ReglasBodegaCentral
{
    public const int DiasAlertaVencimiento = 15;
    public const decimal MaximoCantidad = 99999999999.999m;
    public const decimal MaximoMonto = 999999999999.99m;

    public static readonly HashSet<string> MetodosPagoInterno = new(StringComparer.Ordinal)
    {
        "Efectivo", "Transferencia", "Depósito", "Cheque", "Compensación"
    };

    public static void ExigirSuperadmin(ActorInventario actor, string operacion)
    {
        if (string.IsNullOrWhiteSpace(actor.Uid) || actor.Rol != "superadmin")
            throw new UnauthorizedAccessException($"Solo superadmin está autorizado para {operacion}.");
    }

    public static void ExigirBodegaOSuperadmin(ActorInventario actor, string operacion)
    {
        if (string.IsNullOrWhiteSpace(actor.Uid) || actor.Rol is not ("superadmin" or "inventario"))
            throw new UnauthorizedAccessException($"No tienes permiso para {operacion}.");
    }

    public static string ResolverSucursalParaPedido(string? sucursalSolicitada, ActorInventario actor)
    {
        if (string.IsNullOrWhiteSpace(actor.Uid))
            throw new UnauthorizedAccessException("Debes iniciar sesión para realizar pedidos.");

        if (!actor.PedidoDesdePos && actor.Rol == "superadmin")
        {
            var req = (sucursalSolicitada ?? "").Trim();
            if (req.Length == 0 || UbicacionInventario.EsBodega(req))
                throw new InvalidOperationException("Selecciona la sucursal que realiza el pedido.");
            return req;
        }

        if ((actor.PedidoDesdePos || actor.Rol is "admin" or "encargado" or "abastecimiento") && !string.IsNullOrWhiteSpace(actor.SucursalId))
        {
            var req = (sucursalSolicitada ?? "").Trim();
            if (req.Length > 0 && !string.Equals(req, actor.SucursalId, StringComparison.Ordinal))
                throw new UnauthorizedAccessException("Solo puedes crear pedidos para tu propia sucursal.");
            return actor.SucursalId;
        }

        throw new UnauthorizedAccessException("No tienes permiso para crear pedidos de sucursal.");
    }

    public static void AutorizarRecepcionTraslado(string destinoTipo, string? destinoSucursalId, ActorInventario actor)
    {
        if (string.IsNullOrWhiteSpace(actor.Uid))
            throw new UnauthorizedAccessException("Sesión no válida.");
        if (!actor.PedidoDesdePos && actor.Rol is "superadmin" or "inventario")
            return;
        if ((actor.PedidoDesdePos || actor.Rol is "admin" or "encargado" or "abastecimiento") && destinoTipo == "Sucursal"
            && !string.IsNullOrWhiteSpace(actor.SucursalId)
            && string.Equals(destinoSucursalId, actor.SucursalId, StringComparison.Ordinal))
            return;
        throw new UnauthorizedAccessException("Solo puedes confirmar recepciones de traslados dirigidos a tu sucursal.");
    }

    public static (string Estado, int? DiasParaVencer) EvaluarVencimientoLote(DateOnly? fechaVencimiento, DateOnly hoy)
    {
        if (fechaVencimiento is null)
            return ("SinVencimiento", null);
        var dias = fechaVencimiento.Value.DayNumber - hoy.DayNumber;
        if (dias < 0) return ("Vencido", dias);
        if (dias <= DiasAlertaVencimiento) return ("PorVencer", dias);
        return ("Vigente", dias);
    }

    public static void ValidarLoteParaDespacho(DateOnly? fechaVencimiento, DateOnly hoy, string codigoLote)
    {
        if (fechaVencimiento.HasValue && fechaVencimiento.Value < hoy)
            throw new InvalidOperationException($"El lote «{codigoLote}» venció el {fechaVencimiento.Value:dd/MM/yyyy} y está bloqueado para despacho.");
    }

    /// <summary>
    /// Costo promedio ponderado de una ubicación después de una entrada. Una entrada sin costo no lo modifica.
    /// Las salidas no cambian el costo promedio.
    /// </summary>
    public static decimal CostoPromedioTrasEntrada(decimal existenciaAntes, decimal costoAntes, decimal cantidadEntrada, decimal costoEntrada)
    {
        if (cantidadEntrada <= 0m || costoEntrada <= 0m) return costoAntes;
        var baseAntes = Math.Max(0m, existenciaAntes);
        if (baseAntes == 0m || costoAntes <= 0m) return decimal.Round(costoEntrada, 6, MidpointRounding.AwayFromZero);
        return decimal.Round((baseAntes * costoAntes + cantidadEntrada * costoEntrada) / (baseAntes + cantidadEntrada), 6, MidpointRounding.AwayFromZero);
    }

    /// <summary>Costo promedio al anular una entrada (por ejemplo, una compra): retira su valor del promedio.</summary>
    public static decimal CostoPromedioTrasReversaEntrada(decimal existenciaAntes, decimal costoAntes, decimal cantidadRetirada, decimal costoEntrada)
    {
        var restante = existenciaAntes - cantidadRetirada;
        if (cantidadRetirada <= 0m || costoEntrada <= 0m || restante <= 0m) return costoAntes;
        var valor = existenciaAntes * costoAntes - cantidadRetirada * costoEntrada;
        return valor > 0m ? decimal.Round(valor / restante, 6, MidpointRounding.AwayFromZero) : costoAntes;
    }

    // ------------------------------------------------------------------------
    // Costeo de Bodega Central: promedio ponderado móvil con capa pendiente.
    // La existencia se divide en valorizada (Cantidad - CantidadPendiente) y pendiente de valorización.
    // El costo promedio corresponde solo a la parte valorizada; nunca se usa el costo del catálogo.
    // ------------------------------------------------------------------------
    private static decimal Costo6(decimal valor) => decimal.Round(valor, 6, MidpointRounding.AwayFromZero);
    private static decimal Cantidad3(decimal valor) => decimal.Round(valor, 3, MidpointRounding.AwayFromZero);

    public static decimal ExistenciaValorizada(InventarioBodegaExistencia? stock, decimal? existencia = null)
    {
        if (stock is null) return 0m;
        // Decisión 12: la parte de encargo tiene costo específico y no forma parte del inventario ordinario.
        var total = Math.Max(0m, (existencia ?? stock.Cantidad) - Math.Max(0m, stock.CantidadEncargo));
        return Math.Max(0m, total - Math.Min(stock.CantidadPendiente, total));
    }

    /// <summary>Decisión 12: existencia física ordinaria (sin la parte reservada o sobrante de encargos).</summary>
    public static decimal ExistenciaOrdinaria(InventarioBodegaExistencia? stock, decimal? existencia = null)
        => stock is null ? 0m : Math.Max(0m, (existencia ?? stock.Cantidad) - Math.Max(0m, stock.CantidadEncargo));

    /// <summary>
    /// Entrada a Bodega Central. <paramref name="existenciaAntes"/> es la existencia previa a la entrada.
    /// Con costo positivo, la entrada recalcula el promedio de la parte valorizada. Sin costo, entra al promedio
    /// vigente si existe existencia valorizada con costo; en caso contrario queda pendiente de valorización.
    /// Con <paramref name="pendiente"/> la entrada siempre queda pendiente (costo desconocido explícito).
    /// Devuelve el costo unitario con el que se registra el movimiento y la cantidad que quedó pendiente.
    /// </summary>
    public static (decimal CostoMovimiento, decimal SinCosto) AplicarEntradaCentral(InventarioBodegaExistencia stock, decimal existenciaAntes, decimal cantidad, decimal? costo, bool pendiente = false)
    {
        if (cantidad <= 0m) return (0m, 0m);
        var valorizada = ExistenciaValorizada(stock, existenciaAntes);
        if (!pendiente && costo is > 0m)
        {
            stock.CostoPromedio = valorizada <= 0m || stock.CostoPromedio <= 0m
                ? Costo6(costo.Value)
                : Costo6((valorizada * stock.CostoPromedio + cantidad * costo.Value) / (valorizada + cantidad));
            stock.UltimoCosto = Costo6(costo.Value);
            return (Costo6(costo.Value), 0m);
        }
        if (!pendiente && valorizada > 0m && stock.CostoPromedio > 0m) return (stock.CostoPromedio, 0m);
        stock.CantidadPendiente = Cantidad3(Math.Min(Math.Max(0m, existenciaAntes), stock.CantidadPendiente) + cantidad);
        return (0m, cantidad);
    }

    /// <summary>
    /// Salida de Bodega Central valorizada al promedio vigente. Con <paramref name="pendientePrimero"/> consume primero
    /// la parte pendiente (ajustes, daños, vencimientos y diferencias de conteo); sin él consume primero la parte
    /// valorizada. Devuelve la cantidad pendiente consumida; el resto sale al costo promedio.
    /// </summary>
    public static decimal AplicarSalidaCentral(InventarioBodegaExistencia stock, decimal existenciaAntes, decimal cantidad, bool pendientePrimero)
    {
        if (cantidad <= 0m) return 0m;
        // Decisión 12: una salida ordinaria no puede consumir mercadería de encargo; esa se resuelve desde sus capas.
        var total = ExistenciaOrdinaria(stock, existenciaAntes);
        if (cantidad > total)
            throw new InvalidOperationException($"La existencia ordinaria disponible es {total:0.###}; el resto corresponde a mercadería de encargo y se gestiona desde Encargos.");
        var pendienteActual = Math.Min(stock.CantidadPendiente, total);
        var valorizada = total - pendienteActual;
        var dePendiente = pendientePrimero
            ? Math.Min(cantidad, pendienteActual)
            : Math.Min(pendienteActual, Math.Max(0m, cantidad - valorizada));
        stock.CantidadPendiente = Cantidad3(pendienteActual - dePendiente);
        return dePendiente;
    }

    /// <summary>Solo la existencia valorizada con costo puede despacharse.</summary>
    public static void ExigirExistenciaValorizada(InventarioBodegaExistencia? stock, decimal cantidad, string producto)
    {
        var valorizada = ExistenciaValorizada(stock);
        if (stock is null || stock.CostoPromedio <= 0m || valorizada <= 0m)
            throw new InvalidOperationException($"«{producto}» no tiene existencia valorizada en Bodega Central. Valoriza la existencia pendiente antes de despacharla.");
        if (cantidad > valorizada)
            throw new InvalidOperationException($"«{producto}» solo tiene {valorizada:0.###} valorizadas disponibles; {stock.CantidadPendiente:0.###} están pendientes de valorización.");
    }

    /// <summary>
    /// Convierte una cantidad y su costo unitario de la unidad de control de Bodega Central a la unidad del catálogo
    /// maestro que usa el restaurante. <paramref name="factorMaestro"/> = unidades del maestro por unidad de Central.
    /// El valor total se conserva salvo el redondeo de cantidad a 3 decimales y de costo a 6 decimales.
    /// </summary>
    public static (decimal Cantidad, decimal Costo) ConvertirAUnidadRestaurante(decimal cantidad, decimal costo, decimal factorMaestro)
    {
        if (factorMaestro <= 0m) throw new InvalidOperationException("La equivalencia de unidades del producto es inválida.");
        if (factorMaestro == 1m) return (cantidad, costo);
        var cantidadDestino = Cantidad3(cantidad * factorMaestro);
        if (cantidadDestino <= 0m || cantidadDestino > MaximoCantidad)
            throw new InvalidOperationException("La cantidad convertida no puede registrarse en la unidad del restaurante.");
        var costoDestino = Costo6(cantidad * costo / cantidadDestino);
        if (costo > 0m && (costoDestino <= 0m || decimal.Round(cantidadDestino * costoDestino, 2, MidpointRounding.AwayFromZero)
            != decimal.Round(cantidad * costo, 2, MidpointRounding.AwayFromZero)))
            throw new InvalidOperationException("La equivalencia pierde valor con la precisión disponible. Revisa las unidades.");
        return (cantidadDestino, costoDestino);
    }

    /// <summary>Costo promedio de la parte valorizada tras incorporar una cantidad pendiente a un costo conocido.</summary>
    public static decimal CostoTrasValorizacion(decimal valorizada, decimal costoActual, decimal cantidad, decimal costo)
    {
        if (cantidad <= 0m || costo <= 0m) throw new InvalidOperationException("Indica cantidad y costo positivos.");
        return valorizada <= 0m || costoActual <= 0m
            ? Costo6(costo)
            : Costo6((valorizada * costoActual + cantidad * costo) / (valorizada + cantidad));
    }

    /// <summary>Un despacho desde Bodega Central exige costo registrado; nunca se usa el costo del catálogo.</summary>
    public static void ExigirCostoDespacho(decimal costo, string producto)
    {
        if (costo <= 0m)
            throw new InvalidOperationException($"«{producto}» no tiene costo registrado en Bodega Central. Registre la compra o el costo antes de despacharlo.");
    }

    public static void ValidarValorUnitarioInterno(decimal valor)
    {
        if (valor < 0m || valor > MaximoMonto || decimal.Round(valor, 4) != valor)
            throw new InvalidOperationException("El valor unitario interno debe ser mayor o igual a cero con hasta cuatro decimales.");
    }

    public static decimal CalcularCargoRecepcion(IEnumerable<(decimal CantidadAceptada, decimal ValorUnitarioInterno)> items)
    {
        decimal total = 0m;
        foreach (var (qty, price) in items)
        {
            if (qty < 0m || price < 0m)
                throw new InvalidOperationException("Cantidades y valores internos no pueden ser negativos.");
            total += decimal.Round(qty * price, 2, MidpointRounding.AwayFromZero);
        }
        return decimal.Round(total, 2, MidpointRounding.AwayFromZero);
    }

    public static void ValidarTransicionPedido(string estadoActual, string nuevoEstado, string? motivoCierre, ActorInventario actor)
    {
        var validos = new HashSet<string>(StringComparer.Ordinal)
        {
            "Solicitado", "EnRevision", "Aprobado", "Preparando", "AtendidoParcial", "AtendidoTotal", "Rechazado", "Cancelado"
        };
        if (!validos.Contains(nuevoEstado))
            throw new InvalidOperationException("Estado de pedido no válido.");

        if (actor.Rol is "admin" or "encargado" or "abastecimiento")
        {
            throw new UnauthorizedAccessException("La sucursal solo puede consultar el estado de sus pedidos; los cambios de estado corresponden a Bodega central.");
        }
        else if (actor.Rol is not ("superadmin" or "inventario"))
        {
            throw new UnauthorizedAccessException("No tienes permiso para actualizar el estado del pedido.");
        }

        if (nuevoEstado is "Rechazado" or "Cancelado" && string.IsNullOrWhiteSpace(motivoCierre))
            throw new InvalidOperationException("Indica el motivo obligatorio para rechazar o cancelar el pedido.");

        var permitido = (estadoActual, nuevoEstado) switch
        {
            ("Solicitado", "EnRevision" or "Aprobado" or "Preparando" or "Rechazado" or "Cancelado") => true,
            ("EnRevision", "Aprobado" or "Preparando" or "Rechazado" or "Cancelado") => true,
            ("Aprobado", "Preparando" or "AtendidoParcial" or "AtendidoTotal" or "Cancelado") => true,
            ("Preparando", "AtendidoParcial" or "AtendidoTotal" or "Cancelado") => true,
            ("AtendidoParcial", "AtendidoParcial" or "AtendidoTotal" or "Cancelado") => true,
            // Decisión 06: cierre manual con motivo de un pedido con tránsito o diferencias pendientes; las diferencias siguen visibles.
            ("PendienteConciliacion", "AtendidoTotal") => true,
            _ => false
        };
        if (!permitido)
            throw new InvalidOperationException($"No se permite cambiar el pedido de «{estadoActual}» a «{nuevoEstado}».");
    }

    public static void ValidarItemRecepcionParcial(
        string nombreProducto,
        decimal pendienteAntes,
        RecepcionParcialItemEntrada entrada)
    {
        static bool Dec3(decimal v) => v >= 0m && v <= MaximoCantidad && decimal.Round(v, 3) == v;
        if (!Dec3(entrada.CantidadAceptada) || !Dec3(entrada.CantidadFaltante) || !Dec3(entrada.CantidadDanada) || !Dec3(entrada.CantidadSobrante))
            throw new InvalidOperationException($"Las cantidades de «{nombreProducto}» deben ser no negativas con hasta tres decimales.");

        if (entrada.CantidadAceptada + entrada.CantidadDanada > pendienteAntes)
            throw new InvalidOperationException($"En «{nombreProducto}», la suma de aceptado y dañado ({(entrada.CantidadAceptada + entrada.CantidadDanada).ToString("0.###", CultureInfo.InvariantCulture)}) no puede superar lo pendiente ({pendienteAntes.ToString("0.###", CultureInfo.InvariantCulture)}). Registra excedentes en Sobrante.");

        if (entrada.CantidadFaltante > pendienteAntes - entrada.CantidadAceptada - entrada.CantidadDanada)
            throw new InvalidOperationException($"En «{nombreProducto}», el faltante reportado excede el saldo pendiente por recibir.");

        var hayIncidencia = entrada.CantidadFaltante > 0m || entrada.CantidadDanada > 0m || entrada.CantidadSobrante > 0m;
        if (hayIncidencia && string.IsNullOrWhiteSpace(entrada.MotivoDiferencia))
            throw new InvalidOperationException($"Indica el motivo de la diferencia (faltante, daño o sobrante) en «{nombreProducto}».");
    }

    public static string CalcularEstadoCargoCredito(decimal montoOriginal, decimal montoAjustado, decimal montoAbonado, bool anulado = false)
    {
        if (anulado) return "Anulado";
        var neto = decimal.Round(montoOriginal + montoAjustado, 2, MidpointRounding.AwayFromZero);
        if (neto <= 0m) return "Anulado";
        var saldo = decimal.Round(neto - montoAbonado, 2, MidpointRounding.AwayFromZero);
        if (saldo <= 0m) return "Pagado";
        if (montoAbonado > 0m) return "Parcial";
        return "Pendiente";
    }

    public static void ValidarComprobanteUrl(string? url)
    {
        if (!string.IsNullOrWhiteSpace(url) && !System.Text.RegularExpressions.Regex.IsMatch(url.Trim(), "^/api/data/archivos/[\\w-]+$"))
            throw new InvalidOperationException("El comprobante o evidencia adjunta no es válido.");
    }

    public static string GenerarFolio(string prefijo, DateOnly fecha) =>
        $"{prefijo}-{fecha:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..4].ToUpperInvariant()}";

    public static string NormalizarPestanaBodega(string? tab) => (tab ?? "").Trim().ToLowerInvariant() switch
    {
        "dashboard" => "dashboard",
        "movimientos" => "movimientos",
        "productos" => "productos",
        "inventario" or "existencias" => "inventario",
        "traslados" or "pedidos" => "traslados",
        "reportes" => "reportes",
        "auditoria" => "auditoria",
        "credito" => "credito",
        "cuentas-pagar" or "compras" => "cuentas-pagar",
        _ => "dashboard"
    };

    public static (string Origen, string Destino) ResolverFlujoMovimiento(
        string tipo,
        decimal cantidad,
        string? referencia,
        string? trasladoOrigen,
        string? trasladoDestino,
        string? proveedorNombre = null)
    {
        const string bodega = "Bodega central";
        var esToma = !string.IsNullOrWhiteSpace(referencia)
            && referencia.StartsWith("TOMA:", StringComparison.OrdinalIgnoreCase);

        return tipo switch
        {
            "Compra" => (string.IsNullOrWhiteSpace(proveedorNombre) ? "Proveedor" : proveedorNombre.Trim(), bodega),
            "EntradaDirecta" => ("Entrada directa", bodega),
            "TrasladoSalida" => (trasladoOrigen ?? bodega, trasladoDestino ?? "Sucursal"),
            "TrasladoEntrada" => (trasladoOrigen ?? "Sucursal", trasladoDestino ?? bodega),
            "Devolucion" => (
                !string.IsNullOrWhiteSpace(trasladoDestino) && !string.Equals(trasladoDestino, bodega, StringComparison.OrdinalIgnoreCase)
                    ? $"Devolución ({trasladoDestino})"
                    : "Devolución en tránsito",
                bodega),
            "Ajuste" when esToma && cantidad < 0m => (bodega, "Ajuste por toma física"),
            "Ajuste" when esToma => ("Toma física", bodega),
            "Ajuste" when cantidad < 0m => (bodega, "Ajuste / salida"),
            "Ajuste" => ("Ajuste / entrada", bodega),
            "SalidaJustificada" => (bodega, "Salida justificada"),
            _ => (trasladoOrigen ?? bodega, trasladoDestino ?? bodega)
        };
    }

    public static readonly IReadOnlyList<(string Key, string Label)> SubtiposSalidaJustificada =
    [
        ("Danado", "Producto dañado"),
        ("Vencido", "Producto vencido"),
        ("DevolucionProveedor", "Devolución a proveedor"),
        ("OtraSalida", "Otra salida justificada")
    ];

    public static string NormalizarSubtipoSalida(string? subtipo)
    {
        var norm = (subtipo ?? "").Trim();
        return norm switch
        {
            "Danado" or "Dañado" or "danado" or "dañado" => "Danado",
            "Vencido" or "vencido" => "Vencido",
            "DevolucionProveedor" or "Devolucion" or "devolucion" or "devolucionproveedor" => "DevolucionProveedor",
            "OtraSalida" or "otra" or "otrasalida" => "OtraSalida",
            _ => throw new InvalidOperationException("Selecciona un tipo de salida justificada válido (Dañado, Vencido, Devolución a proveedor u Otra salida).")
        };
    }

    public static string EtiquetaSubtipoSalida(string? subtipo) => (subtipo ?? "").Trim() switch
    {
        "Danado" => "Producto dañado",
        "Vencido" => "Producto vencido",
        "DevolucionProveedor" => "Devolución a proveedor",
        "OtraSalida" => "Otra salida justificada",
        _ => "Salida justificada"
    };

    public static bool EstaHabilitadoEnBodega(string tipoProducto, bool? habilitadoExplicito) =>
        habilitadoExplicito == true && !string.Equals(tipoProducto, "Transformado", StringComparison.OrdinalIgnoreCase);

    public static decimal ContenidoReal(string contenido, decimal cantidad)
    {
        if (contenido.Length > 4000 || cantidad <= 0 || cantidad % 1 != 0)
            throw new InvalidOperationException("Indica una cantidad entera de empaques.");
        var pesos = contenido.Split(';', StringSplitOptions.TrimEntries);
        if (pesos.Length != 1 && pesos.Length != cantidad) throw new InvalidOperationException("Indica el total o un peso por empaque.");
        decimal total = 0m;
        foreach (var peso in pesos)
        {
            if (!decimal.TryParse(peso, System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out var valor)
                || valor <= 0 || valor > ReglasBodegaCentral.MaximoCantidad || decimal.Round(valor,3) != valor)
                throw new InvalidOperationException("Contenido real inválido. Usa punto decimal.");
            total += valor;
        }
        if (total > MaximoCantidad) throw new InvalidOperationException("Contenido fuera de rango.");
        return total;
    }

    public static decimal ConvertirAUnidadBase(decimal cantidadPresentacion, decimal factorConversion)
    {
        if (cantidadPresentacion <= 0m || cantidadPresentacion > MaximoCantidad || decimal.Round(cantidadPresentacion, 3) != cantidadPresentacion)
            throw new InvalidOperationException("La cantidad debe ser mayor a cero con hasta tres decimales.");
        if (factorConversion <= 0m || factorConversion > 1_000_000m || decimal.Round(factorConversion, 4) != factorConversion)
            throw new InvalidOperationException("El factor de conversión del empaque debe ser mayor a cero con hasta cuatro decimales.");
        var baseQty = decimal.Round(cantidadPresentacion * factorConversion, 3, MidpointRounding.AwayFromZero);
        if (baseQty <= 0m || baseQty > MaximoCantidad)
            throw new InvalidOperationException("La cantidad convertida a unidad base está fuera del rango permitido.");
        return baseQty;
    }

    public static decimal CalcularCostoUnitarioBase(decimal costoPresentacion, decimal factorConversion)
    {
        if (costoPresentacion < 0m || costoPresentacion > MaximoMonto)
            throw new InvalidOperationException("El costo por presentación no puede ser negativo.");
        if (factorConversion <= 0m)
            throw new InvalidOperationException("El factor de conversión debe ser mayor a cero.");
        return decimal.Round(costoPresentacion / factorConversion, 6, MidpointRounding.AwayFromZero);
    }

    public static string FormatearTrazabilidadEmpaque(string? presentacionNombre, decimal? cantidadPresentacion, decimal? factorConversion, string unidadBase)
    {
        if (string.IsNullOrWhiteSpace(presentacionNombre) || !cantidadPresentacion.HasValue || !factorConversion.HasValue || factorConversion.Value <= 0m)
            return "";
        return $"{cantidadPresentacion.Value:0.###} {presentacionNombre.Trim()} (×{factorConversion.Value:0.####} {unidadBase})";
    }

    public static IReadOnlyList<(long LoteId, decimal Descontar)> CalcularDescuentoExcedenteLotesFefo(
        decimal existenciaResultante,
        IReadOnlyList<(long LoteId, decimal CantidadDisponible)> lotesOrdenadosFefo)
    {
        if (lotesOrdenadosFefo.Count == 0) return [];
        var totalLotes = lotesOrdenadosFefo.Sum(l => Math.Max(0m, l.CantidadDisponible));
        var excedente = decimal.Round(totalLotes - Math.Max(0m, existenciaResultante), 3, MidpointRounding.AwayFromZero);
        if (excedente <= 0m) return [];

        var resultado = new List<(long LoteId, decimal Descontar)>();
        var restante = excedente;
        foreach (var (loteId, disponible) in lotesOrdenadosFefo)
        {
            if (restante <= 0m) break;
            if (disponible <= 0m) continue;
            var descontar = Math.Min(restante, disponible);
            resultado.Add((loteId, descontar));
            restante = decimal.Round(restante - descontar, 3, MidpointRounding.AwayFromZero);
        }
        return resultado;
    }

    public static IReadOnlyList<(long LoteId, decimal Restaurar)> CalcularRestauracionLotesAlRevertir(
        decimal cantidadARestaurar,
        IReadOnlyList<(long LoteId, decimal CantidadDisponible, decimal CantidadInicial)> lotesCandidatos)
    {
        if (cantidadARestaurar <= 0m || lotesCandidatos.Count == 0) return [];
        var resultado = new List<(long LoteId, decimal Restaurar)>();
        var restante = decimal.Round(cantidadARestaurar, 3, MidpointRounding.AwayFromZero);
        foreach (var (loteId, disponible, inicial) in lotesCandidatos)
        {
            if (restante <= 0m) break;
            var capacidad = Math.Max(0m, decimal.Round(inicial - disponible, 3, MidpointRounding.AwayFromZero));
            if (capacidad <= 0m) continue;
            var restaurar = Math.Min(restante, capacidad);
            resultado.Add((loteId, restaurar));
            restante = decimal.Round(restante - restaurar, 3, MidpointRounding.AwayFromZero);
        }
        return resultado;
    }

    public static decimal CalcularPendienteItemTraslado(
        decimal cantidadEnviada,
        decimal cantidadRecibidaAcumulada,
        decimal cantidadDanadaAcumulada,
        decimal cantidadFaltanteResueltaDefinitiva) =>
        Math.Max(0m, decimal.Round(
            cantidadEnviada - cantidadRecibidaAcumulada - cantidadDanadaAcumulada - cantidadFaltanteResueltaDefinitiva,
            3, MidpointRounding.AwayFromZero));

    public static string FormatearFolioIncrementalPedido(long numero) =>
        $"PED-{Math.Max(1L, numero):D4}";

    public static bool PedidoEsEditableAntesDeAprobacion(string? estado) =>
        estado is "Solicitado" or "EnRevision";

    public static void ValidarEdicionPedido(string estadoActual, string sucursalPedido, ActorInventario actor)
    {
        if (actor.PedidoDesdePos || actor.Rol is "admin" or "encargado" or "abastecimiento")
        {
            if (string.IsNullOrWhiteSpace(actor.SucursalId) || !string.Equals(actor.SucursalId, sucursalPedido, StringComparison.Ordinal))
                throw new UnauthorizedAccessException("Solo puedes editar pedidos de tu sucursal.");
        }
        else if (actor.Rol != "superadmin")
        {
            throw new UnauthorizedAccessException("No tienes permiso para editar pedidos de sucursal.");
        }

        if (!PedidoEsEditableAntesDeAprobacion(estadoActual))
            throw new InvalidOperationException("Solo se pueden editar pedidos que aún no han sido aprobados por Bodega central.");
    }
}

