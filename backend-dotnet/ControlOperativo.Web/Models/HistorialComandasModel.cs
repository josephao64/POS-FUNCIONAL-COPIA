namespace ControlOperativo.Web.Models;

public sealed class HistorialComandaFila
{
    public string Id { get; set; } = "";
    public long Numero { get; set; }
    public string Sucursal { get; set; } = "";
    public string Mesa { get; set; } = "";
    public string Modalidad { get; set; } = "";
    public string Estacion { get; set; } = "";
    public string Estado { get; set; } = "";
    public string Productos { get; set; } = "";
    public string Responsable { get; set; } = "";
    public DateTime Generada { get; set; }
    public DateTime? Enviada { get; set; }
    public DateTime? Recibida { get; set; }
    public DateTime? Lista { get; set; }
    public DateTime? Entregada { get; set; }
    public long? DuracionSegundos => TiempoHistorialComanda.DuracionSegundos(Enviada, Lista);
}

public static class TiempoHistorialComanda
{
    public static long? DuracionSegundos(DateTime? enviada, DateTime? lista) =>
        enviada.HasValue && lista.HasValue && lista.Value >= enviada.Value
            ? (long)(lista.Value - enviada.Value).TotalSeconds
            : null;
}

public sealed class HistorialEventoFila
{
    public string Tipo { get; set; } = "";
    public string Usuario { get; set; } = "";
    public DateTime? Fecha { get; set; }
}

public sealed class HistorialComandasModel
{
    public string Numero { get; init; } = "";
    public string SucursalId { get; init; } = "";
    public string Mesa { get; init; } = "";
    public string Desde { get; init; } = "";
    public string Hasta { get; init; } = "";
    public string Estado { get; init; } = "";
    public string Usuario { get; init; } = "";
    public string Area { get; init; } = "";
    public string Periodo { get; init; } = "";
    public HistorialConfig Config { get; init; } = new();
    public bool PuedeConfigurar { get; init; }
    public IReadOnlyList<HistorialArea> Areas { get; init; } = [];
    public int Pagina { get; init; } = 1;
    public bool HayMas { get; init; }
    public bool PuedeElegirSucursal { get; init; }
    public IReadOnlyList<SucursalHistorialOpcion> Sucursales { get; init; } = [];
    public IReadOnlyList<HistorialComandaFila> Comandas { get; init; } = [];
    public HistorialComandaFila? Seleccionada { get; init; }
    public IReadOnlyList<HistorialEventoFila> Eventos { get; init; } = [];
    public static readonly string[] Estados = ["Pendiente", "En proceso", "Listo para entregar", "Entregada", "Completado", "Cancelado"];
}

public sealed record SucursalHistorialOpcion(string Id, string Nombre);
