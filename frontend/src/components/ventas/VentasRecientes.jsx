import React, { useCallback, useEffect, useState } from 'react';
import { useSucursalActiva } from '../../context/SucursalActivaContext';
import { listVentasPOS } from '../../services/data';
import SucursalSelector from '../nav-bar/SucursalSelector';
import './VentasRecientes.css';

const money = (v) => `Q ${Number(v || 0).toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`;

export default function VentasRecientes() {
  const { sucursalId, sucursalActiva, sucursales, isAdmin, todas } = useSucursalActiva();
  const [scope, setScope] = useState(isAdmin && todas ? '' : sucursalId);
  const [ventas, setVentas] = useState([]);
  const [cargando, setCargando] = useState(true);
  const [filtro, setFiltro] = useState('');

  useEffect(() => {
    setScope(isAdmin && todas ? '' : sucursalId);
  }, [sucursalId, isAdmin, todas]);

  const cargar = useCallback(async () => {
    setCargando(true);
    try {
      const data = await listVentasPOS(scope || '');
      setVentas(Array.isArray(data) ? data : []);
    } catch {
      setVentas([]);
    } finally {
      setCargando(false);
    }
  }, [scope]);

  useEffect(() => {
    cargar();
  }, [cargar]);

  const search = filtro.trim().toLowerCase();
  const filtradas = ventas.filter((v) => {
    if (!search) return true;
    return (
      String(v.numero).includes(search) ||
      (v.cliente && v.cliente.toLowerCase().includes(search)) ||
      (v.cajero_nombre && v.cajero_nombre.toLowerCase().includes(search)) ||
      (v.forma_pago && v.forma_pago.toLowerCase().includes(search))
    );
  });

  const totalMonto = filtradas.reduce((acc, v) => acc + Number(v.total || 0), 0);

  return (
    <main className="vr-page">
      <header className="vr-head">
        <div>
          <p className="vr-kicker">VENTAS Y PUNTO DE VENTA</p>
          <h1>Ventas recientes</h1>
          <span>
            {scope
              ? `Historial de tickets emitidos en ${sucursalActiva?.nombre || sucursales.find((s) => s.id === scope)?.nombre}`
              : 'Historial de tickets emitidos en todas las sucursales'}
          </span>
        </div>
        <div className="vr-actions">
          {isAdmin && todas && (
            <div className="vr-branch-switch">
              <label htmlFor="vr-sucursal">Sucursal</label>
              <SucursalSelector
                id="vr-sucursal"
                allowAll={true}
                sucursales={sucursales}
                value={scope}
                onChange={setScope}
              />
            </div>
          )}
          <button type="button" className="vr-refresh-btn" onClick={cargar}>
            ↻ Actualizar
          </button>
        </div>
      </header>

      <section className="vr-stats-grid">
        <article className="vr-stat-card">
          <span className="vr-stat-icon vr-stat-icon--green">$</span>
          <div className="vr-stat-body">
            <small>Total vendido</small>
            <strong>{money(totalMonto)}</strong>
            <span>{filtradas.length} venta{filtradas.length === 1 ? '' : 's'} registradas</span>
          </div>
        </article>
        <article className="vr-stat-card">
          <span className="vr-stat-icon vr-stat-icon--blue">#</span>
          <div className="vr-stat-body">
            <small>Último ticket emitido</small>
            <strong>{filtradas.length > 0 ? `Ticket #${filtradas[0].numero}` : 'Sin ventas'}</strong>
            <span>
              {filtradas.length > 0
                ? new Date(filtradas[0].created_at).toLocaleString('es-GT', { dateStyle: 'short', timeStyle: 'short' })
                : '—'}
            </span>
          </div>
        </article>
      </section>

      <section className="vr-card">
        <div className="vr-toolbar">
          <input
            type="search"
            value={filtro}
            onChange={(e) => setFiltro(e.target.value)}
            placeholder="Buscar por cliente, cajero o # ticket..."
          />
          <strong>{filtradas.length} tickets encontrados</strong>
        </div>

        <div className="vr-table-wrap">
          {cargando ? (
            <p className="vr-empty">Cargando ventas recientes…</p>
          ) : (
            <table className="vr-table">
              <thead>
                <tr>
                  <th>Ticket #</th>
                  <th>Fecha y Hora</th>
                  <th>Sucursal</th>
                  <th>Cajero</th>
                  <th>Cliente</th>
                  <th>Pago</th>
                  <th>Detalle de productos</th>
                  <th style={{ textAlign: 'right' }}>Total</th>
                </tr>
              </thead>
              <tbody>
                {filtradas.map((v) => (
                  <tr key={v.id}>
                    <td>
                      <strong className="vr-ticket-num">#{v.numero}</strong>
                    </td>
                    <td>
                      <strong>{new Date(v.created_at).toLocaleDateString('es-GT')}</strong>
                      <small>{new Date(v.created_at).toLocaleTimeString('es-GT', { hour: '2-digit', minute: '2-digit' })}</small>
                    </td>
                    <td>
                      <span className="vr-branch-badge">{v.sucursal_nombre || v.sucursal_id}</span>
                    </td>
                    <td>{v.cajero_nombre || '—'}</td>
                    <td>{v.cliente || <span className="vr-muted">Consumidor final</span>}</td>
                    <td>
                      <span className="vr-pay-pill">{v.forma_pago}</span>
                      {v.forma_pago === 'Efectivo' && Number(v.cambio) > 0 && (
                        <small className="vr-change">Cambio: {money(v.cambio)}</small>
                      )}
                    </td>
                    <td>
                      <div className="vr-items-cell">
                        {Array.isArray(v.items) && v.items.length > 0 ? (
                          v.items.map((it, idx) => (
                            <div key={idx} className="vr-item-line">
                              <strong>{it.cantidad}</strong> × {it.producto}
                              <span>({money(it.subtotal)})</span>
                            </div>
                          ))
                        ) : (
                          <span className="vr-muted">Sin detalle</span>
                        )}
                      </div>
                    </td>
                    <td className="vr-total-cell">{money(v.total)}</td>
                  </tr>
                ))}
                {!filtradas.length && (
                  <tr>
                    <td colSpan={8} className="vr-empty">
                      {filtro ? 'No se encontraron tickets con ese criterio.' : 'Aún no hay ventas registradas.'}
                    </td>
                  </tr>
                )}
              </tbody>
            </table>
          )}
        </div>
      </section>
    </main>
  );
}
