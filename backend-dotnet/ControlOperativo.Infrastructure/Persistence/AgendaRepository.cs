using System.Text.Json;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Infrastructure.Persistence;

public sealed class AgendaRepository(ControlOperativoDbContext db) : IAgendaRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private sealed record Actor(string? Username);

    public async Task<AgendaDatos> ListarAsync(string sucursalId, string usuarioUid, DateTime desdeUtc, DateTime hastaUtc, CancellationToken ct)
    {
        var tareasQuery = Visibles(sucursalId, usuarioUid);
        var tareas = await tareasQuery.Where(x =>
                (x.InicioAt < hastaUtc && x.FinAt >= desdeUtc)
                || (x.Seguimiento == "hasta_completar" && x.Estado != "Completado" && x.InicioAt < hastaUtc))
            .OrderBy(x => x.InicioAt).ThenBy(x => x.Titulo).ToListAsync(ct);
        var events = tareas.Select(TaskItem).ToList();
        var nowUtc = DateTime.UtcNow;
        var reminderTasks = await tareasQuery.Where(x => x.Estado != "Completado" && x.AlertaJson != "{}"
                && x.InicioAt >= nowUtc.AddHours(-25) && x.InicioAt < nowUtc.AddDays(36))
            .OrderBy(x => x.InicioAt).Take(500).ToListAsync(ct);
        var existingTaskIds = tareas.Select(x => x.Id).ToHashSet(StringComparer.Ordinal);
        events.AddRange(reminderTasks.Where(x => !existingTaskIds.Contains(x.Id)).Select(TaskItem));

        var desde = DateOnly.FromDateTime(desdeUtc.AddHours(-6));
        var hasta = DateOnly.FromDateTime(hastaUtc.AddHours(-6).AddTicks(-1));
        var debts = await (from c in db.CuentasPorPagarResumen.AsNoTracking()
                           join s in db.Sucursales.AsNoTracking() on c.SucursalId equals s.Id
                           where c.Vencimiento >= desde && c.Vencimiento <= hasta
                               && (sucursalId == "all" || c.SucursalId == sucursalId)
                           orderby c.Vencimiento, c.Proveedor
                           select new { c.Id, c.Proveedor, c.Referencia, c.Estado, c.SucursalId, Sucursal = s.Nombre,
                               Vencimiento = c.Vencimiento!.Value, c.Saldo, c.Total }).ToListAsync(ct);
        events.AddRange(debts.Select(x => new AgendaItem("Pago", x.Id, UtcFromGuatemala(x.Vencimiento), null,
            $"{(x.Estado == "Pagada" ? "✓ " : "")}Pago {x.Proveedor}{(string.IsNullOrWhiteSpace(x.Referencia) ? "" : $" · {x.Referencia}")}",
            $"{x.Estado}: Q {(x.Estado == "Pagada" ? x.Total : x.Saldo):N2}", x.Estado, x.Sucursal,
            $"/finanzas/cuentas-por-pagar?sucursalId={Uri.EscapeDataString(x.SucursalId)}")));

        var liquidations = await (from c in db.EstadosLiquidacionCierre.AsNoTracking()
                                  join s in db.Sucursales.AsNoTracking() on c.SucursalId equals s.Id
                                  where c.Fecha >= desde && c.Fecha <= hasta && c.EstadoLiquidacion != "Liquidado"
                                      && (sucursalId == "all" || c.SucursalId == sucursalId)
                                  orderby c.Fecha, s.Nombre
                                  select new { c.CierreId, c.Fecha, c.SucursalId, Sucursal = s.Nombre, c.TurnoId, c.Pendiente,
                                      c.EstadoLiquidacion, c.Username }).ToListAsync(ct);
        events.AddRange(liquidations.Select(x => new AgendaItem("Liquidación", x.CierreId,
            UtcFromGuatemala(x.Fecha), null, $"Por liquidar: {x.Sucursal} · {NombreTurno(x.TurnoId)} · {x.Username}",
            $"Pendiente: Q {x.Pendiente:N2}", x.EstadoLiquidacion, x.Sucursal,
            $"/caja/cierres/{Uri.EscapeDataString(x.CierreId)}")));

        var now = DateTime.UtcNow;
        if (desdeUtc <= now && now < hastaUtc)
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));
            var depositPending = await DepositoPendienteAsync(sucursalId, today, ct);
            if (depositPending > 0)
            {
                var branchName = sucursalId == "all" ? "Todas las sucursales" :
                    await db.Sucursales.AsNoTracking().Where(x => x.Id == sucursalId).Select(x => x.Nombre).FirstOrDefaultAsync(ct) ?? "Sucursal";
                events.Add(new AgendaItem("Depósito", "pendiente", UtcFromGuatemala(today), null, "Depósito pendiente de registrar",
                    $"{branchName} · Q {depositPending:N2}", "Pendiente", branchName, "/finanzas/depositos"));
            }
        }

        var followups = await Visibles(sucursalId, usuarioUid).Where(x => x.Seguimiento == "hasta_completar"
                && (x.Estado != "Completado" || x.CompletadoAt >= DateTime.UtcNow.AddDays(-30)))
            .OrderBy(x => x.Estado == "Completado").ThenBy(x => x.InicioAt).ToListAsync(ct);
        return new AgendaDatos(events.OrderBy(x => x.InicioAt).ThenBy(x => x.Tipo).ToArray(),
            followups.Where(x => x.Estado != "Completado").Select(TaskItem).ToArray(),
            followups.Where(x => x.Estado == "Completado").OrderByDescending(x => x.CompletadoAt).Select(TaskItem).ToArray());
    }

    public Task<Tarea?> ObtenerTareaAsync(string id, string usuarioUid, CancellationToken ct) =>
        db.Tareas.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && (x.Visibilidad != "mine" || x.OwnerUid == usuarioUid), ct);

    public async Task<Tarea> CrearAsync(TareaDatos datos, string sucursalActiva, string usuarioUid, string usuarioNombre, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var task = new Tarea { Id=Guid.NewGuid().ToString(),Titulo = datos.Titulo.Trim(), Descripcion = datos.Descripcion, InicioAt = datos.InicioAt, FinAt = datos.FinAt,
            Prioridad = datos.Prioridad, Estado = datos.Estado, Categoria = datos.Categoria, Frecuencia = datos.Frecuencia,
            AlertaJson = datos.AlertaJson, Visibilidad = datos.Visibilidad, SucursalId = datos.Visibilidad == "branch" ? datos.SucursalId ?? sucursalActiva : null,
            OwnerUid = usuarioUid, Seguimiento = datos.Seguimiento, OrigenLocal = datos.OrigenLocal, CreatedAt = now, UpdatedAt = now,
            CompletadoAt = datos.Estado == "Completado" ? now : null,
            CompletadoPorJson = datos.Estado == "Completado" ? JsonSerializer.Serialize(new { uid = usuarioUid, username = usuarioNombre }, JsonOptions) : null };
        db.Tareas.Add(task);
        await AuditAsync(task, "Crear tarea", null, usuarioUid, usuarioNombre, "/finanzas/agenda/nueva", ct);
        await db.SaveChangesAsync(ct);
        return task;
    }

    public async Task<bool> ActualizarAsync(string id, TareaDatos datos, string usuarioUid, string usuarioNombre, CancellationToken ct)
    {
        var task = await db.Tareas.FirstOrDefaultAsync(x => x.Id == id && (x.Visibilidad != "mine" || x.OwnerUid == usuarioUid), ct);
        if (task is null) return false;
        var previous = TaskSnapshot(task);
        task.Titulo = datos.Titulo.Trim(); task.Descripcion = datos.Descripcion; task.InicioAt = datos.InicioAt; task.FinAt = datos.FinAt;
        task.Prioridad = datos.Prioridad; task.Estado = datos.Estado; task.Categoria = datos.Categoria; task.Frecuencia = datos.Frecuencia;
        task.AlertaJson = datos.AlertaJson; task.Visibilidad = datos.Visibilidad; task.SucursalId = datos.Visibilidad == "branch" ? datos.SucursalId : null;
        task.Seguimiento = datos.Seguimiento; task.UpdatedAt = DateTime.UtcNow;
        if (datos.Estado == "Completado")
        {
            task.CompletadoAt ??= DateTime.UtcNow;
            task.CompletadoPorJson ??= JsonSerializer.Serialize(new { uid = usuarioUid, username = usuarioNombre }, JsonOptions);
        }
        else { task.CompletadoAt = null; task.CompletadoPorJson = null; }
        await AuditAsync(task, "Actualizar tarea", previous, usuarioUid, usuarioNombre, "/finanzas/agenda/editar", ct);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<Tarea?> CambiarEstadoAsync(string id, bool completar, string usuarioUid, string usuarioNombre, CancellationToken ct)
    {
        var task = await db.Tareas.FirstOrDefaultAsync(x => x.Id == id && x.Estado != "Cancelada"
            && (x.Visibilidad != "mine" || x.OwnerUid == usuarioUid), ct);
        if (task is null) return null;
        var previous = TaskSnapshot(task);
        task.Estado = completar ? "Completado" : "Pendiente";
        task.CompletadoAt = completar ? DateTime.UtcNow : null;
        task.CompletadoPorJson = completar ? JsonSerializer.Serialize(new { uid = usuarioUid, username = usuarioNombre }, JsonOptions) : null;
        task.UpdatedAt = DateTime.UtcNow;
        await AuditAsync(task, completar ? "Completar tarea" : "Reabrir tarea", previous, usuarioUid, usuarioNombre,
            completar ? "/finanzas/agenda/completar" : "/finanzas/agenda/reabrir", ct);
        await db.SaveChangesAsync(ct);
        return task;
    }

    public async Task<int> ImportarAsync(IReadOnlyList<TareaDatos> tareas, string usuarioUid, CancellationToken ct)
    {
        var candidates=tareas.Where(x=>!string.IsNullOrWhiteSpace(x.OrigenLocal))
            .GroupBy(x=>x.OrigenLocal!,StringComparer.Ordinal).Select(x=>x.First()).ToArray();
        if(candidates.Length==0)return 0;
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        var origins=candidates.Select(x=>x.OrigenLocal!).ToArray();
        var existing=await db.Tareas.AsNoTracking().Where(x=>x.OwnerUid==usuarioUid&&x.OrigenLocal!=null&&origins.Contains(x.OrigenLocal))
            .Select(x=>x.OrigenLocal!).ToListAsync(ct);
        var existingSet=existing.ToHashSet(StringComparer.Ordinal);
        var now=DateTime.UtcNow;
        var imported=candidates.Where(x=>!existingSet.Contains(x.OrigenLocal!)).Select(item=>new Tarea
        {
            Id=Guid.NewGuid().ToString(),Titulo=item.Titulo.Trim(),Descripcion=item.Descripcion,InicioAt=item.InicioAt,FinAt=item.FinAt,Prioridad=item.Prioridad,
            Estado=item.Estado,Categoria=item.Categoria,Frecuencia=item.Frecuencia,AlertaJson=item.AlertaJson,Visibilidad=item.Visibilidad,
            SucursalId=item.Visibilidad=="branch"?item.SucursalId:null,OwnerUid=usuarioUid,OrigenLocal=item.OrigenLocal,
            CompletadoAt=item.Estado=="Completado"?now:null,Seguimiento=item.Seguimiento,CreatedAt=now,UpdatedAt=now
        }).ToArray();
        if(imported.Length>0)
        {
            db.Tareas.AddRange(imported);
            var actor=await db.Usuarios.AsNoTracking().Where(x=>x.Uid==usuarioUid).Select(x=>new{x.Username,x.Role}).FirstOrDefaultAsync(ct);
            db.Bitacora.Add(new BitacoraEvento{UsuarioUid=usuarioUid,UsuarioNombre=actor?.Username??"",Rol=actor?.Role,Modulo="Agenda",Accion="Importar tareas",
                Entidad="Tarea",Descripcion=$"Se importaron {imported.Length} tarea(s) del calendario anterior.",Resultado="Exitoso",
                DatosNuevos=JsonSerializer.Serialize(new{cantidad=imported.Length,ids=imported.Select(x=>x.OrigenLocal)}),Ruta="/finanzas/agenda/importar"});
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return imported.Length;
    }

    private async Task AuditAsync(Tarea task,string action,object? previous,string uid,string username,string route,CancellationToken ct)
    {
        var role=await db.Usuarios.AsNoTracking().Where(x=>x.Uid==uid).Select(x=>x.Role).FirstOrDefaultAsync(ct);
        db.Bitacora.Add(new BitacoraEvento{UsuarioUid=uid,UsuarioNombre=username,Rol=role,SucursalId=task.SucursalId,Modulo="Agenda",
            Accion=action,Entidad="Tarea",EntidadId=task.Id,Descripcion=$"{action}: {task.Titulo}",Resultado="Exitoso",
            DatosAnteriores=previous is null?null:JsonSerializer.Serialize(previous,JsonOptions),DatosNuevos=JsonSerializer.Serialize(TaskSnapshot(task),JsonOptions),Ruta=route});
    }

    private static object TaskSnapshot(Tarea task)=>new{task.Titulo,task.Descripcion,task.InicioAt,task.FinAt,task.Prioridad,task.Estado,
        task.Categoria,task.Frecuencia,task.Visibilidad,task.SucursalId,task.Seguimiento,task.CompletadoAt};

    private IQueryable<Tarea> Visibles(string sucursalId, string usuarioUid) => db.Tareas.AsNoTracking().Where(x => x.Estado != "Cancelada"
        && (x.Visibilidad == "all" || (x.Visibilidad == "mine" && x.OwnerUid == usuarioUid)
            || (x.Visibilidad == "branch" && (sucursalId == "all" || x.SucursalId == sucursalId))));

    private static AgendaItem TaskItem(Tarea task)
    {
        Actor? actor = null;
        try { actor = task.CompletadoPorJson is null ? null : JsonSerializer.Deserialize<Actor>(task.CompletadoPorJson, JsonOptions); }
        catch (JsonException) { }
        return new AgendaItem("Tarea", task.Id, task.InicioAt, task.FinAt, task.Titulo, task.Descripcion, task.Estado,
            task.SucursalId, null, task.Prioridad, task.Visibilidad, task.Seguimiento, task.CompletadoAt, actor?.Username, task.AlertaJson);
    }

    private static DateTime UtcFromGuatemala(DateOnly date) => new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(-6)).UtcDateTime;
    private static string NombreTurno(string? turno) => turno switch { "dia" => "Día", "noche" => "Noche", "dia_completo" => "Día completo", _ => "Turno" };

    private async Task<decimal> DepositoPendienteAsync(string sucursalId, DateOnly today, CancellationToken ct)
    {
        var branches = await db.Sucursales.AsNoTracking().Where(x => x.Activa && (sucursalId == "all" || x.Id == sucursalId))
            .Select(x => new { x.Id, x.Nombre, x.ReservaApertura }).ToListAsync(ct);
        decimal total = 0;
        foreach (var branch in branches)
        {
            var closes = await db.CierresCaja.AsNoTracking().Where(x => x.SucursalId == branch.Id && x.Fecha == today).ToListAsync(ct);
            var active = await db.AperturasCaja.AsNoTracking().Where(x => x.SucursalId == branch.Id && x.Fecha == today && x.Estado == "Abierto")
                .OrderByDescending(x => x.InicioAt).FirstOrDefaultAsync(ct);
            var openings = await db.AperturasCaja.AsNoTracking().Where(x => closes.Select(c => c.AperturaId).Contains(x.Id)).ToListAsync(ct);
            var turnos = closes.Select(c => (At: c.InicioAt ?? c.CierreAt ?? c.CreatedAt,
                Amount: (decimal?)(openings.FirstOrDefault(a => a.Id == c.AperturaId)?.EfectivoInicial ?? JsonNumber(JsonDocumentValue(c.TotalesJson), "efectivoInicial") ?? 0))).ToList();
            if (active is not null) turnos.Add((active.InicioAt, active.EfectivoInicial));
            var initial = turnos.OrderBy(x => x.At).Select(x => x.Amount).FirstOrDefault() ?? 0;

            var cashSales = closes.Sum(close =>
            {
                var totals = JsonDocumentValue(close.TotalesJson);
                if (JsonBoolean(totals, "modoFondo") && JsonNumber(totals, "ventasEfectivoBase") is decimal baseSales) return baseSales;
                var counted = JsonNumber(totals, "efectivoContado"); var exits = JsonNumber(totals, "salidasEfectivo");
                if (counted.HasValue && exits.HasValue)
                {
                    var opening = openings.FirstOrDefault(a => a.Id == close.AperturaId)?.EfectivoInicial ?? JsonNumber(totals, "efectivoInicial") ?? 0;
                    return counted.Value - opening + exits.Value;
                }
                return JsonFirstNumber(close.CierreJson, "efectivo") ?? 0;
            });
            var cashExpenses = closes.Sum(close => JsonArray(close.GastosJson).Where(g =>
                    (JsonString(g, "formaPago") ?? "Efectivo") == "Efectivo" && JsonString(g, "tipo") != "Pago a proveedor")
                .Sum(g => JsonNumber(g, "cantidad") ?? 0));
            var payments = await db.PagosProveedor.AsNoTracking().Where(x => x.SucursalId == branch.Id && x.Fecha == today && x.FormaPago == "Efectivo")
                .Select(x => x.ItemsJson).ToListAsync(ct);
            var paidOut = payments.SelectMany(JsonArray).Sum(item => JsonNumber(item, "monto") ?? 0);
            var fromUtc = UtcFromGuatemala(today); var untilUtc = UtcFromGuatemala(today.AddDays(1));
            var deposited = await db.Depositos.AsNoTracking().Where(x => x.SucursalId == branch.Id && x.FechaAt >= fromUtc && x.FechaAt < untilUtc && x.Estado == "Registrado")
                .SumAsync(x => (decimal?)x.Monto, ct) ?? 0;
            var delivered = await db.Liquidaciones.AsNoTracking().Where(x => x.SucursalId == branch.Id && x.FechaAt >= fromUtc && x.FechaAt < untilUtc
                    && x.Estado == "Registrado" && x.Tipo == "duena")
                .SumAsync(x => (decimal?)x.Monto, ct) ?? 0;
            total += Math.Max(0, decimal.Round(initial + cashSales - cashExpenses - paidOut - deposited - delivered - branch.ReservaApertura, 2, MidpointRounding.AwayFromZero));
        }
        return total;
    }

    private static JsonElement JsonDocumentValue(string json)
    {
        try { using var document = JsonDocument.Parse(json); return document.RootElement.Clone(); }
        catch (JsonException) { return default; }
    }
    private static decimal? JsonNumber(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object) return null;
        foreach (var property in element.EnumerateObject())
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                return property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetDecimal(out var number) ? number
                    : property.Value.ValueKind == JsonValueKind.String && decimal.TryParse(property.Value.GetString(), out number) ? number : null;
        return null;
    }
    private static bool JsonBoolean(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.EnumerateObject().Any(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)
            && x.Value.ValueKind == JsonValueKind.True);
    private static string? JsonString(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object) return null;
        foreach (var property in element.EnumerateObject())
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase)) return property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() : null;
        return null;
    }
    private static decimal? JsonFirstNumber(string json, string name)
    {
        var root = JsonDocumentValue(json);
        if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0) return JsonNumber(root[0], name);
        return JsonNumber(root, name);
    }
    private static IEnumerable<JsonElement> JsonArray(string json)
    {
        var root = JsonDocumentValue(json);
        return root.ValueKind == JsonValueKind.Array ? root.EnumerateArray().Select(x => x.Clone()).ToArray() : [];
    }
}
