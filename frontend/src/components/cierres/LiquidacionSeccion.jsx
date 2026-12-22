import React, { useCallback, useEffect, useState } from 'react';
import Swal from 'sweetalert2';
import { getLiquidacion, anularLiquidacion, realizarInstruccion, noRealizarInstruccion, subirComprobante } from '../../services/data';
import { toMoney } from '../../utils/numbers';
import RegistrarDestinoModal from './RegistrarDestinoModal';
import InstruccionesEfectivo from './InstruccionesEfectivo';
import { AdjuntarComprobante, ComprobanteLink } from '../finanzas/Comprobante';
import { useSucursalActiva } from '../../context/SucursalActivaContext';
import '../finanzas/ui.css';

export const claseLiquidacion = { Pendiente: 'hoy', Parcial: 'parcial', Liquidado: 'completado' };
const hora = (iso) => (iso ? new Date(iso).toLocaleString('es-GT', { dateStyle: 'short', timeStyle: 'short' }) : '—');

// Liquidación del efectivo del cierre: qué pasó con el dinero después del turno.
// Independiente del cuadre: un cierre puede estar "Cuadrado" y aún "Pendiente" de liquidar.
export default function LiquidacionSeccion({ cierre, sucursal, onChanged }) {
  const [d, setD] = useState(null);
  const [nuevo, setNuevo] = useState(false);
  const [confirmando, setConfirmando] = useState(null); // instrucción que se marca como realizada

  const cargar = useCallback(async () => { try { setD(await getLiquidacion(cierre.id)); } catch { setD(null); } }, [cierre.id]);
  useEffect(() => { cargar(); }, [cargar]);

  const anular = async (m) => {
    const { value: motivo } = await Swal.fire({ title: 'Anular movimiento', input: 'text', inputLabel: 'Motivo',
      text: `${m.tipoNombre} por ${toMoney(m.monto)}. Se revierte su depósito o pago y queda en el historial como anulado.`,
      showCancelButton: true, confirmButtonText: 'Anular', inputValidator: (v) => (!v?.trim() ? 'Indica el motivo' : undefined) });
    if (!motivo) return;
    try { await anularLiquidacion(m.id, motivo.trim()); await cargar(); onChanged?.(); }
    catch (e) { Swal.fire('Error', e.message || 'No se pudo anular.', 'error'); }
  };

  // "No realizado": queda pendiente para que el administrador la modifique y la vuelva a enviar.
  const noRealizado = async (i) => {
    const { value: motivo } = await Swal.fire({ title: 'No realizado', input: 'text', inputLabel: '¿Por qué no se pudo realizar?',
      text: `${i.tipoNombre} · ${i.destino} · ${toMoney(i.monto)}`, showCancelButton: true, confirmButtonText: 'Marcar no realizado',
      inputValidator: (v) => (!v?.trim() ? 'Indica el motivo' : undefined) });
    if (!motivo) return;
    try { await noRealizarInstruccion(i.id, motivo.trim()); await cargar(); }
    catch (e) { Swal.fire('Error', e.message || 'No se pudo actualizar.', 'error'); }
  };

  if (!d) return null;
  const r = d.resumen;
  const instrucciones = d.instrucciones || [];
  const hayInstrucciones = instrucciones.length > 0;
  return (<>
    {/* Primero las instrucciones (qué hacer con el dinero); después la liquidación (qué pasó realmente). */}
    <InstruccionesEfectivo cierre={cierre} sucursal={sucursal} efectivo={r.efectivo} instrucciones={d.instrucciones || []} onSaved={cargar} />
    <div className="fx-card" style={{ marginBottom: 12 }}>
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 10, flexWrap: 'wrap', marginBottom: 8 }}>
        <h3 style={{ margin: 0, fontSize: 17 }}>Liquidación del efectivo <span className={`fx-badge fx-badge--${claseLiquidacion[r.estado]}`}>{r.estado === 'Parcial' ? 'Parcialmente liquidado' : r.estado === 'Pendiente' ? 'Pendiente de liquidar' : 'Liquidado'}</span></h3>
        {!hayInstrucciones && <button type="button" className="fx-btn fx-btn--primary" onClick={() => setNuevo(true)} disabled={r.pendiente <= 0}>+ Registrar destino del dinero</button>}
      </div>
      <div className="fx-grid">
        <div className="fx-card fx-stat"><span>Efectivo del cierre</span><b>{toMoney(r.efectivo)}</b></div>
        <div className="fx-card fx-stat"><span>Total aplicado</span><b>{toMoney(r.aplicado)}</b></div>
        <div className="fx-card fx-stat"><span>Pendiente de liquidar</span><b style={{ color: r.pendiente > 0 ? 'var(--warn-text)' : r.pendiente < 0 ? 'var(--danger)' : undefined }}>{toMoney(r.pendiente)}</b></div>
      </div>
      {hayInstrucciones && <>
        <h4 style={{ margin: '4px 0 8px', fontSize: 15 }}>Confirmar instrucciones</h4>
        <div className="liq-instrucciones">
          {instrucciones.map((i) => (
            <article key={i.id} className={`fx-card liq-instr liq-instr--${i.estado === 'Realizada' ? 'ok' : i.estado === 'No realizada' ? 'no' : 'pend'}`}>
              <div className="liq-instr-hd">
                <b>{i.tipoNombre} {toMoney(i.monto)} – {i.destino}</b>
                <span className={`fx-badge fx-badge--${i.estado === 'Realizada' ? 'completado' : i.estado === 'No realizada' ? 'vencido' : 'hoy'}`}>{i.estado}</span>
              </div>
              <small className="liq-instr-det">{[i.factura && `Factura: ${i.factura}`, i.banco && `Banco: ${i.banco}`, i.cuenta && `Cuenta: ${i.cuenta}`, i.referencia && `Ref.: ${i.referencia}`].filter(Boolean).join(' · ') || ' '}</small>
              {i.estado === 'Realizada' ? (
                <small className="liq-instr-det">Confirmada por {i.confirmadoPor} · {hora(i.confirmadoAt)}{i.archivoUrl && <> · <ComprobanteLink url={i.archivoUrl} texto="comprobante" /></>}</small>
              ) : <>
                {i.estado === 'No realizada' && <small className="liq-instr-det" style={{ color: 'var(--danger)' }}>No realizada: {i.noRealizadoMotivo} ({i.noRealizadoPor} · {hora(i.noRealizadoAt)}). Edítala en "Editar instrucciones" para volver a enviarla.</small>}
                <div className="liq-instr-acc">
                  <button type="button" className="fx-btn fx-btn--primary" onClick={() => setConfirmando(i)} disabled={r.pendiente <= 0}>✓ Marcar realizado</button>
                  {i.estado !== 'No realizada' && <button type="button" className="fx-btn" onClick={() => noRealizado(i)}>No realizado</button>}
                </div>
              </>}
            </article>))}
        </div>
        <h4 style={{ margin: '12px 0 6px', fontSize: 15 }}>Movimientos reales registrados</h4>
      </>}
      {r.pendiente < 0 && <p role="alert" className="fx-empty" style={{ color: 'var(--danger)' }}>Se aplicó más de lo que hay en el cierre (posiblemente se corrigió el cuadre). Revisa y anula el movimiento que sobra.</p>}
      {d.movimientos.length ? (
        <table className="fx-table fx-table--stack">
          <thead><tr><th>Fecha real</th><th>Destino</th><th>Detalle</th><th className="num">Monto</th><th>Registró</th><th /></tr></thead>
          <tbody>{d.movimientos.map((m) => (
            <tr key={m.id} style={m.estado === 'Anulado' ? { opacity: 0.55, textDecoration: 'line-through' } : undefined}>
              <td data-label="Fecha real">{hora(m.fechaAt)}</td><td data-label="Destino">{m.tipoNombre}</td>
              <td data-label="Detalle">{m.detalleTexto}{m.observacion ? ` — ${m.observacion}` : ''}{m.archivoUrl && <> · <ComprobanteLink url={m.archivoUrl} texto="comprobante" /></>}
                {m.estado === 'Anulado' && <small className="fx-empty" style={{ display: 'block', textDecoration: 'none' }}>Anulado por {m.anuladoPor}: {m.anuladoMotivo}</small>}</td>
              <td data-label="Monto" className="num"><b>{toMoney(m.monto)}</b></td>
              <td data-label="Registró">{m.registradoPor} · {hora(m.registradoAt)}</td>
              <td>{m.estado === 'Registrado' && <button type="button" className="fx-link" style={{ color: 'var(--danger)' }} onClick={() => anular(m)}>Anular</button>}</td>
            </tr>))}</tbody>
        </table>
      ) : <p className="fx-empty">Aún no se ha registrado qué pasó con este efectivo.</p>}
      {confirmando && <ConfirmarInstruccionModal instruccion={confirmando} onClose={() => setConfirmando(null)}
        onSaved={async () => { setConfirmando(null); await cargar(); onChanged?.(); }} />}
      {nuevo && <RegistrarDestinoModal cierre={cierre} pendiente={r.pendiente} onClose={() => setNuevo(false)}
        onSaved={async () => { setNuevo(false); await cargar(); onChanged?.(); }} />}
    </div>
  </>);
}

// Marcar una instrucción como realizada: registra el movimiento real con su comprobante (foto desde el celular).
function ConfirmarInstruccionModal({ instruccion: i, onClose, onSaved }) {
  const { isAdmin } = useSucursalActiva() || {};
  const [archivo, setArchivo] = useState(null);
  const [referencia, setReferencia] = useState(i.referencia || '');
  const [observacion, setObservacion] = useState('');
  const [busy, setBusy] = useState(false);
  const guardar = async (e) => {
    e.preventDefault();
    setBusy(true);
    try {
      const archivoUrl = archivo ? await subirComprobante(archivo, (archivo.name || 'comprobante').replace(/[^\w.-]+/g, '_'), archivo.type) : '';
      await realizarInstruccion(i.id, { archivoUrl, referencia, observacion });
      await onSaved();
    } catch (err) { Swal.fire('No se pudo confirmar', err.message || '', 'error'); }
    finally { setBusy(false); }
  };
  return (
    <div className="fx-backdrop" role="presentation" onMouseDown={onClose} style={{ zIndex: 1300 }}>
      <form className="fx-modal fx-modal--sm" role="dialog" aria-modal="true" aria-label="Marcar realizado" onSubmit={guardar} onMouseDown={(e) => e.stopPropagation()}>
        <header><div><h2>Marcar realizado</h2><p>{i.tipoNombre} · {i.destino} · <b>{toMoney(i.monto)}</b></p></div>
          <button type="button" aria-label="Cerrar" onClick={onClose}>×</button></header>
        <div className="fx-form">
          <label>{i.tipo === 'depositar' ? 'No. de boleta' : 'Referencia'} <small>(opcional)</small><input value={referencia} onChange={(e) => setReferencia(e.target.value)} maxLength={80} /></label>
          <label>Observación <small>(opcional)</small><input value={observacion} onChange={(e) => setObservacion(e.target.value)} maxLength={300} /></label>
          <div className="full"><span style={{ display: 'block', fontSize: 13, fontWeight: 600, marginBottom: 4 }}>{i.tipo === 'depositar' ? 'Boleta' : 'Comprobante'} <small style={{ fontWeight: 400 }}>(opcional)</small></span>
            <AdjuntarComprobante archivo={archivo} onChange={setArchivo} ayuda={i.tipo === 'depositar' ? 'Foto de la boleta de depósito.' : 'Foto de la factura, recibo o comprobante.'} /></div>
        </div>
        {/* Nota de control: solo administrador. */}
        {isAdmin && <p className="fx-empty" style={{ padding: '8px 0 0' }}>Se registra el movimiento real, se descuenta del pendiente de liquidar y la instrucción queda completada con fecha, hora y tu usuario.</p>}
        <div className="fx-actions"><button type="button" className="fx-btn" onClick={onClose}>Cancelar</button>
          <button className="fx-btn fx-btn--primary" disabled={busy}>{busy ? 'Confirmando…' : 'Confirmar realizado'}</button></div>
      </form>
    </div>
  );
}
