using System.Security.Claims;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Web.Controllers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization;

public static class DashboardPreferencesChecks
{
    public static async Task RunAsync()
    {
        var defaults = DashboardPreferencePolicy.Defaults("operacion");
        Assert(defaults.VisibleWidgets.Count == 8 && defaults.VisibleLimit == 8, "Defaults dashboard operación");
        Assert(DashboardPreferencePolicy.Defaults("bodega").VisibleWidgets.Count == 10, "Defaults dashboard bodega");

        var normalized = DashboardPreferencePolicy.Normalize("operacion", new SaveDashboardPreference("operacion", 6,
            ["stock-empty", "stock-empty", "no-autorizado"], ["pos-incidents", "pos-incidents", "missing"]));
        Assert(normalized.VisibleLimit == 8, "Límite de tarjetas normalizado");
        Assert(normalized.VisibleWidgets.SequenceEqual(["stock-empty"], StringComparer.Ordinal), "Widgets desconocidos y duplicados eliminados");
        Assert(normalized.WidgetOrder.Count == defaults.WidgetOrder.Count && normalized.WidgetOrder[0] == "pos-incidents",
            "Orden permitido y completado con el catálogo");

        var encoded = DashboardPreferencePolicy.Serialize(normalized);
        var parsed = DashboardPreferencePolicy.Parse("operacion", encoded);
        Assert(parsed.VisibleWidgets.SequenceEqual(normalized.VisibleWidgets) && parsed.WidgetOrder.SequenceEqual(normalized.WidgetOrder),
            "Persistencia JSON serializable y recuperable");
        var sizes = DashboardPreferencePolicy.Normalize("bodega", new SaveDashboardPreference("bodega", 8, null, null,
            new Dictionary<string, string> { ["stock-current"] = "wide", ["injected-widget"] = "wide", ["stock-low"] = "huge" }));
        Assert(sizes.WidgetSizes["stock-current"] == "wide" && sizes.WidgetSizes["stock-low"] == "normal"
            && sizes.WidgetSizes.Count == 8, "Tamaños limitados a valores y tarjetas válidos");
        Assert(DashboardPreferencePolicy.Parse("bodega", "{bad json").VisibleWidgets.Count == 10, "JSON corrupto restaura valores por defecto");
        Assert(DashboardPreferencePolicy.Widgets("desconocido").Count == 0, "Dashboard no registrado sin widgets");
        var controllerAuth = typeof(DashboardPreferencesController).GetCustomAttributes(typeof(AuthorizeAttribute), true)
            .Cast<AuthorizeAttribute>().Single();
        Assert(controllerAuth.Roles?.Split(',').ToHashSet(StringComparer.Ordinal).SetEquals(["admin", "superadmin", "inventario"]) == true,
            "Endpoint limita roles habilitados para dashboards");
        Assert(typeof(DashboardPreferencesController).GetMethod(nameof(DashboardPreferencesController.Save))?
            .GetCustomAttributes(typeof(Microsoft.AspNetCore.Mvc.ValidateAntiForgeryTokenAttribute), true).Length == 1,
            "Endpoint de guardado valida antiforgery");
        var migrationPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../backend/db/migrations/065_dashboard_preferencias.sql"));
        var migration = await File.ReadAllTextAsync(migrationPath);
        Assert(migration.Contains("PRIMARY KEY (usuario_uid, dashboard)", StringComparison.Ordinal)
            && migration.Contains("REFERENCES usuarios(uid) ON DELETE CASCADE", StringComparison.Ordinal)
            && migration.Contains("jsonb", StringComparison.Ordinal), "Migración guarda preferencias aisladas por usuario y dashboard");

        var repository = new MemoryRepository();
        var handler = new SaveDashboardPreferenceHandler(repository);
        var controller = new DashboardPreferencesController(handler);
        controller.ControllerContext = Context("admin", "u-admin");
        var accepted = await controller.Save(new SaveDashboardPreference("operacion", 8, ["sales-today"], null), default);
        Assert(accepted is OkObjectResult && repository.Values.ContainsKey(("u-admin", "operacion")), "Admin guarda sus preferencias de operación");
        var forbidden = await controller.Save(new SaveDashboardPreference("bodega", 8, null, null), default);
        Assert(forbidden is ForbidResult && !repository.Values.ContainsKey(("u-admin", "bodega")), "Admin no escribe preferencias del dashboard de Bodega");
        controller.ControllerContext = Context("inventario", "u-bodega");
        var warehouseAllowed = await controller.Save(new SaveDashboardPreference("bodega", 8, ["stock-low"], null), default);
        Assert(warehouseAllowed is OkObjectResult && repository.Values.ContainsKey(("u-bodega", "bodega")), "Inventario guarda preferencias de su dashboard");

        var other = new GetDashboardPreference(repository);
        Assert((await other.ExecuteAsync("u-admin", "operacion", default)).VisibleWidgets.SequenceEqual(["sales-today"], StringComparer.Ordinal),
            "Preferencias leídas por usuario propietario");
        Assert((await other.ExecuteAsync("u-otro", "operacion", default)).VisibleWidgets.Count == defaults.VisibleWidgets.Count,
            "Preferencias independientes entre usuarios");
        Console.WriteLine("DashboardPreferencesChecks: OK");
    }

    public static async Task RunPostgresAsync(string connection)
    {
        var connectionInfo = new Npgsql.NpgsqlConnectionStringBuilder(connection);
        if (connectionInfo.Host is not ("localhost" or "127.0.0.1")
            || connectionInfo.Database?.EndsWith("_bodega_test", StringComparison.Ordinal) != true)
            throw new InvalidOperationException("Solo se permite una base local terminada en _bodega_test.");
        var options = new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<ControlOperativo.Infrastructure.Persistence.ControlOperativoDbContext>()
            .UseNpgsql(connection).Options;
        await using var db = new ControlOperativo.Infrastructure.Persistence.ControlOperativoDbContext(options);
        var repository = new ControlOperativo.Infrastructure.Persistence.DashboardPreferencesRepository(db);
        var first = DashboardPreferencePolicy.Serialize(DashboardPreferencePolicy.Normalize("operacion",
            new SaveDashboardPreference("operacion", 4, ["stock-empty"], null)));
        await repository.GuardarAsync("u-sup", "operacion", first, default);
        var second = DashboardPreferencePolicy.Serialize(DashboardPreferencePolicy.Normalize("operacion",
            new SaveDashboardPreference("operacion", 8, ["sales-today"], null)));
        await repository.GuardarAsync("u-sup", "operacion", second, default);
        var stored = await repository.ObtenerAsync("u-sup", "operacion", default);
        var isolated = await repository.ObtenerAsync("u-bod", "operacion", default);
        Assert(stored is not null && System.Text.Json.Nodes.JsonNode.DeepEquals(
            System.Text.Json.Nodes.JsonNode.Parse(stored), System.Text.Json.Nodes.JsonNode.Parse(second))
            && isolated is null, "PostgreSQL upserta por usuario/dashboard y separa cuentas");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM dashboard_preferencias WHERE usuario_uid = {"u-sup"} AND dashboard = {"operacion"}");
    }

    private static ControllerContext Context(string role, string uid)
    {
        var user = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(ClaimTypes.Role, role), new Claim(ClaimTypes.NameIdentifier, uid)
        ], "checks"));
        return new ControllerContext { HttpContext = new DefaultHttpContext { User = user } };
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException($"Fallo DashboardPreferencesChecks: {message}");
    }

    private sealed class MemoryRepository : IDashboardPreferencesRepository
    {
        public Dictionary<(string User, string Dashboard), string> Values { get; } = [];
        public Task<string?> ObtenerAsync(string usuarioUid, string dashboard, CancellationToken ct) =>
            Task.FromResult(Values.GetValueOrDefault((usuarioUid, dashboard)));
        public Task GuardarAsync(string usuarioUid, string dashboard, string configuracionJson, CancellationToken ct)
        {
            Values[(usuarioUid, dashboard)] = configuracionJson;
            return Task.CompletedTask;
        }
    }
}
