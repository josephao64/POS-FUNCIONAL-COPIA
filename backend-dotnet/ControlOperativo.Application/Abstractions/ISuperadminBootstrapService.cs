namespace ControlOperativo.Application.Abstractions;

public enum SuperadminBootstrapResult
{
    Created,
    Disabled,
    InvalidToken,
    AlreadyExists,
    UsernameTaken,
    InvalidPassword
}

public interface ISuperadminBootstrapService
{
    Task<bool> PuedeCrearAsync(CancellationToken cancellationToken);
    Task<SuperadminBootstrapResult> CrearAsync(string token, string password, CancellationToken cancellationToken);
}
