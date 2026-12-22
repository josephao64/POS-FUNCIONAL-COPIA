using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;

internal static class CajaArqueoFixture
{
    public static IReadOnlyList<DenominacionEfectivo> Contar(decimal monto)
    {
        var restante=decimal.ToInt64(monto*100m);var conteo=new List<DenominacionEfectivo>();
        foreach(var d in ArqueoEfectivo.DenominacionesBase)
        {
            var centavos=decimal.ToInt64(d.Valor*100m);var cantidad=(int)(restante/centavos);restante%=centavos;
            conteo.Add(d with{Cantidad=cantidad});
        }
        if(restante!=0)throw new InvalidOperationException("El importe de fixture no se representa con las denominaciones de caja.");
        return conteo;
    }

    public static AbrirCajaSolicitud Apertura(DateOnly fecha,string sucursal,string turno,string caja,decimal monto)=>
        new(fecha,sucursal,turno,monto,caja,Contar(monto),true);
}
