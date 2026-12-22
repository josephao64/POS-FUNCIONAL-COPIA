using System.Reflection;
using System.Security.Claims;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Infrastructure.Persistence;
using ControlOperativo.Web.Controllers;
using ControlOperativo.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

internal static class BodegaCentralChecks
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception("Fallo check Bodega central: " + message);
        Console.WriteLine("OK: Bodega central · " + message);
    }

    private static void Reject<TException>(Action action, string message) where TException : Exception
    {
        try { action(); }
        catch (TException) { Console.WriteLine("OK: Bodega central · " + message); return; }
        throw new Exception("No se rechazó: " + message);
    }

    public static Task RunUnitAsync()
    {
        var super = new ActorInventario("u-sup", "super", "superadmin", null, "127.0.0.1");
        var bodega = new ActorInventario("u-bod", "bodega", "inventario", null, "127.0.0.1");
        var adminS1 = new ActorInventario("u-adm1", "admin1", "admin", "s1", "127.0.0.1");
        var abastecimientoS1 = new ActorInventario("u-abs1", "abastecimiento1", "abastecimiento", "s1", "127.0.0.1");
        var hoy = new DateOnly(2026, 11, 28);

        // 1. Autorización por rol y sucursal
        ReglasBodegaCentral.ExigirSuperadmin(super, "aprobar abono");
        Reject<UnauthorizedAccessException>(() => ReglasBodegaCentral.ExigirSuperadmin(bodega, "aprobar abono"), "usuario bodega no puede ejecutar operaciones exclusivas de superadmin");
        Reject<UnauthorizedAccessException>(() => ReglasBodegaCentral.ExigirSuperadmin(adminS1, "aprobar abono"), "admin de sucursal no puede autorizar abonos/ajustes de crédito");

        Check(ReglasBodegaCentral.ResolverSucursalParaPedido("s1", adminS1) == "s1", "admin crea pedidos para su propia sucursal");
        Reject<UnauthorizedAccessException>(() => ReglasBodegaCentral.ResolverSucursalParaPedido("s2", adminS1), "admin no puede crear pedidos para otra sucursal");
        Reject<InvalidOperationException>(() => ReglasBodegaCentral.ResolverSucursalParaPedido(UbicacionInventario.BodegaCentralId, super), "no se permiten pedidos cuya sucursal sea la bodega central");

        ReglasBodegaCentral.AutorizarRecepcionTraslado("Sucursal", "s1", adminS1);
        Reject<UnauthorizedAccessException>(() => ReglasBodegaCentral.AutorizarRecepcionTraslado("Sucursal", "s2", adminS1), "admin no puede recibir traslados de otra sucursal");
        Reject<UnauthorizedAccessException>(() => ReglasBodegaCentral.AutorizarRecepcionTraslado("Bodega", null, adminS1), "admin no puede recibir traslados destinados a bodega");
        Reject<UnauthorizedAccessException>(() => ReglasBodegaCentral.ValidarTransicionPedido("Solicitado", "Aprobado", null, abastecimientoS1), "abastecimiento no puede cambiar el estado administrativo del pedido");

        var abAuth = typeof(AbastecimientoController).GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>().Single();
        Check(abAuth.Roles?.Split(',').ToHashSet(StringComparer.Ordinal).SetEquals(["superadmin", "admin", "inventario", "abastecimiento", "encargado"]) == true,
            "AbastecimientoController autoriza superadmin, admin, inventario y abastecimiento");
        Check(typeof(AbastecimientoController).GetCustomAttributes(typeof(RouteAttribute), true).Cast<RouteAttribute>().Any(r => r.Template == "inventario/abastecimiento"),
            "AbastecimientoController publicado bajo /inventario/abastecimiento");
        var detallePedidoAction = typeof(AbastecimientoController).GetMethod(nameof(AbastecimientoController.DetallePedido));
        Check(detallePedidoAction is not null
            && detallePedidoAction.GetCustomAttributes(typeof(HttpGetAttribute), true).Cast<HttpGetAttribute>().Any(a => a.Template == "pedidos/{id}"),
            "AbastecimientoController expone GET /inventario/abastecimiento/pedidos/{id} para consultar e imprimir la orden de pedido");
        var abIndexParams = typeof(AbastecimientoController).GetMethod(nameof(AbastecimientoController.Index))?.GetParameters() ?? [];
        Check(abIndexParams.Any(p => p.Name == "repetirPedido"),
            "AbastecimientoController.Index soporta repetirPedido para duplicar órdenes previas de la sucursal");
        Check(ReglasBodegaCentral.FormatearFolioIncrementalPedido(1) == "PED-0001"
            && ReglasBodegaCentral.FormatearFolioIncrementalPedido(42) == "PED-0042"
            && ReglasBodegaCentral.FormatearFolioIncrementalPedido(10000) == "PED-10000",
            "Los pedidos a Bodega Central formatean folios incrementales consecutivos (PED-0001...)");
        ReglasBodegaCentral.ValidarEdicionPedido("Solicitado", "s1", adminS1);
        ReglasBodegaCentral.ValidarEdicionPedido("EnRevision", "s1", abastecimientoS1);
        ReglasBodegaCentral.ValidarEdicionPedido("Solicitado", "s2", super);
        Check(true, "permite editar pedidos no aprobados (Solicitado / EnRevision) dentro de la sucursal autorizada");
        Reject<InvalidOperationException>(() => ReglasBodegaCentral.ValidarEdicionPedido("Aprobado", "s1", adminS1), "impide editar un pedido una vez aprobado por Bodega central");
        Reject<InvalidOperationException>(() => ReglasBodegaCentral.ValidarEdicionPedido("Preparando", "s1", super), "impide editar un pedido en preparación");
        Reject<InvalidOperationException>(() => ReglasBodegaCentral.ValidarEdicionPedido("AtendidoTotal", "s1", adminS1), "impide editar un pedido ya atendido");
        Reject<UnauthorizedAccessException>(() => ReglasBodegaCentral.ValidarEdicionPedido("Solicitado", "s2", adminS1), "impide que admin edite pedidos de otra sucursal");
        Reject<UnauthorizedAccessException>(() => ReglasBodegaCentral.ValidarEdicionPedido("Solicitado", "s1", bodega), "usuario bodega no edita el pedido desde el flujo de sucursal");
        var editarPedidoAction = typeof(AbastecimientoController).GetMethod(nameof(AbastecimientoController.EditarPedido));
        var editarPedidoAuth = editarPedidoAction?.GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>().SingleOrDefault();
        Check(editarPedidoAction is not null
            && editarPedidoAuth?.Roles == "superadmin,admin,abastecimiento,encargado"
            && editarPedidoAction.GetCustomAttributes(typeof(HttpPostAttribute), true).Cast<HttpPostAttribute>().Any(a => a.Template == "pedidos/{id}/editar"),
            "AbastecimientoController expone POST /inventario/abastecimiento/pedidos/{id}/editar solo para superadmin, admin y abastecimiento");

        // 1b. Normalización de las 9 secciones de Bodega Central + compatibilidad con rutas anteriores
        Check(ReglasBodegaCentral.NormalizarPestanaBodega(null) == "dashboard"
            && ReglasBodegaCentral.NormalizarPestanaBodega("dashboard") == "dashboard"
            && ReglasBodegaCentral.NormalizarPestanaBodega("movimientos") == "movimientos"
            && ReglasBodegaCentral.NormalizarPestanaBodega("productos") == "productos"
            && ReglasBodegaCentral.NormalizarPestanaBodega("inventario") == "inventario"
            && ReglasBodegaCentral.NormalizarPestanaBodega("existencias") == "inventario"
            && ReglasBodegaCentral.NormalizarPestanaBodega("compras") == "cuentas-pagar"
            && ReglasBodegaCentral.NormalizarPestanaBodega("traslados") == "traslados"
            && ReglasBodegaCentral.NormalizarPestanaBodega("pedidos") == "traslados"
            && ReglasBodegaCentral.NormalizarPestanaBodega("reportes") == "reportes"
            && ReglasBodegaCentral.NormalizarPestanaBodega("auditoria") == "auditoria"
            && ReglasBodegaCentral.NormalizarPestanaBodega("credito") == "credito"
            && ReglasBodegaCentral.NormalizarPestanaBodega("cuentas-pagar") == "cuentas-pagar",
            "Bodega Central organiza las 9 secciones y conserva compatibilidad con enlaces heredados");

        Check(ReglasBodegaCentral.ResolverFlujoMovimiento("Compra", 10m, "c1", null, null, "Distribuidora GT") == ("Distribuidora GT", "Bodega central")
            && ReglasBodegaCentral.ResolverFlujoMovimiento("TrasladoSalida", -5m, "t1", "Bodega central", "Que Taco 1") == ("Bodega central", "Que Taco 1")
            && ReglasBodegaCentral.ResolverFlujoMovimiento("Devolucion", 5m, "TR-1", "Bodega central", "Que Taco 1") == ("Devolución (Que Taco 1)", "Bodega central")
            && ReglasBodegaCentral.ResolverFlujoMovimiento("Ajuste", -1m, "op1", null, null) == ("Bodega central", "Ajuste / salida")
            && ReglasBodegaCentral.ResolverFlujoMovimiento("Ajuste", 3m, "TOMA:123", null, null) == ("Toma física", "Bodega central")
            && ReglasBodegaCentral.ResolverFlujoMovimiento("Ajuste", -2m, "TOMA:123", null, null) == ("Bodega central", "Ajuste por toma física"),
            "Movimientos de Bodega Central resuelven origen y destino coherentes para auditoría");

        // 1c. Invariantes de lotes FEFO (salida por ajuste/toma, reversión sin exceder inicial y cierre de faltantes)
        var fefoAdj = ReglasBodegaCentral.CalcularDescuentoExcedenteLotesFefo(4m, [(1L, 3m), (2L, 7m)]);
        Check(fefoAdj.Count == 2 && fefoAdj[0] == (1L, 3m) && fefoAdj[1] == (2L, 3m)
            && ReglasBodegaCentral.CalcularDescuentoExcedenteLotesFefo(12m, [(1L, 3m), (2L, 7m)]).Count == 0,
            "Ajustes o tomas negativas descuentan excedente de lotes en orden FEFO sin dejar lotes mayores al stock");

        var restoreLots = ReglasBodegaCentral.CalcularRestauracionLotesAlRevertir(5m, [(1L, 0m, 3m), (2L, 5m, 7m)]);
        Check(restoreLots.Count == 2 && restoreLots[0] == (1L, 3m) && restoreLots[1] == (2L, 2m),
            "Reversión de traslado multi-lote respeta CantidadInicial de cada lote");

        Check(ReglasBodegaCentral.CalcularPendienteItemTraslado(10m, 8m, 0m, 2m) == 0m
            && ReglasBodegaCentral.CalcularPendienteItemTraslado(10m, 6m, 1m, 0m) == 3m
            && ReglasBodegaCentral.CalcularPendienteItemTraslado(10m, 8m, 2m, 0m) == 0m,
            "Pendiente de traslado descuenta unidades recibidas, dañadas y faltantes resueltos definitivamente");

        var prodIndexAuth = typeof(ProductosController).GetMethod(nameof(ProductosController.Index))!
            .GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>().SingleOrDefault();
        var prodClassAuth = typeof(ProductosController).GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>().Single();
        Check(prodClassAuth.Roles?.Split(',').Contains("inventario", StringComparer.Ordinal) == true
            && prodIndexAuth?.Roles?.Split(',').Contains("inventario", StringComparer.Ordinal) == false,
            "ProductosController permite al usuario de bodega reutilizar únicamente el modal de alta/edición sin abrir el módulo de sucursal");

        // 2. Lotes, alerta 15 días y bloqueo de lotes vencidos (FEFO)
        Check(ReglasBodegaCentral.EvaluarVencimientoLote(hoy.AddDays(-1), hoy) == ("Vencido", -1), "detecta lote vencido");
        Check(ReglasBodegaCentral.EvaluarVencimientoLote(hoy.AddDays(15), hoy) == ("PorVencer", 15), "detecta alerta a 15 días");
        Check(ReglasBodegaCentral.EvaluarVencimientoLote(hoy.AddDays(16), hoy) == ("Vigente", 16), "lote mayor a 15 días es vigente");
        Check(ReglasBodegaCentral.EvaluarVencimientoLote(null, hoy) == ("SinVencimiento", null), "lote sin fecha se clasifica sin vencimiento");
        Reject<InvalidOperationException>(() => ReglasBodegaCentral.ValidarLoteParaDespacho(hoy.AddDays(-1), hoy, "L-EXP"), "bloquea despacho de lote vencido");
        ReglasBodegaCentral.ValidarLoteParaDespacho(hoy, hoy, "L-HOY");
        Check(true, "permite despacho de lote vigente");

        // 3. Valor unitario interno y cálculo exacto de cargos por recepción parcial (Escenario 4: 8xQ15=120 y 2xQ15=30)
        ReglasBodegaCentral.ValidarValorUnitarioInterno(15.25m);
        Reject<InvalidOperationException>(() => ReglasBodegaCentral.ValidarValorUnitarioInterno(-0.01m), "rechaza valor unitario interno negativo");
        Reject<InvalidOperationException>(() => ReglasBodegaCentral.ValidarValorUnitarioInterno(1.12345m), "rechaza más de cuatro decimales en valor unitario interno");
        var cargo1 = ReglasBodegaCentral.CalcularCargoRecepcion([(8m, 15m)]);
        var cargo2 = ReglasBodegaCentral.CalcularCargoRecepcion([(2m, 15m)]);
        Check(cargo1 == 120m && cargo2 == 30m && cargo1 + cargo2 == 150m, "calcula cargos parciales exactos (Q120 + Q30 = Q150)");
        Check(ReglasBodegaCentral.CalcularEstadoCargoCredito(120m, 0m, 0m) == "Pendiente"
            && ReglasBodegaCentral.CalcularEstadoCargoCredito(120m, 0m, 50m) == "Parcial"
            && ReglasBodegaCentral.CalcularEstadoCargoCredito(120m, -20m, 100m) == "Pagado"
            && ReglasBodegaCentral.CalcularEstadoCargoCredito(120m, -120m, 0m, true) == "Anulado",
            "calcula correctamente estados de crédito interno (Pendiente, Parcial, Pagado, Anulado)");

        // 4. Máquina de estados de pedidos
        ReglasBodegaCentral.ValidarTransicionPedido("Solicitado", "EnRevision", null, bodega);
        ReglasBodegaCentral.ValidarTransicionPedido("EnRevision", "Aprobado", null, bodega);
        ReglasBodegaCentral.ValidarTransicionPedido("Solicitado", "Cancelado", "Cambio de requerimiento", bodega);
        Reject<InvalidOperationException>(() => ReglasBodegaCentral.ValidarTransicionPedido("Solicitado", "Rechazado", " ", bodega), "exige motivo obligatorio para rechazar pedido");
        Reject<UnauthorizedAccessException>(() => ReglasBodegaCentral.ValidarTransicionPedido("Solicitado", "Aprobado", null, adminS1), "admin no puede aprobar pedidos");
        Reject<UnauthorizedAccessException>(() => ReglasBodegaCentral.ValidarTransicionPedido("Solicitado", "Cancelado", "Ya no", adminS1), "admin solo puede ver el estado del pedido y no cancelarlo");
        Reject<UnauthorizedAccessException>(() => ReglasBodegaCentral.ValidarTransicionPedido("Solicitado", "Cancelado", "Ya no", abastecimientoS1), "abastecimiento no puede cancelar pedidos");

        // 5. Recepciones parciales múltiples e incidencias con motivo obligatorio
        ReglasBodegaCentral.ValidarItemRecepcionParcial("Salsa", 10m, new("p1", 8m, 0m, 0m, 0m, null));
        ReglasBodegaCentral.ValidarItemRecepcionParcial("Salsa", 2m, new("p1", 2m, 0m, 0m, 0m, null));
        Check(true, "permite primera recepción parcial (8/10) y segunda recepción del saldo (2/2)");
        Reject<InvalidOperationException>(() => ReglasBodegaCentral.ValidarItemRecepcionParcial("Salsa", 2m, new("p1", 3m, 0m, 0m, 0m, null)), "impide aceptar más que lo pendiente");
        Reject<InvalidOperationException>(() => ReglasBodegaCentral.ValidarItemRecepcionParcial("Salsa", 10m, new("p1", 8m, 2m, 0m, 0m, "")), "exige motivo cuando hay faltante");
        Reject<InvalidOperationException>(() => ReglasBodegaCentral.ValidarItemRecepcionParcial("Salsa", 10m, new("p1", 10m, 0m, 0m, 1m, "")), "exige motivo cuando hay sobrante");
        ReglasBodegaCentral.ValidarItemRecepcionParcial("Salsa", 10m, new("p1", 10m, 0m, 0m, 1m, "Caja adicional sin detallar"));
        Check(true, "acepta reporte de sobrante con motivo sin acreditar inventario automáticamente");

        // 6. Verificar protección de casing en DbContext para restricciones CHECK de PostgreSQL
        var field = typeof(ControlOperativoDbContext).GetField("PreserveStringCasing", BindingFlags.NonPublic | BindingFlags.Static);
        var preserved = (HashSet<string>?)field?.GetValue(null);
        Check(preserved is not null
            && preserved.Contains("OrigenTipo") && preserved.Contains("DestinoTipo")
            && preserved.Contains("EstadoRecepcion") && preserved.Contains("SobranteEstado")
            && preserved.Contains("FaltanteResolucion") && preserved.Contains("Moneda")
            && preserved.Contains("CanceladoPor") && preserved.Contains("SolicitadoPor")
            && preserved.Contains("RevisadoPor") && preserved.Contains("EditadoPor")
            && preserved.Contains("SobranteResueltoPor")
            && preserved.Contains("FaltanteResueltoPor"),
            "DbContext preserva casing exacto de campos enumerados y referencias de usuario de Bodega Central");

        // 7. Acceso de superadmin a toma física y operaciones de Bodega Central
        ReglasConteoInventario.Autorizar(UbicacionInventario.BodegaCentralId, super);
        ReglasConteoInventario.Autorizar(UbicacionInventario.BodegaCentralId, bodega);
        Reject<UnauthorizedAccessException>(() => ReglasConteoInventario.Autorizar(UbicacionInventario.BodegaCentralId, adminS1),
            "admin de sucursal no puede acceder a tomas físicas de Bodega Central");
        var superHttp = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "superadmin")], "qa"))
        };
        superHttp.Request.Headers.Cookie = $"{SucursalTrabajo.Cookie}=s1";
        Check(SucursalTrabajo.PermiteOperacion(superHttp, UbicacionInventario.BodegaCentralId)
            && SucursalTrabajo.PermiteOperacion(superHttp, "s1")
            && !SucursalTrabajo.PermiteOperacion(superHttp, "s2"),
            "superadmin puede operar sobre Bodega Central aun con sucursal de trabajo específica sin abrir otras sucursales");

        return Task.CompletedTask;
    }

    public static async Task RunPostgresAsync(string connection)
    {
        var cs = new NpgsqlConnectionStringBuilder(connection);
        if (cs.Database?.EndsWith("_bodega_test", StringComparison.Ordinal) != true || cs.Host is not ("localhost" or "127.0.0.1"))
            throw new InvalidOperationException("Solo se permite una base local terminada en _bodega_test.");

        var options = new DbContextOptionsBuilder<ControlOperativoDbContext>().UseNpgsql(connection).Options;
        await using var db = new ControlOperativoDbContext(options);
        if (!await db.Database.EnsureCreatedAsync()) throw new InvalidOperationException("La base de pruebas debe ser nueva y vacía.");

        await using (var migrationConnection = new NpgsqlConnection(connection))
        {
            await migrationConnection.OpenAsync();
            foreach (var file in new[] { "060_traslados_inventario.sql", "061_recepcion_cantidades_traslado.sql", "062_bodega_compras.sql", "063_bodega_central_integral.sql", "064_rol_abastecimiento.sql", "065_dashboard_preferencias.sql", "094_bodega_central_catalogo_empaques.sql", "096_bodega_central_costo_por_ubicacion.sql", "097_bodega_devoluciones.sql", "098_bodega_revaluaciones.sql", "099_bodega_equipos_autorizados.sql", "100_bodega_pedido_presentaciones.sql", "101_bodega_devoluciones_transito.sql", "102_bodega_control_inventario.sql", "103_bodega_costeo_valorizacion.sql", "104_bodega_compras_encargo_devoluciones.sql", "105_bodega_credito_anulacion_abonos.sql", "106_bodega_credito_saldo_inicial.sql", "107_bodega_conciliacion_contenido_variable.sql", "108_bodega_reservas_encargo.sql" })
            {
                var path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../backend/db/migrations", file));
                await using var command = new NpgsqlCommand(await File.ReadAllTextAsync(path), migrationConnection);
                await command.ExecuteNonQueryAsync();
            }
        }

        db.Sucursales.AddRange(
            Sucursal.Crear("s1", "Sucursal Centro", "", "", null, true, 0, 0, "turnos", "{}"),
            Sucursal.Crear("s2", "Sucursal Zona 10", "", "", null, true, 0, 0, "turnos", "{}"));
        db.Usuarios.AddRange(
            new UsuarioCuenta { Uid = "u-sup", Username = "super", Role = "superadmin", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow },
            new UsuarioCuenta { Uid = "u-bod", Username = "bodega", Role = "inventario", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow },
            new UsuarioCuenta { Uid = "u-adm1", Username = "admin1", Role = "admin", SucursalId = "s1", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow },
            new UsuarioCuenta { Uid = "u-abs1", Username = "abastecimiento1", Role = "abastecimiento", SucursalId = "s1", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow },
            new UsuarioCuenta { Uid = "u-abs2", Username = "abastecimiento2", Role = "abastecimiento", SucursalId = "s2", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });
        db.Proveedores.Add(new Proveedor { Id = "prov-1", Nombre = "Distribuidora QA", DiasCredito = 30, Activo = true, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });
        db.Productos.AddRange(
            new Producto { Id = "p1", Nombre = "ACEITE 5L", Unidad = "Galón", Categoria = "Insumos", Activo = true, Vendible = false, Tipo = "Insumo", CostoUnitario = 15m, UpdatedAt = DateTime.UtcNow },
            new Producto { Id = "p2", Nombre = "HARINA 1LB", Unidad = "Libra", Categoria = "Insumos", Activo = true, Vendible = false, Tipo = "Insumo", CostoUnitario = 4m, UpdatedAt = DateTime.UtcNow });
        foreach (var id in new[] { "p1", "p2" })
            db.ProductosBodega.Add(new InventarioBodegaProducto { ProductoId = id, Habilitado = true, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });
        Check(!ReglasBodegaCentral.EstaHabilitadoEnBodega("Insumo", null), "un insumo de restaurante requiere habilitación");
        Check(ReglasBodegaCentral.ConvertirAUnidadBase(135,100) == 13500 && ReglasBodegaCentral.ConvertirAUnidadBase(1,5000) == 5000, "bolsas por paquete y fardo");
        db.ExistenciasInventario.Add(new InventarioExistencia { SucursalId = "s1", ProductoId = "p2", Cantidad = 5m, UpdatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();

        var super = new ActorInventario("u-sup", "super", "superadmin", null, "127.0.0.1");
        var bodegaActor = new ActorInventario("u-bod", "bodega", "inventario", null, "127.0.0.1");
        var admin1 = new ActorInventario("u-adm1", "admin1", "admin", "s1", "127.0.0.1");
        var abastecimientoS1 = new ActorInventario("u-abs1", "abastecimiento1", "abastecimiento", "s1", "127.0.0.1");
        var abastecimientoS2 = new ActorInventario("u-abs2", "abastecimiento2", "abastecimiento", "s2", "127.0.0.1");
        var comprasRepo = new ComprasRepository(db);
        var repo = new BodegaCentralRepository(db);
        var hoy = FechaOperativa.Hoy;

        var pedidoS1 = await repo.CrearPedidoAsync(new CrearPedidoDatos("s1", "Pedido propio QA", [new("p2", 1m)]), abastecimientoS1, default);
        var pedidoS2 = await repo.CrearPedidoAsync(new CrearPedidoDatos("s2", "Pedido privado QA", [new("p2", 1m)]), abastecimientoS2, default);
        var caja = admin1 with { Rol = "viewer", PedidoDesdePos = true };
        var datosPos = new CrearPedidoDatos("s1", "Reposición local", [new("p2", 1.25m)]) { OperacionPos = Guid.NewGuid() };
        var idPos = await repo.CrearPedidoAsync(datosPos, caja, default);
        Check(idPos == await repo.CrearPedidoAsync(datosPos, caja, default), "reintentar pedido del POS conserva el mismo folio");
        var historialPos = await repo.ListarPedidosAsync(new FiltroPedidos("all"), caja, default);
        Check(historialPos.Count(x => x.Id == idPos) == 1 && historialPos.All(x => x.SucursalId == "s1"), "POS aísla pedidos de la sucursal");
        Reject<UnauthorizedAccessException>(() => ReglasBodegaCentral.ResolverSucursalParaPedido("s2", caja), "POS no puede solicitar para otra sucursal");
        Reject<UnauthorizedAccessException>(() => ReglasBodegaCentral.ValidarEdicionPedido("Solicitado", "s2", caja), "POS no edita otras sucursales");
        await repo.EditarPedidoAsync(new EditarPedidoDatos(idPos, "Editado", [new("p2", 2m)]), caja, default);
        Check((await repo.ObtenerPedidoAsync(idPos, caja, default))?.Items.Single().CantidadSolicitada == 2m, "POS edita un pedido pendiente");
        var pedidosS1 = await repo.ListarPedidosAsync(new FiltroPedidos("all"), abastecimientoS1, default);
        Check(pedidosS1.Any(p => p.Id == pedidoS1) && pedidosS1.All(p => p.SucursalId == "s1") && pedidosS1.All(p => p.Id != pedidoS2),
            "abastecimiento solo lista pedidos de su sucursal aunque solicite alcance global");
        var detailDenied = false;
        try { await repo.ObtenerPedidoAsync(pedidoS2, abastecimientoS1, default); }
        catch (UnauthorizedAccessException) { detailDenied = true; }
        Check(detailDenied, "abastecimiento no puede consultar el detalle de un pedido de otra sucursal");
        var stateDenied = false;
        try { await repo.ActualizarEstadoPedidoAsync(new ActualizarEstadoPedidoDatos(pedidoS2, "Aprobado"), abastecimientoS2, default); }
        catch (UnauthorizedAccessException) { stateDenied = true; }
        Check(stateDenied && await db.PedidosInventario.Where(x => x.Id == pedidoS2).Select(x => x.Estado).SingleAsync() == "Solicitado",
            "abastecimiento no puede aprobar pedidos ni alterar su estado administrativo");
        var pedidoCrossBranchDenied = false;
        try { await repo.CrearPedidoAsync(new CrearPedidoDatos("s1", "Intento fuera de sucursal", [new("p1", 1m)]), abastecimientoS2, default); }
        catch (UnauthorizedAccessException) { pedidoCrossBranchDenied = true; }
        Check(pedidoCrossBranchDenied, "abastecimiento no puede crear pedidos para otra sucursal manipulando el formulario");

        // Escenario 1: Compra a crédito en bodega con recepción parcial e idempotencia
        await repo.GuardarProductoBodegaAsync(new GuardarProductoBodegaDatos("p1", "ACEITE 5L", "Insumo", "Insumos", "Galón",
            null, null, 14m, 0m, null, "", true, [new(null, "Caja de cinco", "Caja", 5m)]), bodegaActor, default);
        var empaque = (await repo.ListarPresentacionesEmpaqueAsync("p1", true, default)).Single();
        var compraId = await comprasRepo.CrearAsync(
            new NuevaCompraDatos(UbicacionInventario.BodegaCentralId, "prov-1", "FAC-100", hoy, "Crédito", null, "Compra parcial QA",
                [new("p1", 2m, 70m, null, null, empaque.Id)], EmpresaCompradora: "SISTEMI CENTRAL", VencimientoCreditoManual: hoy.AddDays(30), RecepcionPendiente: true),
            "u-bod", "bodega", "inventario", null, "127.0.0.1", default);
        Check(!await db.ExistenciasBodega.AnyAsync(x => x.ProductoId == "p1"), "compra con recepción pendiente no acredita stock antes de confirmar");

        var itemId = await db.ItemsCompra.Where(i => i.CompraId == compraId).Select(i => i.Id).SingleAsync();
        var opRec1 = Guid.NewGuid().ToString("D");
        await repo.ConfirmarRecepcionCompraAsync(new ConfirmarRecepcionCompraDatos(compraId, opRec1, "Entrega 1", [new(itemId, 6m, "L-VIG", hoy.AddDays(20))]), bodegaActor, default);
        await repo.ConfirmarRecepcionCompraAsync(new ConfirmarRecepcionCompraDatos(compraId, opRec1, "Entrega 1", [new(itemId, 6m, "L-VIG", hoy.AddDays(20))]), bodegaActor, default);
        Check(await db.ExistenciasBodega.Where(x => x.ProductoId == "p1").Select(x => x.Cantidad).SingleAsync() == 6m, "recepción parcial de compra es idempotente y acredita 6 unidades");

        // Completar compra con un lote vencido para probar bloqueo FEFO después + otro vigente
        await repo.ConfirmarRecepcionCompraAsync(new ConfirmarRecepcionCompraDatos(compraId, Guid.NewGuid().ToString("D"), "Entrega 2", [new(itemId, 4m, "L-VIG-2", hoy.AddDays(10))]), bodegaActor, default);
        Check(await db.ExistenciasBodega.Where(x => x.ProductoId == "p1").Select(x => x.Cantidad).SingleAsync() == 10m, "segunda entrega completa compra (10 unidades)");

        // Escenario 2: Mínimos por ubicación y alertas FEFO (10 días <= 15)
        await repo.GuardarMinimoUbicacionAsync(new GuardarMinimoUbicacionDatos(UbicacionInventario.BodegaCentralId, "p1", 12m), bodegaActor, default);
        var alertas = await repo.ListarAlertasStockAsync(UbicacionInventario.BodegaCentralId, default);
        Check(alertas.Any(a => a.ProductoId == "p1" && a.Minimo == 12m), "alerta de mínimo por ubicación detecta stock <= mínimo");
        var lotes = await repo.ListarLotesBodegaAsync("p1", true, default);
        Check(lotes[0].CodigoLote == "L-VIG-2" && lotes[0].EstadoVencimiento == "PorVencer", "ordena lotes FEFO primero (10d antes de 20d) y alerta <= 15 días");

        // Escenario 3 & 4: Pedido -> Traslado con valor interno editable -> Recepciones parciales (8 y luego 2) + Sobrante + Crédito interno (Q112 + Q28 = Q140, al costo) + Abono + Ajuste
        var pedId = await repo.CrearPedidoAsync(new CrearPedidoDatos("s1", "Pedido semanal", [new("p1", 10m)]), admin1, default);
        await repo.ActualizarEstadoPedidoAsync(new ActualizarEstadoPedidoDatos(pedId, "Aprobado"), bodegaActor, default);
        var trId = await repo.GuardarODespacharTrasladoAsync(new GuardarTrasladoDatos(Guid.NewGuid().ToString("D"), "Bodega", null, "Sucursal", "s1", "Envío pedido",
            [new("p1", 2m, 15m, null, empaque.Id)], GuardarComoBorrador: false, PedidoId: pedId), bodegaActor, default);
        Check(await db.ExistenciasBodega.Where(x => x.ProductoId == "p1").Select(x => x.Cantidad).SingleAsync() == 0m, "despacho descuenta 10 unidades de bodega");

        var posEnvios = await repo.ListarTrasladosFiltradosAsync(new FiltroTraslados("all"), caja, default);
        Check(posEnvios.Any(t => t.Id == trId && t.TienePendienteRecepcion && t.RecibidoAt == null), "POS ve el envío pendiente de su pedido");
        var otraCaja = caja with { SucursalId = "s2", Rol = "superadmin" };
        Check(!(await repo.ListarTrasladosFiltradosAsync(new FiltroTraslados("s1"), otraCaja, default)).Any(t => t.Id == trId), "otra caja no ve el traslado");
        Reject<UnauthorizedAccessException>(() => ReglasBodegaCentral.AutorizarRecepcionTraslado("Sucursal", "s1", otraCaja), "POS restringe la recepción incluso para superadmin");
        // Recepción parcial 1: acepta 8, reporta 1 sobrante
        var recepcionPos = new RegistrarRecepcionTrasladoDatos(trId, Guid.NewGuid().ToString("D"), "Primera entrega", "", false,
            [new("p1", 8m, 0m, 0m, 1m, "Caja extra")]);
        var recTr1 = await repo.RegistrarRecepcionParcialAsync(recepcionPos, caja, default);
        Check(await repo.RegistrarRecepcionParcialAsync(recepcionPos, caja, default) == recTr1, "reintento de recepción POS no duplica existencias");
        var parcialPos = await repo.ObtenerTrasladoCompletoAsync(trId, caja, default);
        Check(parcialPos?.Traslado is { TienePendienteRecepcion: true, RecibidoAt: not null } && parcialPos.Recepciones.Count == 1,
            "POS conserva constancia y pendiente en recepción parcial");
        Check(await db.ExistenciasInventario.Where(x => x.SucursalId == "s1" && x.ProductoId == "p1").Select(x => x.Cantidad).SingleAsync() == 8m,
            "primera recepción acredita exactamente 8 y NO acredita el sobrante automáticamente");

        // Recepción parcial 2: acepta las 2 restantes
        await repo.RegistrarRecepcionParcialAsync(new RegistrarRecepcionTrasladoDatos(trId, Guid.NewGuid().ToString("D"), "Segunda entrega", "", false,
            [new("p1", 2m)]), admin1, default);
        Check(await db.ExistenciasInventario.Where(x => x.SucursalId == "s1" && x.ProductoId == "p1").Select(x => x.Cantidad).SingleAsync() == 10m,
            "segunda recepción acredita las 2 restantes (total 10)");

        var finalPos = await repo.ObtenerTrasladoCompletoAsync(trId, caja, default);
        Check(finalPos?.Traslado.TienePendienteRecepcion == false && finalPos.Recepciones.Count == 2, "POS muestra las dos constancias sin saldo pendiente");
        // Escenario 5: el encargado de una sucursal puede despachar un lote de varios productos
        // únicamente desde su propia sucursal hacia otra; el destino confirma lo recibido.
        var branchTransferId = await new TrasladosInventarioRepository(db).DespacharAsync(
            new CrearTrasladoDatos(Guid.NewGuid().ToString("D"), "Sucursal", "s1", "Sucursal", "s2", "Redistribución intersucursal QA",
                [new("p1", 3m), new("p2", 2m)]), abastecimientoS1, default);
        Check(await db.ExistenciasInventario.Where(x => x.SucursalId == "s1" && x.ProductoId == "p1").Select(x => x.Cantidad).SingleAsync() == 7m
            && await db.ExistenciasInventario.Where(x => x.SucursalId == "s1" && x.ProductoId == "p2").Select(x => x.Cantidad).SingleAsync() == 3m
            && !await db.ExistenciasInventario.AnyAsync(x => x.SucursalId == "s2" && x.ProductoId == "p1"),
            "envío de lote descuenta cada producto del origen y deja stock en tránsito hasta recibir");
        var crossOriginDenied = false;
        try
        {
            await new TrasladosInventarioRepository(db).DespacharAsync(
                new CrearTrasladoDatos(Guid.NewGuid().ToString("D"), "Sucursal", "s2", "Sucursal", "s1", "Origen manipulado",
                    [new("p2", 1m)]), abastecimientoS1, default);
        }
        catch (UnauthorizedAccessException) { crossOriginDenied = true; }
        var warehouseOriginDenied = false;
        try
        {
            await new TrasladosInventarioRepository(db).DespacharAsync(
                new CrearTrasladoDatos(Guid.NewGuid().ToString("D"), "Bodega", null, "Sucursal", "s2", "Bodega manipulada",
                    [new("p2", 1m)]), abastecimientoS1, default);
        }
        catch (UnauthorizedAccessException) { warehouseOriginDenied = true; }
        Check(crossOriginDenied && warehouseOriginDenied
            && !await db.TrasladosInventario.AnyAsync(x => x.Motivo == "Origen manipulado" || x.Motivo == "Bodega manipulada"),
            "abastecimiento no puede falsificar sucursal de origen ni despachar desde bodega");
        var visibleForDestination = await repo.ListarTrasladosFiltradosAsync(new FiltroTraslados("all"), abastecimientoS2, default);
        Check(visibleForDestination.Any(x => x.Id == branchTransferId) && visibleForDestination.All(x => x.Id != trId),
            "el destino ve sus traslados pero no pedidos enviados a otras sucursales");
        var unrelatedDetailDenied = false;
        try { await repo.ObtenerTrasladoCompletoAsync(trId, abastecimientoS2, default); }
        catch (UnauthorizedAccessException) { unrelatedDetailDenied = true; }
        Check(unrelatedDetailDenied, "el destino no puede abrir el detalle de un traslado ajeno a su sucursal");

        var receiptData = new RegistrarRecepcionTrasladoDatos(branchTransferId, Guid.NewGuid().ToString("D"), "Recepción con diferencia QA", "", true,
            [new("p1", 3m), new("p2", 1m, 1m, 0m, 0m, "Faltante confirmado")]);
        var replayDenied = false;
        try { await repo.RegistrarRecepcionParcialAsync(receiptData, abastecimientoS1, default); }
        catch (UnauthorizedAccessException) { replayDenied = true; }
        Check(replayDenied && !await db.RecepcionesTraslado.AnyAsync(x => x.OperacionId == receiptData.OperacionId),
            "una sucursal no puede confirmar ni reintentar recepción del traslado destinado a otra");
        var branchReceiptId = await repo.RegistrarRecepcionParcialAsync(receiptData, abastecimientoS2, default);
        Check(await db.TrasladosInventario.Where(x => x.Id == branchTransferId).Select(x => x.Estado).SingleAsync() == "RecibidoConDiferencia"
            && await db.ExistenciasInventario.Where(x => x.SucursalId == "s2" && x.ProductoId == "p1").Select(x => x.Cantidad).SingleAsync() == 3m
            && await db.ExistenciasInventario.Where(x => x.SucursalId == "s2" && x.ProductoId == "p2").Select(x => x.Cantidad).SingleAsync() == 1m
            && await db.RecepcionesTrasladoItems.AnyAsync(x => x.RecepcionId == branchReceiptId && x.ProductoId == "p2" && x.CantidadFaltante == 1m),
            "recepción del lote acredita cantidades reales y conserva faltante con estado de diferencia");
        var branchReceiptReplay = await repo.RegistrarRecepcionParcialAsync(receiptData, abastecimientoS2, default);
        Check(branchReceiptReplay == branchReceiptId
            && await db.RecepcionesTraslado.CountAsync(x => x.TrasladoId == branchTransferId) == 1
            && await db.CreditoInternoCargos.CountAsync(x => x.TrasladoId == branchTransferId) == 1,
            "reintento autorizado de recepción conserva idempotencia y no duplica movimientos ni cargos");

        // Desde Bodega Central se factura al costo (Q14), aunque se envíe otro valor interno: Q112 + Q28 = Q140, completamente separado de cuentas_por_pagar
        var estadoCuenta = await repo.ObtenerEstadoCuentaCreditoAsync("s1", null, null, null, admin1, default);
        Check(estadoCuenta.TotalCargos == 140m && estadoCuenta.SaldoPendiente == 140m && estadoCuenta.Cargos.Count == 2,
            "genera dos cargos automáticos vinculados a cada recepción al costo (Q112 y Q28 = Q140)");
        Check(await db.CuentasPorPagar.CountAsync(c => c.SucursalId == "s1") == 0,
            "crédito interno nunca contamina cuentas_por_pagar de proveedores");

        // Abono parcial (Q100) + ajuste por devolución (Q20) por superadmin -> saldo Q20
        await repo.RegistrarAbonoCreditoAsync(new RegistrarAbonoCreditoDatos(Guid.NewGuid().ToString("D"), "s1", hoy, 100m, "Transferencia", "REF-1", "Abono 1", ""), super, default);
        var cargo2Id = estadoCuenta.Cargos.Single(c => c.MontoOriginal == 28m).Id;
        await repo.RegistrarAjusteCreditoAsync(new RegistrarAjusteCreditoDatos(Guid.NewGuid().ToString("D"), cargo2Id, "Devolucion", 20m, "Devolución autorizada"), super, default);
        var ecFinal = await repo.ObtenerEstadoCuentaCreditoAsync("s1", null, null, null, super, default);
        Check(ecFinal.TotalAbonos == 100m && ecFinal.TotalAjustes == -20m && ecFinal.SaldoPendiente == 20m,
            "abono Q100 + ajuste devolución -Q20 dejan saldo exacto de Q20");

        // Escenario 6: admin de sucursal consulta pedidos en solo lectura (no cancela), crea producto rápido y envía lotes desde su propia sucursal
        var adminCancelDenied = false;
        try { await repo.ActualizarEstadoPedidoAsync(new ActualizarEstadoPedidoDatos(pedidoS1, "Cancelado", "Intento admin"), admin1, default); }
        catch (UnauthorizedAccessException) { adminCancelDenied = true; }
        Check(adminCancelDenied && await db.PedidosInventario.Where(x => x.Id == pedidoS1).Select(x => x.Estado).SingleAsync() == "Solicitado",
            "admin de sucursal solo visualiza estados de pedido y no puede cancelarlos");

        var quickProd = await new CargaInventarioRepository(db).CrearProductoRapidoAsync(
            new CrearProductoRapidoCargaDatos("s1", "SALSA RAPIDA QA", "Insumo", "Unidad", "", "SR-QA", "", 0m, 5m, false),
            admin1, default);
        Check(!string.IsNullOrWhiteSpace(quickProd.Id) && await db.Productos.AnyAsync(p => p.Id == quickProd.Id),
            "admin de sucursal puede crear producto rápido para agregar al pedido sin reiniciar el formulario");

        var adminBatchId = await new TrasladosInventarioRepository(db).DespacharAsync(
            new CrearTrasladoDatos(Guid.NewGuid().ToString("D"), "Sucursal", "s1", "Sucursal", "s2", "Envío por lote admin QA",
                [new("p1", 1m), new("p2", 1m)]), admin1, default);
        Check(!string.IsNullOrWhiteSpace(adminBatchId)
            && await db.ExistenciasInventario.Where(x => x.SucursalId == "s1" && x.ProductoId == "p1").Select(x => x.Cantidad).SingleAsync() == 6m
            && await db.ExistenciasInventario.Where(x => x.SucursalId == "s1" && x.ProductoId == "p2").Select(x => x.Cantidad).SingleAsync() == 2m,
            "admin de sucursal puede despachar envíos por lote con stock existente desde su sucursal hacia otra");

        var adminCrossOriginDenied = false;
        try
        {
            await new TrasladosInventarioRepository(db).DespacharAsync(
                new CrearTrasladoDatos(Guid.NewGuid().ToString("D"), "Sucursal", "s2", "Sucursal", "s1", "Origen ajeno admin",
                    [new("p1", 1m)]), admin1, default);
        }
        catch (UnauthorizedAccessException) { adminCrossOriginDenied = true; }
        var adminWarehouseDenied = false;
        try
        {
            await new TrasladosInventarioRepository(db).DespacharAsync(
                new CrearTrasladoDatos(Guid.NewGuid().ToString("D"), "Bodega", null, "Sucursal", "s2", "Bodega ajena admin",
                    [new("p1", 1m)]), admin1, default);
        }
        catch (UnauthorizedAccessException) { adminWarehouseDenied = true; }
        Check(adminCrossOriginDenied && adminWarehouseDenied,
            "admin de sucursal no puede despachar desde otra sucursal ni desde bodega central");

        // Escenario 7: Regresión de invariantes de lógica (2 lotes mismo producto en factura, ajuste negativo FEFO,
        // faltante resuelto bloquea doble recepción y cobertura completa de auditoría de Bodega Central)
        var multiLotCompraId = await comprasRepo.CrearAsync(
            new NuevaCompraDatos(UbicacionInventario.BodegaCentralId, "prov-1", "FAC-MULTILOTE", hoy, "Contado", "Efectivo", "Dos lotes mismo producto",
                [new("p2", 3m, 4m, "L-EXP", hoy.AddDays(-2)), new("p2", 7m, 4m, "L-OK", hoy.AddDays(30))],
                EmpresaCompradora: "SISTEMI CENTRAL", RecepcionPendiente: false),
            "u-sup", "super", "superadmin", null, "127.0.0.1", default);
        Check(!string.IsNullOrWhiteSpace(multiLotCompraId)
            && await db.ExistenciasBodega.Where(x => x.ProductoId == "p2").Select(x => x.Cantidad).SingleAsync() == 10m
            && await db.LotesBodega.Where(x => x.ProductoId == "p2").SumAsync(x => x.CantidadDisponible) == 10m,
            "compra con el mismo producto en dos líneas (2 lotes) acumula existencias sin error de clave duplicada");

        // Ajuste negativo de 4 unidades: debe dar de baja las 3 del lote vencido (L-EXP) y 1 de L-OK (quedan 6)
        await repo.RegistrarAjusteBodegaAsync(
            new RegistrarAjusteBodegaDatos(Guid.NewGuid().ToString("D"), "p2", -4m, "Baja de producto vencido y merma"),
            super, default);
        var p2StockAfterAdj = await db.ExistenciasBodega.Where(x => x.ProductoId == "p2").Select(x => x.Cantidad).SingleAsync();
        var p2LotsAfterAdj = await db.LotesBodega.Where(x => x.ProductoId == "p2").OrderBy(x => x.FechaVencimiento).ToListAsync();
        Check(p2StockAfterAdj == 6m
            && p2LotsAfterAdj.Single(l => l.CodigoLote == "L-EXP").CantidadDisponible == 0m
            && p2LotsAfterAdj.Single(l => l.CodigoLote == "L-OK").CantidadDisponible == 6m,
            "ajuste negativo en bodega descuenta primero lote vencido/FEFO y mantiene SUM(lotes) <= existencias");

        // Resolver el faltante de branchTransferId (p2: 1 faltante) como Devolucion -> ya no debe permitir doble recepción
        var faltanteItemId = await db.RecepcionesTrasladoItems
            .Where(x => x.RecepcionId == branchReceiptId && x.ProductoId == "p2" && x.CantidadFaltante == 1m)
            .Select(x => x.Id)
            .SingleAsync();
        await repo.ResolverFaltanteAsync(faltanteItemId, "Devolucion", "Devuelto a origen s1", super, default);
        var detalleTrasladoResuelto = await repo.ObtenerTrasladoCompletoAsync(branchTransferId, super, default);
        Check(detalleTrasladoResuelto is not null
            && detalleTrasladoResuelto.Items.Single(i => i.ProductoId == "p2").CantidadPendiente == 0m
            && !detalleTrasladoResuelto.Traslado.TienePendienteRecepcion,
            "resolver faltante como Devolución cierra el pendiente del traslado e impide doble recepción");

        var doubleReceiveBlocked = false;
        try
        {
            await repo.RegistrarRecepcionParcialAsync(
                new RegistrarRecepcionTrasladoDatos(branchTransferId, Guid.NewGuid().ToString("D"), "Intento doble recepción", "", false,
                    [new("p2", 1m)]),
                abastecimientoS2, default);
        }
        catch (InvalidOperationException) { doubleReceiveBlocked = true; }
        Check(doubleReceiveBlocked, "impide recibir nuevamente unidades cuyo faltante ya fue devuelto o ajustado");

        // Una baja por daño exige indicar el lote afectado.
        var loteDanado = await db.LotesBodega.Where(x => x.ProductoId == "p2" && x.CantidadDisponible > 0m).Select(x => x.Id).SingleAsync();
        await repo.RegistrarAjusteBodegaAsync(
            new RegistrarAjusteBodegaDatos(Guid.NewGuid().ToString("D"), "p2", -1m, "Empaque roto en almacén", LoteId: loteDanado, SubtipoSalida: "Danado"),
            super, default);
        Check(await db.ExistenciasBodega.Where(x => x.ProductoId == "p2").Select(x => x.Cantidad).SingleAsync() == 5m,
            "salida justificada por daño descuenta una unidad");
        var auditRows = await repo.ListarAuditoriaBodegaAsync(new FiltroAuditoriaBodega(Limite: 200), default);
        Check(auditRows.Any(a => a.Entidad == "InventarioTrasladoRecepcion")
            && auditRows.Any(a => a.Entidad == "InventarioBodegaAjuste")
            && auditRows.Any(a => a.Entidad == "InventarioBodegaSalida")
            && auditRows.Any(a => a.Entidad == "InventarioCreditoAbono")
            && auditRows.Any(a => a.Entidad == "InventarioCreditoAjuste"),
            "auditoría de Bodega Central incluye recepciones de sucursal, ajustes, abonos y ajustes de crédito");
    }
}

