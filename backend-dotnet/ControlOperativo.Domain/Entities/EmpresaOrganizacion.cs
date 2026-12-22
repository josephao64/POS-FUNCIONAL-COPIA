namespace ControlOperativo.Domain.Entities;

/// <summary>
/// Identidad empresarial de los datos actuales. El nombre inicial es una etiqueta
/// técnica y no sustituye la razón social ni la configuración fiscal.
/// </summary>
public sealed class EmpresaOrganizacion
{
    public const string PrincipalId = "empresa-principal";
    public string Id { get; set; } = PrincipalId;
    public string Nombre { get; set; } = "EMPRESA PRINCIPAL";
}
