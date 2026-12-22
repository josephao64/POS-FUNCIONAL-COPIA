using System.Text.Json;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

internal static class PresentacionesChecks
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
        Console.WriteLine("OK: " + message);
    }

    public static Task RunUnitAsync()
    {
        Check(ReglasPresentaciones.FormatearNombreCompleto(" elote en vaso ", " 8 onzas ") == "ELOTE EN VASO · 8 ONZAS",
            "PRES regla: formatea nombre principal y presentación");
        Check(ReglasPresentaciones.ValidarUnidad("oz") == "OZ", "PRES regla: unidad válida normalizada");
        Check(ReglasPresentaciones.FormatearRangoPrecio(20m, 35m) == "Q 20.00 – Q 35.00", "PRES regla: rango de precios");
        Check(ReglasPresentaciones.FormatearRangoPrecio(25m, 25m) == "Q 25.00", "PRES regla: precio único");

        var dupCaught = false;
        try { ReglasPresentaciones.ValidarPresentacionesUnicas(["8 onzas", " 8   ONZAS "]); }
        catch (InvalidOperationException) { dupCaught = true; }
        Check(dupCaught, "PRES regla: rechaza presentaciones duplicadas");

        Check(ReglasPresentaciones.IntentarExtraerPresentacion("ELOTE EN VASO 16ONZ", out var b1, out var p1, out var o1)
              && b1 == "ELOTE EN VASO" && p1 == "16 ONZAS" && o1 == 16m,
              "PRES regla: extrae sufijo pegado 16ONZ");
        Check(ReglasPresentaciones.IntentarExtraerPresentacion("ELOTE EN VASO 12 ONZ.", out var b2, out var p2, out var o2)
              && b2 == "ELOTE EN VASO" && p2 == "12 ONZAS" && o2 == 12m,
              "PRES regla: extrae sufijo con punto 12 ONZ.");
        Check(ReglasPresentaciones.IntentarExtraerPresentacion("FRAPPE OREO 20 OZ", out var b3, out var p3, out var o3)
              && b3 == "FRAPPE OREO" && p3 == "20 ONZAS" && o3 == 20m,
              "PRES regla: extrae FRAPPE OREO 20 OZ");
        Check(ReglasPresentaciones.IntentarExtraerPresentacion("CHAMOYADA 16 OZ", out var b4, out var p4, out _)
              && b4 == "CHAMOYADA" && p4 == "16 ONZAS",
              "PRES regla: extrae base de una palabra con unidad");
        Check(!ReglasPresentaciones.IntentarExtraerPresentacion("COMBO 1", out _, out _, out _),
              "PRES regla: no confunde COMBO 1 sin unidad con presentación");

        // Reglas de jerarquía multinivel y prevención de ciclos
        var parentsMap = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["g-cafes"] = null,
            ["g-caliente"] = "g-cafes",
            ["g-frio"] = "g-cafes",
            ["g-espresso"] = "g-caliente"
        };
        var selfCycleRejected = false;
        try { ReglasPresentaciones.ValidarSinCiclosGrupo("g-cafes", "g-cafes", parentsMap); }
        catch (InvalidOperationException) { selfCycleRejected = true; }
        Check(selfCycleRejected, "PRES jerarquía: rechaza autorreferencia directa");

        var indirectCycleRejected = false;
        try { ReglasPresentaciones.ValidarSinCiclosGrupo("g-cafes", "g-espresso", parentsMap); }
        catch (InvalidOperationException) { indirectCycleRejected = true; }
        Check(indirectCycleRejected, "PRES jerarquía: rechaza referencia circular multinivel");

        var desc = ReglasPresentaciones.ObtenerDescendientesGrupo("g-cafes", parentsMap);
        Check(desc.SetEquals(["g-caliente", "g-frio", "g-espresso"]),
            "PRES jerarquía: identifica todos los descendientes de un agrupador");

        var metaMap = new Dictionary<string, (string Nombre, string? PadreId)>(StringComparer.Ordinal)
        {
            ["g-cafes"] = ("CAFÉS", null),
            ["g-caliente"] = ("CAFÉ CALIENTE", "g-cafes"),
            ["g-espresso"] = ("ESPRESSO", "g-caliente")
        };
        var (lvl3, ruta3, anc3) = ReglasPresentaciones.CalcularJerarquiaGrupo("g-espresso", metaMap);
        Check(lvl3 == 3 && ruta3 == "CAFÉS › CAFÉ CALIENTE › ESPRESSO" && anc3.Count == 2,
            "PRES jerarquía: calcula nivel, ruta y ancestros en 3 niveles");

        ReglasPresentaciones.ValidarPresentacionesUnicasOpcionales(["", null, "8 ONZAS", ""]);
        Check(true, "PRES jerarquía: permite etiquetas opcionales vacías sin obligar concatenación");
        return Task.CompletedTask;
    }

    public static async Task RunPostgresAsync(string connection)
    {
        var cs = new NpgsqlConnectionStringBuilder(connection);
        if (cs.Database?.EndsWith("_presentaciones_test", StringComparison.Ordinal) != true || cs.Host is not ("localhost" or "127.0.0.1"))
            throw new InvalidOperationException("Solo una base local aislada terminada en _presentaciones_test.");

        var options = new DbContextOptionsBuilder<ControlOperativoDbContext>().UseNpgsql(connection).Options;
        ControlOperativoDbContext Context() => new(options);

        await using (var db = Context())
        {
            if (!await db.Database.EnsureCreatedAsync())
                throw new InvalidOperationException("La base de prueba debe ser nueva y vacía.");

            // Apply migration 058 twice to verify idempotency and SQL constraints/indexes.
            await db.Database.ExecuteSqlRawAsync("""
                ALTER TABLE productos DROP COLUMN IF EXISTS grupo_id;
                ALTER TABLE productos DROP COLUMN IF EXISTS presentacion_nombre;
                ALTER TABLE productos DROP COLUMN IF EXISTS presentacion_orden;
                DROP TABLE IF EXISTS producto_grupos;
                """);
            var sql = await File.ReadAllTextAsync("backend/db/migrations/058_productos_presentaciones.sql");
            await db.Database.ExecuteSqlRawAsync(sql);
            await db.Database.ExecuteSqlRawAsync(sql);
            // 058 recreates producto_grupos without the column that 071 added later; restore it as in production.
            await db.Database.ExecuteSqlRawAsync("""
                ALTER TABLE producto_grupos ADD COLUMN IF NOT EXISTS area_preparacion_id TEXT REFERENCES areas_preparacion(id);
                """);
            // Apply migration 090 twice to verify idempotency and hierarchy constraints/indexes.
            var sql090 = await File.ReadAllTextAsync("backend/db/migrations/090_agrupador_jerarquico_productos.sql");
            await db.Database.ExecuteSqlRawAsync(sql090);
            await db.Database.ExecuteSqlRawAsync(sql090);

            // Minimal POS tables required by PosRepository.RegistrarVentaAsync (comandas/comprobante_ventas/clientes_nit).
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TABLE IF NOT EXISTS clientes_nit (nit TEXT PRIMARY KEY, nombre TEXT NOT NULL, actualizado_at TIMESTAMPTZ NOT NULL DEFAULT now());
                CREATE TABLE IF NOT EXISTS comprobante_ventas (venta_id TEXT PRIMARY KEY, sucursal_id TEXT NOT NULL, metodo TEXT NOT NULL, tipo TEXT NOT NULL, regla TEXT NOT NULL, estado TEXT NOT NULL, impresion_automatica BOOLEAN NOT NULL DEFAULT false);
                CREATE TABLE IF NOT EXISTS comandas (id TEXT PRIMARY KEY DEFAULT gen_random_uuid()::text, venta_id TEXT NOT NULL, sucursal_id TEXT NOT NULL, estado TEXT NOT NULL DEFAULT 'Pendiente', created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
                    area_preparacion_id TEXT NOT NULL DEFAULT 'cocina-general',
                    salida_orden TEXT NULL CHECK (salida_orden IN ('Pantalla', 'Impresion', 'Ambos')));
                -- 071: una comanda por venta y área de preparación (PosRepository usa ON CONFLICT sobre este índice).
                CREATE UNIQUE INDEX IF NOT EXISTS comandas_venta_area_uq ON comandas (venta_id, area_preparacion_id) WHERE venta_id IS NOT NULL;
                CREATE TABLE IF NOT EXISTS comanda_items (id BIGSERIAL PRIMARY KEY, comanda_id TEXT NOT NULL, producto_id TEXT NOT NULL, nombre TEXT NOT NULL, cantidad NUMERIC(14,3) NOT NULL, receta_snapshot JSONB NOT NULL DEFAULT '[]'::jsonb, preparacion_snapshot TEXT NOT NULL DEFAULT '', tiempo_estimado_minutos INTEGER NULL);
                CREATE TABLE IF NOT EXISTS comanda_eventos (id BIGSERIAL PRIMARY KEY, comanda_id TEXT NOT NULL, actor_uid TEXT NULL, estado_anterior TEXT NULL, estado_nuevo TEXT NOT NULL, created_at TIMESTAMPTZ NOT NULL DEFAULT now());
                """);

            db.Sucursales.Add(Sucursal.Crear("s1", "Sucursal 1", "", "", null, true, 0, 0, "turnos", "{}"));
            db.Usuarios.Add(new UsuarioCuenta { Uid = "u-admin", Username = "Admin", Role = "admin", SucursalId = "s1" });
            db.CategoriasProducto.Add(new CategoriaProducto { Id = "cat-esq", Nombre = "ESQUITES EN VASO", Activa = true, Orden = 0 });
            db.TurnosCaja.Add(new TurnoCaja { Id = "t1", Nombre = "Día", Orden = 1, Activo = true });
            db.AperturasCaja.Add(new AperturaCaja
            {
                Id = "ap-1", SucursalId = "s1", TurnoId = "t1", UsuarioUid = "u-admin", Username = "Admin",
                Fecha = new DateOnly(2026, 11, 26), EfectivoInicial = 100m, Estado = "Abierto", InicioAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
            });
            db.Productos.Add(new Producto
            {
                Id = "ins-elote", Nombre = "GRANO DE ELOTE", Unidad = "OZ", Categoria = "",
                Activo = true, Vendible = false, Tipo = "Insumo", CostoUnitario = 0.50m, UpdatedAt = DateTime.UtcNow
            });
            db.ExistenciasInventario.Add(new InventarioExistencia
            {
                SucursalId = "s1", ProductoId = "ins-elote", Cantidad = 100m, UpdatedAt = DateTime.UtcNow
            });

            // Existing standalone products (simulating pre-migration data with stock and prior sales).
            var old8 = new Producto { Id = "old-8", Nombre = "ELOTE EN VASO 8 ONZ.", Unidad = "UNIDAD", Categoria = "ESQUITES EN VASO", Activo = true, Vendible = true, Tipo = "NoTransformado", PrecioVenta = 20m, Codigo = "OLD-8", UpdatedAt = DateTime.UtcNow };
            var old12 = new Producto { Id = "old-12", Nombre = "ELOTE EN VASO 12 ONZ.", Unidad = "UNIDAD", Categoria = "ESQUITES EN VASO", Activo = true, Vendible = true, Tipo = "NoTransformado", PrecioVenta = 25m, Codigo = "OLD-12", UpdatedAt = DateTime.UtcNow };
            db.Productos.AddRange(old8, old12);
            await db.SaveChangesAsync();

            db.ExistenciasInventario.AddRange(
                new InventarioExistencia { SucursalId = "s1", ProductoId = "old-8", Cantidad = 5m, UpdatedAt = DateTime.UtcNow },
                new InventarioExistencia { SucursalId = "s1", ProductoId = "old-12", Cantidad = 9m, UpdatedAt = DateTime.UtcNow }
            );
            var priorSale = new PosVenta
            {
                Id = "sale-prev", SucursalId = "s1", AperturaId = "ap-1", Estado = "Completada", Subtotal = 20m, Total = 20m,
                FormaPago = "Efectivo", Recibido = 20m, Cambio = 0m, OperacionId = Guid.NewGuid().ToString(), CreatedBy = "u-admin", CreatedAt = DateTime.UtcNow
            };
            db.PosVentas.Add(priorSale);
            await db.SaveChangesAsync();
            db.PosVentaItems.Add(new PosVentaItem
            {
                VentaId = "sale-prev", ProductoId = "old-8", ProductoNombre = "ELOTE EN VASO 8 ONZ.", Cantidad = 1m, PrecioUnitario = 20m, Subtotal = 20m
            });
            await db.SaveChangesAsync();
        }

        async Task<T> Call<T>(Func<PresentacionesRepository, Task<T>> fn)
        {
            await using var db = Context();
            return await fn(new PresentacionesRepository(db));
        }
        async Task Reject(Func<Task> fn, string label)
        {
            try { await fn(); }
            catch (InvalidOperationException) { Console.WriteLine("OK: " + label); return; }
            throw new Exception("No se rechazó: " + label);
        }

        // 1. Crear producto preparado con 3 presentaciones y recetas distintas por presentación
        var groupId = await Call(r => r.CrearConPresentacionesAsync(
            new CrearProductoConPresentacionesDatos(
                "Elote preparado",
                "ESQUITES EN VASO",
                "Transformado",
                true,
                8,
                true,
                [
                    new("8 onzas", 20m, "oz", "EP-8", "", 0m, 0m, null, true, true, 1, 1m, "venta", true, [new("ins-elote", 8m)]),
                    new("12 onzas", 25m, "oz", "EP-12", "", 0m, 0m, null, true, true, 2, 1m, "venta", true, [new("ins-elote", 12m)]),
                    new("16 onzas", 35m, "oz", "EP-16", "", 0m, 0m, null, true, true, 3, 1m, "venta", true, [new("ins-elote", 16m)])
                ]),
            "u-admin", "Admin", "admin", "s1", null, default));
        Check(!string.IsNullOrWhiteSpace(groupId), "PRES PG: crea producto principal con 3 presentaciones y recetas");

        // Rechazar agregar presentación repetida
        await Reject(() => Call(r => r.AgregarPresentacionAsync(
            groupId,
            new("12 ONZAS", 25m, "oz", "EP-DUP", "", 0m, 0m, null, true, true, 4),
            null, "u-admin", "Admin", "admin", "s1", null, default)),
            "PRES PG: rechaza presentación repetida en el mismo grupo");

        // 2. POS ContextoAsync devuelve grupo + presentaciones con disponibilidad calculada por cada receta
        PosContexto? posCtx;
        await using (var db = Context())
        {
            posCtx = await new PosRepository(db).ContextoAsync("u-admin", default);
        }
        Check(posCtx is not null, "PRES PG: contexto POS disponible");
        var posVariants = posCtx!.Productos.Where(p => p.GrupoId == groupId).OrderBy(p => p.PresentacionOrden).ToArray();
        Check(posVariants.Length == 3 && posVariants[0].GrupoNombre == "ELOTE PREPARADO" && posVariants[0].PresentacionNombre == "8 ONZAS",
            "PRES PG: POS recibe metadatos de grupo y presentación");
        // 100 oz / 8 oz = 12.5; 100 oz / 16 oz = 6.25
        Check(posVariants[0].ExistenciaVenta == 12.5m && posVariants[2].ExistenciaVenta == 6.25m,
            "PRES PG: disponibilidad POS calculada según receta de cada presentación");

        // 3. Registrar venta en POS de 12 oz y 16 oz: descuenta 12 + 16 = 28 oz y registra nombres completos en ticket/comanda/kardex
        PosVentaResultado saleResult;
        await using (var db = Context())
        {
            saleResult = await new PosRepository(db).RegistrarVentaAsync(
                new NuevaPosVenta(
                    Guid.NewGuid().ToString(),
                    "Efectivo",
                    100m,
                    "Cliente Prueba",
                    [
                        new PosVentaLineaSolicitud(posVariants[1].Id, 1m, 25m),
                        new PosVentaLineaSolicitud(posVariants[2].Id, 1m, 35m)
                    ]),
                "u-admin", "Admin", "admin", "s1", null, default);
        }
        Check(saleResult.Total == 60m && saleResult.Items.Count == 2, "PRES PG: venta POS cobra presentaciones seleccionadas");
        await using (var db = Context())
        {
            var stockElote = await db.ExistenciasInventario.SingleAsync(e => e.SucursalId == "s1" && e.ProductoId == "ins-elote");
            Check(stockElote.Cantidad == 72m, "PRES PG: inventario descontado según receta de cada presentación (100 - 12 - 16 = 72)");
            var kardexObs = await db.MovimientosInventario.Where(m => m.Referencia == saleResult.Id).Select(m => m.Observacion).ToListAsync();
            Check(kardexObs.Any(o => o.Contains("ELOTE PREPARADO · 12 ONZAS")) && kardexObs.Any(o => o.Contains("ELOTE PREPARADO · 16 ONZAS")),
                "PRES PG: kardex identifica cada presentación");
            var comandaNames = await db.Database.SqlQuery<string>($"SELECT nombre AS \"Value\" FROM comanda_items").ToListAsync();
            Check(comandaNames.Contains("ELOTE PREPARADO · 12 ONZAS") && comandaNames.Contains("ELOTE PREPARADO · 16 ONZAS"),
                "PRES PG: comandas de cocina identifican cada presentación");
        }

        // 4. Migrar / unificar productos existentes conservando IDs, stock e historial previo
        var suggestions = await Call(r => r.SugerirUnificacionesAsync("s1", default));
        Check(suggestions.Any(s => s.Productos.Count == 2), "PRES PG: detecta sugerencia de unificación en productos existentes");
        var unifiedId = await Call(r => r.UnificarExistentesAsync(
            new UnificarProductosDatos(
                "Elote en vaso",
                "ESQUITES EN VASO",
                "NoTransformado",
                false,
                null,
                null,
                [
                    new("old-8", "8 onzas", 1),
                    new("old-12", "12 onzas", 2)
                ]),
            "u-admin", "Admin", "admin", "s1", null, default));
        await using (var db = Context())
        {
            var p8 = await db.Productos.SingleAsync(p => p.Id == "old-8");
            var s8 = await db.ExistenciasInventario.SingleAsync(e => e.SucursalId == "s1" && e.ProductoId == "old-8");
            var prevItem = await db.PosVentaItems.SingleAsync(i => i.VentaId == "sale-prev" && i.ProductoId == "old-8");
            Check(p8.GrupoId == unifiedId && p8.PresentacionNombre == "8 ONZAS" && p8.Nombre == "ELOTE EN VASO 8 ONZ.",
                "PRES PG: unificación asigna grupo conservando ID y nombre original sin concatenar");
            Check(s8.Cantidad == 5m && p8.PrecioVenta == 20m && prevItem.ProductoNombre == "ELOTE EN VASO 8 ONZ.",
                "PRES PG: conserva stock, precio e historial de ventas previo");
        }

        // 5. Agregar presentación copiando receta base y desvincular sin perder datos
        var addedId = await Call(r => r.AgregarPresentacionAsync(
            groupId,
            new("20 onzas", 45m, "oz", "EP-20", "", 0m, 0m, null, true, true, 4),
            posVariants[2].Id, "u-admin", "Admin", "admin", "s1", null, default));
        await using (var db = Context())
        {
            var copied = await db.Recetas.SingleOrDefaultAsync(r => r.ProductoId == addedId);
            Check(copied is not null && !copied.Activa, "PRES PG: copiar receta base crea borrador listo para ajustar");
        }
        Check(await Call(r => r.DesvincularPresentacionAsync(groupId, addedId, "u-admin", "Admin", "admin", "s1", null, default)),
            "PRES PG: desvincula presentación sin borrar producto");
        await using (var db = Context())
        {
            var unlinked = await db.Productos.SingleAsync(p => p.Id == addedId);
            Check(unlinked.GrupoId == null && unlinked.PresentacionNombre == "" && unlinked.PrecioVenta == 45m,
                "PRES PG: producto desvinculado conserva sus datos");
        }

        // 6. Agrupador de agrupaciones multinivel: CAFÉS -> (CAFÉ CALIENTE, CAFÉ FRÍO) -> productos independientes
        await using (var db = Context())
        {
            db.CategoriasProducto.Add(new CategoriaProducto { Id = "cat-beb", Nombre = "BEBIDAS", Activa = true, Orden = 1 });
            db.Productos.AddRange(
                new Producto { Id = "cafe-leche", Nombre = "CAFÉ CON LECHE", Unidad = "UNIDAD", Categoria = "BEBIDAS", Activo = true, Vendible = true, Tipo = "NoTransformado", PrecioVenta = 15m, CostoUnitario = 4m, UpdatedAt = DateTime.UtcNow },
                new Producto { Id = "cafe-cap", Nombre = "CAPUCCINO", Unidad = "UNIDAD", Categoria = "BEBIDAS", Activo = true, Vendible = true, Tipo = "NoTransformado", PrecioVenta = 12m, CostoUnitario = 3.5m, UpdatedAt = DateTime.UtcNow },
                new Producto { Id = "cafe-frio-clasico", Nombre = "CAFÉ FRÍO CLÁSICO", Unidad = "UNIDAD", Categoria = "BEBIDAS", Activo = true, Vendible = true, Tipo = "NoTransformado", PrecioVenta = 18m, CostoUnitario = 5m, UpdatedAt = DateTime.UtcNow },
                new Producto { Id = "cafe-frio-mocca", Nombre = "CAFÉ FRÍO MOCCA", Unidad = "UNIDAD", Categoria = "BEBIDAS", Activo = true, Vendible = true, Tipo = "NoTransformado", PrecioVenta = 20m, CostoUnitario = 5.5m, UpdatedAt = DateTime.UtcNow }
            );
            db.ExistenciasInventario.AddRange(
                new InventarioExistencia { SucursalId = "s1", ProductoId = "cafe-leche", Cantidad = 10m, UpdatedAt = DateTime.UtcNow },
                new InventarioExistencia { SucursalId = "s1", ProductoId = "cafe-cap", Cantidad = 10m, UpdatedAt = DateTime.UtcNow },
                new InventarioExistencia { SucursalId = "s1", ProductoId = "cafe-frio-clasico", Cantidad = 10m, UpdatedAt = DateTime.UtcNow },
                new InventarioExistencia { SucursalId = "s1", ProductoId = "cafe-frio-mocca", Cantidad = 10m, UpdatedAt = DateTime.UtcNow }
            );
            await db.SaveChangesAsync();
        }

        var grpCaliente = await Call(r => r.UnificarExistentesAsync(
            new UnificarProductosDatos("Café caliente", "BEBIDAS", "NoTransformado", false, null, null,
                [new("cafe-leche", "", 1), new("cafe-cap", "", 2)]),
            "u-admin", "Admin", "admin", "s1", null, default));
        var grpFrio = await Call(r => r.UnificarExistentesAsync(
            new UnificarProductosDatos("Café frío", "BEBIDAS", "NoTransformado", false, null, null,
                [new("cafe-frio-clasico", "", 1), new("cafe-frio-mocca", "", 2)]),
            "u-admin", "Admin", "admin", "s1", null, default));
        var grpCafes = await Call(r => r.UnificarExistentesAsync(
            new UnificarProductosDatos("Cafés", "BEBIDAS", "NoTransformado", false, null, null,
                [],
                [new(grpCaliente, 1), new(grpFrio, 2)]),
            "u-admin", "Admin", "admin", "s1", null, default));

        var allGroups = await Call(r => r.ListarGruposAsync("s1", "", default));
        var cafesSummary = allGroups.Single(g => g.Id == grpCafes);
        var calienteSummary = allGroups.Single(g => g.Id == grpCaliente);
        Check(cafesSummary.Nivel == 1 && (cafesSummary.Subgrupos?.Count ?? 0) == 2 && cafesSummary.TotalProductosRecursivo == 4,
            "PRES PG jerarquía: Nivel 1 CAFÉS agrega 2 subagrupaciones y 4 productos totales");
        Check(calienteSummary.Nivel == 2 && calienteSummary.GrupoPadreId == grpCafes && calienteSummary.RutaJerarquia == "CAFÉS › CAFÉ CALIENTE",
            "PRES PG jerarquía: Nivel 2 conserva padre y ruta jerárquica");

        // Verificar que los nombres originales, precios y costos no se modificaron ni concatenaron
        await using (var db = Context())
        {
            var cl = await db.Productos.SingleAsync(p => p.Id == "cafe-leche");
            Check(cl.Nombre == "CAFÉ CON LECHE" && cl.PrecioVenta == 15m && cl.CostoUnitario == 4m,
                "PRES PG jerarquía: conserva nombre original, precio y costo independientes");
        }

        // Actualizar nombre del agrupador NO debe alterar el nombre original de los productos
        Check(await Call(r => r.ActualizarGrupoAsync(
            grpCaliente,
            new ActualizarGrupoDatos("Café caliente artesanal", "BEBIDAS", "NoTransformado", false, null, true, null, grpCafes, 1, ActualizarPadre: true),
            "u-admin", "Admin", "admin", "s1", null, default)),
            "PRES PG jerarquía: actualiza nombre del agrupador sin afectar productos");
        await using (var db = Context())
        {
            var cl = await db.Productos.SingleAsync(p => p.Id == "cafe-leche");
            Check(cl.Nombre == "CAFÉ CON LECHE", "PRES PG jerarquía: renombrar agrupador mantiene intacto el nombre original del producto");
        }

        // Prevención de ciclos en backend
        await Reject(() => Call(r => r.MoverGrupoAsync(grpCafes, grpCafes, null, "u-admin", "Admin", "admin", "s1", null, default)),
            "PRES PG jerarquía: rechaza mover agrupador dentro de sí mismo");
        await Reject(() => Call(r => r.MoverGrupoAsync(grpCafes, grpCaliente, null, "u-admin", "Admin", "admin", "s1", null, default)),
            "PRES PG jerarquía: rechaza mover agrupador padre dentro de su propio hijo");
        await Reject(() => Call(r => r.AsociarSubgruposAsync(grpCaliente, [grpCafes], "u-admin", "Admin", "admin", "s1", null, default)),
            "PRES PG jerarquía: rechaza asociar ancestro como subagrupación");

        // Contexto POS entrega jerarquía completa y venta se registra sobre el producto final
        await using (var db = Context())
        {
            var ctxHier = await new PosRepository(db).ContextoAsync("u-admin", default);
            Check(ctxHier is not null
                  && ctxHier.Grupos.Any(g => g.Id == grpCafes && g.GrupoPadreId == null)
                  && ctxHier.Grupos.Any(g => g.Id == grpCaliente && g.GrupoPadreId == grpCafes)
                  && ctxHier.Grupos.Any(g => g.Id == grpFrio && g.GrupoPadreId == grpCafes),
                "PRES PG jerarquía: POS recibe árbol completo de agrupadores Nivel 1 -> Nivel 2");

            var coffeeSale = await new PosRepository(db).RegistrarVentaAsync(
                new NuevaPosVenta(Guid.NewGuid().ToString(), "Efectivo", 20m, "Cliente Café",
                    [new PosVentaLineaSolicitud("cafe-leche", 1m, 15m)]),
                "u-admin", "Admin", "admin", "s1", null, default);
            var soldItem = await db.PosVentaItems.SingleAsync(i => i.VentaId == coffeeSale.Id);
            Check(soldItem.ProductoId == "cafe-leche" && soldItem.ProductoNombre == "CAFÉ CON LECHE",
                "PRES PG jerarquía: venta se registra sobre el producto final, no sobre el agrupador");
        }

        // Mover producto entre agrupadores, sacar subgrupo y desagrupar agrupador padre sin pérdida de datos
        Check(await Call(r => r.MoverProductoAGrupoAsync("cafe-cap", grpFrio, "", "u-admin", "Admin", "admin", "s1", null, default)),
            "PRES PG jerarquía: mueve producto entre agrupadores");
        await using (var db = Context())
        {
            var cap = await db.Productos.SingleAsync(p => p.Id == "cafe-cap");
            Check(cap.GrupoId == grpFrio && cap.Nombre == "CAPUCCINO" && cap.PrecioVenta == 12m,
                "PRES PG jerarquía: producto movido conserva nombre, precio e ID");
        }
        Check(await Call(r => r.DesagruparGrupoCompletoAsync(grpCafes, "u-admin", "Admin", "admin", "s1", null, default)),
            "PRES PG jerarquía: desagrupa agrupador principal promoviendo subgrupos sin pérdida de datos");
        await using (var db = Context())
        {
            Check(!await db.ProductoGrupos.AnyAsync(g => g.Id == grpCafes), "PRES PG jerarquía: agrupador disuelto eliminado");
            var cal = await db.ProductoGrupos.SingleAsync(g => g.Id == grpCaliente);
            var fri = await db.ProductoGrupos.SingleAsync(g => g.Id == grpFrio);
            Check(cal.GrupoPadreId == null && fri.GrupoPadreId == null,
                "PRES PG jerarquía: subagrupaciones quedan promovidas al nivel raíz intactas");
            Check(await db.Productos.CountAsync(p => p.Id == "cafe-leche" || p.Id == "cafe-cap" || p.Id == "cafe-frio-clasico" || p.Id == "cafe-frio-mocca") == 4,
                "PRES PG jerarquía: todos los productos se conservan íntegros tras desagrupar");
        }
    }
}
