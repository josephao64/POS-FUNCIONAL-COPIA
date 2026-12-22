using System.ComponentModel.DataAnnotations;
using ControlOperativo.Application.Abstractions;

namespace ControlOperativo.Web.Models;

public sealed class BancosViewModel
{
    [DataType(DataType.Date)] public DateOnly Desde { get; set; } = new(DateTime.UtcNow.AddHours(-6).Year, DateTime.UtcNow.AddHours(-6).Month, 1);
    [DataType(DataType.Date)] public DateOnly Hasta { get; set; } = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));
    public string? CuentaId { get; set; }
    public string? SucursalId { get; set; }
    public string? Naturaleza { get; set; }
    public bool IncluirAnulados { get; set; }
    public IReadOnlyList<CuentaBancariaResumen> Cuentas { get; set; } = [];
    public IReadOnlyList<MovimientoBancarioResumen> Movimientos { get; set; } = [];
    public IReadOnlyList<SucursalOpcion> Sucursales { get; set; } = [];
    public bool EsSuperadmin { get; set; }
}

public sealed class CuentaBancariaFormViewModel
{
    [Required, StringLength(80)] public string Banco { get; set; } = "";
    [StringLength(120)] public string? Nombre { get; set; }
    [Required, StringLength(60)] public string Numero { get; set; } = "";
    [Required] public string TipoCuenta { get; set; } = "Monetaria";
    [Range(typeof(decimal), "0", "999999999999.99")] public decimal SaldoInicial { get; set; }
    public bool Activa { get; set; } = true;
    public string[] Sucursales { get; set; } = [];
}

public sealed class MovimientoBancarioFormViewModel
{
    [Required] public string CuentaId { get; set; } = "";
    [Required, DataType(DataType.Date)] public DateOnly? Fecha { get; set; }
    [Required] public string Tipo { get; set; } = "otro_ingreso";
    [Range(typeof(decimal), "0.01", "999999999999.99")] public decimal Monto { get; set; }
    [Required, StringLength(300)] public string Descripcion { get; set; } = "";
    [StringLength(100)] public string? Referencia { get; set; }
    public string? SucursalId { get; set; }
    public string? CuentaDestinoId { get; set; }
}

public sealed class CierresBancariosViewModel
{
    public string? CuentaId { get; set; }
    [DataType(DataType.Date)] public DateOnly Mes { get; set; } = new DateOnly(DateTime.UtcNow.AddHours(-6).Year, DateTime.UtcNow.AddHours(-6).Month, 1).AddMonths(-1);
    public decimal? SaldoBanco { get; set; }
    public string Observacion { get; set; } = "";
    public CierreBancarioPreview? Preview { get; set; }
    public IReadOnlyList<CuentaBancariaResumen> Cuentas { get; set; } = [];
    public IReadOnlyList<CierreBancarioResumen> Cierres { get; set; } = [];
}
