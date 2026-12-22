using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles = "admin,superadmin")]
[Route("finanzas/agenda")]
public sealed class AgendaController(GestionarAgenda agenda, GestionarProductos productos) : Controller
{
    private static readonly HashSet<string> Prioridades = ["Alta", "Media", "Baja"];
    private static readonly HashSet<string> Estados = ["Pendiente", "En curso", "Completado", "Cancelada"];
    private static readonly HashSet<string> Visibilidades = ["all", "mine", "branch"];
    private static readonly HashSet<string> Frecuencias = ["Nunca", "Diario", "Semanal", "Mensual"];
    private static readonly HashSet<string> Alertas = ["Al momento", "10 minutos antes", "1 hora antes", "1 día antes", "3 días antes"];
    private static readonly TimeSpan GuatemalaOffset = TimeSpan.FromHours(-6);

    [HttpGet("")]
    public async Task<IActionResult> Index(DateOnly? fecha, string vista = "mes", string? sucursalId = null, CancellationToken ct = default)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));
        var anchor = fecha ?? today;
        if (vista is not ("mes" or "semana" or "dia" or "agenda")) vista = "mes";
        var superadmin = User.IsInRole("superadmin");
        var branch = superadmin ? (string.IsNullOrWhiteSpace(sucursalId) ? "all" : sucursalId) : User.FindFirst("sucursal_id")?.Value;
        if (string.IsNullOrWhiteSpace(branch)) return Forbid();
        var branches = await productos.SucursalesAsync(ct);
        if (superadmin && branch != "all" && branches.All(x => x.Id != branch)) return NotFound();

        DateOnly from, through;
        switch (vista)
        {
            case "semana":
                from = anchor.AddDays(-(((int)anchor.DayOfWeek + 6) % 7)); through = from.AddDays(6); break;
            case "dia": from = through = anchor; break;
            case "agenda": from = anchor; through = anchor.AddDays(29); break;
            default: from = new DateOnly(anchor.Year, anchor.Month, 1); through = from.AddMonths(1).AddDays(-1); break;
        }
        var data = await agenda.ListarAsync(branch, User.FindFirstValue(ClaimTypes.NameIdentifier)!, InicioGuatemala(from), InicioGuatemala(through.AddDays(1)), ct);
        var displayEvents = data.Eventos.Select(item =>
        {
            var day = DateOnly.FromDateTime(item.InicioAt.AddHours(-6));
            if (item.Tipo == "Tarea" && item.Seguimiento == "hasta_completar" && item.Estado != "Completado" && day < from && today >= from && today <= through)
                return item with { InicioAt = InicioGuatemala(today), FinAt = InicioGuatemala(today.AddDays(1)).AddSeconds(-1) };
            return item;
        }).ToArray();
        var firstCell = from.AddDays(-(((int)from.DayOfWeek + 6) % 7));
        var lastCell = through.AddDays((7 - (int)through.DayOfWeek) % 7);
        var days = Enumerable.Range(0, lastCell.DayNumber - firstCell.DayNumber + 1).Select(offset =>
        {
            var day = firstCell.AddDays(offset);
            var items = displayEvents.Where(x => DateOnly.FromDateTime(x.InicioAt.AddHours(-6)) == day).ToArray();
            return new AgendaDayViewModel(day, day.Month == anchor.Month, items);
        }).ToArray();
        return View(new AgendaViewModel { Fecha = anchor, UsuarioUid = User.FindFirstValue(ClaimTypes.NameIdentifier)!, Vista = vista, SucursalId = branch, EsSuperadmin = superadmin,
            Sucursales = branches, Eventos = displayEvents, Dias = days, SeguimientosPendientes = data.SeguimientosPendientes,
            SeguimientosCompletados = data.SeguimientosCompletados });
    }

    [HttpGet("tareas/nueva")]
    public async Task<IActionResult> Nueva(string? fecha, string? vista, string? sucursalId, CancellationToken ct)
    {
        var model = await FormBase(sucursalId, vista, ct);
        if (model.Result is not null) return model.Result;
        if (DateOnly.TryParse(fecha, CultureInfo.InvariantCulture, out var selected)) model.Form!.Fecha = selected;
        return View("Tarea", model.Form);
    }

    [HttpPost("tareas/nueva")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Nueva(TareaFormViewModel model, CancellationToken ct)
    {
        var form = await FormBase(model.SucursalId, model.Vista, ct);
        if (form.Result is not null) return form.Result;
        model.Sucursales = form.Form!.Sucursales; model.EsSuperadmin = form.Form.EsSuperadmin;
        ValidateTask(model, form.Branch!);
        if (!ModelState.IsValid) return View("Tarea", model);
        await agenda.CrearAsync(ToData(model), form.Branch!, Uid(), User.Identity?.Name ?? "", ct);
        TempData["Success"] = "La actividad quedó guardada en la agenda.";
        return RedirectToAction(nameof(Index), new { fecha = model.Fecha, vista = model.Vista, sucursalId = form.Branch });
    }

    [HttpGet("tareas/{id}/editar")]
    public async Task<IActionResult> Editar(string id, string? vista, string? sucursalId, CancellationToken ct)
    {
        var form = await FormBase(sucursalId, vista, ct);
        if (form.Result is not null) return form.Result;
        var task = await agenda.ObtenerTareaAsync(id, Uid(), ct);
        if (task is null) return NotFound();
        if (task.Visibilidad == "branch" && form.Branch != "all" && task.SucursalId != form.Branch) return NotFound();
        var alert = ParseAlert(task.AlertaJson);
        return View("Tarea", FromTask(task, alert, form.Form!));
    }

    [HttpPost("tareas/{id}/editar")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Editar(string id, TareaFormViewModel model, CancellationToken ct)
    {
        var form = await FormBase(model.SucursalId, model.Vista, ct);
        if (form.Result is not null) return form.Result;
        model.Sucursales = form.Form!.Sucursales; model.EsSuperadmin = form.Form.EsSuperadmin; model.Id = id;
        ValidateTask(model, form.Branch!);
        if (!ModelState.IsValid) return View("Tarea", model);
        var existing = await agenda.ObtenerTareaAsync(id, Uid(), ct);
        if (existing is null || (existing.Visibilidad == "branch" && form.Branch != "all" && existing.SucursalId != form.Branch)) return NotFound();
        var updated = await agenda.ActualizarAsync(id, ToData(model), Uid(), User.Identity?.Name ?? "", ct);
        if (!updated) return NotFound();
        TempData["Success"] = model.Estado == "Cancelada" ? "La actividad se quitó de la agenda." : "La actividad fue actualizada.";
        return RedirectToAction(nameof(Index), new { fecha = model.Fecha, vista = model.Vista, sucursalId = form.Branch });
    }

    [HttpPost("tareas/importar")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Importar([FromBody] ImportarTareasAgendaViewModel? request, string? sucursalId, CancellationToken ct)
    {
        var scope = await ResolveBranch(sucursalId, ct);
        if (scope.Error is not null) return scope.Error;
        var branches = await productos.SucursalesAsync(ct);
        var imported = new List<TareaDatos>();
        foreach (var source in (request?.Tareas ?? []).Take(500))
        {
            var title = (source.Titulo ?? "").Trim();
            var start = AsUtc(source.InicioAt); var end = AsUtc(source.FinAt);
            var visibility = Visibilidades.Contains(source.Visibilidad ?? "") ? source.Visibilidad! : "all";
            var branch = visibility == "branch" ? source.SucursalId ?? (scope.Branch == "all" ? null : scope.Branch) : null;
            if (title.Length == 0 || title.Length > 200 || end < start || string.IsNullOrWhiteSpace(source.OrigenLocal)) continue;
            if (visibility == "branch" && (branch is null || (scope.Branch != "all" && branch != scope.Branch) || branches.All(x => x.Id != branch))) continue;
            var state = Estados.Contains(source.Estado ?? "") ? source.Estado! : "Pendiente";
            var followup = source.Seguimiento == "hasta_completar" ? "hasta_completar" : "fecha";
            if (followup == "hasta_completar") state = state == "Completado" ? "Completado" : "Pendiente";
            var alert = source.Alerta.ValueKind == JsonValueKind.Object ? source.Alerta.GetRawText() : "{}";
            imported.Add(new TareaDatos(title, (source.Descripcion ?? "")[..Math.Min((source.Descripcion ?? "").Length, 2000)], start, end,
                Prioridades.Contains(source.Prioridad ?? "") ? source.Prioridad! : "Media", state,
                (source.Categoria ?? "")[..Math.Min((source.Categoria ?? "").Length, 80)], followup == "hasta_completar" ? "Nunca" :
                    (Frecuencias.Contains(source.Frecuencia ?? "") ? source.Frecuencia! : "Nunca"), alert, visibility, branch, followup,
                source.OrigenLocal[..Math.Min(source.OrigenLocal.Length, 200)]));
        }
        var count = await agenda.ImportarAsync(imported, Uid(), ct);
        return Json(new { ok = true, data = new { importadas = count } });
    }

    [HttpPost("tareas/{id}/completar")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Completar(string id, string? fecha, string? vista, string? sucursalId, CancellationToken ct) => CambiarEstado(id, true, fecha, vista, sucursalId, ct);

    [HttpPost("tareas/{id}/reabrir")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Reabrir(string id, string? fecha, string? vista, string? sucursalId, CancellationToken ct) => CambiarEstado(id, false, fecha, vista, sucursalId, ct);

    private async Task<IActionResult> CambiarEstado(string id, bool completar, string? fecha, string? vista, string? sucursalId, CancellationToken ct)
    {
        var branch = await ResolveBranch(sucursalId, ct);
        if (branch.Error is not null) return branch.Error;
        var visibleTask = await agenda.ObtenerTareaAsync(id, Uid(), ct);
        if (visibleTask is null || (visibleTask.Visibilidad == "branch" && branch.Branch != "all" && visibleTask.SucursalId != branch.Branch)) return NotFound();
        var task = await agenda.CambiarEstadoAsync(id, completar, Uid(), User.Identity?.Name ?? "", ct);
        if (task is null) return NotFound();
        TempData["Success"] = completar ? "Actividad completada." : "Actividad reabierta.";
        return RedirectToAction(nameof(Index), new { fecha, vista, sucursalId = branch.Branch });
    }

    private async Task<(TareaFormViewModel? Form, string? Branch, IActionResult? Result)> FormBase(string? requested, string? vista, CancellationToken ct)
    {
        var scope = await ResolveBranch(requested, ct);
        if (scope.Error is not null) return (null, null, scope.Error);
        return (new TareaFormViewModel { Fecha = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6)), Vista = vista ?? "mes",
            SucursalId = scope.Branch, EsSuperadmin = User.IsInRole("superadmin"), Sucursales = await productos.SucursalesAsync(ct) }, scope.Branch, null);
    }

    private async Task<(string? Branch, IActionResult? Error)> ResolveBranch(string? requested, CancellationToken ct)
    {
        var superadmin = User.IsInRole("superadmin");
        var branch = superadmin ? (string.IsNullOrWhiteSpace(requested) ? "all" : requested) : User.FindFirst("sucursal_id")?.Value;
        if (string.IsNullOrWhiteSpace(branch)) return (null, Forbid());
        if (superadmin && branch != "all" && (await productos.SucursalesAsync(ct)).All(x => x.Id != branch)) return (null, NotFound());
        return (branch, null);
    }

    private void ValidateTask(TareaFormViewModel model, string activeBranch)
    {
        model.Titulo = (model.Titulo ?? "").Trim(); model.Descripcion ??= ""; model.Categoria ??= "";
        if (model.Fecha is null) ModelState.AddModelError(nameof(model.Fecha), "Selecciona la fecha de la actividad.");
        if (!Frecuencias.Contains(model.Frecuencia)) ModelState.AddModelError(nameof(model.Frecuencia), "Selecciona una frecuencia válida.");
        if (!Prioridades.Contains(model.Prioridad)) ModelState.AddModelError(nameof(model.Prioridad), "Selecciona una prioridad válida.");
        if (!Visibilidades.Contains(model.Visibilidad)) ModelState.AddModelError(nameof(model.Visibilidad), "Selecciona una visibilidad válida.");
        if (!Estados.Contains(model.Estado)) ModelState.AddModelError(nameof(model.Estado), "Selecciona un estado válido.");
        if (model.Seguimiento is not ("fecha" or "hasta_completar")) ModelState.AddModelError(nameof(model.Seguimiento), "Selecciona un seguimiento válido.");
        if (model.Seguimiento != "hasta_completar" && (model.HoraInicio is null || model.HoraFin is null || model.HoraFin < model.HoraInicio))
            ModelState.AddModelError(nameof(model.HoraFin), "Indica un rango de horas válido.");
        if (model.AlertaActiva && !Alertas.Contains(model.AlertaMomento)) ModelState.AddModelError(nameof(model.AlertaMomento), "Selecciona un momento de alerta válido.");
        if (model.Visibilidad == "branch")
        {
            model.SucursalId ??= activeBranch == "all" ? null : activeBranch;
            if (model.SucursalId is null || (activeBranch != "all" && model.SucursalId != activeBranch))
                ModelState.AddModelError(nameof(model.SucursalId), "Selecciona una sucursal autorizada para la actividad.");
            else if (!model.Sucursales.Any(x => x.Id == model.SucursalId))
                ModelState.AddModelError(nameof(model.SucursalId), "Selecciona una sucursal válida para la actividad.");
        }
        if (model.Seguimiento == "hasta_completar") { model.Estado = model.Estado is "Completado" or "Cancelada" ? model.Estado : "Pendiente"; model.Frecuencia = "Nunca"; model.AlertaActiva = false; }
    }

    private static TareaDatos ToData(TareaFormViewModel model)
    {
        var day = model.Fecha!.Value;
        var start = new DateTimeOffset(day.ToDateTime(model.Seguimiento == "hasta_completar" ? TimeOnly.MinValue : model.HoraInicio!.Value), GuatemalaOffset).UtcDateTime;
        var end = new DateTimeOffset(day.ToDateTime(model.Seguimiento == "hasta_completar" ? new TimeOnly(23, 59) : model.HoraFin!.Value), GuatemalaOffset).UtcDateTime;
        var alert = JsonSerializer.Serialize(new { activa = model.AlertaActiva, momento = model.AlertaMomento, canal = model.AlertaCanal }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        return new TareaDatos(model.Titulo, model.Descripcion??"", start, end, model.Prioridad, model.Estado, model.Categoria??"",
            model.Seguimiento == "hasta_completar" ? "Nunca" : model.Frecuencia, alert, model.Visibilidad,
            model.Visibilidad == "branch" ? model.SucursalId : null, model.Seguimiento);
    }

    private static TareaFormViewModel FromTask(Tarea task, (bool Activa, string Momento, string Canal) alert, TareaFormViewModel options)
    {
        var start = task.InicioAt.AddHours(-6); var end = task.FinAt.AddHours(-6);
        return new TareaFormViewModel { Id = task.Id, Titulo = task.Titulo, Descripcion = task.Descripcion, Fecha = DateOnly.FromDateTime(start),
            HoraInicio = TimeOnly.FromDateTime(start), HoraFin = TimeOnly.FromDateTime(end), Prioridad = task.Prioridad, Estado = task.Estado,
            Categoria = task.Categoria, Frecuencia = task.Frecuencia, AlertaActiva = alert.Activa, AlertaMomento = alert.Momento,
            AlertaCanal = alert.Canal, Visibilidad = task.Visibilidad, SucursalId = task.SucursalId, Seguimiento = task.Seguimiento,
            Vista = options.Vista, EsSuperadmin = options.EsSuperadmin, Sucursales = options.Sucursales };
    }

    private static (bool Activa, string Momento, string Canal) ParseAlert(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json); var root = doc.RootElement;
            return (root.TryGetProperty("activa", out var active) && active.GetBoolean(),
                root.TryGetProperty("momento", out var time) ? time.GetString() ?? "Al momento" : "Al momento",
                root.TryGetProperty("canal", out var channel) ? channel.GetString() ?? "Pestaña emergente" : "Pestaña emergente");
        }
        catch (JsonException) { return (false, "Al momento", "Pestaña emergente"); }
    }

    private static DateTime InicioGuatemala(DateOnly date) => new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), GuatemalaOffset).UtcDateTime;
    private static DateTime AsUtc(DateTime value) => value.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(value, DateTimeKind.Utc) : value.ToUniversalTime();
    private string Uid() => User.FindFirstValue(ClaimTypes.NameIdentifier)!;
}
