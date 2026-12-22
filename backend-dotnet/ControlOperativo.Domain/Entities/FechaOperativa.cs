using System.Globalization;

namespace ControlOperativo.Domain.Entities;

/// <summary>Provides the current business date in Guatemala's fixed UTC-6 offset.</summary>
public static class FechaOperativa
{
    private static readonly TimeSpan DesfaseGuatemala = TimeSpan.FromHours(-6);

    public static DateOnly Hoy => DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(DesfaseGuatemala).DateTime);

    /// <summary>Converts a UTC timestamp (including UTC values read as Unspecified from PostgreSQL) to Guatemala wall time.</summary>
    public static DateTime AHoraGuatemala(DateTime instanteUtc)
    {
        var utc = instanteUtc.Kind == DateTimeKind.Utc
            ? instanteUtc
            : DateTime.SpecifyKind(instanteUtc, DateTimeKind.Utc);

        return DateTime.SpecifyKind(utc + DesfaseGuatemala, DateTimeKind.Unspecified);
    }

    public static DateTime HoraGuatemala(this DateTime instanteUtc) => AHoraGuatemala(instanteUtc);

    public static string FormatearFechaHora(DateTime instanteUtc) =>
        AHoraGuatemala(instanteUtc).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

    public static DateTime? HoraGuatemala(this DateTime? instanteUtc) =>
        instanteUtc.HasValue ? AHoraGuatemala(instanteUtc.Value) : null;
}
