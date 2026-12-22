using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Infrastructure.Persistence;
using ControlOperativo.Infrastructure.Printing;
using ControlOperativo.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

static class IngredientesOpcionalesChecks
{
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

        static async Task RejectAsync<TException>(Func<Task> action, string message, string? expectedFragment = null) where TException : Exception
        {
            try
            {
                await action();
            }
            catch (TException ex)
            {
                if (!string.IsNullOrEmpty(expectedFragment) && !ex.Message.Contains(expectedFragment, StringComparison.OrdinalIgnoreCase))
                    throw new Exception($"FALLO: {message} (mensaje inesperado: {ex.Message})");
                Console.WriteLine("OK: " + message);
                return;
            }
            throw new Exception("FALLO (se esperaba rechazo): " + message);
        }

        var tag = Guid.NewGuid().ToString("N")[..8];
        var branchId = $"qa-opt-suc-{tag}";
        var adminUid = $"qa-opt-adm-{tag}";
        var cashierUid = $"qa-opt-caj-{tag}";
        var turnoId = "dia";
        var todayGt = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));

        var ingVasoId = $"qa-opt-vaso-{tag}";
        var ingCremaId = $"qa-opt-crema-{tag}";
        var ingDoritoId = $"qa-opt-dorito-{tag}";
        var ingElotinId = $"qa-opt-elotin-{tag}";
        var ingQuesoId = $"qa-opt-queso-{tag}";
        var ingMayoId = $"qa-opt-mayo-{tag}";

        var prodEsquiteDoritoId = $"qa-opt-esq-dor-{tag}";
        var prodEsquiteQuesoId = $"qa-opt-esq-qso-{tag}";
        var prodClonDestinoId = $"qa-opt-clon-{tag}";

        var createdProductIds = new List<string>
        {
            ingVasoId, ingCremaId, ingDoritoId, ingElotinId, ingQuesoId, ingMayoId,
            prodEsquiteDoritoId, prodEsquiteQuesoId, prodClonDestinoId
        };
        var createdGroupIds = new List<string>();

        try
        {
            // 1. Setup isolated branch, users, open shift, and shared ingredients
            await using (var setup = NewDb())
            {
                setup.Sucursales.Add(Sucursal.Crear(branchId, $"Sucursal Opt QA {tag}", "QA Corp", "Zona 1", null, true, 0, 0, "turnos", "{}"));
                await setup.SaveChangesAsync();

                var hash = PasswordHashService.Hash("Clave-Opt-123!");
                setup.Usuarios.AddRange(
                    new UsuarioCuenta { Uid = adminUid, Username = $"adm_opt_{tag}", Email = $"ao_{tag}@qa.local", EmailLower = $"ao_{tag}@qa.local", Role = "admin", SucursalId = branchId, PasswordHash = hash, TokenVersion = 1, CreatedAt = DateTime.UtcNow },
                    new UsuarioCuenta { Uid = cashierUid, Username = $"caj_opt_{tag}", Email = $"co_{tag}@qa.local", EmailLower = $"co_{tag}@qa.local", Role = "viewer", SucursalId = branchId, PasswordHash = hash, TokenVersion = 1, CreatedAt = DateTime.UtcNow });

                if (!await setup.TurnosCaja.AnyAsync(t => t.Id == turnoId))
                    setup.TurnosCaja.Add(new TurnoCaja { Id = turnoId, Nombre = "Día Opt", Orden = 99, Activo = true });
                var cashboxId=$"qa-opt-caja-{tag}";
                setup.CajasFisicas.Add(new CajaFisica{Id=cashboxId,SucursalId=branchId,Nombre=$"Caja Opt {tag}",Terminal=$"OPT-{tag}",Activa=true,CreatedAt=DateTime.UtcNow,UpdatedAt=DateTime.UtcNow});

                setup.Productos.AddRange(
                    new Producto { Id = ingVasoId, Codigo = $"VSO-{tag}", CodigoBarras = "", Nombre = $"VASO 12 OZ {tag}", Unidad = "Unidad", Categoria = "Insumos", Activo = true, Vendible = false, Tipo = "Insumo", PrecioVenta = 0, CostoUnitario = 1.5m, UpdatedAt = DateTime.UtcNow },
                    new Producto { Id = ingCremaId, Codigo = $"CRM-{tag}", CodigoBarras = "", Nombre = $"CREMA BATIDA {tag}", Unidad = "porción", Categoria = "Insumos", Activo = true, Vendible = false, Tipo = "Insumo", PrecioVenta = 0, CostoUnitario = 2m, UpdatedAt = DateTime.UtcNow },
                    new Producto { Id = ingDoritoId, Codigo = $"DRT-{tag}", CodigoBarras = "", Nombre = $"DORITO VERDE {tag}", Unidad = "Unidad", Categoria = "Insumos", Activo = true, Vendible = false, Tipo = "Insumo", PrecioVenta = 0, CostoUnitario = 5m, UpdatedAt = DateTime.UtcNow },
                    new Producto { Id = ingElotinId, Codigo = $"ELT-{tag}", CodigoBarras = "", Nombre = $"ELOTIN {tag}", Unidad = "porción", Categoria = "Insumos", Activo = true, Vendible = false, Tipo = "Insumo", PrecioVenta = 0, CostoUnitario = 4m, UpdatedAt = DateTime.UtcNow },
                    new Producto { Id = ingQuesoId, Codigo = $"QSO-{tag}", CodigoBarras = "", Nombre = $"QUESO {tag}", Unidad = "porción", Categoria = "Insumos", Activo = true, Vendible = false, Tipo = "Insumo", PrecioVenta = 0, CostoUnitario = 2m, UpdatedAt = DateTime.UtcNow },
                    new Producto { Id = ingMayoId, Codigo = $"MYO-{tag}", CodigoBarras = "", Nombre = $"MAYONESA {tag}", Unidad = "porción", Categoria = "Insumos", Activo = true, Vendible = false, Tipo = "Insumo", PrecioVenta = 0, CostoUnitario = 1m, UpdatedAt = DateTime.UtcNow },
                    new Producto { Id = prodEsquiteDoritoId, Codigo = $"EDV-{tag}", CodigoBarras = "", Nombre = $"ESQUITE DORITO VERDE {tag}", Unidad = "Unidad", Categoria = "ESQUITES", Activo = true, Vendible = true, Tipo = "Transformado", PrecioVenta = 25m, CostoUnitario = 0, RequiereCocina = true, TiempoEstimadoMinutos = 5, UpdatedAt = DateTime.UtcNow },
                    new Producto { Id = prodEsquiteQuesoId, Codigo = $"EQS-{tag}", CodigoBarras = "", Nombre = $"ESQUITE DE QUESO {tag}", Unidad = "Unidad", Categoria = "ESQUITES", Activo = true, Vendible = true, Tipo = "Transformado", PrecioVenta = 20m, CostoUnitario = 0, RequiereCocina = true, TiempoEstimadoMinutos = 5, UpdatedAt = DateTime.UtcNow },
                    new Producto { Id = prodClonDestinoId, Codigo = $"CLN-{tag}", CodigoBarras = "", Nombre = $"ESQUITE CLON {tag}", Unidad = "Unidad", Categoria = "ESQUITES", Activo = true, Vendible = true, Tipo = "Transformado", PrecioVenta = 25m, CostoUnitario = 0, RequiereCocina = true, TiempoEstimadoMinutos = 5, UpdatedAt = DateTime.UtcNow });
                await setup.SaveChangesAsync();

                setup.ExistenciasInventario.AddRange(
                    new InventarioExistencia { SucursalId = branchId, ProductoId = ingVasoId, Cantidad = 20m, UpdatedAt = DateTime.UtcNow },
                    new InventarioExistencia { SucursalId = branchId, ProductoId = ingCremaId, Cantidad = 20m, UpdatedAt = DateTime.UtcNow },
                    new InventarioExistencia { SucursalId = branchId, ProductoId = ingDoritoId, Cantidad = 20m, UpdatedAt = DateTime.UtcNow },
                    new InventarioExistencia { SucursalId = branchId, ProductoId = ingElotinId, Cantidad = 20m, UpdatedAt = DateTime.UtcNow },
                    new InventarioExistencia { SucursalId = branchId, ProductoId = ingQuesoId, Cantidad = 20m, UpdatedAt = DateTime.UtcNow },
                    new InventarioExistencia { SucursalId = branchId, ProductoId = ingMayoId, Cantidad = 20m, UpdatedAt = DateTime.UtcNow });
                await setup.SaveChangesAsync();

                await new CajaRepository(setup).AbrirAsync(
                    CajaArqueoFixture.Apertura(todayGt, branchId, turnoId, cashboxId, 100m),
                    cashierUid, $"caj_opt_{tag}", "viewer", "127.0.0.1", default);
            }

            // 2. Per-presentation customization: Frappé 12 oz (Crema OPCIONAL) vs Frappé 16 oz (Crema OBLIGATORIA)
            string frappe12Id, frappe16Id, frappe20Id;
            await using (var db = NewDb())
            {
                var activeCategory = await db.CategoriasProducto.AsNoTracking()
                    .Where(c => c.Activa)
                    .OrderBy(c => c.Orden)
                    .Select(c => c.Nombre)
                    .FirstOrDefaultAsync() ?? "";
                var presRepo = new PresentacionesRepository(db);
                var groupId = await presRepo.CrearConPresentacionesAsync(
                    new CrearProductoConPresentacionesDatos(
                        $"FRAPPE QA {tag}", activeCategory, "Transformado", true, 5, true,
                        [
                            new NuevaPresentacionEntrada("12 OZ", 22m, "Unidad", $"FRP12-{tag}", "", 0, 0, null, true, true, 1, 1m, "venta", true,
                            [
                                new IngredienteRecetaEntrada(ingVasoId, 1m, EsOpcional: false),
                                new IngredienteRecetaEntrada(ingCremaId, 1m, EsOpcional: true)
                            ]),
                            new NuevaPresentacionEntrada("16 OZ", 28m, "Unidad", $"FRP16-{tag}", "", 0, 0, null, true, true, 2, 1m, "venta", true,
                            [
                                new IngredienteRecetaEntrada(ingVasoId, 1m, EsOpcional: false),
                                new IngredienteRecetaEntrada(ingCremaId, 2m, EsOpcional: false)
                            ])
                        ]),
                    adminUid, $"adm_opt_{tag}", "admin", branchId, "127.0.0.1", default);

                createdGroupIds.Add(groupId);
                var detail = (await presRepo.ObtenerGrupoAsync(groupId, branchId, default))!;
                frappe12Id = detail.Presentaciones.Single(p => p.PresentacionNombre == "12 OZ").ProductoId;
                frappe16Id = detail.Presentaciones.Single(p => p.PresentacionNombre == "16 OZ").ProductoId;
                createdProductIds.AddRange([frappe12Id, frappe16Id]);

                // Agregar presentación copiando receta desde 12 OZ -> debe conservar EsOpcional
                frappe20Id = await presRepo.AgregarPresentacionAsync(
                    groupId,
                    new NuevaPresentacionEntrada("20 OZ", 32m, "Unidad", $"FRP20-{tag}", "", 0, 0, null, true, true, 3),
                    frappe12Id,
                    adminUid, $"adm_opt_{tag}", "admin", branchId, "127.0.0.1", default);
                createdProductIds.Add(frappe20Id);
            }

            // 3. Per-product customization (same ingredient QUESO optional in Esquite Dorito Verde, mandatory in Esquite de Queso) + clone + subrecipe
            string recEsquiteDoritoId;
            await using (var db = NewDb())
            {
                var recRepo = new RecetasRepository(db);
                await recRepo.GuardarAsync(
                    new GuardarReceta(
                        prodEsquiteDoritoId, 1m, "venta", true, [],
                        [
                            new IngredienteRecetaEntrada(ingDoritoId, 1m, EsOpcional: false),
                            new IngredienteRecetaEntrada(ingElotinId, 1m, EsOpcional: false),
                            new IngredienteRecetaEntrada(ingQuesoId, 1m, EsOpcional: true),
                            new IngredienteRecetaEntrada(ingMayoId, 1m, EsOpcional: true)
                        ],
                        NombreReceta: $"REC ESQUITE DORITO {tag}"),
                    adminUid, $"adm_opt_{tag}", "admin", "127.0.0.1", default);

                await recRepo.GuardarAsync(
                    new GuardarReceta(
                        prodEsquiteQuesoId, 1m, "venta", true, [],
                        [
                            new IngredienteRecetaEntrada(ingElotinId, 1m, EsOpcional: false),
                            new IngredienteRecetaEntrada(ingQuesoId, 2m, EsOpcional: false),
                            new IngredienteRecetaEntrada(ingMayoId, 1m, EsOpcional: true)
                        ],
                        NombreReceta: $"REC ESQUITE QUESO {tag}"),
                    adminUid, $"adm_opt_{tag}", "admin", "127.0.0.1", default);

                var initialList = await recRepo.ListarAsync(default);
                recEsquiteDoritoId = initialList.Single(r => r.ProductoId == prodEsquiteDoritoId).Id;

                // Duplicar receta hacia prodClonDestinoId -> debe conservar EsOpcional
                var clonedId = await recRepo.AsignarProductoAsync(
                    recEsquiteDoritoId, prodClonDestinoId, duplicarSiAsignada: true,
                    adminUid, $"adm_opt_{tag}", "admin", "127.0.0.1", default);

                // Subreceta: aunque envíe EsOpcional=true, se guarda como obligatorio (false)
                var subName = $"ADEREZO QA {tag}";
                await recRepo.GuardarAsync(
                    new GuardarReceta(
                        "", 10m, "produccion", true, [],
                        [new IngredienteRecetaEntrada(ingMayoId, 5m, EsOpcional: true)],
                        EsSubreceta: true,
                        NombreSubreceta: subName,
                        UnidadSubreceta: "porción"),
                    adminUid, $"adm_opt_{tag}", "admin", "127.0.0.1", default);

                var allRecipes = await recRepo.ListarAsync(default);
                var subRec = allRecipes.Single(r => r.EsSubreceta && r.Nombre.Equals(subName, StringComparison.OrdinalIgnoreCase));
                createdProductIds.Add(subRec.ProductoId);
                Check(subRec.Ingredientes.Single().EsOpcional == false,
                    "Una subreceta interna siempre conserva sus insumos base como obligatorios (EsOpcional = false)");

                var rec20 = allRecipes.Single(r => r.ProductoId == frappe20Id);
                Check(rec20.Ingredientes.Single(i => i.ProductoId == ingVasoId).EsOpcional == false
                    && rec20.Ingredientes.Single(i => i.ProductoId == ingCremaId).EsOpcional == true,
                    "Copiar receta a nueva presentación conserva exactamente Obligatorio/Opcional");

                var recClon = allRecipes.Single(r => r.Id == clonedId);
                Check(recClon.Ingredientes.Single(i => i.ProductoId == ingDoritoId).EsOpcional == false
                    && recClon.Ingredientes.Single(i => i.ProductoId == ingQuesoId).EsOpcional == true
                    && recClon.Ingredientes.Single(i => i.ProductoId == ingMayoId).EsOpcional == true,
                    "Duplicar receta hacia otro producto conserva exactamente Obligatorio/Opcional");
            }

            // 4. POS ContextoAsync expone los flags exactos por producto y presentación
            await using (var db = NewDb())
            {
                var ctx = (await new PosRepository(db).ContextoAsync(cashierUid, default))!;
                var p12 = ctx.Productos.Single(p => p.Id == frappe12Id);
                var p16 = ctx.Productos.Single(p => p.Id == frappe16Id);
                var pDor = ctx.Productos.Single(p => p.Id == prodEsquiteDoritoId);
                var pQso = ctx.Productos.Single(p => p.Id == prodEsquiteQuesoId);

                Check(p12.Ingredientes!.Single(i => i.Id == ingVasoId).EsOpcional == false
                    && p12.Ingredientes!.Single(i => i.Id == ingCremaId).EsOpcional == true,
                    "POS Contexto: Frappé 12 oz expone Vaso obligatorio y Crema opcional");
                Check(p16.Ingredientes!.Single(i => i.Id == ingVasoId).EsOpcional == false
                    && p16.Ingredientes!.Single(i => i.Id == ingCremaId).EsOpcional == false,
                    "POS Contexto: Frappé 16 oz expone Crema obligatoria (independiente de 12 oz)");
                Check(pDor.Ingredientes!.Single(i => i.Id == ingDoritoId).EsOpcional == false
                    && pDor.Ingredientes!.Single(i => i.Id == ingElotinId).EsOpcional == false
                    && pDor.Ingredientes!.Single(i => i.Id == ingQuesoId).EsOpcional == true
                    && pDor.Ingredientes!.Single(i => i.Id == ingMayoId).EsOpcional == true,
                    "POS Contexto: Esquite Dorito Verde expone Dorito/Elotín obligatorios y Queso/Mayonesa opcionales");
                Check(pQso.Ingredientes!.Single(i => i.Id == ingQuesoId).EsOpcional == false
                    && pQso.Ingredientes!.Single(i => i.Id == ingMayoId).EsOpcional == true,
                    "POS Contexto: Esquite de Queso expone Queso obligatorio (sin restricción global)");
            }

            // 5. POS rejects removing ANY mandatory ingredient (even via direct API request)
            async Task<PosVentaResultado> SellAsync(string productId, decimal qty, decimal price, string[]? excluded = null, string reason = "")
            {
                await using var db = NewDb();
                return await new PosRepository(db).RegistrarVentaAsync(
                    new NuevaPosVenta(
                        Guid.NewGuid().ToString(), "Efectivo", 500m, "Cliente QA",
                        [new PosVentaLineaSolicitud(productId, qty, price, false, excluded)],
                        false, reason, null, "", "CF"),
                    cashierUid, $"caj_opt_{tag}", "viewer", branchId, "127.0.0.1", default);
            }

            await RejectAsync<InvalidOperationException>(
                () => SellAsync(frappe12Id, 1m, 22m, [ingVasoId], "Sin vaso"),
                "POS rechaza vender Frappé 12 oz sin VASO (obligatorio)", "obligatorio");
            await RejectAsync<InvalidOperationException>(
                () => SellAsync(frappe16Id, 1m, 28m, [ingCremaId], "Sin crema"),
                "POS rechaza vender Frappé 16 oz sin CREMA (obligatoria en 16 oz)", "obligatorio");
            await RejectAsync<InvalidOperationException>(
                () => SellAsync(prodEsquiteDoritoId, 1m, 25m, [ingDoritoId], "Sin dorito"),
                "POS rechaza vender Esquite Dorito Verde sin DORITO VERDE (obligatorio)", "obligatorio");
            await RejectAsync<InvalidOperationException>(
                () => SellAsync(prodEsquiteQuesoId, 1m, 20m, [ingQuesoId], "Sin queso"),
                "POS rechaza vender Esquite de Queso sin QUESO (obligatorio en esta receta)", "obligatorio");

            // 6. POS allows removing optional ingredients, deducts exact inventory, and sends accurate comanda to kitchen
            var saleEsquite = await SellAsync(prodEsquiteDoritoId, 2m, 25m, [ingMayoId], "Cliente sin mayonesa");
            var saleFrappe = await SellAsync(frappe12Id, 1m, 22m, [ingCremaId], "Cliente sin crema batida");

            await using (var db = NewDb())
            {
                var stocks = await db.ExistenciasInventario.AsNoTracking()
                    .Where(e => e.SucursalId == branchId)
                    .ToDictionaryAsync(e => e.ProductoId, e => e.Cantidad);

                Check(stocks[ingDoritoId] == 18m && stocks[ingElotinId] == 18m && stocks[ingQuesoId] == 18m && stocks[ingMayoId] == 20m,
                    "Inventario Esquite (x2 sin mayonesa): descuenta Dorito (-2), Elotín (-2), Queso opcional no excluido (-2) y NO descuenta Mayonesa (0)");
                Check(stocks[ingVasoId] == 19m && stocks[ingCremaId] == 20m,
                    "Inventario Frappé 12 oz (x1 sin crema): descuenta Vaso (-1) y NO descuenta Crema batida (0)");

                // Verificar comanda de cocina y ticket 80mm
                var comandaEsquiteId = await db.Database
                    .SqlQuery<string>($"SELECT id AS \"Value\" FROM comandas WHERE venta_id = {saleEsquite.Id}")
                    .SingleAsync();
                var cocinaRepo = new CocinaConfiguracionRepository(db);
                var comandaPrint = (await cocinaRepo.ObtenerComandaParaImpresionAsync(comandaEsquiteId, false, branchId, default))!;
                var esqItem = comandaPrint.Items.Single();
                Check(esqItem.Ingredientes.Single(i => i.Nombre.StartsWith("MAYONESA")).Excluido
                    && !esqItem.Ingredientes.Single(i => i.Nombre.StartsWith("DORITO VERDE")).Excluido
                    && !esqItem.Ingredientes.Single(i => i.Nombre.StartsWith("QUESO")).Excluido,
                    "Comanda de cocina registra excluido=true solo para el ingrediente opcional retirado");

                var ticketText = string.Join("\n", TicketPrinterService.BuildComandaLines(comandaPrint));
                Check(ticketText.Contains($"** SIN MAYONESA {tag} **", StringComparison.OrdinalIgnoreCase)
                    && !ticketText.Contains("SIN DORITO", StringComparison.OrdinalIgnoreCase)
                    && !ticketText.Contains("SIN QUESO", StringComparison.OrdinalIgnoreCase),
                    "Ticket de comanda de cocina imprime '** SIN MAYONESA **' sin alterar obligatorios ni opcionales conservados");

                var comandaFrappeId = await db.Database
                    .SqlQuery<string>($"SELECT id AS \"Value\" FROM comandas WHERE venta_id = {saleFrappe.Id}")
                    .SingleAsync();
                var frappePrint = (await cocinaRepo.ObtenerComandaParaImpresionAsync(comandaFrappeId, false, branchId, default))!;
                var frappeTicket = string.Join("\n", TicketPrinterService.BuildComandaLines(frappePrint));
                Check(frappeTicket.Contains($"** SIN CREMA BATIDA {tag} **", StringComparison.OrdinalIgnoreCase),
                    "Ticket de comanda de cocina refleja exclusión de crema batida en Frappé 12 oz");
            }

            // 7. Defensa en Mesas: si un ingrediente cambia de opcional a obligatorio mientras está pendiente en borrador, EnviarPedidoAsync lo rechaza
            await using (var db = NewDb())
            {
                var mesasRepo = new MesasRepository(db, new PosRepository(db));
                var zone = await mesasRepo.CrearZonaAsync(branchId, new GuardarZonaMesaSolicitud("Salón Opt", 1, true), adminUid, $"adm_opt_{tag}", "admin", "127.0.0.1", default);
                await mesasRepo.GuardarConfiguracionAsync(branchId, new GuardarMesaConfiguracionSolicitud(true, "Plano", zone.Id), adminUid, $"adm_opt_{tag}", "admin", "127.0.0.1", default);
                var mesa = await mesasRepo.CrearMesaAsync(branchId, new CrearMesaSolicitud(zone.Id, "M1", "Mesa 1", 4, "Cuadrada", 1), adminUid, $"adm_opt_{tag}", "admin", "127.0.0.1", default);
                var cuentaMesa = await mesasRepo.AbrirCuentaAsync(branchId, new AbrirCuentaMesaSolicitud(mesa.Id, "", "Cliente Mesa", "CF", $"open-opt-{tag}"), cashierUid, $"caj_opt_{tag}", "viewer", "127.0.0.1", default);

                var withDraft = await mesasRepo.GuardarPendientesAsync(branchId, cuentaMesa.Id,
                    new GuardarPendientesCuentaSolicitud(cuentaMesa.Version, "", "Cliente Mesa", "CF",
                    [new CuentaMesaItemBorradorSolicitud(prodEsquiteDoritoId, 1m, 25m, false, "", null, [ingQuesoId])]),
                    cashierUid, $"caj_opt_{tag}", "viewer", "127.0.0.1", default);

                // Cambiar QUESO a obligatorio en la receta antes del envío
                var quesoRow = await db.RecetaIngredientes.SingleAsync(x => x.RecetaId == recEsquiteDoritoId && x.ProductoId == ingQuesoId);
                quesoRow.EsOpcional = false;
                await db.SaveChangesAsync();

                await RejectAsync<InvalidOperationException>(
                    () => mesasRepo.EnviarPedidoAsync(branchId, cuentaMesa.Id, new EnviarPedidoMesaSolicitud(withDraft.Version, "", "", false, $"send-opt-{tag}"), cashierUid, $"caj_opt_{tag}", "viewer", "127.0.0.1", default),
                    "Mesas revalida al enviar y rechaza excluir un ingrediente cambiado de opcional a obligatorio", "obligatorio");
            }

            Console.WriteLine("Todas las verificaciones de ingredientes obligatorios/opcionales en PostgreSQL pasaron.");
        }
        finally
        {
            try
            {
                await using var cleanup = NewDb();
                var prodArray = createdProductIds.Distinct().ToArray();
                var groupArray = createdGroupIds.Distinct().ToArray();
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
                    DELETE FROM productos_menu_sucursal WHERE sucursal_id = {branchId};
                    DELETE FROM aperturas WHERE sucursal_id = {branchId};
                    DELETE FROM inventario_existencias WHERE sucursal_id = {branchId};
                    DELETE FROM receta_ingredientes WHERE receta_id IN (SELECT id FROM recetas WHERE producto_id = ANY({prodArray}));
                    DELETE FROM recetas WHERE producto_id = ANY({prodArray});
                    DELETE FROM productos WHERE id = ANY({prodArray});
                    DELETE FROM producto_grupos WHERE id = ANY({groupArray});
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
