using System.Globalization;
using System.Text.RegularExpressions;

namespace ControlOperativo.Application.Abstractions;

public sealed record PresentacionItemResumen(
    string ProductoId,
    string NombreCompleto,
    string PresentacionNombre,
    int Orden,
    string Unidad,
    string Codigo,
    string CodigoBarras,
    decimal PrecioVenta,
    decimal CostoUnitario,
    decimal StockMinimo,
    decimal Existencia,
    bool Activo,
    bool Vendible,
    bool TieneRecetaActiva,
    DateTime? FotoActualizadaAt);

public sealed record SubgrupoResumen(
    string Id,
    string Nombre,
    string Categoria,
    int Orden,
    bool Activo,
    string? FotoProductoId,
    DateTime? FotoActualizadaAt,
    int CantidadSubgruposDirectos,
    int CantidadProductosDirectos,
    int TotalProductosRecursivo,
    decimal PrecioMinimo,
    decimal PrecioMaximo);

public sealed record ProductoGrupoResumen(
    string Id,
    string Nombre,
    string Categoria,
    string Tipo,
    bool RequiereCocina,
    int? TiempoEstimadoMinutos,
    bool Activo,
    string? FotoProductoId,
    DateTime? FotoActualizadaAt,
    decimal PrecioMinimo,
    decimal PrecioMaximo,
    IReadOnlyList<PresentacionItemResumen> Presentaciones,
    string? GrupoPadreId = null,
    string? GrupoPadreNombre = null,
    int Orden = 0,
    int Nivel = 1,
    string RutaJerarquia = "",
    int TotalProductosRecursivo = 0,
    IReadOnlyList<SubgrupoResumen>? Subgrupos = null);

public sealed record ProductoSinGrupoOpcion(
    string Id,
    string Nombre,
    string Categoria,
    string Tipo,
    string Unidad,
    string Codigo,
    decimal PrecioVenta,
    decimal Existencia,
    bool Activo,
    DateTime? FotoActualizadaAt,
    string? GrupoIdActual = null,
    string? GrupoNombreActual = null);

public sealed record SugerenciaUnificacion(
    string NombreSugerido,
    string Categoria,
    string Tipo,
    IReadOnlyList<ProductoSinGrupoOpcion> Productos);

public sealed record NuevaPresentacionEntrada(
    string PresentacionNombre,
    decimal PrecioVenta,
    string Unidad,
    string Codigo,
    string CodigoBarras,
    decimal CostoUnitario,
    decimal StockMinimo,
    string? ProveedorId,
    bool Vendible,
    bool Activo,
    int Orden,
    decimal Rendimiento = 1m,
    string ModoConsumo = "venta",
    bool RecetaActiva = false,
    IReadOnlyList<IngredienteRecetaEntrada>? Ingredientes = null);

public sealed record CrearProductoConPresentacionesDatos(
    string Nombre,
    string Categoria,
    string Tipo,
    bool RequiereCocina,
    int? TiempoEstimadoMinutos,
    bool Activo,
    IReadOnlyList<NuevaPresentacionEntrada> Presentaciones);

public sealed record ActualizarGrupoDatos(
    string Nombre,
    string Categoria,
    string Tipo,
    bool RequiereCocina,
    int? TiempoEstimadoMinutos,
    bool Activo,
    string? FotoProductoId,
    string? GrupoPadreId = null,
    int? Orden = null,
    bool ActualizarPadre = false);

public sealed record UnificarPresentacionEntrada(
    string ProductoId,
    string PresentacionNombre,
    int Orden);

public sealed record UnificarSubgrupoEntrada(
    string GrupoId,
    int Orden);

public sealed record UnificarProductosDatos(
    string NombrePrincipal,
    string Categoria,
    string Tipo,
    bool RequiereCocina,
    int? TiempoEstimadoMinutos,
    string? FotoProductoId,
    IReadOnlyList<UnificarPresentacionEntrada> Presentaciones,
    IReadOnlyList<UnificarSubgrupoEntrada>? Subgrupos = null,
    string? GrupoPadreId = null,
    int Orden = 0);

public static partial class ReglasPresentaciones
{
    public static readonly string[] UnidadesValidas =
    [
        "Unidad", "Libra", "Kilogramo", "Litro", "Galón", "Caja", "Paquete", "Docena",
        "Otro", "Por confirmar", "oz", "ml", "g", "cucharada", "bolsa", "bolsa 15 g",
        "bolsas 15 g", "porción", "pizca"
    ];

    public static string LimpiarTexto(string? value) =>
        string.Join(' ', (value ?? "").Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries));

    public static string NormalizarMayusculas(string? value) =>
        LimpiarTexto(value).ToUpperInvariant();

    public static string FormatearNombreCompleto(string nombrePrincipal, string presentacion)
    {
        var baseName = NormalizarMayusculas(nombrePrincipal);
        var pres = NormalizarMayusculas(presentacion);
        if (baseName.Length == 0 || pres.Length == 0)
            throw new InvalidOperationException("El nombre principal y el nombre de presentación son obligatorios.");
        return $"{baseName} · {pres}";
    }

    public static string ValidarNombrePrincipal(string? nombre)
    {
        var clean = NormalizarMayusculas(nombre);
        if (clean.Length is 0 or > 120)
            throw new InvalidOperationException("El nombre del producto principal debe tener entre 1 y 120 caracteres.");
        return clean;
    }

    public static string ValidarNombrePresentacion(string? presentacion)
    {
        var clean = NormalizarMayusculas(presentacion);
        if (clean.Length is 0 or > 60)
            throw new InvalidOperationException("El nombre de la presentación debe tener entre 1 y 60 caracteres.");
        return clean;
    }

    public static string ValidarNombrePresentacionOpcional(string? presentacion)
    {
        var clean = NormalizarMayusculas(presentacion);
        if (clean.Length > 60)
            throw new InvalidOperationException("La etiqueta de presentación debe tener hasta 60 caracteres.");
        return clean;
    }

    public static void ValidarPresentacionesUnicasOpcionales(IEnumerable<string?> nombresPresentacion)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in nombresPresentacion)
        {
            var normalized = ValidarNombrePresentacionOpcional(raw);
            if (normalized.Length == 0) continue;
            if (!seen.Add(normalized))
                throw new InvalidOperationException($"La presentación «{normalized}» está repetida.");
        }
    }

    public static void ValidarSinCiclosGrupo(
        string grupoId,
        string? nuevoPadreId,
        IReadOnlyDictionary<string, string?> padresPorGrupo)
    {
        if (string.IsNullOrWhiteSpace(nuevoPadreId)) return;
        if (string.Equals(grupoId, nuevoPadreId, StringComparison.Ordinal))
            throw new InvalidOperationException("Una agrupación no puede asignarse a sí misma como agrupador padre.");

        var visited = new HashSet<string>(StringComparer.Ordinal) { grupoId };
        var cursor = nuevoPadreId;
        while (!string.IsNullOrWhiteSpace(cursor))
        {
            if (!visited.Add(cursor))
                throw new InvalidOperationException("No se puede asignar ese agrupador padre porque generaría una referencia circular.");
            padresPorGrupo.TryGetValue(cursor, out cursor);
        }
    }

    public static HashSet<string> ObtenerDescendientesGrupo(
        string grupoId,
        IReadOnlyDictionary<string, string?> padresPorGrupo)
    {
        var childrenByParent = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var (id, padreId) in padresPorGrupo)
        {
            if (string.IsNullOrWhiteSpace(padreId)) continue;
            if (!childrenByParent.TryGetValue(padreId, out var list))
            {
                list = [];
                childrenByParent[padreId] = list;
            }
            list.Add(id);
        }

        var descendants = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>();
        queue.Enqueue(grupoId);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!childrenByParent.TryGetValue(current, out var kids)) continue;
            foreach (var kid in kids)
            {
                if (string.Equals(kid, grupoId, StringComparison.Ordinal)) continue;
                if (descendants.Add(kid))
                    queue.Enqueue(kid);
            }
        }
        return descendants;
    }

    public static (int Nivel, string Ruta, IReadOnlyList<(string Id, string Nombre)> Ancestros) CalcularJerarquiaGrupo(
        string grupoId,
        IReadOnlyDictionary<string, (string Nombre, string? PadreId)> grupos)
    {
        if (!grupos.TryGetValue(grupoId, out var current))
            return (1, "", []);

        var chain = new List<(string Id, string Nombre)>();
        var visited = new HashSet<string>(StringComparer.Ordinal) { grupoId };
        var cursor = current.PadreId;
        while (!string.IsNullOrWhiteSpace(cursor) && grupos.TryGetValue(cursor, out var parent) && visited.Add(cursor))
        {
            chain.Add((cursor, parent.Nombre));
            cursor = parent.PadreId;
        }
        chain.Reverse();
        var ruta = chain.Count == 0
            ? current.Nombre
            : string.Join(" › ", chain.Select(x => x.Nombre).Append(current.Nombre));
        return (chain.Count + 1, ruta, chain);
    }

    public static string ValidarUnidad(string? unidad)
    {
        var clean = LimpiarTexto(unidad);
        var match = UnidadesValidas.FirstOrDefault(u => string.Equals(u, clean, StringComparison.OrdinalIgnoreCase));
        return match is null
            ? throw new InvalidOperationException("Selecciona una unidad de medida válida.")
            : match.ToUpperInvariant();
    }

    public static string ValidarTipo(string? tipo) => (tipo ?? "").Trim() switch
    {
        "NoTransformado" => "NoTransformado",
        "Transformado" => "Transformado",
        "Insumo" => "Insumo",
        _ => throw new InvalidOperationException("Selecciona un tipo de producto válido.")
    };

    public static void ValidarPresentacionesUnicas(IEnumerable<string> nombresPresentacion)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in nombresPresentacion)
        {
            var normalized = ValidarNombrePresentacion(raw);
            if (!seen.Add(normalized))
                throw new InvalidOperationException($"La presentación «{normalized}» está repetida.");
        }
    }

    public static void ValidarPreciosYCantidades(string tipo, decimal precioVenta, decimal costoUnitario, decimal stockMinimo, bool vendible)
    {
        if (precioVenta < 0m || decimal.Round(precioVenta, 2) != precioVenta)
            throw new InvalidOperationException("El precio de venta debe ser mayor o igual a cero con hasta dos decimales.");
        if (costoUnitario < 0m || decimal.Round(costoUnitario, 4) != costoUnitario)
            throw new InvalidOperationException("El costo unitario debe ser positivo o cero.");
        if (stockMinimo < 0m || decimal.Round(stockMinimo, 3) != stockMinimo)
            throw new InvalidOperationException("El stock mínimo debe ser positivo o cero.");
        if (tipo != "Insumo" && vendible && precioVenta <= 0m)
            throw new InvalidOperationException("Asigna un precio de venta mayor a cero para cada presentación visible en caja.");
    }

    public static string FormatearRangoPrecio(decimal min, decimal max)
    {
        var inv = CultureInfo.InvariantCulture;
        return min == max
            ? string.Format(inv, "Q {0:N2}", min)
            : string.Format(inv, "Q {0:N2} – Q {1:N2}", min, max);
    }

    public static bool IntentarExtraerPresentacion(string? nombre, out string nombreBase, out string presentacion, out decimal ordenTamano)
    {
        nombreBase = "";
        presentacion = "";
        ordenTamano = 0m;
        var upper = NormalizarMayusculas(nombre);
        if (upper.Length < 5) return false;

        var mNum = SufijoNumericoUnidadRegex().Match(upper);
        if (mNum.Success)
        {
            var baseClean = LimpiarTexto(mNum.Groups["base"].Value.Trim(' ', '-', '·', '–', '—', '/', '.', ','));
            var numRaw = mNum.Groups["num"].Value.Replace(',', '.');
            if (baseClean.Length >= 3 && decimal.TryParse(numRaw, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var val) && val > 0m)
            {
                var unitRaw = mNum.Groups["unit"].Value;
                var unitNorm = unitRaw switch
                {
                    "OZ" or "ONZ" or "ONZA" or "ONZAS" => val == 1m ? "ONZA" : "ONZAS",
                    "L" or "LT" or "LTS" or "LITRO" or "LITROS" => val == 1m ? "LITRO" : "LITROS",
                    "GAL" or "GALON" or "GALONES" => val == 1m ? "GALÓN" : "GALONES",
                    "G" or "GR" or "GRS" or "GRAMO" or "GRAMOS" => "G",
                    "KG" or "KGS" => "KG",
                    "LB" or "LBS" or "LIBRA" or "LIBRAS" => val == 1m ? "LIBRA" : "LIBRAS",
                    "PZ" or "PZA" or "PZAS" or "PIEZA" or "PIEZAS" => val == 1m ? "PIEZA" : "PIEZAS",
                    "UND" or "UNID" or "UNIDAD" or "UNIDADES" => val == 1m ? "UNIDAD" : "UNIDADES",
                    _ => unitRaw
                };
                nombreBase = baseClean;
                presentacion = $"{numRaw} {unitNorm}";
                ordenTamano = val;
                return true;
            }
        }

        var mWord = SufijoPalabraTamanoRegex().Match(upper);
        if (mWord.Success)
        {
            var baseClean = LimpiarTexto(mWord.Groups["base"].Value.Trim(' ', '-', '·', '–', '—', '/', '.', ','));
            if (baseClean.Length >= 3)
            {
                var word = mWord.Groups["size"].Value.TrimEnd('.');
                var (presNorm, ord) = word switch
                {
                    "MINI" => ("MINI", 1m),
                    "PERSONAL" => ("PERSONAL", 2m),
                    "INDIVIDUAL" => ("INDIVIDUAL", 2m),
                    var w when w.StartsWith("PEQ", StringComparison.Ordinal) => ("PEQUEÑO", 3m),
                    var w when w.StartsWith("CHIC", StringComparison.Ordinal) => ("CHICO", 3m),
                    var w when w.StartsWith("MED", StringComparison.Ordinal) => ("MEDIANO", 4m),
                    var w when w.StartsWith("GRD", StringComparison.Ordinal) || w == "GRANDE" => ("GRANDE", 5m),
                    var w when w.StartsWith("EXTRA", StringComparison.Ordinal) => ("EXTRA GRANDE", 6m),
                    "JUMBO" => ("JUMBO", 6m),
                    "DOBLE" => ("DOBLE", 7m),
                    "TRIPLE" => ("TRIPLE", 8m),
                    "FAMILIAR" => ("FAMILIAR", 9m),
                    _ => (word, 50m)
                };
                nombreBase = baseClean;
                presentacion = presNorm;
                ordenTamano = ord;
                return true;
            }
        }

        return false;
    }

    [GeneratedRegex(@"^(?<base>.+?)(?:\s*[\-·–—/]\s*|\s+)\(?(?<num>\d+(?:[.,]\d+)?)\s*(?<unit>OZ|ONZ|ONZAS?|ML|CC|LTS?|LITROS?|L|GAL(?:ON(?:ES)?)?|GRS?|GRAMOS?|G|KGS?|LBS?|LIBRAS?|PZAS?|PZ|PIEZAS?|UND|UNID(?:AD(?:ES)?)?)\.?\s*\)?$", RegexOptions.CultureInvariant)]
    private static partial Regex SufijoNumericoUnidadRegex();

    [GeneratedRegex(@"^(?<base>.+?)(?:\s*[\-·–—/]\s*|\s+)\(?(?<size>EXTRA\s*GRANDE|EXTRAGRANDE|PEQUE[ÑN][OA]|PEQ\.?|CHIC[OA]|MEDIAN[OA]|MED\.?|GRANDE|GRD\.?|JUMBO|FAMILIAR|PERSONAL|INDIVIDUAL|MINI|DOBLE|TRIPLE)\)?$", RegexOptions.CultureInvariant)]
    private static partial Regex SufijoPalabraTamanoRegex();
}

public interface IPresentacionesRepository
{
    Task<IReadOnlyList<ProductoGrupoResumen>> ListarGruposAsync(string sucursalId, string consulta, CancellationToken ct);
    Task<ProductoGrupoResumen?> ObtenerGrupoAsync(string grupoId, string sucursalId, CancellationToken ct);
    Task<IReadOnlyList<ProductoSinGrupoOpcion>> ListarCandidatosUnificacionAsync(string sucursalId, string consulta, CancellationToken ct);
    Task<IReadOnlyList<ProductoSinGrupoOpcion>> ListarProductosParaAsociarAsync(string sucursalId, string? excluirGrupoId, string consulta, CancellationToken ct);
    Task<IReadOnlyList<SugerenciaUnificacion>> SugerirUnificacionesAsync(string sucursalId, CancellationToken ct);
    Task<string> CrearConPresentacionesAsync(CrearProductoConPresentacionesDatos datos, string uid, string username, string role, string? branch, string? ip, CancellationToken ct);
    Task<bool> ActualizarGrupoAsync(string grupoId, ActualizarGrupoDatos datos, string uid, string username, string role, string? branch, string? ip, CancellationToken ct);
    Task<string> AgregarPresentacionAsync(string grupoId, NuevaPresentacionEntrada entrada, string? copiarRecetaDeProductoId, string uid, string username, string role, string? branch, string? ip, CancellationToken ct);
    Task<bool> ReordenarPresentacionesAsync(string grupoId, IReadOnlyList<string> productoIdsOrdenados, string uid, string username, string role, string? branch, string? ip, CancellationToken ct);
    Task<string> UnificarExistentesAsync(UnificarProductosDatos datos, string uid, string username, string role, string? branch, string? ip, CancellationToken ct);
    Task<bool> DesvincularPresentacionAsync(string grupoId, string productoId, string uid, string username, string role, string? branch, string? ip, CancellationToken ct);
    Task<bool> MoverGrupoAsync(string grupoId, string? nuevoGrupoPadreId, int? orden, string uid, string username, string role, string? branch, string? ip, CancellationToken ct);
    Task<bool> ReordenarSubgruposAsync(string grupoPadreId, IReadOnlyList<string> subgrupoIdsOrdenados, string uid, string username, string role, string? branch, string? ip, CancellationToken ct);
    Task<bool> AsociarSubgruposAsync(string grupoPadreId, IReadOnlyList<string> subgrupoIds, string uid, string username, string role, string? branch, string? ip, CancellationToken ct);
    Task<bool> AsociarProductosExistentesAsync(string grupoId, IReadOnlyList<UnificarPresentacionEntrada> productos, string uid, string username, string role, string? branch, string? ip, CancellationToken ct);
    Task<bool> MoverProductoAGrupoAsync(string productoId, string? nuevoGrupoId, string? presentacionNombre, string uid, string username, string role, string? branch, string? ip, CancellationToken ct);
    Task<bool> DesagruparGrupoCompletoAsync(string grupoId, string uid, string username, string role, string? branch, string? ip, CancellationToken ct);
}

public sealed class GestionarPresentaciones(IPresentacionesRepository repo)
{
    public Task<IReadOnlyList<ProductoGrupoResumen>> ListarGruposAsync(string sucursalId, string consulta, CancellationToken ct) =>
        repo.ListarGruposAsync(sucursalId, consulta, ct);

    public Task<ProductoGrupoResumen?> ObtenerGrupoAsync(string grupoId, string sucursalId, CancellationToken ct) =>
        repo.ObtenerGrupoAsync(grupoId, sucursalId, ct);

    public Task<IReadOnlyList<ProductoSinGrupoOpcion>> ListarCandidatosUnificacionAsync(string sucursalId, string consulta, CancellationToken ct) =>
        repo.ListarCandidatosUnificacionAsync(sucursalId, consulta, ct);

    public Task<IReadOnlyList<ProductoSinGrupoOpcion>> ListarProductosParaAsociarAsync(string sucursalId, string? excluirGrupoId, string consulta, CancellationToken ct) =>
        repo.ListarProductosParaAsociarAsync(sucursalId, excluirGrupoId, consulta, ct);

    public Task<IReadOnlyList<SugerenciaUnificacion>> SugerirUnificacionesAsync(string sucursalId, CancellationToken ct) =>
        repo.SugerirUnificacionesAsync(sucursalId, ct);

    public Task<string> CrearConPresentacionesAsync(CrearProductoConPresentacionesDatos datos, string uid, string username, string role, string? branch, string? ip, CancellationToken ct) =>
        repo.CrearConPresentacionesAsync(datos, uid, username, role, branch, ip, ct);

    public Task<bool> ActualizarGrupoAsync(string grupoId, ActualizarGrupoDatos datos, string uid, string username, string role, string? branch, string? ip, CancellationToken ct) =>
        repo.ActualizarGrupoAsync(grupoId, datos, uid, username, role, branch, ip, ct);

    public Task<string> AgregarPresentacionAsync(string grupoId, NuevaPresentacionEntrada entrada, string? copiarRecetaDeProductoId, string uid, string username, string role, string? branch, string? ip, CancellationToken ct) =>
        repo.AgregarPresentacionAsync(grupoId, entrada, copiarRecetaDeProductoId, uid, username, role, branch, ip, ct);

    public Task<bool> ReordenarPresentacionesAsync(string grupoId, IReadOnlyList<string> productoIdsOrdenados, string uid, string username, string role, string? branch, string? ip, CancellationToken ct) =>
        repo.ReordenarPresentacionesAsync(grupoId, productoIdsOrdenados, uid, username, role, branch, ip, ct);

    public Task<string> UnificarExistentesAsync(UnificarProductosDatos datos, string uid, string username, string role, string? branch, string? ip, CancellationToken ct) =>
        repo.UnificarExistentesAsync(datos, uid, username, role, branch, ip, ct);

    public Task<bool> DesvincularPresentacionAsync(string grupoId, string productoId, string uid, string username, string role, string? branch, string? ip, CancellationToken ct) =>
        repo.DesvincularPresentacionAsync(grupoId, productoId, uid, username, role, branch, ip, ct);

    public Task<bool> MoverGrupoAsync(string grupoId, string? nuevoGrupoPadreId, int? orden, string uid, string username, string role, string? branch, string? ip, CancellationToken ct) =>
        repo.MoverGrupoAsync(grupoId, nuevoGrupoPadreId, orden, uid, username, role, branch, ip, ct);

    public Task<bool> ReordenarSubgruposAsync(string grupoPadreId, IReadOnlyList<string> subgrupoIdsOrdenados, string uid, string username, string role, string? branch, string? ip, CancellationToken ct) =>
        repo.ReordenarSubgruposAsync(grupoPadreId, subgrupoIdsOrdenados, uid, username, role, branch, ip, ct);

    public Task<bool> AsociarSubgruposAsync(string grupoPadreId, IReadOnlyList<string> subgrupoIds, string uid, string username, string role, string? branch, string? ip, CancellationToken ct) =>
        repo.AsociarSubgruposAsync(grupoPadreId, subgrupoIds, uid, username, role, branch, ip, ct);

    public Task<bool> AsociarProductosExistentesAsync(string grupoId, IReadOnlyList<UnificarPresentacionEntrada> productos, string uid, string username, string role, string? branch, string? ip, CancellationToken ct) =>
        repo.AsociarProductosExistentesAsync(grupoId, productos, uid, username, role, branch, ip, ct);

    public Task<bool> MoverProductoAGrupoAsync(string productoId, string? nuevoGrupoId, string? presentacionNombre, string uid, string username, string role, string? branch, string? ip, CancellationToken ct) =>
        repo.MoverProductoAGrupoAsync(productoId, nuevoGrupoId, presentacionNombre, uid, username, role, branch, ip, ct);

    public Task<bool> DesagruparGrupoCompletoAsync(string grupoId, string uid, string username, string role, string? branch, string? ip, CancellationToken ct) =>
        repo.DesagruparGrupoCompletoAsync(grupoId, uid, username, role, branch, ip, ct);
}
