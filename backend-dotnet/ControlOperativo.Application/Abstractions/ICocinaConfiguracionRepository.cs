using ControlOperativo.Domain.Entities;

namespace ControlOperativo.Application.Abstractions;

public sealed record CocinaImpresionConfig(
    string SucursalId,
    bool SonidoNuevaOrden = true,
    string MetodoEntrega = "Pantalla",
    string ImpresoraCocina = "",
    string ImpresoraCocinaModo = "Windows",
    string OrigenImpresion = "Pos",
    string ImpresoraVentas = "",
    string ImpresoraVentasModo = "Navegador", string TonoAlerta = "Clasico", int VolumenAlerta = 60, int IntervaloMs = 2200);

public sealed record AreaPreparacionSucursalConfig(
    string SucursalId,
    string AreaId,
    string Impresora = "",
    string ImpresoraModo = "",
    string MetodoEntrega = "",
    string OrigenImpresion = "",
    bool? SonidoNuevaOrden = null, string TonoAlerta = "Clasico", int VolumenAlerta = 60, int IntervaloMs = 2200);

public sealed record AreaPreparacionResumen(
    string Id,
    string Nombre,
    string Descripcion,
    bool EsPredeterminada,
    bool Activa,
    int Orden,
    string ImpresoraSucursal = "",
    string ImpresoraModoSucursal = "",
    string MetodoEntregaSucursal = "",
    string OrigenImpresionSucursal = "",
    bool? SonidoSucursal = null,
    int CantidadProductos = 0,
    int CantidadUsuarios = 0,
    int ComandasActivas = 0, string TonoAlerta = "Clasico", int VolumenAlerta = 60, int IntervaloMs = 2200);

public sealed record GuardarAreaPreparacionDatos(
    string? Id,
    string Nombre,
    string Descripcion,
    int Orden,
    bool Activa,
    string ImpresoraSucursal = "",
    string ImpresoraModoSucursal = "",
    string MetodoEntregaSucursal = "",
    string OrigenImpresionSucursal = "",
    bool? SonidoSucursal = null, string? TonoAlerta = null, int? VolumenAlerta = null, int? IntervaloMs = null);

public sealed record GuardarAreaSucursalDatos(
    string Impresora,
    string ImpresoraModo,
    string MetodoEntrega,
    string OrigenImpresion,
    bool? SonidoNuevaOrden, string? TonoAlerta = null, int? VolumenAlerta = null, int? IntervaloMs = null);

public sealed record ProductoImpresoraConfig(string Impresora = "", string ImpresoraModo = "");

public sealed record ProductoImpresoraSucursalConfig(
    string Impresora = "",
    string ImpresoraModo = "",
    bool UsarHerencia = false);

public sealed record DestinoImpresoraResuelto(
    string Impresora,
    string Modo,
    string Origen);

public sealed record ProductoEnrutamientoCocina(
    string Id,
    string Nombre,
    string Categoria,
    string Tipo,
    bool RequiereCocina,
    int? TiempoEstimadoMinutos,
    string AreaId,
    string AreaNombre,
    string ImpresoraGlobal,
    string ImpresoraGlobalModo,
    string ImpresoraSucursal,
    string ImpresoraSucursalModo,
    bool UsarHerenciaSucursal,
    DestinoImpresoraResuelto DestinoEfectivo);

public sealed record GuardarEnrutamientoProductoDatos(
    bool RequiereCocina,
    string? AreaPreparacionId,
    string Impresora,
    string ImpresoraModo,
    bool UsarHerencia = false);

public sealed record ImpresionComandaIngrediente(string Nombre, decimal Cantidad, string Unidad, bool Excluido);

public sealed record ImpresionComandaItem(
    string Nombre,
    decimal Cantidad,
    string Observaciones,
    IReadOnlyList<ImpresionComandaIngrediente> Ingredientes,
    string Preparacion,
    bool Cancelado = false,
    string? ProductoId = null);

public sealed record ImpresionTicketComanda(
    string ComandaId,
    long Numero,
    string Sucursal,
    string Cajero,
    string Cliente,
    string Nota,
    DateTime CreadoAt,
    IReadOnlyList<ImpresionComandaItem> Items,
    string MesaCodigo = "",
    string MesaNombre = "",
    int? NumeroEnvio = null,
    long? CuentaNumero = null,
    string AvisoMesa = "",
    string AreaId = "",
    string AreaNombre = "",
    string ModalidadPedido = "");

public sealed record LoteImpresionComanda(
    DestinoImpresoraResuelto Destino,
    ImpresionTicketComanda Ticket);

public sealed record ResultadoImpresionLote(
    string ComandaId,
    string AreaNombre,
    string Impresora,
    string Modo,
    string Origen,
    bool Ok,
    bool UsarNavegador,
    string Mensaje);

public sealed record DespachoImpresionComandasResultado(
    bool Impresa,
    bool UsarNavegador,
    string Impresora,
    string Mensaje,
    ImpresionTicketComanda? Comanda,
    IReadOnlyList<ImpresionTicketComanda> ComandasNavegador,
    IReadOnlyList<ResultadoImpresionLote> Lotes);

public sealed record ImpresionVentaItem(string Producto, decimal Cantidad, decimal PrecioUnitario, decimal Subtotal, string? ComplementoNombre = null);

public sealed record ImpresionDatosFel(
    string Nit,
    string RazonSocial,
    string NombreComercial,
    string Direccion,
    string Establecimiento,
    string Regimen);

public sealed record ImpresionTicketVenta(
    string VentaId,
    long Numero,
    string Sucursal,
    string Cajero,
    string Cliente,
    string Nit,
    string TipoComprobante,
    string FormaPago,
    decimal Total,
    decimal Recibido,
    decimal Cambio,
    DateTime CreadoAt,
    IReadOnlyList<ImpresionVentaItem> Items,
    ImpresionDatosFel? DatosFel = null,
    string MesaCodigo = "",
    string MesaNombre = "",
    decimal Subtotal = 0m,
    decimal DescuentoPorcentaje = 0m,
    decimal DescuentoMonto = 0m,
    bool EsCortesia = false,
    string DescuentoCodigo = "",
    string DescuentoNombre = "",
    string DescuentoAutorizadoPor = "",
    string ModalidadPedido = "")
{
    public string FechaComprobante => FechaOperativa.FormatearFechaHora(CreadoAt);
}

public sealed record ImpresionResultado(bool Ok, bool UsarNavegador, string Mensaje);

public interface ICocinaConfiguracionRepository
{
    Task<CocinaImpresionConfig> ObtenerAsync(string sucursalId, CancellationToken ct);
    Task GuardarCocinaAsync(string sucursalId, bool sonidoNuevaOrden, string metodoEntrega,
        string impresoraCocina, string impresoraCocinaModo, string origenImpresion, CancellationToken ct);
    Task GuardarImpresoraVentasAsync(string sucursalId, string impresoraVentas, string impresoraVentasModo, CancellationToken ct);
    Task<ImpresionTicketComanda?> ObtenerComandaParaImpresionAsync(string id, bool porVentaId, string? sucursalId, CancellationToken ct);
    Task<IReadOnlyList<ImpresionTicketComanda>> ObtenerComandasParaImpresionAsync(string id, bool porVentaId, bool porEnvioMesaId, string? sucursalId, CancellationToken ct);
    Task MarcarComandaImpresaAsync(string comandaId, string impresoraDestino, CancellationToken ct);
    Task<ImpresionTicketVenta?> ObtenerVentaParaImpresionAsync(string ventaId, string? sucursalId, CancellationToken ct);

    Task<IReadOnlyList<AreaPreparacionResumen>> ListarAreasAsync(string? sucursalId, bool soloActivas, CancellationToken ct);
    Task<AreaPreparacionResumen?> ObtenerAreaAsync(string areaId, string? sucursalId, CancellationToken ct);
    Task<AreaPreparacionResumen> GuardarAreaAsync(GuardarAreaPreparacionDatos datos, string? sucursalId, string actorUid, string username, string role, string? ip, CancellationToken ct);
    Task<bool> CambiarEstadoAreaAsync(string areaId, bool activa, string actorUid, string username, string role, string? ip, CancellationToken ct);
    Task GuardarConfigAreaSucursalAsync(string sucursalId, string areaId, GuardarAreaSucursalDatos datos, string actorUid, string username, string role, string? ip, CancellationToken ct);

    Task<IReadOnlyList<ProductoEnrutamientoCocina>> ListarEnrutamientoProductosAsync(string sucursalId, CancellationToken ct);
    Task GuardarEnrutamientoProductoAsync(string sucursalId, string productoId, GuardarEnrutamientoProductoDatos datos, string actorUid, string username, string role, string? ip, CancellationToken ct);
    Task<IReadOnlyDictionary<string, DestinoImpresoraResuelto>> ResolverDestinosImpresionProductosAsync(string sucursalId, string areaId, IEnumerable<string> productoIds, CancellationToken ct);
    Task<CocinaImpresionConfig> ObtenerConfigEfectivaAreaAsync(string sucursalId, string? areaId, CancellationToken ct);
}

public interface ITicketPrinterService
{
    bool SoportaImpresionDirectaWindows { get; }
    IReadOnlyList<string> ListarImpresorasDisponibles();
    Task<ImpresionResultado> ImprimirComandaAsync(ImpresionTicketComanda comanda, string impresora, string modo, CancellationToken ct);
    Task<ImpresionResultado> ImprimirVentaAsync(ImpresionTicketVenta venta, string impresora, string modo, CancellationToken ct);
    Task<ImpresionResultado> ImprimirPruebaAsync(string tipo, string sucursal, string impresora, string modo, CancellationToken ct);
}

public static class ReglasCocinaAreasImpresion
{
    public static readonly string[] ModosImpresoraValidos = ["Windows", "EscPosRaw", "Tcp9100", "Navegador"];
    public static readonly string[] MetodosEntregaValidos = ["Pantalla", "Impresion", "Ambos"];
    public static readonly string[] OrigenesImpresionValidos = ["Pos", "Cocina"];

    public static string NormalizarNombreArea(string? nombre)
    {
        var clean = (nombre ?? "").Trim();
        if (clean.Length < 2 || clean.Length > 80)
            throw new InvalidOperationException("El nombre del área debe tener entre 2 y 80 caracteres.");
        if (clean.Any(char.IsControl))
            throw new InvalidOperationException("El nombre del área contiene caracteres no permitidos.");
        return clean;
    }

    public static string NormalizarDescripcionArea(string? descripcion)
    {
        var clean = (descripcion ?? "").Trim();
        if (clean.Length > 240)
            throw new InvalidOperationException("La descripción del área admite hasta 240 caracteres.");
        return clean;
    }

    public static string NormalizarImpresora(string? impresora)
    {
        var clean = (impresora ?? "").Trim();
        if (clean.Length > 200)
            throw new InvalidOperationException("El nombre o dirección de la impresora admite hasta 200 caracteres.");
        return clean;
    }

    public static string NormalizarModoImpresora(string? modo, bool permitirVacio)
    {
        var clean = (modo ?? "").Trim();
        if (clean.Length == 0)
            return permitirVacio ? "" : "Windows";
        if (!ModosImpresoraValidos.Contains(clean, StringComparer.Ordinal))
            throw new InvalidOperationException("Selecciona un modo de impresión válido (Windows, EscPosRaw, Tcp9100 o Navegador).");
        return clean;
    }

    public static string NormalizarMetodoEntrega(string? metodo, bool permitirVacio)
    {
        var clean = (metodo ?? "").Trim();
        if (clean.Length == 0)
            return permitirVacio ? "" : "Pantalla";
        if (!MetodosEntregaValidos.Contains(clean, StringComparer.Ordinal))
            throw new InvalidOperationException("Selecciona un método de salida válido (Pantalla, Impresion o Ambos).");
        return clean;
    }

    public static string NormalizarOrigenImpresion(string? origen, bool permitirVacio)
    {
        var clean = (origen ?? "").Trim();
        if (clean.Length == 0)
            return permitirVacio ? "" : "Pos";
        if (!OrigenesImpresionValidos.Contains(clean, StringComparer.Ordinal))
            throw new InvalidOperationException("Selecciona un origen de impresión válido (Pos o Cocina).");
        return clean;
    }

    public static void ValidarConfiguracionImpresora(string modo, string impresora, bool esObligatoriaCuandoNoEsNavegador)
    {
        if (string.IsNullOrEmpty(modo))
        {
            if (!string.IsNullOrEmpty(impresora))
                throw new InvalidOperationException("Selecciona un modo de conexión para la impresora indicada.");
            return;
        }
        if (modo != "Navegador" && esObligatoriaCuandoNoEsNavegador && string.IsNullOrEmpty(impresora))
            throw new InvalidOperationException("Indica el nombre de la impresora o dirección IP:9100 (o elige modo Navegador).");
    }

    public static string AreaEfectivaId(string? areaId) =>
        string.IsNullOrWhiteSpace(areaId) ? AreaPreparacionConstantes.CocinaGeneralId : areaId.Trim();

    public static CocinaImpresionConfig ResolverConfigEfectivaArea(
        CocinaImpresionConfig general,
        AreaPreparacionSucursalConfig? areaConfig)
    {
        if (areaConfig is null) return general;

        var modo = !string.IsNullOrWhiteSpace(areaConfig.ImpresoraModo)
            ? areaConfig.ImpresoraModo
            : general.ImpresoraCocinaModo;
        var impresora = !string.IsNullOrWhiteSpace(areaConfig.ImpresoraModo)
            ? (areaConfig.ImpresoraModo == "Navegador" ? "" : areaConfig.Impresora)
            : (!string.IsNullOrWhiteSpace(areaConfig.Impresora) ? areaConfig.Impresora : general.ImpresoraCocina);

        return general with
        {
            TonoAlerta = areaConfig.TonoAlerta,
            VolumenAlerta = areaConfig.VolumenAlerta,
            IntervaloMs = areaConfig.IntervaloMs,
            SonidoNuevaOrden = areaConfig.SonidoNuevaOrden ?? general.SonidoNuevaOrden,
            MetodoEntrega = !string.IsNullOrWhiteSpace(areaConfig.MetodoEntrega) ? areaConfig.MetodoEntrega : general.MetodoEntrega,
            OrigenImpresion = !string.IsNullOrWhiteSpace(areaConfig.OrigenImpresion) ? areaConfig.OrigenImpresion : general.OrigenImpresion,
            ImpresoraCocina = impresora,
            ImpresoraCocinaModo = modo
        };
    }

    /// <summary>
    /// Resuelve la impresora destino para un producto siguiendo precedencia determinista:
    /// 1) Configuración individual por producto en la sucursal (salvo que marque herencia explícita)
    /// 2) Configuración individual global del producto (si la sucursal no marcó herencia explícita)
    /// 3) Configuración de impresora del área de preparación en la sucursal
    /// 4) Impresora general de comandas de la sucursal
    /// </summary>
    public static DestinoImpresoraResuelto ResolverDestinoImpresoraItem(
        CocinaImpresionConfig general,
        AreaPreparacionSucursalConfig? areaSucursal,
        ProductoImpresoraConfig? prodGlobal,
        ProductoImpresoraSucursalConfig? prodSucursal)
    {
        if (prodSucursal is not null && !prodSucursal.UsarHerencia)
        {
            if (prodSucursal.ImpresoraModo == "Navegador")
                return new DestinoImpresoraResuelto("", "Navegador", "ProductoSucursal");
            if (!string.IsNullOrWhiteSpace(prodSucursal.Impresora))
            {
                var mode = !string.IsNullOrWhiteSpace(prodSucursal.ImpresoraModo)
                    ? prodSucursal.ImpresoraModo
                    : (general.ImpresoraCocinaModo == "Navegador" ? "Windows" : general.ImpresoraCocinaModo);
                return new DestinoImpresoraResuelto(prodSucursal.Impresora.Trim(), mode, "ProductoSucursal");
            }
        }

        var skipGlobal = prodSucursal?.UsarHerencia == true;
        if (!skipGlobal && prodGlobal is not null)
        {
            if (prodGlobal.ImpresoraModo == "Navegador")
                return new DestinoImpresoraResuelto("", "Navegador", "ProductoGlobal");
            if (!string.IsNullOrWhiteSpace(prodGlobal.Impresora))
            {
                var mode = !string.IsNullOrWhiteSpace(prodGlobal.ImpresoraModo)
                    ? prodGlobal.ImpresoraModo
                    : (general.ImpresoraCocinaModo == "Navegador" ? "Windows" : general.ImpresoraCocinaModo);
                return new DestinoImpresoraResuelto(prodGlobal.Impresora.Trim(), mode, "ProductoGlobal");
            }
        }

        if (areaSucursal is not null)
        {
            if (areaSucursal.ImpresoraModo == "Navegador")
                return new DestinoImpresoraResuelto("", "Navegador", "Area");
            if (!string.IsNullOrWhiteSpace(areaSucursal.Impresora))
            {
                var mode = !string.IsNullOrWhiteSpace(areaSucursal.ImpresoraModo)
                    ? areaSucursal.ImpresoraModo
                    : (general.ImpresoraCocinaModo == "Navegador" ? "Windows" : general.ImpresoraCocinaModo);
                return new DestinoImpresoraResuelto(areaSucursal.Impresora.Trim(), mode, "Area");
            }
        }

        var generalMode = string.IsNullOrWhiteSpace(general.ImpresoraCocinaModo) ? "Windows" : general.ImpresoraCocinaModo;
        var generalPrinter = generalMode == "Navegador" ? "" : (general.ImpresoraCocina ?? "").Trim();
        return new DestinoImpresoraResuelto(generalPrinter, generalMode, "General");
    }

    public static IReadOnlyList<LoteImpresionComanda> AgruparComandaPorImpresora(
        ImpresionTicketComanda comanda,
        Func<ImpresionComandaItem, DestinoImpresoraResuelto> resolver)
    {
        var order = new List<string>();
        var buckets = new Dictionary<string, (DestinoImpresoraResuelto Destino, List<ImpresionComandaItem> Items)>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in comanda.Items)
        {
            var dest = resolver(item);
            var normalizedPrinter = dest.Modo == "Navegador" ? "" : dest.Impresora.Trim();
            var normalizedMode = string.IsNullOrWhiteSpace(dest.Modo) ? "Navegador" : dest.Modo.Trim();
            var key = $"{normalizedMode}||{normalizedPrinter}";
            if (!buckets.TryGetValue(key, out var bucket))
            {
                bucket = (dest with { Impresora = normalizedPrinter, Modo = normalizedMode }, []);
                buckets[key] = bucket;
                order.Add(key);
            }
            bucket.Items.Add(item);
        }

        return order.Select(k =>
        {
            var b = buckets[k];
            return new LoteImpresionComanda(b.Destino, comanda with { Items = b.Items });
        }).ToArray();
    }

    public static string? ResumirEstadoComandasEnvio(IReadOnlyList<string> estados)
    {
        if (estados.Count == 0) return null;
        if (estados.Count == 1) return estados[0];
        if (estados.Any(e => e == "En proceso")) return "En proceso";
        if (estados.Any(e => e == "Pendiente")) return "Pendiente";
        if (estados.Any(e => e == "Listo para entregar")) return "Listo para entregar";
        if (estados.All(e => e is "Entregada" or "Completado" or "Cancelado"))
            return estados.Any(e => e == "Entregada") ? "Entregada"
                : estados.Any(e => e == "Completado") ? "Completado" : "Cancelado";
        return "Completado";
    }
}

public sealed class DespacharImpresionComandas(
    ICocinaConfiguracionRepository cocinaConfig,
    ITicketPrinterService printerService)
{
    public async Task<DespachoImpresionComandasResultado?> ImprimirDeVentaAsync(
        string ventaId, string sucursalId, bool soloSiAutoDesdePos, CancellationToken ct)
    {
        var comandas = await cocinaConfig.ObtenerComandasParaImpresionAsync(ventaId, porVentaId: true, porEnvioMesaId: false, sucursalId, ct);
        if (comandas.Count == 0) return null;
        return await DespacharComandasAsync(comandas, sucursalId, soloSiAutoDesdePos, impresoraOverride: null, modoOverride: null, soloMarcar: false, ct);
    }

    public async Task<DespachoImpresionComandasResultado?> ImprimirDeEnvioMesaAsync(
        string envioMesaId, string sucursalId, bool soloSiAutoDesdePos, CancellationToken ct)
    {
        var comandas = await cocinaConfig.ObtenerComandasParaImpresionAsync(envioMesaId, porVentaId: false, porEnvioMesaId: true, sucursalId, ct);
        if (comandas.Count == 0) return null;
        return await DespacharComandasAsync(comandas, sucursalId, soloSiAutoDesdePos, impresoraOverride: null, modoOverride: null, soloMarcar: false, ct);
    }

    public async Task<DespachoImpresionComandasResultado?> ImprimirComandaAsync(
        string comandaId, string sucursalId, string? impresoraOverride, string? modoOverride, bool soloMarcar, CancellationToken ct)
    {
        var comanda = await cocinaConfig.ObtenerComandaParaImpresionAsync(comandaId, porVentaId: false, sucursalId, ct);
        if (comanda is null) return null;
        return await DespacharComandasAsync([comanda], sucursalId, soloSiAutoDesdePos: false, impresoraOverride, modoOverride, soloMarcar, ct);
    }

    private async Task<DespachoImpresionComandasResultado?> DespacharComandasAsync(
        IReadOnlyList<ImpresionTicketComanda> comandas,
        string sucursalId,
        bool soloSiAutoDesdePos,
        string? impresoraOverride,
        string? modoOverride,
        bool soloMarcar,
        CancellationToken ct)
    {
        var lotesResultados = new List<ResultadoImpresionLote>();
        var browserTickets = new List<ImpresionTicketComanda>();
        var printedDestinationsAll = new List<string>();
        var errors = new List<string>();
        var anyAttempted = false;

        foreach (var comanda in comandas)
        {
            var areaId = ReglasCocinaAreasImpresion.AreaEfectivaId(comanda.AreaId);
            var areaName = string.IsNullOrWhiteSpace(comanda.AreaNombre) ? AreaPreparacionConstantes.CocinaGeneralNombre : comanda.AreaNombre;
            var areaCfg = await cocinaConfig.ObtenerConfigEfectivaAreaAsync(sucursalId, areaId, ct);

            if (soloSiAutoDesdePos && (areaCfg.MetodoEntrega is not ("Impresion" or "Ambos") || areaCfg.OrigenImpresion != "Pos"))
                continue;

            anyAttempted = true;

            if (soloMarcar)
            {
                await cocinaConfig.MarcarComandaImpresaAsync(comanda.ComandaId, "Navegador", ct);
                lotesResultados.Add(new ResultadoImpresionLote(comanda.ComandaId, areaName, "Navegador", "Navegador", "Manual", true, true, "Comanda marcada como impresa."));
                continue;
            }

            IReadOnlyList<LoteImpresionComanda> lotes;
            if (!string.IsNullOrWhiteSpace(impresoraOverride) || !string.IsNullOrWhiteSpace(modoOverride))
            {
                var p = string.IsNullOrWhiteSpace(impresoraOverride) ? areaCfg.ImpresoraCocina : impresoraOverride.Trim();
                var m = string.IsNullOrWhiteSpace(modoOverride) ? areaCfg.ImpresoraCocinaModo : modoOverride.Trim();
                lotes = [new LoteImpresionComanda(new DestinoImpresoraResuelto(p, m, "Manual"), comanda)];
            }
            else
            {
                var prodIds = comanda.Items.Select(i => i.ProductoId).Where(id => !string.IsNullOrWhiteSpace(id)).Cast<string>().Distinct(StringComparer.Ordinal).ToArray();
                var map = await cocinaConfig.ResolverDestinosImpresionProductosAsync(sucursalId, areaId, prodIds, ct);
                var fallback = new DestinoImpresoraResuelto(
                    areaCfg.ImpresoraCocinaModo == "Navegador" ? "" : areaCfg.ImpresoraCocina,
                    string.IsNullOrWhiteSpace(areaCfg.ImpresoraCocinaModo) ? "Windows" : areaCfg.ImpresoraCocinaModo,
                    "Area");
                lotes = ReglasCocinaAreasImpresion.AgruparComandaPorImpresora(comanda, item =>
                    !string.IsNullOrWhiteSpace(item.ProductoId) && map.TryGetValue(item.ProductoId, out var dest) ? dest : fallback);
            }

            var comandaPrintersOk = new List<string>();
            foreach (var lote in lotes)
            {
                var dest = lote.Destino;
                if (dest.Modo == "Navegador" || string.IsNullOrWhiteSpace(dest.Impresora))
                {
                    // En impresión automática desde POS solo devolvemos navegador si el modo realmente es Navegador.
                    if (dest.Modo == "Navegador" || !soloSiAutoDesdePos)
                    {
                        browserTickets.Add(lote.Ticket);
                        lotesResultados.Add(new ResultadoImpresionLote(comanda.ComandaId, areaName, "Navegador", "Navegador", dest.Origen, true, true, "Comanda lista para imprimir en navegador."));
                    }
                    else
                    {
                        var msg = $"Sin impresora configurada para {areaName}.";
                        errors.Add(msg);
                        lotesResultados.Add(new ResultadoImpresionLote(comanda.ComandaId, areaName, "", dest.Modo, dest.Origen, false, false, msg));
                    }
                    continue;
                }

                try
                {
                    var res = await printerService.ImprimirComandaAsync(lote.Ticket, dest.Impresora, dest.Modo, ct);
                    lotesResultados.Add(new ResultadoImpresionLote(comanda.ComandaId, areaName, dest.Impresora, dest.Modo, dest.Origen, res.Ok, res.UsarNavegador, res.Mensaje));
                    if (res.Ok)
                    {
                        if (res.UsarNavegador)
                            browserTickets.Add(lote.Ticket);
                        else
                        {
                            comandaPrintersOk.Add(dest.Impresora);
                            printedDestinationsAll.Add(dest.Impresora);
                        }
                    }
                    else
                    {
                        errors.Add($"{areaName} ({dest.Impresora}): {res.Mensaje}");
                    }
                }
                catch (Exception ex)
                {
                    var msg = $"{areaName} ({dest.Impresora}): {ex.Message}";
                    errors.Add(msg);
                    lotesResultados.Add(new ResultadoImpresionLote(comanda.ComandaId, areaName, dest.Impresora, dest.Modo, dest.Origen, false, false, msg));
                }
            }

            if (comandaPrintersOk.Count > 0)
            {
                var summaryDest = string.Join(", ", comandaPrintersOk.Distinct(StringComparer.OrdinalIgnoreCase));
                await cocinaConfig.MarcarComandaImpresaAsync(comanda.ComandaId, summaryDest, ct);
            }
        }

        if (!anyAttempted) return null;

        var uniquePrinters = printedDestinationsAll.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var anyPrintedDirect = uniquePrinters.Length > 0;
        var anyBrowser = browserTickets.Count > 0;
        var anyError = errors.Count > 0;

        string message;
        if (anyPrintedDirect && !anyError && !anyBrowser)
            message = uniquePrinters.Length == 1
                ? $"Comanda enviada a {uniquePrinters[0]}."
                : $"Comandas enviadas a: {string.Join(", ", uniquePrinters)}.";
        else if (anyPrintedDirect && anyError)
            message = $"Enviada a {string.Join(", ", uniquePrinters)}, con avisos: {string.Join(" | ", errors)}";
        else if (anyError)
            message = string.Join(" | ", errors);
        else if (anyBrowser)
            message = browserTickets.Count == 1 ? "Comanda lista para imprimir." : $"{browserTickets.Count} comandas listas para imprimir.";
        else
            message = "Comanda procesada.";

        return new DespachoImpresionComandasResultado(
            Impresa: anyPrintedDirect && !anyError,
            UsarNavegador: anyBrowser && !anyPrintedDirect && !anyError,
            Impresora: anyPrintedDirect ? string.Join(", ", uniquePrinters) : (anyBrowser ? "Navegador" : ""),
            Mensaje: message,
            Comanda: browserTickets.FirstOrDefault(),
            ComandasNavegador: browserTickets,
            Lotes: lotesResultados);
    }
}
