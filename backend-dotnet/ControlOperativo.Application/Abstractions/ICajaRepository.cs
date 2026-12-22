namespace ControlOperativo.Application.Abstractions;

public sealed record TurnoCajaOpcion(string Id,string Nombre,int Orden);
public sealed record CajaFisicaOpcion(string Id,string Nombre,string? Terminal,string SucursalId,string SucursalNombre,bool Disponible=true,string? EntregaAnteriorA=null,DateTime? EntregaAnteriorAt=null);
public sealed record AperturaCajaItem(string Id,DateOnly Fecha,string SucursalId,string SucursalNombre,string TurnoId,string TurnoNombre,
    string UsuarioUid,string Username,DateTime InicioAt,decimal EfectivoInicial,int Movimientos,string? CajaNombre=null,string ArqueoAperturaJson="[]");
public sealed record EstadoCaja(string? AperturaId,DateOnly? Fecha,string? Turno,DateTime? InicioAt,decimal EfectivoInicial,decimal Salidas,int Movimientos);
public sealed record AbrirCajaSolicitud(DateOnly Fecha,string SucursalId,string TurnoId,decimal EfectivoInicial,
    string? CajaId=null,IReadOnlyList<ControlOperativo.Domain.Entities.DenominacionEfectivo>? Denominaciones=null,bool ConfirmoArqueo=false);
public sealed record CerrarCajaSolicitud(string AperturaId,decimal DejaEnCaja,decimal TotalFel,bool ConfirmoCompras,bool ConfirmoGastos,decimal? EfectivoContado=null,IReadOnlyList<ControlOperativo.Domain.Entities.DenominacionEfectivo>? Denominaciones=null);
public sealed record CierreCajaItem(string Id,DateOnly Fecha,string SucursalNombre,string TurnoNombre,string Username,string Estado,decimal TotalGeneral,
    decimal EfectivoVentas,decimal TarjetaVentas,decimal PedidosYaVentas,decimal EfectivoEsperado,decimal? EfectivoLiquidar,DateTime? CierreAt,
    decimal? DiferenciaCaja = null,string SucursalId = "");
public sealed record CierreEventoItem(string Accion,string Actor,string DetalleJson,DateTime At);
public sealed record SolicitudCierreItem(string Id,string CierreId,string Motivo,string Estado,string SolicitadoPor,DateTime SolicitadoAt,string ComentarioRespuesta);
public sealed record CompraCierreItem(string Id,string Proveedor,string Documento,string Tipo,decimal Total,IReadOnlyList<CompraLineaCierreItem> Items);
public sealed record CompraLineaCierreItem(string Producto,decimal Cantidad,decimal Precio,decimal Subtotal);
public sealed record PagoCierreItem(string Id,decimal Monto,string FormaPago,string Concepto,DateTime At,bool DelCuadre);
public sealed record CierreDetalle(CierreCajaItem Resumen,string SucursalId,string CajeroUid,string ArqueoJson,string CierreJson,string GastosJson,string TotalesJson,
    string Comentario,decimal EfectivoInicial,DateTime? InicioAt,string? SistemaRegistradoPor,DateTime? SistemaRegistradoAt,
    IReadOnlyList<CompraCierreItem> Compras,IReadOnlyList<PagoCierreItem> Pagos,IReadOnlyList<CierreEventoItem> Eventos,
    IReadOnlyList<SolicitudCierreItem> Solicitudes,DateOnly? FechaSiguienteApertura,decimal? FondoSiguienteApertura,string ArqueoAperturaJson="[]",string? CajaNombre=null);
public sealed record RegistrarSistemaCierreSolicitud(string CierreId,decimal Efectivo,decimal Tarjeta,decimal PedidosYa,string Comentario);
public sealed record TicketCierreItem(long Numero, DateTime FechaVentaUtc, string FormaPago, decimal Total);
public sealed record ComparacionVentasCierre(string FormaPago, decimal TotalTickets, decimal TotalCierre)
{
    public decimal Diferencia => TotalCierre - TotalTickets;
}
public sealed record ConciliacionVentasCierre(string CierreId, DateOnly FechaTurno, DateTime? RevisadoAt,
    IReadOnlyList<ComparacionVentasCierre> FormasPago, IReadOnlyList<TicketCierreItem> Tickets,
    int TotalTickets, int Pagina, int TotalPaginas);
public sealed record SolicitarCorreccionCierre(string CierreId,string Motivo);
public sealed record ResolverCorreccionCierre(string CierreId,string SolicitudId,bool Aprobar,string Comentario);
public sealed record CorregirDatosCierre(string CierreId,decimal DejaEnCaja,decimal TotalFel);

public interface ICajaRepository
{
    Task<IReadOnlyList<TurnoCajaOpcion>> TurnosAsync(CancellationToken ct);
    Task<IReadOnlyList<CajaFisicaOpcion>> CajasAsync(string sucursalId,CancellationToken ct);
    Task<IReadOnlyList<ControlOperativo.Domain.Entities.DenominacionEfectivo>> DenominacionesAsync(CancellationToken ct);
    Task GuardarDenominacionesAsync(IReadOnlyList<ControlOperativo.Domain.Entities.DenominacionEfectivo> denominaciones,string uid,string username,string role,string? ip,CancellationToken ct);
    Task<string> CrearCajaAsync(string sucursalId,string nombre,string? terminal,string uid,string username,string role,string? ip,CancellationToken ct);
    Task<AperturaCajaItem?> AperturaActivaAsync(string uid,CancellationToken ct);
    Task<IReadOnlyList<AperturaCajaItem>> AbiertasAsync(string sucursalId,CancellationToken ct);
    Task<EstadoCaja> EstadoAsync(string sucursalId,bool administrativo,CancellationToken ct,string? usuarioUid=null);
    Task<decimal?> FondoAnteriorAsync(string sucursalId,string usuarioUid,CancellationToken ct);
    Task<string> AbrirAsync(AbrirCajaSolicitud solicitud,string uid,string username,string rol,string? ip,CancellationToken ct);
    Task AnularAsync(string id,string motivo,string uid,string username,string rol,string? ip,CancellationToken ct);
    Task<CierreCajaItem> CerrarAsync(CerrarCajaSolicitud solicitud,string uid,string username,string email,string rol,string? ip,CancellationToken ct);
    Task<IReadOnlyList<CierreCajaItem>> CierresAsync(string sucursalId,DateOnly? desde,DateOnly? hasta,CancellationToken ct);
    Task<IReadOnlyList<CierreCajaItem>> MisCierresAsync(string uid,CancellationToken ct);
    Task<CierreDetalle?> CierreDetalleAsync(string id,CancellationToken ct);
    Task<ConciliacionVentasCierre?> ConciliarVentasCierreAsync(string id, string sucursalId, int pagina, CancellationToken ct);
    Task RegistrarSistemaAsync(RegistrarSistemaCierreSolicitud solicitud,string uid,string username,string role,string? ip,CancellationToken ct);
    Task SolicitarCorreccionAsync(SolicitarCorreccionCierre solicitud,string uid,string username,string role,string? ip,CancellationToken ct);
    Task ResolverCorreccionAsync(ResolverCorreccionCierre solicitud,string uid,string username,string role,string? ip,CancellationToken ct);
    Task CorregirCierreAsync(CorregirDatosCierre solicitud,string uid,string username,string role,string? ip,CancellationToken ct);
}

public sealed class GestionarCaja(ICajaRepository repository)
{
    public Task<IReadOnlyList<TurnoCajaOpcion>> TurnosAsync(CancellationToken ct)=>repository.TurnosAsync(ct);
    public Task<IReadOnlyList<CajaFisicaOpcion>> CajasAsync(string branch,CancellationToken ct)=>repository.CajasAsync(branch,ct);
    public Task<IReadOnlyList<ControlOperativo.Domain.Entities.DenominacionEfectivo>> DenominacionesAsync(CancellationToken ct)=>repository.DenominacionesAsync(ct);
    public Task GuardarDenominacionesAsync(IReadOnlyList<ControlOperativo.Domain.Entities.DenominacionEfectivo> denominations,string uid,string username,string role,string? ip,CancellationToken ct)=>repository.GuardarDenominacionesAsync(denominations,uid,username,role,ip,ct);
    public Task<string> CrearCajaAsync(string branch,string name,string? terminal,string uid,string username,string role,string? ip,CancellationToken ct)=>repository.CrearCajaAsync(branch,name,terminal,uid,username,role,ip,ct);
    public Task<AperturaCajaItem?> AperturaActivaAsync(string uid,CancellationToken ct)=>repository.AperturaActivaAsync(uid,ct);
    public Task<IReadOnlyList<AperturaCajaItem>> AbiertasAsync(string branch,CancellationToken ct)=>repository.AbiertasAsync(branch,ct);
    public Task<EstadoCaja> EstadoAsync(string branch,bool administrative,CancellationToken ct,string? usuarioUid=null)=>repository.EstadoAsync(branch,administrative,ct,usuarioUid);
    public Task<decimal?> FondoAnteriorAsync(string branch,string usuarioUid,CancellationToken ct)=>repository.FondoAnteriorAsync(branch,usuarioUid,ct);
    public Task<string> AbrirAsync(AbrirCajaSolicitud solicitud,string uid,string username,string rol,string? ip,CancellationToken ct)=>repository.AbrirAsync(solicitud,uid,username,rol,ip,ct);
    public Task AnularAsync(string id,string motivo,string uid,string username,string rol,string? ip,CancellationToken ct)=>repository.AnularAsync(id,motivo,uid,username,rol,ip,ct);
    public Task<CierreCajaItem> CerrarAsync(CerrarCajaSolicitud solicitud,string uid,string username,string email,string rol,string? ip,CancellationToken ct)=>repository.CerrarAsync(solicitud,uid,username,email,rol,ip,ct);
    public Task<IReadOnlyList<CierreCajaItem>> CierresAsync(string branch,DateOnly? desde,DateOnly? hasta,CancellationToken ct)=>repository.CierresAsync(branch,desde,hasta,ct);
    public Task<IReadOnlyList<CierreCajaItem>> MisCierresAsync(string uid,CancellationToken ct)=>repository.MisCierresAsync(uid,ct);
    public Task<CierreDetalle?> CierreDetalleAsync(string id,CancellationToken ct)=>repository.CierreDetalleAsync(id,ct);
    public Task<ConciliacionVentasCierre?> ConciliarVentasCierreAsync(string id, string sucursalId, int pagina, CancellationToken ct) =>
        repository.ConciliarVentasCierreAsync(id, sucursalId, pagina, ct);
    public Task RegistrarSistemaAsync(RegistrarSistemaCierreSolicitud solicitud,string uid,string username,string role,string? ip,CancellationToken ct)=>repository.RegistrarSistemaAsync(solicitud,uid,username,role,ip,ct);
    public Task SolicitarCorreccionAsync(SolicitarCorreccionCierre solicitud,string uid,string username,string role,string? ip,CancellationToken ct)=>repository.SolicitarCorreccionAsync(solicitud,uid,username,role,ip,ct);
    public Task ResolverCorreccionAsync(ResolverCorreccionCierre solicitud,string uid,string username,string role,string? ip,CancellationToken ct)=>repository.ResolverCorreccionAsync(solicitud,uid,username,role,ip,ct);
    public Task CorregirCierreAsync(CorregirDatosCierre solicitud,string uid,string username,string role,string? ip,CancellationToken ct)=>repository.CorregirCierreAsync(solicitud,uid,username,role,ip,ct);
}
