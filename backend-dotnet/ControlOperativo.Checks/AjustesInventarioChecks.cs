using System.Security.Claims;
using System.Text.Json;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Infrastructure.Persistence;
using ControlOperativo.Web.Controllers;
using ControlOperativo.Web.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

internal static class AjustesInventarioChecks
{
    public static async Task RunUnitAsync()
    {
        static void Check(bool condition, string name)
        {
            if (!condition) throw new Exception($"Fallo check ajustes: {name}");
            Console.WriteLine("OK: " + name);
        }

        static void Reject<TEx>(Action action, string name) where TEx : Exception
        {
            try { action(); }
            catch (TEx) { Console.WriteLine("OK: " + name); return; }
            throw new Exception($"No se rechazó ({typeof(TEx).Name}): {name}");
        }

        Check(ReglasAjusteInventario.CalcularDelta("Entrada", 2.5m) == 2.5m, "Ajustes: entrada decimal exacta");
        Check(ReglasAjusteInventario.CalcularDelta("Salida", 1.125m) == -1.125m, "Ajustes: salida decimal exacta");
        Check(ReglasAjusteInventario.CalcularExistenciaPosterior(10m, -2.5m) == 7.5m, "Ajustes: saldo resultante exacto");

        Reject<InvalidOperationException>(() => ReglasAjusteInventario.CalcularDelta("Entrada", 0m), "Ajustes: rechaza cantidad cero");
        Reject<InvalidOperationException>(() => ReglasAjusteInventario.CalcularDelta("Salida", -1m), "Ajustes: rechaza cantidad negativa");
        Reject<InvalidOperationException>(() => ReglasAjusteInventario.CalcularDelta("Entrada", 0.0001m), "Ajustes: rechaza más de tres decimales");
        Reject<InvalidOperationException>(() => ReglasAjusteInventario.CalcularDelta("Traslado", 1m), "Ajustes: rechaza tipo inválido");
        Reject<InvalidOperationException>(() => ReglasAjusteInventario.CalcularExistenciaPosterior(2m, -2.001m), "Ajustes: impide existencia negativa");
        Reject<InvalidOperationException>(() => ReglasAjusteInventario.ValidarObservacion("   "), "Ajustes: motivo obligatorio");
        Reject<InvalidOperationException>(() => ReglasAjusteInventario.ValidarOperacionId("no-es-guid"), "Ajustes: OperacionId debe ser GUID");
        Reject<InvalidOperationException>(() => ReglasAjusteInventario.ValidarRangoFechas(new(2026, 11, 10), new(2026, 11, 5), new(2026, 11, 25)), "Ajustes: rechaza rango de fechas invertido");

        Check(ReglasAjusteInventario.NormalizarTamanoPagina(10) == 10, "Ajustes: tamaño de página 10 permitido");
        Check(ReglasAjusteInventario.NormalizarTamanoPagina(25) == 25, "Ajustes: tamaño de página 25 permitido");
        Check(ReglasAjusteInventario.NormalizarTamanoPagina(50) == 50, "Ajustes: tamaño de página 50 permitido");
        Check(ReglasAjusteInventario.NormalizarTamanoPagina(100) == 100, "Ajustes: tamaño de página 100 permitido");
        Check(ReglasAjusteInventario.NormalizarTamanoPagina(5) == 10 && ReglasAjusteInventario.NormalizarTamanoPagina(999) == 10, "Ajustes: tamaño inválido vuelve a 10");
        Check(ReglasAjusteInventario.NormalizarOrden("cantidad") == "cantidad" && ReglasAjusteInventario.NormalizarOrden("DROP TABLE") == "fecha", "Ajustes: lista blanca de columna de orden");
        Check(ReglasAjusteInventario.NormalizarDireccion("ASC") == "asc" && ReglasAjusteInventario.NormalizarDireccion("sideways") == "desc", "Ajustes: dirección de orden normalizada");
        Check(ReglasAjusteInventario.FormatearOrigen("AJUSTE:ENTRADA") == "Ajuste manual", "Ajustes: origen ajuste manual");
        Check(ReglasAjusteInventario.FormatearOrigen("TOMA:123") == "Toma física", "Ajustes: origen toma física");
        Check(ReglasAjusteInventario.FormatearOrigen(Guid.NewGuid().ToString("D")) == "Reversión de compra", "Ajustes: origen reversión de compra");
        var routeTemplates = typeof(AjustesInventarioController).GetCustomAttributes(typeof(RouteAttribute), true)
            .Cast<RouteAttribute>().Select(route => route.Template).ToArray();
        Check(routeTemplates.Contains("inventario/movimientos") && routeTemplates.Contains("inventario/ajustes"), "Movimientos: ruta nueva y compatibilidad anterior");
        Check(!typeof(ProductosController).GetMethods().Any(method => method.Name == "Inventario" && method.GetCustomAttributes(typeof(HttpPostAttribute), true).Length > 0),
            "Kardex: ficha de existencias no ofrece registro manual");

        var admin = new ActorInventario("u-admin", "admin", "admin", "s1", null);
        var viewer = new ActorInventario("u-cajero", "cajero", "viewer", "s1", null);
        var superadmin = new ActorInventario("u-super", "super", "superadmin", null, null);

        ReglasAjusteInventario.AutorizarConsulta("s1", admin);
        ReglasAjusteInventario.AutorizarRegistro("s1", admin);
        ReglasAjusteInventario.AutorizarConsulta("all", superadmin);
        ReglasAjusteInventario.AutorizarRegistro("s2", superadmin);
        Console.WriteLine("OK: Ajustes: permisos válidos de admin y superadmin");

        Reject<UnauthorizedAccessException>(() => ReglasAjusteInventario.AutorizarConsulta("all", admin), "Ajustes: admin no consulta todas las sucursales");
        Reject<UnauthorizedAccessException>(() => ReglasAjusteInventario.AutorizarRegistro("s2", admin), "Ajustes: admin no ajusta otra sucursal");
        Reject<UnauthorizedAccessException>(() => ReglasAjusteInventario.AutorizarRegistro("s1", viewer), "Ajustes: cajero rechazado");
        Reject<InvalidOperationException>(() => ReglasAjusteInventario.AutorizarRegistro("all", superadmin), "Ajustes: registro exige sucursal concreta");

        var fake = new FakeAjustesRepo();
        AjustesInventarioController MakeController(string role, string? branch)
        {
            var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, "u1"), new(ClaimTypes.Name, "tester"), new(ClaimTypes.Role, role) };
            if (branch is not null) claims.Add(new("sucursal_id", branch));
            var http = new DefaultHttpContext { User = new(new ClaimsIdentity(claims, "checks")) };
            return new AjustesInventarioController(new GestionarAjustesInventario(fake)) { ControllerContext = new() { HttpContext = http } };
        }

        Check(await MakeController("admin", "s1").Index("s2", null, null, null, null, 1, ct: default) is ForbidResult, "Ajustes MVC: admin no consulta otra sucursal");
        Check(await MakeController("admin", "s1").Index("all", null, null, null, null, 1, ct: default) is ForbidResult, "Ajustes MVC: admin no consulta alcance global");
        Check(await MakeController("admin", "s1").Productos("s2", "taco", default) is ForbidResult, "Ajustes MVC: buscador bloquea otra sucursal a admin");
        var badDateView = (ViewResult)await MakeController("admin", "s1").Index("s1", new(2026, 11, 20), new(2026, 11, 10), null, null, 1, ct: default);
        var badModel = (AjustesInventarioPageViewModel)badDateView.Model!;
        Check(!string.IsNullOrWhiteSpace(badModel.ErrorConsulta) && badModel.Historial is null, "Ajustes MVC: fechas invertidas muestran error sin totales engañosos");

        Check(await MakeController("admin", "s1").Historial("s2", null, null, null, null) is ForbidResult, "Ajustes Historial JSON: admin bloqueado en otra sucursal");
        Check(await MakeController("admin", "s1").Historial("all", null, null, null, null) is ForbidResult, "Ajustes Historial JSON: admin bloqueado en alcance global");
        Check(await MakeController("admin", "s1").Historial("s1", new(2026, 11, 20), new(2026, 11, 10), null, null) is BadRequestObjectResult, "Ajustes Historial JSON: fechas invertidas devuelven BadRequest");
        var okJson = await MakeController("admin", "s1").Historial("s1", null, null, null, null) as JsonResult;
        Check(okJson is not null && fake.UltimoFiltro?.TamanoPagina == 10 && fake.UltimoFiltro?.OrdenarPor == "fecha" && fake.UltimoFiltro?.Direccion == "desc", "Ajustes Historial JSON: consulta por defecto usa paginación de 10 y orden fecha desc");
    }

    public static async Task RunPostgresAsync(string connection)
    {
        var cs = new NpgsqlConnectionStringBuilder(connection);
        if (cs.Database?.EndsWith("_ajustes_test", StringComparison.Ordinal) != true || cs.Host is not ("localhost" or "127.0.0.1"))
            throw new InvalidOperationException("Solo una base local aislada terminada en _ajustes_test.");

        var options = new DbContextOptionsBuilder<ControlOperativoDbContext>().UseNpgsql(connection).Options;
        ControlOperativoDbContext Context() => new(options);
        var actor = new ActorInventario("admin-aj-test", "admin.qa", "admin", "s1", "127.0.0.1");

        await using (var db = Context())
        {
            if (!await db.Database.EnsureCreatedAsync())
                throw new InvalidOperationException("La base de prueba debe ser nueva y vacía.");
            var sql = await File.ReadAllTextAsync("backend/db/migrations/056_ajustes_inventario_historial.sql");
            await db.Database.ExecuteSqlRawAsync(sql);
            await db.Database.ExecuteSqlRawAsync(sql);
            db.Sucursales.Add(Sucursal.Crear("s1", "Sucursal QA", "", "", null, true, 0, 0, "turnos", "{}"));
            db.Sucursales.Add(Sucursal.Crear("s2", "Otra Sucursal", "", "", null, true, 0, 0, "turnos", "{}"));
            db.Usuarios.Add(new UsuarioCuenta { Uid = actor.Uid, Username = "admin.qa", Role = "admin", SucursalId = "s1" });
            db.Productos.Add(new Producto { Id = "p1", Nombre = "TOMATE ROMA", Codigo = "SKU-TOM-01", CodigoBarras = "7401001", Unidad = "KG", Categoria = "INSUMOS", Tipo = "Insumo", CostoUnitario = 12.50m, Activo = true, UpdatedAt = DateTime.UtcNow });
            db.Productos.Add(new Producto { Id = "p2", Nombre = "INACTIVO QA", Codigo = "SKU-OFF", Unidad = "Unidad", Categoria = "INSUMOS", Tipo = "NoTransformado", Activo = false, UpdatedAt = DateTime.UtcNow });
            // Registro histórico previo a la migración (existencia_anterior y posterior en NULL)
            db.MovimientosInventario.Add(new InventarioMovimiento
            {
                Id = "legacy-mov-1", SucursalId = "s1", ProductoId = "p1", Tipo = "Ajuste",
                Cantidad = 1m, CostoUnitario = 0m, Referencia = "", Observacion = "Ajuste histórico previo",
                ActorUid = null, CreatedAt = DateTime.UtcNow.AddMinutes(-10),
                ExistenciaAnterior = null, ExistenciaPosterior = null, OperacionId = null
            });
            await db.SaveChangesAsync();
        }

        async Task<T> Call<T>(Func<AjustesInventarioRepository, Task<T>> fn)
        {
            await using var db = Context();
            return await fn(new AjustesInventarioRepository(db));
        }
        static void Check(bool condition, string name)
        {
            if (!condition) throw new Exception(name);
            Console.WriteLine("OK: " + name);
        }

        var foundBySku = await Call(r => r.BuscarProductosAsync("s1", "SKU-TOM-01", actor, default));
        Check(foundBySku.Count == 1 && foundBySku[0].Id == "p1" && foundBySku[0].Existencia == 0m && foundBySku[0].Unidad == "KG", "PG Ajustes: búsqueda por código/SKU");

        var foundByName = await Call(r => r.BuscarProductosAsync("s1", "TOMATE", actor, default));
        Check(foundByName.Count == 1 && foundByName[0].Id == "p1", "PG Movimientos: búsqueda por nombre");

        var foundByBarcode = await Call(r => r.BuscarProductosAsync("s1", "7401001", actor, default));
        Check(foundByBarcode.Count == 1 && foundByBarcode[0].Id == "p1", "PG Ajustes: búsqueda por código de barras");

        var opIn = Guid.NewGuid().ToString("D");
        var resIn = await Call(r => r.RegistrarAsync(new("s1", "p1", "Entrada", 5.250m, "Ingreso inicial de bodega", opIn), actor, default));
        Check(!resIn.Duplicado && resIn.ExistenciaAnterior == 0m && resIn.ExistenciaPosterior == 5.250m, "PG Ajustes: entrada crea existencia ausente con trazabilidad");

        var resDup = await Call(r => r.RegistrarAsync(new("s1", "p1", "Entrada", 5.250m, "Ingreso inicial de bodega", opIn), actor, default));
        Check(resDup.Duplicado && resDup.MovimientoId == resIn.MovimientoId && resDup.ExistenciaPosterior == 5.250m, "PG Ajustes: idempotencia evita duplicación por OperacionId");

        var opOut = Guid.NewGuid().ToString("D");
        var resOut = await Call(r => r.RegistrarAsync(new("s1", "p1", "Salida", 2.250m, "Merma verificada", opOut), actor, default));
        Check(!resOut.Duplicado && resOut.ExistenciaAnterior == 5.250m && resOut.ExistenciaPosterior == 3.000m, "PG Ajustes: salida descuenta existencia correctamente");

        try
        {
            await Call(r => r.RegistrarAsync(new("s1", "p1", "Salida", 5m, "Exceso", Guid.NewGuid().ToString("D")), actor, default));
            throw new Exception("No rechazó salida mayor al stock");
        }
        catch (InvalidOperationException) { Console.WriteLine("OK: PG Ajustes: salida mayor al stock rechazada"); }

        try
        {
            await Call(r => r.RegistrarAsync(new("s1", "p2", "Entrada", 1m, "Producto inactivo", Guid.NewGuid().ToString("D")), actor, default));
            throw new Exception("No rechazó producto inactivo");
        }
        catch (InvalidOperationException) { Console.WriteLine("OK: PG Ajustes: producto inactivo rechazado"); }

        var hoy = FechaOperativa.Hoy;
        var histAll = await Call(r => r.ConsultarHistorialAsync(new(hoy.AddDays(-1), hoy, "s1", "", "", 1, 50), actor, default));
        Check(histAll.TotalRegistros == 3 && histAll.TotalEntradas == 2 && histAll.TotalSalidas == 1, "PG Ajustes: historial incluye nuevos y legados");
        Check(histAll.Filas.Any(f => f.Id == "legacy-mov-1" && f.ExistenciaAnterior is null && f.UsuarioResponsable == "Sistema"), "PG Ajustes: compatibilidad con registros históricos NULL");
        Check(histAll.Filas.Any(f => f.Id == resOut.MovimientoId && f.ExistenciaAnterior == 5.250m && f.ExistenciaPosterior == 3.000m && f.UsuarioResponsable == "admin.qa"), "PG Ajustes: historial muestra saldos y responsable");

        var histSalidas = await Call(r => r.ConsultarHistorialAsync(new(hoy.AddDays(-1), hoy, "s1", "Salida", "SKU-TOM-01", 1, 50), actor, default));
        Check(histSalidas.TotalRegistros == 1 && histSalidas.Filas[0].Cantidad == -2.250m, "PG Ajustes: filtro por tipo Salida y SKU");

        for (var i = 1; i <= 10; i++)
        {
            await Call(r => r.RegistrarAsync(new("s1", "p1", "Entrada", i, $"Lote extra {i}", Guid.NewGuid().ToString("D")), actor, default));
        }

        var page1 = await Call(r => r.ConsultarHistorialAsync(new(hoy.AddDays(-1), hoy, "s1", "", ""), actor, default));
        Check(page1.TamanoPagina == 10 && page1.TotalRegistros == 13 && page1.Filas.Count == 10, "PG Ajustes: tamaño por defecto 10 y total 13");
        var page2 = await Call(r => r.ConsultarHistorialAsync(new(hoy.AddDays(-1), hoy, "s1", "", "", 2, 10), actor, default));
        Check(page2.Pagina == 2 && page2.Filas.Count == 3 && page1.Filas.Select(f => f.Id).Intersect(page2.Filas.Select(f => f.Id)).Count() == 0, "PG Ajustes: segunda página sin traslapes");
        var page25 = await Call(r => r.ConsultarHistorialAsync(new(hoy.AddDays(-1), hoy, "s1", "", "", 1, 25), actor, default));
        Check(page25.TamanoPagina == 25 && page25.Filas.Count == 13, "PG Ajustes: tamaño configurable a 25");
        var byQtyAsc = await Call(r => r.ConsultarHistorialAsync(new(hoy.AddDays(-1), hoy, "s1", "", "", 1, 10, "cantidad", "asc"), actor, default));
        Check(byQtyAsc.Filas[0].Cantidad == -2.250m, "PG Ajustes: orden servidor por cantidad ascendente");
        var byQtyDesc = await Call(r => r.ConsultarHistorialAsync(new(hoy.AddDays(-1), hoy, "s1", "", "", 1, 10, "cantidad", "desc"), actor, default));
        Check(byQtyDesc.Filas[0].Cantidad == 10m, "PG Ajustes: orden servidor por cantidad descendente");

        await using (var db = Context())
        {
            Check((await db.ExistenciasInventario.SingleAsync(x => x.SucursalId == "s1" && x.ProductoId == "p1")).Cantidad == 58.000m, "PG Ajustes: existencia final íntegra");
            Check((await db.Productos.SingleAsync(x => x.Id == "p1")).CostoUnitario == 12.50m, "PG Ajustes: costo unitario del producto no alterado");
            Check(await db.Bitacora.CountAsync(x => x.Modulo == "Inventario" && x.Ruta == "/inventario/movimientos") == 12, "PG Movimientos: bitácora registrada sin duplicados");
            var audit = await db.Bitacora.SingleAsync(x => x.Modulo == "Inventario" && x.Accion == "Ajuste de salida");
            using var previous = JsonDocument.Parse(audit.DatosAnteriores!);
            using var current = JsonDocument.Parse(audit.DatosNuevos!);
            Check(previous.RootElement.GetProperty("existencia").GetDecimal() == 5.250m
                && current.RootElement.GetProperty("existencia").GetDecimal() == 3m,
                "PG Movimientos: bitácora conserva existencias anterior y posterior");
        }
        Console.WriteLine("OK: migración 056 repetible y módulo de ajustes verificados en PostgreSQL aislado.");
    }

    private sealed class FakeAjustesRepo : IAjustesInventarioRepository
    {
        public FiltroHistorialAjustes? UltimoFiltro { get; private set; }
        public Task<IReadOnlyList<SucursalOpcion>> SucursalesActivasAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<SucursalOpcion>>([new("s1", "Sucursal 1"), new("s2", "Sucursal 2")]);
        public Task<IReadOnlyList<ProductoAjusteOpcion>> BuscarProductosAsync(string sucursalId, string consulta, ActorInventario actor, CancellationToken ct)
        {
            ReglasAjusteInventario.AutorizarRegistro(sucursalId, actor);
            return Task.FromResult<IReadOnlyList<ProductoAjusteOpcion>>([]);
        }
        public Task<ResultadoAjusteInventario> RegistrarAsync(RegistrarAjusteDatos datos, ActorInventario actor, CancellationToken ct) =>
            throw new NotSupportedException();
        public Task<HistorialAjustesResultado> ConsultarHistorialAsync(FiltroHistorialAjustes filtro, ActorInventario actor, CancellationToken ct)
        {
            ReglasAjusteInventario.AutorizarConsulta(filtro.SucursalId, actor);
            ReglasAjusteInventario.ValidarRangoFechas(filtro.Desde, filtro.Hasta, FechaOperativa.Hoy);
            UltimoFiltro = filtro;
            return Task.FromResult(new HistorialAjustesResultado([], 0, 1, ReglasAjusteInventario.NormalizarTamanoPagina(filtro.TamanoPagina), 0, 0, filtro.OrdenarPor, filtro.Direccion));
        }
    }
}
