import React from 'react';
import { toMoney } from '../../utils/numbers';

// Cajero: solo ve los valores que él mismo ingresó, sin sumas ni comparaciones.
// Nada de efectivo esperado, diferencias, faltantes/sobrantes ni dinero para depósitos.
function ResumenCajero({ totals }) {
  const { totalArqueoEfectivoNeto = 0, totalGastos = 0, totalCierreEfectivo = 0, totalCierreTarjeta = 0, totalCierrePedidosYa = 0 } = totals;
  const row = (label, value) => <div className="rc-res-item"><span>{label}</span><b>{toMoney(value)}</b></div>;
  return <section className="rc-card"><div className="rc-card-hd"><h3 className="card-title">Resumen de lo registrado</h3></div>
    <div className="rc-resumen-grid" style={{ gridTemplateColumns: '1fr' }}><div className="rc-res-col">
      <div className="rc-res-title">Cierre de sistema</div>
      {row('Efectivo', totalCierreEfectivo)}
      {row('Tarjeta', totalCierreTarjeta)}
      {row('PedidosYa', totalCierrePedidosYa)}
      <div className="rc-res-title">Caja</div>
      {row('Gastos registrados', totalGastos)}
      {row('Efectivo contado', totalArqueoEfectivoNeto)}
      <p className="rc-res-nota">Revisa que los datos coincidan con lo que tienes y guarda el cuadre.</p>
    </div></div>
  </section>;
}

export default function ResumenPanel({totals={},onPagarFaltante,faltantePagado=0,isAdmin=false,ingresosRegistrados=false}) {
  if (!isAdmin) return <ResumenCajero totals={totals} />;
  const {totalArqueoEfectivoNeto=0,totalCierreEfectivo=0,totalCierreTarjeta=0,totalCierrePedidosYa=0,
    ventasTotales=0,totalGastos=0,pagosEfectivo=0,depositosTurno=0,salidasEfectivo=0,efectivoInicial=0,
    efectivoEsperado=0,diferenciaCaja=0,faltanteEfectivo=0,totalGeneral=0}=totals;
  const row=(label,value)=><div className="rc-res-item"><span>{label}</span><b>{toMoney(value)}</b></div>;
  return <section className="rc-card"><div className="rc-card-hd"><h3 className="card-title">Resumen del turno</h3></div>
    <div className="rc-resumen-grid" style={{gridTemplateColumns:'1fr'}}><div className="rc-res-col rc-res-admin">
      <div className="rc-res-title">Ventas / ingresos</div>
      {row('Efectivo',totalCierreEfectivo)}{row('Tarjeta',totalCierreTarjeta)}{row('PedidosYa',totalCierrePedidosYa)}
      {row('Total ventas',ventasTotales)}
      <div className="rc-res-title">Caja física</div>
      {row('Efectivo inicial',efectivoInicial)}{row('Ventas en efectivo',totalCierreEfectivo)}
      {row('Gastos',totalGastos)}{row('Pagos en efectivo',pagosEfectivo)}{row('Salidas en efectivo',salidasEfectivo)}
      {depositosTurno>0 && row('Depósitos retirados en el turno',depositosTurno)}
      {ingresosRegistrados ? row('Efectivo esperado',efectivoEsperado) : <div className="rc-res-item">Ingreso en efectivo pendiente</div>}
      {row('Efectivo contado',totalArqueoEfectivoNeto)}
      {ingresosRegistrados && row(diferenciaCaja>=0?'Sobrante':'Faltante',Math.abs(diferenciaCaja))}
      {ingresosRegistrados && faltanteEfectivo>0 && !faltantePagado && onPagarFaltante &&
        <button type="button" className="rc-btn rc-btn-primary" onClick={onPagarFaltante}>Pagar faltante ({toMoney(faltanteEfectivo)})</button>}
      {faltantePagado>0 && row('Faltante pagado',faltantePagado)}
    </div></div>
    <div className="rc-total-deposit"><span className="money">Dinero para depósitos</span><b>{toMoney(totalGeneral)}</b></div>
  </section>;
}
