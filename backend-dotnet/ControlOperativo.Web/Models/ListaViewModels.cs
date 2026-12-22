namespace ControlOperativo.Web.Models;

/// <summary>Filtro rápido de la vista de listas: <c>Valor</c> es "all" o "clave:valor" sobre los data-* de cada fila.</summary>
public sealed record ListaFiltro(string Etiqueta, string Valor, int Cantidad, bool Activo = false);

/// <summary>Barra compartida (búsqueda en el navegador + filtros rápidos + conteo) de <c>_ListaHerramientas</c>.</summary>
public sealed class ListaHerramientas
{
    public string Buscador { get; init; } = "Buscar…";
    public string Etiqueta { get; init; } = "Buscar en la lista";
    public IReadOnlyList<ListaFiltro> Filtros { get; init; } = [];
    public int Total { get; init; }
    public string Unidad { get; init; } = "registros";
}

/// <summary>Estado vacío compartido de <c>_ListaVacia</c>.</summary>
public sealed record ListaVacia(string Titulo, string Detalle, bool SoloFiltro = false);
