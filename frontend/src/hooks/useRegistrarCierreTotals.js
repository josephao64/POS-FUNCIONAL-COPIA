import { useMemo } from 'react';
import { n } from '../utils/numbers';

export function useRegistrarCierreTotals({arqueo=[],cierre=[],gastos=[],faltantePagado=0,efectivoInicial=0,pagosEfectivo=0,depositosTurno=0}) {
  const totals=useMemo(()=>{
    const contado=n(arqueo[0]?.efectivoManual);
    const ventasEfectivo=n(cierre[0]?.efectivo);
    const ventasTarjeta=n(cierre[0]?.tarjeta);
    const ventasPedidosYa=n(cierre[0]?.pedidosYa);
    const gastosEfectivo=gastos.reduce((sum,g)=>sum+n(g.cantidad),0);
    const salidasEfectivo=gastosEfectivo+n(pagosEfectivo);
    // Los depósitos no son salidas (no son gasto): se restan aparte porque el dinero ya no está en caja.
    const efectivoEsperado=n(efectivoInicial)+ventasEfectivo-salidasEfectivo-n(depositosTurno);
    const diferenciaCaja=contado-efectivoEsperado;
    return {totalArqueoEfectivo:contado,totalArqueoEfectivoBruto:contado,totalArqueoEfectivoNeto:contado,
      totalCierreEfectivo:ventasEfectivo,totalCierreTarjeta:ventasTarjeta,totalCierrePedidosYa:ventasPedidosYa,
      ventasTotales:ventasEfectivo+ventasTarjeta+ventasPedidosYa,totalGastos:gastosEfectivo,
      pagosEfectivo:n(pagosEfectivo),depositosTurno:n(depositosTurno),salidasEfectivo,efectivoInicial:n(efectivoInicial),
      efectivoEsperado,diferenciaCaja,faltanteEfectivo:Math.max(0,-diferenciaCaja),
      totalGeneral:contado+n(faltantePagado)};
  },[arqueo,cierre,gastos,faltantePagado,efectivoInicial,pagosEfectivo,depositosTurno]);
  const flags=useMemo(()=>({diffEsPositivo:totals.diferenciaCaja>=0,diffLabel:totals.diferenciaCaja>=0?'Sobrante':'Faltante',
    diffAbs:Math.abs(totals.diferenciaCaja),isDepositNegative:totals.totalGeneral<0}),[totals]);
  return {totals,flags};
}
