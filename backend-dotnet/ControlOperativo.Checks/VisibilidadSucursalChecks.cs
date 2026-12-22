using System.Security.Claims;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Infrastructure.Persistence;
using ControlOperativo.Web.Controllers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

internal static class VisibilidadSucursalChecks
{
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception($"Fallo check visibilidad por sucursal: {name}");
        Console.WriteLine("OK: " + name);
    }

    public static async Task RunUnitAsync()
    {
        // 1. Normalización y resolución de filtros por defecto según sucursal
        Check(VisibilidadSucursalReglas.ResolverFiltro(null, "los-esquite") == VisibilidadSucursalReglas.Habilitados,
            "Visibilidad: sucursal concreta usa 'habilitados' por defecto");
        Check(VisibilidadSucursalReglas.ResolverFiltro("", "que-taco-1") == VisibilidadSucursalReglas.Habilitados,
            "Visibilidad: sucursal concreta con vacío usa 'habilitados'");
        Check(VisibilidadSucursalReglas.ResolverFiltro(null, "all") == VisibilidadSucursalReglas.Todos,
            "Visibilidad: alcance global usa 'todos' por defecto");
        Check(VisibilidadSucursalReglas.ResolverFiltro("ocultos", "los-esquite") == VisibilidadSucursalReglas.Ocultos,
            "Visibilidad: respeta filtro explícito 'ocultos'");
        Check(VisibilidadSucursalReglas.ResolverFiltro("todos", "los-esquite") == VisibilidadSucursalReglas.Todos,
            "Visibilidad: respeta filtro explícito 'todos'");
        Check(VisibilidadSucursalReglas.ResolverFiltro("habilitados", "all") == VisibilidadSucursalReglas.Habilitados,
            "Visibilidad: respeta filtro explícito 'habilitados' en alcance global");

        // 2. Escenario multi-sucursal completo: Los Esquite vs Que Taco 1
        var recetas = new VisibilidadSucursalReglas.RecetaVisibilidadEntrada[]
        {
            new("rec-esquite", "p-esquite", false, true, ["ins-elote", "ins-sal", "sub-salsa-esquite-prod"]),
            new("rec-hamb", "p-hamb", false, true, ["ins-pan", "ins-sal", "ins-carne-stock", "sub-carne-hamb-prod"]),
            new("rec-taco", "p-taco", false, true, ["ins-tortilla"]),
            new("rec-libre", null, false, false, ["ins-sal"]),
            new("sub-salsa-esquite", "sub-salsa-esquite-prod", true, true, ["ins-chile-esquite"]),
            new("sub-carne-hamb", "sub-carne-hamb-prod", true, true, ["ins-carne-molida"]),
            new("sub-nueva", "sub-nueva-prod", true, true, ["ins-ajo"])
        };

        var productosLosEsquite = new VisibilidadSucursalReglas.ProductoVisibilidadEntrada[]
        {
            new("p-esquite", "Transformado", true, true, "ESQUITES", true, true, true, "ESQUITES", 0m),
            new("p-hamb", "Transformado", true, true, "HAMBURGUESAS", true, false, true, "HAMBURGUESAS", 0m),
            new("p-taco", "Transformado", true, true, "TACOS", true, true, true, "TACOS", 0m),
            new("p-refresco", "NoTransformado", false, true, "BEBIDAS", true, true, true, "BEBIDAS", 10m),
            new("p-jugo", "NoTransformado", true, true, "BEBIDAS", true, true, false, "BEBIDAS", 5m),
            new("ins-elote", "Insumo", true, false, "INSUMOS", true, false, true, "", 0m),
            new("ins-sal", "Insumo", true, false, "INSUMOS", true, false, true, "", 0m),
            new("ins-pan", "Insumo", true, false, "INSUMOS", true, false, true, "", 0m),
            new("ins-carne-stock", "Insumo", true, false, "INSUMOS", true, false, true, "", 5m),
            new("ins-tortilla", "Insumo", true, false, "INSUMOS", true, false, true, "", 0m),
            new("ins-chile-esquite", "Insumo", true, false, "INSUMOS", true, false, true, "", 0m),
            new("ins-carne-molida", "Insumo", true, false, "INSUMOS", true, false, true, "", 0m),
            new("ins-ajo", "Insumo", true, false, "INSUMOS", true, false, true, "", 0m),
            new("ins-servilletas", "Insumo", true, false, "INSUMOS", true, false, true, "", 0m),
            new("ins-inactivo", "Insumo", false, false, "INSUMOS", true, false, true, "", 3m),
            new("sub-salsa-esquite-prod", "Insumo", true, false, "", false, false, true, "", 0m),
            new("sub-carne-hamb-prod", "Insumo", true, false, "", false, false, true, "", 0m),
            new("sub-nueva-prod", "Insumo", true, false, "", false, false, true, "", 0m)
        };
        var ocultasLosEsquite = new HashSet<string>(["TACOS", "INSUMOS"], StringComparer.OrdinalIgnoreCase);

        var resEsquite = VisibilidadSucursalReglas.CalcularDisponibilidadSucursal(productosLosEsquite, recetas, ocultasLosEsquite);

        Check(resEsquite.ProductosVentaHabilitados.SetEquals(["p-esquite"]),
            "Visibilidad Los Esquite: solo ESQUITE habilitado para venta (oculta menú=false, categoría oculta, inactivo y no disponible)");
        Check(resEsquite.ProductosCategoriaOculta.Contains("p-taco") && !resEsquite.ProductosCategoriaOculta.Contains("p-esquite"),
            "Visibilidad Los Esquite: detecta producto oculto por categoría POS");
        Check(resEsquite.RecetasHabilitadas.Contains("rec-esquite") && resEsquite.RecetasHabilitadas.Contains("rec-libre"),
            "Visibilidad Los Esquite: mantiene receta de producto habilitado y receta sin asignar");
        Check(!resEsquite.RecetasHabilitadas.Contains("rec-hamb") && !resEsquite.RecetasHabilitadas.Contains("rec-taco"),
            "Visibilidad Los Esquite: oculta recetas de productos ocultos (hamburguesa y taco)");
        Check(resEsquite.SubrecetasHabilitadas.Contains("sub-salsa-esquite") && resEsquite.SubrecetasHabilitadas.Contains("sub-nueva"),
            "Visibilidad Los Esquite: conserva subreceta necesaria para esquite y subreceta nueva sin uso");
        Check(!resEsquite.SubrecetasHabilitadas.Contains("sub-carne-hamb"),
            "Visibilidad Los Esquite: oculta subreceta usada exclusivamente por hamburguesa oculta");
        Check(resEsquite.ProductosHabilitados.Contains("ins-elote")
              && resEsquite.ProductosHabilitados.Contains("ins-sal")
              && resEsquite.ProductosHabilitados.Contains("ins-chile-esquite")
              && resEsquite.ProductosHabilitados.Contains("ins-ajo")
              && resEsquite.ProductosHabilitados.Contains("ins-servilletas")
              && resEsquite.ProductosHabilitados.Contains("ins-carne-stock"),
            "Visibilidad Los Esquite: conserva insumos directos, transitivos por subreceta, operativos (aunque categoría INSUMOS esté oculta en POS) y con existencia");
        Check(!resEsquite.ProductosHabilitados.Contains("ins-pan")
              && !resEsquite.ProductosHabilitados.Contains("ins-carne-molida")
              && !resEsquite.ProductosHabilitados.Contains("ins-tortilla")
              && !resEsquite.ProductosHabilitados.Contains("ins-inactivo"),
            "Visibilidad Los Esquite: excluye insumos exclusivos de productos ocultos sin stock e insumos inactivos");

        // Misma configuración en Que Taco 1: hamburguesas y tacos habilitados, esquites ocultos
        var productosQueTaco1 = productosLosEsquite.Select(p => p.Id switch
        {
            "p-esquite" => p with { VendibleMenu = false },
            "p-hamb" => p with { VendibleMenu = true },
            _ => p
        }).ToArray();
        var ocultasQueTaco1 = new HashSet<string>(["ESQUITES", "INSUMOS"], StringComparer.OrdinalIgnoreCase);

        var resQueTaco1 = VisibilidadSucursalReglas.CalcularDisponibilidadSucursal(productosQueTaco1, recetas, ocultasQueTaco1);
        Check(resQueTaco1.ProductosVentaHabilitados.SetEquals(["p-hamb", "p-taco"]),
            "Visibilidad Que Taco 1: hamburguesas y tacos habilitados, esquites ocultos");
        Check(resQueTaco1.RecetasHabilitadas.Contains("rec-hamb")
              && resQueTaco1.RecetasHabilitadas.Contains("rec-taco")
              && resQueTaco1.SubrecetasHabilitadas.Contains("sub-carne-hamb")
              && !resQueTaco1.RecetasHabilitadas.Contains("rec-esquite")
              && !resQueTaco1.SubrecetasHabilitadas.Contains("sub-salsa-esquite"),
            "Visibilidad Que Taco 1: sincroniza recetas y subrecetas de forma independiente por sucursal");
        Check(resQueTaco1.ProductosHabilitados.Contains("ins-pan")
              && resQueTaco1.ProductosHabilitados.Contains("ins-carne-molida")
              && resQueTaco1.ProductosHabilitados.Contains("ins-tortilla")
              && !resQueTaco1.ProductosHabilitados.Contains("ins-elote")
              && !resQueTaco1.ProductosHabilitados.Contains("ins-chile-esquite"),
            "Visibilidad Que Taco 1: insumos siguen automáticamente los productos habilitados en la sucursal");

        // 3. Seguridad de alcance en RecetasController: admin no puede consultar otra sucursal ni global
        var prodFake = new ProductosListaFake();
        var recFake = new RecetasListaFake(prodFake);
        var claims = new[] { new Claim(ClaimTypes.NameIdentifier, "u-admin"), new Claim(ClaimTypes.Name, "admin1"), new Claim(ClaimTypes.Role, "admin"), new Claim("sucursal_id", "s1") };
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "checks")) };
        var recCtrl = new RecetasController(new GestionarRecetas(recFake), new GestionarProductos(prodFake), null!, null!)
        {
            ControllerContext = new() { HttpContext = http }
        };
        Check(await recCtrl.Index("s2", null, null, null, false) is ForbidResult,
            "RecetasController: admin bloqueado al consultar otra sucursal");
        Check(await recCtrl.Index("all", null, null, null, false) is ForbidResult,
            "RecetasController: admin bloqueado al consultar alcance global");
    }

    public static async Task RunPostgresAsync(string connection)
    {
        var cs = new NpgsqlConnectionStringBuilder(connection);
        if (cs.Database?.EndsWith("_visibilidad_test", StringComparison.Ordinal) != true || cs.Host is not ("localhost" or "127.0.0.1"))
            throw new InvalidOperationException("Solo una base local aislada terminada en _visibilidad_test.");

        var options = new DbContextOptionsBuilder<ControlOperativoDbContext>().UseNpgsql(connection).Options;
        ControlOperativoDbContext Context() => new(options);

        await using (var db = Context())
        {
            if (!await db.Database.EnsureCreatedAsync())
                throw new InvalidOperationException("La base de prueba debe ser nueva y vacía.");

            db.Sucursales.AddRange(
                Sucursal.Crear("los-esquite", "Los Esquite", "", "", null, true, 0, 0, "turnos", "{}"),
                Sucursal.Crear("que-taco-1", "Que Taco 1", "", "", null, true, 0, 0, "turnos", "{}"),
                Sucursal.Crear("que-taco-2", "Que Taco 2", "", "", null, true, 0, 0, "turnos", "{}")
            );
            db.Usuarios.AddRange(
                new UsuarioCuenta { Uid = "u-esquite", Username = "AdminEsquite", Role = "admin", SucursalId = "los-esquite" },
                new UsuarioCuenta { Uid = "u-qt1", Username = "AdminQT1", Role = "admin", SucursalId = "que-taco-1" },
                new UsuarioCuenta { Uid = "u-qt2", Username = "AdminQT2", Role = "admin", SucursalId = "que-taco-2" }
            );
            db.CategoriasProducto.AddRange(
                new CategoriaProducto { Id = "cat-esq", Nombre = "ESQUITES", Activa = true, Orden = 1 },
                new CategoriaProducto { Id = "cat-ham", Nombre = "HAMBURGUESAS", Activa = true, Orden = 2 },
                new CategoriaProducto { Id = "cat-ins", Nombre = "INSUMOS", Activa = true, Orden = 3 }
            );
            db.Productos.AddRange(
                new Producto { Id = "p-esquite", Nombre = "ESQUITE CLÁSICO", Unidad = "UNIDAD", Categoria = "ESQUITES", Activo = true, Vendible = true, Tipo = "Transformado", PrecioVenta = 25m, UpdatedAt = DateTime.UtcNow },
                new Producto { Id = "p-hamb", Nombre = "HAMBURGUESA ESPECIAL", Unidad = "UNIDAD", Categoria = "HAMBURGUESAS", Activo = true, Vendible = true, Tipo = "Transformado", PrecioVenta = 45m, UpdatedAt = DateTime.UtcNow },
                new Producto { Id = "p-inactivo", Nombre = "PRODUCTO DESCONTINUADO", Unidad = "UNIDAD", Categoria = "ESQUITES", Activo = false, Vendible = true, Tipo = "NoTransformado", PrecioVenta = 15m, UpdatedAt = DateTime.UtcNow },
                new Producto { Id = "ins-elote", Nombre = "ELOTE DESGRANADO", Unidad = "LIBRA", Categoria = "INSUMOS", Activo = true, Vendible = false, Tipo = "Insumo", CostoUnitario = 8m, UpdatedAt = DateTime.UtcNow },
                new Producto { Id = "ins-pan", Nombre = "PAN HAMBURGUESA", Unidad = "UNIDAD", Categoria = "INSUMOS", Activo = true, Vendible = false, Tipo = "Insumo", CostoUnitario = 3m, UpdatedAt = DateTime.UtcNow },
                new Producto { Id = "ins-sal", Nombre = "SAL COMÚN", Unidad = "LIBRA", Categoria = "INSUMOS", Activo = true, Vendible = false, Tipo = "Insumo", CostoUnitario = 2m, UpdatedAt = DateTime.UtcNow },
                new Producto { Id = "sub-carne-prod", Nombre = "CARNE PREPARADA", Unidad = "PORCIÓN", Categoria = "", Activo = true, Vendible = false, Tipo = "Insumo", CostoUnitario = 12m, UpdatedAt = DateTime.UtcNow }
            );
            await db.SaveChangesAsync();

            // Recetas y subreceta
            db.Recetas.AddRange(
                new Receta { Id = "rec-esq", ProductoId = "p-esquite", Codigo = "REC-001", Nombre = "ESQUITE CLÁSICO", Rendimiento = 1m, ModoConsumo = "venta", Activa = true, EsSubreceta = false, UpdatedAt = DateTime.UtcNow },
                new Receta { Id = "rec-ham", ProductoId = "p-hamb", Codigo = "REC-002", Nombre = "HAMBURGUESA ESPECIAL", Rendimiento = 1m, ModoConsumo = "venta", Activa = true, EsSubreceta = false, UpdatedAt = DateTime.UtcNow },
                new Receta { Id = "sub-carne", ProductoId = "sub-carne-prod", Codigo = "SUB-001", Nombre = "CARNE PREPARADA", Rendimiento = 10m, ModoConsumo = "produccion", Activa = true, EsSubreceta = true, UpdatedAt = DateTime.UtcNow }
            );
            await db.SaveChangesAsync();

            db.RecetaIngredientes.AddRange(
                new RecetaIngrediente { RecetaId = "rec-esq", ProductoId = "ins-elote", Cantidad = 0.5m },
                new RecetaIngrediente { RecetaId = "rec-esq", ProductoId = "ins-sal", Cantidad = 0.05m },
                new RecetaIngrediente { RecetaId = "rec-ham", ProductoId = "ins-pan", Cantidad = 1m },
                new RecetaIngrediente { RecetaId = "rec-ham", ProductoId = "sub-carne-prod", Cantidad = 1m },
                new RecetaIngrediente { RecetaId = "sub-carne", ProductoId = "ins-sal", Cantidad = 0.1m }
            );

            // Configuración por sucursal:
            // - Los Esquite: ESQUITE habilitado, HAMBURGUESA oculta (vendible=false), categoría INSUMOS oculta en POS
            // - Que Taco 1: HAMBURGUESA habilitada, categoría ESQUITES oculta en POS
            // - Que Taco 2: HAMBURGUESA oculta (disponible=false), ESQUITE habilitado
            db.ProductosMenuSucursal.AddRange(
                new ProductoMenuSucursal { SucursalId = "los-esquite", ProductoId = "p-esquite", Categoria = "ESQUITES", Vendible = true, Disponible = true, ActualizadoAt = DateTime.UtcNow },
                new ProductoMenuSucursal { SucursalId = "los-esquite", ProductoId = "p-hamb", Categoria = "HAMBURGUESAS", Vendible = false, Disponible = true, ActualizadoAt = DateTime.UtcNow },
                new ProductoMenuSucursal { SucursalId = "que-taco-1", ProductoId = "p-esquite", Categoria = "ESQUITES", Vendible = true, Disponible = true, ActualizadoAt = DateTime.UtcNow },
                new ProductoMenuSucursal { SucursalId = "que-taco-1", ProductoId = "p-hamb", Categoria = "HAMBURGUESAS", Vendible = true, Disponible = true, PrecioVenta = 50m, ActualizadoAt = DateTime.UtcNow },
                new ProductoMenuSucursal { SucursalId = "que-taco-2", ProductoId = "p-esquite", Categoria = "ESQUITES", Vendible = true, Disponible = true, ActualizadoAt = DateTime.UtcNow },
                new ProductoMenuSucursal { SucursalId = "que-taco-2", ProductoId = "p-hamb", Categoria = "HAMBURGUESAS", Vendible = true, Disponible = false, ActualizadoAt = DateTime.UtcNow }
            );
            db.CategoriasOcultasPos.AddRange(
                new CategoriaOcultaPos { SucursalId = "los-esquite", CategoriaId = "cat-ins" },
                new CategoriaOcultaPos { SucursalId = "que-taco-1", CategoriaId = "cat-esq" }
            );
            db.ExistenciasInventario.Add(new InventarioExistencia { SucursalId = "que-taco-2", ProductoId = "p-hamb", Cantidad = 7m, UpdatedAt = DateTime.UtcNow });
            db.MovimientosInventario.Add(new InventarioMovimiento
            {
                Id = "mov-hamb-qt2",
                SucursalId = "que-taco-2",
                ProductoId = "p-hamb",
                Tipo = "Ajuste",
                Cantidad = 7m,
                CostoUnitario = 15m,
                Referencia = "INIT",
                Observacion = "Stock inicial",
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        await using (var db = Context())
        {
            var prodRepo = new ProductosRepository(db);
            var posRepo = new PosRepository(db);

            // 1. Productos (/productos) en Los Esquite
            var catEsquiteHab = await prodRepo.ConsultarCatalogoAsync(new("los-esquite", TamanoPagina: 50, Visibilidad: "habilitados"), default);
            var idsEsquiteHab = catEsquiteHab.Filas.Select(f => f.Producto.Id).ToHashSet();
            Check(idsEsquiteHab.Contains("p-esquite") && idsEsquiteHab.Contains("ins-elote") && idsEsquiteHab.Contains("ins-sal"),
                "PG Productos Los Esquite (habilitados): incluye esquite y sus insumos aunque INSUMOS esté oculta en POS");
            Check(!idsEsquiteHab.Contains("p-hamb") && !idsEsquiteHab.Contains("p-inactivo") && !idsEsquiteHab.Contains("ins-pan"),
                "PG Productos Los Esquite (habilitados): excluye hamburguesa oculta, producto inactivo y pan exclusivo de hamburguesa");

            var catEsquiteOcu = await prodRepo.ConsultarCatalogoAsync(new("los-esquite", TamanoPagina: 50, Visibilidad: "ocultos"), default);
            var idsEsquiteOcu = catEsquiteOcu.Filas.Select(f => f.Producto.Id).ToHashSet();
            Check(idsEsquiteOcu.Contains("p-hamb") && idsEsquiteOcu.Contains("p-inactivo"),
                "PG Productos Los Esquite (ocultos): permite consultar y administrar productos ocultos e inactivos");

            var catEsquiteTodos = await prodRepo.ConsultarCatalogoAsync(new("los-esquite", TamanoPagina: 50, Visibilidad: "todos"), default);
            Check(catEsquiteTodos.TotalRegistros == 7,
                "PG Productos Los Esquite (todos): conserva intacto el catálogo general completo");

            // 2. Que Taco 1 (categoría ESQUITES oculta en POS) vs Que Taco 2 (HAMBURGUESA no disponible)
            var catQt1Hab = await prodRepo.ConsultarCatalogoAsync(new("que-taco-1", TamanoPagina: 50, Visibilidad: "habilitados"), default);
            var idsQt1Hab = catQt1Hab.Filas.Select(f => f.Producto.Id).ToHashSet();
            Check(idsQt1Hab.Contains("p-hamb") && idsQt1Hab.Contains("ins-pan") && idsQt1Hab.Contains("sub-carne-prod") && !idsQt1Hab.Contains("p-esquite"),
                "PG Productos Que Taco 1: respeta ocultamiento de categoría ESQUITES y muestra hamburguesa con insumos y subreceta");
            var hambQt1 = catQt1Hab.Filas.Single(f => f.Producto.Id == "p-hamb").Producto;
            Check(hambQt1.PrecioVenta == 50m && hambQt1.PrecioDeSucursal,
                "PG Productos Que Taco 1: refleja precio de sucursal");

            var catQt2Hab = await prodRepo.ConsultarCatalogoAsync(new("que-taco-2", TamanoPagina: 50, Visibilidad: "habilitados"), default);
            var idsQt2Hab = catQt2Hab.Filas.Select(f => f.Producto.Id).ToHashSet();
            Check(idsQt2Hab.Contains("p-esquite") && !idsQt2Hab.Contains("p-hamb"),
                "PG Productos Que Taco 2: respeta configuración independiente (hamburguesa no disponible oculta)");

            // 3. Recetas sincronizadas por sucursal
            var visEsquite = await prodRepo.ObtenerVisibilidadSucursalAsync("los-esquite", default);
            var visQt1 = await prodRepo.ObtenerVisibilidadSucursalAsync("que-taco-1", default);
            var visQt2 = await prodRepo.ObtenerVisibilidadSucursalAsync("que-taco-2", default);
            Check(visEsquite!.RecetasHabilitadas.Contains("rec-esq") && !visEsquite.RecetasHabilitadas.Contains("rec-ham") && !visEsquite.SubrecetasHabilitadas.Contains("sub-carne"),
                "PG Recetas Los Esquite: solo receta de esquite habilitada");
            Check(visQt1!.RecetasHabilitadas.Contains("rec-ham") && visQt1.SubrecetasHabilitadas.Contains("sub-carne") && !visQt1.RecetasHabilitadas.Contains("rec-esq"),
                "PG Recetas Que Taco 1: receta de hamburguesa y su subreceta habilitadas; esquite oculta");
            Check(visQt2!.RecetasHabilitadas.Contains("rec-esq") && !visQt2.RecetasHabilitadas.Contains("rec-ham"),
                "PG Recetas Que Taco 2: receta de esquite habilitada; hamburguesa oculta");

            // 4. Menú del POS sincronizado con POS real (incluyendo categorias_ocultas_pos y disponible=false)
            var menuQt1 = await prodRepo.ListarMenuSucursalAsync("que-taco-1", "", default);
            var posQt1 = await posRepo.CatalogoCerradoAsync("u-qt1", default);
            var menuQt1Visibles = menuQt1.Where(p => p.Tipo != "Insumo" && p.VisibleEnSucursal).Select(p => p.Id).OrderBy(x => x).ToArray();
            var posQt1Visibles = posQt1!.Productos.Select(p => p.Id).OrderBy(x => x).ToArray();
            Check(menuQt1Visibles.SequenceEqual(posQt1Visibles) && menuQt1Visibles.SequenceEqual(["p-hamb"]),
                "PG Menú POS Que Taco 1: coincide 100% con productos visibles en caja");
            Check(menuQt1.Single(p => p.Id == "p-esquite").CategoriaOcultaPos,
                "PG Menú POS Que Taco 1: marca esquite con CategoriaOcultaPos");

            var menuQt2 = await prodRepo.ListarMenuSucursalAsync("que-taco-2", "", default);
            var posQt2 = await posRepo.CatalogoCerradoAsync("u-qt2", default);
            Check(menuQt2.Where(p => p.Tipo != "Insumo" && p.VisibleEnSucursal).Select(p => p.Id).SequenceEqual(posQt2!.Productos.Select(p => p.Id)),
                "PG Menú POS Que Taco 2: coincide 100% con POS (excluye disponible=false)");

            // 5. Integridad: ocultar no elimina catálogo, recetas, existencias ni kardex
            Check(await db.Productos.CountAsync() == 7 && await db.Recetas.CountAsync() == 3,
                "PG Integridad: productos y recetas intactos");
            var stockQt2 = await db.ExistenciasInventario.SingleAsync(e => e.SucursalId == "que-taco-2" && e.ProductoId == "p-hamb");
            var kardexQt2 = await prodRepo.ConsultarKardexSucursalAsync(new("que-taco-2"), default);
            Check(stockQt2.Cantidad == 7m && kardexQt2.TotalRegistros == 1,
                "PG Integridad: existencias y kardex del producto oculto se conservan sin alteración");
        }
    }
}
