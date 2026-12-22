namespace ControlOperativo.Application.Abstractions;

public sealed record ProductoAjusteOpcion(
    string Id,
    string Nombre,
    string Codigo,
    string CodigoBarras,
    string Unidad,
    string Categoria,
    string Tipo,
    decimal Existencia,
    decimal StockMinimo,
    bool TieneTomaAbierta,
    bool RecetaConsumoVenta);

public sealed record RegistrarAjusteDatos(
    string SucursalId,
    string ProductoId,
    string TipoMovimiento,
    decimal Cantidad,
    string Observacion,
    string OperacionId);

public sealed record ResultadoAjusteInventario(
    string MovimientoId,
    bool Duplicado,
    string ProductoNombre,
    string Unidad,
    string TipoMovimiento,
    decimal Cantidad,
    decimal ExistenciaAnterior,
    decimal ExistenciaPosterior);

public sealed record FiltroHistorialAjustes(
    DateOnly Desde,
    DateOnly Hasta,
    string SucursalId,
    string TipoMovimiento,
    string Consulta,
    int Pagina = 1,
    int TamanoPagina = ReglasAjusteInventario.TamanoPaginaPorDefecto,
    string OrdenarPor = "fecha",
    string Direccion = "desc");

public sealed record AjusteHistorialFila(
    string Id,
    DateTime FechaHora,
    string SucursalId,
    string SucursalNombre,
    string ProductoId,
    string ProductoNombre,
    string Codigo,
    string Unidad,
    decimal Cantidad,
    decimal? ExistenciaAnterior,
    decimal? ExistenciaPosterior,
    string Referencia,
    string Observacion,
    string UsuarioResponsable);

public sealed record HistorialAjustesResultado(
    IReadOnlyList<AjusteHistorialFila> Filas,
    int TotalRegistros,
    int Pagina,
    int TamanoPagina,
    int TotalEntradas,
    int TotalSalidas,
    string OrdenarPor = "fecha",
    string Direccion = "desc");

public interface IAjustesInventarioRepository
{
    Task<IReadOnlyList<SucursalOpcion>> SucursalesActivasAsync(CancellationToken ct);
    Task<IReadOnlyList<ProductoAjusteOpcion>> BuscarProductosAsync(string sucursalId, string consulta, ActorInventario actor, CancellationToken ct);
    Task<ResultadoAjusteInventario> RegistrarAsync(RegistrarAjusteDatos datos, ActorInventario actor, CancellationToken ct);
    Task<HistorialAjustesResultado> ConsultarHistorialAsync(FiltroHistorialAjustes filtro, ActorInventario actor, CancellationToken ct);
}

public static class ReglasAjusteInventario
{
    public const decimal MaxCantidad = 99999999999.999m;
    public const int TamanoPaginaPorDefecto = 10;
    public static readonly int[] TamanosPaginaPermitidos = [10, 25, 50, 100];

    public static void AutorizarConsulta(string sucursalId, ActorInventario actor)
    {
        if (string.IsNullOrWhiteSpace(actor.Uid) || actor.Rol is not ("superadmin" or "admin"))
            throw new UnauthorizedAccessException("No tienes permiso para consultar ajustes de inventario.");
        if (string.IsNullOrWhiteSpace(sucursalId))
            throw new UnauthorizedAccessException("Sucursal no autorizada.");
        if (actor.Rol == "admin" && (sucursalId == "all" || actor.SucursalId != sucursalId))
            throw new UnauthorizedAccessException("Solo puedes consultar ajustes de tu sucursal.");
    }

    public static void AutorizarRegistro(string sucursalId, ActorInventario actor)
    {
        if (string.IsNullOrWhiteSpace(actor.Uid) || actor.Rol is not ("superadmin" or "admin"))
            throw new UnauthorizedAccessException("No tienes permiso para registrar ajustes de inventario.");
        if (string.IsNullOrWhiteSpace(sucursalId) || sucursalId == "all")
            throw new InvalidOperationException("Selecciona una sucursal específica para registrar el ajuste.");
        if (actor.Rol == "admin" && actor.SucursalId != sucursalId)
            throw new UnauthorizedAccessException("Solo puedes registrar ajustes en tu sucursal.");
    }

    public static decimal CalcularDelta(string? tipoMovimiento, decimal cantidad)
    {
        var tipo = (tipoMovimiento ?? "").Trim();
        if (tipo is not ("Entrada" or "Salida"))
            throw new InvalidOperationException("Selecciona un tipo de movimiento válido: Entrada o Salida.");
        if (cantidad <= 0 || cantidad > MaxCantidad || decimal.Round(cantidad, 3) != cantidad)
            throw new InvalidOperationException("Ingresa una cantidad mayor a cero con hasta tres decimales.");
        return tipo == "Entrada" ? cantidad : -cantidad;
    }

    public static decimal CalcularExistenciaPosterior(decimal existenciaActual, decimal delta)
    {
        var resultante = existenciaActual + delta;
        if (resultante < 0)
            throw new InvalidOperationException("La salida excede la existencia actual. No se permiten existencias negativas.");
        if (resultante > MaxCantidad)
            throw new InvalidOperationException("La existencia resultante excede el límite permitido.");
        return resultante;
    }

    public static string ValidarObservacion(string? observacion)
    {
        var clean = (observacion ?? "").Trim();
        if (clean.Length is < 1 or > 300)
            throw new InvalidOperationException("Indica un motivo u observación de entre 1 y 300 caracteres.");
        return clean;
    }

    public static string ValidarOperacionId(string? operacionId)
    {
        var clean = (operacionId ?? "").Trim();
        if (!Guid.TryParse(clean, out var guid))
            throw new InvalidOperationException("Identificador de operación inválido. Recarga el formulario e intenta de nuevo.");
        return guid.ToString("D");
    }

    public static void ValidarRangoFechas(DateOnly desde, DateOnly hasta, DateOnly hoy)
    {
        if (desde > hasta)
            throw new InvalidOperationException("La fecha inicial no puede ser mayor que la fecha final.");
        if (hasta > hoy)
            throw new InvalidOperationException("La fecha final no puede ser futura.");
    }

    public static string NormalizarTipoFiltro(string? tipo) => (tipo ?? "").Trim() switch
    {
        "" or "todos" or "Todos" => "",
        "Entrada" or "entrada" => "Entrada",
        "Salida" or "salida" => "Salida",
        _ => throw new InvalidOperationException("Filtro de tipo de movimiento inválido.")
    };

    public static int NormalizarTamanoPagina(int tamano) =>
        TamanosPaginaPermitidos.Contains(tamano) ? tamano : TamanoPaginaPorDefecto;

    public static string NormalizarOrden(string? ordenarPor) => (ordenarPor ?? "").Trim().ToLowerInvariant() switch
    {
        "fecha" or "producto" or "sucursal" or "tipo" or "cantidad" or "anterior" or "posterior" or "responsable" =>
            ordenarPor!.Trim().ToLowerInvariant(),
        _ => "fecha"
    };

    public static string NormalizarDireccion(string? direccion) =>
        string.Equals(direccion?.Trim(), "asc", StringComparison.OrdinalIgnoreCase) ? "asc" : "desc";

    public static string FormatearOrigen(string? referencia)
    {
        var clean = (referencia ?? "").Trim();
        if (clean.StartsWith("MERMA:", StringComparison.OrdinalIgnoreCase))
            return "Merma";
        if (clean.Length == 0 || clean.StartsWith("AJUSTE:", StringComparison.OrdinalIgnoreCase))
            return "Ajuste manual";
        if (clean.StartsWith("TOMA:", StringComparison.OrdinalIgnoreCase))
            return "Toma física";
        if (Guid.TryParse(clean, out _))
            return "Reversión de compra";
        return clean;
    }
}

public sealed class GestionarAjustesInventario(IAjustesInventarioRepository repo)
{
    public Task<IReadOnlyList<SucursalOpcion>> SucursalesActivasAsync(CancellationToken ct) =>
        repo.SucursalesActivasAsync(ct);

    public Task<IReadOnlyList<ProductoAjusteOpcion>> BuscarProductosAsync(string sucursalId, string consulta, ActorInventario actor, CancellationToken ct) =>
        repo.BuscarProductosAsync(sucursalId, consulta, actor, ct);

    public Task<ResultadoAjusteInventario> RegistrarAsync(RegistrarAjusteDatos datos, ActorInventario actor, CancellationToken ct) =>
        repo.RegistrarAsync(datos, actor, ct);

    public Task<HistorialAjustesResultado> ConsultarHistorialAsync(FiltroHistorialAjustes filtro, ActorInventario actor, CancellationToken ct) =>
        repo.ConsultarHistorialAsync(filtro, actor, ct);
}
