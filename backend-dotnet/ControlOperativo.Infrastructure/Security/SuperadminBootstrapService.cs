using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace ControlOperativo.Infrastructure.Security;

public sealed class SuperadminBootstrapService(ControlOperativoDbContext db, IConfiguration configuration)
    : ISuperadminBootstrapService
{
    private const string Username = "superadmin";
    private string BootstrapToken => configuration["SUPERADMIN_BOOTSTRAP_TOKEN"] ?? string.Empty;
    private bool IsConfigured => Encoding.UTF8.GetByteCount(BootstrapToken) >= 32;

    public async Task<bool> PuedeCrearAsync(CancellationToken cancellationToken)
    {
        if (!IsConfigured) return false;
        return !await db.Usuarios.AsNoTracking().AnyAsync(x => x.Role == "superadmin", cancellationToken);
    }

    public async Task<SuperadminBootstrapResult> CrearAsync(string token, string password, CancellationToken cancellationToken)
    {
        if (!IsConfigured) return SuperadminBootstrapResult.Disabled;
        if (!TokenValido(token)) return SuperadminBootstrapResult.InvalidToken;
        if (string.IsNullOrWhiteSpace(password) || password.Length < 10 || password.Length > 256)
            return SuperadminBootstrapResult.InvalidPassword;

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync("LOCK TABLE usuarios IN EXCLUSIVE MODE", cancellationToken);

        if (await db.Usuarios.AnyAsync(x => x.Role == "superadmin", cancellationToken))
            return SuperadminBootstrapResult.AlreadyExists;
        if (await db.Usuarios.AnyAsync(x => x.Username.ToLower() == Username, cancellationToken))
            return SuperadminBootstrapResult.UsernameTaken;

        var now = DateTime.UtcNow;
        var user = new UsuarioCuenta
        {
            Uid = Guid.NewGuid().ToString(),
            Username = Username,
            Role = "superadmin",
            SucursalId = null,
            Disabled = false,
            PasswordHash = PasswordHashService.Hash(password),
            MustChangePassword = false,
            PasswordChangedAt = now,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.Usuarios.Add(user);
        db.AuditoriaUsuarios.Add(new UsuarioAuditoria
        {
            UsuarioUid = user.Uid,
            ActorUid = null,
            Accion = "superadmin_bootstrap",
            Detalle = JsonSerializer.Serialize(new { origen = "configuracion_inicial_protegida" })
        });

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return SuperadminBootstrapResult.Created;
    }

    private bool TokenValido(string supplied)
    {
        var expectedBytes = Encoding.UTF8.GetBytes(BootstrapToken);
        var suppliedBytes = Encoding.UTF8.GetBytes(supplied ?? string.Empty);
        return expectedBytes.Length == suppliedBytes.Length
            && CryptographicOperations.FixedTimeEquals(expectedBytes, suppliedBytes);
    }
}
