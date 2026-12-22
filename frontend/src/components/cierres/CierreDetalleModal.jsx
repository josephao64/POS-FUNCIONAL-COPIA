import React, { useCallback, useEffect, useRef, useState } from 'react';
import Swal from 'sweetalert2';
import { getCierreDetalle, registrarDatosSistema, habilitarCorreccion, responderSolicitudCorreccion, buscarProductos, crearProducto, vincularProducto, buscarTiposGasto, resolverTipoGasto, buscarBeneficiariosGasto, resolverBeneficiarioGasto, buscarProveedores, resolverProveedor } from '../../services/data';
import { toMoney } from '../../utils/numbers';
import { nombreTurno } from '../../utils/turnos';
import { exportSingleCuadrePdf } from '../../pdf/exportadores';
import { formatDate } from '../../utils/dates';
import { fechaCorta } from '../finanzas/estados';
import { estadoCierre, claseEstado } from './estadoCierre';
import '../finanzas/ui.css';
import LiquidacionSeccion from './LiquidacionSeccion';
import { ComprobanteLink } from '../finanzas/Comprobante';
import { useSucursalActiva } from '../../context/SucursalActivaContext';
import { serviciosDe } from '../../utils/servicios';

const n = (v) => Number(v) || 0;
const moneyOk = (v) => /^\d*(?:\.\d{0,2})?$/.test(v);
const hora = (iso) => (iso ? new Date(iso).toLocaleString('es-GT', { dateStyle: 'short', timeStyle: 'short' }) : '—');
const Dif = ({ v }) => (v == null ? <span className="fx-empty">Pendiente</span>
  : <b style={{ color: Math.abs(v) < 0.005 ? 'var(--ok)' : v < 0 ? 'var(--danger)' : 'var(--info)' }}>{v > 0 ? '+' : ''}{toMoney(v)}</b>);

// Revisión administrativa de un cuadre: lo reportado por el cajero, los datos del sistema,
// el cálculo interno de caja, compras, gastos/pagos, depósitos y trazabilidad.
export default function CierreDetalleModal({ cierreId, onClose, onChanged }) {
  const [d, setD] = useState(null);
  const [error, setError] = useState('');
  const [sistema, setSistema] = useState({ efectivo: '', tarjeta: '', pedidosYa: '' });
  const [comentario, setComentario] = useState('');
  const [busy, setBusy] = useState(false);
  const [guardado, setGuardado] = useState(''); // '', 'guardando', 'ok', 'error'
  const ultimo = useRef('');   // lo último guardado (para no repetir guardados sin cambios)
  const timer = useRef(null);

  const cargar = useCallback(async ({ soloResultados = false } = {}) => {
    try {
      const r = await getCierreDetalle(cierreId);
      setD(r);
      if (!soloResultados) { // tras un guardado automático no se pisa lo que el administrador sigue escribiendo
        const s = r.cierre.cierre?.[0] || {};
        const sis = { efectivo: s.efectivo ?? '', tarjeta: s.tarjeta ?? '', pedidosYa: s.pedidosYa ?? '' };
        setSistema(sis);
        setComentario(r.cierre.comentario || '');
        ultimo.current = JSON.stringify({ ...sis, comentario: r.cierre.comentario || '' });
      }
      setError('');
    } catch (e) { setError(e.message || 'No se pudo cargar el cuadre'); }
  }, [cierreId]);
  useEffect(() => { cargar(); }, [cargar]);
  useEffect(() => {
    const onKey = (e) => { if (e.key === 'Escape') onClose(); };
    document.addEventListener('keydown', onKey);
    return () => document.removeEventListener('keydown', onKey);
  }, [onClose]);

  // Guardado automático de los datos del sistema: al dejar de escribir y al salir del campo.
  // El servidor recalcula diferencias, comisiones, neto y estado; aquí solo se refrescan los resultados.
  const guardarSistema = useCallback(async (datos) => {
    clearTimeout(timer.current);
    const clave = JSON.stringify(datos);
    if (clave === ultimo.current || datos.efectivo === '' || /\.$/.test(datos.efectivo + datos.tarjeta + datos.pedidosYa)) return;
    ultimo.current = clave;
    setGuardado('guardando');
    try {
      await registrarDatosSistema(cierreId, datos);
      await cargar({ soloResultados: true });
      setGuardado('ok');
      onChanged?.();
    } catch (err) {
      ultimo.current = '';
      setGuardado('error');
      Swal.fire('Error', err.message || 'No se pudo guardar.', 'error');
    }
  }, [cierreId, cargar, onChanged]);
  const pendiente = useRef(null); // cambio aún no enviado (se envía igual si se cierra el detalle)
  const programar = (datos) => {
    clearTimeout(timer.current); pendiente.current = datos;
    timer.current = setTimeout(() => { pendiente.current = null; guardarSistema(datos); }, 700);
  };
  const guardarRef = useRef(guardarSistema);
  guardarRef.current = guardarSistema;
  useEffect(() => () => { clearTimeout(timer.current); if (pendiente.current) guardarRef.current(pendiente.current); }, []);
  const cambiarSistema = (k, v) => { const sis = { ...sistema, [k]: v }; setSistema(sis); programar({ ...sis, comentario }); };
  const cambiarComentario = (v) => { setComentario(v); programar({ ...sistema, comentario: v }); };
  const alSalir = () => { pendiente.current = null; guardarSistema({ ...sistema, comentario }); };

  // Responder la solicitud de corrección del cajero: aprobar (habilita el cierre) o rechazar (comentario obligatorio).
  const responder = async (s, aprobar) => {
    const { value, isConfirmed } = await Swal.fire({ title: aprobar ? 'Aprobar corrección' : 'Rechazar solicitud', input: 'textarea',
      inputLabel: aprobar ? 'Comentario (opcional)' : 'Motivo del rechazo', text: `Motivo del cajero: ${s.motivo}`, showCancelButton: true,
      confirmButtonText: aprobar ? 'Aprobar y habilitar' : 'Rechazar', inputValidator: (v) => (!aprobar && !v?.trim() ? 'Indica el motivo del rechazo' : undefined) });
    if (!isConfirmed) return;
    setBusy(true);
    try { await responderSolicitudCorreccion(s.id, aprobar ? 'aprobar' : 'rechazar', (value || '').trim()); await cargar(); onChanged?.(); }
    catch (err) { Swal.fire('Error', err.message || 'No se pudo responder.', 'error'); }
    finally { setBusy(false); }
  };

  const habilitar = async () => {
    const { value: motivo } = await Swal.fire({ title: 'Habilitar corrección', input: 'text', inputLabel: 'Motivo (queda en la trazabilidad)',
      text: 'El cajero podrá corregir y volver a cerrar este cuadre.', showCancelButton: true, confirmButtonText: 'Habilitar',
      inputValidator: (v) => (!v?.trim() ? 'Indica el motivo' : undefined) });
    if (!motivo) return;
    setBusy(true);
    try { await habilitarCorreccion(cierreId, motivo.trim()); await cargar(); onChanged?.(); }
    catch (err) { Swal.fire('Error', err.message || 'No se pudo habilitar.', 'error'); }
    finally { setBusy(false); }
  };

  const revisarProveedor = async (compra) => {
    try {
      const escapar = (v) => String(v || '').replaceAll('&','&amp;').replaceAll('<','&lt;').replaceAll('>','&gt;').replaceAll('"','&quot;');
      const candidatos = await buscarProveedores(compra.proveedorNombre || '');
      const opciones = candidatos.map((p) => `<option value="${escapar(p.id)}">${escapar(p.nombre)}</option>`).join('');
      const { value } = await Swal.fire({ title: 'Revisar proveedor',
        html: `<p>Nombre reportado: <b>${escapar(compra.proveedorNombre)}</b></p>
          <label>Buscar existente<input id="prov-buscar" class="swal2-input" placeholder="Buscar proveedor"></label>
          <label>Proveedor existente<select id="prov-existente" class="swal2-input"><option value="">Crear proveedor nuevo</option>${opciones}</select></label>
          <label>Nombre nuevo<input id="prov-nombre" class="swal2-input" value="${escapar(compra.proveedorNombre)}"></label>
          <label>Días de crédito<input id="prov-dias" class="swal2-input" type="number" min="0" max="365" value="0"></label>
          <p>También puedes dejar el nombre únicamente como texto reportado.</p>`,
        showCancelButton: true, confirmButtonText: 'Guardar', cancelButtonText: 'Dejar como texto',
        didOpen: () => {
          let secuencia = 0;
          document.getElementById('prov-buscar').addEventListener('input', async (e) => {
            const actual = ++secuencia;
            try {
              const encontrados = await buscarProveedores(e.target.value);
              const select = document.getElementById('prov-existente');
              if (actual !== secuencia || !select) return;
              select.replaceChildren(new Option('Crear proveedor nuevo', ''));
              encontrados.forEach((p) => select.add(new Option(p.nombre, p.id)));
            } catch { /* Se conserva el texto escrito. */ }
          });
        },
        preConfirm: () => {
          const proveedorId = document.getElementById('prov-existente').value;
          const nuevoNombre = document.getElementById('prov-nombre').value.trim();
          const diasCredito = document.getElementById('prov-dias').value;
          if (!proveedorId && !nuevoNombre) { Swal.showValidationMessage('Indica un proveedor'); return false; }
          if (!proveedorId && (!/^\d+$/.test(diasCredito) || Number(diasCredito) > 365)) {
            Swal.showValidationMessage('Indica días de crédito entre 0 y 365'); return false;
          }
          return { proveedorId, nuevoNombre, diasCredito };
        } });
      if (!value) return;
      setBusy(true);
      await resolverProveedor({ compraId: compra.id, ...value });
      await cargar({ soloResultados: true });
      onChanged?.();
    } catch (err) { Swal.fire('Error', err.message || 'No se pudo catalogar el proveedor.', 'error'); }
    finally { setBusy(false); }
  };

  const revisarProducto = async (item) => {
    try {
      const coincidencias = await buscarProductos(item.producto);
      const opciones = coincidencias.map((p) => `<option value="${p.id}">${p.nombre.replaceAll('&', '&amp;').replaceAll('<', '&lt;')}</option>`).join('');
      const { value } = await Swal.fire({ title: 'Agregar al inventario',
        html: `<p>Producto reportado: <b>${item.producto.replaceAll('&', '&amp;').replaceAll('<', '&lt;')}</b></p><label>Buscar existente<input id="producto-buscar" class="swal2-input" placeholder="Buscar producto"></label><label>Vincular producto existente<select id="producto-existente" class="swal2-input"><option value="">Crear producto nuevo</option>${opciones}</select></label><label>Nombre<input id="producto-nombre" class="swal2-input" value="${item.producto.replaceAll('&', '&amp;').replaceAll('"', '&quot;').replaceAll('<', '&lt;')}"></label><label>Unidad<select id="producto-unidad" class="swal2-input"><option>Unidad</option><option>Libra</option><option>Kilogramo</option><option>Litro</option><option>Galón</option><option>Caja</option><option>Paquete</option><option>Docena</option><option>Otro</option></select></label><label>Categoría<input id="producto-categoria" class="swal2-input"></label>`,
        showCancelButton: true, confirmButtonText: 'Guardar', cancelButtonText: 'Dejar como texto',
        didOpen: () => {
          let secuencia = 0;
          document.getElementById('producto-buscar').addEventListener('input', async (e) => {
            const actual = ++secuencia;
            try {
              const encontrados = await buscarProductos(e.target.value);
              const select = document.getElementById('producto-existente');
              if (actual !== secuencia || !select) return;
              select.replaceChildren(new Option('Crear producto nuevo', ''));
              encontrados.forEach((p) => select.add(new Option(p.nombre, p.id)));
            } catch { /* El texto reportado se conserva. */ }
          });
        },
        preConfirm: () => { const existente = document.getElementById('producto-existente').value;
          const nombre = document.getElementById('producto-nombre').value.trim();
          if (!existente && !nombre) { Swal.showValidationMessage('Indica el nombre del producto'); return false; }
          return { existente, nombre, unidad: document.getElementById('producto-unidad').value, categoria: document.getElementById('producto-categoria').value.trim() }; } });
      if (!value) return;
      setBusy(true);
      if (value.existente) await vincularProducto(item.id, value.existente);
      else await crearProducto({ compraItemId: item.id, nombre: value.nombre, unidad: value.unidad, categoria: value.categoria });
      await cargar({ soloResultados: true });
      onChanged?.();
    } catch (err) { Swal.fire('Error', err.message || 'No se pudo vincular el producto.', 'error'); }
    finally { setBusy(false); }
  };

  const revisarTipo = async (g, indice) => {
    try {
      const tipos = await buscarTiposGasto(g.tipo || '');
      const escapar = (v) => String(v || '').replaceAll('&', '&amp;').replaceAll('<', '&lt;').replaceAll('>', '&gt;').replaceAll('"', '&quot;');
      const opciones = tipos.map((t) => `<option value="${escapar(t.id)}">${escapar(t.nombre)}</option>`).join('');
      const { value } = await Swal.fire({ title: 'Agregar al catálogo',
        html: `<p>Tipo reportado: <b>${escapar(g.tipo)}</b></p><label>Buscar existente<input id="tipo-buscar" class="swal2-input" placeholder="Buscar tipo"></label><label>Tipo existente<select id="tipo-existente" class="swal2-input"><option value="">Crear tipo nuevo</option>${opciones}</select></label><label>Nombre del tipo<input id="tipo-nombre" class="swal2-input" value="${escapar(g.tipo)}"></label><p>También puedes cerrar esta ventana y dejar el texto reportado sin catalogar.</p>`,
        showCancelButton: true, confirmButtonText: 'Guardar', cancelButtonText: 'Dejar como texto',
        didOpen: () => {
          let secuencia = 0;
          document.getElementById('tipo-buscar').addEventListener('input', async (e) => {
            const actual = ++secuencia;
            try {
              const encontrados = await buscarTiposGasto(e.target.value);
              const select = document.getElementById('tipo-existente');
              if (actual !== secuencia || !select) return;
              select.replaceChildren(new Option('Crear tipo nuevo', ''));
              encontrados.forEach((t) => select.add(new Option(t.nombre, t.id)));
            } catch { /* Se conserva lo escrito. */ }
          });
        },
        preConfirm: () => { const tipoId = document.getElementById('tipo-existente').value;
          const nuevoNombre = document.getElementById('tipo-nombre').value.trim();
          if (!tipoId && !nuevoNombre) { Swal.showValidationMessage('Indica el nombre del tipo'); return false; }
          return { tipoId, nuevoNombre }; } });
      if (!value) return;
      setBusy(true);
      await resolverTipoGasto({ cierreId, indice, ...value });
      await cargar({ soloResultados: true });
      onChanged?.();
    } catch (err) { Swal.fire('Error', err.message || 'No se pudo catalogar el tipo.', 'error'); }
    finally { setBusy(false); }
  };

  const revisarBeneficiario = async (g, indice) => {
    try {
      const candidatos = await buscarBeneficiariosGasto(g.beneficiario || '');
      const escapar = (v) => String(v || '').replaceAll('&', '&amp;').replaceAll('<', '&lt;').replaceAll('>', '&gt;').replaceAll('"', '&quot;');
      const opciones = candidatos.map((b) => `<option value="${escapar(b.id)}">${escapar(b.nombre)}</option>`).join('');
      const { value } = await Swal.fire({ title: 'Agregar al catálogo',
        html: `<p>Beneficiario reportado: <b>${escapar(g.beneficiario)}</b></p><label>Buscar en catálogo<input id="beneficiario-buscar" class="swal2-input" placeholder="Escribe otro nombre para buscar"></label><label>Beneficiario existente<select id="beneficiario-existente" class="swal2-input"><option value="">Crear beneficiario nuevo</option>${opciones}</select></label><label>Nombre<input id="beneficiario-nombre" class="swal2-input" value="${escapar(g.beneficiario)}"></label><p>Puedes dejarlo únicamente como texto reportado.</p>`,
        showCancelButton: true, confirmButtonText: 'Guardar', cancelButtonText: 'Dejar como texto',
        didOpen: () => {
          let secuencia = 0;
          document.getElementById('beneficiario-buscar').addEventListener('input', async (e) => {
            const actual = ++secuencia;
            try {
              const encontrados = await buscarBeneficiariosGasto(e.target.value);
              if (actual !== secuencia) return;
              const select = document.getElementById('beneficiario-existente');
              if (!select) return;
              select.replaceChildren(new Option('Crear beneficiario nuevo', ''));
              encontrados.forEach((b) => select.add(new Option(b.nombre, b.id)));
            } catch { /* La búsqueda se puede repetir sin perder lo escrito. */ }
          });
        },
        preConfirm: () => { const beneficiarioId = document.getElementById('beneficiario-existente').value;
          const nuevoNombre = document.getElementById('beneficiario-nombre').value.trim();
          if (!beneficiarioId && !nuevoNombre) { Swal.showValidationMessage('Indica el nombre del beneficiario'); return false; }
          return { beneficiarioId, nuevoNombre }; } });
      if (!value) return;
      setBusy(true);
      await resolverBeneficiarioGasto({ cierreId, indice, ...value });
      await cargar({ soloResultados: true });
      onChanged?.();
    } catch (err) { Swal.fire('Error', err.message || 'No se pudo catalogar el beneficiario.', 'error'); }
    finally { setBusy(false); }
  };

  const { sucursales } = useSucursalActiva();
  const c = d?.cierre, t = c?.totales || {}, rep = c?.arqueo?.[0] || {};
  const serv = serviciosDe(sucursales.find((x) => x.id === c?.sucursalId));
  const estado = c ? estadoCierre(c) : '';
  return (
    <div className="fx-backdrop" role="presentation" onMouseDown={onClose}>
      <section className="fx-modal" role="dialog" aria-modal="true" aria-label="Detalle del cierre" onMouseDown={(e) => e.stopPropagation()}>
        <header>
          <div>
            <h2>Cierre {c ? `${fechaCorta(c.fecha)} · ${nombreTurno(c.turnoId)}` : ''}</h2>
            {c && <p>{d.sucursal} · Cajero: {c.username} · <span className={`fx-badge fx-badge--${claseEstado[estado]}`}>{estado}</span></p>}
          </div>
          <button type="button" aria-label="Cerrar" onClick={onClose}>×</button>
        </header>
        {error && <p role="alert">{error}</p>}
        {!d && !error && <p className="fx-empty">Cargando…</p>}
        {d && <>
          {(d.solicitudes || []).filter((s) => s.estado === 'Pendiente').map((s) => (
            <div key={s.id} className="fx-card solcor-pendiente" role="alert">
              <div><b>Solicitud de corrección</b> de {s.solicitadoPor} · {hora(s.solicitadoAt)}<small>Motivo: {s.motivo}</small></div>
              <div className="fx-actions" style={{ marginTop: 0 }}>
                <button type="button" className="fx-btn" onClick={() => responder(s, false)} disabled={busy}>Rechazar</button>
                <button type="button" className="fx-btn fx-btn--primary" onClick={() => responder(s, true)} disabled={busy}>Aprobar</button>
              </div>
            </div>))}
          <div className="fx-grid">
            <div className="fx-card fx-stat"><span>Apertura</span><b>{hora(d.apertura?.inicioAt || c.inicioAt)}</b></div>
            <div className="fx-card fx-stat"><span>Cierre</span><b>{hora(c.cierreAt)}</b></div>
            <div className="fx-card fx-stat"><span>Efectivo inicial</span><b>{toMoney(d.apertura?.efectivoInicial ?? t.efectivoInicial)}</b></div>
            {t.modoFondo
              ? <div className="fx-card fx-stat"><span>Dinero dejado en caja</span><b>{toMoney(t.dejaEnCaja)}</b></div>
              : <div className="fx-card fx-stat"><span>Diferencia de caja</span><Dif v={t.diferenciaCaja} /></div>}
          </div>

          <div className="fx-card" style={{ marginBottom: 12 }}>
            <h3 style={{ margin: '0 0 8px', fontSize: 17 }}>Ventas: reportado por el cajero vs sistema</h3>
            <table className="fx-table">
              <thead><tr><th>Medio</th><th className="num">Cajero</th><th className="num">Sistema</th><th className="num">Diferencia</th><th className="num">Comisión</th><th className="num">Neto a recibir</th></tr></thead>
              <tbody>
                {[['Efectivo (ventas)', 'efectivo', n(rep.efectivoManual), t.modoFondo || (rep.efectivoContado != null && rep.efectivoContado !== '') ? t.diferenciaVentasEfectivo : t.diferenciaCaja,
                  t.modoFondo || (rep.efectivoContado != null && rep.efectivoContado !== '') ? 'Ventas en efectivo del cajero vs sistema' : 'Cierre anterior: el cajero reportó el conteo de caja'],
                  ['Tarjeta', 'tarjeta', n(rep.tarjeta), t.diferenciaTarjeta, '', t.comisionTarjetaPct, t.comisionTarjeta, t.netoTarjeta],
                  ['PedidosYa', 'pedidosYa', n(rep.pedidosYa), t.diferenciaPedidosYa, '', t.comisionPedidosYaPct, t.comisionPedidosYa, t.netoPedidosYa]]
                  // Solo los servicios activos de la sucursal (o si ya tienen montos registrados).
                  .filter(([, k, cajero]) => k === 'efectivo' || (k === 'tarjeta' ? serv.pos : serv.pedidosYa) || cajero > 0 || n(sistema[k]) > 0)
                  .map(([label, k, cajero, dif, title, pct, comision, neto]) => (
                    <tr key={k}><td>{label}</td><td className="num">{toMoney(cajero)}</td>
                      <td className="num"><input inputMode="decimal" style={{ width: 120, textAlign: 'right', border: '1px solid var(--line-strong)', borderRadius: 6, padding: 6 }}
                        aria-label={`${label} según sistema`} value={sistema[k]} placeholder="0.00" onBlur={alSalir}
                        onChange={(e) => moneyOk(e.target.value) && cambiarSistema(k, e.target.value)} /></td>
                      <td className="num" title={title}><Dif v={dif} /></td>
                      {/* Neto que deberían depositar el procesador de tarjetas / PedidosYa: bruto − comisión. */}
                      <td className="num">{k === 'efectivo' ? '—' : pct == null ? <span className="fx-empty">Pendiente</span> : <>−{toMoney(comision)} <small className="fx-empty">({pct}%)</small></>}</td>
                      <td className="num">{k === 'efectivo' ? '—' : neto == null ? <span className="fx-empty">Pendiente</span> : <b>{toMoney(neto)}</b>}</td></tr>))}
              </tbody>
            </table>
            {/* Total facturado FEL: control contra las ventas por medio de pago (no se suma). */}
            <div className="fx-grid" style={{ margin: '10px 0 4px' }}>
              <div className="fx-card fx-stat"><span>Total facturado FEL</span><b>{t.totalFel == null ? (rep.totalFel ? toMoney(rep.totalFel) : 'Sin dato') : toMoney(t.totalFel)}</b></div>
              <div className="fx-card fx-stat"><span>Ventas por medio de pago ({t.felSobreSistema ? 'sistema' : 'cajero'})</span><b>{toMoney(t.felSobreSistema ? t.ventasTotales : t.ventasReportadas)}</b></div>
              <div className="fx-card fx-stat"><span>Diferencia vs FEL</span><Dif v={t.diferenciaFel ?? null} /></div>
            </div>
            {t.comisionTarjetaPct != null && <small className="fx-empty">Neto calculado sobre {t.netoSobreSistema ? 'el dato del sistema' : 'lo reportado por el cajero (falta el dato del sistema)'}. Compáralo con el depósito que hace el procesador de tarjetas o PedidosYa.</small>}
            <label style={{ display: 'grid', gap: 4, fontSize: 13, fontWeight: 600, marginTop: 10 }}>Observaciones del administrador
              <textarea rows={2} value={comentario} maxLength={1000} onBlur={alSalir} onChange={(e) => cambiarComentario(e.target.value)} style={{ border: '1px solid var(--line-strong)', borderRadius: 7, padding: 8, font: 'inherit' }} /></label>
            <small className="fx-empty" role="status" style={{ display: 'block', marginTop: 8, padding: 0 }}>
              {sistema.efectivo === '' ? 'Ingresa el efectivo del sistema para calcular las diferencias. Los cambios se guardan solos.'
                : guardado === 'guardando' ? 'Guardando…'
                : guardado === 'error' ? 'No se pudo guardar el último cambio.'
                : c.sistemaRegistradoAt ? `Guardado automáticamente · ${c.sistemaRegistradoPor?.username || ''} · ${hora(c.sistemaRegistradoAt)}` : 'Los cambios se guardan solos.'}
            </small>
          </div>

          <div className="fx-card" style={{ marginBottom: 12 }}>
            <h3 style={{ margin: '0 0 8px', fontSize: 17 }}>Compras ({d.compras.length})</h3>
            {d.compras.length ? d.compras.map((k) => (
              <div key={k.id} style={{ borderBottom: '1px solid var(--line)', padding: '6px 0' }}>
                <div style={{ display: 'flex', justifyContent: 'space-between', gap: 10, flexWrap: 'wrap' }}>
                  <span><b>{k.proveedorNombre}</b>{!k.proveedorId && <> <span className="fx-badge">Pendiente de revisar</span> <button type="button" className="fx-link" disabled={busy} onClick={() => revisarProveedor(k)}>Agregar al catálogo</button></>} · Fact. {k.documento || '—'} · {fechaCorta(k.fecha)} · {k.tipo}{k.formaPago ? ` (${k.formaPago})` : ''}</span><b>{toMoney(k.total)}</b>
                </div>
                <div>{k.items.map((i) => <div key={i.id || i.producto} style={{ display: 'flex', gap: 8, alignItems: 'center', flexWrap: 'wrap', marginTop: 4 }}>
                  <span>{i.producto} {i.cantidad} × {toMoney(i.precioUnitario)}</span>
                  {!i.productoId && <><span className="fx-badge">Pendiente de revisar</span><button type="button" className="fx-link" disabled={busy} onClick={() => revisarProducto(i)}>Agregar al catálogo</button></>}
                </div>)}{k.observaciones && <small className="fx-empty">{k.observaciones}</small>}
                  {k.archivoUrl && <> · <ComprobanteLink url={k.archivoUrl} texto="comprobante" /></>}</div>
              </div>)) : <p className="fx-empty">Sin compras.</p>}
          </div>

          <div className="fx-card" style={{ marginBottom: 12 }}>
            <h3 style={{ margin: '0 0 8px', fontSize: 17 }}>Gastos y pagos registrados por el cajero ({(c.gastos || []).length})</h3>
            {(c.gastos || []).length ? (
              <table className="fx-table fx-table--stack">
                <thead><tr><th>Hora</th><th>Tipo</th><th>Beneficiario</th><th>Detalle</th><th>Forma</th><th className="num">Monto</th></tr></thead>
                <tbody>{c.gastos.map((g, i) => (
                  <tr key={i}><td data-label="Hora">{hora(g.registradoAt)}</td><td data-label="Tipo">{g.tipo || g.categoria || '—'}{!g.tipoId && <div><span className="fx-badge">Pendiente de revisar</span> <button type="button" className="fx-link" disabled={busy} onClick={() => revisarTipo(g, i)}>Agregar al catálogo</button></div>}</td><td data-label="Beneficiario">{g.beneficiario || '—'}{g.tipo !== 'Pago a proveedor' && !g.beneficiarioId && <div><span className="fx-badge">Pendiente de revisar</span> <button type="button" className="fx-link" disabled={busy} onClick={() => revisarBeneficiario(g, i)}>Agregar al catálogo</button></div>}</td>
                    <td data-label="Detalle">{[g.descripcion, g.referencia && `Ref. ${g.referencia}`, g.observacion,
                      ...(g.aplicaciones || []).map((a) => `${a.documento || 'Fact.'}: ${toMoney(a.saldoAnterior)} → ${toMoney(a.saldoNuevo)}`)].filter(Boolean).join(' · ') || '—'}
                      {g.fileUrl && <> · <ComprobanteLink url={g.fileUrl} texto="comprobante" /></>}</td>
                    <td data-label="Forma">{g.formaPago || 'Efectivo'}</td><td data-label="Monto" className="num">{toMoney(g.cantidad)}</td></tr>))}
                </tbody>
              </table>) : <p className="fx-empty">Sin gastos.</p>}
          </div>

          <div className="fx-card" style={{ marginBottom: 12 }}>
            <h3 style={{ margin: '0 0 8px', fontSize: 17 }}>Caja del turno</h3>
            <table className="fx-table"><tbody>
              <tr><td>Efectivo inicial</td><td className="num">{toMoney(t.efectivoInicial)}</td></tr>
              {/* Ventas en efectivo: sistema si ya se registró; si no, lo reportado por el cajero. */}
              <tr><td>+ Ventas en efectivo ({t.esperadoSobreSistema || t.ventasEfectivo != null ? 'sistema' : 'cajero'})</td><td className="num">{(t.ventasEfectivoBase ?? t.ventasEfectivo) == null ? 'Pendiente' : toMoney(t.ventasEfectivoBase ?? t.ventasEfectivo)}</td></tr>
              <tr><td>− Gastos en efectivo</td><td className="num">{toMoney(t.gastosEfectivo ?? t.totalGastos)}</td></tr>
              <tr><td>− Pagos en efectivo (compras de contado, proveedores, otros)</td><td className="num">{toMoney(t.pagosEfectivo)}</td></tr>
              <tr><td><b>= Efectivo esperado</b></td><td className="num"><b>{t.efectivoEsperado == null ? 'Pendiente' : toMoney(t.efectivoEsperado)}</b></td></tr>
              {t.modoFondo ? <>
                {/* Cierre con fondo: sin conteo; el cajero indica cuánto deja para la siguiente apertura. */}
                <tr><td>− Dinero dejado en caja</td><td className="num">{toMoney(t.dejaEnCaja)}</td></tr>
                <tr><td><b>= Efectivo a liquidar</b></td><td className="num"><b>{t.efectivoLiquidar == null ? 'Pendiente' : toMoney(t.efectivoLiquidar)}</b></td></tr>
                <tr><td><b>{t.diferenciaCaja == null ? 'Diferencia ventas en efectivo' : t.diferenciaCaja < 0 ? 'Faltante (ventas en efectivo vs sistema)' : t.diferenciaCaja > 0 ? 'Sobrante (ventas en efectivo vs sistema)' : 'Diferencia ventas en efectivo'}</b></td>
                  <td className="num"><Dif v={t.diferenciaCaja} /></td></tr>
                {d.siguienteApertura && <tr><td>Efectivo inicial de la siguiente apertura ({fechaCorta(d.siguienteApertura.fecha)} · {d.siguienteApertura.usuario})</td>
                  <td className="num" style={Math.abs(n(d.siguienteApertura.efectivoInicial) - n(t.dejaEnCaja)) >= 0.005 ? { color: 'var(--danger)', fontWeight: 700 } : undefined}>
                    {toMoney(d.siguienteApertura.efectivoInicial)}{Math.abs(n(d.siguienteApertura.efectivoInicial) - n(t.dejaEnCaja)) >= 0.005 && ' · no coincide con lo dejado'}</td></tr>}
              </> : <>
                <tr><td>Efectivo contado al cierre</td><td className="num">{toMoney(t.efectivoContado)}</td></tr>
                <tr><td><b>{t.diferenciaCaja == null ? 'Diferencia' : t.diferenciaCaja < 0 ? 'Faltante' : t.diferenciaCaja > 0 ? 'Sobrante' : 'Diferencia'}</b></td>
                  <td className="num"><Dif v={t.diferenciaCaja} /></td></tr>
              </>}
              {n(c.faltantePagado) > 0 && <tr><td>Faltante pagado</td><td className="num">{toMoney(c.faltantePagado)}</td></tr>}
            </tbody></table>
          </div>

          {/* Historial de correcciones: solicitud → respuesta → corrección realizada → cierre bloqueado otra vez. */}
          {(d.solicitudes || []).length > 0 && (
            <div className="fx-card" style={{ marginBottom: 12 }}>
              <h3 style={{ margin: '0 0 8px', fontSize: 17 }}>Historial de correcciones</h3>
              <ol className="solcor-historial">{d.solicitudes.map((s) => (
                <li key={s.id}>
                  <div><b>Solicitud</b> · {s.solicitadoPor} · {hora(s.solicitadoAt)} — {s.motivo}</div>
                  {s.respondidoAt && <div><b>{s.estado === 'Rechazada' ? 'Rechazada' : 'Aprobada'}</b> · {s.respondidoPor} · {hora(s.respondidoAt)}{s.comentarioRespuesta ? ` — ${s.comentarioRespuesta}` : ''}</div>}
                  {s.corregidoAt && <div><b>Corrección realizada</b> · {s.corregidoPor} · {hora(s.corregidoAt)} · cierre bloqueado nuevamente
                    {(s.cambios || []).length ? <ul>{s.cambios.map((x, i) => <li key={i}>{x.campo}: {typeof x.antes === 'number' ? toMoney(x.antes) : x.antes} → {typeof x.despues === 'number' ? toMoney(x.despues) : x.despues}</li>)}</ul>
                      : <small style={{ display: 'block' }}>Sin cambios en montos.</small>}</div>}
                  {s.estado === 'Pendiente' && <div className="fx-empty" style={{ padding: 0 }}>Esperando respuesta del administrador.</div>}
                  {s.estado === 'Aprobada' && !s.corregidoAt && <div className="fx-empty" style={{ padding: 0 }}>Habilitado: esperando la corrección del cajero.</div>}
                </li>))}</ol>
            </div>)}

          <div className="fx-actions">
            <button className="fx-btn" onClick={() => exportSingleCuadrePdf(c, d.sucursal, formatDate)}>Descargar PDF</button>
            {c.estado === 'Cerrado' && <button className="fx-btn" onClick={habilitar} disabled={busy}>Habilitar corrección</button>}
          </div>

          {/* Al final, después de revisar todo el cierre: qué pasó con el efectivo (independiente del cuadre). */}
          <div style={{ marginTop: 12 }}><LiquidacionSeccion cierre={c} sucursal={d.sucursal} onChanged={onChanged} /></div>
        </>}
      </section>
    </div>
  );
}
