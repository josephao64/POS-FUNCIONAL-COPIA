namespace ControlOperativo.Domain.Entities;

public sealed class InfileConfiguracion
{
    public string SucursalId {get;set;}="";
    public string Nit {get;set;}="";
    public string RazonSocial {get;set;}="";
    public string NombreComercial {get;set;}="";
    public string Direccion {get;set;}="";
    public string Establecimiento {get;set;}="";
    public string Regimen {get;set;}="";
    public string UsuarioInfile {get;set;}="";
    public string LlaveFirmaCifrada {get;set;}="";
    public string LlaveCertificacionCifrada {get;set;}="";
    public string CredencialesAdicionalesCifradas {get;set;}="";
    public string UrlPruebas {get;set;}="";
    public string UrlProduccion {get;set;}="";
    public string Ambiente {get;set;}="Pruebas";
    public bool Activa {get;set;}
    public DateTime UpdatedAt {get;set;}
}
