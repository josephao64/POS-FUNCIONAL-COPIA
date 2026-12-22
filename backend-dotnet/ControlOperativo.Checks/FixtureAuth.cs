using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

// Autenticación exclusiva del servidor de pruebas en loopback.
sealed class FixtureAuth(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        // Encabezados para pruebas automatizadas; cookies para revisar a mano en el navegador.
        string Value(string header, string cookie, string fallback) =>
            Request.Headers[header].FirstOrDefault() ?? Request.Cookies[cookie] ?? fallback;
        var role = Value("X-Fixture-Role", "fixture-role", "superadmin");
        if (role == "anonymous") return Task.FromResult(AuthenticateResult.NoResult());
        var uid = Value("X-Fixture-Uid", "fixture-uid", $"fixture-{role}");
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new(ClaimTypes.Role, role), new(ClaimTypes.NameIdentifier, uid),
            new(ClaimTypes.Name, Value("X-Fixture-Uid", "fixture-uid", "Prueba local")), new("sucursal_id", Value("X-Fixture-Sucursal", "fixture-sucursal", "s1"))], Scheme.Name));
        return Task.FromResult(AuthenticateResult.Success(new(principal, Scheme.Name)));
    }
}
