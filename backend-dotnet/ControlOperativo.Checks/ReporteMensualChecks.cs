using System.IO.Compression;
using System.Security.Claims;
using System.Xml.Linq;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Infrastructure.Persistence;
using ControlOperativo.Web.Controllers;
using ControlOperativo.Web.Models;
using ControlOperativo.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

internal static class ReporteMensualChecks
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        Console.WriteLine("OK: " + message);
    }

    public static void RunUnit()
    {
        var roles = typeof(ReporteMensualController).GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>().Single().Roles!;
        Check(!roles.Split(',').Contains("viewer") && !roles.Split(',').Contains("cocina"), "Mensual no concede acceso a caja o cocina");
        var sections = new[] { "Control general", "Ventas", "Efectivo", "Tarjetas", "PedidosYa", "Compras generales", "Compras a proveedores", "Gastos operativos", "Comparativo mensual" }
            .Select((name, i) => new SeccionMensual("s" + i, name, [new("netas", "Ventas netas", 1234.56m, "Q", "Importe real", "ventas")],
                [new("fecha", "Fecha", "fecha"), new("monto", "Importe", "moneda"), new("nombre", "Concepto")],
                [new("guid-no-visible", new Dictionary<string, object?> { ["fecha"] = new DateOnly(2026, 11, 1), ["monto"] = 1234.56m, ["nombre"] = "=SUM(A1) & Café <con leche>" }, "2 × Café · Q 617.28")],
                [new("Ventas", [new("Efectivo", 1234.56m)])], ["Resultado simplificado."])).ToArray();
        var report = new ReporteMensual(new(2026, 11, 1), new(2026, 11, 30), DateTime.UtcNow, sections);
        var samplePath = Environment.GetEnvironmentVariable("QA_REPORT_EXCEL_PATH");
        if (!string.IsNullOrWhiteSpace(samplePath)) File.WriteAllBytes(samplePath, ReporteMensualExcel.Create(report, "Empresa & QA", "Sucursal QA", "Todos"));
        foreach (var single in new[] { false, true })
        {
            var bytes = ReporteMensualExcel.Create(report, "Empresa & QA", "Sucursal QA", "Todos", single ? "s1" : null);
            using var archive = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
            foreach (var entry in archive.Entries.Where(x => x.FullName.EndsWith(".xml") || x.FullName.EndsWith(".rels")))
            { using var stream = entry.Open(); XDocument.Load(stream); }
            XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            using var workbook = archive.GetEntry("xl/workbook.xml")!.Open();
            Check(XDocument.Load(workbook).Descendants(ns + "sheet").Count() == (single ? 1 : 9), "Excel mensual exporta secciones completas con XML válido");
            using var sheet = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open();
            var xml = XDocument.Load(sheet);
            Check(!xml.Descendants(ns + "f").Any() && !xml.ToString().Contains("guid-no-visible"), "Excel mensual conserva texto literal y omite GUID técnicos");
        }
        var pdf = ReporteMensualPdf.Create(report, "Empresa QA", "Sucursal QA", "Todos");
        var samplePdfPath = Environment.GetEnvironmentVariable("QA_REPORT_PDF_PATH");
        if (!string.IsNullOrWhiteSpace(samplePdfPath)) File.WriteAllBytes(samplePdfPath, pdf);
        Check(pdf.Length > 1000 && System.Text.Encoding.ASCII.GetString(pdf, 0, 5) == "%PDF-", "PDF mensual genera un documento válido");
    }

    public static async Task RunPostgresAsync(string connection)
    {
        var config = new NpgsqlConnectionStringBuilder(connection);
        if (config.Database is null || !config.Database.EndsWith("_test", StringComparison.Ordinal)) throw new InvalidOperationException("Solo se permite una base temporal _test.");
        await using var db = new ControlOperativoDbContext(new DbContextOptionsBuilder<ControlOperativoDbContext>().UseNpgsql(connection).Options);
        await using var transaction = await db.Database.BeginTransactionAsync();
        var prefix = "mensual-" + Guid.NewGuid().ToString("N");
        const string branch = "que-taco-1";
        var date = new DateOnly(2026, 11, 15);
        var created = new DateTime(2026, 11, 15, 12, 0, 0, DateTimeKind.Utc);
        var provider = prefix + "-proveedor";
        var debt = prefix + "-deuda";
        db.Proveedores.Add(new Proveedor { Id = provider, Nombre = "Proveedor mensual QA", Activo = true, CreatedAt = created, UpdatedAt = created });
        await db.SaveChangesAsync();
        db.CuentasPorPagar.Add(new CuentaPorPagar { Id = debt, SucursalId = branch, Proveedor = "Proveedor mensual QA", ProveedorId = provider, Fecha = date, Total = 200m, Pagado = 140m, UpdatedAt = created });
        await db.SaveChangesAsync();
        db.Compras.AddRange(new Compra { Id = prefix + "-compra", SucursalId = branch, Fecha = date, ProveedorId = provider, ProveedorNombre = "Proveedor mensual QA", Tipo = "Crédito", Total = 200m, CuentaPorPagarId = debt, CreatedAt = created },
            new Compra { Id = prefix + "-general", SucursalId = branch, Fecha = date, ProveedorNombre = "Proveedor libre QA", Tipo = "Contado", FormaPago = "Efectivo", Total = 20m, CreatedAt = created });
        db.PagosProveedor.AddRange(new PagoProveedor { Id = prefix + "-pago", SucursalId = branch, Fecha = date, CuentaPorPagarId = debt, TotalUtilizado = 60m, CreatedAt = created },
            new PagoProveedor { Id = prefix + "-futuro", SucursalId = branch, Fecha = date.AddMonths(1), CuentaPorPagarId = debt, TotalUtilizado = 80m, CreatedAt = created.AddMonths(1) });
        db.PagosAdministrativos.Add(new PagoAdministrativo { Id = prefix + "-gasto", SucursalId = branch, Fecha = date, Tipo = "Servicios", Monto = 10m, FormaPago = "Efectivo", CreatedBy = "admin-prueba", CreatedAt = created });
        db.GastosTurno.Add(new GastoTurnoRegistro { Id = prefix + "-gasto-turno", AperturaId = "turno-prueba",
            GastoJson = "{\"tipo\":\"Servicios\",\"cantidad\":7,\"formaPago\":\"Efectivo\",\"descripcion\":\"Gasto del turno\"}", CreatedAt = created });
        void Sale(string suffix, decimal gross, decimal discount, string method, DateTime timestamp, bool cancelled = false)
        {
            db.PosVentas.Add(new PosVenta { Id = prefix + suffix, SucursalId = branch, AperturaId = "turno-prueba", Subtotal = gross, DescuentoMonto = discount, Total = gross - discount,
                FormaPago = method, CreatedBy = "cajero-prueba", CreatedAt = timestamp, Estado = cancelled ? "Anulada" : "Completada", AnuladaAt = cancelled ? timestamp.AddMinutes(5) : null,
                OperacionId = Guid.NewGuid().ToString(), OrigenPedido = method == "PedidosYa" ? "PedidosYa" : "Restaurante" });
        }
        Sale("-efectivo", 120m, 20m, "Efectivo", created);
        Sale("-tarjeta", 50m, 0m, "Tarjeta", created);
        Sale("-pedidosya", 30m, 0m, "PedidosYa", created);
        Sale("-anulada", 25m, 0m, "Efectivo", created, true);
        Sale("-fin", 5m, 0m, "Efectivo", new(2026, 12, 1, 5, 59, 0, DateTimeKind.Utc));
        Sale("-siguiente", 999m, 0m, "Efectivo", new(2026, 12, 1, 6, 0, 0, DateTimeKind.Utc));
        await db.SaveChangesAsync();
        var repository = new ReporteMensualRepository(db);
        var report = await repository.ConsultarAsync(new(EmpresaOrganizacion.PrincipalId, [branch], 2026, 11), default);
        decimal? Kpi(string section, string key) => report.Secciones.Single(x => x.Clave == section).Indicadores.Single(x => x.Clave == key).Valor;
        Check(report.Secciones.Count == 9 && Kpi("control", "netas") == 185m, "Mensual separa métodos, anulaciones y cambio de mes de Guatemala");
        Check(Kpi("control", "generales") == 20m && Kpi("control", "proveedores") == 200m && Kpi("control", "gastos") == 17m && Kpi("control", "resultado") == -52m,
            "Mensual clasifica compras por catálogo y calcula el resultado aprobado");
        Check(report.Secciones.Single(x => x.Clave == "gastos").Filas.Any(x => x.Id == "gasto-turno:" + prefix + "-gasto-turno"),
            "Mensual ubica el gasto en el día registrado aunque el turno se haya abierto en otro mes");
        Check(Kpi("control", "pagos") == 97m && Kpi("control", "saldo") == 140m, "Mensual reconstruye saldo al corte y excluye pagos del mes siguiente");
        Check(report.Secciones.Single(x => x.Clave == "ventas").Filas.Count == 5, "Mensual conserva anuladas una sola vez para auditoría");
        var tarjeta = db.PosVentas.Local.Single(x => x.Id == prefix + "-tarjeta");
        tarjeta.Estado = "Anulada";
        tarjeta.AnuladaAt = created.AddMonths(1);
        await db.SaveChangesAsync();
        var alCorte = await repository.ConsultarAsync(new(EmpresaOrganizacion.PrincipalId, [branch], 2026, 11, Estado: "Completada"), default);
        Check(alCorte.Secciones.Single(x => x.Clave == "ventas").Filas.Any(x => x.Id == "venta:" + tarjeta.Id)
            && alCorte.Secciones.Single(x => x.Clave == "control").Indicadores.Single(x => x.Clave == "netas").Valor == 185m,
            "Mensual conserva el estado y los importes históricos ante anulaciones posteriores al corte");
        Check(db.ChangeTracker.Entries().All(x => x.State == EntityState.Unchanged), "Reporte mensual no modifica entidades operativas");
        try { await repository.ConsultarAsync(new("empresa-ajena", [branch], 2026, 11), default); throw new Exception("No rechazó empresa ajena."); }
        catch (UnauthorizedAccessException) { Console.WriteLine("OK: Mensual rechaza otra empresa"); }
        var http = new DefaultHttpContext { User = new(new ClaimsIdentity([new(ClaimTypes.Role, "admin"), new("empresa_id", EmpresaOrganizacion.PrincipalId), new("sucursal_id", branch)], "QA")) };
        var controller = new ReporteMensualController(db, repository, NullLogger<ReporteMensualController>.Instance) { ControllerContext = new() { HttpContext = http } };
        Check(await controller.Datos(new() { Mes = "2026-11", SucursalId = "que-taco-2" }, default) is ForbidResult, "Mensual impide manipular la sucursal");
        Check(await controller.Datos(new() { Mes = "2026-11", SucursalId = branch, Desde = new(2026, 10, 31) }, default) is BadRequestObjectResult, "Mensual rechaza rangos fuera del mes");
        await transaction.RollbackAsync();
    }
}
