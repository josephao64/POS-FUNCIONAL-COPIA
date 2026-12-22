namespace ControlOperativo.Domain.Entities;

/// <summary>
/// Reglas de visibilidad y disponibilidad de productos, insumos y recetas por sucursal.
/// Comparte la misma definición operativa que el POS: un producto de venta está habilitado en una
/// sucursal cuando está activo, habilitado y disponible en el menú de esa sucursal (o vendible
/// globalmente si aún no tiene configuración propia) y su categoría no está oculta en el POS de esa sucursal.
/// </summary>
public static class VisibilidadSucursalReglas
{
    public const string Habilitados = "habilitados";
    public const string Ocultos = "ocultos";
    public const string Todos = "todos";

    public sealed record ProductoVisibilidadEntrada(
        string Id,
        string Tipo,
        bool Activo,
        bool VendibleGlobal,
        string CategoriaGlobal,
        bool TieneConfigMenu,
        bool VendibleMenu,
        bool DisponibleMenu,
        string CategoriaMenu,
        decimal ExistenciaSucursal);

    public sealed record RecetaVisibilidadEntrada(
        string Id,
        string? ProductoId,
        bool EsSubreceta,
        bool Activa,
        IReadOnlyCollection<string> IngredientesProductoIds);

    public sealed record ResultadoVisibilidadSucursal(
        IReadOnlySet<string> ProductosHabilitados,
        IReadOnlySet<string> ProductosVentaHabilitados,
        IReadOnlySet<string> ProductosCategoriaOculta,
        IReadOnlySet<string> RecetasHabilitadas,
        IReadOnlySet<string> SubrecetasHabilitadas);

    public static string NormalizarFiltro(string? valor) => (valor ?? "").Trim().ToLowerInvariant() switch
    {
        "habilitados" or "disponibles" or "visibles" or "activos" => Habilitados,
        "ocultos" or "inactivos" or "ocultos_inactivos" => Ocultos,
        "todos" or "all" => Todos,
        _ => ""
    };

    public static string ResolverFiltro(string? valor, string? sucursalId)
    {
        var normalizado = NormalizarFiltro(valor);
        if (normalizado.Length > 0) return normalizado;
        return EsSucursalConcreta(sucursalId) ? Habilitados : Todos;
    }

    public static bool EsSucursalConcreta(string? sucursalId) =>
        !string.IsNullOrWhiteSpace(sucursalId) &&
        !string.Equals(sucursalId.Trim(), "all", StringComparison.OrdinalIgnoreCase);

    public static bool EsCategoriaOcultaEnSucursal(
        string? categoriaGlobal,
        string? categoriaMenu,
        IReadOnlySet<string> categoriasOcultasPos)
    {
        if (categoriasOcultasPos.Count == 0) return false;
        var globalTrim = (categoriaGlobal ?? "").Trim();
        if (globalTrim.Length > 0 && categoriasOcultasPos.Contains(globalTrim)) return true;
        var menuTrim = (categoriaMenu ?? "").Trim();
        return menuTrim.Length > 0 && categoriasOcultasPos.Contains(menuTrim);
    }

    public static bool EsProductoVentaHabilitadoEnSucursal(
        bool activo,
        string tipo,
        bool vendibleGlobal,
        bool tieneConfigMenu,
        bool vendibleMenu,
        bool disponibleMenu,
        string? categoriaGlobal,
        string? categoriaMenu,
        IReadOnlySet<string> categoriasOcultasPos)
    {
        if (!activo || string.Equals(tipo, "Insumo", StringComparison.Ordinal)) return false;
        if (EsCategoriaOcultaEnSucursal(categoriaGlobal, categoriaMenu, categoriasOcultasPos)) return false;
        return tieneConfigMenu ? (vendibleMenu && disponibleMenu) : vendibleGlobal;
    }

    public static ResultadoVisibilidadSucursal CalcularDisponibilidadSucursal(
        IEnumerable<ProductoVisibilidadEntrada> productos,
        IEnumerable<RecetaVisibilidadEntrada> recetas,
        IReadOnlySet<string> categoriasOcultasPos)
    {
        var productosLista = productos as IReadOnlyList<ProductoVisibilidadEntrada> ?? productos.ToArray();
        var recetasLista = recetas as IReadOnlyList<RecetaVisibilidadEntrada> ?? recetas.ToArray();
        var productosById = productosLista.ToDictionary(p => p.Id, StringComparer.Ordinal);

        var ventaHabilitados = new HashSet<string>(StringComparer.Ordinal);
        var categoriaOculta = new HashSet<string>(StringComparer.Ordinal);

        foreach (var p in productosLista)
        {
            if (string.Equals(p.Tipo, "Insumo", StringComparison.Ordinal)) continue;
            var ocultaPorCat = EsCategoriaOcultaEnSucursal(p.CategoriaGlobal, p.CategoriaMenu, categoriasOcultasPos);
            if (ocultaPorCat) categoriaOculta.Add(p.Id);
            if (EsProductoVentaHabilitadoEnSucursal(
                p.Activo, p.Tipo, p.VendibleGlobal, p.TieneConfigMenu, p.VendibleMenu, p.DisponibleMenu,
                p.CategoriaGlobal, p.CategoriaMenu, categoriasOcultasPos))
            {
                ventaHabilitados.Add(p.Id);
            }
        }

        var recetasProducto = recetasLista.Where(r => !r.EsSubreceta).ToArray();
        var subrecetas = recetasLista.Where(r => r.EsSubreceta).ToArray();
        var recetaPorProducto = recetasLista
            .Where(r => !string.IsNullOrWhiteSpace(r.ProductoId))
            .GroupBy(r => r.ProductoId!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

        // Recetas de productos visibles: recetas de productos habilitados en la sucursal o sin asignar aún,
        // más cualquier receta de insumo elaborado referenciada transitivamente por una receta habilitada.
        var recetasProductoHabilitadas = new HashSet<string>(StringComparer.Ordinal);
        var productosNecesariosPorReceta = new HashSet<string>(StringComparer.Ordinal);
        var pendientesExpandir = new Queue<RecetaVisibilidadEntrada>();
        foreach (var r in recetasProducto)
        {
            if (string.IsNullOrWhiteSpace(r.ProductoId) || ventaHabilitados.Contains(r.ProductoId))
            {
                if (recetasProductoHabilitadas.Add(r.Id))
                    pendientesExpandir.Enqueue(r);
            }
        }
        while (pendientesExpandir.Count > 0)
        {
            var actual = pendientesExpandir.Dequeue();
            foreach (var ingId in actual.IngredientesProductoIds)
            {
                if (!productosNecesariosPorReceta.Add(ingId)) continue;
                if (recetaPorProducto.TryGetValue(ingId, out var recHija) && !recHija.EsSubreceta)
                {
                    var prodHijoActivo = !productosById.TryGetValue(ingId, out var ph) || ph.Activo;
                    if (prodHijoActivo && recetasProductoHabilitadas.Add(recHija.Id))
                        pendientesExpandir.Enqueue(recHija);
                }
            }
        }

        // Uso de subrecetas por recetas de productos (todas vs. habilitadas en la sucursal).
        var usadaEnAlgunaRecetaProducto = new HashSet<string>(StringComparer.Ordinal);
        var usadaEnRecetaProductoHabilitada = new HashSet<string>(StringComparer.Ordinal);
        foreach (var r in recetasProducto)
        {
            var habilitada = recetasProductoHabilitadas.Contains(r.Id);
            foreach (var ingId in r.IngredientesProductoIds)
            {
                usadaEnAlgunaRecetaProducto.Add(ingId);
                if (habilitada) usadaEnRecetaProductoHabilitada.Add(ingId);
            }
        }

        // Subrecetas habilitadas: activas en catálogo (su insumo base activo) y usadas por al menos una
        // receta habilitada en la sucursal, o aún sin usar en recetas de productos.
        var subrecetasHabilitadas = new HashSet<string>(StringComparer.Ordinal);
        var subrecetasProductoIdsHabilitados = new HashSet<string>(StringComparer.Ordinal);
        var ingredientesDeSubrecetasHabilitadas = new HashSet<string>(StringComparer.Ordinal);
        var ingredientesDeSubrecetasEnUso = new HashSet<string>(StringComparer.Ordinal);

        foreach (var s in subrecetas)
        {
            var subProdId = s.ProductoId ?? "";
            var insumoActivo = subProdId.Length == 0 || !productosById.TryGetValue(subProdId, out var subProd) || subProd.Activo;
            var usadaEnAlguna = subProdId.Length > 0 && usadaEnAlgunaRecetaProducto.Contains(subProdId);
            var usadaEnHabilitada = subProdId.Length > 0 && usadaEnRecetaProductoHabilitada.Contains(subProdId);

            if (usadaEnAlguna)
            {
                foreach (var ingId in s.IngredientesProductoIds)
                    ingredientesDeSubrecetasEnUso.Add(ingId);
            }

            if (insumoActivo && (usadaEnHabilitada || !usadaEnAlguna))
            {
                subrecetasHabilitadas.Add(s.Id);
                if (subProdId.Length > 0) subrecetasProductoIdsHabilitados.Add(subProdId);
                foreach (var ingId in s.IngredientesProductoIds)
                    ingredientesDeSubrecetasHabilitadas.Add(ingId);
            }
        }

        // Insumos e insumos elaborados habilitados: siempre disponibles si están activos y:
        // - son necesarios para preparar un producto habilitado (directamente o mediante una subreceta/elaborado habilitado),
        // - corresponden a una subreceta habilitada,
        // - tienen existencia física positiva en la sucursal (insumos), o
        // - no están ligados exclusivamente a productos ocultos/inactivos en esta sucursal (insumos).
        var productosHabilitados = new HashSet<string>(ventaHabilitados, StringComparer.Ordinal);
        foreach (var p in productosLista)
        {
            if (!p.Activo) continue;

            if (!string.Equals(p.Tipo, "Insumo", StringComparison.Ordinal))
            {
                if (productosNecesariosPorReceta.Contains(p.Id))
                    productosHabilitados.Add(p.Id);
                continue;
            }

            var necesarioParaHabilitados =
                usadaEnRecetaProductoHabilitada.Contains(p.Id) ||
                ingredientesDeSubrecetasHabilitadas.Contains(p.Id) ||
                subrecetasProductoIdsHabilitados.Contains(p.Id);

            var ligadoARecetasDeProducto =
                usadaEnAlgunaRecetaProducto.Contains(p.Id) ||
                ingredientesDeSubrecetasEnUso.Contains(p.Id);

            if (necesarioParaHabilitados || p.ExistenciaSucursal > 0m || !ligadoARecetasDeProducto)
                productosHabilitados.Add(p.Id);
        }

        var recetasHabilitadas = new HashSet<string>(recetasProductoHabilitadas, StringComparer.Ordinal);
        recetasHabilitadas.UnionWith(subrecetasHabilitadas);

        return new ResultadoVisibilidadSucursal(
            productosHabilitados,
            ventaHabilitados,
            categoriaOculta,
            recetasHabilitadas,
            subrecetasHabilitadas);
    }
}
