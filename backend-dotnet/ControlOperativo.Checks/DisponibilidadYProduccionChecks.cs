using System.Security.Claims;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Infrastructure.Persistence;
using ControlOperativo.Infrastructure.Security;
using ControlOperativo.Web.Controllers;
using ControlOperativo.Web.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;

static class DisponibilidadYProduccionChecks
{
    public static void RunUnit()
    {
        static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception("FALLO: " + message);
            Console.WriteLine("OK: " + message);
        }

        var nodoTortita = new RecetaReglas.RecetaExpansionNodo(
            "tortita", "TORTITA DE CARNE", 10m, true,
            [
                new RecetaReglas.RecetaExpansionLinea("carne", "CARNE MOLIDA", "Libra", 2m, 30m, RecetaReglas.ModalidadInsumo),
                new RecetaReglas.RecetaExpansionLinea("sal", "SAL", "Onza", 1m, 2m, RecetaReglas.ModalidadInsumo)
            ]);
        var nodoSalsa = new RecetaReglas.RecetaExpansionNodo(
            "salsa", "SALSA FRESCA", 10m, true,
            [
                new RecetaReglas.RecetaExpansionLinea("tomate", "TOMATE", "Libra", 2m, 8m, RecetaReglas.ModalidadInsumo)
            ]);
        var nodoHamb = new RecetaReglas.RecetaExpansionNodo(
            "hamb", "HAMBURGUESA", 1m, true,
            [
                new RecetaReglas.RecetaExpansionLinea("tortita", "TORTITA DE CARNE", "Unidad", 1m, 6.2m, RecetaReglas.ModalidadInsumo),
                new RecetaReglas.RecetaExpansionLinea("pan", "PAN", "Unidad", 1m, 2.5m, RecetaReglas.ModalidadInsumo),
                new RecetaReglas.RecetaExpansionLinea("salsa", "SALSA FRESCA", "Porción", 1m, 0m, RecetaReglas.ModalidadSubrecetaMomento)
            ]);
        var mapa = new Dictionary<string, RecetaReglas.RecetaExpansionNodo>(StringComparer.Ordinal)
        {
            ["tortita"] = nodoTortita,
            ["salsa"] = nodoSalsa
        };

        // 1. Insumo elaborado sin stock, pero con materias primas listas para producir 20 tortitas
        var stocks1 = new Dictionary<string, decimal>(StringComparer.Ordinal)
        {
            ["tortita"] = 0m,
            ["carne"] = 4m,
            ["sal"] = 5m,
            ["pan"] = 15m,
            ["tomate"] = 4m
        };
        var ev1 = RecetaReglas.EvaluarDisponibilidad(nodoHamb, stocks1, mapa);
        Check(ev1.Disponible == 0m && ev1.Faltantes.Count == 1,
            "EvaluarDisponibilidad detecta exactamente 1 faltante cuando falta solo la tortita elaborada");
        Check(ev1.Faltantes[0].ProductoId == "tortita"
            && ev1.Faltantes[0].RequiereProduccion
            && ev1.Faltantes[0].DisponibleParaProducir == 20m,
            $"Diagnóstico indica que TORTITA DE CARNE requiere producción y hay materia prima para 20 unidades (obtenido: {ev1.Faltantes[0].DisponibleParaProducir})");

        // 2. Ingrediente parcial en subreceta al momento (tomate 0.1 / 0.2 -> 0.5 hamburguesa)
        var stocks2 = new Dictionary<string, decimal>(StringComparer.Ordinal)
        {
            ["tortita"] = 10m,
            ["pan"] = 10m,
            ["tomate"] = 0.1m
        };
        var ev2 = RecetaReglas.EvaluarDisponibilidad(nodoHamb, stocks2, mapa);
        Check(ev2.Disponible == 0.500m && ev2.Faltantes.Count == 1,
            "EvaluarDisponibilidad conserva cálculo 0.5 y reporta faltante para completar 1 unidad");
        Check(ev2.Faltantes[0].ProductoId == "tomate"
            && ev2.Faltantes[0].OrigenSubreceta == "SALSA FRESCA"
            && ev2.Faltantes[0].Disponible == 0.1m
            && ev2.Faltantes[0].Requerido == 0.2m,
            "Diagnóstico identifica TOMATE como faltante de la subreceta SALSA FRESCA (0.1 / 0.2 Libra)");

        // 3. Todo disponible -> cero faltantes
        stocks2["tomate"] = 4m;
        var ev3 = RecetaReglas.EvaluarDisponibilidad(nodoHamb, stocks2, mapa);
        Check(ev3.Disponible == 10m && ev3.Faltantes.Count == 0,
            "EvaluarDisponibilidad devuelve 10 unidades disponibles y 0 faltantes cuando todo alcanza");

        // 4. Receta inactiva reporta motivo explícito
        var evInactiva = RecetaReglas.EvaluarDisponibilidad(nodoHamb with { Activa = false }, stocks2, mapa);
        Check(evInactiva.Disponible == 0m && evInactiva.Faltantes.Count == 1 && evInactiva.Faltantes[0].Motivo.Contains("inactiva", StringComparison.OrdinalIgnoreCase),
            "EvaluarDisponibilidad explica explícitamente cuando la receta está inactiva");
    }

    public static async Task RunPostgresAsync(string connectionString)
    {
        var options = new DbContextOptionsBuilder<ControlOperativoDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        ControlOperativoDbContext NewDb() => new(options);
        static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception("FALLO: " + message);
            Console.WriteLine("OK: " + message);
        }
        static async Task RejectAsync<TException>(Func<Task> action, string message, string? fragment = null) where TException : Exception
        {
            try { await action(); }
            catch (TException ex)
            {
                if (!string.IsNullOrEmpty(fragment) && !ex.Message.Contains(fragment, StringComparison.OrdinalIgnoreCase))
                    throw new Exception($"FALLO: {message} (mensaje inesperado: {ex.Message})");
                Console.WriteLine("OK: " + message);
                return;
            }
            throw new Exception("FALLO (se esperaba rechazo): " + message);
        }

        var tag = Guid.NewGuid().ToString("N")[..8];
        var branchId = $"qa-disp-suc-{tag}";
        var adminUid = $"qa-disp-adm-{tag}";
        var cashierUid = $"qa-disp-caj-{tag}";
        var turnoId = "dia";
        var todayGt = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));

        var ingCarneId = $"qa-disp-carne-{tag}";
        var ingSalId = $"qa-disp-sal-{tag}";
        var ingPanId = $"qa-disp-pan-{tag}";
        var ingTomateId = $"qa-disp-tomate-{tag}";
        var prodHambId = $"qa-disp-hamb-{tag}";
        var prodEmpanadaId = $"qa-disp-emp-{tag}";

        var createdProductIds = new List<string>
        {
            ingCarneId, ingSalId, ingPanId, ingTomateId, prodHambId, prodEmpanadaId
        };

        try
        {
            // 1. Setup isolated branch, users, open shift, products (0 initial stock)
            await using (var setup = NewDb())
            {
                setup.Sucursales.Add(Sucursal.Crear(branchId, $"Sucursal Disp QA {tag}", "QA Corp", "Zona 1", null, true, 0, 0, "turnos", "{}"));
                await setup.SaveChangesAsync();

                var hash = PasswordHashService.Hash("Clave-Disp-123!");
                setup.Usuarios.AddRange(
                    new UsuarioCuenta { Uid = adminUid, Username = $"adm_disp_{tag}", Email = $"ad_{tag}@qa.local", EmailLower = $"ad_{tag}@qa.local", Role = "admin", SucursalId = branchId, PasswordHash = hash, TokenVersion = 1, CreatedAt = DateTime.UtcNow },
                    new UsuarioCuenta { Uid = cashierUid, Username = $"caj_disp_{tag}", Email = $"cd_{tag}@qa.local", EmailLower = $"cd_{tag}@qa.local", Role = "viewer", SucursalId = branchId, PasswordHash = hash, TokenVersion = 1, CreatedAt = DateTime.UtcNow });

                if (!await setup.TurnosCaja.AnyAsync(t => t.Id == turnoId))
                    setup.TurnosCaja.Add(new TurnoCaja { Id = turnoId, Nombre = "Día Disp", Orden = 99, Activo = true });
                var cashboxId=$"qa-disp-caja-{tag}";
                setup.CajasFisicas.Add(new CajaFisica{Id=cashboxId,SucursalId=branchId,Nombre=$"Caja Disp {tag}",Terminal=$"DISP-{tag}",Activa=true,CreatedAt=DateTime.UtcNow,UpdatedAt=DateTime.UtcNow});

                setup.Productos.AddRange(
                    new Producto { Id = ingCarneId, Codigo = $"CRN-{tag}", CodigoBarras = "", Nombre = $"CARNE MOLIDA {tag}", Unidad = "Libra", Categoria = "Insumos", Activo = true, Vendible = false, Tipo = "Insumo", PrecioVenta = 0, CostoUnitario = 30m, UpdatedAt = DateTime.UtcNow },
                    new Producto { Id = ingSalId, Codigo = $"SAL-{tag}", CodigoBarras = "", Nombre = $"SAL {tag}", Unidad = "Onza", Categoria = "Insumos", Activo = true, Vendible = false, Tipo = "Insumo", PrecioVenta = 0, CostoUnitario = 2m, UpdatedAt = DateTime.UtcNow },
                    new Producto { Id = ingPanId, Codigo = $"PAN-{tag}", CodigoBarras = "", Nombre = $"PAN {tag}", Unidad = "Unidad", Categoria = "Insumos", Activo = true, Vendible = false, Tipo = "Insumo", PrecioVenta = 0, CostoUnitario = 2.5m, UpdatedAt = DateTime.UtcNow },
                    new Producto { Id = ingTomateId, Codigo = $"TOM-{tag}", CodigoBarras = "", Nombre = $"TOMATE {tag}", Unidad = "Libra", Categoria = "Insumos", Activo = true, Vendible = false, Tipo = "Insumo", PrecioVenta = 0, CostoUnitario = 8m, UpdatedAt = DateTime.UtcNow },
                    new Producto { Id = prodHambId, Codigo = $"HMB-{tag}", CodigoBarras = "", Nombre = $"HAMBURGUESA DISP {tag}", Unidad = "Unidad", Categoria = "HAMBURGUESAS", Activo = true, Vendible = true, Tipo = "Transformado", PrecioVenta = 45m, CostoUnitario = 0, RequiereCocina = true, TiempoEstimadoMinutos = 6, UpdatedAt = DateTime.UtcNow },
                    new Producto { Id = prodEmpanadaId, Codigo = $"EMP-{tag}", CodigoBarras = "", Nombre = $"EMPANADA LOTE {tag}", Unidad = "Unidad", Categoria = "ANTOJITOS", Activo = true, Vendible = true, Tipo = "Transformado", PrecioVenta = 18m, CostoUnitario = 0, RequiereCocina = false, UpdatedAt = DateTime.UtcNow });
                await setup.SaveChangesAsync();

                await new CajaRepository(setup).AbrirAsync(
                    CajaArqueoFixture.Apertura(todayGt, branchId, turnoId, cashboxId, 100m),
                    cashierUid, $"caj_disp_{tag}", "viewer", "127.0.0.1", default);
            }

            // 2. Crear subrecetas TORTITA DE CARNE y SALSA FRESCA + recetas HAMBURGUESA (venta) y EMPANADA (produccion)
            string subTortitaProdId, subSalsaProdId, recTortitaId, recEmpanadaId, recHambId;
            await using (var db = NewDb())
            {
                var recRepo = new RecetasRepository(db);
                var tortitaName = $"TORTITA DE CARNE {tag}";
                var salsaName = $"SALSA FRESCA {tag}";

                await recRepo.GuardarAsync(
                    new GuardarReceta("", 10m, "produccion", true, [],
                        [
                            new IngredienteRecetaEntrada(ingCarneId, 2m, false, RecetaReglas.ModalidadInsumo),
                            new IngredienteRecetaEntrada(ingSalId, 1m, false, RecetaReglas.ModalidadInsumo)
                        ],
                        "Formar 10 tortitas.", EsSubreceta: true, NombreSubreceta: tortitaName, UnidadSubreceta: "Unidad"),
                    adminUid, $"adm_disp_{tag}", "admin", "127.0.0.1", default);

                await recRepo.GuardarAsync(
                    new GuardarReceta("", 10m, "produccion", true, [],
                        [new IngredienteRecetaEntrada(ingTomateId, 2m, false, RecetaReglas.ModalidadInsumo)],
                        "Licuar tomate.", EsSubreceta: true, NombreSubreceta: salsaName, UnidadSubreceta: "Porción"),
                    adminUid, $"adm_disp_{tag}", "admin", "127.0.0.1", default);

                var all = await recRepo.ListarAsync(default);
                var recTortita = all.Single(r => r.EsSubreceta && r.Nombre.Equals(tortitaName, StringComparison.OrdinalIgnoreCase));
                var recSalsa = all.Single(r => r.EsSubreceta && r.Nombre.Equals(salsaName, StringComparison.OrdinalIgnoreCase));
                recTortitaId = recTortita.Id;
                subTortitaProdId = recTortita.ProductoId;
                subSalsaProdId = recSalsa.ProductoId;
                createdProductIds.AddRange([subTortitaProdId, subSalsaProdId]);

                await recRepo.GuardarAsync(
                    new GuardarReceta(prodHambId, 1m, "venta", true, [],
                        [
                            new IngredienteRecetaEntrada(subTortitaProdId, 1m, false, RecetaReglas.ModalidadInsumo),
                            new IngredienteRecetaEntrada(ingPanId, 1m, false, RecetaReglas.ModalidadInsumo),
                            new IngredienteRecetaEntrada(subSalsaProdId, 1m, false, RecetaReglas.ModalidadSubrecetaMomento)
                        ],
                        "Armar hamburguesa.", EsSubreceta: false, DesdeCatalogoRecetas: true, NombreReceta: $"REC HAMB {tag}"),
                    adminUid, $"adm_disp_{tag}", "admin", "127.0.0.1", default);

                await recRepo.GuardarAsync(
                    new GuardarReceta(prodEmpanadaId, 5m, "produccion", true, [],
                        [new IngredienteRecetaEntrada(ingCarneId, 1m, false, RecetaReglas.ModalidadInsumo)],
                        "Hornear 5 empanadas.", EsSubreceta: false, DesdeCatalogoRecetas: true, NombreReceta: $"REC EMPANADA {tag}"),
                    adminUid, $"adm_disp_{tag}", "admin", "127.0.0.1", default);

                var after = await recRepo.ListarAsync(default);
                recHambId = after.Single(r => r.ProductoId == prodHambId).Id;
                recEmpanadaId = after.Single(r => r.ProductoId == prodEmpanadaId).Id;
                Check(after.Single(r => r.Id == recEmpanadaId).ModoConsumo == "produccion",
                    "Guardar receta desde catálogo conserva ModoConsumo='produccion' (preparación anticipada)");
            }

            // 3. POS inicial (0 inventario): lista faltantes concretos
            string invVersion0;
            await using (var db = NewDb())
            {
                var ctx0 = (await new PosRepository(db).ContextoAsync(cashierUid, default))!;
                invVersion0 = ctx0.InventarioVersion;
                var hamb0 = ctx0.Productos.Single(p => p.Id == prodHambId);
                Check(hamb0.ExistenciaVenta == 0m && hamb0.FaltantesDisponibilidad is { Count: 3 },
                    $"POS sin stock reporta exactamente 3 componentes faltantes en HAMBURGUESA (obtenidos: {hamb0.FaltantesDisponibilidad?.Count ?? 0})");
                Check(hamb0.FaltantesDisponibilidad!.Any(f => f.ProductoId == subTortitaProdId && f.RequiereProduccion)
                    && hamb0.FaltantesDisponibilidad!.Any(f => f.ProductoId == ingPanId)
                    && hamb0.FaltantesDisponibilidad!.Any(f => f.ProductoId == ingTomateId && f.OrigenSubreceta!.Contains("SALSA FRESCA", StringComparison.OrdinalIgnoreCase)),
                    "POS identifica exactamente TORTITA (requiere producción), PAN y TOMATE (subreceta SALSA FRESCA)");
            }

            // 4. Carga de inventario de materias primas en la sucursal
            await Task.Delay(50);
            await using (var db = NewDb())
            {
                var cargaRepo = new CargaInventarioRepository(db);
                var actor = new ActorInventario(adminUid, $"adm_disp_{tag}", "admin", branchId, "127.0.0.1");
                await cargaRepo.ConfirmarAsync(
                    new ConfirmarCargaInventarioDatos(
                        branchId, "Reposicion", Guid.NewGuid().ToString(),
                        [
                            new CargaInventarioFilaEntrada($"CRN-{tag}", "4", "30", "0"),
                            new CargaInventarioFilaEntrada($"SAL-{tag}", "5", "2", "0"),
                            new CargaInventarioFilaEntrada($"PAN-{tag}", "30", "2.5", "0"),
                            new CargaInventarioFilaEntrada($"TOM-{tag}", "4", "8", "0")
                        ]),
                    actor, default);
            }

            string invVersion1;
            await using (var db = NewDb())
            {
                var ctx1 = (await new PosRepository(db).ContextoAsync(cashierUid, default))!;
                invVersion1 = ctx1.InventarioVersion;
                Check(invVersion1 != invVersion0, "InventarioVersion cambia automáticamente tras Carga de inventario");
                var hamb1 = ctx1.Productos.Single(p => p.Id == prodHambId);
                var emp1 = ctx1.Productos.Single(p => p.Id == prodEmpanadaId);
                Check(hamb1.ExistenciaVenta == 0m && hamb1.FaltantesDisponibilidad is { Count: 1 }
                    && hamb1.FaltantesDisponibilidad[0].ProductoId == subTortitaProdId
                    && hamb1.FaltantesDisponibilidad[0].RequiereProduccion
                    && hamb1.FaltantesDisponibilidad[0].DisponibleParaProducir == 20m,
                    "Tras cargar materia prima, POS señala ÚNICAMENTE a TORTITA DE CARNE como faltante por preparar (insumos listos para 20)");
                Check(emp1.ExistenciaVenta == 0m && emp1.FaltantesDisponibilidad is { Count: 1 }
                    && emp1.FaltantesDisponibilidad[0].RequiereProduccion
                    && emp1.FaltantesDisponibilidad[0].DisponibleParaProducir == 20m,
                    "Producto con preparación anticipada (EMPANADA) indica sin lotes producidos e insumos listos para 20");
            }

            // 5. Preparación inmediata en 1 paso (PrepararLoteAsync)
            await Task.Delay(50);
            await using (var db = NewDb())
            {
                var recRepo = new RecetasRepository(db);
                await RejectAsync<InvalidOperationException>(
                    () => recRepo.PrepararLoteAsync(new NuevaOrdenProduccion(branchId, recTortitaId, 100m, "Excede stock"), adminUid, $"adm_disp_{tag}", "admin", "127.0.0.1", default),
                    "PrepararLoteAsync rechaza lote sin materia prima suficiente indicando disponible vs requerido", "Disponible: 4");

                var doneTortita = await recRepo.PrepararLoteAsync(
                    new NuevaOrdenProduccion(branchId, recTortitaId, 10m, "Lote mañana"),
                    adminUid, $"adm_disp_{tag}", "admin", "127.0.0.1", default);
                Check(doneTortita.Estado == "Completada" && doneTortita.CantidadProducida == 10m,
                    "PrepararLoteAsync prepara 10 tortitas en un paso y deja la orden Completada");

                var doneEmp = await recRepo.PrepararLoteAsync(
                    new NuevaOrdenProduccion(branchId, recEmpanadaId, 5m, "Horneado"),
                    adminUid, $"adm_disp_{tag}", "admin", "127.0.0.1", default);
                Check(doneEmp.Estado == "Completada" && doneEmp.CantidadProducida == 5m,
                    "PrepararLoteAsync prepara 5 empanadas (receta de preparación anticipada)");

                var movsProd = await db.MovimientosInventario.AsNoTracking()
                    .Where(m => m.SucursalId == branchId && m.Referencia == doneTortita.Id)
                    .ToListAsync();
                Check(movsProd.Any(m => m.Tipo == "ProduccionEntrada" && m.ProductoId == subTortitaProdId && m.ExistenciaAnterior == 0m && m.ExistenciaPosterior == 10m)
                    && movsProd.Any(m => m.Tipo == "ProduccionSalida" && m.ProductoId == ingCarneId && m.ExistenciaAnterior == 4m && m.ExistenciaPosterior == 2m),
                    "Kardex de producción registra ExistenciaAnterior y ExistenciaPosterior exactas");
            }

            string invVersion2;
            await using (var db = NewDb())
            {
                var ctx2 = (await new PosRepository(db).ContextoAsync(cashierUid, default))!;
                invVersion2 = ctx2.InventarioVersion;
                Check(invVersion2 != invVersion1, "InventarioVersion cambia automáticamente tras preparar subrecetas/lotes");
                var hamb2 = ctx2.Productos.Single(p => p.Id == prodHambId);
                var emp2 = ctx2.Productos.Single(p => p.Id == prodEmpanadaId);
                Check(hamb2.ExistenciaVenta == 10m && (hamb2.FaltantesDisponibilidad?.Count ?? 0) == 0,
                    $"Tras preparar 10 tortitas, POS actualiza HAMBURGUESA a 10 disponibles y 0 faltantes (obtenido: {hamb2.ExistenciaVenta})");
                Check(emp2.ExistenciaVenta == 5m && (emp2.FaltantesDisponibilidad?.Count ?? 0) == 0,
                    $"Tras preparar 5 empanadas, POS actualiza EMPANADA a 5 disponibles y 0 faltantes (obtenido: {emp2.ExistenciaVenta})");
            }

            // 6. Venta en POS (2 HAMBURGUESAS + 1 EMPANADA): sin doble descuento y actualización automática
            await Task.Delay(50);
            await using (var db = NewDb())
            {
                await new PosRepository(db).RegistrarVentaAsync(
                    new NuevaPosVenta(
                        Guid.NewGuid().ToString(), "Efectivo", 150m, "Cliente Disp",
                        [
                            new PosVentaLineaSolicitud(prodHambId, 2m, 45m),
                            new PosVentaLineaSolicitud(prodEmpanadaId, 1m, 18m)
                        ],
                        false, "", null, "", "CF"),
                    cashierUid, $"caj_disp_{tag}", "viewer", branchId, "127.0.0.1", default);
            }

            await using (var db = NewDb())
            {
                var stocks = await db.ExistenciasInventario.AsNoTracking()
                    .Where(e => e.SucursalId == branchId)
                    .ToDictionaryAsync(e => e.ProductoId, e => e.Cantidad);
                Check(stocks[subTortitaProdId] == 8m && stocks[ingPanId] == 28m && stocks[ingTomateId] == 3.6m
                    && stocks[prodEmpanadaId] == 4m && stocks[ingCarneId] == 1m && stocks[ingSalId] == 4m,
                    "Venta POS descuenta tortitas (-2), pan (-2), tomate (-0.4) y empanada (-1) sin volver a descontar carne (1) ni sal (4)");

                var ctx3 = (await new PosRepository(db).ContextoAsync(cashierUid, default))!;
                Check(ctx3.InventarioVersion != invVersion2, "InventarioVersion cambia automáticamente tras registrar la venta");
                Check(ctx3.Productos.Single(p => p.Id == prodHambId).ExistenciaVenta == 8m
                    && ctx3.Productos.Single(p => p.Id == prodEmpanadaId).ExistenciaVenta == 4m,
                    "POS actualiza inmediatamente disponibilidad a 8 hamburguesas y 4 empanadas");

                // 6b. Verificar que lotes vencidos conciliados no inflan disponibilidad en POS
                var loteEmp = await db.LotesSucursal.SingleAsync(l => l.SucursalId == branchId && l.ProductoId == prodEmpanadaId);
                Check(loteEmp.Disponible == 4m, $"Lote FIFO de empanadas quedó conciliado en 4 tras venta POS (obtenido: {loteEmp.Disponible})");
                loteEmp.FechaVencimiento = FechaOperativa.Hoy.AddDays(-1);
                await db.SaveChangesAsync();
                var ctxVencido = (await new PosRepository(db).ContextoAsync(cashierUid, default))!;
                Check(ctxVencido.Productos.Single(p => p.Id == prodEmpanadaId).ExistenciaVenta == 0m,
                    "Lote vencido conciliado reduce a 0 la disponibilidad visible en POS");
                loteEmp.FechaVencimiento = null;
                await db.SaveChangesAsync();
            }

            // 7. Cambiar TORTITA DE CARNE en HAMBURGUESA a modalidad 'subreceta_momento' (preparación al momento)
            await using (var db = NewDb())
            {
                var recRepo = new RecetasRepository(db);
                await recRepo.GuardarAsync(
                    new GuardarReceta(prodHambId, 1m, "venta", true, [],
                        [
                            new IngredienteRecetaEntrada(subTortitaProdId, 1m, false, RecetaReglas.ModalidadSubrecetaMomento),
                            new IngredienteRecetaEntrada(ingPanId, 1m, false, RecetaReglas.ModalidadInsumo),
                            new IngredienteRecetaEntrada(subSalsaProdId, 1m, false, RecetaReglas.ModalidadSubrecetaMomento)
                        ],
                        "Preparar tortita al momento.", EsSubreceta: false, DesdeCatalogoRecetas: true, RecetaId: recHambId, NombreReceta: $"REC HAMB {tag}"),
                    adminUid, $"adm_disp_{tag}", "admin", "127.0.0.1", default);

                var ctxMomento = (await new PosRepository(db).ContextoAsync(cashierUid, default))!;
                var hambMomento = ctxMomento.Productos.Single(p => p.Id == prodHambId);
                // CARNE MOLIDA tiene 1 lb (1 / 0.2 = 5 unidades), aunque haya 8 tortitas elaboradas en stock
                Check(hambMomento.ExistenciaVenta == 5m && (hambMomento.FaltantesDisponibilidad?.Count ?? 0) == 0,
                    $"En modalidad preparación al momento, POS calcula 5 hamburguesas desde 1 lb de CARNE MOLIDA (obtenido: {hambMomento.ExistenciaVenta})");

                // Reducir CARNE MOLIDA a 0.1 lb (alcanza para 0.5 hamburguesa) -> debe reportar CARNE MOLIDA faltante para TORTITA DE CARNE
                var carneStock = await db.ExistenciasInventario.SingleAsync(e => e.SucursalId == branchId && e.ProductoId == ingCarneId);
                carneStock.Cantidad = 0.1m;
                carneStock.UpdatedAt = DateTime.UtcNow;
                await db.SaveChangesAsync();

                var ctxShort = (await new PosRepository(db).ContextoAsync(cashierUid, default))!;
                var hambShort = ctxShort.Productos.Single(p => p.Id == prodHambId);
                Check(hambShort.ExistenciaVenta == 0.5m && hambShort.FaltantesDisponibilidad is { Count: 1 }
                    && hambShort.FaltantesDisponibilidad[0].ProductoId == ingCarneId
                    && hambShort.FaltantesDisponibilidad[0].OrigenSubreceta!.Contains("TORTITA DE CARNE", StringComparison.OrdinalIgnoreCase),
                    "Con carne insuficiente para 1 unidad en subreceta al momento, POS reporta exactamente CARNE MOLIDA (subreceta TORTITA DE CARNE)");

                // 8. Verificar el acceso anterior y la orden con receta preseleccionada.
                var claims = new List<Claim>
                {
                    new(ClaimTypes.NameIdentifier, adminUid),
                    new(ClaimTypes.Name, $"adm_disp_{tag}"),
                    new(ClaimTypes.Role, "admin"),
                    new("sucursal_id", branchId)
                };
                var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "checks")) };
                var controller = new RecetasController(
                    new GestionarRecetas(new RecetasRepository(db)),
                    new GestionarProductos(new ProductosRepository(db)),
                    new ComplementosRepository(db),
                    db)
                { ControllerContext = new ControllerContext { HttpContext = http } };

                var acceso = (RedirectToActionResult)await controller.Index(branchId, null, "produccion", null, false, "habilitados", recTortitaId, default);
                Check(acceso.ActionName == nameof(RecetasController.Produccion) && Equals(acceso.RouteValues?["recetaId"], recTortitaId),
                    "El acceso anterior de Recetas redirige a Producción y conserva la receta");
                var prodView = (ViewResult)await controller.Produccion(branchId, null, true, default, recTortitaId);
                var prodVm = (ProduccionViewModel)prodView.Model!;
                Check(prodVm.MostrarNueva && prodVm.SucursalId == branchId && prodVm.Ordenes.Count == 2 && prodVm.Nueva.RecetaId == recTortitaId,
                    "Producción muestra las órdenes existentes y preselecciona la receta en la sucursal elegida");

                // 9. Verificar creación y edición de producto habilitado solo en una sucursal desde ProductosController
                var superClaims = new List<Claim>
                {
                    new(ClaimTypes.NameIdentifier, adminUid),
                    new(ClaimTypes.Name, $"adm_disp_{tag}"),
                    new(ClaimTypes.Role, "superadmin")
                };
                var superHttp = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(superClaims, "checks")) };
                superHttp.Request.Headers["X-Product-Modal"] = "true";
                var prodController = new ProductosController(
                    new GestionarProductos(new ProductosRepository(db)),
                    new GestionarProveedores(new ProveedoresRepository(db)),
                    new GestionarRecetas(new RecetasRepository(db)),
                    db)
                {
                    ControllerContext = new ControllerContext { HttpContext = superHttp },
                    TempData = new TempDataDictionary(superHttp, new EmptyTempDataProvider())
                };

                var nuevoForm = new ProductoFormViewModel
                {
                    Nombre = $"PRODUCTO SOLO SUCURSAL {tag}",
                    Unidad = "Unidad",
                    Tipo = "NoTransformado",
                    PrecioVenta = 25m,
                    Vendible = true,
                    Activo = true,
                    ConfigurarSucursales = true,
                    SucursalesHabilitadas = [branchId]
                };
                var createResult = await prodController.Nuevo(nuevoForm, default);
                Check(createResult is JsonResult && !string.IsNullOrWhiteSpace(nuevoForm.Id),
                    "ProductosController.Nuevo crea producto habilitado únicamente en la sucursal elegida");
                var singleBranchProdId = nuevoForm.Id!;
                createdProductIds.Add(singleBranchProdId);

                var menuRowsNew = await db.ProductosMenuSucursal.AsNoTracking()
                    .Where(m => m.ProductoId == singleBranchProdId)
                    .ToDictionaryAsync(m => m.SucursalId, StringComparer.Ordinal);
                Check(menuRowsNew.TryGetValue(branchId, out var ownMenu) && ownMenu.Vendible && ownMenu.Disponible,
                    "Producto nuevo queda habilitado en productos_menu_sucursal para la sucursal seleccionada");
                Check(menuRowsNew.Where(kv => kv.Key != branchId).All(kv => !kv.Value.Vendible),
                    "Producto nuevo queda explícitamente oculto (Vendible = false) en las demás sucursales");

                // Verificar visibilidad sincronizada en POS de la sucursal seleccionada vs otra sucursal
                var otherBranchId = menuRowsNew.Keys.FirstOrDefault(k => k != branchId);
                var prodRepoCheck = new ProductosRepository(db);
                var visOwn = await prodRepoCheck.ObtenerVisibilidadSucursalAsync(branchId, default);
                Check(visOwn is not null && visOwn.ProductosVentaHabilitados.Contains(singleBranchProdId),
                    "Sucursal seleccionada sí tiene habilitado el nuevo producto");
                if (otherBranchId is not null)
                {
                    var visOther = await prodRepoCheck.ObtenerVisibilidadSucursalAsync(otherBranchId, default);
                    Check(visOther is not null && !visOther.ProductosVentaHabilitados.Contains(singleBranchProdId),
                        $"Otra sucursal ({otherBranchId}) NO muestra el nuevo producto en su menú/catálogo habitual");

                    // Asignar precio override en branchId y editar para habilitar también otherBranchId -> debe conservar override
                    var ownRow = await db.ProductosMenuSucursal.SingleAsync(m => m.SucursalId == branchId && m.ProductoId == singleBranchProdId);
                    ownRow.PrecioVenta = 30m;
                    await db.SaveChangesAsync();

                    var editForm = new ProductoFormViewModel
                    {
                        Id = singleBranchProdId,
                        Nombre = $"PRODUCTO SOLO SUCURSAL {tag}",
                        Unidad = "Unidad",
                        Tipo = "NoTransformado",
                        PrecioVenta = 25m,
                        Vendible = true,
                        Activo = true,
                        ConfigurarSucursales = true,
                        SucursalesHabilitadas = [branchId, otherBranchId]
                    };
                    var editResult = await prodController.Editar(singleBranchProdId, editForm, default);
                    Check(editResult is JsonResult, "ProductosController.Editar actualiza sucursales habilitadas");
                    var ownAfter = await db.ProductosMenuSucursal.AsNoTracking().SingleAsync(m => m.SucursalId == branchId && m.ProductoId == singleBranchProdId);
                    var otherAfter = await db.ProductosMenuSucursal.AsNoTracking().SingleAsync(m => m.SucursalId == otherBranchId && m.ProductoId == singleBranchProdId);
                    Check(ownAfter.Vendible && ownAfter.PrecioVenta == 30m && otherAfter.Vendible,
                        "Editar sucursales habilita la segunda sucursal y conserva el precio propio de la primera");
                }
            }

            Console.WriteLine("Todas las verificaciones de disponibilidad POS y producción de subrecetas en PostgreSQL pasaron.");
        }
        finally
        {
            try
            {
                await using var cleanup = NewDb();
                var prodArray = createdProductIds.Distinct().ToArray();
                await cleanup.Database.ExecuteSqlInterpolatedAsync($"""
                    DELETE FROM comanda_traza WHERE comanda_id IN (SELECT id FROM comandas WHERE sucursal_id = {branchId});
                    DELETE FROM comanda_eventos WHERE comanda_id IN (SELECT id FROM comandas WHERE sucursal_id = {branchId});
                    DELETE FROM comanda_items WHERE comanda_id IN (SELECT id FROM comandas WHERE sucursal_id = {branchId});
                    DELETE FROM inventario_carga_items WHERE carga_id IN (SELECT id FROM inventario_cargas WHERE sucursal_id = {branchId});
                    DELETE FROM inventario_movimientos WHERE sucursal_id = {branchId};
                    DELETE FROM inventario_cargas WHERE sucursal_id = {branchId};
                    DELETE FROM pos_tickets_pdf WHERE venta_id IN (SELECT id FROM pos_ventas WHERE sucursal_id = {branchId});
                    DELETE FROM comprobante_ventas WHERE sucursal_id = {branchId};
                    DELETE FROM pos_incidencias WHERE sucursal_id = {branchId};
                    DELETE FROM pos_venta_items WHERE venta_id IN (SELECT id FROM pos_ventas WHERE sucursal_id = {branchId});
                    DELETE FROM comandas WHERE sucursal_id = {branchId};
                    DELETE FROM pos_ventas WHERE sucursal_id = {branchId};
                    DELETE FROM inventario_sucursal_lotes WHERE sucursal_id = {branchId};
                    DELETE FROM ordenes_produccion WHERE sucursal_id = {branchId};
                    DELETE FROM productos_menu_sucursal WHERE sucursal_id = {branchId} OR producto_id = ANY({prodArray});
                    DELETE FROM aperturas WHERE sucursal_id = {branchId};
                    DELETE FROM inventario_existencias WHERE sucursal_id = {branchId};
                    DELETE FROM receta_ingredientes WHERE receta_id IN (SELECT id FROM recetas WHERE producto_id = ANY({prodArray}));
                    DELETE FROM recetas WHERE producto_id = ANY({prodArray});
                    DELETE FROM productos WHERE id = ANY({prodArray});
                    DELETE FROM bitacora WHERE sucursal_id = {branchId} OR usuario_uid IN ({adminUid}, {cashierUid});
                    DELETE FROM usuarios WHERE uid IN ({adminUid}, {cashierUid});
                    DELETE FROM sucursales WHERE id = {branchId};
                    """);
            }
            catch (Exception cleanupEx)
            {
                Console.Error.WriteLine("Cleanup warning: " + cleanupEx.Message);
            }
        }
    }

    private sealed class EmptyTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }
}
