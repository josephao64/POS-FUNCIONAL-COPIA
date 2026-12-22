namespace ControlOperativo.Application.Abstractions;

public sealed record MovimientoPago(string Id, DateOnly Fecha, DateTime FechaAt, string SucursalId, string Sucursal,
    string Grupo, string Tipo, string Beneficiario, string Descripcion, string FormaPago, string PagadoPor,
    decimal Monto, string Referencia, string ArchivoUrl, string Observacion, string Origen, string Turno, string RegistradoPor);

public interface IHistorialPagosRepository
{
    Task<IReadOnlyList<MovimientoPago>> ListarAsync(string sucursalId, DateOnly desde, DateOnly hasta, CancellationToken ct);
}

public sealed class GestionarHistorialPagos(IHistorialPagosRepository repository)
{
    public Task<IReadOnlyList<MovimientoPago>> ListarAsync(string sucursal, DateOnly desde, DateOnly hasta, CancellationToken ct) => repository.ListarAsync(sucursal, desde, hasta, ct);
}
