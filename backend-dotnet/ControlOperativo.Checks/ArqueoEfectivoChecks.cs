using ControlOperativo.Domain.Entities;
using ControlOperativo.Web.Controllers;
using Microsoft.AspNetCore.Authorization;

internal static class ArqueoEfectivoChecks
{
    public static void Run()
    {
        var total = ArqueoEfectivo.Total([
            new("Billete", 200m, 1),
            new("Billete", 20m, 2),
            new("Billete", 5m, 1),
            new("Moneda", 1m, 2),
            new("Moneda", 0.50m, 3),
            new("Moneda", 0.25m, 2),
            new("Moneda", 0.10m, 4),
            new("Moneda", 0.05m, 1)
        ]);
        if (total != 249.45m)
            throw new Exception($"El arqueo debe sumar las denominaciones activas de Guatemala sin errores de redondeo (esperado 249.45, obtenido {total}).");
        var reducedSet = ArqueoEfectivo.Total([new("Moneda", 0.05m, 2)], [("Moneda", 0.05m)]);
        if (reducedSet != 0.10m) throw new Exception("El arqueo global debe aceptar denominaciones activas configuradas.");
        try { ArqueoEfectivo.Total([new("Moneda", 0.05m, 1)], [("Moneda", 1m)]); throw new Exception("El arqueo aceptó una denominación fuera de la configuración activa."); }
        catch (InvalidOperationException) { }

        foreach (var invalid in new DenominacionEfectivo[][]
        {
            [],
            [new("Billete", 1m, 1)],
            [new("Billete", 2m, 1)],
            [new("Billete", 3m, 1)],
            [new("Moneda", 0.02m, 1)],
            [new("Moneda", 0.01m, 1)],
            [new("Moneda", 0.25m, -1)],
            [new("Moneda", 1m, 1), new("Moneda", 1m, 2)],
            [new("Otro", 10m, 1)]
        })
        {
            try { ArqueoEfectivo.Total(invalid); }
            catch (InvalidOperationException) { continue; }
            throw new Exception("Se aceptó un desglose de arqueo inválido.");
        }

        var summary = typeof(PosController).GetMethod("Resumen")!;
        if (!summary.GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>().Any(x => x.Roles == "admin,superadmin"))
            throw new Exception("El resumen de ventas no debe estar disponible al cajero antes del arqueo.");
        Console.WriteLine("OK: arqueo exacto, denominaciones activas configurables, Q0.01 deshabilitado y resumen de caja restringido a administración.");
    }
}
