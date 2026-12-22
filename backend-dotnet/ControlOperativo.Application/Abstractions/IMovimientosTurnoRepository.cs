namespace ControlOperativo.Application.Abstractions;

public sealed record MovimientoTurnoPago(string Categoria,string Descripcion,decimal Monto,string Referencia);
public sealed record MovimientoTurnoGasto(string TipoId,string? BeneficiarioId,string Beneficiario,string FormaPago,decimal Monto,
    string Descripcion,string Referencia,string Observacion,string? EditId=null,string? ProveedorId=null,string? FormaPagoDetalle=null,string ArchivoUrl="");
public sealed record MovimientoTurnoItem(string Id,string Clase,string Fecha,string Titulo,string Detalle,decimal Monto,string FormaPago,string ArchivoUrl="");

public interface IMovimientosTurnoRepository
{
    Task<IReadOnlyList<MovimientoTurnoItem>> ListarAsync(string aperturaId,string uid,CancellationToken ct);
    Task RegistrarPagoAsync(string aperturaId,IReadOnlyList<MovimientoTurnoPago> items,string uid,string username,string role,string? ip,CancellationToken ct);
    Task RegistrarGastoAsync(string aperturaId,MovimientoTurnoGasto gasto,string uid,string username,string role,string? ip,CancellationToken ct);
}

public sealed class GestionarMovimientosTurno(IMovimientosTurnoRepository repository)
{
    public Task<IReadOnlyList<MovimientoTurnoItem>> ListarAsync(string id,string uid,CancellationToken ct)=>repository.ListarAsync(id,uid,ct);
    public Task RegistrarPagoAsync(string id,IReadOnlyList<MovimientoTurnoPago> items,string uid,string username,string role,string? ip,CancellationToken ct)=>repository.RegistrarPagoAsync(id,items,uid,username,role,ip,ct);
    public Task RegistrarGastoAsync(string id,MovimientoTurnoGasto gasto,string uid,string username,string role,string? ip,CancellationToken ct)=>repository.RegistrarGastoAsync(id,gasto,uid,username,role,ip,ct);
}
