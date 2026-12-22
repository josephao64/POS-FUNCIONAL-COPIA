import React, { useEffect, useState } from 'react';
import Swal from 'sweetalert2';
import { getResumenFinanciero, guardarReservaApertura, pagarCuentaPorPagar, registrarDeposito, anularDeposito, getCuentasBanco } from '../../services/data';
import CompraCreditoModal from '../proveedores/CompraCreditoModal';
import { toMoney } from '../../utils/numbers';
import { nombreTurno } from '../../utils/turnos';
import './DepositosModal.css';

const periods = [['hoy','Hoy'],['ayer','Día anterior'],['semana','Semana'],['mes','Mes']];
const moneyInput = v => /^\d*(?:\.\d{0,2})?$/.test(v);
const dateText = v => v ? String(v).slice(0,10) : '—';
const gt = { timeZone: 'America/Guatemala' };
const fechaGT = v => new Date(v).toLocaleDateString('es-GT', gt);
const horaGT = v => new Date(v).toLocaleTimeString('es-GT', { ...gt, hour: '2-digit', minute: '2-digit' });
const emptyDeposito = { monto: '', referencia: '', observacion: '', cuentaBancariaId: '' };

// `inline`: se muestra como página (menú Depósitos) en lugar de ventana modal.
export default function DepositosModal({ sucursalId, isAdmin, onClose, onSaved, inline = false }) {
  const [periodo,setPeriodo]=useState('hoy');
  const [data,setData]=useState(null);
  const [loading,setLoading]=useState(true);
  const [error,setError]=useState('');
  const [reserva,setReserva]=useState('0.00');
  const [busy,setBusy]=useState(false);
  const [expanded,setExpanded]=useState('');
  const [showNew,setShowNew]=useState(false);
  const [depForm,setDepForm]=useState(null); // null = cerrado
  const [cuentas,setCuentas]=useState([]); // cuentas de Bancos de la sucursal (el depósito genera su entrada bancaria)
  useEffect(()=>{if(depForm&&sucursalId)getCuentasBanco({sucursalId,activas:'1'}).then(setCuentas).catch(()=>setCuentas([]));},[!!depForm,sucursalId]); // eslint-disable-line react-hooks/exhaustive-deps
  const reload=async()=>{if(!sucursalId||sucursalId==='all')return;setLoading(true);try{const r=await getResumenFinanciero(sucursalId,periodo);setData(r);setReserva(String(r.reserva??0));setError('');}
    catch(e){setError(e.message||'No se pudo cargar el resumen');}finally{setLoading(false)}};
  useEffect(()=>{reload();},[sucursalId,periodo]); // eslint-disable-line react-hooks/exhaustive-deps
  const saveReserve=async()=>{if(!moneyInput(reserva)||reserva==='')return Swal.fire('Reserva','Ingresa un monto válido.','warning');setBusy(true);
    try{await guardarReservaApertura(sucursalId,reserva);await reload();onSaved?.();Swal.fire('Guardado','Reserva actualizada.','success');}
    catch(e){Swal.fire('Error',e.message||'No se pudo guardar.','error')}finally{setBusy(false)}};
  const pay=async doc=>{const {value:monto}=await Swal.fire({title:`Pagar a ${doc.proveedor}`,text:`Pendiente: ${toMoney(doc.pendiente)}. Pago en efectivo de la sucursal (si hay un turno abierto, se asigna a ese turno).`,
    input:'number',inputAttributes:{min:'0.01',max:String(doc.pendiente),step:'0.01'},showCancelButton:true,confirmButtonText:'Registrar pago'});
    if(!monto)return;setBusy(true);try{await pagarCuentaPorPagar(doc.id,monto);await reload();onSaved?.();Swal.fire('Registrado','El pago redujo la cuenta por pagar y el efectivo del turno.','success');}
    catch(e){Swal.fire('Error',e.message||'No se pudo registrar el pago.','error')}finally{setBusy(false)}};
  // Sucursal (contexto) y usuario (sesión) los pone el servidor; aquí solo monto/referencia/observación.
  const saveDeposito=async ev=>{ev.preventDefault();if(!depForm.monto||Number(depForm.monto)<=0)return Swal.fire('Depósito','Ingresa un monto válido.','warning');setBusy(true);
    try{await registrarDeposito(sucursalId,depForm);setDepForm(null);await reload();onSaved?.();Swal.fire('Registrado','Depósito registrado.','success');}
    catch(err){Swal.fire('Error',err.message||'No se pudo registrar el depósito.','error')}finally{setBusy(false)}};
  const anular=async d=>{const ok=await Swal.fire({title:'Anular depósito',text:`¿Anular el depósito de ${toMoney(d.monto)}? Quedará en el historial como anulado.`,icon:'warning',showCancelButton:true,confirmButtonText:'Anular'});
    if(!ok.isConfirmed)return;setBusy(true);try{await anularDeposito(d.id);await reload();onSaved?.();}
    catch(err){Swal.fire('Error',err.message||'No se pudo anular.','error')}finally{setBusy(false)}};
  const row=(label,value)=><div className="depositos-row"><span>{label}</span><b>{toMoney(value)}</b></div>;
  const e=data?.efectivo||{}, c=data?.compromisos||{}, ventas=data?.ventas||{}, compras=data?.compras||{}, dep=data?.depositos||{lista:[],total:0};
  const sit=data?.situacion;
  const contenido = <section className={`depositos-modal ${inline ? 'depositos-inline' : ''}`} role={inline ? undefined : 'dialog'} aria-modal={inline ? undefined : 'true'} aria-label="Resumen de efectivo y depósitos" onMouseDown={ev=>ev.stopPropagation()}>
    <header><div><h2>{inline ? 'Depósitos' : 'Resumen de efectivo y depósitos'}</h2><p>{new Date().toLocaleDateString('es-GT')}</p></div>{!inline && <button type="button" aria-label="Cerrar" onClick={onClose}>×</button>}</header>
    <div className="depositos-periodos">{periods.map(([id,name])=><button key={id} className={periodo===id?'active':''} onClick={()=>setPeriodo(id)}>{name}</button>)}</div>
    {loading && <p>Cargando resumen…</p>}{error && <p role="alert">{error}</p>}
    {data && <>
      {data.turno && <div className="depositos-turno">Turno activo: {nombreTurno(data.turno.turnoId)} · Cajero: {data.turno.usuario} · Apertura: {dateText(data.turno.inicioAt)}</div>}
      {data.turno && <p className="depositos-nota">Las ventas del turno activo se suman al registrar su cuadre; sus pagos en efectivo ya están descontados.</p>}
      <div className="depositos-grid"><article className="depositos-block"><h3>Efectivo</h3>
        {row('Efectivo inicial',e.inicial)}{row('Ventas en efectivo',e.ventas)}
        {row('Salidas pagadas en efectivo',e.salidas)}
        <div className="depositos-detalle">{row('Gastos del cuadre',e.gastos)}{row('Compras en efectivo',e.compras)}{row('Abonos a proveedores',e.pagosProveedores)}{row('Otros egresos',e.otrosEgresos)}</div>
        <div className="depositos-total">Efectivo disponible <strong>{toMoney(e.disponible)}</strong></div>
        {e.contado!=null && row('Último efectivo contado (referencia)',e.contado)}
        {e.dejadoEnCaja!=null && row('Dinero dejado en caja en el último cierre',e.dejadoEnCaja)}
      </article><article className="depositos-block"><h3>Otros medios</h3>{row('Efectivo',ventas.efectivo)}
        {row('Tarjeta (bruto)',ventas.tarjeta)}<div className="depositos-detalle">{row(`Comisión${data.comisiones?` (${data.comisiones.tarjeta}%)`:''}`,-(ventas.comisionTarjeta||0))}{row('Neto que debe depositar el procesador',ventas.netoTarjeta)}</div>
        {row('PedidosYa (bruto)',ventas.pedidosYa)}<div className="depositos-detalle">{row(`Comisión${data.comisiones?` (${data.comisiones.pedidosYa}%)`:''}`,-(ventas.comisionPedidosYa||0))}{row('Neto que debe depositar PedidosYa',ventas.netoPedidosYa)}</div>
        <p>Tarjeta y PedidosYa no forman parte del efectivo físico. Compara el neto con los depósitos que recibes en el banco.</p></article>
      <article className="depositos-block"><h3>Compromisos pendientes</h3>{row('Créditos proveedores',c.total)}{row('Vencido',c.vencido)}{row('Compras a crédito del periodo',compras.credito)}<p>No se descuentan del depósito hasta registrar un pago.</p></article>
      <article className="depositos-block"><h3>Reserva</h3>
        <label className="depositos-reserva">Próxima apertura <span>Q <input inputMode="decimal" value={reserva} onChange={ev=>{if(moneyInput(ev.target.value))setReserva(ev.target.value)}} disabled={!isAdmin}/></span></label>
        {isAdmin && <button className="depositos-small" onClick={saveReserve} disabled={busy}>Guardar reserva</button>}
      </article></div>
      <article className="depositos-block depositos-lista"><div className="depositos-heading"><h3>Depósitos realizados</h3>{isAdmin && <button className="depositos-small" onClick={()=>setDepForm(emptyDeposito)} disabled={busy}>+ Registrar depósito</button>}</div>
        {dep.lista.length ? <div className="depositos-tabla" role="table" aria-label="Depósitos realizados">
          <div className="depositos-tabla-hd" role="row"><span>Fecha</span><span>Hora</span><span>Monto</span><span>Usuario</span><span>Referencia</span><span>Observación</span><span /></div>
          {dep.lista.map(d=><div key={d.id} role="row" className={`depositos-tabla-row ${d.estado==='Anulado'?'anulado':''}`}>
            <span data-label="Fecha">{fechaGT(d.fechaAt)}</span><span data-label="Hora">{horaGT(d.fechaAt)}</span><b data-label="Monto">{toMoney(d.monto)}</b>
            <span data-label="Usuario">{d.usuario||'—'}</span><span data-label="Referencia">{d.referencia||'—'}</span><span data-label="Observación">{d.observacion||'—'}</span>
            <span>{d.estado==='Anulado' ? <em>Anulado</em> : isAdmin && <button className="depositos-link" onClick={()=>anular(d)} disabled={busy}>Anular</button>}</span>
          </div>)}
        </div> : <p>Sin depósitos registrados en este periodo.</p>}
        <div className="depositos-total">Total depositado <strong>{toMoney(dep.total)}</strong></div>
        {e.entregadoDuena>0 && row('Entrega de efectivo (liquidaciones)',e.entregadoDuena)}
      </article>
      <article className="depositos-block depositos-resultado"><h3>Resultado</h3>
        <div className="depositos-total">Dinero para depositar <strong>{toMoney(data.disponibleParaDeposito)}</strong></div>
        <p>Efectivo disponible {toMoney(e.disponible)} − Depósitos realizados {toMoney(dep.total)}{e.entregadoDuena>0?` − Entrega de efectivo ${toMoney(e.entregadoDuena)}`:''} − Reserva {toMoney(data.reserva)}</p>
        {sit?.tipo==='reserva_incompleta' && <p role="alert" className="depositos-alerta">El efectivo en caja no alcanza para la reserva de la próxima apertura: faltan {toMoney(sit.monto)}.</p>}
        {sit?.tipo==='depositos_exceden' && <p role="alert" className="depositos-alerta">Los depósitos superan el efectivo registrado del periodo por {toMoney(sit.monto)}. Revisa si faltan ventas por registrar (p. ej. el cuadre del turno activo) o si algún depósito está duplicado.</p>}
      </article>
      <article className="depositos-block depositos-credits"><div className="depositos-heading"><h3>Cuentas por pagar</h3>{isAdmin && <button className="depositos-small" onClick={()=>setShowNew(true)}>+ Registrar compra a crédito</button>}</div>
        <h4>Créditos por pagar</h4>{c.proveedores?.length ? c.proveedores.map(g=><div className="depositos-provider" key={g.proveedor}>
          <button onClick={()=>setExpanded(expanded===g.proveedor?'':g.proveedor)}><b>{g.proveedor}</b><span>{toMoney(g.pendiente)} · {g.documentos.length} documento(s) · Vencido: {toMoney(g.vencido)}</span></button>
          {expanded===g.proveedor && <div className="depositos-docs">{g.documentos.map(d=><div key={d.id} className="depositos-doc">
            <span>{dateText(d.fecha)} · {d.referencia||'Sin referencia'} · {d.tipo.replaceAll('_',' ')}</span>
            <span>Total {toMoney(d.total)} · Pagado {toMoney(d.pagado)} · Pendiente {toMoney(d.pendiente)}</span>
            <span>Vence: {dateText(d.vencimiento)} · {d.estado||(d.vencido?'Vencida':d.pagado>0?'Parcial':'Pendiente')}</span>
            {isAdmin && <button className="depositos-small" onClick={()=>pay(d)} disabled={busy}>Registrar pago en efectivo</button>}</div>)}</div>}
        </div>) : <p>Sin compromisos pendientes para esta sucursal.</p>}
      </article>
    </>}
    {showNew && <CompraCreditoModal sucursalId={sucursalId} onClose={()=>setShowNew(false)} onSaved={async()=>{setShowNew(false);await reload();Swal.fire('Guardado','Compra a crédito registrada.','success')}} />}
    {depForm && <div className="depositos-mini-backdrop" role="presentation" onMouseDown={()=>setDepForm(null)}>
      <form className="depositos-mini" role="dialog" aria-modal="true" aria-label="Registrar depósito" onSubmit={saveDeposito} onMouseDown={ev=>ev.stopPropagation()}>
        <h3>Registrar depósito</h3>
        <p>Depósito sin cierre de origen. Para depositar el efectivo de un cierre usa <b>Cierres de caja → Ver detalle → Liquidación</b>.</p>
        <label>Monto<input inputMode="decimal" autoFocus value={depForm.monto} onChange={ev=>{if(moneyInput(ev.target.value))setDepForm({...depForm,monto:ev.target.value})}} required /></label>
        <label>Cuenta bancaria<select value={depForm.cuentaBancariaId} onChange={ev=>setDepForm({...depForm,cuentaBancariaId:ev.target.value})}>
          <option value="">— Sin cuenta (no se registra en Bancos) —</option>{cuentas.map(c=><option key={c.id} value={c.id}>{c.banco} · {c.numero}{c.nombre?` · ${c.nombre}`:''}</option>)}</select></label>
        <label>Referencia (opcional)<input value={depForm.referencia} maxLength={120} onChange={ev=>setDepForm({...depForm,referencia:ev.target.value})} /></label>
        <label>Motivo (obligatorio)<textarea rows={2} required value={depForm.observacion} maxLength={500} onChange={ev=>setDepForm({...depForm,observacion:ev.target.value})} /></label>
        <div className="depositos-mini-actions"><button type="button" className="depositos-small" onClick={()=>setDepForm(null)}>Cancelar</button><button className="depositos-primary" disabled={busy}>Guardar depósito</button></div>
      </form>
    </div>}
  </section>;
  // El depósito y la reserva son de una sucursal: con "Todas las sucursales" se pide elegir una.
  const vista=sucursalId==='all'?<section className="depositos-modal" role="dialog" aria-modal="true" aria-label="Depósitos" onMouseDown={ev=>ev.stopPropagation()}>
    <header className="depositos-head"><h2>Depósitos</h2>{!inline&&<button type="button" onClick={onClose} aria-label="Cerrar">×</button>}</header>
    <p className="depositos-nota">Elige una sucursal en el panel lateral para ver el depósito pendiente, la reserva y registrar depósitos.</p></section>:contenido;
  return inline ? vista : <div className="depositos-backdrop" role="presentation" onMouseDown={onClose}>{vista}</div>;
}
