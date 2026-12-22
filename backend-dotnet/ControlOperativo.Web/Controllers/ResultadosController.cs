using System.Globalization;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles = "admin,superadmin,encargado")]
[Route("finanzas/resultados")]
public sealed class ResultadosController(ConsultarResultados resultados, GestionarProductos productos) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(string? sucursalId, string? modo, string? mes, string? semana, DateOnly? dia, DateOnly? desde, DateOnly? hasta, CancellationToken ct)
    {
        var today=DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTime.UtcNow,TimeZoneInfo.FindSystemTimeZoneById("Central America Standard Time")));
        var mode=modo is "mes" or "semana" or "dia" or "rango"?modo:"mes";
        mes=string.IsNullOrWhiteSpace(mes)?today.ToString("yyyy-MM",CultureInfo.InvariantCulture):mes;
        semana=string.IsNullOrWhiteSpace(semana)?$"{ISOWeek.GetYear(today.ToDateTime(TimeOnly.MinValue))}-W{ISOWeek.GetWeekOfYear(today.ToDateTime(TimeOnly.MinValue)):00}":semana;
        dia??=today;
        DateOnly start,end;
        if(mode=="mes"&&DateOnly.TryParseExact(mes+"-01","yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var monthStart))
        {start=monthStart;end=monthStart.AddMonths(1).AddDays(-1);}
        else if(mode=="semana"&&TryWeek(semana,out start,out end)){}
        else if(mode=="dia"){start=dia.Value;end=dia.Value;}
        else {start=desde??new DateOnly(today.Year,today.Month,1);end=hasta??today;if(start>end)(start,end)=(end,start);mode="rango";}
        var isSuper=User.IsInRole("superadmin");var scope=User.FindFirst("sucursal_id")?.Value;
        var branch=isSuper?(string.IsNullOrWhiteSpace(sucursalId)?"all":sucursalId):scope;
        if(string.IsNullOrWhiteSpace(branch))return Forbid();
        var branches=await productos.SucursalesAsync(ct);
        if(isSuper&&branch!="all"&&branches.All(x=>x.Id!=branch))return NotFound();
        if(!isSuper&&branch=="all")return Forbid();
        var report=await resultados.EjecutarAsync(branch,start,end,ct);
        return View(new ResultadosViewModel{Reporte=report,Sucursales=branches.Select(x=>(x.Id,x.Nombre)).ToArray(),SucursalId=branch,Modo=mode,Mes=mes,Semana=semana,Dia=dia.Value.ToString("yyyy-MM-dd")});
    }
    private static bool TryWeek(string value,out DateOnly start,out DateOnly end)
    {
        start=default;end=default;var parts=value.Split("-W",StringSplitOptions.None);
        if(parts.Length!=2||!int.TryParse(parts[0],out var year)||!int.TryParse(parts[1],out var week)||week<1||week>ISOWeek.GetWeeksInYear(year))return false;
        var monday=ISOWeek.ToDateTime(year,week,DayOfWeek.Monday);start=DateOnly.FromDateTime(monday);end=start.AddDays(6);return true;
    }
}
