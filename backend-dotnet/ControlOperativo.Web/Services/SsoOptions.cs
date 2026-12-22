using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;

namespace ControlOperativo.Web.Services;

/// <summary>
/// Inicio de sesión único (SSO) solo para administradores, con un proveedor OpenID Connect (Keycloak). Desactivado por defecto: sin
/// <c>Sso:Enabled=true</c> el sistema funciona exactamente igual que antes. Los usuarios y permisos siguen siendo los de esta aplicación.
/// </summary>
public sealed class SsoOptions
{
    public const string SectionName = "Sso";
    public const string Scheme = "Sso";
    /// <summary>Cookie temporal donde queda el resultado del proveedor hasta que <c>CuentaController.SsoCallback</c> decide si entra.</summary>
    public const string ExternalScheme = "Sso.Externo";

    public bool Enabled { get; set; }
    /// <summary>Dirección del realm, por ejemplo https://sso.sistemi.com.gt/realms/sistemi.</summary>
    public string Authority { get; set; } = string.Empty;
    public string ClientId { get; set; } = string.Empty;
    public string ClientSecret { get; set; } = string.Empty;
    /// <summary>Si se indica, el token debe traer este grupo en la reclamación «groups» (opcional; el usuario local administrador siempre es obligatorio).</summary>
    public string? RequiredGroup { get; set; }

    public bool IsConfigured => Enabled && !string.IsNullOrWhiteSpace(Authority) && !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);
}

public static class SsoExtensions
{
    /// <summary>Registra el proveedor OIDC solo si el SSO está activado y configurado.</summary>
    public static IServiceCollection AddAdminSso(this IServiceCollection services, IConfiguration configuration)
    {
        var options = configuration.GetSection(SsoOptions.SectionName).Get<SsoOptions>() ?? new SsoOptions();
        services.Configure<SsoOptions>(configuration.GetSection(SsoOptions.SectionName));
        if (!options.IsConfigured) return services;

        services.AddAuthentication()
            .AddCookie(SsoOptions.ExternalScheme, o =>
            {
                o.Cookie.Name = "control-operativo-sso-externo";
                o.Cookie.HttpOnly = true;
                o.Cookie.SameSite = SameSiteMode.Lax;
                o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                o.ExpireTimeSpan = TimeSpan.FromMinutes(10);
            })
            .AddOpenIdConnect(SsoOptions.Scheme, "Inicio de sesión único", o =>
            {
                o.Authority = options.Authority;
                o.ClientId = options.ClientId;
                o.ClientSecret = options.ClientSecret;
                o.ResponseType = "code";
                o.UsePkce = true;
                o.SaveTokens = false;
                o.GetClaimsFromUserInfoEndpoint = false;
                o.CallbackPath = "/signin-sso";
                o.SignedOutCallbackPath = "/signout-callback-sso";
                o.SignInScheme = SsoOptions.ExternalScheme;
                o.Scope.Clear();
                foreach (var scope in new[] { "openid", "profile", "email" }) o.Scope.Add(scope);
                o.MapInboundClaims = false;
                o.TokenValidationParameters.NameClaimType = "name";
                o.RequireHttpsMetadata = !(configuration.GetValue<bool?>("Sso:AllowInsecureMetadata") ?? false);
            });
        return services;
    }
}
