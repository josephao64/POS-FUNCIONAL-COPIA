namespace ControlOperativo.Application.Abstractions;

public sealed record ComplementoCatalogo(string Id, string Nombre, string Unidad, bool Disponible, bool Vinculado);
public sealed record ComplementosProducto(string Id, string Nombre, IReadOnlyList<ComplementoCatalogo> Opciones);

public interface IComplementosRepository
{
    Task<ComplementosProducto?> ObtenerAsync(string id, CancellationToken ct);
    Task<bool> GuardarAsync(string id, IReadOnlyList<string> opciones, string actor, string usuario, string? ip, CancellationToken ct);
}
