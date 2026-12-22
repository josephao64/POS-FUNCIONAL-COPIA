namespace ControlOperativo.Application.Abstractions;

public sealed record CompraLineaDatos(
    string ProductoId,
    decimal Cantidad,
    decimal PrecioUnitario,
    string? CodigoLote = null,
    DateOnly? FechaVencimiento = null,
    long? PresentacionId = null,
    string? PresentacionNombre = null,
    decimal? CantidadPresentacion = null,
    decimal? FactorConversion = null,
    string? ContenidoReal = null,
    bool ContenidoVariable = false);
public sealed record NuevaCompraDatos(string SucursalId,string? ProveedorId,string Documento,DateOnly Fecha,string Tipo,
    string? FormaPago,string Observaciones,IReadOnlyList<CompraLineaDatos> Items,string? AperturaId=null,string? ProveedorNombre=null,string? EditId=null,string ArchivoUrl="",string? FormaPagoDetalle=null,
    string? EmpresaCompradora=null,DateOnly? VencimientoCreditoManual=null,bool RecepcionPendiente=false,string? OperacionId=null);
public sealed record CompraLineaResumen(string Producto,string Unidad,decimal Cantidad,decimal PrecioUnitario,decimal Subtotal);
public sealed record CompraDocumento(string Id, string SucursalId, string ProveedorId, string Proveedor, string Documento,
    DateOnly Fecha, string Tipo, string? FormaPago, string Observaciones, string ArchivoUrl, decimal Total, decimal Pagado,
    DateOnly? Vencimiento, bool Editable, IReadOnlyList<CompraDocumentoLinea> Items,
    string Estado = "Activa", DateTime? AnuladaAt = null, string AnuladaPor = "", string AnuladaMotivo = "", bool Anulable = false);
public sealed record CompraDocumentoLinea(string Nombre, CompraLineaDatos Datos);
public sealed record CompraDuplicadoResumen(string Id, string SucursalId, string Proveedor, string Documento, DateOnly Fecha,
    string Tipo, string? FormaPago, decimal Total, DateTime CreatedAt, int Lineas);
public sealed record CompraResumen(string Id,string SucursalId,string Proveedor,string Documento,DateOnly Fecha,string Tipo,
    string? FormaPago,decimal Total,int Lineas,IReadOnlyList<CompraLineaResumen> Items,string ArchivoUrl="",
    string Estado="Activa",DateTime? AnuladaAt=null,string AnuladaPor="",string AnuladaMotivo="",bool Editable=false,bool Anulable=false);
public sealed record GastoMovimientoResumen(DateOnly Fecha,string SucursalId,string Tipo,string Beneficiario,string Descripcion,decimal Monto,string Origen,DateTime Creado,string ArchivoUrl="");
public sealed record ComprasGastosResumen(decimal Compras,decimal Gastos,int ComprasCount,int GastosCount,int GastosIncompletos,
    IReadOnlyList<CompraResumen> Movimientos,IReadOnlyList<GastoMovimientoResumen> GastosRecientes);

public interface IComprasRepository
{
    Task<IReadOnlyList<CompraResumen>> ListarAsync(string branch,CancellationToken ct);
    Task<ComprasGastosResumen> ResumenComprasGastosAsync(string branch,DateOnly desde,DateOnly hasta,string? buscar,string tipoMovimiento,CancellationToken ct);
    Task<string> CrearAsync(NuevaCompraDatos data,string uid,string name,string role,string? actorBranch,string? ip,CancellationToken ct);
    Task<IReadOnlyList<CompraDuplicadoResumen>> BuscarPosiblesDuplicadosAsync(string sucursalId,string? proveedorId,string? proveedorNombre,DateOnly fecha,decimal total,string? excludeId,CancellationToken ct)
        => Task.FromResult<IReadOnlyList<CompraDuplicadoResumen>>([]);
    Task AnularAsync(string id,string motivo,string uid,string name,string role,string? actorBranch,string? ip,CancellationToken ct)
        => throw new NotSupportedException();
    Task<CompraDocumento?> DocumentoAsync(string id, string sucursal, CancellationToken ct) => throw new NotSupportedException();
    Task EditarDocumentoAsync(string id, NuevaCompraDatos data, string uid, string name, string role, string? actorBranch, string? ip, CancellationToken ct) => throw new NotSupportedException();
}

public sealed class GestionarCompras(IComprasRepository repository)
{
    public Task<IReadOnlyList<CompraResumen>> ListarAsync(string branch,CancellationToken ct)=>repository.ListarAsync(branch,ct);
    public Task<ComprasGastosResumen> ResumenComprasGastosAsync(string branch,DateOnly desde,DateOnly hasta,string? buscar,string tipoMovimiento,CancellationToken ct)=>repository.ResumenComprasGastosAsync(branch,desde,hasta,buscar,tipoMovimiento,ct);
    public Task<string> CrearAsync(NuevaCompraDatos data,string uid,string name,string role,string? actorBranch,string? ip,CancellationToken ct)=>repository.CrearAsync(data,uid,name,role,actorBranch,ip,ct);
    public Task<IReadOnlyList<CompraDuplicadoResumen>> BuscarPosiblesDuplicadosAsync(string sucursalId,string? proveedorId,string? proveedorNombre,DateOnly fecha,decimal total,string? excludeId,CancellationToken ct)=>repository.BuscarPosiblesDuplicadosAsync(sucursalId,proveedorId,proveedorNombre,fecha,total,excludeId,ct);
    public Task AnularAsync(string id,string motivo,string uid,string name,string role,string? actorBranch,string? ip,CancellationToken ct)=>repository.AnularAsync(id,motivo,uid,name,role,actorBranch,ip,ct);
    public Task<CompraDocumento?> DocumentoAsync(string id, string sucursal, CancellationToken ct) => repository.DocumentoAsync(id, sucursal, ct);
    public Task EditarDocumentoAsync(string id, NuevaCompraDatos data, string uid, string name, string role, string? actorBranch, string? ip, CancellationToken ct) =>
        repository.EditarDocumentoAsync(id, data, uid, name, role, actorBranch, ip, ct);
}
