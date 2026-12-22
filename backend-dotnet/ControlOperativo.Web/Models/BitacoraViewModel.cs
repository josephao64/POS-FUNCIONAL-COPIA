using System.ComponentModel.DataAnnotations;
using ControlOperativo.Application.Abstractions;

namespace ControlOperativo.Web.Models;

public sealed class BitacoraViewModel
{
    [DataType(DataType.Date)] public DateOnly? Desde { get; set; }
    [DataType(DataType.Date)] public DateOnly? Hasta { get; set; }
    public string? SucursalId { get; set; }
    public string? UsuarioUid { get; set; }
    public string? Modulo { get; set; }
    public string? Accion { get; set; }
    public string? Resultado { get; set; }
    [StringLength(100)] public string? Texto { get; set; }
    public int Pagina { get; set; } = 1;
    public int PorPagina { get; set; } = 50;
    public BitacoraPagina? Datos { get; set; }
    public BitacoraOpciones? Opciones { get; set; }
}
