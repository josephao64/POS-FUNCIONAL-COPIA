using System.Reflection;
using ControlOperativo.Application.Abstractions;

// Datos en memoria para revisar en navegador las vistas de listas (recetas) con --serve-fixtures.
// No conectan con ninguna base de datos y se pierden al detener el servidor.
sealed class ProductosListaFake : IProductosRepository
{
    internal readonly List<ProductoResumen> Items =
    [
        P("ins-carne", "CARNE MOLIDA", "Libra", "Carnes", "INS-001", 0, 28.50m, "Insumo"),
        P("ins-pan", "PAN DE HAMBURGUESA", "Unidad", "Panadería", "INS-002", 0, 2.25m, "Insumo"),
        P("ins-queso", "QUESO CHEDDAR", "Unidad", "Lácteos", "INS-003", 0, 1.80m, "Insumo"),
        P("ins-tomate", "TOMATE", "Libra", "Verduras", "INS-004", 0, 6.00m, "Insumo"),
        P("ins-tortilla", "TORTILLA DE MAÍZ", "Unidad", "Panadería", "INS-005", 0, 0.35m, "Insumo"),
        P("ins-cerdo", "CARNE DE CERDO", "Libra", "Carnes", "INS-006", 0, 24.00m, "Insumo"),
        P("ins-chile", "CHILE SERRANO", "Libra", "Verduras", "INS-007", 0, 9.50m, "Insumo"),
        P("ins-cilantro", "CILANTRO", "Manojo", "Verduras", "INS-008", 0, 2.00m, "Insumo"),
        P("sub-salsa", "SALSA VERDE", "porción", "Preparaciones", "", 0, 0, "Insumo"),
        P("sub-pastor", "CARNE AL PASTOR", "porción", "Preparaciones", "", 0, 0, "Insumo"),
        P("ven-hamb", "HAMBURGUESA CLÁSICA", "Unidad", "Hamburguesas", "VEN-001", 45, 0, "Transformado"),
        P("ven-hamb2", "HAMBURGUESA DOBLE", "Unidad", "Hamburguesas", "VEN-002", 62, 0, "Transformado"),
        P("ven-tacos", "TACOS AL PASTOR (3)", "Orden", "Tacos", "VEN-003", 38, 0, "Transformado"),
        P("ven-quesa", "QUESADILLA", "Unidad", "Antojitos", "VEN-004", 30, 0, "Transformado"),
        P("ven-limonada", "LIMONADA", "Vaso", "Bebidas", "VEN-005", 15, 0, "NoTransformado")
    ];

    static ProductoResumen P(string id, string nombre, string unidad, string cat, string codigo, decimal precio, decimal costo, string tipo) =>
        new(id, nombre, unidad, cat, true, codigo, "", precio, costo, 0, tipo != "Insumo", tipo, null, null, 20);

    public Task<IReadOnlyList<ProductoResumen>> ListarAsync(string sucursalId, string consulta, bool incluirInactivos, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<ProductoResumen>>(Items.ToList());
    public Task<ProductoResumen?> ObtenerAsync(string id, string sucursalId, CancellationToken ct) =>
        Task.FromResult(Items.FirstOrDefault(x => x.Id == id));
    public Task<string> CrearAsync(ProductoDatos d, string actorUid, string actorNombre, string actorRol, string? sucursal, string? ip, CancellationToken ct)
    {
        var id = $"fx-{Guid.NewGuid():N}"[..12];
        Items.Add(new(id, d.Nombre.ToUpperInvariant(), d.Unidad, d.Categoria, true, d.Codigo, "", d.PrecioVenta, d.CostoUnitario, 0, d.Vendible, d.Tipo, null, null, 0));
        return Task.FromResult(id);
    }
    public Task<IReadOnlyList<ProductoResumen>> ListarMenuSucursalAsync(string sucursalId, string consulta, CancellationToken ct) => ListarAsync(sucursalId, consulta, false, ct);
    public Task<IReadOnlyList<CategoriaOpcion>> CategoriasAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<CategoriaOpcion>>([]);
    public Task<IReadOnlyList<CategoriaAdministracion>> AdministrarCategoriasAsync(string consulta, CancellationToken ct) => throw new NotSupportedException();
    public Task<CategoriasAdministracionPaginado> ConsultarCategoriasAsync(FiltroCategoriasAdministracion filtro, CancellationToken ct) => throw new NotSupportedException();
    public Task<bool> ActivarCategoriaAsync(string id, string uid, string username, string role, string? branch, string? ip, CancellationToken ct) => throw new NotSupportedException();
    public Task<bool> EliminarCategoriaAsync(string id, string uid, string username, string role, string? branch, string? ip, CancellationToken ct) => throw new NotSupportedException();
    public Task<IReadOnlyList<SucursalOpcion>> SucursalesAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<SucursalOpcion>>([new("s1", "Sucursal")]);
    public Task<string> CrearCategoriaAsync(string nombre, string uid, string username, string role, string? branch, string? ip, CancellationToken ct) => throw new NotSupportedException();
    public Task<bool> RenombrarCategoriaAsync(string id, string nombre, string uid, string username, string role, string? branch, string? ip, CancellationToken ct) => throw new NotSupportedException();
    public Task<bool> DesactivarCategoriaAsync(string id, string uid, string username, string role, string? branch, string? ip, CancellationToken ct) => throw new NotSupportedException();
    public Task<bool> ActualizarMenuAsync(string id, string categoria, bool vendible, string uid, string username, string role, string? branch, string? ip, CancellationToken ct) => throw new NotSupportedException();
    public Task<bool> AsignarPrecioMenuAsync(string id, decimal precio, string uid, string username, string role, string? branch, string? ip, CancellationToken ct) => throw new NotSupportedException();
    public Task<bool> RestablecerPrecioMenuAsync(string id, string uid, string username, string role, string? branch, string? ip, CancellationToken ct) => throw new NotSupportedException();
    public Task<bool> ActualizarAsync(string id, ProductoDatos datos, string actorUid, string actorNombre, string actorRol, string? sucursal, string? ip, CancellationToken ct) => throw new NotSupportedException();
    public Task<IReadOnlyList<MovimientoResumen>> MovimientosAsync(string productoId, string sucursalId, CancellationToken ct) => throw new NotSupportedException();
    public Task<IReadOnlyList<MovimientoKardexResumen>> MovimientosSucursalAsync(string sucursalId, string consulta, CancellationToken ct) => throw new NotSupportedException();
    public Task<CatalogoProductosPaginado> ConsultarCatalogoAsync(FiltroCatalogoProductos filtro, CancellationToken ct) => throw new NotSupportedException();
    public Task<KardexSucursalPaginado> ConsultarKardexSucursalAsync(FiltroKardexSucursal filtro, CancellationToken ct) => throw new NotSupportedException();
    public Task<MovimientosProductoPaginado> ConsultarMovimientosProductoAsync(FiltroMovimientosProducto filtro, CancellationToken ct) => throw new NotSupportedException();
    public Task<ProductoResumen> CrearRapidoAsync(ProductoRapidoDatos datos, string uid, string username, string role, CancellationToken ct) => throw new NotSupportedException();
}

sealed class RecetasListaFake(ProductosListaFake productos) : IRecetasRepository
{
    readonly List<RecetaItem> items =
    [
        new("rec-1", "ven-hamb", "HAMBURGUESA CLÁSICA", "Unidad", 1, "venta", true, 3, [],
            [new("ins-carne", "CARNE MOLIDA", "Libra", 0.25m), new("ins-pan", "PAN DE HAMBURGUESA", "Unidad", 1), new("ins-queso", "QUESO CHEDDAR", "Unidad", 1), new("ins-tomate", "TOMATE", "Libra", 0.05m)],
            "Asar la carne 4 minutos por lado, tostar el pan y armar con queso y tomate.", false, "REC-001", "HAMBURGUESA CLÁSICA"),
        new("rec-2", "ven-tacos", "TACOS AL PASTOR (3)", "Orden", 1, "venta", true, 2, [],
            [new("ins-tortilla", "TORTILLA DE MAÍZ", "Unidad", 3), new("sub-pastor", "CARNE AL PASTOR", "porción", 1), new("sub-salsa", "SALSA VERDE", "porción", 1), new("ins-cilantro", "CILANTRO", "Manojo", 0.1m)],
            "Calentar tortillas, servir la carne y terminar con salsa y cilantro.", false, "REC-002", "TACOS AL PASTOR"),
        new("rec-3", "", "", "Unidad", 1, "venta", false, 1, [],
            [new("ins-tortilla", "TORTILLA DE MAÍZ", "Unidad", 2), new("ins-queso", "QUESO CHEDDAR", "Unidad", 2)],
            "", false, "REC-003", "QUESADILLA SENCILLA"),
        new("rec-4", "", "", "Unidad", 1, "venta", true, 1, [],
            [new("ins-carne", "CARNE MOLIDA", "Libra", 0.5m), new("ins-pan", "PAN DE HAMBURGUESA", "Unidad", 1), new("ins-queso", "QUESO CHEDDAR", "Unidad", 2)],
            "Dos tortas de carne con doble queso.", false, "REC-004", "HAMBURGUESA DOBLE QUESO"),
        new("sub-1", "sub-salsa", "SALSA VERDE", "porción", 20, "produccion", true, 1, [],
            [new("ins-tomate", "TOMATE", "Libra", 2), new("ins-chile", "CHILE SERRANO", "Libra", 0.25m), new("ins-cilantro", "CILANTRO", "Manojo", 1)],
            "Asar tomate y chile, licuar con cilantro y sal.", true, "SUB-001", "SALSA VERDE"),
        new("sub-2", "sub-pastor", "CARNE AL PASTOR", "porción", 16, "produccion", true, 2, [],
            [new("ins-cerdo", "CARNE DE CERDO", "Libra", 4), new("ins-chile", "CHILE SERRANO", "Libra", 0.2m)],
            "Marinar la carne 12 horas y asar en trompo.", true, "SUB-002", "CARNE AL PASTOR")
    ];

    public Task<IReadOnlyList<RecetaItem>> ListarAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<RecetaItem>>(items.ToList());
    public Task<RecetaItem?> ObtenerAsync(string id, CancellationToken ct) => Task.FromResult(items.FirstOrDefault(x => x.Id == id));

    public Task GuardarAsync(GuardarReceta r, string actorUid, string actorNombre, string rol, string? ip, CancellationToken ct)
    {
        var existing = items.FirstOrDefault(x => x.Id == r.RecetaId);
        var nombre = (r.NombreReceta ?? r.NombreSubreceta ?? "").Trim().ToUpperInvariant();
        var producto = productos.Items.FirstOrDefault(p => p.Id == r.ProductoId);
        var ingredientes = r.Ingredientes.Select(i =>
        {
            var p = productos.Items.FirstOrDefault(x => x.Id == i.ProductoId);
            return new IngredienteRecetaItem(i.ProductoId, p?.Nombre ?? i.ProductoId, p?.Unidad ?? "Unidad", i.Cantidad, i.EsOpcional, i.ModalidadConsumo);
        }).ToList();
        var codigo = string.IsNullOrWhiteSpace(r.CodigoReceta)
            ? existing?.Codigo ?? $"{(r.EsSubreceta ? "SUB" : "REC")}-{items.Count(x => x.EsSubreceta == r.EsSubreceta) + 1:000}"
            : r.CodigoReceta.Trim().ToUpperInvariant();
        var updated = new RecetaItem(existing?.Id ?? $"fx-{Guid.NewGuid():N}"[..12], r.ProductoId, producto?.Nombre ?? "", existing?.Unidad ?? r.UnidadSubreceta ?? "Unidad",
            r.Rendimiento, r.ModoConsumo, r.Activa, (existing?.Version ?? 0) + 1, [], ingredientes, r.Preparacion ?? "", r.EsSubreceta, codigo, nombre);
        if (existing is null) items.Add(updated); else items[items.IndexOf(existing)] = updated;
        return Task.CompletedTask;
    }

    public Task<string> AsignarProductoAsync(string recetaId, string? productoId, bool duplicarSiAsignada, string actorUid, string actorNombre, string rol, string? ip, CancellationToken ct, string? recetaAnteriorId = null)
    {
        var r = items.First(x => x.Id == recetaId);
        var p = productos.Items.FirstOrDefault(x => x.Id == productoId);
        if (items.Any(x => x.Id != recetaId && !string.IsNullOrEmpty(productoId) && x.ProductoId == productoId))
            throw new InvalidOperationException("Ese producto ya tiene otra receta asignada.");
        var assigned = r with { ProductoId = productoId ?? "", Producto = p?.Nombre ?? "" };
        if (duplicarSiAsignada && !string.IsNullOrEmpty(r.ProductoId)) items.Add(assigned with { Id = $"fx-{Guid.NewGuid():N}"[..12] });
        else items[items.IndexOf(r)] = assigned;
        return Task.FromResult(r.Id);
    }

    public Task<IReadOnlyList<OrdenProduccionItem>> ListarOrdenesAsync(string sucursalId, CancellationToken ct) => Task.FromResult<IReadOnlyList<OrdenProduccionItem>>([]);
    public Task CrearOrdenAsync(NuevaOrdenProduccion orden, string actorUid, string actorNombre, string rol, string? ip, CancellationToken ct) => throw new NotSupportedException();
    public Task<OrdenProduccionItem> PrepararLoteAsync(NuevaOrdenProduccion orden, string actorUid, string actorNombre, string rol, string? ip, CancellationToken ct) => throw new NotSupportedException();
    public Task CompletarOrdenAsync(string id, string sucursalId, decimal cantidad, string observacion, string actorUid, string actorNombre, string rol, string? ip, CancellationToken ct) => throw new NotSupportedException();
}

/// <summary>Satisface dependencias de constructores que la vista revisada no utiliza.</summary>
class NoDisponible<T> : DispatchProxy where T : class
{
    public static T Crear() => Create<T, NoDisponible<T>>();
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
        throw new NotSupportedException($"{typeof(T).Name}.{targetMethod?.Name} no está disponible en el servidor de fixtures.");
}
