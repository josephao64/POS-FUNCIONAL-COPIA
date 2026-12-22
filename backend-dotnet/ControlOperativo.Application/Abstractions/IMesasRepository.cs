using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ControlOperativo.Application.Abstractions;

public sealed class MesasConflictoVersionException(string message, int? versionActual = null) : InvalidOperationException(message)
{
    public int? VersionActual { get; } = versionActual;
}

public sealed class MesasIdempotenciaException(string message) : InvalidOperationException(message);

public sealed class MesasConfirmacionRequeridaException(IReadOnlyList<PosFaltante> faltantes, string message) : InvalidOperationException(message)
{
    public IReadOnlyList<PosFaltante> Faltantes { get; } = faltantes;
}

// ── DTOs de configuración, catálogo y plano ────────────────────────────────────────

public sealed record MesaConfiguracionDto(
    string SucursalId,
    bool Habilitado,
    string VistaPosDefault,
    string? ZonaInicialId,
    bool PoliticaPrepararAntesPago,
    string PoliticaConsumo,
    string PoliticaLiberacion,
    string PoliticaCierreTurno,
    string PoliticaPrecioEnviado,
    int VersionPolitica,
    DateTime? UpdatedAt);

public sealed record GuardarMesaConfiguracionSolicitud(
    bool Habilitado,
    string VistaPosDefault,
    string? ZonaInicialId);

public sealed record ZonaMesaResumen(
    string Id,
    string SucursalId,
    string Nombre,
    int Orden,
    bool Activa,
    int TotalMesas,
    int MesasActivas,
    int MesasOcupadas);

public sealed record GuardarZonaMesaSolicitud(
    string Nombre,
    int Orden = 0,
    bool Activa = true);

public sealed record MesaResumen(
    string Id,
    string SucursalId,
    string ZonaId,
    string ZonaNombre,
    string Codigo,
    string Nombre,
    int? Capacidad,
    string Forma,
    int Orden,
    bool Activa,
    bool Ocupada,
    string? CuentaActivaId,
    long? CuentaActivaNumero,
    string? CuentaActivaEstado,
    string? ResponsableNombre,
    DateTime? AbiertaAt,
    decimal TotalActivo,
    int EnviosPendientesEntrega);

public sealed record CrearMesaSolicitud(
    string ZonaId,
    string Codigo,
    string Nombre,
    int? Capacidad,
    string Forma = "Cuadrada",
    int Orden = 0);

public sealed record ActualizarMesaSolicitud(
    string ZonaId,
    string Codigo,
    string Nombre,
    int? Capacidad,
    string Forma,
    int Orden);

public sealed record CrearMesasLoteSolicitud(
    string ZonaId,
    string Prefijo,
    int NumeroInicial,
    int Cantidad,
    int CerosIzquierda,
    int? Capacidad,
    string Forma,
    string? NombreBase,
    string OperacionId);

public sealed record CrearMesasLoteResultado(
    IReadOnlyList<MesaResumen> Creadas,
    bool Repetida);

public sealed record DesactivarMesasSolicitud(
    IReadOnlyList<string> MesaIds,
    bool Activa);

public sealed record MesaPosicionDto(
    string MesaId,
    int X,
    int Y,
    int Ancho,
    int Alto,
    int Rotacion,
    string Forma);

public sealed record DistribucionMesasDto(
    string? Id,
    string SucursalId,
    string ZonaId,
    string Estado,
    int AnchoRef,
    int AltoRef,
    int Version,
    IReadOnlyList<MesaPosicionDto> Posiciones,
    DateTime? UpdatedAt);

public sealed record GuardarDistribucionSolicitud(
    string ZonaId,
    int AnchoRef,
    int AltoRef,
    int VersionEsperada,
    IReadOnlyList<MesaPosicionDto> Posiciones);

public sealed record AdminMesasPanelDto(
    string SucursalId,
    string SucursalNombre,
    MesaConfiguracionDto Configuracion,
    IReadOnlyList<ZonaMesaResumen> Zonas,
    IReadOnlyList<MesaResumen> Mesas,
    IReadOnlyList<DistribucionMesasDto> DistribucionesPublicadas,
    IReadOnlyList<DistribucionMesasDto> DistribucionesBorrador,
    int TotalMesas,
    int MesasActivas,
    int MesasLibres,
    int MesasOcupadas);

// ── DTOs de operación POS y cuentas persistentes ───────────────────────────────────

public sealed record PosMesasPanelDto(
    string SucursalId,
    string SucursalNombre,
    MesaConfiguracionDto Configuracion,
    IReadOnlyList<ZonaMesaResumen> Zonas,
    IReadOnlyList<MesaResumen> Mesas,
    IReadOnlyList<DistribucionMesasDto> DistribucionesPublicadas,
    int MesasActivas,
    int MesasLibres,
    int MesasOcupadas,
    string VersionMapa);

public sealed record AbrirCuentaMesaSolicitud(
    string? MesaId,
    string? Nota,
    string? Cliente,
    string? Nit,
    string OperacionId,
    string ModalidadConsumo = "Mesa",
    IReadOnlyList<CuentaMesaItemBorradorSolicitud>? Items = null,
    string? OrigenPedido = null);

public sealed record CuentaMesaItemBorradorSolicitud(
    string ProductoId,
    decimal Cantidad,
    decimal? PrecioUnitario,
    bool GuardarPrecio = false,
    string? Nota = null,
    string? ComplementoId = null,
    IReadOnlyList<string>? Excluidos = null,
    long? CuentaItemId = null,
    string? ClaveBorrador = null);

public sealed record GuardarPendientesCuentaSolicitud(
    int VersionEsperada,
    string? Nota,
    string? Cliente,
    string? Nit,
    IReadOnlyList<CuentaMesaItemBorradorSolicitud> Items);

public sealed record EnviarPedidoMesaSolicitud(
    int VersionEsperada,
    string? NotaEnvio,
    string? MotivoIncidencia,
    bool EntregarDirectosAlEnviar,
    string OperacionId,
    string? SalidaComanda = null);

public sealed record CambiarMesaCuentaSolicitud(
    string MesaDestinoId,
    int VersionEsperada,
    string? Motivo,
    string OperacionId);

public sealed record TransferirResponsableCuentaSolicitud(
    string NuevoResponsableUid,
    int VersionEsperada,
    string Motivo,
    PosAutorizacionSolicitud? Autorizacion,
    string OperacionId);

public sealed record CancelarItemMesaSolicitud(
    long ItemId,
    int VersionEsperada,
    bool SolicitarReversionFisica,
    string Motivo,
    PosAutorizacionSolicitud? Autorizacion,
    string OperacionId);

public sealed record EditarPrecioItemEnviadoSolicitud(
    long ItemId,
    decimal NuevoPrecio,
    int VersionEsperada,
    string Motivo,
    PosAutorizacionSolicitud? Autorizacion,
    string OperacionId);

public sealed record CancelarCuentaMesaSolicitud(
    int VersionEsperada,
    bool SolicitarReversionFisicaNoPreparados,
    string Motivo,
    PosAutorizacionSolicitud? Autorizacion,
    string OperacionId,
    // true cuando una persona pulsa «Cancelar cuenta»: un cajero necesita el PIN de administrador aunque
    // la cuenta solo tenga productos sin enviar. Los cambios internos de modalidad no lo envían.
    bool ExigirAutorizacion = false);

public sealed record ConfirmarEntregaDirectoSolicitud(
    string EnvioId,
    string OperacionId);

public sealed record CobrarCuentaMesaSolicitud(
    int VersionEsperada,
    string FormaPago,
    string? TipoTarjeta,
    decimal Recibido,
    string? Cliente,
    string? Nit,
    string? Nota,
    string? ComprobanteSolicitado,
    string OperacionId,
    string? DescuentoToken = null,
    string? MotivoIncidencia = null,
    IReadOnlyList<CobrarMesaItemSolicitud>? Items = null);

public sealed record CobrarMesaItemSolicitud(long ItemId, decimal Cantidad);
public sealed record DescuentoMesaSolicitud(int VersionEsperada, string? Token);
public sealed record PagoMesaDto(string VentaId, long Numero, string FormaPago, decimal Subtotal, decimal Descuento, decimal Total, DateTime Fecha);
public sealed record DescuentoMesaDto(string Codigo, string Nombre, decimal Porcentaje, bool EsCortesia, decimal SubtotalDescontableAcumulado);

public sealed record FinalizarAtencionMesaSolicitud(
    int VersionEsperada,
    bool ConfirmarEntregaPendiente,
    string OperacionId);

public sealed record CuentaMesaItemDto(
    long Id,
    string? EnvioId,
    int? NumeroEnvio,
    string ProductoId,
    string ProductoNombre,
    decimal Cantidad,
    decimal PrecioUnitario,
    decimal PrecioCatalogo,
    decimal Subtotal,
    string Nota,
    string? ComplementoId,
    string? ComplementoNombre,
    IReadOnlyList<string> Excluidos,
    bool InventarioConsumido,
    bool RequiereCocina,
    string Estado,
    string AccionConsumoCancelacion,
    string CanceladoMotivo,
    string? AutorizadoPor,
    string AutorizacionMotivo,
    IReadOnlyList<string>? ExcluidosNombres = null,
    decimal CantidadPagada = 0m,
    string? ClaveBorrador = null,
    decimal CantidadDescontable = 0m);

public sealed record EnvioComandaResumenDto(
    string ComandaId,
    string AreaId,
    string AreaNombre,
    string Estado);

public sealed record EnvioMesaDto(
    string Id,
    int NumeroEnvio,
    string ActorNombre,
    string Nota,
    string? ComandaId,
    string? ComandaEstado,
    bool RequiereCocina,
    bool TieneDirectos,
    bool EntregadoDirecto,
    DateTime CreatedAt,
    DateTime? EntregadoAt,
    int CantidadItemsActivos,
    IReadOnlyList<EnvioComandaResumenDto>? Comandas = null);

public sealed record CuentaMesaEventoDto(
    long Id,
    string Tipo,
    string MesaAnterior,
    string MesaNueva,
    string ResponsableAnterior,
    string ResponsableNuevo,
    string Actor,
    string AutorizadoPor,
    string Motivo,
    DateTime CreatedAt);

public sealed record CajeroTurnoActivoDto(
    string Uid,
    string Username,
    string Rol,
    string AperturaId,
    DateTime InicioAt);

public sealed record CuentaMesaDetalleDto(
    string Id,
    long Numero,
    string SucursalId,
    string? MesaId,
    string MesaCodigo,
    string MesaNombre,
    string ZonaNombre,
    string ResponsableUid,
    string ResponsableNombre,
    string CreadoPorNombre,
    string Estado,
    bool MesaOcupada,
    int Version,
    string Nota,
    string Cliente,
    string Nit,
    string? VentaId,
    long? VentaNumero,
    string? CobradoPorNombre,
    DateTime AbiertaAt,
    DateTime? PagadaAt,
    DateTime? FinalizadaAt,
    DateTime? CanceladaAt,
    string CancelacionMotivo,
    decimal TotalPendienteEnviar,
    decimal TotalEnviadoActivo,
    decimal TotalGeneralActivo,
    bool TieneEnviosPendientesEntrega,
    IReadOnlyList<CuentaMesaItemDto> Items,
    IReadOnlyList<EnvioMesaDto> Envios,
    IReadOnlyList<CuentaMesaEventoDto> Eventos,
    IReadOnlyList<CajeroTurnoActivoDto> CajerosConTurnoAbierto,
    string? FormaPagoCobro = null,
    decimal? MontoRecibidoCobro = null,
    decimal? CambioCobro = null,
    string? TipoComprobanteCobro = null,
    string OrigenPedido = "Restaurante",
    decimal TotalPagado = 0m,
    decimal SaldoPendiente = 0m,
    decimal TotalConsumido = 0m,
    IReadOnlyList<PagoMesaDto>? Pagos = null,
    DescuentoMesaDto? DescuentoAplicado = null);

public sealed record EnviarPedidoMesaResultado(
    CuentaMesaDetalleDto Cuenta,
    EnvioMesaDto Envio,
    string? ComandaId,
    bool Repetida,
    IReadOnlyList<string>? ComandaIds = null);

public sealed record CobrarCuentaMesaResultado(
    PosVentaResultado Venta,
    CuentaMesaDetalleDto Cuenta,
    bool MesaLiberada,
    bool Repetida,
    string? EnvioMesaGeneradoId = null);

public sealed record HistorialCuentaMesaItem(
    string Id,
    long Numero,
    string SucursalId,
    string? MesaId,
    string MesaCodigo,
    string MesaNombre,
    string ZonaNombre,
    string Estado,
    bool MesaOcupada,
    string ResponsableNombre,
    string? CobradoPorNombre,
    string? VentaId,
    long? VentaNumero,
    decimal TotalCobradoOActivo,
    int CantidadEnvios,
    int CantidadCancelaciones,
    DateTime AbiertaAt,
    DateTime? PagadaAt,
    DateTime? FinalizadaAt,
    DateTime? CanceladaAt,
    string CancelacionMotivo);

public sealed record FiltroHistorialMesas(
    string SucursalId,
    DateOnly? Desde = null,
    DateOnly? Hasta = null,
    string? MesaId = null,
    string? Estado = null,
    string? Buscar = null,
    int Limite = 100);

// ── Reglas puras de dominio/aplicación (sin dependencia de controladores ni UI) ────

public static class ReglasMesas
{
    public const int MaxLoteMesas = 200;
    public const int MinCanvasAncho = 400;
    public const int MaxCanvasAncho = 4000;
    public const int MinCanvasAlto = 300;
    public const int MaxCanvasAlto = 3000;
    public const int MinMesaDim = 40;
    public const int MaxMesaDim = 600;

    private static readonly Regex CodigoRegex = new("^[A-Z0-9_-]{1,20}$", RegexOptions.Compiled);
    private static readonly Regex PrefijoRegex = new("^[A-Z0-9_-]{0,10}$", RegexOptions.Compiled);
    private static readonly JsonSerializerOptions CanonicalJson = new(JsonSerializerDefaults.Web);

    public static string NormalizarCodigo(string? codigo)
    {
        var normalized = (codigo ?? "").Trim().ToUpperInvariant();
        if (normalized.Length == 0)
            throw new InvalidOperationException("El código de la mesa es obligatorio.");
        if (!CodigoRegex.IsMatch(normalized))
            throw new InvalidOperationException("El código de mesa admite de 1 a 20 caracteres (letras, números, guion o guion bajo).");
        return normalized;
    }

    public static string NormalizarNombre(string? nombre, string campo = "nombre", int maxLen = 60)
    {
        var collapsed = Regex.Replace((nombre ?? "").Trim(), @"\s+", " ");
        if (collapsed.Length == 0)
            throw new InvalidOperationException($"El {campo} es obligatorio.");
        if (collapsed.Length > maxLen)
            throw new InvalidOperationException($"El {campo} admite hasta {maxLen} caracteres.");
        return collapsed;
    }

    public static string NormalizarForma(string? forma)
    {
        var clean = (forma ?? "Cuadrada").Trim();
        if (clean.Equals("Cuadrada", StringComparison.OrdinalIgnoreCase)) return "Cuadrada";
        if (clean.Equals("Redonda", StringComparison.OrdinalIgnoreCase)) return "Redonda";
        if (clean.Equals("Rectangular", StringComparison.OrdinalIgnoreCase)) return "Rectangular";
        throw new InvalidOperationException("Forma de mesa inválida. Usa Cuadrada, Redonda o Rectangular.");
    }

    public static string NormalizarVistaDefault(string? vista)
    {
        var clean = (vista ?? "Plano").Trim();
        if (clean.Equals("Plano", StringComparison.OrdinalIgnoreCase)) return "Plano";
        if (clean.Equals("Lista", StringComparison.OrdinalIgnoreCase)) return "Lista";
        throw new InvalidOperationException("Vista inicial inválida. Usa Plano o Lista.");
    }

    public static int? ValidarCapacidad(int? capacidad)
    {
        if (capacidad is null) return null;
        if (capacidad <= 0 || capacidad > 99)
            throw new InvalidOperationException("La capacidad debe ser un número entero entre 1 y 99.");
        return capacidad;
    }

    public static bool PuedeConsultarHistorialPos(string? role)
        => role is "admin" or "encargado" or "superadmin";

    public static bool EsCuentaHistorica(string? estado, bool mesaOcupada, DateTime? finalizadaAt, bool esParaLlevar = false)
        => (!mesaOcupada && !(esParaLlevar && estado == "Abierta"))
            || string.Equals(estado, "Cancelada", StringComparison.Ordinal) || finalizadaAt is not null;

    public static string ValidarOperacionId(string? operacionId)
    {
        var clean = (operacionId ?? "").Trim();
        if (clean.Length is < 6 or > 120)
            throw new InvalidOperationException("Se requiere un identificador de operación válido.");
        return clean;
    }

    public static IReadOnlyList<(string Codigo, string Nombre, int Orden)> GenerarCodigosLote(
        string? prefijo,
        int numeroInicial,
        int cantidad,
        int cerosIzquierda,
        string? nombreBase = null)
    {
        if (cantidad < 1 || cantidad > MaxLoteMesas)
            throw new InvalidOperationException($"La cantidad por lote debe estar entre 1 y {MaxLoteMesas} mesas.");
        if (numeroInicial < 1 || numeroInicial > 99999)
            throw new InvalidOperationException("El número inicial debe ser mayor o igual a 1.");
        if (cerosIzquierda < 0 || cerosIzquierda > 6)
            throw new InvalidOperationException("Los ceros a la izquierda deben estar entre 0 y 6.");

        var cleanPrefix = (prefijo ?? "").Trim().ToUpperInvariant();
        if (!PrefijoRegex.IsMatch(cleanPrefix))
            throw new InvalidOperationException("El prefijo admite hasta 10 caracteres (letras, números, guion o guion bajo).");

        var baseLabel = string.IsNullOrWhiteSpace(nombreBase) ? "Mesa" : Regex.Replace(nombreBase.Trim(), @"\s+", " ");
        if (baseLabel.Length > 40)
            throw new InvalidOperationException("El nombre base admite hasta 40 caracteres.");

        var items = new List<(string Codigo, string Nombre, int Orden)>(cantidad);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < cantidad; i++)
        {
            var num = numeroInicial + i;
            var padded = cerosIzquierda > 0 ? num.ToString().PadLeft(cerosIzquierda, '0') : num.ToString();
            var code = NormalizarCodigo($"{cleanPrefix}{padded}");
            if (!seen.Add(code))
                throw new InvalidOperationException($"El lote genera el código duplicado '{code}'.");
            items.Add((code, $"{baseLabel} {num}", num));
        }
        return items;
    }

    public static IReadOnlyList<MesaPosicionDto> ValidarDistribucion(
        int anchoRef,
        int altoRef,
        IReadOnlyList<MesaPosicionDto> posiciones,
        IReadOnlyDictionary<string, string> codigosPorMesaId)
    {
        if (anchoRef < MinCanvasAncho || anchoRef > MaxCanvasAncho)
            throw new InvalidOperationException($"El ancho de referencia del plano debe estar entre {MinCanvasAncho} y {MaxCanvasAncho}.");
        if (altoRef < MinCanvasAlto || altoRef > MaxCanvasAlto)
            throw new InvalidOperationException($"El alto de referencia del plano debe estar entre {MinCanvasAlto} y {MaxCanvasAlto}.");

        var list = posiciones ?? [];
        var normalized = new List<MesaPosicionDto>(list.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var p in list)
        {
            if (string.IsNullOrWhiteSpace(p.MesaId) || !codigosPorMesaId.ContainsKey(p.MesaId))
                throw new InvalidOperationException("El plano contiene una mesa que no pertenece a esta zona o sucursal.");
            if (!seen.Add(p.MesaId))
                throw new InvalidOperationException($"La mesa {codigosPorMesaId[p.MesaId]} aparece duplicada en el plano.");

            var forma = NormalizarForma(p.Forma);
            var rot = ((p.Rotacion % 360) + 360) % 360;
            if (rot is not (0 or 90 or 180 or 270))
                throw new InvalidOperationException($"La orientación de la mesa {codigosPorMesaId[p.MesaId]} debe ser 0°, 90°, 180° o 270°.");

            if (p.Ancho < MinMesaDim || p.Ancho > MaxMesaDim || p.Alto < MinMesaDim || p.Alto > MaxMesaDim)
                throw new InvalidOperationException($"Las dimensiones de la mesa {codigosPorMesaId[p.MesaId]} deben estar entre {MinMesaDim} y {MaxMesaDim}.");

            var (effW, effH) = DimensionEfectiva(p.Ancho, p.Alto, rot);
            if (p.X < 0 || p.Y < 0 || p.X + effW > anchoRef || p.Y + effH > altoRef)
                throw new InvalidOperationException($"La mesa {codigosPorMesaId[p.MesaId]} queda fuera de los límites del plano ({anchoRef}×{altoRef}).");

            normalized.Add(new MesaPosicionDto(p.MesaId, p.X, p.Y, p.Ancho, p.Alto, rot, forma));
        }

        // Validación geométrica AABB en backend para evitar superposiciones.
        for (var i = 0; i < normalized.Count; i++)
        {
            var a = normalized[i];
            var (aw, ah) = DimensionEfectiva(a.Ancho, a.Alto, a.Rotacion);
            for (var j = i + 1; j < normalized.Count; j++)
            {
                var b = normalized[j];
                var (bw, bh) = DimensionEfectiva(b.Ancho, b.Alto, b.Rotacion);
                var overlaps = a.X < b.X + bw && a.X + aw > b.X && a.Y < b.Y + bh && a.Y + ah > b.Y;
                if (overlaps)
                    throw new InvalidOperationException($"Las mesas {codigosPorMesaId[a.MesaId]} y {codigosPorMesaId[b.MesaId]} se superponen en el plano.");
            }
        }

        return normalized;
    }

    public static (int Ancho, int Alto) DimensionEfectiva(int ancho, int alto, int rotacion)
        => rotacion is 90 or 270 ? (alto, ancho) : (ancho, alto);

    public static IReadOnlyList<MesaPosicionDto> CalcularCuadricula(
        IReadOnlyList<(string MesaId, string Forma)> mesas,
        int columnas,
        int anchoMesa,
        int altoMesa,
        int separacion,
        int margenX,
        int margenY,
        int anchoRef,
        int altoRef)
    {
        if (columnas < 1 || columnas > 20)
            throw new InvalidOperationException("El número de columnas debe estar entre 1 y 20.");
        if (anchoMesa < MinMesaDim || anchoMesa > MaxMesaDim || altoMesa < MinMesaDim || altoMesa > MaxMesaDim)
            throw new InvalidOperationException($"Las dimensiones de mesa deben estar entre {MinMesaDim} y {MaxMesaDim}.");
        if (separacion < 4 || separacion > 200)
            throw new InvalidOperationException("La separación entre mesas debe estar entre 4 y 200.");

        var result = new List<MesaPosicionDto>(mesas.Count);
        for (var i = 0; i < mesas.Count; i++)
        {
            var col = i % columnas;
            var row = i / columnas;
            var x = margenX + col * (anchoMesa + separacion);
            var y = margenY + row * (altoMesa + separacion);
            var w = mesas[i].Forma == "Rectangular" ? Math.Min(MaxMesaDim, (int)Math.Round(anchoMesa * 1.35)) : anchoMesa;
            if (x + w > anchoRef || y + altoMesa > altoRef)
                throw new InvalidOperationException("La cuadrícula excede las dimensiones del plano. Reduce columnas, tamaño o separación.");
            result.Add(new MesaPosicionDto(mesas[i].MesaId, x, y, w, altoMesa, 0, NormalizarForma(mesas[i].Forma)));
        }
        return result;
    }

    public static string EvaluarAccionConsumoCancelacion(
        bool requiereCocina,
        string? estadoComanda,
        bool entregadoDirecto,
        bool solicitarReversionFisica)
    {
        var yaPreparadoOEntregado = requiereCocina
            ? estadoComanda is "En proceso" or "Listo para entregar" or "Entregada" or "Completado"
            : entregadoDirecto;

        if (yaPreparadoOEntregado)
            return "Merma";

        return solicitarReversionFisica ? "ReversionFisica" : "Merma";
    }

    public static bool DebeMantenerMesaOcupadaAlCobrar(bool tieneEnviosPendientesEntrega, bool tieneMesa = true)
        => tieneMesa;

    public static string ValidarModalidadVentaDirecta(string? modalidad)
    {
        if (modalidad is null) return "ParaLlevar";
        var clean = modalidad.Trim();
        if (clean.Length == 0 || clean.Equals("SinDefinir", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Selecciona la modalidad de consumo del pedido (Consumo en mesa o Pedido para llevar) antes de confirmar la venta.");
        if (clean.Equals("Mesa", StringComparison.OrdinalIgnoreCase) || clean.Equals("ConsumoEnMesa", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Un pedido de consumo en mesa debe asociarse y cobrarse desde la mesa asignada.");
        if (clean.Equals("ParaLlevar", StringComparison.OrdinalIgnoreCase) || clean.Equals("Llevar", StringComparison.OrdinalIgnoreCase))
            return "ParaLlevar";
        throw new InvalidOperationException("Modalidad de consumo inválida. Selecciona Consumo en mesa o Pedido para llevar.");
    }

    public static bool ValidarAperturaCuenta(string modalidad, string? mesaId)
    {
        if (string.IsNullOrWhiteSpace(modalidad))
            throw new InvalidOperationException("Selecciona la modalidad del pedido antes de abrir la cuenta.");
        if (modalidad == "Mesa")
        {
            ValidarModalidadMesa(mesaId);
            return false;
        }
        if (ValidarModalidadVentaDirecta(modalidad) != "ParaLlevar" || !string.IsNullOrWhiteSpace(mesaId))
            throw new InvalidOperationException("Un pedido para llevar no debe estar asociado a una mesa.");
        return true;
    }

    public static void ValidarModalidadMesa(string? mesaId)
    {
        if (string.IsNullOrWhiteSpace(mesaId))
            throw new InvalidOperationException("Asigna una mesa antes de confirmar o enviar un pedido de consumo en mesa.");
    }

    public static string CalcularHashSolicitud(object payload)
    {
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, CanonicalJson));
        return Convert.ToHexString(SHA256.HashData(bytes));
    }
}

public interface IMesasRepository
{
    // Administración (catálogo, zonas, plano y configuración)
    Task<AdminMesasPanelDto> ObtenerPanelAdminAsync(string sucursalId, CancellationToken ct);
    Task<MesaConfiguracionDto> GuardarConfiguracionAsync(string sucursalId, GuardarMesaConfiguracionSolicitud solicitud, string actorUid, string username, string role, string? ip, CancellationToken ct);
    Task<ZonaMesaResumen> CrearZonaAsync(string sucursalId, GuardarZonaMesaSolicitud solicitud, string actorUid, string username, string role, string? ip, CancellationToken ct);
    Task<ZonaMesaResumen> ActualizarZonaAsync(string sucursalId, string zonaId, GuardarZonaMesaSolicitud solicitud, string actorUid, string username, string role, string? ip, CancellationToken ct);
    Task<MesaResumen> CrearMesaAsync(string sucursalId, CrearMesaSolicitud solicitud, string actorUid, string username, string role, string? ip, CancellationToken ct);
    Task<CrearMesasLoteResultado> CrearMesasLoteAsync(string sucursalId, CrearMesasLoteSolicitud solicitud, string actorUid, string username, string role, string? ip, CancellationToken ct);
    Task<MesaResumen> ActualizarMesaAsync(string sucursalId, string mesaId, ActualizarMesaSolicitud solicitud, string actorUid, string username, string role, string? ip, CancellationToken ct);
    Task<int> CambiarEstadoMesasAsync(string sucursalId, DesactivarMesasSolicitud solicitud, string actorUid, string username, string role, string? ip, CancellationToken ct);
    Task<DistribucionMesasDto> GuardarBorradorDistribucionAsync(string sucursalId, GuardarDistribucionSolicitud solicitud, string actorUid, string username, string role, string? ip, CancellationToken ct);
    Task<DistribucionMesasDto> PublicarDistribucionAsync(string sucursalId, GuardarDistribucionSolicitud solicitud, string actorUid, string username, string role, string? ip, CancellationToken ct);
    Task DescartarBorradorDistribucionAsync(string sucursalId, string zonaId, string actorUid, CancellationToken ct);

    // Operación POS y cuentas persistentes
    Task<PosMesasPanelDto> ObtenerPanelPosAsync(string sucursalId, CancellationToken ct);
    Task<CuentaMesaDetalleDto> AbrirCuentaAsync(string sucursalId, AbrirCuentaMesaSolicitud solicitud, string actorUid, string username, string role, string? ip, CancellationToken ct);
    Task<CuentaMesaDetalleDto?> ObtenerCuentaDetalleAsync(string sucursalId, string cuentaId, CancellationToken ct);
    Task<CuentaMesaDetalleDto> GuardarPendientesAsync(string sucursalId, string cuentaId, GuardarPendientesCuentaSolicitud solicitud, string actorUid, string username, string role, string? ip, CancellationToken ct);
    Task<EnviarPedidoMesaResultado> EnviarPedidoAsync(string sucursalId, string cuentaId, EnviarPedidoMesaSolicitud solicitud, string actorUid, string username, string role, string? ip, CancellationToken ct);
    Task<CuentaMesaDetalleDto> CambiarMesaAsync(string sucursalId, string cuentaId, CambiarMesaCuentaSolicitud solicitud, string actorUid, string username, string role, string? ip, CancellationToken ct);
    Task<CuentaMesaDetalleDto> TransferirResponsableAsync(string sucursalId, string cuentaId, TransferirResponsableCuentaSolicitud solicitud, string actorUid, string username, string role, string? ip, CancellationToken ct);
    Task<CuentaMesaDetalleDto> CancelarItemEnviadoAsync(string sucursalId, string cuentaId, CancelarItemMesaSolicitud solicitud, string actorUid, string username, string role, string? ip, CancellationToken ct);
    Task<CuentaMesaDetalleDto> EditarPrecioItemEnviadoAsync(string sucursalId, string cuentaId, EditarPrecioItemEnviadoSolicitud solicitud, string actorUid, string username, string role, string? ip, CancellationToken ct);
    Task<CuentaMesaDetalleDto> CancelarCuentaAsync(string sucursalId, string cuentaId, CancelarCuentaMesaSolicitud solicitud, string actorUid, string username, string role, string? ip, CancellationToken ct);
    Task<CuentaMesaDetalleDto> ConfirmarEntregaDirectoAsync(string sucursalId, string cuentaId, ConfirmarEntregaDirectoSolicitud solicitud, string actorUid, string username, string role, string? ip, CancellationToken ct);
    Task<CobrarCuentaMesaResultado> CobrarCuentaAsync(string sucursalId, string cuentaId, CobrarCuentaMesaSolicitud solicitud, string actorUid, string username, string role, string? ip, CancellationToken ct);
    Task<CuentaMesaDetalleDto> AplicarDescuentoMesaAsync(string sucursalId, string cuentaId, DescuentoMesaSolicitud solicitud, string actorUid, string role, CancellationToken ct);
    Task<CuentaMesaDetalleDto> FinalizarAtencionAsync(string sucursalId, string cuentaId, FinalizarAtencionMesaSolicitud solicitud, string actorUid, string username, string role, string? ip, CancellationToken ct);
    Task<IReadOnlyList<HistorialCuentaMesaItem>> ConsultarHistorialAsync(FiltroHistorialMesas filtro, CancellationToken ct);
}

public sealed class GestionarMesas(IMesasRepository repo)
{
    public Task<CuentaMesaDetalleDto> AplicarDescuentoMesaAsync(string sucursalId, string cuentaId, DescuentoMesaSolicitud s, string uid, string role, CancellationToken ct) => repo.AplicarDescuentoMesaAsync(sucursalId, cuentaId, s, uid, role, ct);
    public Task<AdminMesasPanelDto> ObtenerPanelAdminAsync(string sucursalId, CancellationToken ct) => repo.ObtenerPanelAdminAsync(sucursalId, ct);
    public Task<MesaConfiguracionDto> GuardarConfiguracionAsync(string sucursalId, GuardarMesaConfiguracionSolicitud s, string uid, string u, string r, string? ip, CancellationToken ct) => repo.GuardarConfiguracionAsync(sucursalId, s, uid, u, r, ip, ct);
    public Task<ZonaMesaResumen> CrearZonaAsync(string sucursalId, GuardarZonaMesaSolicitud s, string uid, string u, string r, string? ip, CancellationToken ct) => repo.CrearZonaAsync(sucursalId, s, uid, u, r, ip, ct);
    public Task<ZonaMesaResumen> ActualizarZonaAsync(string sucursalId, string zonaId, GuardarZonaMesaSolicitud s, string uid, string u, string r, string? ip, CancellationToken ct) => repo.ActualizarZonaAsync(sucursalId, zonaId, s, uid, u, r, ip, ct);
    public Task<MesaResumen> CrearMesaAsync(string sucursalId, CrearMesaSolicitud s, string uid, string u, string r, string? ip, CancellationToken ct) => repo.CrearMesaAsync(sucursalId, s, uid, u, r, ip, ct);
    public Task<CrearMesasLoteResultado> CrearMesasLoteAsync(string sucursalId, CrearMesasLoteSolicitud s, string uid, string u, string r, string? ip, CancellationToken ct) => repo.CrearMesasLoteAsync(sucursalId, s, uid, u, r, ip, ct);
    public Task<MesaResumen> ActualizarMesaAsync(string sucursalId, string mesaId, ActualizarMesaSolicitud s, string uid, string u, string r, string? ip, CancellationToken ct) => repo.ActualizarMesaAsync(sucursalId, mesaId, s, uid, u, r, ip, ct);
    public Task<int> CambiarEstadoMesasAsync(string sucursalId, DesactivarMesasSolicitud s, string uid, string u, string r, string? ip, CancellationToken ct) => repo.CambiarEstadoMesasAsync(sucursalId, s, uid, u, r, ip, ct);
    public Task<DistribucionMesasDto> GuardarBorradorDistribucionAsync(string sucursalId, GuardarDistribucionSolicitud s, string uid, string u, string r, string? ip, CancellationToken ct) => repo.GuardarBorradorDistribucionAsync(sucursalId, s, uid, u, r, ip, ct);
    public Task<DistribucionMesasDto> PublicarDistribucionAsync(string sucursalId, GuardarDistribucionSolicitud s, string uid, string u, string r, string? ip, CancellationToken ct) => repo.PublicarDistribucionAsync(sucursalId, s, uid, u, r, ip, ct);
    public Task DescartarBorradorDistribucionAsync(string sucursalId, string zonaId, string uid, CancellationToken ct) => repo.DescartarBorradorDistribucionAsync(sucursalId, zonaId, uid, ct);

    public Task<PosMesasPanelDto> ObtenerPanelPosAsync(string sucursalId, CancellationToken ct) => repo.ObtenerPanelPosAsync(sucursalId, ct);
    public Task<CuentaMesaDetalleDto> AbrirCuentaAsync(string sucursalId, AbrirCuentaMesaSolicitud s, string uid, string u, string r, string? ip, CancellationToken ct) => repo.AbrirCuentaAsync(sucursalId, s, uid, u, r, ip, ct);
    public Task<CuentaMesaDetalleDto?> ObtenerCuentaDetalleAsync(string sucursalId, string cuentaId, CancellationToken ct) => repo.ObtenerCuentaDetalleAsync(sucursalId, cuentaId, ct);
    public Task<CuentaMesaDetalleDto> GuardarPendientesAsync(string sucursalId, string cuentaId, GuardarPendientesCuentaSolicitud s, string uid, string u, string r, string? ip, CancellationToken ct) => repo.GuardarPendientesAsync(sucursalId, cuentaId, s, uid, u, r, ip, ct);
    public Task<EnviarPedidoMesaResultado> EnviarPedidoAsync(string sucursalId, string cuentaId, EnviarPedidoMesaSolicitud s, string uid, string u, string r, string? ip, CancellationToken ct) => repo.EnviarPedidoAsync(sucursalId, cuentaId, s, uid, u, r, ip, ct);
    public Task<CuentaMesaDetalleDto> CambiarMesaAsync(string sucursalId, string cuentaId, CambiarMesaCuentaSolicitud s, string uid, string u, string r, string? ip, CancellationToken ct) => repo.CambiarMesaAsync(sucursalId, cuentaId, s, uid, u, r, ip, ct);
    public Task<CuentaMesaDetalleDto> TransferirResponsableAsync(string sucursalId, string cuentaId, TransferirResponsableCuentaSolicitud s, string uid, string u, string r, string? ip, CancellationToken ct) => repo.TransferirResponsableAsync(sucursalId, cuentaId, s, uid, u, r, ip, ct);
    public Task<CuentaMesaDetalleDto> CancelarItemEnviadoAsync(string sucursalId, string cuentaId, CancelarItemMesaSolicitud s, string uid, string u, string r, string? ip, CancellationToken ct) => repo.CancelarItemEnviadoAsync(sucursalId, cuentaId, s, uid, u, r, ip, ct);
    public Task<CuentaMesaDetalleDto> EditarPrecioItemEnviadoAsync(string sucursalId, string cuentaId, EditarPrecioItemEnviadoSolicitud s, string uid, string u, string r, string? ip, CancellationToken ct) => repo.EditarPrecioItemEnviadoAsync(sucursalId, cuentaId, s, uid, u, r, ip, ct);
    public Task<CuentaMesaDetalleDto> CancelarCuentaAsync(string sucursalId, string cuentaId, CancelarCuentaMesaSolicitud s, string uid, string u, string r, string? ip, CancellationToken ct) => repo.CancelarCuentaAsync(sucursalId, cuentaId, s, uid, u, r, ip, ct);
    public Task<CuentaMesaDetalleDto> ConfirmarEntregaDirectoAsync(string sucursalId, string cuentaId, ConfirmarEntregaDirectoSolicitud s, string uid, string u, string r, string? ip, CancellationToken ct) => repo.ConfirmarEntregaDirectoAsync(sucursalId, cuentaId, s, uid, u, r, ip, ct);
    public Task<CobrarCuentaMesaResultado> CobrarCuentaAsync(string sucursalId, string cuentaId, CobrarCuentaMesaSolicitud s, string uid, string u, string r, string? ip, CancellationToken ct) => repo.CobrarCuentaAsync(sucursalId, cuentaId, s, uid, u, r, ip, ct);
    public Task<CuentaMesaDetalleDto> FinalizarAtencionAsync(string sucursalId, string cuentaId, FinalizarAtencionMesaSolicitud s, string uid, string u, string r, string? ip, CancellationToken ct) => repo.FinalizarAtencionAsync(sucursalId, cuentaId, s, uid, u, r, ip, ct);
    public Task<IReadOnlyList<HistorialCuentaMesaItem>> ConsultarHistorialAsync(FiltroHistorialMesas f, CancellationToken ct) => repo.ConsultarHistorialAsync(f, ct);
}
