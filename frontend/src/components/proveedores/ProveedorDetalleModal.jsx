import React, { useCallback, useEffect, useState } from 'react';
import Swal from 'sweetalert2';
import { getProveedor, pagarCuentaPorPagar, actualizarVencimiento, subirComprobante, getCuentasBanco } from '../../services/data';
import { toMoney } from '../../utils/numbers';
import { EstadoBadge, fechaCorta, relativo } from '../finanzas/estados';
import { AdjuntarComprobante, ComprobanteLink } from '../finanzas/Comprobante';
import '../finanzas/ui.css';

const moneyOk = (v) => /^\d*(?:\.\d{0,2})?$/.test(v);

// Registrar un pago a una factura del proveedor, con foto del comprobante (opcional).
function PagoProveedorModal({ documento: d, sucursalId, onClose, onSaved }) {
  const [monto, setMonto] = useState(String(d.saldo));
  const [cuentaId, setCuentaId] = useState(''); // '' = efectivo de la sucursal
  const [cuentas, setCuentas] = useState([]);
  useEffect(() => { getCuentasBanco({ sucursalId, activas: '1' }).then(setCuentas).catch(() => setCuentas([])); }, [sucursalId]);
  const [archivo, setArchivo] = useState(null);
  const [busy, setBusy] = useState(false);
  const guardar = async (e) => {
    e.preventDefault();
    const m = Number(monto) || 0;
    if (m <= 0) return Swal.fire('Registrar pago', 'Ingresa el monto.', 'warning');
    if (m > d.saldo + 0.001) return Swal.fire('Registrar pago', 'El monto supera el saldo de la factura.', 'warning');
    setBusy(true);
    try {
      const url = archivo ? await subirComprobante(archivo, (archivo.name || 'comprobante').replace(/[^\w.-]+/g, '_'), archivo.type) : '';
      await pagarCuentaPorPagar(d.id, m.toFixed(2), url, cuentaId || null);
      Swal.fire({ icon: 'success', title: 'Pago registrado', timer: 1500, showConfirmButton: false });
      await onSaved();
    } catch (err) { Swal.fire('Error', err.message || 'No se pudo registrar el pago.', 'error'); }
    finally { setBusy(false); }
  };
  return (
    <div className="fx-backdrop" role="presentation" onMouseDown={onClose} style={{ zIndex: 1300 }}>
      <form className="fx-modal fx-modal--sm" role="dialog" aria-modal="true" aria-label="Registrar pago" onSubmit={guardar} onMouseDown={(e) => e.stopPropagation()}>
        <header><div><h2>Registrar pago</h2><p>{d.referencia || 'Sin referencia'} · Saldo {toMoney(d.saldo)}.</p></div>
          <button type="button" aria-label="Cerrar" onClick={onClose}>×</button></header>
        <div className="fx-form">
          <label className="full">Pagado desde<select value={cuentaId} onChange={(e) => setCuentaId(e.target.value)}>
            <option value="">Efectivo de la sucursal (si hay turno abierto, se asigna a ese turno)</option>
            {cuentas.map((c) => <option key={c.id} value={c.id}>Banco: {c.banco} · {c.numero}{c.nombre ? ` · ${c.nombre}` : ''} (saldo {toMoney(c.saldo)})</option>)}</select>
            {cuentaId && <small>Se registra como salida bancaria y no descuenta el efectivo de la caja.</small>}</label>
          <label className="full">Monto<input inputMode="decimal" value={monto} onChange={(e) => moneyOk(e.target.value) && setMonto(e.target.value)} required autoFocus /></label>
          <div className="full"><span style={{ display: 'block', fontSize: 13, fontWeight: 600, marginBottom: 4 }}>Comprobante (opcional)</span>
            <AdjuntarComprobante archivo={archivo} onChange={setArchivo} ayuda="Foto del recibo o comprobante de pago." /></div>
        </div>
        <div className="fx-actions"><button type="button" className="fx-btn" onClick={onClose}>Cancelar</button>
          <button className="fx-btn fx-btn--primary" disabled={busy}>{busy ? 'Guardando…' : 'Registrar pago'}</button></div>
      </form>
    </div>
  );
}

// Detalle de un proveedor en la sucursal activa: totales, documentos e historial de pagos.
export default function ProveedorDetalleModal({ proveedorId, sucursalId, onClose, onChanged }) {
  const [data, setData] = useState(null);
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);

  const cargar = useCallback(async () => {
    try { setData(await getProveedor(proveedorId, sucursalId)); setError(''); }
    catch (e) { setError(e.message || 'No se pudo cargar el proveedor'); }
  }, [proveedorId, sucursalId]);
  useEffect(() => { cargar(); }, [cargar]);
  useEffect(() => {
    const onKey = (e) => { if (e.key === 'Escape') onClose(); };
    document.addEventListener('keydown', onKey);
    return () => document.removeEventListener('keydown', onKey);
  }, [onClose]);

  const [pagando, setPagando] = useState(null); // documento que se está pagando

  const cambiarVencimiento = async (d) => {
    const { value } = await Swal.fire({ title: 'Cambiar vencimiento', input: 'date', inputValue: d.vencimiento || '',
      inputAttributes: { min: d.fecha }, showCancelButton: true, confirmButtonText: 'Guardar' });
    if (!value) return;
    setBusy(true);
    try { await actualizarVencimiento(d.id, value); await cargar(); onChanged?.(); }
    catch (e) { Swal.fire('Error', e.message || 'No se pudo cambiar.', 'error'); }
    finally { setBusy(false); }
  };

  const p = data?.proveedor, t = data?.totales || {};
  return (
    <div className="fx-backdrop" role="presentation" onMouseDown={onClose}>
      <section className="fx-modal" role="dialog" aria-modal="true" aria-label="Detalle del proveedor" onMouseDown={(e) => e.stopPropagation()}>
        <header>
          <div>
            <h2>{p?.nombre || 'Proveedor'}</h2>
            {p && <p>{[p.nombreComercial, p.nit && `NIT ${p.nit}`, `${p.diasCredito} días de crédito`, p.contacto, p.telefono].filter(Boolean).join(' · ')}{!p.activo && ' · Deshabilitado'}</p>}
          </div>
          <button type="button" aria-label="Cerrar" onClick={onClose}>×</button>
        </header>
        {error && <p role="alert">{error}</p>}
        {!data && !error && <p className="fx-empty">Cargando…</p>}
        {data && <>
          <div className="fx-grid">
            <div className="fx-card fx-stat"><span>Total comprado</span><b>{toMoney(t.comprado)}</b></div>
            <div className="fx-card fx-stat"><span>Total pagado</span><b>{toMoney(t.pagado)}</b></div>
            <div className="fx-card fx-stat"><span>Saldo pendiente</span><b>{toMoney(t.saldo)}</b></div>
            <div className="fx-card fx-stat"><span>Vencido</span><b>{toMoney(t.vencido)}</b></div>
            <div className="fx-card fx-stat"><span>Próximo vencimiento</span><b>{fechaCorta(t.proximoVencimiento)}</b></div>
          </div>

          <div className="fx-card" style={{ marginBottom: 12 }}>
            <h3 style={{ margin: '0 0 8px', fontSize: 17 }}>Documentos</h3>
            {data.documentos.length ? (
              <table className="fx-table fx-table--stack">
                <thead><tr><th>Fecha</th><th>Documento</th><th className="num">Total</th><th className="num">Pagado</th><th className="num">Saldo</th><th>Vence</th><th>Estado</th><th /></tr></thead>
                <tbody>{data.documentos.map((d) => (
                  <tr key={d.id}>
                    <td data-label="Fecha">{fechaCorta(d.fecha)}</td>
                    <td data-label="Documento">{d.referencia || 'Sin referencia'}</td>
                    <td data-label="Total" className="num">{toMoney(d.total)}</td>
                    <td data-label="Pagado" className="num">{toMoney(d.pagado)}</td>
                    <td data-label="Saldo" className="num"><b>{toMoney(d.saldo)}</b></td>
                    <td data-label="Vence" title={d.vencimientoManual ? 'Fecha explícita' : 'Calculada con los días de crédito'}>
                      {fechaCorta(d.vencimiento)}{d.saldo > 0 && d.diasParaVencer != null && <small style={{ display: 'block', color: 'var(--ink-muted)' }}>{relativo(d.diasParaVencer)}</small>}
                    </td>
                    <td data-label="Estado"><EstadoBadge estado={d.estado} /></td>
                    <td>{d.saldo > 0 && <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
                      <button className="fx-link" onClick={() => setPagando(d)} disabled={busy}>Pagar</button>
                      <button className="fx-link" onClick={() => cambiarVencimiento(d)} disabled={busy}>Vencimiento</button>
                    </div>}</td>
                  </tr>))}
                </tbody>
              </table>
            ) : <p className="fx-empty">Sin documentos en esta sucursal.</p>}
          </div>

          <div className="fx-card">
            <h3 style={{ margin: '0 0 8px', fontSize: 17 }}>Historial de pagos</h3>
            {data.pagos.length ? (
              <table className="fx-table fx-table--stack">
                <thead><tr><th>Fecha</th><th>Documento</th><th className="num">Monto</th><th>Registró</th><th>Comprobante</th></tr></thead>
                <tbody>{data.pagos.map((x) => (
                  <tr key={x.id}><td data-label="Fecha">{fechaCorta(x.fecha)}</td><td data-label="Documento">{x.referencia || '—'}</td>
                    <td data-label="Monto" className="num">{toMoney(x.monto)}</td><td data-label="Registró">{x.usuario || '—'}</td>
                    <td data-label="Comprobante">{x.archivoUrl ? <ComprobanteLink url={x.archivoUrl} texto="Ver" /> : '—'}</td></tr>))}
                </tbody>
              </table>
            ) : <p className="fx-empty">Sin pagos registrados.</p>}
          </div>
        </>}
        {pagando && <PagoProveedorModal documento={pagando} sucursalId={sucursalId} onClose={() => setPagando(null)}
          onSaved={async () => { setPagando(null); await cargar(); onChanged?.(); }} />}
      </section>
    </div>
  );
}
