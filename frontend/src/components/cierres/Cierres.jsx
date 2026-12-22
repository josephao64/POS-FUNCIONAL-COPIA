import React, { useCallback, useEffect, useMemo, useState } from 'react';
import Swal from 'sweetalert2';
import { listCierres, listAperturasAbiertas, anularApertura, getEstadosLiquidacion, listSolicitudesCorreccion } from '../../services/data';
import { useSearchParams } from 'react-router-dom';
import LiquidacionSeccion, { claseLiquidacion } from './LiquidacionSeccion';
import { useSucursalActiva } from '../../context/SucursalActivaContext';
import { toMoney } from '../../utils/numbers';
import { nombreTurno } from '../../utils/turnos';
import { fechaCorta } from '../finanzas/estados';
import { estadoCierre, claseEstado } from './estadoCierre';
import CierreDetalleModal from './CierreDetalleModal';
import PeriodoFiltro, { usePeriodo } from './PeriodoFiltro';
import '../finanzas/ui.css';
import '../proveedores/Proveedores.css';

const FILTROS = [['todos', 'Todos'], ['revisar', 'Por revisar'], ['diferencia', 'Con diferencia'], ['correccion', 'En corrección']];

// Supervisión de cierres de caja (administrador): revisar, comparar con el sistema y ver diferencias.
export default function Cierres() {
  const { sucursalId, sucursales } = useSucursalActiva();
  const per = usePeriodo('semana');
  const { desde, hasta } = per;
  const [filtro, setFiltro] = useState('todos');
  const [cajero, setCajero] = useState('');
  const [turno, setTurno] = useState('');
  const [estLiq, setEstLiq] = useState('');
  const [lista, setLista] = useState([]);
  const [abiertas, setAbiertas] = useState([]);
  const [liq, setLiq] = useState({});
  const [cargando, setCargando] = useState(true);
  const [detalle, setDetalle] = useState(null);
  const [solicitudes, setSolicitudes] = useState({}); // cierreId → solicitud de corrección pendiente
  // ?ver=<cierreId>: abre el detalle (p. ej. desde el aviso del Dashboard).
  const [sp, setSp] = useSearchParams();
  useEffect(() => { const id = sp.get('ver'); if (id) { setDetalle(id); setSp({}, { replace: true }); } }, [sp, setSp]);
  const [liquidar, setLiquidar] = useState(null); // cierre a liquidar

  const cargar = useCallback(async () => {
    if (!sucursalId) return;
    setCargando(true);
    try {
      const [cs, ab, est, sol] = await Promise.all([
        listCierres({ sucursalId, desde, hasta }),
        listAperturasAbiertas(sucursalId),
        getEstadosLiquidacion(sucursalId, desde, hasta),
        listSolicitudesCorreccion(sucursalId, 'Pendiente').catch(() => []),
      ]);
      setLista(cs); setAbiertas(ab); setLiq(Object.fromEntries(est.map((e) => [e.cierreId, e])));
      setSolicitudes(Object.fromEntries(sol.map((s) => [s.cierreId, s])));
    } catch (e) { Swal.fire('Error', e.message || 'No se pudieron cargar los cierres.', 'error'); }
    finally { setCargando(false); }
  }, [sucursalId, desde, hasta]);
  useEffect(() => { cargar(); }, [cargar]);

  const nombreSuc = useMemo(() => Object.fromEntries(sucursales.map((s) => [s.id, s.nombre])), [sucursales]);
  const cajeros = useMemo(() => [...new Set(lista.map((c) => c.username).filter(Boolean))].sort(), [lista]);
  const filas = useMemo(() => lista.map((c) => ({ ...c, est: estadoCierre(c) })).filter((c) =>
    (filtro === 'todos' || (filtro === 'revisar' && c.est === 'Por revisar') || (filtro === 'correccion' && c.est === 'En corrección')
    || (filtro === 'diferencia' && (c.est === 'Faltante' || c.est === 'Sobrante')))
    && (!cajero || c.username === cajero) && (!turno || c.turnoId === turno) && (!estLiq || liq[c.id]?.estado === estLiq)), [lista, filtro, cajero, turno, estLiq, liq]);
  const conteo = (est) => lista.filter((c) => estadoCierre(c) === est).length;

  const anular = async (a) => {
    const { value: motivo } = await Swal.fire({ title: 'Anular turno abierto', input: 'text', inputLabel: 'Motivo',
      text: `Turno ${nombreTurno(a.turnoId)} de ${a.username}, abierto el ${fechaCorta(a.fecha)}. Quedará registrado como anulado.`,
      showCancelButton: true, confirmButtonText: 'Anular', inputValidator: (v) => (!v?.trim() ? 'Indica el motivo' : undefined) });
    if (!motivo) return;
    try { await anularApertura(a.id, motivo.trim()); await cargar(); }
    catch (e) { Swal.fire('No se pudo anular', e.message || '', 'error'); }
  };

  return (
    <div className="prov-shell">
      <header className="prov-header"><div><h1>Cierres de caja</h1><p style={{ margin: 0, color: 'var(--ink-muted)' }}>Revisa los cuadres de los cajeros, registra los datos del sistema y consulta diferencias.</p></div></header>

      {abiertas.length > 0 && (
        <section className="fx-card">
          <h2 style={{ margin: '0 0 8px', fontSize: 17 }}>Turnos abiertos</h2>
          <table className="fx-table fx-table--stack"><tbody>{abiertas.map((a) => (
            <tr key={a.id}><td data-label="Fecha">{fechaCorta(a.fecha)}</td><td data-label="Turno">{nombreTurno(a.turnoId)}</td>
              <td data-label="Cajero">{a.username}</td><td data-label="Desde">{new Date(a.inicioAt).toLocaleString('es-GT', { dateStyle: 'short', timeStyle: 'short' })}</td>
              <td data-label="Inicial" className="num">{toMoney(a.efectivoInicial)}</td>
              <td>{a.movimientos === 0 ? <button className="fx-link" onClick={() => anular(a)}>Anular (abierto por error)</button> : <small className="fx-empty">{a.movimientos} movimiento(s)</small>}</td></tr>))}
          </tbody></table>
        </section>
      )}

      <PeriodoFiltro p={per}>
        {cajeros.length > 1 && <label>Cajero<select value={cajero} onChange={(e) => setCajero(e.target.value)}><option value="">Todos</option>{cajeros.map((x) => <option key={x}>{x}</option>)}</select></label>}
        <label>Turno<select value={turno} onChange={(e) => setTurno(e.target.value)}><option value="">Todos</option><option value="dia">Día</option><option value="noche">Noche</option><option value="dia_completo">Día completo</option></select></label>
        <label>Liquidación<select value={estLiq} onChange={(e) => setEstLiq(e.target.value)}><option value="">Todas</option><option value="Pendiente">Pendiente</option><option value="Parcial">Parcial</option><option value="Liquidado">Liquidado</option></select></label>
      </PeriodoFiltro>
      <div className="prov-filtros" role="group" aria-label="Filtrar por estado">
        <span className="filtro-titulo">Cuadre</span>
        {FILTROS.map(([id, label]) => (
          <button key={id} className={`fx-btn ${filtro === id ? 'fx-btn--primary' : ''}`} onClick={() => setFiltro(id)}>
            {label}{id === 'revisar' ? ` (${conteo('Por revisar')})` : id === 'correccion' ? ` (${conteo('En corrección')})` : id === 'diferencia' ? ` (${conteo('Faltante') + conteo('Sobrante')})` : ''}
          </button>))}
      </div>

      <div className="fx-card">
        {cargando ? <p className="fx-empty">Cargando…</p> : filas.length ? (
          <table className="fx-table fx-table--stack">
            <thead><tr><th>Fecha</th><th>Sucursal</th><th>Turno</th><th>Cajero</th><th className="num">Ventas</th><th className="num">Efectivo a liquidar</th><th className="num">Diferencia</th><th>Cuadre</th><th>Liquidación</th><th>Acción</th></tr></thead>
            <tbody>{filas.map((c) => {
              const t = c.totales || {};
              const ventas = t.ventasTotales ?? t.ventasReportadas;
              return (
                <tr key={c.id}>
                  <td data-label="Fecha">{fechaCorta(c.fecha)}</td>
                  <td data-label="Sucursal">{nombreSuc[c.sucursalId] || c.sucursalId}</td>
                  <td data-label="Turno">{nombreTurno(c.turnoId)}</td>
                  <td data-label="Cajero">{c.username}</td>
                  <td data-label="Ventas" className="num" title={t.ventasTotales != null ? 'Según sistema' : 'Reportado por el cajero'}>{ventas == null ? '—' : toMoney(ventas)}</td>
                  <td data-label="Efectivo a liquidar" className="num">{t.modoFondo && t.efectivoLiquidar == null ? '—' : toMoney(t.efectivoContado ?? t.efectivoLiquidar ?? c.arqueo?.[0]?.efectivoManual)}</td>
                  <td data-label="Diferencia" className="num" style={{ color: t.diferenciaCaja < 0 ? 'var(--danger)' : undefined, fontWeight: 700 }}>{t.diferenciaCaja == null ? '—' : toMoney(t.diferenciaCaja)}</td>
                  <td data-label="Cuadre"><span className={`fx-badge fx-badge--${claseEstado[c.est]}`}>{c.est}</span>
                    {solicitudes[c.id] && <span className="fx-badge fx-badge--hoy" style={{ marginLeft: 4 }} title={`Motivo: ${solicitudes[c.id].motivo}`}>Solicitud de corrección</span>}</td>
                  <td data-label="Liquidación">{liq[c.id] ? <span className={`fx-badge fx-badge--${claseLiquidacion[liq[c.id].estado]}`} title={`Pendiente ${toMoney(liq[c.id].pendiente)}`}>{liq[c.id].estado}</span> : '—'}</td>
                  <td><div style={{ display: 'flex', gap: 6, flexWrap: 'wrap' }}>
                    <button className="fx-btn" onClick={() => setDetalle(c.id)}>Ver detalle</button>
                    {liq[c.id]?.estado && liq[c.id].estado !== 'Liquidado' && <button className="fx-btn fx-btn--primary" onClick={() => setLiquidar(c)}>Liquidar</button>}
                  </div></td>
                </tr>);
            })}</tbody>
          </table>
        ) : <p className="fx-empty">No hay cierres con estos filtros.</p>}
      </div>
      {detalle && <CierreDetalleModal cierreId={detalle} onClose={() => setDetalle(null)} onChanged={cargar} />}
      {/* Liquidar: instrucciones generadas y registro de lo que pasó realmente con el efectivo. */}
      {liquidar && <div className="fx-backdrop" role="presentation" onMouseDown={() => setLiquidar(null)}>
        <section className="fx-modal" role="dialog" aria-modal="true" aria-label="Liquidar cierre" onMouseDown={(e) => e.stopPropagation()}>
          <header><div><h2>Liquidar cierre {fechaCorta(liquidar.fecha)} · {nombreTurno(liquidar.turnoId)}</h2><p>{nombreSuc[liquidar.sucursalId] || ''} · Cajero: {liquidar.username}</p></div>
            <button type="button" aria-label="Cerrar" onClick={() => setLiquidar(null)}>×</button></header>
          <LiquidacionSeccion cierre={liquidar} sucursal={nombreSuc[liquidar.sucursalId]} onChanged={cargar} />
        </section>
      </div>}
    </div>
  );
}
