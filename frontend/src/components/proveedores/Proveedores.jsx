import React, { useCallback, useEffect, useMemo, useState } from 'react';
import { listProveedores } from '../../services/data';
import { useSucursalActiva } from '../../context/SucursalActivaContext';
import { toMoney } from '../../utils/numbers';
import { fechaCorta } from '../finanzas/estados';
import ProveedorFormModal from './ProveedorFormModal';
import ProveedorDetalleModal from './ProveedorDetalleModal';
import CompraCreditoModal from './CompraCreditoModal';
import '../finanzas/ui.css';
import './Proveedores.css';

// ¿A quién le debo y bajo qué condiciones? Saldos de la sucursal activa (menú lateral).
export default function Proveedores() {
  const { sucursalId } = useSucursalActiva();
  const [lista, setLista] = useState([]);
  const [cargando, setCargando] = useState(true);
  const [buscar, setBuscar] = useState('');
  const [verInactivos, setVerInactivos] = useState(false);
  const [form, setForm] = useState(null);       // null | {} (nuevo) | proveedor
  const [detalle, setDetalle] = useState(null); // id
  const [compra, setCompra] = useState(null);   // null | proveedorId inicial

  const cargar = useCallback(async () => {
    if (!sucursalId) return;
    setCargando(true);
    try { setLista(await listProveedores(sucursalId)); } catch { setLista([]); } finally { setCargando(false); }
  }, [sucursalId]);
  useEffect(() => { cargar(); }, [cargar]);

  const [situacion, setSituacion] = useState(''); // '', 'saldo', 'vencido'
  const resumen = useMemo(() => lista.filter(p => verInactivos || p.activo).reduce((acc, p) => {
    acc.total += 1;
    acc.saldo += Number(p.saldo) || 0;
    acc.vencido += Number(p.vencido) || 0;
    if (Number(p.saldo) > 0) acc.conSaldo += 1;
    return acc;
  }, { total: 0, saldo: 0, vencido: 0, conSaldo: 0 }), [lista, verInactivos]);
  const visibles = useMemo(() => {
    const q = buscar.trim().toLowerCase();
    return lista.filter((p) => (verInactivos || p.activo) && (!situacion || (situacion === 'saldo' ? p.saldo > 0 : p.vencido > 0)) &&
      (!q || [p.nombre, p.nombreComercial, p.nit, p.contacto].some((x) => String(x || '').toLowerCase().includes(q))));
  }, [lista, buscar, verInactivos, situacion]);

  return (
    <div className="prov-shell">
      <header className="prov-header">
        <div className="prov-heading"><span className="prov-eyebrow">COMPRAS Y CUENTAS POR PAGAR</span><h1>Proveedores</h1><p>Consulta tus contactos y lleva el control de los saldos pendientes.</p></div>
        <div className="prov-actions">
          <button className="fx-btn prov-btn-credit" onClick={() => setCompra('')}><span aria-hidden="true">＋</span> Registrar compra a crédito</button>
          <button className="fx-btn fx-btn--primary prov-btn-create" onClick={() => setForm({})}><span aria-hidden="true">＋</span> Crear proveedor</button>
        </div>
      </header>
      <section className="prov-summary" aria-label="Resumen de proveedores">
        <article className="prov-summary-card"><span className="prov-summary-icon">♧</span><div><span>Proveedores activos</span><strong>{resumen.total}</strong></div></article>
        <article className="prov-summary-card"><span className="prov-summary-icon prov-summary-icon--blue">◷</span><div><span>Con saldo pendiente</span><strong>{resumen.conSaldo}</strong></div></article>
        <article className="prov-summary-card"><span className="prov-summary-icon prov-summary-icon--gold">Q</span><div><span>Saldo total</span><strong>{toMoney(resumen.saldo)}</strong></div></article>
        <article className="prov-summary-card"><span className="prov-summary-icon prov-summary-icon--red">!</span><div><span>Saldo vencido</span><strong className={resumen.vencido > 0 ? 'prov-summary-danger' : ''}>{toMoney(resumen.vencido)}</strong></div></article>
      </section>
      <section className="prov-list-card">
        <div className="prov-list-heading"><div><h2>Directorio</h2><p>Proveedores registrados y estado de sus cuentas</p></div><span className="prov-result-count">{visibles.length} {visibles.length === 1 ? 'proveedor' : 'proveedores'}</span></div>
        <div className="prov-filtros">
          <label className="prov-search"><span aria-hidden="true">⌕</span><input type="search" placeholder="Buscar por nombre, NIT o contacto" value={buscar} onChange={(e) => setBuscar(e.target.value)} aria-label="Buscar proveedor" />{buscar && <button type="button" onClick={() => setBuscar('')} aria-label="Limpiar búsqueda">×</button>}</label>
          <label className="prov-situation">Situación<select value={situacion} onChange={(e) => setSituacion(e.target.value)}><option value="">Todos</option><option value="saldo">Con saldo pendiente</option><option value="vencido">Con saldo vencido</option></select></label>
          <label className="prov-inactive-toggle"><input type="checkbox" checked={verInactivos} onChange={(e) => setVerInactivos(e.target.checked)} /><span>Incluir deshabilitados</span></label>
        </div>
        {cargando ? <div className="prov-state"><span className="prov-spinner"/><p>Cargando proveedores…</p></div> : visibles.length ? (
          <div className="prov-table-wrap"><table className="prov-table">
            <thead><tr><th>Proveedor</th><th>Contacto</th><th className="num">Crédito</th><th className="num">Saldo</th><th className="num">Vencido</th><th>Próximo vencimiento</th><th><span className="sr-only">Acciones</span></th></tr></thead>
            <tbody>{visibles.map((p) => (
              <tr key={p.id} className={p.activo ? '' : 'prov-inactivo'}>
                <td data-label="Proveedor"><button className="prov-name-link" onClick={() => setDetalle(p.id)}>{p.nombre}</button>
                  {p.nombreComercial && <small className="prov-sub">{p.nombreComercial}</small>}{!p.activo && <small className="prov-status">Deshabilitado</small>}</td>
                <td data-label="Contacto"><span className="prov-contact">{[p.contacto, p.telefono].filter(Boolean).join(' · ') || '—'}</span></td>
                <td data-label="Crédito" className="num"><span className="prov-credit-days">{p.diasCredito} días</span></td>
                <td data-label="Saldo" className="num"><b className="prov-money">{toMoney(p.saldo)}</b></td>
                <td data-label="Vencido" className="num"><b className={p.vencido > 0 ? 'prov-overdue' : 'prov-money-muted'}>{toMoney(p.vencido)}</b></td>
                <td data-label="Próximo vencimiento"><span className="prov-date">{fechaCorta(p.proximoVencimiento)}</span></td>
                <td data-label="Acciones"><div className="prov-row-actions">
                  <button className="prov-action-btn" onClick={() => setDetalle(p.id)}>Ver</button>
                  <button className="prov-action-btn" onClick={() => setForm(p)}>Editar</button>
                  {p.activo && <button className="prov-action-btn prov-action-btn--buy" onClick={() => setCompra(p.id)}>Registrar compra</button>}
                </div></td>
              </tr>))}
            </tbody>
          </table></div>
        ) : <div className="prov-state prov-empty"><span className="prov-empty-icon">♧</span><h3>{lista.length ? 'No encontramos proveedores' : 'Tu directorio está vacío'}</h3><p>{lista.length ? 'Prueba con otro nombre o cambia los filtros.' : 'Agrega tu primer proveedor para empezar a registrar compras y saldos.'}</p>{!lista.length && <button className="fx-btn fx-btn--primary" onClick={() => setForm({})}>＋ Crear proveedor</button>}</div>}
      </section>
      {form && <ProveedorFormModal proveedor={form.id ? form : null} onClose={() => setForm(null)} onSaved={() => { setForm(null); cargar(); }} />}
      {detalle && <ProveedorDetalleModal proveedorId={detalle} sucursalId={sucursalId} onClose={() => setDetalle(null)} onChanged={cargar} />}
      {compra !== null && <CompraCreditoModal sucursalId={sucursalId} proveedorIdInicial={compra} onClose={() => setCompra(null)} onSaved={() => { setCompra(null); cargar(); }} />}
    </div>
  );
}
