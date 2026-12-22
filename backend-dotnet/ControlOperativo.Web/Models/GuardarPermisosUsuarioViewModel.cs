using System.ComponentModel.DataAnnotations;

namespace ControlOperativo.Web.Models;

public sealed class GuardarPermisosUsuarioViewModel
{
    public string Uid { get; set; } = "";
    public List<string> Permisos { get; set; } = [];
    public List<string> Sucursales { get; set; } = [];
}
