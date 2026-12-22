using System.ComponentModel.DataAnnotations;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;

namespace ControlOperativo.Web.Models;

public sealed class TomasInventarioViewModel
{
    public string SucursalId { get; set; } = "";
    public bool EsBodega { get; set; }
    public IReadOnlyList<SucursalOpcion> Sucursales { get; set; } = [];
    public IReadOnlyList<CategoriaOpcion> Categorias { get; set; } = [];
    public IReadOnlyList<TomaInventario> Tomas { get; set; } = [];
}
public sealed class CrearTomaForm
{
    [Required] public string SucursalId { get; set; } = "";
    [Required, StringLength(200)] public string Nombre { get; set; } = "";
    public string? Categoria { get; set; }
}
public sealed class ContarTomaForm
{
    public int Revision { get; set; }
    [Required] public string? Contado { get; set; }
    [StringLength(500)] public string? Comentario { get; set; }
}
