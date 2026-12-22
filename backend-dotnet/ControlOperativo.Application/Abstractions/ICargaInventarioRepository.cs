using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace ControlOperativo.Application.Abstractions;

public sealed record CargaInventarioFilaEntrada(
    string Producto,
    string Cantidad,
    string Costo,
    string? ExistenciaVistaPrevia = null);

public sealed record CargaInventarioProductoOpcion(
    string Id,
    string Nombre,
    string Codigo,
    string CodigoBarras,
    string Unidad,
    string Tipo,
    decimal Existencia,
    decimal CostoUnitario,
    string Categoria = "");

public sealed record CargaInventarioFilaValidada(
    int NumeroFila,
    string ProductoId,
    string Nombre,
    string Codigo,
    string Unidad,
    decimal ExistenciaActual,
    decimal CantidadIngresada,
    decimal Diferencia,
    decimal ExistenciaResultante,
    decimal CostoUnitario,
    bool ActualizarCosto);

public sealed record CargaInventarioValidacionResultado(
    IReadOnlyList<CargaInventarioFilaValidada> FilasValidas,
    IReadOnlyList<string> Errores)
{
    public bool EsConfirmable => Errores.Count == 0 && FilasValidas.Count > 0;
}

public sealed record CargaInventarioColumnaSpec(
    string Letra,
    int Numero,
    string Encabezado,
    string NombreCampo,
    string Obligatoriedad,
    string TipoDato,
    string LongitudMaxima,
    string FormatoYRango,
    string Ejemplo,
    string Descripcion);

public sealed record CargaInventarioErrorCelda(
    int Fila,
    string ColumnaLetra,
    int ColumnaNumero,
    string Campo,
    string Valor,
    string Motivo,
    string ComoCorregir);

public sealed record CargaInventarioAnalisisArchivo(
    string NombreArchivo,
    int TotalRegistrosEncontrados,
    int RegistrosValidos,
    int RegistrosConErrores,
    int RegistrosDuplicados,
    int FilasVaciasOmitidas,
    bool FilaEjemploExcluida,
    IReadOnlyList<CargaInventarioFilaValidada> FilasValidas,
    IReadOnlyList<CargaInventarioErrorCelda> ErroresDetallados)
{
    public bool EsConfirmable => ErroresDetallados.Count == 0 && FilasValidas.Count > 0;
}

public sealed record CargaInventarioHistorialItem(
    string Id,
    string SucursalId,
    string Sucursal,
    string Responsable,
    string Modalidad,
    int CantidadProductos,
    DateTime FechaUtc);

public sealed record CargaInventarioDetalleFila(
    string ProductoId,
    string Nombre,
    string Codigo,
    string Unidad,
    decimal ExistenciaAnterior,
    decimal CantidadIngresada,
    decimal CambioKardex,
    decimal ExistenciaPosterior,
    decimal CostoUnitario,
    string? MovimientoId);

public sealed record CargaInventarioDetalleResultado(
    string Id,
    string SucursalId,
    string Sucursal,
    string Responsable,
    string Modalidad,
    int CantidadProductos,
    DateTime FechaUtc,
    IReadOnlyList<CargaInventarioDetalleFila> Items);

public sealed record CargaInventarioContexto(
    string SucursalId,
    bool EsSuperadmin,
    IReadOnlyList<SucursalOpcion> Sucursales,
    IReadOnlyList<CargaInventarioProductoOpcion> Productos,
    IReadOnlyList<CargaInventarioHistorialItem> Historial,
    IReadOnlyList<string>? CategoriasActivas = null);

public sealed record ConfirmarCargaInventarioDatos(
    string SucursalId,
    string Modalidad,
    string OperacionId,
    IReadOnlyList<CargaInventarioFilaEntrada> Filas,
    string? NombreArchivo = null);

public sealed record ConfirmarCargaInventarioResultado(
    string CargaId,
    int CantidadProductos,
    int MovimientosKardex,
    bool Repetida);

public sealed record CrearProductoRapidoCargaDatos(
    string SucursalId,
    string Nombre,
    string Tipo,
    string Unidad,
    string Categoria,
    string Codigo,
    string CodigoBarras,
    decimal PrecioVenta,
    decimal CostoUnitario,
    bool Vendible, string? TomaBodegaId = null);

public static class ReglasCargaInventario
{
    public const int MaximoFilas = 500;
    public const long MaximoBytesArchivo = 2_000_000;
    public const decimal MaximoValorNumerico = 999_999_999m;

    public const int MaxLenCodigo = 100;
    public const int MaxLenProducto = 200;
    public const int MaxLenUnidad = 30;
    public const int MaxLenCategoria = 80;

    public const string CodigoFilaEjemplo = "EJEMPLO-NO-IMPORTAR";
    public const string ProductoFilaEjemplo = "ELOTE EN VASO 12 OZ (FILA DE EJEMPLO)";

    public static readonly string[] EncabezadosOficiales =
    [
        "codigo_o_sku",
        "producto",
        "cantidad",
        "unidad_medida",
        "categoria",
        "costo_unitario"
    ];

    public static IReadOnlyList<CargaInventarioColumnaSpec> ObtenerEspecificacionColumnas(IReadOnlyList<string>? categoriasActivas = null)
    {
        var ejemploCat = categoriasActivas?.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c)) ?? "Bebidas";
        var resumenUnidades = string.Join(", ", ReglasPresentaciones.UnidadesValidas);
        return
        [
            new("A", 1, "codigo_o_sku", "Código o SKU", "Obligatorio (A o B)", "Texto",
                "100 caracteres (60 interno / 100 barras)",
                "Código interno o SKU exacto de un producto activo.",
                "BEB-001",
                "Identifica el producto por código interno o código de barras/SKU. Si se llena junto a «producto», ambos deben corresponder al mismo artículo."),
            new("B", 2, "producto", "Producto", "Obligatorio (A o B)", "Texto",
                "200 caracteres",
                "Nombre exacto del producto o insumo activo en el catálogo.",
                "COCA COLA 600 ML",
                "Nombre del producto o insumo existente. Puede usarse solo o junto a «codigo_o_sku» para verificación cruzada."),
            new("C", 3, "cantidad", "Cantidad", "Obligatorio", "Número decimal",
                "Hasta 13 dígitos",
                "Reposición: > 0 hasta 999,999,999 (máx. 3 decimales). Carga inicial: >= 0 hasta 999,999,999. Sin negativos ni letras.",
                "10.500",
                "Cantidad a sumar en Reposición o conteo exacto en Carga inicial. Usar punto decimal (.)."),
            new("D", 4, "unidad_medida", "Unidad de medida", "Opcional (validada)", "Texto (lista oficial)",
                "30 caracteres",
                $"Unidades aceptadas: {resumenUnidades}. Debe coincidir con la unidad del producto.",
                "Unidad",
                "Si se completa, se valida que exista en las unidades permitidas del sistema y coincida con la unidad del producto."),
            new("E", 5, "categoria", "Categoría", "Opcional (validada)", "Texto (catálogo activo)",
                "80 caracteres",
                "Categoría activa registrada en el sistema. Debe coincidir con la categoría del producto.",
                ejemploCat,
                "Si se completa, se valida contra las categorías activas del módulo de Productos y contra el producto encontrado."),
            new("F", 6, "costo_unitario", "Costo unitario (Q)", "Opcional", "Número decimal",
                "Hasta 12 dígitos",
                "0 a 999,999,999 con hasta 2 decimales (ej. 15.50). Si se deja vacío se conserva el costo actual.",
                "15.00",
                "Costo unitario de compra en quetzales. Si se ingresa un valor válido, actualiza el costo del producto al confirmar.")
        ];
    }

    public static string NormalizarPestana(string? tab) => (tab ?? "").Trim().ToLowerInvariant() switch
    {
        "importar" => "importar",
        "historial" => "historial",
        _ => "manual"
    };

    public static string ValidarModalidad(string? modalidad) => (modalidad ?? "").Trim() switch
    {
        "Inicial" => "Inicial",
        "Reposicion" => "Reposicion",
        _ => throw new InvalidOperationException("Selecciona una modalidad válida (Reposición o Carga inicial).")
    };

    public static string ValidarOperacionId(string? operacionId)
    {
        var raw = (operacionId ?? "").Trim();
        if (!Guid.TryParse(raw, out var parsed) || parsed == Guid.Empty)
            throw new InvalidOperationException("El identificador de operación de la carga no es válido.");
        return parsed.ToString("D");
    }

    public static string ResolverSucursal(string? sucursalSolicitada, ActorInventario actor, IReadOnlyList<SucursalOpcion> sucursalesActivas)
    {
        var req = (sucursalSolicitada ?? "").Trim();
        if (actor.Rol == "superadmin")
        {
            if (req.Length == 0 || string.Equals(req, "all", StringComparison.OrdinalIgnoreCase))
                req = sucursalesActivas.FirstOrDefault()?.Id ?? "";
            if (string.IsNullOrWhiteSpace(req) || sucursalesActivas.All(s => s.Id != req))
                throw new InvalidOperationException("Selecciona una sucursal activa.");
            return req;
        }

        if (actor.Rol != "admin" || string.IsNullOrWhiteSpace(actor.SucursalId))
            throw new UnauthorizedAccessException("No tienes permiso para operar cargas de inventario.");

        if (req.Length > 0 && !string.Equals(req, actor.SucursalId, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("Solo puedes registrar o consultar cargas de tu sucursal.");

        if (sucursalesActivas.All(s => s.Id != actor.SucursalId))
            throw new InvalidOperationException("Tu sucursal no está activa.");

        return actor.SucursalId;
    }

    public static string ResolverSucursalProductoRapido(string? sucursalSolicitada, ActorInventario actor, IReadOnlyList<SucursalOpcion> sucursalesActivas)
    {
        if (actor.Rol != "abastecimiento")
            return ResolverSucursal(sucursalSolicitada, actor, sucursalesActivas);
        if (string.IsNullOrWhiteSpace(actor.SucursalId) || sucursalesActivas.All(s => s.Id != actor.SucursalId))
            throw new UnauthorizedAccessException("El encargado de abastecimiento debe tener una sucursal activa asignada.");
        var requested = (sucursalSolicitada ?? "").Trim();
        if (requested.Length > 0 && !string.Equals(requested, actor.SucursalId, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("Solo puedes crear productos rápidos para tu propia sucursal.");
        return actor.SucursalId;
    }

    public static CrearProductoRapidoCargaDatos ValidarProductoRapido(CrearProductoRapidoCargaDatos datos)
    {
        var nombre = ReglasPresentaciones.NormalizarMayusculas(datos.Nombre);
        if (nombre.Length is 0 or > MaxLenProducto)
            throw new InvalidOperationException($"El nombre del producto debe tener entre 1 y {MaxLenProducto} caracteres.");

        var tipo = (datos.Tipo ?? "").Trim() switch
        {
            "NoTransformado" => "NoTransformado",
            "Insumo" => "Insumo",
            _ => throw new InvalidOperationException("Selecciona un tipo válido para producto rápido (Producto directo o Insumo).")
        };

        var unidad = ReglasPresentaciones.ValidarUnidad(datos.Unidad);
        var categoria = ReglasPresentaciones.NormalizarMayusculas(datos.Categoria);
        if (categoria.Length > MaxLenCategoria)
            throw new InvalidOperationException($"La categoría no puede exceder {MaxLenCategoria} caracteres.");

        var codigo = ReglasPresentaciones.NormalizarMayusculas(datos.Codigo);
        if (codigo.Length > 60)
            throw new InvalidOperationException("El código interno no puede exceder 60 caracteres.");

        var barras = ReglasPresentaciones.LimpiarTexto(datos.CodigoBarras);
        if (barras.Length > MaxLenCodigo)
            throw new InvalidOperationException($"El código de barras/SKU no puede exceder {MaxLenCodigo} caracteres.");

        var costo = datos.CostoUnitario;
        if (costo < 0m || costo > MaximoValorNumerico || decimal.Round(costo, 2) != costo)
            throw new InvalidOperationException($"El costo unitario debe estar entre 0 y {MaximoValorNumerico:N0} con máximo 2 decimales.");

        var vendible = tipo != "Insumo" && datos.Vendible;
        var precio = tipo == "Insumo" ? 0m : datos.PrecioVenta;
        if (precio < 0m || precio > MaximoValorNumerico || decimal.Round(precio, 2) != precio)
            throw new InvalidOperationException($"El precio de venta debe estar entre 0 y {MaximoValorNumerico:N0} con máximo 2 decimales.");

        if (tipo != "Insumo" && vendible && precio <= 0m)
            throw new InvalidOperationException("Asigna un precio de venta mayor a cero para mostrar el producto en caja.");

        return new CrearProductoRapidoCargaDatos(
            datos.SucursalId,
            nombre,
            tipo,
            unidad,
            categoria,
            codigo,
            barras,
            precio,
            costo,
            vendible);
    }

    public static CargaInventarioValidacionResultado ValidarFilas(
        string? modalidadRaw,
        string? operacionIdRaw,
        IReadOnlyList<CargaInventarioFilaEntrada> filas,
        IReadOnlyList<CargaInventarioProductoOpcion> catalogo,
        bool exigirExistenciaVistaPrevia = false)
    {
        var errores = new List<string>();
        var modalidad = (modalidadRaw ?? "").Trim();
        if (modalidad is not ("Inicial" or "Reposicion"))
            errores.Add("Modalidad de carga inválida. Selecciona Reposición o Carga inicial.");

        if (!Guid.TryParse((operacionIdRaw ?? "").Trim(), out var opGuid) || opGuid == Guid.Empty)
            errores.Add("Identificador de carga inválido.");

        if (filas is null || filas.Count == 0)
        {
            errores.Add("Agrega al menos una fila con producto y cantidad.");
            return new([], errores);
        }

        if (filas.Count > MaximoFilas)
        {
            errores.Add($"La carga admite un máximo de {MaximoFilas} filas por operación.");
            return new([], errores);
        }

        var usados = new HashSet<string>(StringComparer.Ordinal);
        var validas = new List<CargaInventarioFilaValidada>(filas.Count);

        for (var i = 0; i < filas.Count; i++)
        {
            var row = filas[i];
            var prodKey = (row.Producto ?? "").Trim();
            var qtyText = (row.Cantidad ?? "").Trim().Replace(',', '.');
            var costText = (row.Costo ?? "").Trim().Replace(',', '.');

            if (prodKey.Length == 0 && qtyText.Length == 0 && costText.Length == 0)
                continue;

            var numFila = i + 1;
            if (prodKey.Length == 0)
            {
                errores.Add($"Fila {numFila}: selecciona o escribe un producto.");
                continue;
            }

            var matches = BuscarCoincidenciasProducto(prodKey, catalogo);
            if (matches.Count == 0)
            {
                errores.Add($"Fila {numFila}: producto inexistente o inactivo («{prodKey}»).");
                continue;
            }
            if (matches.Count > 1)
            {
                errores.Add($"Fila {numFila}: referencia ambigua («{prodKey}»); usa el código o SKU exacto.");
                continue;
            }

            var prod = matches[0];
            if (!usados.Add(prod.Id))
            {
                errores.Add($"Fila {numFila}: producto duplicado en la misma carga («{prod.Nombre}»).");
                continue;
            }

            var filaConError = false;
            decimal qty = 0m;
            if (qtyText.Length == 0)
            {
                errores.Add($"Fila {numFila} ({prod.Nombre}): ingresa la cantidad.");
                filaConError = true;
            }
            else if (!decimal.TryParse(qtyText, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out qty)
                || qty < 0m || qty > MaximoValorNumerico || decimal.Round(qty, 3) != qty)
            {
                errores.Add($"Fila {numFila} ({prod.Nombre}): cantidad inválida (debe ser un número entre 0 y {MaximoValorNumerico:N0} con hasta 3 decimales).");
                filaConError = true;
            }
            else if (modalidad == "Reposicion" && qty <= 0m)
            {
                errores.Add($"Fila {numFila} ({prod.Nombre}): en Reposición la cantidad debe ser mayor a cero.");
                filaConError = true;
            }

            var costo = Math.Max(0m, prod.CostoUnitario);
            var actualizarCosto = false;
            if (costText.Length > 0)
            {
                if (!decimal.TryParse(costText, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out costo)
                    || costo < 0m || costo > MaximoValorNumerico || decimal.Round(costo, 2) != costo)
                {
                    errores.Add($"Fila {numFila} ({prod.Nombre}): costo unitario inválido (usa un valor entre 0 y {MaximoValorNumerico:N0} con hasta 2 decimales).");
                    filaConError = true;
                }
                else
                {
                    actualizarCosto = true;
                }
            }

            if (filaConError)
                continue;

            var existenciaBase = prod.Existencia;
            if (exigirExistenciaVistaPrevia)
            {
                var snapText = (row.ExistenciaVistaPrevia ?? "").Trim().Replace(',', '.');
                if (!decimal.TryParse(snapText, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out existenciaBase)
                    || existenciaBase < 0m || decimal.Round(existenciaBase, 3) != existenciaBase)
                {
                    errores.Add($"Fila {numFila} ({prod.Nombre}): falta el saldo verificado de la vista previa. Genera la vista previa nuevamente.");
                    continue;
                }
            }

            var resultante = modalidad == "Inicial"
                ? decimal.Round(qty, 3, MidpointRounding.AwayFromZero)
                : decimal.Round(existenciaBase + qty, 3, MidpointRounding.AwayFromZero);

            if (resultante > MaximoValorNumerico)
            {
                errores.Add($"Fila {numFila} ({prod.Nombre}): la existencia resultante excede el límite permitido.");
                continue;
            }

            var diferencia = decimal.Round(resultante - existenciaBase, 3, MidpointRounding.AwayFromZero);
            var displayCode = !string.IsNullOrWhiteSpace(prod.Codigo) ? prod.Codigo : prod.CodigoBarras;

            validas.Add(new CargaInventarioFilaValidada(
                numFila,
                prod.Id,
                prod.Nombre,
                displayCode,
                prod.Unidad,
                existenciaBase,
                qty,
                diferencia,
                resultante,
                costo,
                actualizarCosto));
        }

        if (validas.Count == 0 && errores.Count == 0)
            errores.Add("Agrega al menos un producto válido antes de continuar.");

        return new CargaInventarioValidacionResultado(validas, errores);
    }

    private sealed record FilaCrudaArchivo(
        int NumeroFila,
        string CodigoOSku,
        string Producto,
        string Cantidad,
        string UnidadMedida,
        string Categoria,
        string CostoUnitario,
        bool FormatoCompacto3Cols);

    private sealed record LecturaArchivoDetallada(
        List<FilaCrudaArchivo> Filas,
        List<CargaInventarioErrorCelda> ErroresEstructura,
        int FilasVaciasOmitidas,
        bool FilaEjemploExcluida);

    public static async Task<CargaInventarioAnalisisArchivo> AnalizarArchivoAsync(
        Stream stream,
        string fileName,
        long length,
        string modalidadRaw,
        IReadOnlyList<CargaInventarioProductoOpcion> catalogo,
        IReadOnlyList<string>? categoriasActivas,
        CancellationToken ct)
    {
        var safeName = Path.GetFileName((fileName ?? "archivo.xlsx").Trim());
        var modalidad = (modalidadRaw ?? "").Trim();
        var errores = new List<CargaInventarioErrorCelda>();

        if (modalidad is not ("Inicial" or "Reposicion"))
        {
            errores.Add(new(0, "—", 0, "Modalidad", modalidad,
                "Modalidad de carga inválida.",
                "Selecciona Reposición o Carga inicial antes de validar el archivo."));
        }

        if (length <= 0)
        {
            errores.Add(new(0, "—", 0, "Archivo", safeName,
                "El archivo está vacío.",
                "Completa la plantilla con al menos un registro real a partir de la fila 3."));
            return new(safeName, 0, 0, 0, 0, 0, false, [], errores);
        }

        if (length > MaximoBytesArchivo)
        {
            errores.Add(new(0, "—", 0, "Archivo", safeName,
                "El archivo excede el tamaño máximo permitido de 2 MB.",
                "Divide la carga en archivos de máximo 500 registros y menos de 2 MB."));
            return new(safeName, 0, 0, 0, 0, 0, false, [], errores);
        }

        var ext = Path.GetExtension(safeName).ToLowerInvariant();
        if (ext is not (".xlsx" or ".csv"))
        {
            errores.Add(new(0, "—", 0, "Archivo", ext.Length == 0 ? "Sin extensión" : ext,
                "Formato de archivo no permitido.",
                "Descarga la plantilla oficial en Excel (.xlsx) o usa un archivo CSV (.csv)."));
            return new(safeName, 0, 0, 0, 0, 0, false, [], errores);
        }

        LecturaArchivoDetallada lectura;
        try
        {
            lectura = ext == ".xlsx"
                ? LeerXlsxDetallado(stream)
                : await LeerCsvDetalladoAsync(stream, ct);
        }
        catch (InvalidDataException ex)
        {
            errores.Add(new(1, "A", 1, "Estructura del archivo", safeName, ex.Message,
                "Descarga una copia limpia de la plantilla oficial sin alterar sus encabezados ni estructura."));
            return new(safeName, 0, 0, 0, 0, 0, false, [], errores);
        }

        errores.AddRange(lectura.ErroresEstructura);
        if (lectura.ErroresEstructura.Count > 0)
        {
            return new(safeName, 0, 0, 0, 0, lectura.FilasVaciasOmitidas, lectura.FilaEjemploExcluida, [], errores);
        }

        if (lectura.Filas.Count == 0)
        {
            errores.Add(new(3, "A", 1, "Registros", "Vacío",
                "El archivo no contiene registros reales para importar.",
                "Ingresa tus productos a partir de la fila 3 (la fila 2 de ejemplo se excluye automáticamente)."));
            return new(safeName, 0, 0, 0, 0, lectura.FilasVaciasOmitidas, lectura.FilaEjemploExcluida, [], errores);
        }

        if (lectura.Filas.Count > MaximoFilas)
        {
            errores.Add(new(MaximoFilas + 3, "A", 1, "Límite de registros", lectura.Filas.Count.ToString(CultureInfo.InvariantCulture),
                $"El archivo contiene {lectura.Filas.Count} registros y excede el máximo de {MaximoFilas} por carga.",
                $"Reduce el archivo a un máximo de {MaximoFilas} registros por lote."));
            return new(safeName, lectura.Filas.Count, 0, 1, 0, lectura.FilasVaciasOmitidas, lectura.FilaEjemploExcluida, [], errores);
        }

        var unidadesValidas = new HashSet<string>(ReglasPresentaciones.UnidadesValidas, StringComparer.OrdinalIgnoreCase);
        var categoriasSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (categoriasActivas is not null)
        {
            foreach (var c in categoriasActivas)
            {
                if (!string.IsNullOrWhiteSpace(c)) categoriasSet.Add(c.Trim());
            }
        }
        foreach (var p in catalogo)
        {
            if (!string.IsNullOrWhiteSpace(p.Categoria)) categoriasSet.Add(p.Categoria.Trim());
        }

        var vistosProductoId = new Dictionary<string, int>(StringComparer.Ordinal);
        var vistosClaveCruda = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var validas = new List<CargaInventarioFilaValidada>(lectura.Filas.Count);
        var filasConError = 0;
        var duplicados = 0;

        foreach (var fila in lectura.Filas)
        {
            var colQtyLetra = fila.FormatoCompacto3Cols ? "B" : "C";
            var colQtyNum = fila.FormatoCompacto3Cols ? 2 : 3;
            var colCostLetra = fila.FormatoCompacto3Cols ? "C" : "F";
            var colCostNum = fila.FormatoCompacto3Cols ? 3 : 6;

            var erroresFilaInicial = errores.Count;
            var esDuplicadoFila = false;

            // 1. Longitudes máximas
            if (fila.CodigoOSku.Length > MaxLenCodigo)
            {
                errores.Add(new(fila.NumeroFila, "A", 1, "Código o SKU", TruncarValor(fila.CodigoOSku),
                    $"Excede la longitud máxima de {MaxLenCodigo} caracteres.",
                    $"Acorta el código o SKU a un máximo de {MaxLenCodigo} caracteres."));
            }
            if (fila.Producto.Length > MaxLenProducto)
            {
                errores.Add(new(fila.NumeroFila, "B", 2, "Producto", TruncarValor(fila.Producto),
                    $"Excede la longitud máxima de {MaxLenProducto} caracteres.",
                    $"Usa el nombre exacto del producto (máximo {MaxLenProducto} caracteres)."));
            }
            if (fila.UnidadMedida.Length > MaxLenUnidad)
            {
                errores.Add(new(fila.NumeroFila, "D", 4, "Unidad de medida", TruncarValor(fila.UnidadMedida),
                    $"Excede la longitud máxima de {MaxLenUnidad} caracteres.",
                    "Usa una de las unidades válidas listadas en la hoja Instrucciones."));
            }
            if (fila.Categoria.Length > MaxLenCategoria)
            {
                errores.Add(new(fila.NumeroFila, "E", 5, "Categoría", TruncarValor(fila.Categoria),
                    $"Excede la longitud máxima de {MaxLenCategoria} caracteres.",
                    "Usa una categoría activa del catálogo (ver hoja Instrucciones)."));
            }

            // 2. Identificación de producto (código/SKU y/o nombre) + duplicidad en sistema
            CargaInventarioProductoOpcion? prodResuelto = null;
            if (fila.CodigoOSku.Length == 0 && fila.Producto.Length == 0)
            {
                var colL = fila.FormatoCompacto3Cols ? "A" : "B";
                var colN = fila.FormatoCompacto3Cols ? 1 : 2;
                errores.Add(new(fila.NumeroFila, colL, colN, "Producto", "Vacío",
                    "Campo obligatorio.",
                    "Ingresa el código/SKU en la columna A o el nombre exacto del producto en la columna B."));
            }
            else
            {
                List<CargaInventarioProductoOpcion> matchesCodigo = [];
                List<CargaInventarioProductoOpcion> matchesNombre = [];

                if (fila.CodigoOSku.Length > 0 && fila.CodigoOSku.Length <= MaxLenCodigo)
                {
                    matchesCodigo = BuscarPorCodigoOId(fila.CodigoOSku, catalogo);
                    if (matchesCodigo.Count == 0 && fila.FormatoCompacto3Cols)
                    {
                        matchesCodigo = BuscarPorNombre(fila.CodigoOSku, catalogo);
                    }

                    if (matchesCodigo.Count > 1)
                    {
                        errores.Add(new(fila.NumeroFila, "A", 1, "Código o SKU", fila.CodigoOSku,
                            "Código duplicado en el sistema: existen múltiples productos activos con este código.",
                            "Corrige la duplicidad en el catálogo de Productos o usa un código único."));
                    }
                    else if (matchesCodigo.Count == 0 && fila.Producto.Length == 0)
                    {
                        errores.Add(new(fila.NumeroFila, "A", 1, "Código o SKU", fila.CodigoOSku,
                            "Producto o código inexistente o inactivo en el sistema.",
                            "Verifica que el código/SKU exista y esté activo en el módulo de Productos."));
                    }
                }

                if (!fila.FormatoCompacto3Cols && fila.Producto.Length > 0 && fila.Producto.Length <= MaxLenProducto)
                {
                    matchesNombre = BuscarPorNombre(fila.Producto, catalogo);
                    if (matchesNombre.Count > 1)
                    {
                        if (matchesCodigo.Count != 1)
                        {
                            errores.Add(new(fila.NumeroFila, "B", 2, "Producto", fila.Producto,
                                "Nombre de producto duplicado en el sistema.",
                                "Indica el código o SKU único del producto en la columna A."));
                        }
                    }
                    else if (matchesNombre.Count == 0 && matchesCodigo.Count == 0)
                    {
                        if (fila.CodigoOSku.Length > 0)
                        {
                            errores.Add(new(fila.NumeroFila, "A", 1, "Código o SKU", fila.CodigoOSku,
                                "Código inexistente o inactivo en el sistema.",
                                "Verifica el código/SKU en el catálogo de Productos."));
                        }
                        errores.Add(new(fila.NumeroFila, "B", 2, "Producto", fila.Producto,
                            "Producto inexistente o inactivo en el sistema.",
                            "Verifica el nombre exacto en el catálogo de Productos."));
                    }
                }

                if (matchesCodigo.Count == 1 && matchesNombre.Count == 1)
                {
                    if (matchesCodigo[0].Id != matchesNombre[0].Id)
                    {
                        errores.Add(new(fila.NumeroFila, "B", 2, "Producto", fila.Producto,
                            $"El nombre no coincide con el código «{fila.CodigoOSku}» (corresponde a «{matchesCodigo[0].Nombre}»).",
                            "Verifica que el código (col. A) y el nombre (col. B) pertenezcan al mismo producto."));
                    }
                    else
                    {
                        prodResuelto = matchesCodigo[0];
                    }
                }
                else if (matchesCodigo.Count == 1 && matchesNombre.Count == 0 && fila.Producto.Length > 0 && !fila.FormatoCompacto3Cols)
                {
                    errores.Add(new(fila.NumeroFila, "B", 2, "Producto", fila.Producto,
                        $"El nombre no coincide con el código «{fila.CodigoOSku}» (en catálogo es «{matchesCodigo[0].Nombre}»).",
                        $"Escribe «{matchesCodigo[0].Nombre}» o deja vacía la columna B."));
                }
                else if (matchesCodigo.Count == 1)
                {
                    prodResuelto = matchesCodigo[0];
                }
                else if (matchesNombre.Count == 1 && fila.CodigoOSku.Length == 0)
                {
                    prodResuelto = matchesNombre[0];
                }
                else if (matchesNombre.Count == 1 && fila.CodigoOSku.Length > 0 && matchesCodigo.Count == 0)
                {
                    errores.Add(new(fila.NumeroFila, "A", 1, "Código o SKU", fila.CodigoOSku,
                        $"El código no corresponde al producto «{matchesNombre[0].Nombre}».",
                        string.IsNullOrWhiteSpace(matchesNombre[0].Codigo)
                            ? "Deja vacía la columna A o actualiza el código en Productos."
                            : $"Usa el código «{matchesNombre[0].Codigo}» o deja vacía la columna A."));
                }
            }

            // 3. Registros duplicados dentro del archivo
            if (prodResuelto is not null)
            {
                if (vistosProductoId.TryGetValue(prodResuelto.Id, out var primeraFila))
                {
                    esDuplicadoFila = true;
                    errores.Add(new(fila.NumeroFila, fila.CodigoOSku.Length > 0 ? "A" : "B", fila.CodigoOSku.Length > 0 ? 1 : 2,
                        fila.CodigoOSku.Length > 0 ? "Código o SKU" : "Producto",
                        fila.CodigoOSku.Length > 0 ? fila.CodigoOSku : prodResuelto.Nombre,
                        $"Registro duplicado dentro del archivo (ya aparece en la fila {primeraFila}).",
                        "Consolida la cantidad en una sola fila o elimina el registro duplicado."));
                }
                else
                {
                    vistosProductoId[prodResuelto.Id] = fila.NumeroFila;
                }
            }
            else
            {
                var claveCruda = (fila.CodigoOSku.Length > 0 ? fila.CodigoOSku : fila.Producto);
                if (claveCruda.Length > 0)
                {
                    if (vistosClaveCruda.TryGetValue(claveCruda, out var primeraFilaCruda))
                    {
                        esDuplicadoFila = true;
                        errores.Add(new(fila.NumeroFila, fila.CodigoOSku.Length > 0 ? "A" : "B", fila.CodigoOSku.Length > 0 ? 1 : 2,
                            fila.CodigoOSku.Length > 0 ? "Código o SKU" : "Producto",
                            claveCruda,
                            $"Registro duplicado dentro del archivo (ya aparece en la fila {primeraFilaCruda}).",
                            "Elimina el registro duplicado y valida nuevamente."));
                    }
                    else
                    {
                        vistosClaveCruda[claveCruda] = fila.NumeroFila;
                    }
                }
            }

            // 4. Validación de Cantidad
            var qtyText = fila.Cantidad.Trim().Replace(',', '.');
            decimal qty = 0m;
            var qtyValida = false;
            if (qtyText.Length == 0)
            {
                errores.Add(new(fila.NumeroFila, colQtyLetra, colQtyNum, "Cantidad", "Vacío",
                    "Campo obligatorio.",
                    modalidad == "Inicial"
                        ? "Ingresa el conteo inicial (0 o mayor, máx. 3 decimales)."
                        : "Ingresa una cantidad numérica mayor a 0 (máx. 3 decimales)."));
            }
            else if (!decimal.TryParse(qtyText, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out qty))
            {
                errores.Add(new(fila.NumeroFila, colQtyLetra, colQtyNum, "Cantidad", TruncarValor(fila.Cantidad),
                    "Tipo de dato incorrecto: se esperaba un número decimal.",
                    "Ingresa solo dígitos y punto decimal (ej. 10 o 10.500), sin letras ni símbolos."));
            }
            else if (qty < 0m)
            {
                errores.Add(new(fila.NumeroFila, colQtyLetra, colQtyNum, "Cantidad", fila.Cantidad,
                    "No se permiten cantidades negativas.",
                    modalidad == "Inicial"
                        ? "Ingresa un valor igual o mayor a 0."
                        : "Ingresa una cantidad mayor a 0."));
            }
            else if (modalidad == "Reposicion" && qty == 0m)
            {
                errores.Add(new(fila.NumeroFila, colQtyLetra, colQtyNum, "Cantidad", fila.Cantidad,
                    "En modalidad Reposición la cantidad debe ser mayor a cero.",
                    "Ingresa una cantidad positiva mayor a 0 o cambia a modalidad Carga inicial."));
            }
            else if (qty > MaximoValorNumerico)
            {
                errores.Add(new(fila.NumeroFila, colQtyLetra, colQtyNum, "Cantidad", fila.Cantidad,
                    $"Valor fuera del rango permitido (máximo {MaximoValorNumerico:N0}).",
                    $"Ingresa una cantidad menor o igual a {MaximoValorNumerico:N0}."));
            }
            else if (decimal.Round(qty, 3) != qty)
            {
                errores.Add(new(fila.NumeroFila, colQtyLetra, colQtyNum, "Cantidad", fila.Cantidad,
                    "Formato numérico incorrecto: excede el máximo de 3 decimales.",
                    "Redondea la cantidad a un máximo de 3 decimales (ej. 12.250)."));
            }
            else
            {
                qtyValida = true;
            }

            // 5. Validación de Unidad de medida (opcional, validada si se incluye)
            if (!fila.FormatoCompacto3Cols && fila.UnidadMedida.Length > 0 && fila.UnidadMedida.Length <= MaxLenUnidad)
            {
                if (!unidadesValidas.Contains(fila.UnidadMedida))
                {
                    errores.Add(new(fila.NumeroFila, "D", 4, "Unidad de medida", fila.UnidadMedida,
                        "Unidad de medida no válida.",
                        "Usa una unidad permitida (ej. Unidad, Libra, Kilogramo, Litro, Caja, Paquete, oz, ml, g)."));
                }
                else if (prodResuelto is not null && !string.Equals(prodResuelto.Unidad.Trim(), fila.UnidadMedida.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    errores.Add(new(fila.NumeroFila, "D", 4, "Unidad de medida", fila.UnidadMedida,
                        $"No coincide con la unidad del producto en el sistema («{prodResuelto.Unidad}»).",
                        $"Escribe «{prodResuelto.Unidad}» o deja vacía la columna D."));
                }
            }

            // 6. Validación de Categoría (opcional, validada si se incluye)
            if (!fila.FormatoCompacto3Cols && fila.Categoria.Length > 0 && fila.Categoria.Length <= MaxLenCategoria)
            {
                if (categoriasSet.Count > 0 && !categoriasSet.Contains(fila.Categoria))
                {
                    errores.Add(new(fila.NumeroFila, "E", 5, "Categoría", fila.Categoria,
                        "Categoría inexistente o inactiva en el sistema.",
                        "Usa una categoría activa del catálogo (ver hoja Instrucciones) o deja vacía la columna E."));
                }
                else if (prodResuelto is not null
                    && !string.IsNullOrWhiteSpace(prodResuelto.Categoria)
                    && !string.Equals(prodResuelto.Categoria.Trim(), fila.Categoria.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    errores.Add(new(fila.NumeroFila, "E", 5, "Categoría", fila.Categoria,
                        $"No coincide con la categoría asignada al producto («{prodResuelto.Categoria}»).",
                        $"Escribe «{prodResuelto.Categoria}» o deja vacía la columna E."));
                }
            }

            // 7. Validación de Costo unitario (opcional)
            var costText = fila.CostoUnitario.Trim().Replace(',', '.');
            var costo = prodResuelto is not null ? Math.Max(0m, prodResuelto.CostoUnitario) : 0m;
            var actualizarCosto = false;
            if (costText.Length > 0)
            {
                if (!decimal.TryParse(costText, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out costo))
                {
                    errores.Add(new(fila.NumeroFila, colCostLetra, colCostNum, "Costo unitario", TruncarValor(fila.CostoUnitario),
                        "Formato de precio/costo incorrecto: se esperaba un número decimal.",
                        "Ingresa solo números con punto decimal sin símbolo de moneda (ej. 15.50)."));
                }
                else if (costo < 0m)
                {
                    errores.Add(new(fila.NumeroFila, colCostLetra, colCostNum, "Costo unitario", fila.CostoUnitario,
                        "No se permiten costos unitarios negativos.",
                        "Ingresa un costo mayor o igual a 0, o deja la celda vacía."));
                }
                else if (costo > MaximoValorNumerico)
                {
                    errores.Add(new(fila.NumeroFila, colCostLetra, colCostNum, "Costo unitario", fila.CostoUnitario,
                        $"Valor fuera del rango permitido (máximo {MaximoValorNumerico:N0}).",
                        $"Ingresa un costo menor o igual a {MaximoValorNumerico:N0}."));
                }
                else if (decimal.Round(costo, 2) != costo)
                {
                    errores.Add(new(fila.NumeroFila, colCostLetra, colCostNum, "Costo unitario", fila.CostoUnitario,
                        "Formato de precio incorrecto: excede el máximo de 2 decimales.",
                        "Redondea el costo a un máximo de 2 decimales (ej. 15.50)."));
                }
                else
                {
                    actualizarCosto = true;
                }
            }

            // 8. Validación de existencia resultante
            if (prodResuelto is not null && qtyValida && modalidad is ("Inicial" or "Reposicion"))
            {
                var resultante = modalidad == "Inicial"
                    ? decimal.Round(qty, 3, MidpointRounding.AwayFromZero)
                    : decimal.Round(prodResuelto.Existencia + qty, 3, MidpointRounding.AwayFromZero);

                if (resultante > MaximoValorNumerico)
                {
                    errores.Add(new(fila.NumeroFila, colQtyLetra, colQtyNum, "Cantidad", fila.Cantidad,
                        "La existencia resultante excede el límite máximo permitido por el sistema.",
                        "Reduce la cantidad ingresada para mantenerse dentro del rango permitido."));
                }
                else if (errores.Count == erroresFilaInicial)
                {
                    var diferencia = decimal.Round(resultante - prodResuelto.Existencia, 3, MidpointRounding.AwayFromZero);
                    var displayCode = !string.IsNullOrWhiteSpace(prodResuelto.Codigo) ? prodResuelto.Codigo : prodResuelto.CodigoBarras;
                    validas.Add(new CargaInventarioFilaValidada(
                        fila.NumeroFila,
                        prodResuelto.Id,
                        prodResuelto.Nombre,
                        displayCode,
                        prodResuelto.Unidad,
                        prodResuelto.Existencia,
                        qty,
                        diferencia,
                        resultante,
                        costo,
                        actualizarCosto));
                }
            }

            if (esDuplicadoFila) duplicados++;
            if (errores.Count > erroresFilaInicial) filasConError++;
        }

        return new CargaInventarioAnalisisArchivo(
            safeName,
            lectura.Filas.Count,
            validas.Count,
            filasConError,
            duplicados,
            lectura.FilasVaciasOmitidas,
            lectura.FilaEjemploExcluida,
            validas,
            errores);
    }

    private static List<CargaInventarioProductoOpcion> BuscarCoincidenciasProducto(
        string key,
        IReadOnlyList<CargaInventarioProductoOpcion> catalogo)
    {
        var byCodeOrId = BuscarPorCodigoOId(key, catalogo);
        if (byCodeOrId.Count > 0) return byCodeOrId;
        return BuscarPorNombre(key, catalogo);
    }

    private static List<CargaInventarioProductoOpcion> BuscarPorCodigoOId(
        string key,
        IReadOnlyList<CargaInventarioProductoOpcion> catalogo)
    {
        var byId = catalogo.Where(p => string.Equals(p.Id, key, StringComparison.Ordinal)).ToList();
        if (byId.Count > 0) return byId;

        return catalogo.Where(p =>
            (!string.IsNullOrWhiteSpace(p.Codigo) && string.Equals(p.Codigo.Trim(), key, StringComparison.OrdinalIgnoreCase)) ||
            (!string.IsNullOrWhiteSpace(p.CodigoBarras) && string.Equals(p.CodigoBarras.Trim(), key, StringComparison.OrdinalIgnoreCase))).ToList();
    }

    private static List<CargaInventarioProductoOpcion> BuscarPorNombre(
        string key,
        IReadOnlyList<CargaInventarioProductoOpcion> catalogo) =>
        catalogo.Where(p => string.Equals(p.Nombre.Trim(), key, StringComparison.OrdinalIgnoreCase)).ToList();

    private static bool EsFilaEjemplo(int numeroFila, string colA, string colB)
    {
        if (numeroFila != 2) return false;
        if (string.Equals(colA, CodigoFilaEjemplo, StringComparison.OrdinalIgnoreCase)) return true;
        if (colA.StartsWith("EJEMPLO", StringComparison.OrdinalIgnoreCase)) return true;
        if (colB.Contains("FILA DE EJEMPLO", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static string TruncarValor(string v) => v.Length <= 80 ? v : v[..77] + "…";

    public static byte[] GenerarPlantillaCsv(IReadOnlyList<string>? categoriasActivas = null)
    {
        var catEjemplo = categoriasActivas?.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c)) ?? "Bebidas";
        var sb = new StringBuilder();
        sb.Append('\uFEFF');
        sb.AppendLine("codigo_o_sku,producto,cantidad,unidad_medida,categoria,costo_unitario");
        sb.AppendLine($"{CodigoFilaEjemplo},\"{ProductoFilaEjemplo}\",10.500,Unidad,\"{catEjemplo.Replace("\"", "\"\"")}\",15.00");
        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    public static byte[] GenerarPlantillaXlsx(IReadOnlyList<string>? categoriasActivas = null)
    {
        var specs = ObtenerEspecificacionColumnas(categoriasActivas);
        var catEjemplo = categoriasActivas?.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c)) ?? "Bebidas";
        var catsText = categoriasActivas is { Count: > 0 }
            ? string.Join(", ", categoriasActivas.Where(c => !string.IsNullOrWhiteSpace(c)).Distinct(StringComparer.OrdinalIgnoreCase))
            : "Consulta las categorías activas en Productos → Categorías.";
        var unidadesText = string.Join(", ", ReglasPresentaciones.UnidadesValidas);

        // Hoja 1: CargaInventario (Fila 1 encabezados teal, Fila 2 ejemplo ámbar excluida automáticamente)
        var sheet1Rows = new List<XlsxRowData>
        {
            new(1, 26, [
                new("A", "codigo_o_sku", 1),
                new("B", "producto", 1),
                new("C", "cantidad", 1),
                new("D", "unidad_medida", 1),
                new("E", "categoria", 1),
                new("F", "costo_unitario", 1)
            ]),
            new(2, 22, [
                new("A", CodigoFilaEjemplo, 2),
                new("B", ProductoFilaEjemplo, 2),
                new("C", "10.500", 2),
                new("D", "Unidad", 2),
                new("E", catEjemplo, 2),
                new("F", "15.00", 2)
            ])
        };

        // Hoja 2: Instrucciones (reglas reales y dinámicas del sistema)
        var sheet2Rows = new List<XlsxRowData>
        {
            new(1, 28, [new("A", "INSTRUCCIONES Y LIMITACIONES — CARGA MASIVA DE INVENTARIO", 4)]),
            new(2, 20, [new("A", "Lee estas reglas antes de llenar la hoja «CargaInventario». Los registros reales deben ingresarse a partir de la fila 3.", 3)]),
            new(4, 24, [
                new("A", "Columna", 1),
                new("B", "Encabezado exacto", 1),
                new("C", "Obligatoriedad", 1),
                new("D", "Tipo y longitud máx.", 1),
                new("E", "Formato, valores permitidos y rango", 1),
                new("F", "Ejemplo correcto", 1),
                new("G", "Descripción", 1)
            ])
        };

        var rIdx = 5;
        foreach (var s in specs)
        {
            sheet2Rows.Add(new(rIdx++, 34, [
                new("A", $"{s.Letra} ({s.Numero})", 3),
                new("B", s.Encabezado, 3),
                new("C", s.Obligatoriedad, 3),
                new("D", $"{s.TipoDato} · Máx. {s.LongitudMaxima}", 3),
                new("E", s.FormatoYRango, 3),
                new("F", s.Ejemplo, 3),
                new("G", s.Descripcion, 3)
            ]));
        }

        rIdx++;
        sheet2Rows.Add(new(rIdx++, 24, [new("A", "REGLAS GENERALES Y LIMITACIONES", 4)]));
        string[] reglas =
        [
            "1. No modifiques los nombres de los encabezados (fila 1) ni cambies el orden de las columnas A–F.",
            "2. La fila 2 de la hoja «CargaInventario» (resaltada en color amarillo) es únicamente de ejemplo: el sistema la excluye automáticamente al importar.",
            "3. Ingresa tus registros reales a partir de la fila 3. Las filas completamente vacías se omiten automáticamente.",
            $"4. Límite por archivo: máximo {MaximoFilas} registros reales y tamaño máximo de 2 MB en formato .xlsx o .csv.",
            "5. Duplicados: no repitas el mismo producto o código/SKU en dos filas del mismo archivo; consolida la cantidad en una sola fila.",
            "6. Modalidades: en «Reposición» la cantidad debe ser mayor a 0 y se suma al saldo actual; en «Carga inicial» se admite 0 y fija el saldo exacto.",
            $"7. Unidades de medida aceptadas: {unidadesText}.",
            $"8. Categorías activas actuales: {catsText}."
        ];
        foreach (var regla in reglas)
        {
            sheet2Rows.Add(new(rIdx++, 26, [new("A", regla, 3)]));
        }

        return BuildStyledXlsx([
            new("CargaInventario", [24, 38, 16, 20, 24, 18], sheet1Rows),
            new("Instrucciones", [16, 20, 20, 28, 44, 24, 48], sheet2Rows)
        ]);
    }

    public static byte[] GenerarReporteErroresXlsx(IReadOnlyList<CargaInventarioErrorCelda> errores, string? nombreArchivo = null)
    {
        var rows = new List<XlsxRowData>
        {
            new(1, 26, [
                new("A", $"REPORTE DE ERRORES DE IMPORTACIÓN{(string.IsNullOrWhiteSpace(nombreArchivo) ? "" : $" — {Path.GetFileName(nombreArchivo)}")}", 4)
            ]),
            new(2, 24, [
                new("A", "Fila", 5),
                new("B", "Columna", 5),
                new("C", "Campo", 5),
                new("D", "Valor ingresado", 5),
                new("E", "Motivo del error", 5),
                new("F", "Cómo corregir", 5)
            ])
        };

        var r = 3;
        foreach (var err in errores)
        {
            var colDesc = err.ColumnaNumero > 0 ? $"{err.ColumnaLetra} ({err.ColumnaNumero})" : err.ColumnaLetra;
            rows.Add(new(r++, 28, [
                new("A", err.Fila > 0 ? err.Fila.ToString(CultureInfo.InvariantCulture) : "—", 6),
                new("B", colDesc, 6),
                new("C", err.Campo, 3),
                new("D", string.IsNullOrWhiteSpace(err.Valor) ? "Vacío" : err.Valor, 6),
                new("E", err.Motivo, 6),
                new("F", err.ComoCorregir, 3)
            ]));
        }

        return BuildStyledXlsx([
            new("ErroresImportacion", [10, 14, 22, 28, 44, 48], rows)
        ]);
    }

    public static async Task<List<CargaInventarioFilaEntrada>> LeerArchivoAsync(
        Stream stream,
        string fileName,
        long length,
        CancellationToken ct)
    {
        if (length <= 0)
            throw new InvalidDataException("El archivo está vacío.");
        if (length > MaximoBytesArchivo)
            throw new InvalidDataException("El archivo excede el tamaño máximo permitido de 2 MB.");

        var ext = Path.GetExtension(fileName ?? "").ToLowerInvariant();
        LecturaArchivoDetallada lectura = ext switch
        {
            ".csv" => await LeerCsvDetalladoAsync(stream, ct),
            ".xlsx" => LeerXlsxDetallado(stream),
            _ => throw new InvalidDataException("Formato no admitido. Usa un archivo CSV (.csv) o Excel (.xlsx).")
        };

        if (lectura.ErroresEstructura.Count > 0)
            throw new InvalidDataException(lectura.ErroresEstructura[0].Motivo);
        if (lectura.Filas.Count == 0)
            throw new InvalidDataException("El archivo no contiene filas de productos.");
        if (lectura.Filas.Count > MaximoFilas)
            throw new InvalidDataException($"El archivo excede el máximo de {MaximoFilas} filas de productos.");

        return lectura.Filas
            .Select(f => new CargaInventarioFilaEntrada(
                f.CodigoOSku.Length > 0 ? f.CodigoOSku : f.Producto,
                f.Cantidad,
                f.CostoUnitario))
            .ToList();
    }

    private static async Task<LecturaArchivoDetallada> LeerCsvDetalladoAsync(Stream stream, CancellationToken ct)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        var rawLines = new List<(int RowNum, string Text)>();
        var lineNum = 0;
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            lineNum++;
            if (rawLines.Count == 0 && string.IsNullOrWhiteSpace(line)) continue;
            rawLines.Add((lineNum, line));
            if (rawLines.Count > MaximoFilas + 50)
                throw new InvalidDataException($"El archivo excede el máximo permitido de {MaximoFilas} filas de productos.");
        }

        if (rawLines.Count == 0)
            throw new InvalidDataException("El archivo CSV está vacío.");

        var headerLine = rawLines[0].Text.TrimStart('\uFEFF');
        var delimiter = headerLine.Contains(';') && !headerLine.Contains(',') ? ';' : ',';
        var headers = ParseCsvRow(headerLine, delimiter).Select(h => h.Trim().ToLowerInvariant()).ToList();

        var erroresHeader = ValidarEncabezados(headers, out var compacto3Cols);
        if (erroresHeader.Count > 0)
            return new([], erroresHeader, 0, false);

        var filas = new List<FilaCrudaArchivo>();
        var vacias = 0;
        var ejemploExcluido = false;

        for (var i = 1; i < rawLines.Count; i++)
        {
            var (numFila, text) = rawLines[i];
            if (string.IsNullOrWhiteSpace(text))
            {
                vacias++;
                continue;
            }
            var cells = ParseCsvRow(text, delimiter);
            string CellAt(int idx) => idx < cells.Count ? cells[idx].Trim() : "";

            if (compacto3Cols)
            {
                var a = CellAt(0);
                var b = CellAt(1);
                var c = CellAt(2);
                if (a.Length == 0 && b.Length == 0 && c.Length == 0) { vacias++; continue; }
                if (EsFilaEjemplo(numFila, a, "")) { ejemploExcluido = true; continue; }
                filas.Add(new(numFila, a, "", b, "", "", c, true));
            }
            else
            {
                var a = CellAt(0);
                var b = CellAt(1);
                var c = CellAt(2);
                var d = CellAt(3);
                var e = CellAt(4);
                var f = CellAt(5);
                if (a.Length == 0 && b.Length == 0 && c.Length == 0 && d.Length == 0 && e.Length == 0 && f.Length == 0)
                {
                    vacias++;
                    continue;
                }
                if (EsFilaEjemplo(numFila, a, b))
                {
                    ejemploExcluido = true;
                    continue;
                }
                filas.Add(new(numFila, a, b, c, d, e, f, false));
            }
        }

        return new(filas, [], vacias, ejemploExcluido);
    }

    // Costo: por presentación en empaques fijos; por unidad de control en la unidad base o en empaques variables.
    // ImporteTotal: alternativa al costo con el valor total de la línea. Sin ambos, la línea queda pendiente de valorización.
    private static readonly string[] ColumnasInicial = ["Codigo", "Presentacion", "Cantidad", "ContenidoReal", "Costo", "Lote", "Vencimiento", "ImporteTotal"];
    public static byte[] PlantillaInicial() => BuildStyledXlsx([
        new("Apertura", [22, 24, 16, 28, 20, 20, 22, 20],
            [new XlsxRowData(1, 26, ColumnasInicial.Select((s,i) => new XlsxCellData(((char)('A'+i)).ToString(), s, 1)).ToArray())])
    ]);

    public static List<CapturaInicial> LeerInicial(Stream stream)
    {
        var filas = new List<CapturaInicial>();
        LeerXlsxDetallado(stream, filas);
        if (filas.Count is 0 or > MaximoFilas) throw new InvalidDataException($"Usa entre 1 y {MaximoFilas} filas.");
        return filas;
    }

    private static LecturaArchivoDetallada LeerXlsxDetallado(Stream stream, List<CapturaInicial>? apertura = null)
    {
        try
        {
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
            var sheet = ResolverHojaPrincipal(zip)
                ?? throw new InvalidDataException("No se encontró la hoja «CargaInventario» ni la primera hoja del archivo Excel (.xlsx).");

            if (sheet.Length > 10_000_000)
                throw new InvalidDataException("La hoja de cálculo es demasiado grande para procesarse.");

            var xmlSettings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
            var shared = new List<string>();
            if (zip.GetEntry("xl/sharedStrings.xml") is { } stringsEntry)
            {
                if (stringsEntry.Length > 10_000_000)
                    throw new InvalidDataException("El archivo Excel excede el tamaño seguro de lectura.");
                using var sStream = stringsEntry.Open();
                using var sReader = XmlReader.Create(sStream, xmlSettings);
                var sDoc = XDocument.Load(sReader);
                shared = sDoc.Descendants()
                    .Where(x => x.Name.LocalName == "si")
                    .Select(x => string.Concat(x.Descendants().Where(y => y.Name.LocalName == "t").Select(y => y.Value)))
                    .ToList();
            }

            using var sheetStream = sheet.Open();
            using var sheetReader = XmlReader.Create(sheetStream, xmlSettings);
            var doc = XDocument.Load(sheetReader);
            var xmlRows = doc.Descendants().Where(x => x.Name.LocalName == "row").ToList();
            if (xmlRows.Count == 0)
                throw new InvalidDataException("La hoja Excel está vacía.");
            if (xmlRows.Count > MaximoFilas + 100)
                throw new InvalidDataException($"El archivo Excel excede el máximo permitido de {MaximoFilas} filas de productos.");

            string ReadCell(XElement row, string targetCol)
            {
                foreach (var cell in row.Elements().Where(x => x.Name.LocalName == "c"))
                {
                    var cellRef = (string?)cell.Attribute("r") ?? "";
                    var colLetters = ExtractColumnLetters(cellRef);
                    if (!string.Equals(colLetters, targetCol, StringComparison.OrdinalIgnoreCase)) continue;

                    var cellType = (string?)cell.Attribute("t");
                    if (cellType == "inlineStr")
                        return string.Concat(cell.Descendants().Where(x => x.Name.LocalName == "t").Select(x => x.Value)).Trim();

                    var raw = cell.Elements().FirstOrDefault(x => x.Name.LocalName == "v")?.Value
                        ?? string.Concat(cell.Descendants().Where(x => x.Name.LocalName == "t").Select(x => x.Value));
                    if (cellType == "s" && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var idx) && idx >= 0 && idx < shared.Count)
                        return shared[idx].Trim();
                    return raw.Trim();
                }
                return "";
            }

            var headerRow = xmlRows[0];
            if (apertura != null)
            {
                string[] Valores(XElement fila) => ColumnasInicial.Select((_,i) => ReadCell(fila, ((char)('A'+i)).ToString())).ToArray();
                if (!Valores(headerRow).SequenceEqual(ColumnasInicial, StringComparer.OrdinalIgnoreCase))
                    throw new InvalidDataException("Usa las columnas de la plantilla de inventario inicial.");
                foreach (var row in xmlRows.Skip(1))
                {
                    if (row.Descendants().Any(n => n.Name.LocalName == "f"))
                        throw new InvalidDataException("Pega valores en lugar de fórmulas.");
                    var v = Valores(row);
                    if (v.All(string.IsNullOrWhiteSpace)) continue;
                    decimal Numero(string texto) => decimal.TryParse(texto, System.Globalization.NumberStyles.AllowDecimalPoint,
                        System.Globalization.CultureInfo.InvariantCulture, out var valor) ? valor :
                        throw new InvalidDataException($"Cantidad o costo inválido para {v[0]}.");
                    DateOnly? vence = null;
                    if (v[6].Length > 0)
                    {
                        if (DateOnly.TryParseExact(v[6], "yyyy-MM-dd", out var fecha)) vence = fecha;
                        else if (int.TryParse(v[6], out var dias) && dias is > 60 and < 2958466)
                            vence = new DateOnly(1899,12,30).AddDays(dias);
                        else throw new InvalidDataException($"Vencimiento inválido para {v[0]}. Usa AAAA-MM-DD.");
                    }
                    apertura.Add(new(v[0], v[1], Numero(v[2]), v[3], v[4].Length == 0 ? null : Numero(v[4]), v[5], vence,
                        v[7].Length == 0 ? null : Numero(v[7])));
                }
                return new([], [], 0, false);
            }
            var headerCols = new List<string>
            {
                ReadCell(headerRow, "A").TrimStart('\uFEFF').ToLowerInvariant(),
                ReadCell(headerRow, "B").ToLowerInvariant(),
                ReadCell(headerRow, "C").ToLowerInvariant(),
                ReadCell(headerRow, "D").ToLowerInvariant(),
                ReadCell(headerRow, "E").ToLowerInvariant(),
                ReadCell(headerRow, "F").ToLowerInvariant()
            };
            while (headerCols.Count > 0 && headerCols[^1].Length == 0)
                headerCols.RemoveAt(headerCols.Count - 1);

            var erroresHeader = ValidarEncabezados(headerCols, out var compacto3Cols);
            if (erroresHeader.Count > 0)
                return new([], erroresHeader, 0, false);

            var filas = new List<FilaCrudaArchivo>();
            var vacias = 0;
            var ejemploExcluido = false;
            var ultimaFilaVista = 1;

            for (var i = 1; i < xmlRows.Count; i++)
            {
                var xmlRow = xmlRows[i];
                var numFila = int.TryParse((string?)xmlRow.Attribute("r"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedRow) && parsedRow > 0
                    ? parsedRow
                    : ultimaFilaVista + 1;

                if (numFila > ultimaFilaVista + 1)
                    vacias += numFila - ultimaFilaVista - 1;
                ultimaFilaVista = numFila;

                if (compacto3Cols)
                {
                    var a = ReadCell(xmlRow, "A");
                    var b = ReadCell(xmlRow, "B");
                    var c = ReadCell(xmlRow, "C");
                    if (a.Length == 0 && b.Length == 0 && c.Length == 0) { vacias++; continue; }
                    if (EsFilaEjemplo(numFila, a, "")) { ejemploExcluido = true; continue; }
                    filas.Add(new(numFila, a, "", b, "", "", c, true));
                }
                else
                {
                    var a = ReadCell(xmlRow, "A");
                    var b = ReadCell(xmlRow, "B");
                    var c = ReadCell(xmlRow, "C");
                    var d = ReadCell(xmlRow, "D");
                    var e = ReadCell(xmlRow, "E");
                    var f = ReadCell(xmlRow, "F");
                    if (a.Length == 0 && b.Length == 0 && c.Length == 0 && d.Length == 0 && e.Length == 0 && f.Length == 0)
                    {
                        vacias++;
                        continue;
                    }
                    if (EsFilaEjemplo(numFila, a, b))
                    {
                        ejemploExcluido = true;
                        continue;
                    }
                    filas.Add(new(numFila, a, b, c, d, e, f, false));
                }
            }

            return new(filas, [], vacias, ejemploExcluido);
        }
        catch (InvalidDataException) { throw; }
        catch (Exception ex) when (ex is XmlException or InvalidOperationException)
        {
            throw new InvalidDataException("El archivo Excel (.xlsx) está dañado o tiene un formato XML inválido.");
        }
    }

    private static ZipArchiveEntry? ResolverHojaPrincipal(ZipArchive zip)
    {
        try
        {
            var wbEntry = zip.GetEntry("xl/workbook.xml");
            var relsEntry = zip.GetEntry("xl/_rels/workbook.xml.rels");
            if (wbEntry is not null && relsEntry is not null)
            {
                var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
                using var wbStream = wbEntry.Open();
                using var wbReader = XmlReader.Create(wbStream, settings);
                var wbDoc = XDocument.Load(wbReader);
                var sheets = wbDoc.Descendants().Where(x => x.Name.LocalName == "sheet").ToList();
                var targetSheet = sheets.FirstOrDefault(s =>
                    string.Equals((string?)s.Attribute("name"), "CargaInventario", StringComparison.OrdinalIgnoreCase))
                    ?? sheets.FirstOrDefault();

                var rId = targetSheet?.Attributes().FirstOrDefault(a => a.Name.LocalName == "id")?.Value;
                if (!string.IsNullOrWhiteSpace(rId))
                {
                    using var rStream = relsEntry.Open();
                    using var rReader = XmlReader.Create(rStream, settings);
                    var rDoc = XDocument.Load(rReader);
                    var target = rDoc.Descendants()
                        .Where(x => x.Name.LocalName == "Relationship" && (string?)x.Attribute("Id") == rId)
                        .Select(x => (string?)x.Attribute("Target"))
                        .FirstOrDefault();
                    if (!string.IsNullOrWhiteSpace(target))
                    {
                        var normalized = target.TrimStart('/').StartsWith("xl/", StringComparison.OrdinalIgnoreCase)
                            ? target.TrimStart('/')
                            : "xl/" + target.TrimStart('/');
                        if (zip.GetEntry(normalized) is { } found) return found;
                    }
                }
            }
        }
        catch
        {
            // Respaldo seguro a sheet1.xml
        }

        return zip.GetEntry("xl/worksheets/sheet1.xml");
    }

    private static List<CargaInventarioErrorCelda> ValidarEncabezados(List<string> headers, out bool compacto3Cols)
    {
        compacto3Cols = false;
        var errores = new List<CargaInventarioErrorCelda>();

        // Compatibilidad con plantilla compacta de 2–3 columnas (codigo_o_sku, cantidad, costo_unitario)
        if (headers.Count is 2 or 3
            && headers[0] == "codigo_o_sku"
            && headers[1] == "cantidad"
            && (headers.Count == 2 || headers[2] == "costo_unitario"))
        {
            compacto3Cols = true;
            return errores;
        }

        // Plantilla oficial de 6 columnas (A..F)
        var letras = new[] { "A", "B", "C", "D", "E", "F" };
        for (var i = 0; i < EncabezadosOficiales.Length; i++)
        {
            var esperado = EncabezadosOficiales[i];
            var actual = i < headers.Count ? headers[i] : "";
            if (!string.Equals(actual, esperado, StringComparison.OrdinalIgnoreCase))
            {
                errores.Add(new CargaInventarioErrorCelda(
                    1,
                    letras[i],
                    i + 1,
                    $"Encabezado columna {letras[i]}",
                    actual.Length == 0 ? "Vacío" : actual,
                    $"Encabezado incorrecto o columna faltante (se esperaba «{esperado}»).",
                    "No modifiques los encabezados ni el orden de las columnas. Descarga la plantilla oficial de inventario."));
            }
        }

        return errores;
    }

    private static List<string> ParseCsvRow(string line, char delimiter)
    {
        var fields = new List<string>(6);
        var current = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (inQuotes)
            {
                if (ch == '"')
                {
                    if (i + 1 < line.Length && line[i + 1] == '"')
                    {
                        current.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    current.Append(ch);
                }
            }
            else if (ch == '"')
            {
                inQuotes = true;
            }
            else if (ch == delimiter)
            {
                fields.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(ch);
            }
        }

        if (inQuotes)
            throw new InvalidDataException("El archivo CSV contiene comillas sin cerrar.");

        fields.Add(current.ToString());
        return fields;
    }

    private static string ExtractColumnLetters(string cellRef)
    {
        var len = 0;
        while (len < cellRef.Length && char.IsLetter(cellRef[len])) len++;
        return len == 0 ? "" : cellRef[..len];
    }

    private sealed record XlsxCellData(string Col, string Value, int StyleIndex);
    private sealed record XlsxRowData(int RowNumber, int Height, IReadOnlyList<XlsxCellData> Cells);
    private sealed record XlsxSheetData(string Name, IReadOnlyList<double> ColWidths, IReadOnlyList<XlsxRowData> Rows);

    private static byte[] BuildStyledXlsx(IReadOnlyList<XlsxSheetData> sheets)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var contentTypes = new StringBuilder();
            contentTypes.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            contentTypes.Append("<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">");
            contentTypes.Append("<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>");
            contentTypes.Append("<Default Extension=\"xml\" ContentType=\"application/xml\"/>");
            contentTypes.Append("<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>");
            contentTypes.Append("<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>");
            for (var i = 0; i < sheets.Count; i++)
                contentTypes.Append($"<Override PartName=\"/xl/worksheets/sheet{i + 1}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>");
            contentTypes.Append("</Types>");
            WriteZipEntry(zip, "[Content_Types].xml", contentTypes.ToString());

            WriteZipEntry(zip, "_rels/.rels",
                "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/>" +
                "</Relationships>");

            var wb = new StringBuilder();
            wb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            wb.Append("<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets>");
            var wbRels = new StringBuilder();
            wbRels.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            wbRels.Append("<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">");

            for (var i = 0; i < sheets.Count; i++)
            {
                var rId = $"rId{i + 1}";
                wb.Append($"<sheet name=\"{XmlEscape(sheets[i].Name)}\" sheetId=\"{i + 1}\" r:id=\"{rId}\"/>");
                wbRels.Append($"<Relationship Id=\"{rId}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet{i + 1}.xml\"/>");
            }
            wbRels.Append($"<Relationship Id=\"rId{sheets.Count + 1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>");
            wb.Append("</sheets></workbook>");
            wbRels.Append("</Relationships>");

            WriteZipEntry(zip, "xl/workbook.xml", wb.ToString());
            WriteZipEntry(zip, "xl/_rels/workbook.xml.rels", wbRels.ToString());
            WriteZipEntry(zip, "xl/styles.xml", BuildStylesXml());

            for (var i = 0; i < sheets.Count; i++)
                WriteZipEntry(zip, $"xl/worksheets/sheet{i + 1}.xml", BuildWorksheetXml(sheets[i]));
        }
        return ms.ToArray();
    }

    private static string BuildStylesXml() =>
        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
        "<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">" +
        "<fonts count=\"5\">" +
        "<font><sz val=\"11\"/><color rgb=\"FF193044\"/><name val=\"Calibri\"/></font>" +
        "<font><b/><sz val=\"11\"/><color rgb=\"FFFFFFFF\"/><name val=\"Calibri\"/></font>" +
        "<font><b/><i/><sz val=\"11\"/><color rgb=\"FF7A4F01\"/><name val=\"Calibri\"/></font>" +
        "<font><b/><sz val=\"12\"/><color rgb=\"FF1E6468\"/><name val=\"Calibri\"/></font>" +
        "<font><b/><sz val=\"11\"/><color rgb=\"FF9B1C1C\"/><name val=\"Calibri\"/></font>" +
        "</fonts>" +
        "<fills count=\"7\">" +
        "<fill><patternFill patternType=\"none\"/></fill>" +
        "<fill><patternFill patternType=\"gray125\"/></fill>" +
        "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FF1E6468\"/><bgColor indexed=\"64\"/></patternFill></fill>" +
        "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFFFF4CC\"/><bgColor indexed=\"64\"/></patternFill></fill>" +
        "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFEEF6F6\"/><bgColor indexed=\"64\"/></patternFill></fill>" +
        "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FF9B1C1C\"/><bgColor indexed=\"64\"/></patternFill></fill>" +
        "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFFFF5F5\"/><bgColor indexed=\"64\"/></patternFill></fill>" +
        "</fills>" +
        "<borders count=\"3\">" +
        "<border><left/><right/><top/><bottom/><diagonal/></border>" +
        "<border><left style=\"thin\"><color rgb=\"FFCBD5E1\"/></left><right style=\"thin\"><color rgb=\"FFCBD5E1\"/></right><top style=\"thin\"><color rgb=\"FFCBD5E1\"/></top><bottom style=\"thin\"><color rgb=\"FFCBD5E1\"/></bottom><diagonal/></border>" +
        "<border><left style=\"thin\"><color rgb=\"FFD9A726\"/></left><right style=\"thin\"><color rgb=\"FFD9A726\"/></right><top style=\"thin\"><color rgb=\"FFD9A726\"/></top><bottom style=\"medium\"><color rgb=\"FFD9A726\"/></bottom><diagonal/></border>" +
        "</borders>" +
        "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>" +
        "<cellXfs count=\"7\">" +
        "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>" +
        "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"2\" borderId=\"1\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\" wrapText=\"1\"/></xf>" +
        "<xf numFmtId=\"0\" fontId=\"2\" fillId=\"3\" borderId=\"2\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\" wrapText=\"1\"/></xf>" +
        "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"1\" xfId=\"0\" applyFont=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"top\" wrapText=\"1\"/></xf>" +
        "<xf numFmtId=\"0\" fontId=\"3\" fillId=\"4\" borderId=\"1\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\" wrapText=\"1\"/></xf>" +
        "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"5\" borderId=\"1\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\" wrapText=\"1\"/></xf>" +
        "<xf numFmtId=\"0\" fontId=\"4\" fillId=\"6\" borderId=\"1\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"top\" wrapText=\"1\"/></xf>" +
        "</cellXfs>" +
        "</styleSheet>";

    private static string BuildWorksheetXml(XlsxSheetData sheet)
    {
        var sb = new StringBuilder();
        sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
        sb.Append("<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">");
        if (sheet.ColWidths.Count > 0)
        {
            sb.Append("<cols>");
            for (var i = 0; i < sheet.ColWidths.Count; i++)
            {
                var w = sheet.ColWidths[i].ToString("0.##", CultureInfo.InvariantCulture);
                sb.Append($"<col min=\"{i + 1}\" max=\"{i + 1}\" width=\"{w}\" customWidth=\"1\"/>");
            }
            sb.Append("</cols>");
        }
        sb.Append("<sheetData>");
        foreach (var row in sheet.Rows)
        {
            sb.Append($"<row r=\"{row.RowNumber}\" ht=\"{row.Height}\" customHeight=\"1\">");
            foreach (var cell in row.Cells)
            {
                sb.Append($"<c r=\"{cell.Col}{row.RowNumber}\" s=\"{cell.StyleIndex}\" t=\"inlineStr\"><is><t xml:space=\"preserve\">{XmlEscape(cell.Value)}</t></is></c>");
            }
            sb.Append("</row>");
        }
        sb.Append("</sheetData></worksheet>");
        return sb.ToString();
    }

    private static string XmlEscape(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var sb = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            switch (ch)
            {
                case '&': sb.Append("&amp;"); break;
                case '<': sb.Append("&lt;"); break;
                case '>': sb.Append("&gt;"); break;
                case '"': sb.Append("&quot;"); break;
                case '\'': sb.Append("&apos;"); break;
                default:
                    if (ch >= 0x20 || ch is '\t' or '\n' or '\r') sb.Append(ch);
                    break;
            }
        }
        return sb.ToString();
    }

    private static void WriteZipEntry(ZipArchive zip, string path, string content)
    {
        var entry = zip.CreateEntry(path, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(content);
    }
}

public interface ICargaInventarioRepository
{
    Task<CargaInventarioContexto> PrepararAsync(string? sucursalId, ActorInventario actor, CancellationToken ct);
    Task<CargaInventarioProductoOpcion> CrearProductoRapidoAsync(CrearProductoRapidoCargaDatos datos, ActorInventario actor, CancellationToken ct);
    Task<ConfirmarCargaInventarioResultado> ConfirmarAsync(ConfirmarCargaInventarioDatos datos, ActorInventario actor, CancellationToken ct);
    Task<CargaInventarioDetalleResultado?> ObtenerDetalleAsync(string cargaId, ActorInventario actor, CancellationToken ct);
}

public sealed class GestionarCargaInventario(ICargaInventarioRepository repo)
{
    public Task<CargaInventarioContexto> PrepararAsync(string? sucursalId, ActorInventario actor, CancellationToken ct) =>
        repo.PrepararAsync(sucursalId, actor, ct);

    public Task<CargaInventarioProductoOpcion> CrearProductoRapidoAsync(CrearProductoRapidoCargaDatos datos, ActorInventario actor, CancellationToken ct) =>
        repo.CrearProductoRapidoAsync(datos, actor, ct);

    public Task<ConfirmarCargaInventarioResultado> ConfirmarAsync(ConfirmarCargaInventarioDatos datos, ActorInventario actor, CancellationToken ct) =>
        repo.ConfirmarAsync(datos, actor, ct);

    public Task<CargaInventarioDetalleResultado?> ObtenerDetalleAsync(string cargaId, ActorInventario actor, CancellationToken ct) =>
        repo.ObtenerDetalleAsync(cargaId, actor, ct);
}
