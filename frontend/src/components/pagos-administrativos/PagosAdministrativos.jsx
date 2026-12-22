import React, { useCallback, useEffect, useState } from 'react';
import Swal from 'sweetalert2';
import { useSucursalActiva } from '../../context/SucursalActivaContext';
import { crearPagoAdministrativo, listPagosAdministrativos, getReporteCuentasPorPagar, getCuentasBanco, subirComprobante } from '../../services/data';
import { toMoney } from '../../utils/numbers';
import { ComprobanteLink } from '../finanzas/Comprobante';
import SucursalCampo from '../sucursales/SucursalCampo';
import '../finanzas/ui.css';
import '../proveedores/Proveedores.css';
import './PagosAdministrativos.css';

const today = () => new Intl.DateTimeFormat('en-CA', { timeZone: 'America/Guatemala', year: 'numeric', month: '2-digit', day: '2-digit' }).format(new Date());
const blank = (sucursalId) => ({ fecha: today(), sucursalId: sucursalId === 'all' ? '' : sucursalId, tipo: '', beneficiario: '', descripcion: '', monto: '', formaPago: 'Efectivo', pagadoPor: 'Propietaria', referencia: '', observacion: '', archivoUrl: '', cuentaPorPagarId: '', cuentaBancariaId: '' });
const validMoney = (v) => /^\d+(?:\.\d{0,2})?$/.test(v);

export default function PagosAdministrativos() {
  const { sucursalId } = useSucursalActiva();
  const [form, setForm] = useState(() => blank(sucursalId));
  const [deudas, setDeudas] = useState([]);
  const [cuentas, setCuentas] = useState([]);
  const [registros, setRegistros] = useState([]);
  const [guardando, setGuardando] = useState(false);
  const [subiendo, setSubiendo] = useState(false);
  const [error, setError] = useState('');
  const set = (k) => (e) => setForm((f) => ({ ...f, [k]: e.target.value, ...(k === 'sucursalId' ? { cuentaPorPagarId: '', cuentaBancariaId: '' } : {}) }));
  const cargar = useCallback(() => {
    listPagosAdministrativos({ sucursalId: sucursalId || 'all', desde: `${today().slice(0, 7)}-01`, hasta: today() }).then(setRegistros).catch((e) => setError(e.message));
  }, [sucursalId]);
  useEffect(() => { cargar(); }, [cargar]);
  useEffect(() => {
    if (!form.sucursalId) { setDeudas([]); setCuentas([]); return; }
    getReporteCuentasPorPagar({ sucursalId: form.sucursalId }).then((rows) => setDeudas(rows.filter((r) => r.saldo > 0))).catch(() => setDeudas([]));
    getCuentasBanco({ sucursalId: form.sucursalId }).then((rows) => setCuentas(rows.filter((r) => r.activo))).catch(() => setCuentas([]));
  }, [form.sucursalId]);
  // Sucursal del registro: fija si hay una sucursal global; a elegir con "Todas las sucursales".
  const cambiarSucursal = useCallback((id) => setForm((f) => (f.sucursalId === id ? f : { ...f, sucursalId: id, cuentaPorPagarId: '', cuentaBancariaId: '' })), []);
  const factura = deudas.find((d) => d.id === form.cuentaPorPagarId);
  const subir = async (e) => {
    const file = e.target.files?.[0]; if (!file) return;
    setSubiendo(true); setError('');
    try { const url = await subirComprobante(file); setForm((f) => ({ ...f, archivoUrl: url })); }
    catch (x) { setError(x.message || 'No se pudo subir el comprobante'); }
    finally { setSubiendo(false); }
  };
  const guardar = async (e) => {
    e.preventDefault(); setError('');
    if (!form.sucursalId || !form.tipo.trim() || !form.beneficiario.trim() || !validMoney(form.monto) || Number(form.monto) <= 0) {
      setError('Completa sucursal, tipo, beneficiario y un monto mayor que cero.'); return;
    }
    if (factura && Number(form.monto) > factura.saldo) { setError('El monto supera el saldo de la factura.'); return; }
    setGuardando(true);
    try {
      await crearPagoAdministrativo(form);
      await Swal.fire({ icon: 'success', title: 'Pago administrativo guardado', timer: 1400, showConfirmButton: false });
      setForm(blank(form.sucursalId)); cargar();
      getReporteCuentasPorPagar({ sucursalId: form.sucursalId }).then((rows) => setDeudas(rows.filter((r) => r.saldo > 0))).catch(() => {});
    } catch (x) { setError(x.message || 'No se pudo guardar el pago'); }
    finally { setGuardando(false); }
  };
  return <div className="prov-shell pa-shell">
    <header className="prov-header"><div><h1>Pagos administrativos</h1><p>Registra pagos del negocio hechos por la propietaria, desde banco o desde una sucursal.</p></div></header>
    <form className="fx-card pa-form" onSubmit={guardar}>
      <div className="pa-fields">
        <label>Fecha<input required type="date" value={form.fecha} onChange={set('fecha')} /></label>
        <SucursalCampo value={form.sucursalId} onChange={cambiarSucursal} />
        <label>Tipo de gasto<input required maxLength={120} value={form.tipo} onChange={set('tipo')} placeholder="Ej. Alquiler" /></label>
        <label>Beneficiario / proveedor<input required maxLength={160} value={form.beneficiario} onChange={set('beneficiario')} /></label>
        <label className="pa-wide">Descripción<input maxLength={1000} value={form.descripcion} onChange={set('descripcion')} /></label>
        <label>Monto (Q)<input required inputMode="decimal" value={form.monto} onChange={(e) => { if (validMoney(e.target.value) || e.target.value === '') setForm((f) => ({ ...f, monto: e.target.value })); }} placeholder="0.00" /></label>
        <label>Pagado por<select value={form.pagadoPor} onChange={(e) => setForm((f) => ({ ...f, pagadoPor: e.target.value, formaPago: e.target.value === 'Sucursal' ? 'Efectivo' : e.target.value === 'Cuenta bancaria del negocio' ? 'Transferencia' : f.formaPago, cuentaBancariaId: '' }))}><option>Sucursal</option><option>Propietaria</option><option>Cuenta bancaria del negocio</option></select></label>
        <label>Forma de pago<select value={form.formaPago} onChange={set('formaPago')}>
          {(form.pagadoPor === 'Sucursal' ? ['Efectivo'] : form.pagadoPor === 'Cuenta bancaria del negocio' ? ['Transferencia', 'Cheque'] : ['Efectivo', 'Transferencia', 'Tarjeta', 'Cheque']).map((x) => <option key={x}>{x}</option>)}
        </select></label>
        {form.pagadoPor === 'Cuenta bancaria del negocio' && <label>Cuenta bancaria<select required value={form.cuentaBancariaId} onChange={set('cuentaBancariaId')}><option value="">Selecciona cuenta</option>{cuentas.map((c) => <option key={c.id} value={c.id}>{c.banco} · {c.numero}</option>)}</select></label>}
        <label>Factura pendiente (opcional)<select value={form.cuentaPorPagarId} onChange={(e) => { const d = deudas.find((x) => x.id === e.target.value); setForm((f) => ({ ...f, cuentaPorPagarId: e.target.value, beneficiario: d?.proveedor || f.beneficiario, referencia: d?.documento || f.referencia })); }}><option value="">No aplica</option>{deudas.map((d) => <option key={d.id} value={d.id}>{d.proveedor} · {d.documento || 'Sin factura'} · saldo {toMoney(d.saldo)}</option>)}</select></label>
        <label>Referencia<input maxLength={160} value={form.referencia} onChange={set('referencia')} /></label>
        <label>Comprobante<input type="file" accept="image/*,.pdf" onChange={subir} />{form.archivoUrl && <ComprobanteLink url={form.archivoUrl} texto="Ver comprobante" />}</label>
        <label className="pa-wide">Observación<textarea rows={2} maxLength={1000} value={form.observacion} onChange={set('observacion')} /></label>
      </div>
      {factura && <p>Se abonarán {toMoney(Number(form.monto) || 0)} a la factura. Saldo actual: {toMoney(factura.saldo)}.</p>}
      {form.pagadoPor === 'Sucursal' && <p>Este pago saldrá de la caja abierta de la sucursal.</p>}
      {form.pagadoPor === 'Propietaria' && <p>Se registrará como gasto sin descontar dinero de la caja.</p>}
      {error && <p role="alert" className="pa-error">{error}</p>}
      <button className="fx-btn fx-btn--primary" type="submit" disabled={guardando || subiendo}>{guardando ? 'Guardando…' : subiendo ? 'Subiendo comprobante…' : 'Guardar pago administrativo'}</button>
    </form>
    <section className="fx-card"><h2>Pagos administrativos del mes</h2>
      {!registros.length ? <p>Sin pagos administrativos registrados en el período.</p> : <div className="pa-list">{registros.map((r) => <article key={r.id} className="pa-row"><div><b>{r.tipo}</b><span>{String(r.fecha).slice(0, 10)} · {r.sucursal_nombre} · {r.beneficiario}</span><small>Pagado por: {r.pagado_por} · {r.forma_pago}{r.factura_referencia ? ` · Factura ${r.factura_referencia}` : ''}</small></div><strong>{toMoney(r.monto)}</strong>{r.archivo_url && <ComprobanteLink url={r.archivo_url} texto="Comprobante" />}</article>)}</div>}
    </section>
  </div>;
}
