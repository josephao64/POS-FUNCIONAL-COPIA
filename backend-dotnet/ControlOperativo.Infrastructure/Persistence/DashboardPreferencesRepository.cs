using ControlOperativo.Application.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Infrastructure.Persistence;

public sealed class DashboardPreferencesRepository(ControlOperativoDbContext db) : IDashboardPreferencesRepository
{
    public Task<string?> ObtenerAsync(string usuarioUid, string dashboard, CancellationToken ct) =>
        db.DashboardPreferencias.AsNoTracking()
            .Where(x => x.UsuarioUid == usuarioUid && x.Dashboard == dashboard)
            .Select(x => x.ConfiguracionJson)
            .SingleOrDefaultAsync(ct);

    public async Task GuardarAsync(string usuarioUid, string dashboard, string configuracionJson, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO dashboard_preferencias (usuario_uid, dashboard, configuracion_json, updated_at)
            VALUES ({usuarioUid}, {dashboard}, CAST({configuracionJson} AS jsonb), now())
            ON CONFLICT (usuario_uid, dashboard) DO UPDATE
            SET configuracion_json = EXCLUDED.configuracion_json, updated_at = now()
            """, ct);
    }
}
