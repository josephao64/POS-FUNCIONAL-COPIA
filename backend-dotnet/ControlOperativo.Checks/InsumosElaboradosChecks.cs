using System.Security.Claims;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Infrastructure.Persistence;
using ControlOperativo.Infrastructure.Security;
using ControlOperativo.Web.Controllers;
using ControlOperativo.Web.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

static class InsumosElaboradosChecks
{
    public static void RunUnit()
    {
        static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception("FALLO: " + message);
            Console.WriteLine("OK: " + message);
        }

        static void Reject(Action action, string message)
        {
            try { action(); }
            catch (InvalidOperationException) { Console.WriteLine("OK: " + message); return; }
            throw new Exception("FALLO (se esperaba rechazo): " + message);
        }

        // 1. Normalización de modalidad
        Check(RecetaReglas.NormalizarModalidadIngrediente(null) == RecetaReglas.ModalidadInsumo, "Modalidad nula normaliza a insumo");
        Check(RecetaReglas.NormalizarModalidadIngrediente("insumo_elaborado") == RecetaReglas.ModalidadInsumo, "Alias insumo_elaborado normaliza a insumo");
        Check(RecetaReglas.NormalizarModalidadIngrediente("SUBRECETA_MOMENTO") == RecetaReglas.ModalidadSubrecetaMomento, "Modalidad subreceta_momento normaliza en minúsculas");
        Reject(() => RecetaReglas.NormalizarModalidadIngrediente("otra"), "Modalidad desconocida se rechaza");

        // 2. Detección de referencias circulares (directa, 2 pasos, 3 pasos, DAG válido)
        var grafo = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            ["tortita"] = ["carne", "sal"],
            ["hamburguesa"] = ["tortita", "pan"],
            ["combo"] = ["hamburguesa", "papas"]
        };
        Reject(() => RecetaReglas.ValidarSinCiclos("tortita", ["tortita"], grafo), "Ciclo directo A -> A se rechaza");
        Reject(() => RecetaReglas.ValidarSinCiclos("tortita", ["hamburguesa"], grafo), "Ciclo de 2 pasos A -> B -> A se rechaza");
        Reject(() => RecetaReglas.ValidarSinCiclos("tortita", ["combo"], grafo), "Ciclo de 3 pasos A -> B -> C -> A se rechaza");
        RecetaReglas.ValidarSinCiclos("combo-doble", ["hamburguesa", "tortita"], grafo);
        Console.WriteLine("OK: Grafo acíclico compartido (DAG) con insumo elaborado se permite sin falsos positivos");

        // 3. Expansión de consumos, disponibilidad y costos en ambas modalidades
        var nodoTortita = new RecetaReglas.RecetaExpansionNodo(
            "tortita", "TORTITA DE CARNE", 10m, true,
            [
                new RecetaReglas.RecetaExpansionLinea("carne", "CARNE MOLIDA", "Libra", 2m, 30m, RecetaReglas.ModalidadInsumo),
                new RecetaReglas.RecetaExpansionLinea("sal", "SAL", "Onza", 1m, 2m, RecetaReglas.ModalidadInsumo)
            ]);
        var nodoSalsa = new RecetaReglas.RecetaExpansionNodo(
            "salsa", "SALSA ESPECIAL", 10m, true,
            [
                new RecetaReglas.RecetaExpansionLinea("tomate", "TOMATE", "Libra", 2m, 8m, RecetaReglas.ModalidadInsumo),
                new RecetaReglas.RecetaExpansionLinea("cebolla", "CEBOLLA", "Libra", 1m, 6m, RecetaReglas.ModalidadInsumo),
                new RecetaReglas.RecetaExpansionLinea("sal", "SAL", "Onza", 0.5m, 2m, RecetaReglas.ModalidadInsumo)
            ]);

        RecetaReglas.RecetaExpansionNodo CrearHamburguesa(decimal costoTortita) => new(
            "hamb", "HAMBURGUESA", 1m, true,
            [
                new RecetaReglas.RecetaExpansionLinea("tortita", "TORTITA DE CARNE", "Unidad", 1m, costoTortita, RecetaReglas.ModalidadInsumo, EsOpcional: false),
                new RecetaReglas.RecetaExpansionLinea("pan", "PAN", "Unidad", 1m, 2.50m, RecetaReglas.ModalidadInsumo, EsOpcional: false),
                new RecetaReglas.RecetaExpansionLinea("sal", "SAL", "Onza", 0.05m, 2m, RecetaReglas.ModalidadInsumo, EsOpcional: false),
                new RecetaReglas.RecetaExpansionLinea("salsa", "SALSA ESPECIAL", "Porción", 1m, 0m, RecetaReglas.ModalidadSubrecetaMomento, EsOpcional: true)
            ]);

        var mapa = new Dictionary<string, RecetaReglas.RecetaExpansionNodo>(StringComparer.Ordinal)
        {
            ["tortita"] = nodoTortita,
            ["salsa"] = nodoSalsa
        };

        var consumos = RecetaReglas.ExpandirConsumos(CrearHamburguesa(7.00m), 2m, mapa);
        Check(consumos.Count == 5, $"Expansión produce exactamente 5 líneas agregadas sin duplicados (obtenidas: {consumos.Count})");
        Check(consumos.All(c => c.ProductoId != "carne"), "Insumo elaborado NO vuelve a descontar carne molida de su propia receta");
        Check(consumos.All(c => c.ProductoId != "salsa"), "Subreceta al momento NO descuenta existencias propias del producto subreceta");
        Check(consumos.Single(c => c.ProductoId == "tortita").Cantidad == 2.000m, "Insumo elaborado descuenta exactamente 2 unidades de tortita");
        Check(consumos.Single(c => c.ProductoId == "pan").Cantidad == 2.000m, "Insumo base pan descuenta exactamente 2 unidades");
        Check(consumos.Single(c => c.ProductoId == "tomate").Cantidad == 0.400m, "Subreceta al momento descuenta tomate escalado por rendimiento (2 x 2/10 = 0.400)");
        Check(consumos.Single(c => c.ProductoId == "cebolla").Cantidad == 0.200m, "Subreceta al momento descuenta cebolla escalada por rendimiento (2 x 1/10 = 0.200)");
        Check(consumos.Single(c => c.ProductoId == "sal").Cantidad == 0.200m, "Insumo compartido (sal directa + sal de subreceta al momento) se suma sin duplicar y sin contar sal de la tortita");

        // Exclusión de subreceta opcional al momento
        var sinSalsa = RecetaReglas.ExpandirConsumos(CrearHamburguesa(7.00m), 1m, mapa, new HashSet<string>(StringComparer.Ordinal) { "salsa" });
        Check(sinSalsa.All(c => c.ProductoId is not ("tomate" or "cebolla")), "Excluir subreceta opcional al momento evita descontar sus ingredientes");
        Check(sinSalsa.Single(c => c.ProductoId == "sal").Cantidad == 0.050m, "Excluir subreceta opcional conserva únicamente la sal directa de la hamburguesa");

        // Disponibilidad
        var stocks = new Dictionary<string, decimal>(StringComparer.Ordinal)
        {
            ["tortita"] = 5m,
            ["pan"] = 10m,
            ["sal"] = 10m,
            ["tomate"] = 0.6m, // 0.6 / 0.2 = 3 unidades
            ["cebolla"] = 10m,
            ["carne"] = 0m, // sin carne molida cruda, pero ya hay tortitas elaboradas
            ["salsa"] = 0m  // sin stock de salsa, pero es preparación al momento
        };
        var disp = RecetaReglas.CalcularDisponibilidad(CrearHamburguesa(7.00m), stocks, mapa);
        Check(disp == 3m, $"Disponibilidad respeta tortitas en stock y base de salsa al momento (esperado 3, obtenido {disp})");

        stocks["tortita"] = 2m;
        var dispTortita = RecetaReglas.CalcularDisponibilidad(CrearHamburguesa(7.00m), stocks, mapa);
        Check(dispTortita == 2m, $"Disponibilidad baja a 2 cuando el insumo elaborado tiene solo 2 unidades (obtenido {dispTortita})");

        // Costos (con costo guardado vs fallback desde receta del insumo elaborado)
        var costoConGuardado = RecetaReglas.CalcularCostoReceta(CrearHamburguesa(7.00m), mapa);
        Check(costoConGuardado.CostoUnitario == 11.90m, $"Costo con costo propio de tortita (7.00 + 2.50 + 0.10 + 2.30 = 11.90, obtenido {costoConGuardado.CostoUnitario})");
        var costoConFallback = RecetaReglas.CalcularCostoReceta(CrearHamburguesa(0m), mapa);
        Check(costoConFallback.CostoUnitario == 11.10m, $"Costo con fallback a receta de tortita (6.20 + 2.50 + 0.10 + 2.30 = 11.10, obtenido {costoConFallback.CostoUnitario})");

        // 4. Visibilidad por sucursal mantiene disponible el insumo elaborado y su receta
        var vis = VisibilidadSucursalReglas.CalcularDisponibilidadSucursal(
            [
                new VisibilidadSucursalReglas.ProductoVisibilidadEntrada("hamb", "Transformado", true, true, "HAMBURGUESAS", true, true, true, "HAMBURGUESAS", 0m),
                new VisibilidadSucursalReglas.ProductoVisibilidadEntrada("tortita", "Transformado", true, false, "INSUMOS", false, false, false, "", 5m),
                new VisibilidadSucursalReglas.ProductoVisibilidadEntrada("salsa", "Insumo", true, false, "INSUMOS", false, false, false, "", 0m),
                new VisibilidadSucursalReglas.ProductoVisibilidadEntrada("carne", "Insumo", true, false, "INSUMOS", false, false, false, "", 10m),
                new VisibilidadSucursalReglas.ProductoVisibilidadEntrada("tomate", "Insumo", true, false, "INSUMOS", false, false, false, "", 10m)
            ],
            [
                new VisibilidadSucursalReglas.RecetaVisibilidadEntrada("rec-hamb", "hamb", false, true, ["tortita", "salsa"]),
                new VisibilidadSucursalReglas.RecetaVisibilidadEntrada("rec-tortita", "tortita", false, true, ["carne"]),
                new VisibilidadSucursalReglas.RecetaVisibilidadEntrada("rec-salsa", "salsa", true, true, ["tomate"])
            ],
            new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        Check(vis.ProductosHabilitados.Contains("tortita") && vis.ProductosHabilitados.Contains("carne") && vis.ProductosHabilitados.Contains("tomate"),
            "Visibilidad por sucursal conserva transitivamente el insumo elaborado y los insumos de su receta");
        Check(vis.RecetasHabilitadas.Contains("rec-tortita") && vis.RecetasHabilitadas.Contains("rec-salsa"),
            "Visibilidad por sucursal conserva habilitadas las recetas del insumo elaborado y la subreceta");
        Check(!vis.ProductosVentaHabilitados.Contains("tortita"),
            "Un insumo elaborado no vendible no se expone en el menú de venta directa del POS");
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
        var branchId = $"qa-elab-suc-{tag}";
        var adminUid = $"qa-elab-adm-{tag}";
        var cashierUid = $"qa-elab-caj-{tag}";
        var turnoId = "dia";
        var todayGt = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));

        var ingCarneId = $"qa-elab-carne-{tag}";
        var ingSalId = $"qa-elab-sal-{tag}";
        var ingPanId = $"qa-elab-pan-{tag}";
        var ingTomateId = $"qa-elab-tomate-{tag}";
        var prodTortitaId = $"qa-elab-tortita-{tag}";
        var prodHamburguesaId = $"qa-elab-hamb-{tag}";
        var prodComboId = $"qa-elab-combo-{tag}";
        var prodClonId = $"qa-elab-clon-{tag}";

        var createdProductIds = new List<string>
        {
            ingCarneId, ingSalId, ingPanId, ingTomateId,
            prodTortitaId, prodHamburguesaId, prodComboId, prodClonId
        };

        try
        {
            // 1. Setup isolated branch, users, open shift, and products
            await using (var setup = NewDb())
            {
                setup.Sucursales.Add(Sucursal.Crear(branchId, $"Sucursal Elaborados QA {tag}", "QA Corp", "Zona 1", null, true, 0, 0, "turnos", "{}"));
                await setup.SaveChangesAsync();

                var hash = PasswordHashService.Hash("Clave-Elab-123!");
                setup.Usuarios.AddRange(
                    new UsuarioCuenta { Uid = adminUid, Username = $"adm_elab_{tag}", Email = $"ae_{tag}@qa.local", EmailLower = $"ae_{tag}@qa.local", Role = "admin", SucursalId = branchId, PasswordHash = hash, TokenVersion = 1, CreatedAt = DateTime.UtcNow },
                    new UsuarioCuenta { Uid = cashierUid, Username = $"caj_elab_{tag}", Email = $"ce_{tag}@qa.local", EmailLower = $"ce_{tag}@qa.local", Role = "viewer", SucursalId = branchId, PasswordHash = hash, TokenVersion = 1, CreatedAt = DateTime.UtcNow });

                if (!await setup.TurnosCaja.AnyAsync(t => t.Id == turnoId))
                    setup.TurnosCaja.Add(new TurnoCaja { Id = turnoId, Nombre = "Día Elab", Orden = 99, Activo = true });
                var cashboxId=$"qa-elab-caja-{tag}";
                setup.CajasFisicas.Add(new CajaFisica{Id=cashboxId,SucursalId=branchId,Nombre=$"Caja Elab {tag}",Terminal=$"ELAB-{tag}",Activa=true,CreatedAt=DateTime.UtcNow,UpdatedAt=DateTime.UtcNow});

                setup.Productos.AddRange(
                    new Producto { Id = ingCarneId, Codigo = $"CRN-{tag}", CodigoBarras = "", Nombre = $"CARNE MOLIDA {tag}", Unidad = "Libra", Categoria = "Insumos", Activo = true, Vendible = false, Tipo = "Insumo", PrecioVenta = 0, CostoUnitario = 30m, UpdatedAt = DateTime.UtcNow },
                    new Producto { Id = ingSalId, Codigo = $"SAL-{tag}", CodigoBarras = "", Nombre = $"SAL {tag}", Unidad = "Onza", Categoria = "Insumos", Activo = true, Vendible = false, Tipo = "Insumo", PrecioVenta = 0, CostoUnitario = 2m, UpdatedAt = DateTime.UtcNow },
                    new Producto { Id = ingPanId, Codigo = $"PAN-{tag}", CodigoBarras = "", Nombre = $"PAN HAMB {tag}", Unidad = "Unidad", Categoria = "Insumos", Activo = true, Vendible = false, Tipo = "Insumo", PrecioVenta = 0, CostoUnitario = 2.50m, UpdatedAt = DateTime.UtcNow },
                    new Producto { Id = ingTomateId, Codigo = $"TOM-{tag}", CodigoBarras = "", Nombre = $"TOMATE {tag}", Unidad = "Libra", Categoria = "Insumos", Activo = true, Vendible = false, Tipo = "Insumo", PrecioVenta = 0, CostoUnitario = 8m, UpdatedAt = DateTime.UtcNow },
                    new Producto { Id = prodTortitaId, Codigo = $"TRT-{tag}", CodigoBarras = "", Nombre = $"TORTITA DE CARNE {tag}", Unidad = "Unidad", Categoria = "Preparaciones", Activo = true, Vendible = false, Tipo = "Transformado", PrecioVenta = 0, CostoUnitario = 0, UpdatedAt = DateTime.UtcNow },
                    new Producto { Id = prodHamburguesaId, Codigo = $"HMB-{tag}", CodigoBarras = "", Nombre = $"HAMBURGUESA QA {tag}", Unidad = "Unidad", Categoria = "HAMBURGUESAS", Activo = true, Vendible = true, Tipo = "Transformado", PrecioVenta = 45m, CostoUnitario = 0, RequiereCocina = true, TiempoEstimadoMinutos = 6, UpdatedAt = DateTime.UtcNow },
                    new Producto { Id = prodComboId, Codigo = $"CMB-{tag}", CodigoBarras = "", Nombre = $"COMBO QA {tag}", Unidad = "Unidad", Categoria = "HAMBURGUESAS", Activo = true, Vendible = true, Tipo = "Transformado", PrecioVenta = 60m, CostoUnitario = 0, RequiereCocina = true, TiempoEstimadoMinutos = 8, UpdatedAt = DateTime.UtcNow },
                    new Producto { Id = prodClonId, Codigo = $"CLN-{tag}", CodigoBarras = "", Nombre = $"HAMBURGUESA CLON {tag}", Unidad = "Unidad", Categoria = "HAMBURGUESAS", Activo = true, Vendible = true, Tipo = "Transformado", PrecioVenta = 48m, CostoUnitario = 0, RequiereCocina = true, TiempoEstimadoMinutos = 6, UpdatedAt = DateTime.UtcNow });
                await setup.SaveChangesAsync();

                setup.ExistenciasInventario.AddRange(
                    new InventarioExistencia { SucursalId = branchId, ProductoId = ingCarneId, Cantidad = 10m, UpdatedAt = DateTime.UtcNow },
                    new InventarioExistencia { SucursalId = branchId, ProductoId = ingSalId, Cantidad = 10m, UpdatedAt = DateTime.UtcNow },
                    new InventarioExistencia { SucursalId = branchId, ProductoId = ingPanId, Cantidad = 20m, UpdatedAt = DateTime.UtcNow },
                    new InventarioExistencia { SucursalId = branchId, ProductoId = ingTomateId, Cantidad = 10m, UpdatedAt = DateTime.UtcNow });
                await setup.SaveChangesAsync();

                await new CajaRepository(setup).AbrirAsync(
                    CajaArqueoFixture.Apertura(todayGt, branchId, turnoId, cashboxId, 100m),
                    cashierUid, $"caj_elab_{tag}", "viewer", "127.0.0.1", default);
            }

            // 2. Receta de TORTITA DE CARNE (elaborado en producción) + subreceta SALSA AL MOMENTO
            string subSalsaProdId, recTortitaId, recHambId;
            await using (var db = NewDb())
            {
                var recRepo = new RecetasRepository(db);

                await recRepo.GuardarAsync(
                    new GuardarReceta(
                        prodTortitaId, 10m, "produccion", true, [],
                        [
                            new IngredienteRecetaEntrada(ingCarneId, 2m, false, RecetaReglas.ModalidadInsumo),
                            new IngredienteRecetaEntrada(ingSalId, 1m, false, RecetaReglas.ModalidadInsumo)
                        ],
                        "Mezclar carne molida con sal y formar 10 tortitas.",
                        EsSubreceta: false,
                        NombreReceta: $"REC TORTITA {tag}"),
                    adminUid, $"adm_elab_{tag}", "admin", "127.0.0.1", default);

                var subName = $"SALSA AL MOMENTO {tag}";
                await recRepo.GuardarAsync(
                    new GuardarReceta(
                        "", 10m, "produccion", true, [],
                        [
                            new IngredienteRecetaEntrada(ingTomateId, 2m, false, RecetaReglas.ModalidadInsumo),
                            new IngredienteRecetaEntrada(ingSalId, 0.5m, false, RecetaReglas.ModalidadInsumo)
                        ],
                        "Licuar tomate con sal al momento.",
                        EsSubreceta: true,
                        NombreSubreceta: subName,
                        UnidadSubreceta: "porción"),
                    adminUid, $"adm_elab_{tag}", "admin", "127.0.0.1", default);

                var recipes = await recRepo.ListarAsync(default);
                recTortitaId = recipes.Single(r => r.ProductoId == prodTortitaId).Id;
                var subRec = recipes.Single(r => r.EsSubreceta && r.Nombre.Equals(subName, StringComparison.OrdinalIgnoreCase));
                subSalsaProdId = subRec.ProductoId;
                createdProductIds.Add(subSalsaProdId);

                // 3. Producir lote de 10 TORTITA DE CARNE -> descuenta carne (-2) y sal (-1), ingresa +10 tortitas con costo Q 6.20
                await recRepo.CrearOrdenAsync(
                    new NuevaOrdenProduccion(branchId, recTortitaId, 10m, "Lote inicial QA"),
                    adminUid, $"adm_elab_{tag}", "admin", "127.0.0.1", default);
                var orden = (await recRepo.ListarOrdenesAsync(branchId, default)).Single(o => o.ProductoId == prodTortitaId && o.Estado == "Pendiente");
                await recRepo.CompletarOrdenAsync(orden.Id, branchId, 10m, "Producido OK", adminUid, $"adm_elab_{tag}", "admin", "127.0.0.1", default);

                var tortitaProd = await db.Productos.AsNoTracking().SingleAsync(p => p.Id == prodTortitaId);
                var stocksAfterProd = await db.ExistenciasInventario.AsNoTracking()
                    .Where(e => e.SucursalId == branchId)
                    .ToDictionaryAsync(e => e.ProductoId, e => e.Cantidad);
                Check(stocksAfterProd[ingCarneId] == 8m && stocksAfterProd[ingSalId] == 9m && stocksAfterProd[prodTortitaId] == 10m,
                    "Producción de 10 tortitas descontó carne (-2), sal (-1) e ingresó +10 tortitas elaboradas");
                Check(tortitaProd.CostoUnitario == 6.20m,
                    $"Producción actualizó el costo unitario del insumo elaborado TORTITA DE CARNE a Q 6.20 (obtenido: {tortitaProd.CostoUnitario})");

                // 4. Receta de HAMBURGUESA combinando insumo elaborado (ModalidadInsumo) + subreceta al momento (ModalidadSubrecetaMomento)
                await recRepo.GuardarAsync(
                    new GuardarReceta(
                        prodHamburguesaId, 1m, "venta", true, [],
                        [
                            new IngredienteRecetaEntrada(prodTortitaId, 1m, EsOpcional: false, ModalidadConsumo: RecetaReglas.ModalidadInsumo),
                            new IngredienteRecetaEntrada(ingPanId, 1m, EsOpcional: false, ModalidadConsumo: RecetaReglas.ModalidadInsumo),
                            new IngredienteRecetaEntrada(ingSalId, 0.05m, EsOpcional: false, ModalidadConsumo: RecetaReglas.ModalidadInsumo),
                            new IngredienteRecetaEntrada(subSalsaProdId, 1m, EsOpcional: true, ModalidadConsumo: RecetaReglas.ModalidadSubrecetaMomento)
                        ],
                        "Asar tortita elaborada, armar en pan y terminar con salsa al momento.",
                        EsSubreceta: false,
                        NombreReceta: $"REC HAMBURGUESA {tag}"),
                    adminUid, $"adm_elab_{tag}", "admin", "127.0.0.1", default);

                await recRepo.GuardarAsync(
                    new GuardarReceta(
                        prodComboId, 1m, "venta", true, [],
                        [new IngredienteRecetaEntrada(prodHamburguesaId, 1m, false, RecetaReglas.ModalidadInsumo)],
                        EsSubreceta: false,
                        NombreReceta: $"REC COMBO {tag}"),
                    adminUid, $"adm_elab_{tag}", "admin", "127.0.0.1", default);

                var allAfter = await recRepo.ListarAsync(default);
                var recHamb = allAfter.Single(r => r.ProductoId == prodHamburguesaId);
                recHambId = recHamb.Id;
                Check(recHamb.Ingredientes.Single(i => i.ProductoId == prodTortitaId).ModalidadConsumo == RecetaReglas.ModalidadInsumo
                    && recHamb.Ingredientes.Single(i => i.ProductoId == subSalsaProdId).ModalidadConsumo == RecetaReglas.ModalidadSubrecetaMomento,
                    "Receta de HAMBURGUESA persiste exactamente modalidad 'insumo' para tortita elaborada y 'subreceta_momento' para salsa");

                // Duplicación conserva ambas modalidades
                var clonedId = await recRepo.AsignarProductoAsync(recHambId, prodClonId, duplicarSiAsignada: true, adminUid, $"adm_elab_{tag}", "admin", "127.0.0.1", default);
                var recClon = (await recRepo.ListarAsync(default)).Single(r => r.Id == clonedId);
                Check(recClon.Ingredientes.Single(i => i.ProductoId == prodTortitaId).ModalidadConsumo == RecetaReglas.ModalidadInsumo
                    && recClon.Ingredientes.Single(i => i.ProductoId == subSalsaProdId).ModalidadConsumo == RecetaReglas.ModalidadSubrecetaMomento,
                    "Duplicar receta conserva las modalidades de consumo de cada componente");

                // 5. Protecciones: ciclos directos/indirectos, desactivación, desasignación, insumo en subreceta
                await RejectAsync<InvalidOperationException>(
                    () => recRepo.GuardarAsync(
                        new GuardarReceta(prodTortitaId, 10m, "produccion", true, [],
                            [new IngredienteRecetaEntrada(prodHamburguesaId, 1m, false, RecetaReglas.ModalidadInsumo)],
                            RecetaId: recTortitaId, NombreReceta: $"REC TORTITA {tag}"),
                        adminUid, $"adm_elab_{tag}", "admin", "127.0.0.1", default),
                    "Rechaza ciclo directo de 2 pasos (TORTITA -> HAMBURGUESA -> TORTITA)", "circular");

                await RejectAsync<InvalidOperationException>(
                    () => recRepo.GuardarAsync(
                        new GuardarReceta(prodTortitaId, 10m, "produccion", true, [],
                            [new IngredienteRecetaEntrada(prodComboId, 1m, false, RecetaReglas.ModalidadInsumo)],
                            RecetaId: recTortitaId, NombreReceta: $"REC TORTITA {tag}"),
                        adminUid, $"adm_elab_{tag}", "admin", "127.0.0.1", default),
                    "Rechaza ciclo indirecto de 3 pasos (TORTITA -> COMBO -> HAMBURGUESA -> TORTITA)", "circular");

                await RejectAsync<InvalidOperationException>(
                    () => recRepo.GuardarAsync(
                        new GuardarReceta(prodTortitaId, 10m, "produccion", false, [],
                            [new IngredienteRecetaEntrada(ingCarneId, 2m), new IngredienteRecetaEntrada(ingSalId, 1m)],
                            RecetaId: recTortitaId, NombreReceta: $"REC TORTITA {tag}"),
                        adminUid, $"adm_elab_{tag}", "admin", "127.0.0.1", default),
                    "Rechaza desactivar la receta de un insumo elaborado usado en otra receta", "desactivar");

                await RejectAsync<InvalidOperationException>(
                    () => recRepo.AsignarProductoAsync(recTortitaId, null, false, adminUid, $"adm_elab_{tag}", "admin", "127.0.0.1", default),
                    "Rechaza desasignar la receta de un insumo elaborado usado en otra receta", "desasignar");

                await RejectAsync<InvalidOperationException>(
                    () => recRepo.GuardarAsync(
                        new GuardarReceta(ingTomateId, 1m, "produccion", true, [],
                            [new IngredienteRecetaEntrada(ingSalId, 1m)],
                            NombreReceta: $"REC TOMATE {tag}"),
                        adminUid, $"adm_elab_{tag}", "admin", "127.0.0.1", default),
                    "Rechaza crear receta sobre un insumo base ya utilizado dentro de una subreceta", "subreceta");

                // Editar una receta elaborada activa usada por otra receta SÍ está permitido
                await recRepo.GuardarAsync(
                    new GuardarReceta(prodTortitaId, 10m, "produccion", true, [],
                        [new IngredienteRecetaEntrada(ingCarneId, 2m), new IngredienteRecetaEntrada(ingSalId, 1m)],
                        "Mezclar carne molida con sal, reposar 5 min y formar 10 tortitas.",
                        RecetaId: recTortitaId, NombreReceta: $"REC TORTITA {tag}"),
                    adminUid, $"adm_elab_{tag}", "admin", "127.0.0.1", default);
                Console.WriteLine("OK: Permite editar una receta activa de insumo elaborado mientras se mantenga activa y sin ciclos");
            }

            // 6. Disponibilidad en POS ContextoAsync
            await using (var db = NewDb())
            {
                var ctx = (await new PosRepository(db).ContextoAsync(cashierUid, default))!;
                var hamb = ctx.Productos.Single(p => p.Id == prodHamburguesaId);
                Check(hamb.ExistenciaVenta == 10m,
                    $"POS Contexto calcula disponibilidad = 10 para HAMBURGUESA (limitada por 10 tortitas elaboradas aunque SALSA tenga existencia 0; obtenido: {hamb.ExistenciaVenta})");
            }

            // 7. Venta en POS (2 HAMBURGUESAS): valida doble modalidad, costos y cero duplicidad
            PosVentaResultado venta1;
            await using (var db = NewDb())
            {
                venta1 = await new PosRepository(db).RegistrarVentaAsync(
                    new NuevaPosVenta(
                        Guid.NewGuid().ToString(), "Efectivo", 100m, "Cliente QA",
                        [new PosVentaLineaSolicitud(prodHamburguesaId, 2m, 45m, false, null)],
                        false, "", null, "", "CF"),
                    cashierUid, $"caj_elab_{tag}", "viewer", branchId, "127.0.0.1", default);
            }

            await using (var db = NewDb())
            {
                var stocks = await db.ExistenciasInventario.AsNoTracking()
                    .Where(e => e.SucursalId == branchId)
                    .ToDictionaryAsync(e => e.ProductoId, e => e.Cantidad);
                Check(stocks[prodTortitaId] == 8m, $"Venta POS x2 descontó -2 TORTITA DE CARNE (saldo: {stocks[prodTortitaId]})");
                Check(stocks[ingPanId] == 18m, $"Venta POS x2 descontó -2 PAN (saldo: {stocks[ingPanId]})");
                Check(stocks[ingTomateId] == 9.6m, $"Venta POS x2 descontó -0.4 TOMATE desde SALSA AL MOMENTO (saldo: {stocks[ingTomateId]})");
                Check(stocks[ingSalId] == 8.8m, $"Venta POS x2 descontó -0.2 SAL (0.1 directa + 0.1 salsa, sin sal de tortita; saldo: {stocks[ingSalId]})");
                Check(stocks[ingCarneId] == 8m, $"Venta POS x2 NO descontó nuevamente CARNE MOLIDA de la tortita (saldo: {stocks[ingCarneId]})");
                Check(!stocks.TryGetValue(subSalsaProdId, out var salsaStock) || salsaStock == 0m,
                    "Venta POS x2 NO descontó existencias propias de SALSA AL MOMENTO");

                var movsVenta1 = await db.MovimientosInventario.AsNoTracking()
                    .Where(m => m.SucursalId == branchId && m.Tipo == "Venta" && m.Referencia == venta1.Id)
                    .ToListAsync();
                Check(movsVenta1.Count == 4 && movsVenta1.Count(m => m.ProductoId == ingSalId) == 1,
                    $"Venta POS generó exactamente 4 movimientos sin duplicidad (1 solo movimiento consolidado para SAL; total: {movsVenta1.Count})");
                Check(movsVenta1.Single(m => m.ProductoId == ingTomateId).Observacion.Contains("SUBRECETA", StringComparison.OrdinalIgnoreCase),
                    "Movimiento de inventario de tomate registra referencia a la subreceta preparada al momento");

                var itemVenta1 = await db.PosVentaItems.AsNoTracking().SingleAsync(i => i.VentaId == venta1.Id);
                Check(itemVenta1.CostoUnitario == 10.50m,
                    $"Costo unitario en PosVentaItem exacto: 6.20 + 2.50 + 0.10 + 1.70 = 10.50 (obtenido: {itemVenta1.CostoUnitario})");
            }

            // 8. Venta en POS excluyendo la subreceta opcional al momento (1 HAMBURGUESA sin SALSA AL MOMENTO)
            await using (var db = NewDb())
            {
                await new PosRepository(db).RegistrarVentaAsync(
                    new NuevaPosVenta(
                        Guid.NewGuid().ToString(), "Efectivo", 50m, "Cliente Sin Salsa",
                        [new PosVentaLineaSolicitud(prodHamburguesaId, 1m, 45m, false, [subSalsaProdId])],
                        false, "Sin salsa", null, "", "CF"),
                    cashierUid, $"caj_elab_{tag}", "viewer", branchId, "127.0.0.1", default);
            }

            await using (var db = NewDb())
            {
                var stocks = await db.ExistenciasInventario.AsNoTracking()
                    .Where(e => e.SucursalId == branchId)
                    .ToDictionaryAsync(e => e.ProductoId, e => e.Cantidad);
                Check(stocks[prodTortitaId] == 7m && stocks[ingPanId] == 17m && stocks[ingTomateId] == 9.6m && stocks[ingSalId] == 8.75m && stocks[ingCarneId] == 8m,
                    "Venta POS sin subreceta opcional descontó tortita (-1), pan (-1), sal directa (-0.05) y 0 tomate/carne");
            }

            // 9. Envío de pedido en Mesas (1 HAMBURGUESA) aplica exactamente la misma lógica dual
            await using (var db = NewDb())
            {
                var mesasRepo = new MesasRepository(db, new PosRepository(db));
                var zone = await mesasRepo.CrearZonaAsync(branchId, new GuardarZonaMesaSolicitud("Salón Elab", 1, true), adminUid, $"adm_elab_{tag}", "admin", "127.0.0.1", default);
                await mesasRepo.GuardarConfiguracionAsync(branchId, new GuardarMesaConfiguracionSolicitud(true, "Plano", zone.Id), adminUid, $"adm_elab_{tag}", "admin", "127.0.0.1", default);
                var mesa = await mesasRepo.CrearMesaAsync(branchId, new CrearMesaSolicitud(zone.Id, "M1", "Mesa 1", 4, "Cuadrada", 1), adminUid, $"adm_elab_{tag}", "admin", "127.0.0.1", default);
                var cuenta = await mesasRepo.AbrirCuentaAsync(branchId, new AbrirCuentaMesaSolicitud(mesa.Id, "", "Cliente Mesa", "CF", $"open-elab-{tag}"), cashierUid, $"caj_elab_{tag}", "viewer", "127.0.0.1", default);
                var draft = await mesasRepo.GuardarPendientesAsync(branchId, cuenta.Id,
                    new GuardarPendientesCuentaSolicitud(cuenta.Version, "", "Cliente Mesa", "CF",
                        [new CuentaMesaItemBorradorSolicitud(prodHamburguesaId, 1m, 45m, false, "", null, null)]),
                    cashierUid, $"caj_elab_{tag}", "viewer", "127.0.0.1", default);
                await mesasRepo.EnviarPedidoAsync(branchId, cuenta.Id,
                    new EnviarPedidoMesaSolicitud(draft.Version, "", "", false, $"send-elab-{tag}"),
                    cashierUid, $"caj_elab_{tag}", "viewer", "127.0.0.1", default);
            }

            await using (var db = NewDb())
            {
                var stocks = await db.ExistenciasInventario.AsNoTracking()
                    .Where(e => e.SucursalId == branchId)
                    .ToDictionaryAsync(e => e.ProductoId, e => e.Cantidad);
                Check(stocks[prodTortitaId] == 6m && stocks[ingPanId] == 16m && stocks[ingTomateId] == 9.4m && stocks[ingSalId] == 8.65m && stocks[ingCarneId] == 8m,
                    "Envío en Mesas descontó tortita elaborada (-1), pan (-1), tomate (-0.2), sal consolidada (-0.1) y 0 carne molida");
                var loteTortita = await db.LotesSucursal.AsNoTracking().SingleAsync(l => l.SucursalId == branchId && l.ProductoId == prodTortitaId);
                Check(loteTortita.Disponible == 6m,
                    $"Envío en Mesas mantiene conciliado el lote FIFO de TORTITA DE CARNE en 6 (obtenido: {loteTortita.Disponible})");
            }

            // 10. Verificación MVC RecetasController: al editar HAMBURGUESA separa Bloque 2 (insumo / elaborado) y Bloque 3 (subreceta_momento)
            await using (var db = NewDb())
            {
                var claims = new List<Claim>
                {
                    new(ClaimTypes.NameIdentifier, adminUid),
                    new(ClaimTypes.Name, $"adm_elab_{tag}"),
                    new(ClaimTypes.Role, "admin"),
                    new("sucursal_id", branchId)
                };
                var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "checks")) };
                var controller = new RecetasController(
                    new GestionarRecetas(new RecetasRepository(db)),
                    new GestionarProductos(new ProductosRepository(db)),
                    new ComplementosRepository(db),
                    db)
                {
                    ControllerContext = new ControllerContext { HttpContext = http }
                };

                var view = (ViewResult)await controller.Index(branchId, recHambId, "recetas", null, false, "habilitados", default);
                var vm = (RecetasIndexViewModel)view.Model!;
                Check(vm.Form.Ingredientes.Any(i => i.ProductoId == prodTortitaId && i.ModalidadConsumo == RecetaReglas.ModalidadInsumo)
                    && vm.Form.Ingredientes.All(i => i.ProductoId != subSalsaProdId),
                    "RecetasController separa TORTITA DE CARNE (insumo elaborado) en Bloque 2 (Ingredientes) sin mezclar subrecetas al momento");
                Check(vm.Form.Subrecetas.Count == 1
                    && vm.Form.Subrecetas[0].ProductoId == subSalsaProdId
                    && vm.Form.Subrecetas[0].ModalidadConsumo == RecetaReglas.ModalidadSubrecetaMomento,
                    "RecetasController coloca SALSA AL MOMENTO exclusivamente en Bloque 3 (Subrecetas al momento)");
                Check(vm.TodosProductos.Single(p => p.Id == prodTortitaId).VisibleEnSucursal
                    && vm.Recetas.Any(r => r.Id == recTortitaId)
                    && !vm.ProductosVentaHabilitadosIds.Contains(prodTortitaId),
                    "RecetasController con filtro de sucursal mantiene visible TORTITA DE CARNE y su receta sin exponerla en venta directa del POS");

                var catBranch = await new ProductosRepository(db).ConsultarCatalogoAsync(
                    new FiltroCatalogoProductos(branchId, TamanoPagina: 50, Visibilidad: "habilitados"),
                    default);
                Check(catBranch.Filas.Any(f => f.Producto.Id == prodTortitaId),
                    "Catálogo de Productos filtrado por sucursal mantiene disponible el insumo elaborado TORTITA DE CARNE");
            }

            Console.WriteLine("Todas las verificaciones de insumos elaborados y subrecetas al momento en PostgreSQL pasaron.");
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
                    DELETE FROM inventario_movimientos WHERE sucursal_id = {branchId};
                    DELETE FROM pos_tickets_pdf WHERE venta_id IN (SELECT id FROM pos_ventas WHERE sucursal_id = {branchId});
                    DELETE FROM comprobante_ventas WHERE sucursal_id = {branchId};
                    DELETE FROM pos_incidencias WHERE sucursal_id = {branchId};
                    DELETE FROM pos_venta_items WHERE venta_id IN (SELECT id FROM pos_ventas WHERE sucursal_id = {branchId});
                    DELETE FROM cuentas_mesa_operaciones WHERE sucursal_id = {branchId};
                    DELETE FROM cuentas_mesa_eventos WHERE sucursal_id = {branchId};
                    UPDATE envios_mesa SET comanda_id = NULL WHERE sucursal_id = {branchId};
                    DELETE FROM comandas WHERE sucursal_id = {branchId};
                    DELETE FROM cuenta_mesa_items WHERE cuenta_id IN (SELECT id FROM cuentas_mesa WHERE sucursal_id = {branchId});
                    DELETE FROM envios_mesa WHERE sucursal_id = {branchId};
                    UPDATE cuentas_mesa SET venta_id = NULL WHERE sucursal_id = {branchId};
                    DELETE FROM pos_ventas WHERE sucursal_id = {branchId};
                    DELETE FROM cuentas_mesa WHERE sucursal_id = {branchId};
                    DELETE FROM distribuciones_mesas WHERE sucursal_id = {branchId};
                    DELETE FROM mesas_lotes_operaciones WHERE sucursal_id = {branchId};
                    UPDATE mesas_configuracion SET zona_inicial_id = NULL WHERE sucursal_id = {branchId};
                    DELETE FROM mesas WHERE sucursal_id = {branchId};
                    DELETE FROM mesas_configuracion WHERE sucursal_id = {branchId};
                    DELETE FROM zonas_mesas WHERE sucursal_id = {branchId};
                    DELETE FROM inventario_sucursal_lotes WHERE sucursal_id = {branchId};
                    DELETE FROM ordenes_produccion WHERE sucursal_id = {branchId};
                    DELETE FROM productos_menu_sucursal WHERE sucursal_id = {branchId};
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
}
