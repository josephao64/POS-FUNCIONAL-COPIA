using ControlOperativo.Application.Abstractions;

namespace ControlOperativo.Web.Models;

public sealed class CargaInventarioFilaForm
{
    public string Producto { get; set; } = "";
    public string Cantidad { get; set; } = "";
    public string Costo { get; set; } = "";
    public string? ExistenciaVistaPrevia { get; set; }
}

public sealed class CargaInventarioForm
{
    public string SucursalId { get; set; } = "";
    public string Modalidad { get; set; } = "Reposicion";
    public string OperacionId { get; set; } = Guid.NewGuid().ToString("D");
    public string Origen { get; set; } = "manual";
    public string? NombreArchivo { get; set; }
    public List<CargaInventarioFilaForm> Filas { get; set; } = [];
    public IFormFile? Archivo { get; set; }
}

public sealed class ReporteErroresCargaForm
{
    public string? NombreArchivo { get; set; }
    public string ErroresJson { get; set; } = "[]";
}

public sealed class ProductoRapidoCargaForm
{
    public string SucursalId { get; set; } = "";
    public string Nombre { get; set; } = "";
    public string Tipo { get; set; } = "NoTransformado";
    public string Unidad { get; set; } = "Unidad";
    public string? Categoria { get; set; }
    public string? Codigo { get; set; }
    public string? CodigoBarras { get; set; }
    public string? PrecioVenta { get; set; }
    public string? CostoUnitario { get; set; }
    public bool Vendible { get; set; } = true;
}

public sealed class CargaInventarioPageViewModel
{
    public CargaInventarioForm Form { get; set; } = new();
    public string SucursalId { get; set; } = "";
    public string PestanaActiva { get; set; } = "manual";
    public bool EsSuperadmin { get; set; }
    public IReadOnlyList<SucursalOpcion> Sucursales { get; set; } = [];
    public IReadOnlyList<CargaInventarioProductoOpcion> Productos { get; set; } = [];
    public IReadOnlyList<string> CategoriasActivas { get; set; } = [];
    public IReadOnlyList<CargaInventarioColumnaSpec> EspecificacionColumnas { get; set; } = [];
    public IReadOnlyList<CargaInventarioFilaValidada> VistaPrevia { get; set; } = [];
    public IReadOnlyList<CargaInventarioHistorialItem> Historial { get; set; } = [];
    public CargaInventarioAnalisisArchivo? AnalisisArchivo { get; set; }
    public List<string> Errores { get; set; } = [];
    public string? AvisoImportacion { get; set; }
    public bool Confirmable { get; set; }
    public bool VistaPreviaGenerada { get; set; }
}
