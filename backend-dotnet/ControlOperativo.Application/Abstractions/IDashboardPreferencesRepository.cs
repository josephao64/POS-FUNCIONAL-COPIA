using System.Text.Json;

namespace ControlOperativo.Application.Abstractions;

public sealed record DashboardPreference(string Dashboard, int VisibleLimit, IReadOnlyList<string> VisibleWidgets,
    IReadOnlyList<string> WidgetOrder, IReadOnlyDictionary<string, string> WidgetSizes);

public sealed record SaveDashboardPreference(string Dashboard, int VisibleLimit, IReadOnlyList<string>? VisibleWidgets,
    IReadOnlyList<string>? WidgetOrder, IReadOnlyDictionary<string, string>? WidgetSizes = null);

public interface IDashboardPreferencesRepository
{
    Task<string?> ObtenerAsync(string usuarioUid, string dashboard, CancellationToken ct);
    Task GuardarAsync(string usuarioUid, string dashboard, string configuracionJson, CancellationToken ct);
}

/// <summary>Valida cualquier configuración frente al catálogo permitido del dashboard solicitado.</summary>
public sealed class DashboardPreferencePolicy
{
    private static readonly string[] MainWidgets = ["stock-empty", "stock-low", "supplier-overdue", "supplier-upcoming", "sales-today", "cash-registers", "pos-incidents", "pending-liquidations"];
    private static readonly string[] WarehouseWidgets = ["stock-current", "stock-low", "stock-empty", "movements-today", "transfers", "branch-orders", "internal-credit", "accounts-payable", "warehouse-alerts", "recent-movements"];
    private static readonly string[] WarehouseResizableWidgets = ["stock-current", "stock-low", "stock-empty", "movements-today", "transfers", "branch-orders", "internal-credit", "accounts-payable"];
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static IReadOnlyList<string> Widgets(string dashboard) => dashboard switch
    {
        "operacion" => MainWidgets,
        "bodega" => WarehouseWidgets,
        _ => []
    };

    public static DashboardPreference Defaults(string dashboard)
    {
        var ids = Widgets(dashboard);
        var sizes = dashboard == "bodega"
            ? WarehouseResizableWidgets.ToDictionary(x => x, _ => "normal", StringComparer.Ordinal)
            : new Dictionary<string, string>(StringComparer.Ordinal);
        return new DashboardPreference(dashboard, dashboard == "operacion" ? 8 : 16, ids, ids, sizes);
    }

    public static DashboardPreference Parse(string dashboard, string? json)
    {
        var defaults = Defaults(dashboard);
        if (string.IsNullOrWhiteSpace(json)) return defaults;
        try
        {
            var stored = JsonSerializer.Deserialize<SaveDashboardPreference>(json, JsonOptions);
            return Normalize(dashboard, stored);
        }
        catch (JsonException) { return defaults; }
    }

    public static DashboardPreference Normalize(string dashboard, SaveDashboardPreference? input)
    {
        var allowed = Widgets(dashboard);
        if (allowed.Count == 0) return Defaults("");
        var visible = (input?.VisibleWidgets ?? allowed).Where(allowed.Contains).Distinct(StringComparer.Ordinal).ToArray();
        var order = (input?.WidgetOrder ?? allowed).Where(allowed.Contains).Distinct(StringComparer.Ordinal).ToList();
        order.AddRange(allowed.Where(x => !order.Contains(x, StringComparer.Ordinal)));
        if (visible.Length == 0) visible = allowed.ToArray();
        var limit = input?.VisibleLimit ?? 8;
        limit = limit switch { <= 4 => 4, <= 8 => 8, <= 12 => 12, _ => 16 };
        var defaultSizes = Defaults(dashboard).WidgetSizes;
        var sizes = defaultSizes.ToDictionary(x => x.Key, x =>
        {
            var value = input?.WidgetSizes?.GetValueOrDefault(x.Key);
            return value is "normal" or "wide" ? value : x.Value;
        }, StringComparer.Ordinal);
        return new DashboardPreference(dashboard, limit, visible, order, sizes);
    }

    public static string Serialize(DashboardPreference preference) => JsonSerializer.Serialize(new SaveDashboardPreference(
        preference.Dashboard, preference.VisibleLimit, preference.VisibleWidgets, preference.WidgetOrder, preference.WidgetSizes), JsonOptions);
}

public sealed class GetDashboardPreference(IDashboardPreferencesRepository repository)
{
    public async Task<DashboardPreference> ExecuteAsync(string usuarioUid, string dashboard, CancellationToken ct)
    {
        var json = await repository.ObtenerAsync(usuarioUid, dashboard, ct);
        return DashboardPreferencePolicy.Parse(dashboard, json);
    }
}

public sealed class SaveDashboardPreferenceHandler(IDashboardPreferencesRepository repository)
{
    public async Task<DashboardPreference> ExecuteAsync(string usuarioUid, SaveDashboardPreference input, CancellationToken ct)
    {
        var normalized = DashboardPreferencePolicy.Normalize(input.Dashboard, input);
        if (DashboardPreferencePolicy.Widgets(input.Dashboard).Count == 0) throw new ArgumentException("Dashboard no válido.", nameof(input));
        await repository.GuardarAsync(usuarioUid, input.Dashboard, DashboardPreferencePolicy.Serialize(normalized), ct);
        return normalized;
    }
}
