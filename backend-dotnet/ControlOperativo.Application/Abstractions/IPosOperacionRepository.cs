namespace ControlOperativo.Application.Abstractions;
public sealed record ResumenPosCaja(string AperturaId,DateTime InicioAt,decimal EfectivoInicial,decimal VentasEfectivo,
 decimal OtrosPagos,decimal Entradas,decimal Salidas,decimal GastosEfectivo,decimal Compras,decimal EfectivoEsperado);
public sealed record NuevaEntradaCaja(string OperacionId,decimal Monto,string Descripcion,string Referencia,PosAutorizacionSolicitud? Autorizacion=null);
public interface IPosOperacionRepository
{
 Task<ResumenPosCaja> ResumenAsync(string aperturaId,string uid,CancellationToken ct);
 Task EntradaAsync(string aperturaId,NuevaEntradaCaja data,string uid,string username,string role,string autorizadoPor,string motivo,CancellationToken ct);
}
