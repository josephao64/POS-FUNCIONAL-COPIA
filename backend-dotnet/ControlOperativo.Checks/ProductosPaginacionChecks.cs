using System.Security.Claims;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Infrastructure.Persistence;
using ControlOperativo.Web.Controllers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

internal static class ProductosPaginacionChecks
{
    public static async Task RunUnitAsync()
    {
        static void Check(bool condition, string name)
        {
            if (!condition) throw new Exception($"Fallo check catálogo paginado: {name}");
            Console.WriteLine("OK: " + name);
        }

        Check(ReglasCatalogoProductos.NormalizarTamanoPagina(10) == 10, "Catálogo: tamaño 10 permitido");
        Check(ReglasCatalogoProductos.NormalizarTamanoPagina(25) == 25, "Catálogo: tamaño 25 permitido");
        Check(ReglasCatalogoProductos.NormalizarTamanoPagina(50) == 50, "Catálogo: tamaño 50 permitido");
        Check(ReglasCatalogoProductos.NormalizarTamanoPagina(100) == 100, "Catálogo: tamaño 100 permitido");
        Check(ReglasCatalogoProductos.NormalizarTamanoPagina(999) == 10, "Catálogo: tamaño inválido vuelve a 10");

        Check(ReglasCatalogoProductos.NormalizarTipoProducto("Insumo") == "Insumo", "Catálogo: tipo Insumo");
        Check(ReglasCatalogoProductos.NormalizarTipoProducto("Invalido") == "", "Catálogo: tipo inválido vacío");
        Check(ReglasCatalogoProductos.NormalizarEstado("pendiente") == "pendiente", "Catálogo: estado pendiente");
        Check(ReglasCatalogoProductos.NormalizarEstado("x") == "", "Catálogo: estado inválido vacío");
        Check(ReglasCatalogoProductos.NormalizarOrdenProductos("precio") == "precio" && ReglasCatalogoProductos.NormalizarOrdenProductos("SQL") == "nombre", "Catálogo: lista blanca de orden productos");
        Check(ReglasCatalogoProductos.NormalizarOrdenKardex("costo") == "costo" && ReglasCatalogoProductos.NormalizarOrdenKardex("x") == "fecha", "Catálogo: lista blanca de orden kardex");
        Check(ReglasCatalogoProductos.NormalizarOrdenMovimientosProducto("cantidad") == "cantidad" && ReglasCatalogoProductos.NormalizarOrdenMovimientosProducto("x") == "fecha", "Catálogo: lista blanca de orden historial producto");
        Check(ReglasCatalogoProductos.NormalizarTipoMovimiento("producción") == "Produccion" && ReglasCatalogoProductos.NormalizarTipoMovimiento("otro") == "", "Catálogo: normalización tipo movimiento");

        var fake = new FakeProductosRepo();
        ProductosController MakeController(string role, string? branch)
        {
            var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, "u1"), new(ClaimTypes.Name, "tester"), new(ClaimTypes.Role, role) };
            if (branch is not null) claims.Add(new("sucursal_id", branch));
            var http = new DefaultHttpContext { User = new(new ClaimsIdentity(claims, "checks")) };
            return new ProductosController(new GestionarProductos(fake), null!, null!, null!)
            {
                ControllerContext = new() { HttpContext = http }
            };
        }

        Check(await MakeController("admin", "s1").Catalogo("s2", null, null, null, null) is ForbidResult, "Catálogo JSON: admin bloqueado en otra sucursal");
        Check(await MakeController("admin", "s1").Catalogo("all", null, null, null, null) is ForbidResult, "Catálogo JSON: admin bloqueado en alcance global");
        Check(await MakeController("admin", "s1").Kardex("s2", null, null) is ForbidResult, "Kardex JSON: admin bloqueado en otra sucursal");
        Check(await MakeController("admin", "s1").MovimientosProducto("p1", "s2") is ForbidResult, "Historial producto JSON: admin bloqueado en otra sucursal");
    }

    public static async Task RunPostgresAsync(string connection)
    {
        var cs = new NpgsqlConnectionStringBuilder(connection);
        if (cs.Database?.EndsWith("_catalogo_test", StringComparison.Ordinal) != true || cs.Host is not ("localhost" or "127.0.0.1"))
            throw new InvalidOperationException("Solo una base local aislada terminada en _catalogo_test.");

        var options = new DbContextOptionsBuilder<ControlOperativoDbContext>().UseNpgsql(connection).Options;
        ControlOperativoDbContext Context() => new(options);

        await using (var db = Context())
        {
            if (!await db.Database.EnsureCreatedAsync())
                throw new InvalidOperationException("La base de prueba debe ser nueva y vacía.");

            db.Sucursales.Add(Sucursal.Crear("s1", "Sucursal QA", "", "", null, true, 0, 0, "turnos", "{}"));
            db.Proveedores.Add(new Proveedor { Id = "prov-1", Nombre = "PROVEEDOR QA", Activo = true, UpdatedAt = DateTime.UtcNow });

            for (var i = 1; i <= 14; i++)
            {
                var tipo = i <= 6 ? "NoTransformado" : i <= 10 ? "Transformado" : "Insumo";
                var cat = i <= 10 ? "BEBIDAS" : "INSUMOS";
                var prodId = $"p-{i:00}";
                db.Productos.Add(new Producto
                {
                    Id = prodId,
                    Nombre = $"PRODUCTO {i:00}",
                    Codigo = $"COD-{i:00}",
                    Unidad = tipo == "Insumo" ? "KG" : "UNIDAD",
                    Categoria = cat,
                    Tipo = tipo,
                    PrecioVenta = tipo == "Insumo" ? 0m : 10m + i,
                    CostoUnitario = 4m + i,
                    StockMinimo = 2m,
                    Vendible = tipo != "Insumo" && i != 2,
                    Activo = true,
                    ProveedorId = tipo == "Transformado" ? null : "prov-1",
                    UpdatedAt = DateTime.UtcNow
                });
                db.ExistenciasInventario.Add(new InventarioExistencia
                {
                    SucursalId = "s1",
                    ProductoId = prodId,
                    Cantidad = i * 2m,
                    UpdatedAt = DateTime.UtcNow
                });
            }

            // Receta activa con ingrediente para p-07 (listo) y sin receta para p-08..p-10 (pendiente)
            db.Recetas.Add(new Receta { Id = "rec-7", ProductoId = "p-07", Codigo = "R7", Nombre = "R7", Rendimiento = 1m, ModoConsumo = "venta", Activa = true, UpdatedAt = DateTime.UtcNow });
            db.RecetaIngredientes.Add(new RecetaIngrediente { RecetaId = "rec-7", ProductoId = "p-11", Cantidad = 0.5m });

            var baseTime = DateTime.UtcNow.AddHours(-2);
            for (var m = 1; m <= 13; m++)
            {
                db.MovimientosInventario.Add(new InventarioMovimiento
                {
                    Id = $"mov-{m:00}",
                    SucursalId = "s1",
                    ProductoId = "p-01",
                    Tipo = m % 2 == 0 ? "Ajuste" : "Compra",
                    Cantidad = m,
                    CostoUnitario = 5m,
                    Referencia = $"REF-{m}",
                    Observacion = $"Movimiento {m}",
                    CreatedAt = baseTime.AddMinutes(m)
                });
            }
            await db.SaveChangesAsync();
        }

        async Task<T> Call<T>(Func<ProductosRepository, Task<T>> fn)
        {
            await using var db = Context();
            return await fn(new ProductosRepository(db));
        }
        static void Check(bool condition, string name)
        {
            if (!condition) throw new Exception(name);
            Console.WriteLine("OK: " + name);
        }

        var page1 = await Call(r => r.ConsultarCatalogoAsync(new("s1"), default));
        Check(page1.TamanoPagina == 10 && page1.TotalRegistros == 14 && page1.Filas.Count == 10, "PG Catálogo: página 1 de 10 sobre 14 productos");
        Check(page1.PendientesConfiguracion == 4, "PG Catálogo: pendientes exactos (p-02 oculto + p-08..p-10 sin receta)");

        var page2 = await Call(r => r.ConsultarCatalogoAsync(new("s1", Pagina: 2, TamanoPagina: 10), default));
        Check(page2.Pagina == 2 && page2.Filas.Count == 4 && page1.Filas.Select(x => x.Producto.Id).Intersect(page2.Filas.Select(x => x.Producto.Id)).Count() == 0, "PG Catálogo: página 2 sin traslapes");

        var insumos = await Call(r => r.ConsultarCatalogoAsync(new("s1", Tipo: "Insumo", Categoria: "INSUMOS", TamanoPagina: 25), default));
        Check(insumos.TotalRegistros == 4 && insumos.Filas.All(x => x.Producto.Tipo == "Insumo"), "PG Catálogo: filtro combinado catálogo + categoría");

        var pendientes = await Call(r => r.ConsultarCatalogoAsync(new("s1", Estado: "pendiente", TamanoPagina: 25), default));
        Check(pendientes.TotalRegistros == 4 && pendientes.Filas.All(x => x.Problemas.Count > 0), "PG Catálogo: filtro estado pendiente");

        var byStockDesc = await Call(r => r.ConsultarCatalogoAsync(new("s1", OrdenarPor: "existencia", Direccion: "desc", TamanoPagina: 10), default));
        Check(byStockDesc.Filas[0].Producto.Id == "p-14" && byStockDesc.Filas[0].Producto.Existencia == 28m, "PG Catálogo: orden servidor por existencia descendente");

        var k1 = await Call(r => r.ConsultarKardexSucursalAsync(new("s1"), default));
        Check(k1.TamanoPagina == 10 && k1.TotalRegistros == 13 && k1.Filas.Count == 10, "PG Kardex: página 1 de 10 sobre 13 movimientos");
        var k2 = await Call(r => r.ConsultarKardexSucursalAsync(new("s1", Pagina: 2, TamanoPagina: 10), default));
        Check(k2.Filas.Count == 3 && k1.Filas.Select(x => x.Id).Intersect(k2.Filas.Select(x => x.Id)).Count() == 0, "PG Kardex: página 2 sin traslapes");

        var kAjuste = await Call(r => r.ConsultarKardexSucursalAsync(new("s1", TipoMovimiento: "Ajuste", TamanoPagina: 25), default));
        Check(kAjuste.TotalRegistros == 6 && kAjuste.Filas.All(x => x.Tipo == "Ajuste"), "PG Kardex: filtro por tipo de movimiento");

        var ph1 = await Call(r => r.ConsultarMovimientosProductoAsync(new("p-01", "s1"), default));
        Check(ph1.TamanoPagina == 10 && ph1.TotalRegistros == 13 && ph1.Filas.Count == 10, "PG Historial producto: página 1 de 10 sobre 13 movimientos");
        var ph2 = await Call(r => r.ConsultarMovimientosProductoAsync(new("p-01", "s1", Pagina: 2, TamanoPagina: 10, OrdenarPor: "cantidad", Direccion: "asc"), default));
        Check(ph2.Filas.Count == 3 && ph2.Filas[0].Cantidad == 11m, "PG Historial producto: página 2 ordenada ascendente");
    }

    private sealed class FakeProductosRepo : IProductosRepository
    {
        public Task<IReadOnlyList<SucursalOpcion>> SucursalesAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<SucursalOpcion>>([new("s1", "Sucursal 1"), new("s2", "Sucursal 2")]);
        public Task<IReadOnlyList<ProductoResumen>> ListarAsync(string s, string c, bool i, CancellationToken ct) => Task.FromResult<IReadOnlyList<ProductoResumen>>([]);
        public Task<CatalogoProductosPaginado> ConsultarCatalogoAsync(FiltroCatalogoProductos f, CancellationToken ct) =>
            Task.FromResult(new CatalogoProductosPaginado([], 0, 1, 10, 0));
        public Task<KardexSucursalPaginado> ConsultarKardexSucursalAsync(FiltroKardexSucursal f, CancellationToken ct) =>
            Task.FromResult(new KardexSucursalPaginado([], 0, 1, 10));
        public Task<MovimientosProductoPaginado> ConsultarMovimientosProductoAsync(FiltroMovimientosProducto f, CancellationToken ct) =>
            Task.FromResult(new MovimientosProductoPaginado([], 0, 1, 10));
        public Task<IReadOnlyList<ProductoResumen>> ListarMenuSucursalAsync(string s, string c, CancellationToken ct) => Task.FromResult<IReadOnlyList<ProductoResumen>>([]);
        public Task<IReadOnlyList<CategoriaOpcion>> CategoriasAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<CategoriaOpcion>>([]);
        public Task<IReadOnlyList<CategoriaAdministracion>> AdministrarCategoriasAsync(string c, CancellationToken ct) => Task.FromResult<IReadOnlyList<CategoriaAdministracion>>([]);
        public Task<CategoriasAdministracionPaginado> ConsultarCategoriasAsync(FiltroCategoriasAdministracion f, CancellationToken ct) =>
            Task.FromResult(new CategoriasAdministracionPaginado([], 0, 0, 0, 1, 10));
        public Task<string> CrearCategoriaAsync(string n, string u, string un, string r, string? b, string? i, CancellationToken ct) => Task.FromResult("");
        public Task<bool> RenombrarCategoriaAsync(string id, string n, string u, string un, string r, string? b, string? i, CancellationToken ct) => Task.FromResult(false);
        public Task<bool> DesactivarCategoriaAsync(string id, string u, string un, string r, string? b, string? i, CancellationToken ct) => Task.FromResult(false);
        public Task<bool> ActivarCategoriaAsync(string id, string u, string un, string r, string? b, string? i, CancellationToken ct) => Task.FromResult(false);
        public Task<bool> EliminarCategoriaAsync(string id, string u, string un, string r, string? b, string? i, CancellationToken ct) => Task.FromResult(false);
        public Task<bool> ActualizarMenuAsync(string id, string cat, bool v, string u, string un, string r, string? b, string? i, CancellationToken ct) => Task.FromResult(false);
        public Task<bool> AsignarPrecioMenuAsync(string id, decimal p, string u, string un, string r, string? b, string? i, CancellationToken ct) => Task.FromResult(false);
        public Task<bool> RestablecerPrecioMenuAsync(string id, string u, string un, string r, string? b, string? i, CancellationToken ct) => Task.FromResult(false);
        public Task<ProductoResumen?> ObtenerAsync(string id, string s, CancellationToken ct) => Task.FromResult<ProductoResumen?>(null);
        public Task<string> CrearAsync(ProductoDatos d, string u, string n, string r, string? s, string? i, CancellationToken ct) => Task.FromResult("");
        public Task<bool> ActualizarAsync(string id, ProductoDatos d, string u, string n, string r, string? s, string? i, CancellationToken ct) => Task.FromResult(false);
        public Task<IReadOnlyList<MovimientoResumen>> MovimientosAsync(string id, string s, CancellationToken ct) => Task.FromResult<IReadOnlyList<MovimientoResumen>>([]);
        public Task<IReadOnlyList<MovimientoKardexResumen>> MovimientosSucursalAsync(string s, string c, CancellationToken ct) => Task.FromResult<IReadOnlyList<MovimientoKardexResumen>>([]);
        public Task<ProductoResumen> CrearRapidoAsync(ProductoRapidoDatos d, string u, string un, string r, CancellationToken ct) => throw new NotSupportedException();
    }
}
