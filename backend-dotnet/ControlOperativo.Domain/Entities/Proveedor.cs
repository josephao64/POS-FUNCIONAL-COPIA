namespace ControlOperativo.Domain.Entities;

public sealed class Proveedor
{
    public string Id { get; set; } = "";
    public string Nombre { get; set; } = "";
    public string NombreComercial { get; set; } = "";
    public string Nit { get; set; } = "";
    public string Telefono { get; set; } = "";
    public string Contacto { get; set; } = "";
    public string Direccion { get; set; } = "";
    public string Observaciones { get; set; } = "";
    public int DiasCredito { get; set; }
    public bool Activo { get; set; }
    public string? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class ProveedorCuentaBancaria
{
    public string Id { get; set; } = "";
    public string ProveedorId { get; set; } = "";
    public string Banco { get; set; } = "";
    public string Numero { get; set; } = "";
    public string Titular { get; set; } = "";
    public bool Activa { get; set; }
    public string? CreatedByJson { get; set; }
    public DateTime CreatedAt { get; set; }
}
