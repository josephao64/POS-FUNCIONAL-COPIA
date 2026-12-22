namespace ControlOperativo.Domain.Entities;

public sealed class Sucursal
{
    private Sucursal() { }

    public string Id { get; private set; } = string.Empty;
    public string EmpresaId { get; private set; } = EmpresaOrganizacion.PrincipalId;
    public string Nombre { get; private set; } = string.Empty;
    public string Empresa { get; private set; } = string.Empty;
    public string Ubicacion { get; private set; } = string.Empty;
    public string? LogoUrl { get; private set; }
    public bool Activa { get; private set; }
    public bool MostrarGuiasPos { get; private set; } = true;
    public void ConfigurarGuiasPos(bool mostrar) => MostrarGuiasPos = mostrar;
    public bool PermitirVentaSinExistenciasPos { get; private set; }
    public void ConfigurarVentaSinExistenciasPos(bool permitir) => PermitirVentaSinExistenciasPos = permitir;
    public decimal KpiDepositos { get; private set; }
    public decimal ReservaApertura { get; private set; }
    public decimal ComisionTarjeta { get; private set; }
    public decimal ComisionPedidosYa { get; private set; }
    public string ModalidadCaja { get; private set; } = "turnos";
    public string ExtrasJson { get; private set; } = "{}";
    public static Sucursal Crear(string id, string nombre, string empresa, string ubicacion, string? logoUrl, bool activa,
        decimal comisionTarjeta, decimal comisionPedidosYa, string modalidadCaja, string extrasJson) => new()
    {
        Id = id, Nombre = nombre, Empresa = empresa, Ubicacion = ubicacion, LogoUrl = logoUrl, Activa = activa,
        ComisionTarjeta = comisionTarjeta, ComisionPedidosYa = comisionPedidosYa, ModalidadCaja = modalidadCaja, ExtrasJson = extrasJson
    };
    public void Actualizar(string nombre, string empresa, string ubicacion, string? logoUrl, bool logoEnviado, bool activa,
        decimal comisionTarjeta, decimal comisionPedidosYa, string modalidadCaja, string extrasJson)
    {
        Nombre = nombre; Empresa = empresa; Ubicacion = ubicacion; if (logoEnviado) LogoUrl = logoUrl;
        Activa = activa; ComisionTarjeta = comisionTarjeta; ComisionPedidosYa = comisionPedidosYa;
        ModalidadCaja = modalidadCaja; ExtrasJson = extrasJson;
    }
    public void ActualizarKpiDepositos(decimal value) => KpiDepositos = value;
}
