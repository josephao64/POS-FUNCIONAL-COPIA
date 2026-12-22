using ControlOperativo.Domain.Entities;
using ControlOperativo.Infrastructure.Persistence;
using ControlOperativo.Infrastructure.Security;
using ControlOperativo.Web.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

internal static class SsoChecks
{
    private static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception("Fallo SSO: " + name);
        Console.WriteLine("OK: SSO: " + name);
    }

    public static void RunUnit()
    {
        foreach (var (enabled, authority, client, secret, expected) in new[]
        {
            (false, "https://a", "c", "s", false), (true, "", "c", "s", false), (true, "https://a", "", "s", false),
            (true, "https://a", "c", "", false), (true, "https://a", "c", "s", true)
        })
            Check(new SsoOptions { Enabled = enabled, Authority = authority, ClientId = client, ClientSecret = secret }.IsConfigured == expected,
                $"IsConfigured con Enabled={enabled}, Authority='{authority}', ClientId='{client}', Secret='{secret}' es {expected}");

        Check(Scheme(new Dictionary<string, string?>()) is null, "sin configuración no se registra el proveedor OIDC");
        Check(Scheme(new() { ["Sso:Enabled"] = "true", ["Sso:Authority"] = "https://sso.example.test/realms/sistemi", ["Sso:ClientId"] = "restaurante" }) is null,
            "sin secreto tampoco se registra");
        Check(Scheme(new()
        {
            ["Sso:Enabled"] = "true", ["Sso:Authority"] = "https://sso.example.test/realms/sistemi",
            ["Sso:ClientId"] = "restaurante", ["Sso:ClientSecret"] = "secreto"
        }) is not null, "con configuración completa se registra el proveedor OIDC");

        Check(SsoAdminService.EsRolAdministrativo("admin") && SsoAdminService.EsRolAdministrativo("superadmin"), "admin y superadmin son administrativos");
        foreach (var role in new[] { "viewer", "cocina", "encargado", "produccion", "inventario", "abastecimiento", null })
            Check(!SsoAdminService.EsRolAdministrativo(role), $"el rol '{role}' no entra por SSO");
    }

    private static AuthenticationScheme? Scheme(Dictionary<string, string?> values)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var services = new ServiceCollection().AddLogging().AddAuthentication().Services;
        services.AddAdminSso(configuration);
        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IAuthenticationSchemeProvider>().GetSchemeAsync(SsoOptions.Scheme).GetAwaiter().GetResult();
    }

    public static async Task RunPostgresAsync(string connection)
    {
        var options = new DbContextOptionsBuilder<ControlOperativoDbContext>().UseNpgsql(connection).Options;
        var now = DateTime.UtcNow;
        UsuarioCuenta User(string name, string role, Action<UsuarioCuenta>? tweak = null)
        {
            var u = new UsuarioCuenta
            {
                Uid = "sso-" + name, Username = name, Role = role, SucursalId = role == "superadmin" ? null : "que-taco-1",
                CreatedAt = now, UpdatedAt = now
            };
            tweak?.Invoke(u);
            return u;
        }
        await using (var seed = new ControlOperativoDbContext(options))
        {
            seed.Usuarios.AddRange(
                User("Ana.Admin", "admin", u => { u.Email = "ana@example.test"; u.EmailLower = "ana@example.test"; }),
                User("root", "superadmin"),
                User("cajero.sso", "viewer"),
                User("encargada.sso", "encargado"),
                User("admin.off", "admin", u => u.Disabled = true),
                User("admin.bloq", "admin", u => u.LockedUntil = now.AddMinutes(10)),
                User("admin.clave", "admin", u => u.MustChangePassword = true));
            await seed.SaveChangesAsync();
        }

        async Task<SsoAdminResultado> Find(string? user, string? email = null, bool verified = false)
        {
            await using var db = new ControlOperativoDbContext(options);
            return await new SsoAdminService(db).BuscarAdministradorAsync(user, email, verified, default);
        }

        var ana = await Find("ana.admin");
        Check(ana.Estado == SsoAdminEstado.Permitido && ana.Uid == "sso-Ana.Admin", "el nombre de usuario se empareja sin distinguir mayúsculas");
        await using (var db = new ControlOperativoDbContext(options))
        {
            Check((await db.Usuarios.AsNoTracking().SingleAsync(x => x.Uid == "sso-Ana.Admin")).LastLoginAt is not null, "registra el último ingreso");
            Check(await db.AuditoriaUsuarios.AnyAsync(x => x.UsuarioUid == "sso-Ana.Admin" && x.Accion == "login_sso"), "deja constancia del ingreso por SSO");
        }
        Check((await Find("root")).Estado == SsoAdminEstado.Permitido, "un superadmin entra");
        Check((await Find("otro.nombre", "ana@example.test", true)).Uid == "sso-Ana.Admin", "sin coincidencia de usuario sirve el correo verificado");
        Check((await Find("otro.nombre", "ana@example.test", false)).Estado == SsoAdminEstado.NoEncontrado, "un correo sin verificar no sirve");
        foreach (var user in new[] { "cajero.sso", "encargada.sso", "admin.off", "admin.bloq", "no.existe", "", null })
            Check((await Find(user)).Estado == SsoAdminEstado.NoEncontrado, $"'{user}' no entra por SSO");
        Check((await Find("admin.clave")).Estado == SsoAdminEstado.DebeCambiarContrasena, "con contraseña vencida pide entrar primero con su contraseña");
        await using (var db = new ControlOperativoDbContext(options))
            Check(await db.Usuarios.CountAsync(x => x.Uid.StartsWith("sso-")) == 7, "el SSO nunca crea usuarios");
    }
}
