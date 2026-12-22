import React, { useCallback, useEffect, useRef, useState } from 'react';
import Swal from 'sweetalert2';
import { useSucursalActiva } from '../../context/SucursalActivaContext';
import { getTareasSeguimiento, completarTarea, reabrirTarea } from '../../services/data';
import MyCalendar from '../calendario/MyCalendar';
import DepositosModal from '../finanzas/DepositosModal';
import ProveedorDetalleModal from '../proveedores/ProveedorDetalleModal';
import CierreDetalleModal from '../cierres/CierreDetalleModal';
import '../finanzas/ui.css';
import './Agenda.css';

const fecha = (iso) => (iso ? new Date(iso).toLocaleDateString('es-GT', { day: '2-digit', month: '2-digit', year: 'numeric' }) : '—');
const fechaHora = (iso) => (iso ? new Date(iso).toLocaleString('es-GT', { dateStyle: 'short', timeStyle: 'short' }) : '—');

// ¿Cuándo tengo que atenderlo? Pagos a proveedores, depósito pendiente y tareas por fecha.
export default function Agenda() {
  const { sucursalId, sucursales } = useSucursalActiva();
  const calendarRef = useRef(null);
  const [proveedorId, setProveedorId] = useState(null);
  const [showDepositos, setShowDepositos] = useState(false);
  const [cierreId, setCierreId] = useState(null);
  const [seg, setSeg] = useState({ pendientes: [], completadas: [] });
  const [verHistorial, setVerHistorial] = useState(false);

  const cargarSeguimiento = useCallback(async () => {
    if (!sucursalId) return;
    try { setSeg(await getTareasSeguimiento(sucursalId)); } catch { setSeg({ pendientes: [], completadas: [] }); }
  }, [sucursalId]);
  useEffect(() => { cargarSeguimiento(); }, [cargarSeguimiento]);
  const recargar = () => { calendarRef.current?.reload?.(); cargarSeguimiento(); };

  const cambiarEstado = async (t, completar) => {
    if (!completar) {
      const ok = await Swal.fire({ title: 'Reabrir actividad', text: `"${t.titulo}" volverá a pendientes activos.`, icon: 'question', showCancelButton: true, confirmButtonText: 'Reabrir' });
      if (!ok.isConfirmed) return;
    }
    try { await (completar ? completarTarea : reabrirTarea)(sucursalId, t.id); recargar(); }
    catch (e) { Swal.fire('Error', e.message || 'No se pudo actualizar la actividad.', 'error'); }
  };

  return (
    <div className="agenda-shell">
      <header className="agenda-header">
        <div><h1>Agenda</h1><p>Vencimientos, depósitos y tareas por fecha.</p></div>
        <button className="fx-btn fx-btn--primary" onClick={() => calendarRef.current?.openAddModal?.()}>+ Añadir tarea</button>
      </header>

      {(seg.pendientes.length > 0 || seg.completadas.length > 0) && (
        <section className="fx-card agenda-seguimiento" aria-label="Actividades hasta completar">
          <div className="agenda-seguimiento-hd">
            <h2>Pendientes hasta completar <span className="fx-badge fx-badge--hoy">{seg.pendientes.length}</span></h2>
            {seg.completadas.length > 0 && <button type="button" className="fx-link" onClick={() => setVerHistorial((v) => !v)}>{verHistorial ? 'Ocultar historial' : `Ver completadas (${seg.completadas.length})`}</button>}
          </div>
          {seg.pendientes.length ? (
            <table className="fx-table fx-table--stack">
              <thead><tr><th>Actividad</th><th>Desde</th><th>Prioridad</th><th>Estado</th><th /></tr></thead>
              <tbody>{seg.pendientes.map((t) => (
                <tr key={t.id}>
                  <td data-label="Actividad"><b>{t.titulo}</b>{t.descripcion && <small className="fx-empty" style={{ display: 'block', padding: 0 }}>{t.descripcion}</small>}</td>
                  <td data-label="Desde">{fecha(t.inicioAt)}</td>
                  <td data-label="Prioridad">{t.prioridad}</td>
                  <td data-label="Estado"><span className="fx-badge fx-badge--hoy">Pendiente</span></td>
                  <td><button type="button" className="fx-btn fx-btn--primary" onClick={() => cambiarEstado(t, true)}>✓ Completar</button></td>
                </tr>))}</tbody>
            </table>
          ) : <p className="fx-empty">No hay actividades pendientes.</p>}
          {verHistorial && seg.completadas.length > 0 && (
            <table className="fx-table fx-table--stack" style={{ marginTop: 8 }}>
              <thead><tr><th>Completada</th><th>Finalizada</th><th>Por</th><th>Estado</th><th /></tr></thead>
              <tbody>{seg.completadas.map((t) => (
                <tr key={t.id}>
                  <td data-label="Completada">{t.titulo}</td>
                  <td data-label="Finalizada">{fechaHora(t.completadoAt)}</td>
                  <td data-label="Por">{t.completadoPor || '—'}</td>
                  <td data-label="Estado"><span className="fx-badge fx-badge--completado">Completada</span></td>
                  <td><button type="button" className="fx-link" onClick={() => cambiarEstado(t, false)}>Reabrir</button></td>
                </tr>))}</tbody>
            </table>)}
        </section>
      )}

      <ul className="agenda-leyenda" aria-label="Leyenda">
        <li><i style={{ background: 'var(--info)' }} />Pago próximo</li>
        <li><i style={{ background: 'var(--danger)' }} />Pago vencido</li>
        <li><i style={{ background: 'var(--partial)' }} />Pago parcial</li>
        <li><i style={{ background: 'var(--ok-muted)' }} />Pagado</li>
        <li><i style={{ background: 'var(--event-deposit)' }} />Depósito</li>
        <li><i style={{ background: 'var(--warn)' }} />Por liquidar</li>
        <li><i style={{ background: 'var(--event-task)' }} />Tarea</li>
      </ul>
      <div className="fx-card agenda-cal">
        <MyCalendar ref={calendarRef} sucursalId={sucursalId} sucursales={sucursales} onTareasChanged={cargarSeguimiento}
          onVerProveedor={(id) => id && setProveedorId(id)} onVerDeposito={() => setShowDepositos(true)} onVerCierre={setCierreId} />
      </div>
      {proveedorId && <ProveedorDetalleModal proveedorId={proveedorId} sucursalId={sucursalId} onClose={() => { setProveedorId(null); recargar(); }} onChanged={recargar} />}
      {cierreId && <CierreDetalleModal cierreId={cierreId} onClose={() => { setCierreId(null); recargar(); }} onChanged={recargar} />}
      {showDepositos && <DepositosModal sucursalId={sucursalId} isAdmin onClose={() => { setShowDepositos(false); recargar(); }} onSaved={recargar} />}
    </div>
  );
}
