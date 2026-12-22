namespace ControlOperativo.Domain.Entities;

public static class RecetaReglas
{
    public const string ModalidadInsumo = "insumo";
    public const string ModalidadSubrecetaMomento = "subreceta_momento";

    public readonly record struct Ingrediente(
        string Tipo,
        bool TieneReceta,
        bool EsSubreceta,
        bool RecetaActiva,
        string ModalidadConsumo = ModalidadInsumo);

    public sealed record RecetaExpansionLinea(
        string ProductoId,
        string Nombre,
        string Unidad,
        decimal Cantidad,
        decimal CostoUnitarioProducto,
        string ModalidadConsumo = ModalidadInsumo,
        bool EsOpcional = false, string DestinoCombo = "");

    public sealed record RecetaExpansionNodo(
        string ProductoId,
        string Nombre,
        decimal Rendimiento,
        bool Activa,
        IReadOnlyList<RecetaExpansionLinea> Lineas);

    public sealed record ConsumoExpandido(
        string ProductoId,
        string Nombre,
        string Unidad,
        decimal Cantidad,
        decimal CostoUnitario,
        string? OrigenSubreceta = null);

    public sealed record FaltanteDisponibilidad(
        string ProductoId,
        string Nombre,
        string Unidad,
        decimal Requerido,
        decimal Disponible,
        bool RequiereProduccion = false,
        string? OrigenSubreceta = null,
        decimal? DisponibleParaProducir = null,
        string Motivo = "");

    public sealed record DisponibilidadResultado(
        decimal Disponible,
        IReadOnlyList<FaltanteDisponibilidad> Faltantes);

    public readonly record struct CostoRecetaResultado(decimal CostoLote, decimal CostoUnitario);

    public static string NormalizarModalidadIngrediente(string? modalidad) => (modalidad ?? "").Trim().ToLowerInvariant() switch
    {
        "" or ModalidadInsumo or "insumo_elaborado" => ModalidadInsumo,
        ModalidadSubrecetaMomento => ModalidadSubrecetaMomento,
        _ => throw new InvalidOperationException("Modalidad de consumo del ingrediente inválida.")
    };

    public static IReadOnlyDictionary<string, decimal> ValidarCierre(IEnumerable<string> ingredientes,
        IEnumerable<(string ProductoId, decimal Cantidad)> consumos, decimal merma, string unidadMerma, string motivoMerma)
    {
        var expected = ingredientes.ToHashSet(StringComparer.Ordinal);
        var actual = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var (id, cantidad) in consumos)
        {
            if (!expected.Contains(id) || cantidad <= 0 || cantidad > 999999999m ||
                decimal.Round(cantidad, 3) != cantidad || !actual.TryAdd(id, cantidad))
                throw new InvalidOperationException("Indica un consumo real válido por ingrediente, con hasta tres decimales.");
        }
        if (expected.Count == 0 || actual.Count != expected.Count)
            throw new InvalidOperationException("Registra el consumo real de todos los ingredientes de la orden.");
        if (merma < 0 || merma > 999999999m || decimal.Round(merma, 3) != merma ||
            (merma > 0 && (string.IsNullOrWhiteSpace(unidadMerma) || string.IsNullOrWhiteSpace(motivoMerma))))
            throw new InvalidOperationException("Indica la cantidad, unidad y motivo de la merma.");
        return actual;
    }


    public static string Modo(bool esSubreceta, string modo)
    {
        if (modo is not ("venta" or "produccion"))
            throw new InvalidOperationException("Modo de consumo inválido.");
        return esSubreceta ? "produccion" : modo;
    }

    public static void ValidarIngredientes(bool esSubreceta, IEnumerable<Ingrediente> ingredientes)
    {
        var items = ingredientes as IReadOnlyCollection<Ingrediente> ?? ingredientes.ToArray();
        if (esSubreceta)
        {
            if (items.Any(x => NormalizarModalidadIngrediente(x.ModalidadConsumo) == ModalidadSubrecetaMomento || x.TieneReceta || x.Tipo == "Transformado"))
                throw new InvalidOperationException("Una subreceta solo puede componerse de insumos base.");
            return;
        }

        foreach (var item in items)
        {
            var modalidad = NormalizarModalidadIngrediente(item.ModalidadConsumo);
            if (modalidad == ModalidadSubrecetaMomento)
            {
                if (!item.TieneReceta || !item.EsSubreceta || !item.RecetaActiva)
                    throw new InvalidOperationException("Solo puedes agregar como subreceta de preparación al momento una subreceta activa.");
                continue;
            }

            // ModalidadInsumo: permite insumos base, productos directos e insumos elaborados con receta propia activa.
            if (item.TieneReceta && !item.RecetaActiva)
                throw new InvalidOperationException("No puedes usar como ingrediente un insumo elaborado o subreceta cuya receta está inactiva.");
            if (item.Tipo == "Transformado" && (!item.TieneReceta || !item.RecetaActiva))
                throw new InvalidOperationException("Un producto preparado sin receta activa no puede usarse como insumo elaborado.");
        }
    }

    public static void ValidarSinCiclos(
        string? productoObjetivoId,
        IEnumerable<string> nuevosIngredientesProductoIds,
        IReadOnlyDictionary<string, IReadOnlyList<string>> grafoRecetasExistentes)
    {
        if (string.IsNullOrWhiteSpace(productoObjetivoId)) return;
        var objetivo = productoObjetivoId.Trim();
        var ingredientes = nuevosIngredientesProductoIds
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (ingredientes.Contains(objetivo, StringComparer.Ordinal))
            throw new InvalidOperationException("Una receta no puede incluir su propio producto como ingrediente.");

        var visitados = new HashSet<string>(StringComparer.Ordinal);
        var pila = new Stack<string>(ingredientes);
        while (pila.Count > 0)
        {
            var actual = pila.Pop();
            if (string.Equals(actual, objetivo, StringComparison.Ordinal))
                throw new InvalidOperationException("Referencia circular detectada: esta composición genera un ciclo entre recetas y subrecetas.");
            if (!visitados.Add(actual)) continue;
            if (grafoRecetasExistentes.TryGetValue(actual, out var hijos))
            {
                foreach (var hijo in hijos)
                {
                    if (!string.IsNullOrWhiteSpace(hijo))
                        pila.Push(hijo.Trim());
                }
            }
        }
    }

    public static void ValidarCambio(
        bool eraSubreceta,
        bool esSubreceta,
        bool activa,
        bool usadaComoIngrediente,
        bool usadaEnSubreceta = false)
    {
        if (usadaEnSubreceta)
            throw new InvalidOperationException("Este insumo ya se usa como ingrediente base en una subreceta y no puede tener receta propia.");
        if (!usadaComoIngrediente) return;
        if (!eraSubreceta && esSubreceta)
            throw new InvalidOperationException("Este producto o insumo ya se usa en una receta. Crea otro producto para la subreceta.");
        if (eraSubreceta && !esSubreceta)
            throw new InvalidOperationException("Esta subreceta ya es ingrediente de otra receta. Retírala de ahí antes de convertirla en receta de producto.");
        if (!activa)
            throw new InvalidOperationException("Esta preparación se utiliza como ingrediente en otra receta. Retírala antes de desactivarla.");
    }

    public static void ValidarOrden(string modo, bool esSubreceta)
    {
        if (modo != "produccion" && !esSubreceta)
            throw new InvalidOperationException("Solo se puede planificar una receta de producción o una subreceta.");
    }

    public static decimal Consumo(decimal cantidadProducida, decimal rendimiento, decimal cantidadReceta)
    {
        if (rendimiento <= 0)
            throw new InvalidOperationException("El rendimiento guardado de la receta no es válido.");
        var consumo = decimal.Round(cantidadReceta * (cantidadProducida / rendimiento), 3, MidpointRounding.AwayFromZero);
        if (consumo <= 0)
            throw new InvalidOperationException("La cantidad producida es demasiado pequeña: un ingrediente se consumiría en cero. Aumenta la cantidad producida.");
        return consumo;
    }

    public static IReadOnlyList<ConsumoExpandido> ExpandirConsumos(
        RecetaExpansionNodo recetaRaiz,
        decimal cantidadSolicitada,
        IReadOnlyDictionary<string, RecetaExpansionNodo> recetasPorProducto,
        IReadOnlySet<string>? excluidos = null,
        bool redondear = true)
    {
        if (!recetaRaiz.Activa || recetaRaiz.Rendimiento <= 0 || cantidadSolicitada <= 0 || recetaRaiz.Lineas.Count == 0)
            return [];

        var acumulados = new Dictionary<string, (string Nombre, string Unidad, decimal Cantidad, decimal Costo, string? Origen)>(StringComparer.Ordinal);
        var orden = new List<string>();
        var visitados = new HashSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(recetaRaiz.ProductoId))
            visitados.Add(recetaRaiz.ProductoId);

        void Expandir(RecetaExpansionNodo nodo, decimal factorBase, bool aplicarExclusiones, string? origenSubreceta)
        {
            var rendimiento = nodo.Rendimiento > 0 ? nodo.Rendimiento : 1m;
            foreach (var linea in nodo.Lineas)
            {
                if (aplicarExclusiones && excluidos is not null && excluidos.Contains(linea.ProductoId))
                    continue;

                var qty = factorBase * (linea.Cantidad / rendimiento);
                if (qty <= 0) continue;

                var modalidad = NormalizarModalidadIngrediente(linea.ModalidadConsumo);
                if (modalidad == ModalidadSubrecetaMomento)
                {
                    if (!recetasPorProducto.TryGetValue(linea.ProductoId, out var sub) || !sub.Activa || sub.Lineas.Count == 0 || sub.Rendimiento <= 0)
                        throw new InvalidOperationException($"La subreceta «{linea.Nombre}» no está activa o no tiene ingredientes configurados.");
                    if (!visitados.Add(linea.ProductoId))
                        throw new InvalidOperationException($"Referencia circular detectada al expandir la subreceta «{linea.Nombre}».");
                    try
                    {
                        Expandir(sub, qty, aplicarExclusiones: false, origenSubreceta ?? (string.IsNullOrWhiteSpace(sub.Nombre) ? linea.Nombre : sub.Nombre));
                    }
                    finally
                    {
                        visitados.Remove(linea.ProductoId);
                    }
                    continue;
                }

                // ModalidadInsumo (base o elaborado): descuenta únicamente las existencias de este producto.
                var costoUnitario = linea.CostoUnitarioProducto > 0
                    ? linea.CostoUnitarioProducto
                    : CalcularCostoUnitarioSiTieneReceta(linea.ProductoId, recetasPorProducto);

                if (acumulados.TryGetValue(linea.ProductoId, out var prev))
                {
                    var origenCombinado = prev.Origen == origenSubreceta ? prev.Origen : (prev.Origen ?? origenSubreceta);
                    acumulados[linea.ProductoId] = (prev.Nombre, prev.Unidad, prev.Cantidad + qty, prev.Costo > 0 ? prev.Costo : costoUnitario, origenCombinado);
                }
                else
                {
                    orden.Add(linea.ProductoId);
                    acumulados[linea.ProductoId] = (linea.Nombre, linea.Unidad, qty, costoUnitario, origenSubreceta);
                }
            }
        }

        Expandir(recetaRaiz, cantidadSolicitada, aplicarExclusiones: true, origenSubreceta: null);

        var resultado = new List<ConsumoExpandido>(orden.Count);
        foreach (var id in orden)
        {
            var entry = acumulados[id];
            var cantidadFinal = redondear ? decimal.Round(entry.Cantidad, 3, MidpointRounding.AwayFromZero) : entry.Cantidad;
            if (cantidadFinal <= 0) continue;
            resultado.Add(new ConsumoExpandido(id, entry.Nombre, entry.Unidad, cantidadFinal, entry.Costo, entry.Origen));
        }
        return resultado;
    }

    public static decimal CalcularDisponibilidad(
        RecetaExpansionNodo recetaRaiz,
        IReadOnlyDictionary<string, decimal> existencias,
        IReadOnlyDictionary<string, RecetaExpansionNodo> recetasPorProducto) =>
        EvaluarDisponibilidad(recetaRaiz, existencias, recetasPorProducto).Disponible;

    public static DisponibilidadResultado EvaluarDisponibilidad(
        RecetaExpansionNodo recetaRaiz,
        IReadOnlyDictionary<string, decimal> existencias,
        IReadOnlyDictionary<string, RecetaExpansionNodo> recetasPorProducto)
    {
        if (!recetaRaiz.Activa)
            return new(0m, [new FaltanteDisponibilidad(recetaRaiz.ProductoId, recetaRaiz.Nombre, "", 1m, 0m, Motivo: "Receta inactiva o pendiente de configurar.")]);
        if (recetaRaiz.Rendimiento <= 0 || recetaRaiz.Lineas.Count == 0)
            return new(0m, [new FaltanteDisponibilidad(recetaRaiz.ProductoId, recetaRaiz.Nombre, "", 1m, 0m, Motivo: "Receta sin ingredientes configurados.")]);

        IReadOnlyList<ConsumoExpandido> porUnidad;
        try
        {
            porUnidad = ExpandirConsumos(recetaRaiz, 1m, recetasPorProducto, excluidos: null, redondear: false);
        }
        catch (InvalidOperationException ex)
        {
            return new(0m, [new FaltanteDisponibilidad(recetaRaiz.ProductoId, recetaRaiz.Nombre, "", 1m, 0m, Motivo: ex.Message)]);
        }

        if (porUnidad.Count == 0)
            return new(0m, [new FaltanteDisponibilidad(recetaRaiz.ProductoId, recetaRaiz.Nombre, "", 1m, 0m, Motivo: "Receta sin ingredientes configurados.")]);

        decimal? min = null;
        var faltantes = new List<(decimal Ratio, FaltanteDisponibilidad Item)>();
        foreach (var c in porUnidad)
        {
            var dispActual = Math.Max(0m, existencias.GetValueOrDefault(c.ProductoId));
            var ratio = dispActual / c.Cantidad;
            if (min is null || ratio < min.Value) min = ratio;

            if (dispActual < c.Cantidad)
            {
                var reqMostrar = decimal.Round(c.Cantidad, 3, MidpointRounding.AwayFromZero);
                var dispMostrar = decimal.Round(dispActual, 3, MidpointRounding.AwayFromZero);
                var tieneRecetaPropia = string.IsNullOrWhiteSpace(c.OrigenSubreceta)
                    && recetasPorProducto.TryGetValue(c.ProductoId, out var recElab)
                    && recElab.Activa
                    && recElab.Lineas.Count > 0;
                decimal? dispProducir = null;
                if (tieneRecetaPropia && recetasPorProducto.TryGetValue(c.ProductoId, out var recElabVal))
                    dispProducir = CalcularDisponibilidadSinDetalle(recElabVal, existencias, recetasPorProducto);

                var unidadTxt = string.IsNullOrWhiteSpace(c.Unidad) ? "" : $" {c.Unidad}";
                var motivo = !string.IsNullOrWhiteSpace(c.OrigenSubreceta)
                    ? $"Falta {c.Nombre} (subreceta {c.OrigenSubreceta}: disp. {dispMostrar:0.###} / req. {reqMostrar:0.###}{unidadTxt})"
                    : tieneRecetaPropia
                        ? (dispProducir is > 0m
                            ? $"Falta {c.Nombre} elaborado (disp. {dispMostrar:0.###} / req. {reqMostrar:0.###}{unidadTxt}; preparar lote: insumos para {dispProducir.Value:0.###})"
                            : $"Falta {c.Nombre} elaborado (disp. {dispMostrar:0.###} / req. {reqMostrar:0.###}{unidadTxt}; requiere producción)")
                        : $"Falta {c.Nombre} (disp. {dispMostrar:0.###} / req. {reqMostrar:0.###}{unidadTxt})";

                faltantes.Add((ratio, new FaltanteDisponibilidad(
                    c.ProductoId,
                    c.Nombre,
                    c.Unidad,
                    reqMostrar,
                    dispMostrar,
                    tieneRecetaPropia,
                    c.OrigenSubreceta,
                    dispProducir,
                    motivo)));
            }
        }

        var disponible = Math.Floor(Math.Max(0m, min ?? 0m) * 1000m) / 1000m;
        var ordenados = faltantes
            .OrderBy(x => x.Ratio)
            .Select(x => x.Item)
            .ToArray();
        return new(disponible, ordenados);
    }

    private static decimal CalcularDisponibilidadSinDetalle(
        RecetaExpansionNodo receta,
        IReadOnlyDictionary<string, decimal> existencias,
        IReadOnlyDictionary<string, RecetaExpansionNodo> recetasPorProducto)
    {
        if (!receta.Activa || receta.Rendimiento <= 0 || receta.Lineas.Count == 0) return 0m;
        try
        {
            var porUnidad = ExpandirConsumos(receta, 1m, recetasPorProducto, excluidos: null, redondear: false);
            if (porUnidad.Count == 0) return 0m;
            var min = porUnidad.Min(c => Math.Max(0m, existencias.GetValueOrDefault(c.ProductoId)) / c.Cantidad);
            return Math.Floor(Math.Max(0m, min) * 1000m) / 1000m;
        }
        catch (InvalidOperationException)
        {
            return 0m;
        }
    }

    public static CostoRecetaResultado CalcularCostoReceta(
        RecetaExpansionNodo receta,
        IReadOnlyDictionary<string, RecetaExpansionNodo> recetasPorProducto)
    {
        var visitados = new HashSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(receta.ProductoId))
            visitados.Add(receta.ProductoId);
        return CalcularCostoInterno(receta, recetasPorProducto, visitados);
    }

    private static decimal CalcularCostoUnitarioSiTieneReceta(
        string productoId,
        IReadOnlyDictionary<string, RecetaExpansionNodo> recetasPorProducto)
    {
        if (!recetasPorProducto.TryGetValue(productoId, out var rec) || rec.Lineas.Count == 0 || rec.Rendimiento <= 0)
            return 0m;
        return CalcularCostoReceta(rec, recetasPorProducto).CostoUnitario;
    }

    private static CostoRecetaResultado CalcularCostoInterno(
        RecetaExpansionNodo nodo,
        IReadOnlyDictionary<string, RecetaExpansionNodo> recetasPorProducto,
        HashSet<string> visitados)
    {
        decimal totalLote = 0m;
        foreach (var linea in nodo.Lineas)
        {
            var modalidad = NormalizarModalidadIngrediente(linea.ModalidadConsumo);
            decimal costoUnitario;
            if (modalidad == ModalidadSubrecetaMomento)
            {
                if (recetasPorProducto.TryGetValue(linea.ProductoId, out var sub) && visitados.Add(linea.ProductoId))
                {
                    try { costoUnitario = CalcularCostoInterno(sub, recetasPorProducto, visitados).CostoUnitario; }
                    finally { visitados.Remove(linea.ProductoId); }
                }
                else
                {
                    costoUnitario = linea.CostoUnitarioProducto;
                }
            }
            else
            {
                if (linea.CostoUnitarioProducto > 0)
                {
                    costoUnitario = linea.CostoUnitarioProducto;
                }
                else if (recetasPorProducto.TryGetValue(linea.ProductoId, out var recElab) && visitados.Add(linea.ProductoId))
                {
                    try { costoUnitario = CalcularCostoInterno(recElab, recetasPorProducto, visitados).CostoUnitario; }
                    finally { visitados.Remove(linea.ProductoId); }
                }
                else
                {
                    costoUnitario = 0m;
                }
            }
            totalLote += costoUnitario * linea.Cantidad;
        }

        var rendimiento = nodo.Rendimiento > 0 ? nodo.Rendimiento : 1m;
        return new CostoRecetaResultado(totalLote, totalLote / rendimiento);
    }

    public static void ValidarExclusiones(
        string nombreProducto,
        IEnumerable<(string ProductoId, string Nombre, bool EsOpcional)> ingredientesReceta,
        IReadOnlyCollection<string>? excluidos)
    {
        if (excluidos is null || excluidos.Count == 0)
            return;

        if (excluidos.Distinct(StringComparer.Ordinal).Count() != excluidos.Count)
            throw new InvalidOperationException("Hay ingredientes excluidos repetidos en el pedido.");

        var byId = ingredientesReceta.ToDictionary(x => x.ProductoId, StringComparer.Ordinal);
        foreach (var id in excluidos)
        {
            if (!byId.TryGetValue(id, out var ing))
                throw new InvalidOperationException($"Uno de los ingredientes excluidos no corresponde a la receta activa de {nombreProducto}.");

            if (!ing.EsOpcional)
                throw new InvalidOperationException($"No se puede retirar «{ing.Nombre}» de «{nombreProducto}» porque está configurado como ingrediente obligatorio en su receta.");
        }
    }
}
