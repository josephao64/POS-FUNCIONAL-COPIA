namespace ControlOperativo.Application.Abstractions;

public sealed record FiltroReporteMensual(string EmpresaId, IReadOnlyList<string> SucursalIds, int Ano, int Mes,
    string Metodo = "", string Modalidad = "", string Cajero = "", string Estado = "", DateOnly? Desde = null,
    DateOnly? Hasta = null, string Proveedor = "", string Categoria = "", string Buscar = "");
public sealed record IndicadorMensual(string Clave, string Titulo, decimal? Valor, string Unidad,
    string Descripcion, string Seccion);
public sealed record ColumnaMensual(string Clave, string Titulo, string Tipo = "texto");
public sealed record FilaMensual(string Id, IReadOnlyDictionary<string, object?> Valores, string Detalle = "");
public sealed record DatoGraficoMensual(string Nombre, decimal Valor);
public sealed record GraficoMensual(string Titulo, IReadOnlyList<DatoGraficoMensual> Datos);
public sealed record SeccionMensual(string Clave, string Titulo, IReadOnlyList<IndicadorMensual> Indicadores,
    IReadOnlyList<ColumnaMensual> Columnas, IReadOnlyList<FilaMensual> Filas,
    IReadOnlyList<GraficoMensual> Graficos, IReadOnlyList<string> Notas);
public sealed record ReporteMensual(DateOnly Desde, DateOnly Hasta, DateTime GeneradoAt,
    IReadOnlyList<SeccionMensual> Secciones);

public interface IReporteMensualRepository
{
    Task<ReporteMensual> ConsultarAsync(FiltroReporteMensual filtro, CancellationToken ct);
}
