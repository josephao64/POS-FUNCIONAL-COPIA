namespace ControlOperativo.Domain.Entities;

public static class AreaPreparacionConstantes
{
    public const string CocinaGeneralId = "cocina-general";
    public const string CocinaGeneralNombre = "Cocina";
}

public sealed class AreaPreparacion
{
    public string Id { get; set; } = "";
    public string Nombre { get; set; } = "";
    public string Descripcion { get; set; } = "";
    public bool EsPredeterminada { get; set; }
    public bool Activa { get; set; } = true;
    public int Orden { get; set; } = 10;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class AreaPreparacionSucursal
{
    public string SucursalId { get; set; } = "";
    public string AreaId { get; set; } = "";
    public string Impresora { get; set; } = "";
    public string ImpresoraModo { get; set; } = "";
    public string MetodoEntrega { get; set; } = "";
    public string OrigenImpresion { get; set; } = "";
    public string TonoAlerta { get; set; } = "Clasico";
    public int IntervaloMs { get; set; } = 2200;
    public int VolumenAlerta { get; set; } = 60;
    public bool? SonidoNuevaOrden { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class ProductoImpresoraComanda
{
    public string SucursalId { get; set; } = "";
    public string ProductoId { get; set; } = "";
    public string Impresora { get; set; } = "";
    public string ImpresoraModo { get; set; } = "";
    public bool UsarHerencia { get; set; }
    public DateTime UpdatedAt { get; set; }
}
