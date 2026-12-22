namespace ControlOperativo.Web.Models;

public sealed record SucursalSwitcherItem(string Id,string Nombre,string Url,bool Seleccionada);
public sealed record SucursalSwitcherViewModel(string NombreActual,IReadOnlyList<SucursalSwitcherItem> Sucursales,string TodasUrl,string AdministrarUrl,bool EsSuperadmin);
