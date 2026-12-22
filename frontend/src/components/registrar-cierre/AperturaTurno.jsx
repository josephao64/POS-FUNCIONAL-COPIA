import React, { useEffect, useMemo, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import Swal from 'sweetalert2';
import { useSucursalActiva } from '../../context/SucursalActivaContext';
import { listTurnos, listAperturasActivas, listCierres, abrirTurno } from '../../services/data';
import { toMoney } from '../../utils/numbers';
import './styles/apertura.css';

export default function AperturaTurno({ onAbierto }) {
  const { me, sucursales, sucursalId } = useSucursalActiva();
  const navigate = useNavigate();
  const [turnos, setTurnos] = useState([]);
  const [activas, setActivas] = useState([]);
  const [cierresHoy, setCierresHoy] = useState([]);
  const [turnoId, setTurnoId] = useState('');
  const [efectivo, setEfectivo] = useState('0.00');
  // Por defecto hoy; puede elegirse una fecha anterior si ese turno quedó sin cuadre.
  const hoy = new Date().toLocaleDateString('en-CA', { timeZone: 'America/Guatemala' });
  const [fecha, setFecha] = useState(hoy);
  const [busy, setBusy] = useState(false);
  const [loaded, setLoaded] = useState(false);
  const visibles = useMemo(() => ['admin', 'superadmin'].includes(me.role) ? sucursales : sucursales.filter(s => s.id === me.sucursalId), [sucursales, me.role, me.sucursalId]);

  useEffect(() => {
    let active = true;
    Promise.all([listTurnos(), listAperturasActivas(), listCierres().catch(() => [])]).then(([t, a, c]) => {
      if (!active) return;
      setTurnos(t);
      setActivas(a);
      const cerrados = new Set((c || []).filter(item => item.fecha === hoy && (!sucursalId || item.sucursalId === sucursalId)).map(item => item.turnoId));
      setCierresHoy([...cerrados]);
      const libre = t.find(tr => !cerrados.has(tr.id));
      if (libre) setTurnoId(libre.id);
      else if (t.length) setTurnoId(t[0].id);
    }).catch(e => Swal.fire('Error', e.message, 'error')).finally(() => { if (active) setLoaded(true); });
    return () => { active = false; };
  }, [hoy, sucursalId]);

  // Solo hay una caja abierta por sucursal: si existe, primero se cierra su cuadre.
  const existente = activas.find(a => a.sucursalId === sucursalId);
  // Jornada única: una apertura por día, siempre "Día completo" (no se pide turno).
  const jornadaUnica = sucursales.find(s => s.id === sucursalId)?.modalidadCaja === 'jornada_unica';
  const turnoElegido = jornadaUnica ? 'dia_completo' : turnoId;
  const nombreTurno = id => turnos.find(t => t.id === id)?.nombre || id;
  const abrir = async () => {
    if (!sucursalId || !turnoElegido) return Swal.fire('Apertura', 'Selecciona sucursal y turno.', 'warning');
    if (!/^\d+(?:\.\d{1,2})?$/.test(efectivo)) return Swal.fire('Efectivo inicial', 'Ingresa un monto válido.', 'warning');
    if (!fecha || fecha > hoy) return Swal.fire('Fecha', 'La fecha no puede ser futura.', 'warning');
    setBusy(true);
    try {
      const a = await abrirTurno({ sucursalId, turnoId: turnoElegido, efectivoInicial: efectivo, fecha });
      setActivas(v => [a, ...v]);
      if (onAbierto) onAbierto();
      navigate('/Finanzas/POS');
    } catch (e) {
      if (e?.status === 409) { setActivas(await listAperturasActivas()); Swal.fire('No se puede abrir', e.message || 'Ese turno ya tiene cuadre.', 'info'); }
      else Swal.fire('Error', e.message || 'No se pudo abrir el turno.', 'error');
    } finally { setBusy(false); }
  };

  if (!me.loaded || !loaded) return <div className="apertura-page">Cargando apertura…</div>;
  return <main className="apertura-page"><section className="apertura-card">
    <div className="apertura-heading"><span>OPERACIÓN DE CAJA</span><h1>Iniciar turno</h1>
      <p>Registra el fondo inicial para habilitar ventas, compras y gastos del turno.</p></div>
    {sucursalId && <div className="apertura-sucursal"><small>Sucursal actual</small><strong>{sucursales.find((s) => s.id === sucursalId)?.nombre || 'Sucursal asignada'}</strong></div>}
    {!sucursalId && <p role="alert">Sin sucursal asignada.</p>}
    {!existente && <label>Fecha<input type="date" value={fecha} max={hoy} onChange={e => setFecha(e.target.value)} />
      {fecha < hoy && <small className="apertura-nota">Registrarás el cuadre de un día anterior. Solo es posible si ese turno aún no tiene cuadre.</small>}</label>}
    {!existente && (jornadaUnica
      ? <p className="apertura-nota">Jornada única: una sola apertura y cierre durante todo el día.</p>
      : <label>Turno<select value={turnoId} onChange={e => setTurnoId(e.target.value)}>{turnos.map(t => {
          const yaCerrado = fecha === hoy && cierresHoy.includes(t.id);
          return <option key={t.id} value={t.id} disabled={yaCerrado}>{t.nombre}{yaCerrado ? ' (Cerrado hoy)' : ''}</option>;
        })}</select></label>)}
    {existente ? <div className="apertura-existente">
      <strong>Turno abierto</strong>
      <span>Fecha: {String(existente.fecha).split('-').reverse().join('/')}</span>
      <span>Turno: {nombreTurno(existente.turnoId)}</span>
      <span>Cajero: {existente.username}</span>
      <span>Apertura: {toMoney(existente.efectivoInicial)}</span>
      <span>Hora: {new Date(existente.inicioAt).toLocaleString('es-GT')}</span>
      <button type="button" onClick={() => navigate('/Finanzas/POS')}>Continuar al punto de venta</button>
    </div> : <>
      <label>Efectivo inicial <span className="apertura-money"><span>Q</span><input inputMode="decimal" type="text" value={efectivo} onChange={e => { const v = e.target.value.replace(',', '.'); if (/^\d*(?:\.\d{0,2})?$/.test(v)) setEfectivo(v); }} /></span></label>
      <button type="button" onClick={abrir} disabled={busy || !visibles.length || !turnos.length}>{busy ? 'Abriendo…' : 'Abrir caja'}</button>
    </>}
  </section></main>;
}
