// Bancos: cuentas bancarias, saldo de cada una y movimientos (de dónde vino y en qué se usó el dinero).
// Saldo actual = saldo inicial + entradas − salidas. Los depósitos de cierres, depósitos del módulo Depósitos
// y pagos a proveedores hechos desde banco generan su movimiento automáticamente.
import React, { useCallback, useEffect, useState } from 'react';
import Swal from 'sweetalert2';
import { getCuentasBanco, crearCuentaBanco, actualizarCuentaBanco, getMovimientosBanco, crearMovimientoBanco, anularMovimientoBanco,
  getCierresBancarios, previewCierreBancario, cerrarMesBancario } from '../../services/data';
import { useSucursalActiva } from '../../context/SucursalActivaContext';
import { toMoney } from '../../utils/numbers';
import { fechaCorta, hoyGT } from '../finanzas/estados';
import PeriodoFiltro, { usePeriodo } from '../cierres/PeriodoFiltro';
import { ComprobanteLink } from '../finanzas/Comprobante';
import SucursalCampo from '../sucursales/SucursalCampo';
import '../finanzas/ui.css';
import '../proveedores/Proveedores.css';

const TIPOS = [
  ['deposito_cierre', 'Depósito de cierre', 'entrada'], ['deposito_manual', 'Depósito manual', 'entrada'], ['otro_ingreso', 'Otro ingreso', 'entrada'],
  ['pago_proveedor', 'Pago a proveedor', 'salida'], ['pago_servicio', 'Pago de servicio', 'salida'], ['transferencia', 'Transferencia', 'salida'], ['otro_egreso', 'Otro egreso', 'salida'],
];
// Los depósitos de cierre se registran desde la liquidación del cierre (no a mano).
const TIPOS_MANUALES = TIPOS.filter(([id]) => id !== 'deposito_cierre');
const TIPOS_CUENTA = ['Monetaria', 'Ahorro', 'Otra'];
const moneyOk = (v) => /^\d*(?:\.\d{0,2})?$/.test(v);
const unicos = (arr) => [...new Set(arr.filter(Boolean))].sort((a, b) => a.localeCompare(b, 'es'));

const fechaHora = (iso) => (iso ? new Date(iso).toLocaleString('es-GT', { dateStyle: 'short', timeStyle: 'short' }) : '—');
// Tooltip (hover): información básica del movimiento.
const resumenMov = (m) => [`Tipo: ${m.tipoNombre}`, `Cuenta: ${m.cuenta}`, m.sucursal && `Sucursal: ${m.sucursal}`,
  m.referencia && `Referencia: ${m.referencia}`, `Origen: ${m.origenNombre}`, `Fecha/hora: ${fechaHora(m.registradoAt)}`].filter(Boolean).join('\n');
// Saldo final: último saldo de cada cuenta en la lista (viene ordenada del más reciente al más antiguo).
const saldoFinal = (movs) => { const vistos = new Set(); return movs.reduce((s, m) => {
  if (m.saldo == null || vistos.has(m.cuentaId)) return s; vistos.add(m.cuentaId); return s + m.saldo; }, 0); };

const nombreMes = (ym) => { const [y, m] = ym.split('-').map(Number); const t = new Date(y, m - 1, 1).toLocaleDateString('es-GT', { month: 'long', year: 'numeric' }); return t.charAt(0).toUpperCase() + t.slice(1); };
const mesAnterior = () => { const d = new Date(); d.setDate(1); d.setMonth(d.getMonth() - 1); return d.toISOString().slice(0, 7); };

export default function Bancos() {
  const { sucursales, sucursalesDisponibles, sucursalId, todas } = useSucursalActiva();
  // Con una sucursal específica, una cuenta compartida con otras sucursales solo se edita desde la vista global.
  const compartidaFuera = (cta) => !todas && (cta?.sucursales || []).some((s) => s !== sucursalId);
  const [verMov, setVerMov] = useState(null);
  const [cerrando, setCerrando] = useState(false);
  const [cierres, setCierres] = useState([]);
  const cargarCierres = useCallback(() => getCierresBancarios({}).then(setCierres).catch(() => setCierres([])), []);
  useEffect(() => { cargarCierres(); }, [cargarCierres]);
  const per = usePeriodo('mes');
  const [cuentas, setCuentas] = useState([]);
  const [mov, setMov] = useState(null);
  const [f, setF] = useState({ banco: '', cuentaId: '', tipo: '' });
  const [cuentaEdit, setCuentaEdit] = useState(null); // {} = nueva
  const [nuevoMov, setNuevoMov] = useState(false);

  // Sucursal global: con una sucursal se ven sus cuentas y los movimientos de esa sucursal; con "todas", todo.
  const cargarCuentas = useCallback(() => getCuentasBanco({ sucursalId }).then((cs) => {
    setCuentas(cs);
    // Abre con la primera cuenta activa; si la elegida no es de la sucursal actual, se cambia.
    setF((x) => (cs.some((c) => c.id === x.cuentaId) || (!x.cuentaId && x.banco && cs.some((c) => c.banco === x.banco)) ? x
      : { ...x, banco: cs.find((c) => c.activo)?.banco || '', cuentaId: cs.find((c) => c.activo)?.id || '' }));
  }).catch((e) => Swal.fire('Error', e.message, 'error')), [sucursalId]);
  const cargarMov = useCallback(() => getMovimientosBanco({ desde: per.desde, hasta: per.hasta, ...f, sucursalId }).then(setMov)
    .catch((e) => Swal.fire('Error', e.message, 'error')), [per.desde, per.hasta, f, sucursalId]);
  useEffect(() => { cargarCuentas(); }, [cargarCuentas]);
  useEffect(() => { cargarMov(); }, [cargarMov]);
  const recargar = () => { cargarCuentas(); cargarMov(); };

  const activas = cuentas.filter((c) => c.activo);
  const sel = cuentas.find((c) => c.id === f.cuentaId) || null; // cuenta seleccionada en el listado
  const cierresVista = cierres.filter((x) => !f.cuentaId || x.cuentaId === f.cuentaId);
  const setFiltro = (k) => (e) => setF({ ...f, [k]: e.target.value, ...(k === 'banco' ? { cuentaId: '' } : {}) });

  const anular = async (m) => {
    const { value: motivo } = await Swal.fire({ title: 'Anular movimiento', input: 'text', inputLabel: 'Motivo',
      text: `${m.tipoNombre} por ${toMoney(m.monto)}. Queda en el historial como anulado.`, showCancelButton: true, confirmButtonText: 'Anular',
      inputValidator: (v) => (!v?.trim() ? 'Indica el motivo' : undefined) });
    if (!motivo) return false;
    try { await anularMovimientoBanco(m.id, motivo.trim()); recargar(); return true; }
    catch (e) { Swal.fire('No se pudo anular', e.message || '', 'error'); return false; }
  };

  return (
    <div className="prov-shell">
      <header className="prov-header">
        <h1>Bancos</h1>
        <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
          <button type="button" className="fx-btn" onClick={() => setCuentaEdit({})}>+ Cuenta bancaria</button>
          <button type="button" className="fx-btn" onClick={() => setCuentaEdit(sel)} disabled={!sel || compartidaFuera(sel)}
            title={compartidaFuera(sel) ? 'Cuenta compartida con otras sucursales: edítala desde "Todas las sucursales"' : undefined}>Editar cuenta</button>
          <button type="button" className="fx-btn" onClick={() => setCerrando(true)} disabled={!cuentas.some((c) => !compartidaFuera(c))}>Cierre bancario</button>
          <button type="button" className="fx-btn fx-btn--primary" onClick={() => setNuevoMov(true)} disabled={!activas.length}>+ Movimiento</button>
        </div>
      </header>

      {!cuentas.length && <p className="fx-empty">Aún no hay cuentas bancarias. Registra la primera con “+ Cuenta bancaria”.</p>}
      {cuentas.length > 0 && (
        // Banco + Cuenta (la cuenta depende del banco) → resumen compacto → historial.
        <div className="fx-card bancos-selector" role="group" aria-label="Cuenta que se consulta">
          <label>Banco<select value={f.banco} onChange={(e) => { const b = e.target.value; setF({ ...f, banco: b, cuentaId: b ? (cuentas.find((c) => c.banco === b && c.activo) || cuentas.find((c) => c.banco === b))?.id || '' : '' }); }}>
            <option value="">Todos</option>{unicos(cuentas.map((c) => c.banco)).map((b) => <option key={b}>{b}</option>)}</select></label>
          <label>Cuenta<select value={f.cuentaId} onChange={setFiltro('cuentaId')}><option value="">Todas{f.banco ? ` las de ${f.banco}` : ''}</option>
            {cuentas.filter((c) => !f.banco || c.banco === f.banco).map((c) => <option key={c.id} value={c.id}>{c.numero}{c.nombre ? ` · ${c.nombre}` : ''}{f.banco ? '' : ` (${c.banco})`}{c.activo ? '' : ' · inactiva'}</option>)}</select></label>
        </div>)}
      {sel && (
        <div className="fx-grid" style={{ marginBottom: 0 }}>
          <div className="fx-card fx-stat"><span>Saldo actual</span><b>{toMoney(sel.saldo)}</b></div>
          <div className="fx-card fx-stat"><span>Créditos / depósitos</span><b style={{ color: 'var(--ok)' }}>{toMoney(sel.entradas)}</b></div>
          <div className="fx-card fx-stat"><span>Débitos / salidas</span><b style={{ color: 'var(--danger)' }}>{toMoney(sel.salidas)}</b></div>
        </div>)}

      {/* Historial */}
      <section className="fx-card">
        <h2 style={{ margin: '0 0 8px', fontSize: 18 }}>Historial de movimientos</h2>
        <PeriodoFiltro p={per}>
          <label>Tipo<select value={f.tipo} onChange={setFiltro('tipo')}><option value="">Todos</option>
            <optgroup label="Naturaleza"><option value="entrada">Crédito / Depósito</option><option value="salida">Débito / Salida</option></optgroup>
            <optgroup label="Tipo">{TIPOS.map(([id, l]) => <option key={id} value={id}>{l}</option>)}</optgroup></select></label>
        </PeriodoFiltro>
        {!mov ? <p className="fx-empty">Cargando…</p> : !mov.movimientos.length ? <p className="fx-empty">Sin movimientos con los filtros seleccionados.</p> : (
          <table className="fx-table fx-table--stack">
            <thead><tr><th>Fecha</th><th>Descripción</th><th>Sucursal</th><th className="num">Débito</th><th className="num">Crédito</th><th className="num">Saldo</th><th>Ver</th></tr></thead>
            <tbody>{mov.movimientos.map((m) => (
              <tr key={m.id} title={resumenMov(m)}>
                <td data-label="Fecha">{fechaCorta(m.fecha)}</td>
                <td data-label="Descripción">{m.descripcion || m.tipoNombre}</td>
                <td data-label="Sucursal">{m.sucursal || '—'}</td>
                <td data-label="Débito" className="num" style={{ color: 'var(--danger)' }}>{m.salida ? toMoney(m.salida) : ''}</td>
                <td data-label="Crédito" className="num" style={{ color: 'var(--ok)' }}>{m.entrada ? toMoney(m.entrada) : ''}</td>
                <td data-label="Saldo" className="num"><b>{m.saldo == null ? '—' : toMoney(m.saldo)}</b></td>
                <td><button type="button" className="fx-link" onClick={() => setVerMov(m)}>Ver</button></td>
              </tr>))}</tbody>
            <tfoot><tr>
              <td colSpan={3} style={{ textAlign: 'right' }}><b>Totales</b></td>
              <td className="num" style={{ color: 'var(--danger)' }}><b>{toMoney(mov.salidas)}</b><small style={{ display: 'block', fontWeight: 400 }}>Total débitos</small></td>
              <td className="num" style={{ color: 'var(--ok)' }}><b>{toMoney(mov.entradas)}</b><small style={{ display: 'block', fontWeight: 400 }}>Total créditos</small></td>
              <td className="num"><b>{toMoney(saldoFinal(mov.movimientos))}</b><small style={{ display: 'block', fontWeight: 400 }}>Saldo final</small></td>
              <td />
            </tr></tfoot>
          </table>)}
        <small className="fx-empty" style={{ display: 'block', padding: '6px 0 0' }}>Pasa el mouse sobre un movimiento para ver el detalle rápido. El saldo es el de la cuenta después de cada movimiento; el saldo final suma el último saldo de cada cuenta mostrada.</small>
      </section>

      <section className="fx-card">
        <h2 style={{ margin: '0 0 8px', fontSize: 18 }}>Historial de cierres bancarios{sel ? ` · ${sel.banco} ${sel.numero}` : ''}</h2>
        {cierresVista.length ? (
          <table className="fx-table fx-table--stack">
            <thead><tr><th>Mes</th><th>Cuenta</th><th className="num">Saldo según sistema</th><th className="num">Saldo real (banco)</th><th className="num">Diferencia</th><th>Observación</th><th>Cerró</th></tr></thead>
            <tbody>{cierresVista.map((x) => (
              <tr key={x.id}>
                <td data-label="Mes">{nombreMes(x.mes)}</td>
                <td data-label="Cuenta">{x.cuenta}</td>
                <td data-label="Saldo según sistema" className="num">{toMoney(x.saldoSistema)}</td>
                <td data-label="Saldo real (banco)" className="num"><b>{toMoney(x.saldoBanco)}</b></td>
                <td data-label="Diferencia" className="num" style={{ color: x.diferencia === 0 ? 'var(--ok)' : 'var(--danger)' }}>{x.diferencia > 0 ? '+' : ''}{toMoney(x.diferencia)}</td>
                <td data-label="Observación">{x.observacion || '—'}</td>
                <td data-label="Cerró">{x.cerradoPor} · {fechaHora(x.cerradoAt)}</td>
              </tr>))}</tbody>
          </table>) : <p className="fx-empty">Aún no hay cierres bancarios{sel ? ' para esta cuenta' : ''}.</p>}
        <small className="fx-empty" style={{ display: 'block', padding: '6px 0 0' }}>El saldo real confirmado es el saldo con el que inicia el mes siguiente. Si hubo diferencia, se registró un ajuste el último día del mes (no se borran movimientos).</small>
      </section>

      {cerrando && <CierreBancarioModal cuentas={cuentas.filter((c) => !compartidaFuera(c))} cuentaInicial={compartidaFuera(sel) ? undefined : sel?.id} onClose={() => setCerrando(false)}
        onSaved={() => { setCerrando(false); recargar(); cargarCierres(); }} />}
      {verMov && <DetalleMovimiento m={verMov} onClose={() => setVerMov(null)} onAnular={async () => { if (await anular(verMov)) setVerMov(null); }} />}

      {cuentaEdit && <CuentaModal cuenta={cuentaEdit.id || todas ? cuentaEdit : { ...cuentaEdit, sucursales: [sucursalId] }} sucursales={sucursalesDisponibles} onClose={() => setCuentaEdit(null)} onSaved={() => { setCuentaEdit(null); recargar(); }} />}
      {nuevoMov && <MovimientoModal cuentas={activas} sucursales={sucursales} onClose={() => setNuevoMov(false)} onSaved={() => { setNuevoMov(false); recargar(); }} />}
    </div>
  );
}

function CuentaModal({ cuenta, sucursales, onClose, onSaved }) {
  const nueva = !cuenta.id;
  const [c, setC] = useState({ banco: cuenta.banco || '', nombre: cuenta.nombre || '', numero: cuenta.numero || '', tipoCuenta: cuenta.tipoCuenta || 'Monetaria',
    saldoInicial: cuenta.saldoInicial != null ? String(cuenta.saldoInicial) : '0', activo: cuenta.activo !== false, sucursales: cuenta.sucursales || [] });
  const [busy, setBusy] = useState(false);
  const set = (k) => (e) => setC({ ...c, [k]: e.target.value });
  const guardar = async (e) => {
    e.preventDefault();
    if (!c.sucursales.length) return Swal.fire('Cuenta bancaria', 'Asocia la cuenta al menos a una sucursal.', 'warning');
    setBusy(true);
    try { await (nueva ? crearCuentaBanco(c) : actualizarCuentaBanco(cuenta.id, c)); onSaved(); }
    catch (err) { Swal.fire('No se pudo guardar', err.message || '', 'error'); }
    finally { setBusy(false); }
  };
  return (
    <div className="fx-backdrop" role="presentation" onMouseDown={onClose}>
      <form className="fx-modal fx-modal--sm" role="dialog" aria-modal="true" aria-label="Cuenta bancaria" onSubmit={guardar} onMouseDown={(e) => e.stopPropagation()}>
        <header><div><h2>{nueva ? 'Nueva cuenta bancaria' : 'Editar cuenta bancaria'}</h2></div><button type="button" aria-label="Cerrar" onClick={onClose}>×</button></header>
        <div className="fx-form">
          <label>Banco<input value={c.banco} onChange={set('banco')} maxLength={80} required /></label>
          <label>Nombre de la cuenta<input value={c.nombre} onChange={set('nombre')} maxLength={120} placeholder="Ej.: Que Taco – operaciones" /></label>
          <label>Número de cuenta<input value={c.numero} onChange={set('numero')} maxLength={60} required /></label>
          <label>Tipo de cuenta<select value={c.tipoCuenta} onChange={set('tipoCuenta')}>{TIPOS_CUENTA.map((t) => <option key={t}>{t}</option>)}</select></label>
          <label>Saldo inicial<input inputMode="decimal" value={c.saldoInicial} onChange={(e) => moneyOk(e.target.value) && setC({ ...c, saldoInicial: e.target.value })} /></label>
          <label>Estado<select value={c.activo ? '1' : '0'} onChange={(e) => setC({ ...c, activo: e.target.value === '1' })}><option value="1">Activa</option><option value="0">Inactiva</option></select></label>
          <fieldset className="full" style={{ border: 0, padding: 0, margin: 0 }}>
            <legend style={{ fontSize: 13, fontWeight: 600 }}>Sucursales que usan esta cuenta</legend>
            <div style={{ display: 'flex', flexWrap: 'wrap', gap: '4px 14px' }}>
              {sucursales.map((s) => (
                <label key={s.id} style={{ display: 'flex', alignItems: 'center', gap: 6, fontWeight: 400 }}>
                  <input type="checkbox" checked={c.sucursales.includes(s.id)}
                    onChange={(e) => setC({ ...c, sucursales: e.target.checked ? [...c.sucursales, s.id] : c.sucursales.filter((x) => x !== s.id) })} />{s.nombre}</label>))}
            </div>
          </fieldset>
        </div>
        <div className="fx-actions"><button type="button" className="fx-btn" onClick={onClose}>Cancelar</button>
          <button className="fx-btn fx-btn--primary" disabled={busy}>{busy ? 'Guardando…' : 'Guardar'}</button></div>
      </form>
    </div>
  );
}

function MovimientoModal({ cuentas, sucursales, onClose, onSaved }) {
  const [m, setM] = useState({ cuentaId: cuentas[0]?.id || '', tipo: 'deposito_manual', fecha: hoyGT(), descripcion: '', monto: '', referencia: '', sucursalId: '', cuentaDestinoId: '' });
  const [busy, setBusy] = useState(false);
  const set = (k) => (e) => setM({ ...m, [k]: e.target.value });
  const setSucursalMov = useCallback((id) => setM((x) => (x.sucursalId === id ? x : { ...x, sucursalId: id })), []);
  const cuenta = cuentas.find((c) => c.id === m.cuentaId);
  const guardar = async (e) => {
    e.preventDefault();
    setBusy(true);
    try { await crearMovimientoBanco(m); onSaved(); }
    catch (err) { Swal.fire('No se pudo registrar', err.message || '', 'error'); }
    finally { setBusy(false); }
  };
  return (
    <div className="fx-backdrop" role="presentation" onMouseDown={onClose}>
      <form className="fx-modal fx-modal--sm" role="dialog" aria-modal="true" aria-label="Movimiento bancario" onSubmit={guardar} onMouseDown={(e) => e.stopPropagation()}>
        <header><div><h2>Nuevo movimiento bancario</h2><p>Los depósitos de cierres y pagos a proveedores desde banco se registran solos.</p></div>
          <button type="button" aria-label="Cerrar" onClick={onClose}>×</button></header>
        <div className="fx-form">
          <label className="full">Cuenta<select value={m.cuentaId} onChange={set('cuentaId')}>{cuentas.map((c) => <option key={c.id} value={c.id}>{c.banco} · {c.numero}{c.nombre ? ` · ${c.nombre}` : ''} (saldo {toMoney(c.saldo)})</option>)}</select></label>
          <label>Tipo<select value={m.tipo} onChange={set('tipo')}>
            <optgroup label="Crédito / Depósito">{TIPOS_MANUALES.filter((t) => t[2] === 'entrada').map(([id, l]) => <option key={id} value={id}>{l}</option>)}</optgroup>
            <optgroup label="Débito / Salida">{TIPOS_MANUALES.filter((t) => t[2] === 'salida').map(([id, l]) => <option key={id} value={id}>{l}</option>)}</optgroup></select></label>
          <label>Fecha<input type="date" value={m.fecha} max={hoyGT()} onChange={set('fecha')} required /></label>
          <label>Monto<input inputMode="decimal" value={m.monto} onChange={(e) => moneyOk(e.target.value) && setM({ ...m, monto: e.target.value })} required placeholder="0.00" /></label>
          <label>Referencia<input value={m.referencia} onChange={set('referencia')} maxLength={100} /></label>
          <label className="full">Descripción<input value={m.descripcion} onChange={set('descripcion')} maxLength={300} required placeholder="De dónde vino o en qué se usó" /></label>
          <SucursalCampo label="Sucursal relacionada" opcional value={m.sucursalId} onChange={setSucursalMov} permitidas={cuenta?.sucursales} />
          {m.tipo === 'transferencia' && <label>Cuenta destino <small>(si es otra cuenta propia)</small><select value={m.cuentaDestinoId} onChange={set('cuentaDestinoId')}>
            <option value="">— Externa —</option>{cuentas.filter((c) => c.id !== m.cuentaId).map((c) => <option key={c.id} value={c.id}>{c.banco} · {c.numero}</option>)}</select></label>}
        </div>
        <div className="fx-actions"><button type="button" className="fx-btn" onClick={onClose}>Cancelar</button>
          <button className="fx-btn fx-btn--primary" disabled={busy}>{busy ? 'Guardando…' : 'Registrar'}</button></div>
      </form>
    </div>
  );
}

// Ver: detalle completo del movimiento y su comprobante (si existe).
function DetalleMovimiento({ m, onClose, onAnular }) {
  const filas = [['Tipo de movimiento', m.tipoNombre], ['Banco', m.banco], ['Cuenta', m.cuenta], ['Fecha', fechaCorta(m.fecha)],
    ['Fecha/hora de registro', `${fechaHora(m.registradoAt)}${m.registradoPor ? ` · ${m.registradoPor}` : ''}`],
    ['Descripción', m.descripcion], [m.salida ? 'Débito' : 'Crédito', toMoney(m.monto)], ['Referencia', m.referencia], ['Sucursal', m.sucursal],
    ['Origen del movimiento', m.origenNombre], ['Observación', m.observacion]];
  return (
    <div className="fx-backdrop" role="presentation" onMouseDown={onClose}>
      <section className="fx-modal fx-modal--sm" role="dialog" aria-modal="true" aria-label="Detalle del movimiento" onMouseDown={(e) => e.stopPropagation()}>
        <header><div><h2>Detalle del movimiento</h2><p>{m.tipoNombre} · <b style={{ color: m.salida ? 'var(--danger)' : 'var(--ok)' }}>{m.salida ? '−' : '+'}{toMoney(m.monto)}</b></p></div>
          <button type="button" aria-label="Cerrar" onClick={onClose}>×</button></header>
        <table className="fx-table"><tbody>
          {filas.filter(([, v]) => v).map(([k, v]) => <tr key={k}><td style={{ color: 'var(--ink-muted)', fontWeight: 600, width: '40%' }}>{k}</td><td>{v}</td></tr>)}
          <tr><td style={{ color: 'var(--ink-muted)', fontWeight: 600 }}>Comprobante</td><td>{m.archivoUrl ? <ComprobanteLink url={m.archivoUrl} texto="Abrir en otra pestaña" /> : 'Sin comprobante'}</td></tr>
        </tbody></table>
        {/* La imagen solo se muestra aquí (no en la tabla); si se eliminó por retención, no se muestra. */}
        {m.archivoUrl && <img src={m.archivoUrl} alt="Comprobante del movimiento" onError={(e) => { e.currentTarget.style.display = 'none'; }}
          style={{ display: 'block', maxWidth: '100%', maxHeight: 420, margin: '10px auto 0', borderRadius: 8, border: '1px solid var(--line)' }} />}
        <div className="fx-actions">
          {m.origen === 'manual' && <button type="button" className="fx-btn" style={{ color: 'var(--danger)', marginRight: 'auto' }} onClick={onAnular}>Anular</button>}
          <button type="button" className="fx-btn" onClick={onClose}>Cerrar</button>
        </div>
      </section>
    </div>
  );
}

// Cierre bancario: cuadra el saldo de una cuenta al final del mes contra el saldo real del banco.
function CierreBancarioModal({ cuentas, cuentaInicial, onClose, onSaved }) {
  const [mes, setMes] = useState(mesAnterior());
  const [cuentaId, setCuentaId] = useState(cuentaInicial || cuentas.find((c) => c.activo)?.id || cuentas[0]?.id || '');
  const [prev, setPrev] = useState(null);
  const [saldoBanco, setSaldoBanco] = useState('');
  const [observacion, setObservacion] = useState('');
  const [busy, setBusy] = useState(false);
  useEffect(() => {
    if (!cuentaId || !/^\d{4}-\d{2}$/.test(mes)) return;
    setPrev(null);
    previewCierreBancario(cuentaId, mes).then(setPrev).catch((e) => setPrev({ error: e.message }));
  }, [cuentaId, mes]);
  const banco = /^-?\d+(\.\d{1,2})?$/.test(saldoBanco) ? Number(saldoBanco) : null;
  const diferencia = prev?.saldoSistema != null && banco !== null ? Math.round((banco - prev.saldoSistema) * 100) / 100 : null;
  const bloqueado = !prev || prev.error || prev.cerrado || (prev.ultimoMesCerrado && mes <= prev.ultimoMesCerrado) || mes >= new Date().toISOString().slice(0, 7);
  const guardar = async (e) => {
    e.preventDefault();
    if (banco === null) return Swal.fire('Cierre bancario', 'Indica el saldo real según el banco.', 'warning');
    if (diferencia !== 0 && !observacion.trim()) return Swal.fire('Cierre bancario', 'Hay diferencia: explica el motivo en la observación.', 'warning');
    const ok = await Swal.fire({ title: `Cerrar ${nombreMes(mes)}`, icon: 'question', showCancelButton: true, confirmButtonText: 'Cerrar mes',
      text: `El saldo confirmado ${toMoney(banco)} será el saldo inicial del mes siguiente.${diferencia ? ` Se registrará un ajuste de ${toMoney(diferencia)}.` : ''} Después no se podrán registrar ni anular movimientos de ese mes.` });
    if (!ok.isConfirmed) return;
    setBusy(true);
    try { await cerrarMesBancario({ cuentaId, mes, saldoBanco: banco.toFixed(2), observacion }); onSaved(); }
    catch (err) { Swal.fire('No se pudo cerrar', err.message || '', 'error'); }
    finally { setBusy(false); }
  };
  return (
    <div className="fx-backdrop" role="presentation" onMouseDown={onClose}>
      <form className="fx-modal fx-modal--sm" role="dialog" aria-modal="true" aria-label="Cierre bancario" onSubmit={guardar} onMouseDown={(e) => e.stopPropagation()}>
        <header><div><h2>Cierre bancario</h2><p>Cuadra la cuenta al final del mes contra el estado de cuenta del banco.</p></div>
          <button type="button" aria-label="Cerrar" onClick={onClose}>×</button></header>
        <div className="fx-form">
          <label>Mes a cerrar<input type="month" value={mes} max={mesAnterior()} onChange={(e) => setMes(e.target.value)} required /></label>
          <label>Cuenta bancaria<select value={cuentaId} onChange={(e) => setCuentaId(e.target.value)}>
            {cuentas.map((c) => <option key={c.id} value={c.id}>{c.banco} · {c.numero}{c.nombre ? ` · ${c.nombre}` : ''}</option>)}</select></label>
          <label>Saldo según sistema<input value={prev?.saldoSistema != null ? toMoney(prev.saldoSistema) : 'Calculando…'} readOnly />
            {prev?.movimientos != null && <small>{prev.movimientos} movimiento(s) en el mes · saldo al último día</small>}</label>
          <label>Saldo real según banco<input inputMode="decimal" value={saldoBanco} onChange={(e) => /^-?\d*(\.\d{0,2})?$/.test(e.target.value) && setSaldoBanco(e.target.value)} placeholder="0.00" required /></label>
          <label className="full">Diferencia<input readOnly value={diferencia == null ? '—' : `${diferencia > 0 ? '+' : ''}${toMoney(diferencia)}${diferencia === 0 ? ' · Cuadrado' : ''}`}
            style={{ color: diferencia == null ? undefined : diferencia === 0 ? 'var(--ok)' : 'var(--danger)', fontWeight: 700 }} /></label>
          <label className="full">Observación<textarea rows={2} value={observacion} onChange={(e) => setObservacion(e.target.value)} maxLength={500}
            placeholder={diferencia ? 'Obligatoria si hay diferencia: comisiones, cargos del banco, depósito no registrado…' : 'Opcional'} /></label>
        </div>
        {prev?.error && <p role="alert" className="fx-empty" style={{ color: 'var(--danger)' }}>{prev.error}</p>}
        {prev && !prev.error && (prev.cerrado || (prev.ultimoMesCerrado && mes <= prev.ultimoMesCerrado)) &&
          <p role="alert" className="fx-empty" style={{ color: 'var(--warn-text)' }}>Ese mes ya está cerrado (último cierre de esta cuenta: {nombreMes(prev.ultimoMesCerrado)}).</p>}
        <div className="fx-actions"><button type="button" className="fx-btn" onClick={onClose}>Cancelar</button>
          <button className="fx-btn fx-btn--primary" disabled={busy || bloqueado}>{busy ? 'Cerrando…' : 'Cerrar mes'}</button></div>
      </form>
    </div>
  );
}
