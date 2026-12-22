// src/components/finanzas/Finanzas.js
// Pantalla principal. Administrador: Dashboard (¿qué necesito atender?).
// Cajero: solo su checklist de pagos del día, sin información financiera.
import React, { useCallback, useEffect, useMemo, useState } from 'react';
import { useNavigate, Navigate } from 'react-router-dom';
import { getDashboard, listIncidenciasPOS, actualizarIncidenciaPOS } from '../../services/data';
import { useSucursalActiva } from '../../context/SucursalActivaContext';
import { toMoney } from '../../utils/numbers';
import { nombreTurno } from '../../utils/turnos';
import { EstadoBadge, fechaCorta, relativo } from './estados';
import DepositosModal from './DepositosModal';
import ProveedorDetalleModal from '../proveedores/ProveedorDetalleModal';
import CierreDetalleModal from '../cierres/CierreDetalleModal';
import { claseLiquidacion } from '../cierres/LiquidacionSeccion';
import './Finanzas.css';
import './ui.css';
import './Dashboard.css';

/* ========= Helpers ========= */
export default function Finanzas({ redirectToAgenda = false }) {
  const { sucursalId, isAdmin, loaded } = useSucursalActiva();
  if (!loaded) return <div className="home-shell"><p className="fx-empty">Cargando…</p></div>;
  if (!isAdmin) return <Navigate to="/Finanzas/Caja" replace />;
  return redirectToAgenda ? <Navigate to="/Finanzas/Agenda" replace /> : <Dashboard sucursalId={sucursalId} />;
}

/* ============================ Dashboard (Admin) ============================ */
const plural = (n, uno, varios) => `${n} ${n === 1 ? uno : varios}`;

function DashIcon({ tipo = 'money' }) {
  const paths = {
    money: <><rect x="3" y="5" width="18" height="14" rx="3"/><circle cx="12" cy="12" r="3"/><path d="M6 9h.01M18 15h.01"/></>,
    stock: <><path d="m12 3 9 5-9 5-9-5 9-5Z"/><path d="M3 8v9l9 5 9-5V8M12 13v9"/></>,
    clock: <><circle cx="12" cy="12" r="9"/><path d="M12 7v5l3 2"/></>,
    check: <><circle cx="12" cy="12" r="9"/><path d="m8 12 3 3 5-6"/></>,
    arrow: <><path d="M5 12h14m-5-5 5 5-5 5"/></>,
  };
  return <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.6" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">{paths[tipo]}</svg>;
}

function Kpi({ titulo, valor, detalle, tono = 'neutro', onClick, accion }) {
  const Tag = onClick ? 'button' : 'div';
  return (
    <Tag type={onClick ? 'button' : undefined} className={`dash-kpi dash-kpi--${tono}`} onClick={onClick}>
      <span className="dash-kpi-heading"><span className="dash-kpi-titulo">{titulo}</span><span className="dash-kpi-icon"><DashIcon tipo={titulo.includes('Stock') ? 'stock' : titulo.includes('pago') || titulo.includes('vencidos') ? 'clock' : 'money'} /></span></span>
      <strong className="dash-kpi-valor">{valor}</strong>
      {detalle && <span className="dash-kpi-detalle">{detalle}</span>}
      {accion && <span className="dash-kpi-accion">{accion}<DashIcon tipo="arrow" /></span>}
    </Tag>
  );
}

function Dashboard({ sucursalId }) {
  const navigate = useNavigate();
  const { nombreSucursal } = useSucursalActiva();
  const [data, setData] = useState(null);
  const [error, setError] = useState('');
  const [verCompletados, setVerCompletados] = useState(false);
  const [showDepositos, setShowDepositos] = useState(false);
  const [proveedorId, setProveedorId] = useState(null);
  const [cierreId, setCierreId] = useState(null);
  const [incidencias, setIncidencias] = useState([]);
  const [incidenciasBusy, setIncidenciasBusy] = useState(false);
  const [estadoIncidencias, setEstadoIncidencias] = useState('Abiertas');

  const cargar = useCallback(async () => {
    if (!sucursalId) return;
    try {
      const [dashboard, alertas] = await Promise.all([getDashboard(sucursalId), listIncidenciasPOS(sucursalId, estadoIncidencias)]);
      setData(dashboard); setIncidencias(alertas || []); setError('');
    }
    catch (e) { setError(e.message || 'No se pudo cargar el dashboard'); }
  }, [sucursalId, estadoIncidencias]);
  useEffect(() => { setData(null); cargar(); }, [cargar]);

  const seguimientos = useMemo(() => (data?.seguimientos || []).filter((s) => verCompletados || s.estado !== 'Completado'), [data, verCompletados]);
  const completados = (data?.seguimientos || []).filter((s) => s.estado === 'Completado').length;

  const accion = (s) => {
    if (s.tipo === 'Depósito') return setShowDepositos(true);
    if (s.tipo === 'Proveedor' && s.proveedorId) return setProveedorId(s.proveedorId);
    if (s.tipo === 'Tarea') return navigate('/Finanzas/Agenda');
    if (s.tipo === 'Cierre') return navigate(s.cierreId ? `/Finanzas/Cierres?ver=${s.cierreId}` : '/Finanzas/Cierres');
    if (s.tipo === 'Liquidación') return setCierreId(s.cierreId);
  };

  const cambiarEstadoIncidencia = async (incidencia, estado) => {
    setIncidenciasBusy(true);
    try {
      await actualizarIncidenciaPOS(incidencia.id, estado);
      const actualizadas = await listIncidenciasPOS(sucursalId, estadoIncidencias);
      setIncidencias(actualizadas || []);
    } catch (e) { setError(e.message || 'No se pudo actualizar la incidencia'); }
    finally { setIncidenciasBusy(false); }
  };

  const d = data;
  return (
    <div className="dash-shell">
      <header className="dash-header">
        <div><span className="dash-eyebrow">CONTROL OPERATIVO</span><h1>Resumen de operación</h1><p>{nombreSucursal || 'Dashboard'}<span aria-hidden="true"> · </span>{new Date().toLocaleDateString('es-GT', { day: 'numeric', month: 'long', year: 'numeric', timeZone: 'America/Guatemala' })}</p></div>
        <button className="fx-btn dash-agenda" onClick={() => navigate('/Finanzas/Agenda')}><DashIcon tipo="clock" />Ver agenda</button>
      </header>
      {error && <p role="alert">{error}</p>}
      {!d && !error && <p className="fx-empty">Cargando…</p>}
      {d && <>
        <section className="fx-card dash-pos-incidents" aria-labelledby="dash-pos-incidents-title">
          <div className="dash-seg-head"><div><h2 id="dash-pos-incidents-title">Avisos del punto de venta <span className="dash-count">{incidencias.length}</span></h2><p>Ventas con inventario, receta o precio pendiente de revisar</p></div><label className="dash-pos-filter">Estado<select value={estadoIncidencias} onChange={(e) => setEstadoIncidencias(e.target.value)}><option value="Abiertas">Pendientes y en revisión</option><option value="Pendiente">Pendientes</option><option value="En revisión">En revisión</option><option value="Resuelta">Resueltas</option><option value="Todas">Todas</option></select></label></div>
          {incidencias.length ? <div className="dash-pos-incidents-list">{incidencias.map((x) => {
            const detalle = Array.isArray(x.detalle) ? x.detalle : [];
            return <article key={x.id}>
              <div className="dash-pos-incident-meta"><span className="dash-pos-incident-kind">{x.tipo}</span><span>Venta #{x.ventaNumero} · {toMoney(x.ventaTotal)}</span><span>{x.sucursal} · {x.cajero}</span><time>{new Date(x.createdAt).toLocaleString('es-GT',{dateStyle:'short',timeStyle:'short',timeZone:'America/Guatemala'})}</time>{x.motivo && <span>Motivo: {x.motivo}</span>}{x.resueltaPor && <span>Resuelta por {x.resueltaPor}</span>}</div>
              <ul>{detalle.slice(0, 4).map((f, n) => <li key={`${x.id}-${n}`}><b>{f.producto}</b>: {f.precioExcepcional ? f.insumo : f.recetaIncompleta ? f.insumo : f.productoFaltante ? `faltaron ${Number(f.faltante || 0).toFixed(3)} ${f.unidad || ''} en existencia` : `${f.insumo}, faltaron ${Number(f.faltante || 0).toFixed(3)} ${f.unidad || ''}`}</li>)}</ul>
              <div className="dash-pos-incident-actions"><span className={`fx-badge fx-badge--${x.estado === 'En revisión' ? 'proximo' : x.estado === 'Resuelta' ? 'completado' : 'pendiente'}`}>{x.estado}</span>{x.estado !== 'Resuelta' && <div>{x.estado === 'Pendiente' && <button className="fx-btn" disabled={incidenciasBusy} onClick={() => cambiarEstadoIncidencia(x,'En revisión')}>Revisar</button>}<button className="fx-btn fx-btn--primary" disabled={incidenciasBusy} onClick={() => cambiarEstadoIncidencia(x,'Resuelta')}>Resolver</button></div>}</div>
            </article>;
          })}</div> : <div className="dash-empty-state"><span className="dash-empty-icon"><DashIcon tipo="check" /></span><div><strong>No hay avisos para mostrar</strong><p>Las ventas con excepciones aparecerán aquí para revisión.</p></div></div>}
        </section>
        {d.deposito.situacion && (
          <p role="alert" className="dash-alerta">
            {d.deposito.situacion.tipo === 'reserva_incompleta'
              ? `El efectivo en caja no alcanza para la reserva de la próxima apertura: faltan ${toMoney(d.deposito.situacion.monto)}.`
              : `Los depósitos superan el efectivo registrado por ${toMoney(d.deposito.situacion.monto)}. Revisa el detalle de depósitos.`}
          </p>
        )}
        <section className="dash-finanzas" aria-labelledby="dash-finanzas-titulo">
          <div className="dash-section-heading"><h2 id="dash-finanzas-titulo">Prioridades financieras</h2><span>Saldos actuales y próximos vencimientos</span></div>
          <div className="dash-kpis">
          <Kpi titulo="Dinero pendiente de depositar" valor={toMoney(d.deposito.pendiente)} tono={d.deposito.pendiente > 0 ? 'accion' : 'ok'}
            detalle={d.deposito.pendiente > 0 ? 'Pendiente de registrar' : 'Sin pendientes'} accion="Ver depósitos" onClick={() => setShowDepositos(true)} />
          <Kpi titulo="Proveedores pendientes de pago" valor={toMoney(d.proveedores.totalPendiente)}
            detalle={`${plural(d.proveedores.conSaldo, 'proveedor', 'proveedores')} con saldo · ${d.proveedores.proximos} próximos · ${d.proveedores.vencidos} vencidos`}
            accion="Ver proveedores" onClick={() => navigate('/Finanzas/Proveedores')} />
          <Kpi titulo="Pagos vencidos" valor={toMoney(d.vencidos.monto)} tono={d.vencidos.monto > 0 ? 'alerta' : 'ok'}
            detalle={plural(d.vencidos.proveedores, 'proveedor', 'proveedores')} />
          <Kpi titulo={`Próximos pagos · ${d.proximos.dias} días`} valor={toMoney(d.proximos.monto)} tono={d.proximos.pagos > 0 ? 'aviso' : 'ok'}
            detalle={plural(d.proximos.pagos, 'pago pendiente', 'pagos pendientes')} accion="Ver en agenda" onClick={() => navigate('/Finanzas/Agenda')} />
          </div>
        </section>

        <div className="dash-operations-grid">
        <section className="dash-operation-panel" aria-labelledby="dash-inventario-titulo">
          <div className="dash-section-heading"><div><h2 id="dash-inventario-titulo">Inventario y ventas</h2><p>Disponibilidad de productos y excepciones</p></div><span className="dash-section-icon"><DashIcon tipo="stock" /></span></div>
          <div className="dash-kpis dash-kpis--rows">
          <Kpi titulo="Stock bajo" valor={plural(d.inventario.stockBajo, 'producto', 'productos')} tono={d.inventario.stockBajo > 0 ? 'aviso' : 'ok'}
            detalle="Necesita reabastecimiento" accion="Ver inventario" onClick={() => navigate('/Finanzas/Inventario')} />
          <Kpi titulo="Stock agotado" valor={plural(d.inventario.stockAgotado, 'producto', 'productos')} tono={d.inventario.stockAgotado > 0 ? 'alerta' : 'ok'}
            detalle="Existencia en cero" accion="Ver inventario" onClick={() => navigate('/Finanzas/Inventario')} />
          <Kpi titulo={`Ventas con faltantes · ${d.inventario.periodoDias} días`}
            valor={plural(d.inventario.ventasConFaltantes, 'venta con incidencia', 'ventas con incidencias')}
            tono={d.inventario.ventasConFaltantes > 0 ? 'aviso' : 'ok'}
            detalle={`${toMoney(d.inventario.montoVentasConFaltantes)} en ventas excepcionales`} />
          </div>
        </section>

        <section className="dash-operation-panel" aria-labelledby="dash-caja-titulo">
          <div className="dash-section-heading"><div><h2 id="dash-caja-titulo">Control de efectivo</h2><p>Liquidación de los cierres de caja</p></div><span className="dash-section-icon"><DashIcon /></span></div>
          <div className="dash-kpis dash-kpis--rows">
          <Kpi titulo="Efectivo pendiente de liquidar" valor={toMoney(d.liquidacion.pendiente)} tono={d.liquidacion.pendiente > 0 ? 'aviso' : 'ok'}
            detalle="Efectivo de cierres sin destino registrado" accion="Ver cierres" onClick={() => navigate('/Finanzas/Cierres')} />
          <Kpi titulo="Cierres pendientes" valor={plural(d.liquidacion.cierresPendientes, 'cierre', 'cierres')} tono={d.liquidacion.cierresPendientes > 0 ? 'aviso' : 'ok'}
            detalle="Sin ningún movimiento de liquidación" />
          <Kpi titulo="Cierres parcialmente liquidados" valor={String(d.liquidacion.cierresParciales)} tono={d.liquidacion.cierresParciales > 0 ? 'aviso' : 'ok'}
            detalle="Con saldo por aplicar" />
          </div>
        </section>
        </div>

        {d.liquidacion.lista.length > 0 && (
          <section className="fx-card">
            <div className="dash-seg-head"><h2>Pendientes de liquidación</h2></div>
            <table className="fx-table fx-table--stack">
              <thead><tr><th>Fecha cierre</th><th>Sucursal</th><th>Turno</th><th>Cajero</th><th className="num">Efectivo</th><th className="num">Aplicado</th><th className="num">Pendiente</th><th>Estado</th><th /></tr></thead>
              <tbody>{d.liquidacion.lista.map((x) => (
                <tr key={x.cierreId}>
                  <td data-label="Fecha cierre">{fechaCorta(x.fecha)}</td><td data-label="Sucursal">{x.sucursal}</td>
                  <td data-label="Turno">{nombreTurno(x.turnoId)}</td><td data-label="Cajero">{x.cajero}</td>
                  <td data-label="Efectivo" className="num">{toMoney(x.efectivo)}</td><td data-label="Aplicado" className="num">{toMoney(x.aplicado)}</td>
                  <td data-label="Pendiente" className="num"><b>{toMoney(x.pendiente)}</b></td>
                  <td data-label="Estado"><span className={`fx-badge fx-badge--${claseLiquidacion[x.estado]}`}>{x.estado}</span></td>
                  <td><button className="fx-btn" onClick={() => setCierreId(x.cierreId)}>Liquidar</button></td>
                </tr>))}</tbody>
            </table>
          </section>
        )}

        <section className="fx-card dash-followups">
          <div className="dash-seg-head">
            <div><h2>Seguimientos pendientes <span className="dash-count">{(d.seguimientos || []).filter(s => s.estado !== 'Completado').length}</span></h2><p>Compromisos y tareas que necesitan atención</p></div>
            {completados > 0 && <label><input type="checkbox" checked={verCompletados} onChange={(e) => setVerCompletados(e.target.checked)} /> Mostrar completados ({completados})</label>}
          </div>
          {seguimientos.length ? (
            <table className="fx-table fx-table--stack">
              <thead><tr><th>Tipo</th><th>Descripción</th><th className="num">Monto</th><th>Vencimiento</th><th>Estado</th><th>Acción</th></tr></thead>
              <tbody>{seguimientos.map((s) => (
                <tr key={s.id} className={`dash-seg dash-seg--${s.estado === 'Próximo' ? 'proximo' : s.estado.toLowerCase()}`}>
                  <td data-label="Tipo">{s.tipo}</td>
                  <td data-label="Descripción">{s.descripcion}</td>
                  <td data-label="Monto" className="num">{s.monto != null ? toMoney(s.monto) : '—'}</td>
                  <td data-label="Vencimiento">{s.estado === 'Completado' ? fechaCorta(s.vencimiento) : relativo(s.diasParaVencer) || fechaCorta(s.vencimiento)}
                    {s.estado !== 'Completado' && s.diasParaVencer != null && Math.abs(s.diasParaVencer) > 1 && <small className="dash-fecha">{fechaCorta(s.vencimiento)}</small>}</td>
                  <td data-label="Estado"><EstadoBadge estado={s.estado} /></td>
                  <td><button className="fx-btn" onClick={() => accion(s)}>{s.accion === 'registrar' ? 'Registrar' : s.accion === 'revisar' ? 'Revisar' : s.accion === 'liquidar' ? 'Liquidar' : 'Ver'}</button></td>
                </tr>))}
              </tbody>
            </table>
          ) : <div className="dash-empty-state"><span className="dash-empty-icon"><DashIcon tipo="check" /></span><div><strong>{verCompletados ? 'Sin seguimientos para mostrar' : 'No tienes seguimientos pendientes'}</strong><p>No hay tareas ni compromisos por atender en los próximos {d.proximos.dias} días.</p></div><button className="fx-btn" onClick={() => navigate('/Finanzas/Agenda')}>Consultar agenda</button></div>}
        </section>
      </>}

      {showDepositos && <DepositosModal sucursalId={sucursalId} isAdmin onClose={() => { setShowDepositos(false); cargar(); }} onSaved={cargar} />}
      {cierreId && <CierreDetalleModal cierreId={cierreId} onClose={() => { setCierreId(null); cargar(); }} onChanged={cargar} />}
      {proveedorId && <ProveedorDetalleModal proveedorId={proveedorId} sucursalId={sucursalId} onClose={() => { setProveedorId(null); cargar(); }} onChanged={cargar} />}
    </div>
  );
}

