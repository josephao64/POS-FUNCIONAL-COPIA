namespace ControlOperativo.Web.Models;

public sealed class HistorialConfig
{
    public string Periodo { get; set; } = "Dia";
    public int Horas { get; set; } = 24;
    public int? ConservacionDias { get; set; }
}

public sealed record HistorialConsulta(string Empresa, string Sucursal = "", string Area = "",
    string Numero = "", string Mesa = "", string Estado = "", string Usuario = "",
    string Desde = "", string Hasta = "", int Offset = 0, int Limite = 101);

public sealed record HistorialArea(string Id, string Nombre);
