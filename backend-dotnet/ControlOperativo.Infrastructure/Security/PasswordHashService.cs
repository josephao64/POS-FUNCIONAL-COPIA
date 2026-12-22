using System.Text.RegularExpressions;
using ControlOperativo.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace ControlOperativo.Infrastructure.Security;

public readonly record struct PasswordVerification(bool Valid, bool NeedsRehash);

/// <summary>
/// Stores new credentials in ASP.NET Identity's versioned PBKDF2 format while
/// accepting existing BCrypt hashes and upgrading them after a successful login.
/// </summary>
public static partial class PasswordHashService
{
    private static readonly PasswordHasher<UsuarioCuenta> Hasher = new(Options.Create(new PasswordHasherOptions
        { CompatibilityMode = PasswordHasherCompatibilityMode.IdentityV3, IterationCount = 210_000 }));

    public static string Hash(string password) => Hasher.HashPassword(new UsuarioCuenta(), password);

    public static PasswordVerification Verify(UsuarioCuenta user, string? password, string? encodedHash)
    {
        if (password is null || string.IsNullOrWhiteSpace(encodedHash)) return default;
        if (encodedHash.StartsWith("$2", StringComparison.Ordinal))
        {
            if (!BcryptFormat().IsMatch(encodedHash)) return default;
            try { return new(BCrypt.Net.BCrypt.Verify(password, encodedHash), true); }
            catch (Exception ex) when (ex is ArgumentException or FormatException or BCrypt.Net.SaltParseException)
            { return default; }
        }

        try
        {
            var result = Hasher.VerifyHashedPassword(user, encodedHash, password);
            return result switch
            {
                PasswordVerificationResult.Success => new(true, false),
                PasswordVerificationResult.SuccessRehashNeeded => new(true, true),
                _ => default
            };
        }
        catch (FormatException) { return default; }
        catch (ArgumentException) { return default; }
    }

    [GeneratedRegex(@"^\$2[aby]\$(0[4-9]|[12][0-9]|3[01])\$[./A-Za-z0-9]{53}$", RegexOptions.CultureInvariant)]
    private static partial Regex BcryptFormat();
}
