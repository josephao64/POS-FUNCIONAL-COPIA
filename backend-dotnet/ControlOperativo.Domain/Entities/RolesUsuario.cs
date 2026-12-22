namespace ControlOperativo.Domain.Entities;

public static class RolesUsuario
{
    public static string Etiqueta(string? rol) => rol switch
    {
        "superadmin" => "Superadministrador",
        "admin" => "Administración",
        "viewer" => "Cajero",
        "encargado" => "Encargado de sucursal",
        "inventario" => "Bodega Central",
        "produccion" => "Producción",
        "cocina" => "Cocina",
        "abastecimiento" => "Abastecimiento de sucursal",
        _ => rol ?? ""
    };
}
