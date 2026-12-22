// Cuadre / cierre de turno del CAJERO: POS | Compras | Gastos.
// El cajero reporta lo ocurrido en su turno a ciegas: no ve efectivo esperado, diferencias,
// faltantes, sobrantes ni dinero para depositar. El servidor calcula todo internamente.
import React, { useCallback, useEffect, useState } from 'react';
import { useNavigate, useSearchParams } from 'react-router-dom';
import Swal from 'sweetalert2';
import { listAperturasActivas, listTurnos, listCierres, getCierre, createCierre, corregirCierre,
  getPendientesProveedor, subirComprobante, getTurnoRegistros, listVentasPOS, guardarCompraTurno, guardarGastoTurno, solicitarCorreccion } from '../../services/data';
import { toMoney } from '../../utils/numbers';
import ProveedorAutocomplete from './ProveedorAutocomplete';
import ProductoAutocomplete from './ProductoAutocomplete';
import TipoGastoAutocomplete from './TipoGastoAutocomplete';
import BeneficiarioAutocomplete from './BeneficiarioAutocomplete';
import { AdjuntarComprobante } from '../finanzas/Comprobante';
import InfoTip from '../finanzas/InfoTip';
import { useSucursalActiva } from '../../context/SucursalActivaContext';
import POS from '../pos/POS';
import './styles/cuadre-turno.css';

const FORMAS = ['Efectivo', 'Tarjeta', 'Transferencia', 'Cheque'];
// Compras: el cajero solo paga en Efectivo o Depósito; el administrador tiene todas las formas.
const FORMAS_COMPRA_CAJERO = ['Efectivo', 'Depósito'];
const FORMAS_COMPRA_ADMIN = ['Efectivo', 'Depósito', 'Tarjeta', 'Transferencia', 'Cheque'];
const PAGO_PROV = 'Pago a proveedor';
const TABS = [['pos', 'Punto de venta'], ['compras', 'Compras'], ['gastos', 'Gastos']];
const n = (v) => Number(v) || 0;
const moneyOk = (v) => /^\d*(?:\.\d{0,2})?$/.test(v);
const cantOk = (v) => /^\d*(?:\.\d{0,3})?$/.test(v);
const hoyGT = () => new Date().toLocaleDateString('en-CA', { timeZone: 'America/Guatemala' });
const sumarDias = (f, d) => { const [y, m, dd] = f.split('-').map(Number); return new Date(Date.UTC(y, m - 1, dd + n(d))).toISOString().slice(0, 10); };
const fechaCorta = (iso) => (iso ? iso.slice(0, 10).split('-').reverse().join('/') : '—');
let seq = 0; const uid = () => `n${Date.now()}${seq++}`;

const nuevoProducto = () => ({ key: uid(), producto: '', productoId: null, cantidad: '', precioUnitario: '' });
const nuevaCompra = () => ({ key: uid(), proveedor: { id: null, nombre: '' }, documento: '', fecha: hoyGT(), tipo: 'Contado',
  formaPago: 'Efectivo', observaciones: '', items: [nuevoProducto()], archivo: null, archivoUrl: '' });
// Sube el comprobante elegido (si hay) y devuelve su URL; si no, conserva el que ya tenía.
const subirSiHay = async (archivo, urlPrevia) => (archivo
  ? subirComprobante(archivo, (archivo.name || 'comprobante').replace(/[^\w.-]+/g, '_'), archivo.type) : (urlPrevia || ''));
const nuevoGasto = () => ({ key: uid(), tipo: '', tipoId: null, beneficiario: '', beneficiarioId: null, descripcion: '', monto: '', formaPago: 'Efectivo',
  referencia: '', observacion: '', registradoAt: new Date().toISOString(), proveedor: { id: null, nombre: '' }, pendientes: [], aplicar: {}, archivo: null });

const MoneyField = ({ label, value, onChange, disabled, id, autoFocus, ayuda, pendiente, placeholder = '0.00' }) => (
  <label className={`ct-money${pendiente ? ' ct-money--pendiente' : ''}`} htmlFor={id}><span>{label}{ayuda && <InfoTip texto={ayuda} etiqueta={`Ayuda: ${label}`} />}</span>
    <span className="ct-money-input"><b>Q</b><input id={id} inputMode="decimal" value={value} disabled={disabled} autoFocus={autoFocus}
      placeholder={placeholder} aria-invalid={pendiente || undefined} onChange={(e) => moneyOk(e.target.value) && onChange(e.target.value)} /></span>
    {pendiente && <small className="ct-pendiente">Sin confirmar</small>}
  </label>
);

const ESTADOS = { pendiente: ['Pendiente de revisar', '•'], sin: ['Confirmado sin movimientos', '✓'], con: ['Confirmado con movimientos', '✓'] };
/** Estado de revisión de una pestaña: ícono en la pestaña; con `texto`, la etiqueta completa. */
const EstadoTab = ({ estado, texto }) => {
  const [label, icono] = ESTADOS[estado];
  return <span className={`ct-estado ct-estado--${estado}${texto ? ' ct-estado--texto' : ''}`} title={label} aria-label={texto ? undefined : label}>{icono}{texto && ` ${label}`}</span>;
};

export default function CuadreTurno({ onCerrado }) {
  const navigate = useNavigate();
  const [sp] = useSearchParams();
  const idParam = sp.get('id');
  const soloVer = (sp.get('mode') || '') === 'view';

  const [cargando, setCargando] = useState(true);
  const [turnos, setTurnos] = useState([]);
  const [apertura, setApertura] = useState(null);      // turno abierto a cerrar
  const [enCorreccion, setEnCorreccion] = useState(null); // cuadre habilitado por el admin
  const [doc, setDoc] = useState(null);                // cuadre existente (ver / corregir)
  const [tab, setTab] = useState(() => ['compras', 'gastos'].includes(sp.get('tab')) ? sp.get('tab') : idParam ? 'compras' : 'pos');
  const [ventas, setVentas] = useState({ efectivo: '', tarjeta: '', pedidosYa: '', totalFel: '' });
  const [ventasPOS, setVentasPOS] = useState(null);
  // Dinero que se deja en caja (fondo para la siguiente apertura): se pide al presionar "Cerrar caja".
  const [contado, setContado] = useState('');
  const [pidiendoContado, setPidiendoContado] = useState(false);
  const { isAdmin } = useSucursalActiva();
  // Si la compra ya tenía otra forma (registro anterior), se conserva visible para no perderla.
  const formasCompra = (actual) => { const base = isAdmin ? FORMAS_COMPRA_ADMIN : FORMAS_COMPRA_CAJERO; return actual && !base.includes(actual) ? [...base, actual] : base; };
  const [compras, setCompras] = useState([]);
  const [gastos, setGastos] = useState([]);
  const [compraModalKey, setCompraModalKey] = useState(null);
  const [gastoModalKey, setGastoModalKey] = useState(null);
  // Confirmación explícita de pestañas sin movimientos ("No hubo compras" / "No hubo gastos ni pagos").
  const [sinCompras, setSinCompras] = useState(false);
  const [sinGastos, setSinGastos] = useState(false);
  const [busy, setBusy] = useState(false);

  const corrigiendo = !!doc && doc.estado === 'Corrección' && !soloVer;
  const lectura = soloVer || (!!doc && !corrigiendo);

  // Cargar: un cuadre concreto (ver/corregir) o el turno abierto del cajero.
  useEffect(() => {
    let vivo = true;
    (async () => {
      try {
        const [t, abiertas, mios] = await Promise.all([listTurnos(), listAperturasActivas(), listCierres({})]);
        if (!vivo) return;
        setTurnos(t);
        setApertura(abiertas[0] || null);
        setEnCorreccion(mios.find((c) => c.estado === 'Corrección') || null);
        if (!idParam && abiertas[0]) {
          const [registros, resultadoPOS] = await Promise.all([
            getTurnoRegistros(abiertas[0].id),
            listVentasPOS(abiertas[0].sucursalId, abiertas[0].id).then((data) => ({ data })).catch((error) => ({ error })),
          ]);
          if (!vivo) return;
          if (resultadoPOS.error) setVentasPOS({ error: resultadoPOS.error.message || 'No se pudo consultar el POS.' });
          else {
            const resumen = resultadoPOS.data.filter((v) => v.estado === 'Completada').reduce((t, v) => {
              const monto = n(v.total);
              if (v.formaPago === 'Efectivo') t.efectivo += monto;
              else if (v.formaPago === 'Tarjeta' || v.formaPago === 'Transferencia') t.tarjeta += monto;
              else if (v.formaPago === 'PedidosYa') t.pedidosYa += monto;
              t.cantidad++;
              return t;
            }, { efectivo: 0, tarjeta: 0, pedidosYa: 0, cantidad: 0 });
            for (const campo of ['efectivo', 'tarjeta', 'pedidosYa']) resumen[campo] = Math.round(resumen[campo] * 100) / 100;
            setVentasPOS(resumen);
            setVentas({ efectivo: resumen.efectivo.toFixed(2), tarjeta: resumen.tarjeta.toFixed(2), pedidosYa: resumen.pedidosYa.toFixed(2), totalFel: '' });
          }
          setCompras(registros.compras.map((k) => ({ key: uid(), guardada: true, id: k.id,
            proveedor: { id: k.proveedorId, nombre: k.proveedorNombre }, documento: k.documento,
            fecha: k.fecha, tipo: k.tipo, formaPago: k.formaPago || 'Efectivo', observaciones: k.observaciones,
            archivo: null, archivoUrl: k.archivoUrl || '',
            items: k.items.map((i) => ({ key: uid(), producto: i.producto, productoId: i.productoId || null,
              cantidad: String(i.cantidad), precioUnitario: String(i.precioUnitario) })) })));
          setGastos(registros.gastos.map((g) => ({ ...nuevoGasto(), ...g, key: uid(), guardada: true,
            monto: String(g.cantidad ?? ''), proveedor: { id: g.proveedorId || null, nombre: g.beneficiario || '' },
            aplicar: Object.fromEntries((g.aplicaciones || []).map((a) => [a.cuentaId, String(a.pagoAplicado ?? a.monto ?? '')])) })));
        }
        if (idParam) {
          const d = await getCierre(idParam);
          if (!vivo) return;
          setDoc(d);
          const r = d.arqueo?.[0] || {};
          setVentas({ efectivo: r.efectivoManual ?? '', tarjeta: r.tarjeta ?? '', pedidosYa: r.pedidosYa ?? '', totalFel: r.totalFel ?? '' });
          const posGuardado = d.cierre?.[0];
          if (posGuardado) {
            const efectivo = n(posGuardado.efectivo ?? r.efectivoManual);
            const tarjeta = n(posGuardado.tarjeta ?? r.tarjeta);
            const pedidosYa = n(posGuardado.pedidosYa ?? r.pedidosYa);
            setVentasPOS({ efectivo, tarjeta, pedidosYa, total: efectivo + tarjeta + pedidosYa, cantidad: null, historico: true });
          } else {
            const efectivo = n(r.efectivoManual), tarjeta = n(r.tarjeta), pedidosYa = n(r.pedidosYa);
            setVentasPOS({ efectivo, tarjeta, pedidosYa, total: efectivo + tarjeta + pedidosYa, cantidad: null, historico: true });
          }
          setContado(r.dejaEnCaja ?? '');
          setSinCompras(r.sinCompras === true);
          setSinGastos(r.sinGastos === true);
          setCompras((d.compras || []).map((k) => ({ key: uid(), proveedor: { id: k.proveedorId, nombre: k.proveedorNombre }, documento: k.documento,
            fecha: k.fecha, tipo: k.tipo, formaPago: k.formaPago || 'Efectivo', observaciones: k.observaciones, archivo: null, archivoUrl: k.archivoUrl || '',
            items: k.items.map((i) => ({ key: uid(), producto: i.producto, productoId: i.productoId || null, cantidad: String(i.cantidad), precioUnitario: String(i.precioUnitario) })) })));
          setGastos((d.gastos || []).map((g) => ({ ...nuevoGasto(), ...g, key: uid(), monto: String(g.cantidad ?? ''),
            proveedor: { id: g.proveedorId || null, nombre: g.beneficiario || '' },
            aplicar: Object.fromEntries((g.aplicaciones || []).map((a) => [a.cuentaId, String(a.pagoAplicado ?? a.monto ?? '')])),
            pendientesPrevios: g.aplicaciones || [] })));
        }
      } catch (e) {
        Swal.fire('Error', e.message || 'No se pudo cargar el cuadre.', 'error');
      } finally { if (vivo) setCargando(false); }
    })();
    return () => { vivo = false; };
  }, [idParam]);

  // En corrección, las facturas ya pagadas en este cuadre se devuelven a su saldo al revertir;
  // se muestran con el saldo que tenían antes del pago.
  const cargarPendientes = useCallback(async (key, proveedorId, previos = []) => {
    if (!proveedorId) return;
    const lista = await getPendientesProveedor(proveedorId).catch(() => []);
    const map = new Map(lista.map((d) => [d.id, { ...d }]));
    for (const p of previos) {
      const cur = map.get(p.cuentaId);
      if (cur) cur.saldo = n(cur.saldo) + n(p.pagoAplicado);
      else map.set(p.cuentaId, { id: p.cuentaId, documento: p.documento, saldo: n(p.saldoAnterior), vencimiento: null });
    }
    setGastos((gs) => gs.map((g) => (g.key === key ? { ...g, pendientes: [...map.values()] } : g)));
  }, []);
  useEffect(() => {
    if (!corrigiendo) return;
    gastos.filter((g) => g.tipo === PAGO_PROV && g.proveedor?.id && !g.pendientes?.length).forEach((g) => cargarPendientes(g.key, g.proveedor.id, g.pendientesPrevios));
  }, [corrigiendo]); // eslint-disable-line react-hooks/exhaustive-deps

  const contexto = doc
    ? { fecha: doc.fecha, turnoId: doc.turnoId, usuario: doc.username, inicioAt: doc.inicioAt, efectivoInicial: doc.efectivoInicial ?? doc.totales?.efectivoInicial }
    : apertura && { fecha: apertura.fecha, turnoId: apertura.turnoId, usuario: apertura.username, inicioAt: apertura.inicioAt, efectivoInicial: apertura.efectivoInicial };
  const nombreTurno = (id) => turnos.find((t) => t.id === id)?.nombre || id || '—';
  const totalVentas = n(ventasPOS?.efectivo) + n(ventasPOS?.tarjeta) + n(ventasPOS?.pedidosYa);
  const actualizarVentasPOS = useCallback((v = {}) => {
    const resumen = { efectivo: n(v.efectivo), tarjeta: n(v.tarjeta), pedidosYa: n(v.pedidosYa),
      total: n(v.total), cantidad: Number(v.cantidad || 0) };
    setVentasPOS(resumen);
    setVentas((actual) => ({ ...actual, efectivo: resumen.efectivo.toFixed(2), tarjeta: resumen.tarjeta.toFixed(2), pedidosYa: resumen.pedidosYa.toFixed(2) }));
  }, []);

  /* ---------- edición ---------- */
  const setCompra = (key, patch) => setCompras((cs) => cs.map((c) => (c.key === key ? { ...c, ...patch } : c)));
  const setItem = (ck, ik, patch) => setCompras((cs) => cs.map((c) => (c.key !== ck ? c : { ...c, items: c.items.map((i) => (i.key === ik ? { ...i, ...patch } : i)) })));
  const totalCompra = (c) => c.items.reduce((s, i) => s + Math.round(n(i.cantidad) * n(i.precioUnitario) * 100) / 100, 0);
  const setGasto = (key, patch) => setGastos((gs) => gs.map((g) => (g.key === key ? { ...g, ...patch } : g)));
  const montoPagoProv = (g) => Object.values(g.aplicar || {}).reduce((s, v) => s + n(v), 0);
  const agregarCompra = () => { const c = nuevaCompra(); setSinCompras(false); setCompras((cs) => [...cs, c]); setCompraModalKey(c.key); };
  const cancelarCompra = (key) => { setCompras((cs) => cs.filter((c) => c.key !== key)); setCompraModalKey(null); };
  const agregarGasto = () => { const g = nuevoGasto(); setSinGastos(false); setGastos((gs) => [...gs, g]); setGastoModalKey(g.key); };
  const cancelarGasto = (key) => { setGastos((gs) => gs.filter((g) => g.key !== key)); setGastoModalKey(null); };

  /* ---------- guardar ---------- */
  // Estado de cada pestaña: 'pendiente' | 'sin' (confirmado sin movimientos) | 'con' (confirmado con movimientos).
  const estado = {
    compras: compras.length ? 'con' : sinCompras ? 'sin' : 'pendiente',
    gastos: gastos.length ? 'con' : sinGastos ? 'sin' : 'pendiente',
  };
  const validar = () => {
    // Las ventas provienen del POS; el cierre solo solicita FEL como control fiscal.
    if (!corrigiendo && (ventasPOS?.error || !ventasPOS)) return 'No se pudieron cargar las ventas del POS. Actualiza Caja e inténtalo de nuevo.';
    const pendientes = [
      estado.compras === 'pendiente' && 'Compras: registra las compras o marca "No hubo compras"',
      estado.gastos === 'pendiente' && 'Gastos: registra los gastos/pagos o marca "No hubo gastos ni pagos"',
    ].filter(Boolean);
    if (pendientes.length) {
      setTab(estado.compras === 'pendiente' ? 'compras' : 'gastos');
      return `Falta confirmar — ${pendientes.join(' · ')}.`;
    }
    for (const [i, c] of compras.entries()) {
      if (c.guardada) continue;
      if (!c.proveedor?.nombre?.trim()) { setTab('compras'); return `Compra ${i + 1}: indica el proveedor.`; }
      if (!c.items.length || c.items.some((it) => !it.producto.trim() || !n(it.cantidad) || it.precioUnitario === '')) { setTab('compras'); return `Compra ${i + 1}: completa producto, cantidad y precio.`; }
    }
    for (const [i, g] of gastos.entries()) {
      if (g.guardada) continue;
      if (!g.tipo?.trim()) { setTab('gastos'); return `Gasto/pago ${i + 1}: indica el tipo.`; }
      if (g.tipo === PAGO_PROV) {
        if (!g.proveedor?.id) { setTab('gastos'); return `Movimiento ${i + 1}: selecciona el proveedor del catálogo.`; }
        if (!montoPagoProv(g)) { setTab('gastos'); return `Movimiento ${i + 1}: indica cuánto pagas de al menos una factura.`; }
        const exceso = (g.pendientes || []).find((d) => n(g.aplicar?.[d.id]) > n(d.saldo));
        if (exceso) { setTab('gastos'); return `Movimiento ${i + 1}: el pago supera el saldo de la factura ${exceso.documento || ''}.`; }
      } else if (!g.beneficiario.trim() || !n(g.monto)) { setTab('gastos'); return `Movimiento ${i + 1}: completa beneficiario y monto.`; }
    }
    return null;
  };

  const guardarCompra = async (c) => {
    if (!apertura?.id || c.guardada || busy) return;
    if (!c.proveedor?.nombre?.trim() ||
      !c.items.length || c.items.some((i) => !i.producto.trim() || !n(i.cantidad) || i.precioUnitario === ''))
      return Swal.fire('Revisa la compra', 'Completa proveedor, productos, cantidades y precios.', 'warning');
    setBusy(true);
    try {
      const archivoUrl = await subirSiHay(c.archivo, c.archivoUrl);
      const data = await guardarCompraTurno(apertura.id, { proveedorId: c.proveedor.id, proveedorNombre: c.proveedor.nombre,
        documento: c.documento, fecha: c.fecha, tipo: c.tipo, formaPago: c.tipo === 'Contado' ? c.formaPago : null,
        observaciones: c.observaciones, archivoUrl,
        items: c.items.map((i) => ({ producto: i.producto, productoId: i.productoId || null,
          cantidad: i.cantidad, precioUnitario: i.precioUnitario })) });
      setCompra(c.key, { id: data.id, guardada: true, archivoUrl, archivo: null });
      setCompraModalKey(null);
      Swal.fire({ icon: 'success', title: 'Compra guardada', timer: 1500, showConfirmButton: false });
    } catch (e) { Swal.fire('No se pudo guardar', e.message || 'Intenta de nuevo.', 'error'); }
    finally { setBusy(false); }
  };

  const guardarGasto = async (g) => {
    if (!apertura?.id || g.guardada || busy) return;
    if (!g.tipo?.trim() || (g.tipo === PAGO_PROV ? !g.proveedor?.id || !montoPagoProv(g) : !g.beneficiario?.trim() || !n(g.monto)))
      return Swal.fire('Revisa el gasto/pago', 'Completa tipo, beneficiario y monto.', 'warning');
    setBusy(true);
    try {
      const file = g.archivo
        ? { fileUrl: await subirSiHay(g.archivo), fileName: (g.archivo.name || 'comprobante').replace(/[^\w.-]+/g, '_'), fileMime: g.archivo.type || '' }
        : { fileUrl: g.fileUrl || '', fileName: g.fileName || '', fileMime: g.fileMime || '' };
      const base = { tipo: g.tipo, tipoId: g.tipoId || null, beneficiarioId: g.beneficiarioId || null, formaPago: g.formaPago, descripcion: g.descripcion,
        referencia: g.referencia, observacion: g.observacion, registradoAt: g.registradoAt, ...file };
      const payload = g.tipo === PAGO_PROV
        ? { ...base, proveedorId: g.proveedor.id, beneficiario: g.proveedor.nombre,
          aplicaciones: Object.entries(g.aplicar || {}).filter(([, v]) => n(v) > 0).map(([cuentaId, monto]) => ({ cuentaId, monto })) }
        : { ...base, beneficiario: g.beneficiario, monto: g.monto };
      const data = await guardarGastoTurno(apertura.id, payload);
      setGasto(g.key, { id: data.id, guardada: true, cantidad: g.tipo === PAGO_PROV ? montoPagoProv(g) : n(g.monto), archivo: null, ...file });
      setGastoModalKey(null);
      Swal.fire({ icon: 'success', title: 'Gasto/pago guardado', timer: 1500, showConfirmButton: false });
    } catch (e) { Swal.fire('No se pudo guardar', e.message || 'Intenta de nuevo.', 'error'); }
    finally { setBusy(false); }
  };

  // Pedir al administrador que reabra el cierre (motivo obligatorio). El cierre sigue bloqueado hasta su respuesta.
  const solicitar = async () => {
    const { value: motivo } = await Swal.fire({ title: 'Solicitar corrección', input: 'textarea', inputLabel: 'Motivo: ¿qué necesitas corregir y por qué?',
      inputPlaceholder: 'Ej.: anoté mal el efectivo, faltó registrar una compra…', showCancelButton: true, confirmButtonText: 'Enviar solicitud',
      inputValidator: (v) => (!v?.trim() ? 'Indica el motivo' : undefined) });
    if (!motivo) return;
    setBusy(true);
    try {
      const s = await solicitarCorreccion(doc.id, motivo.trim());
      setDoc((d) => ({ ...d, solicitudes: [s, ...(d.solicitudes || [])] }));
      Swal.fire({ icon: 'success', title: 'Solicitud enviada', text: isAdmin ? 'El administrador la revisará. El cierre sigue bloqueado mientras tanto.' : undefined });
    } catch (e) { Swal.fire('No se pudo enviar', e.message || '', 'error'); }
    finally { setBusy(false); }
  };

  // Cerrar caja: primero se valida el cuadre y se pide el dinero que se deja en caja; luego se confirma y se guarda.
  const guardar = () => {
    const error = validar();
    if (error) return Swal.fire('Revisa el cuadre', error, 'warning');
    setPidiendoContado(true);
  };
  const cerrar = async () => {
    if (!/^\d+(?:\.\d{1,2})?$/.test(String(contado).trim())) return Swal.fire('Dinero que se deja en caja', 'Ingresa el dinero que se deja en caja (0.00 si no se deja).', 'warning');
    if (!/^\d+(?:\.\d{1,2})?$/.test(String(ventas.totalFel).trim())) return Swal.fire('Total facturado FEL', 'Ingresa el total facturado del turno (0.00 si no hubo facturas).', 'warning');
    setPidiendoContado(false);
    const ok = await Swal.fire({ title: corrigiendo ? 'Guardar corrección' : 'Cerrar caja', icon: 'question', showCancelButton: true,
      text: 'Después de cerrar no podrás modificar el cuadre.',
      confirmButtonText: corrigiendo ? 'Guardar y cerrar' : 'Cerrar caja', cancelButtonText: 'Revisar' });
    if (!ok.isConfirmed) return;
    setBusy(true);
    try {
      const gastosListos = await Promise.all(gastos.filter((g) => !g.guardada).map(async (g) => {
        const file = g.archivo
          ? { fileUrl: await subirSiHay(g.archivo), fileName: (g.archivo.name || 'comprobante').replace(/[^\w.-]+/g, '_'), fileMime: g.archivo.type || '' }
          : { fileUrl: g.fileUrl || '', fileName: g.fileName || '', fileMime: g.fileMime || '' };
        const base = { tipo: g.tipo, tipoId: g.tipoId || null, beneficiarioId: g.beneficiarioId || null, formaPago: g.formaPago, descripcion: g.descripcion, referencia: g.referencia, observacion: g.observacion,
          registradoAt: g.registradoAt, ...file };
        return g.tipo === PAGO_PROV
          ? { ...base, proveedorId: g.proveedor.id, beneficiario: g.proveedor.nombre,
              aplicaciones: Object.entries(g.aplicar || {}).filter(([, v]) => n(v) > 0).map(([cuentaId, monto]) => ({ cuentaId, monto })) }
          : { ...base, beneficiario: g.beneficiario, monto: g.monto };
      }));
      const comprasListas = await Promise.all(compras.filter((c) => !c.guardada).map(async (c) => ({ ...c, archivoUrl: await subirSiHay(c.archivo, c.archivoUrl) })));
      const payload = {
        aperturaId: apertura?.id,
        ventas: { ...ventas, efectivo: String(ventas.efectivo || '0'), tarjeta: String(ventas.tarjeta || '0'), pedidosYa: String(ventas.pedidosYa || '0'), dejaEnCaja: String(contado).trim() },
        compras: comprasListas.map((c) => ({ proveedorId: c.proveedor.id, proveedorNombre: c.proveedor.nombre, documento: c.documento, fecha: c.fecha,
          tipo: c.tipo, formaPago: c.tipo === 'Contado' ? c.formaPago : null, observaciones: c.observaciones, archivoUrl: c.archivoUrl,
          items: c.items.map((i) => ({ producto: i.producto, productoId: i.productoId || null, cantidad: i.cantidad, precioUnitario: i.precioUnitario })) })),
        gastos: gastosListos,
        sinCompras: estado.compras === 'sin',
        sinGastos: estado.gastos === 'sin',
      };
      if (corrigiendo) await corregirCierre(doc.id, payload);
      else await createCierre(payload);
      // Al cajero solo se le confirma el registro: ningún resultado del cuadre.
      await Swal.fire({ icon: 'success', title: 'Cuadre registrado correctamente.', timer: 1800, showConfirmButton: false });
      setApertura(null);
      if (onCerrado) onCerrado();
      else navigate('/Finanzas/Caja');
    } catch (e) {
      if (e?.status === 409 && (e?.message?.includes('cerrado') || e?.message?.includes('Ya existe un cuadre'))) {
        setApertura(null);
        await Swal.fire({ icon: 'info', title: 'El turno ya fue cerrado', text: 'El cuadre de este turno ya ha sido guardado exitosamente.' });
        if (onCerrado) onCerrado();
        else navigate('/Finanzas/Caja');
      } else {
        Swal.fire('No se pudo guardar', e.message || 'Intenta de nuevo.', 'error');
      }
    } finally { setBusy(false); }
  };

  /* ---------- render ---------- */
  if (cargando) return <div className="ct-shell"><p className="ct-muted">Cargando…</p></div>;

  if (!doc && !apertura) {
    return (
      <div className="ct-shell"><section className="ct-card ct-vacio">
        {enCorreccion ? <>
          <h2>Tienes un cuadre habilitado para corrección</h2>
          <p>Del {fechaCorta(enCorreccion.fecha)} · turno {nombreTurno(enCorreccion.turnoId)}. Corrígelo y vuelve a cerrarlo.</p>
          <button className="ct-btn ct-btn--primary" onClick={() => navigate(`/Finanzas/RegistrarCierre?id=${enCorreccion.id}`)}>Corregir cuadre</button>
        </> : <>
          <h2>No tienes un turno abierto</h2>
          <p>Abre el turno para registrar su cuadre. Si quedó pendiente el de un día anterior, puedes elegir esa fecha al abrirlo.</p>
          <button className="ct-btn ct-btn--primary" onClick={() => navigate('/Finanzas/AperturaTurno')}>Abrir caja</button>
        </>}
      </section></div>
    );
  }

  return (
    <div className={`ct-shell${!doc && tab === 'pos' ? ' ct-shell--pos' : ''}`}>
      <header className="ct-header">
        <div>
          <h1>{corrigiendo ? 'Corregir cuadre' : lectura ? 'Cuadre registrado' : 'Caja'}</h1>
          {contexto && <div className="ct-apertura-resumen" aria-label="Datos de apertura">
            <div><small>Fecha</small><strong>{fechaCorta(contexto.fecha)}</strong></div>
            <div><small>Turno</small><strong>{nombreTurno(contexto.turnoId)}</strong></div>
            <div><small>Hora de apertura</small><strong>{contexto.inicioAt ? new Date(contexto.inicioAt).toLocaleTimeString('es-GT', { hour: '2-digit', minute: '2-digit' }) : '—'}</strong></div>
            <div><small>Efectivo inicial</small><strong>{contexto.efectivoInicial != null ? toMoney(contexto.efectivoInicial) : '—'}</strong></div>
          </div>}
          {corrigiendo && <p className="ct-aviso">Este cuadre está habilitado para corrección. Al guardar se reemplaza lo registrado antes.</p>}
          {lectura && doc?.estado === 'Cerrado' && (() => {
            // El cierre no se edita directamente: el cajero solicita la corrección y el administrador decide.
            const sol = (doc.solicitudes || [])[0];
            if (sol?.estado === 'Pendiente') return <p className="ct-aviso">Solicitud de corrección enviada el {new Date(sol.solicitadoAt).toLocaleString('es-GT', { dateStyle: 'short', timeStyle: 'short' })}. Motivo: {sol.motivo}</p>;
            return <p className="ct-muted">Cuadre cerrado.{sol?.estado === 'Rechazada' && <> Tu última solicitud fue rechazada: {sol.comentarioRespuesta}.</>}{' '}
              {!isAdmin && <button className="ct-btn" onClick={solicitar} disabled={busy}>Solicitar corrección</button>}</p>;
          })()}
          {lectura && doc?.estado === 'Corrección' && <p className="ct-aviso">Este cuadre está habilitado para corrección. <button className="ct-link" onClick={() => navigate(`/Finanzas/RegistrarCierre?id=${doc.id}`)}>Corregir ahora</button></p>}
        </div>
        {!lectura && <div className="ct-header-actions">
          <button className={`ct-btn ct-btn--primary ct-cerrar${tab === 'pos' ? ' ct-cerrar--pos' : ''}`} onClick={guardar} disabled={busy}>{busy ? 'Guardando…' : corrigiendo ? 'Guardar corrección' : 'Cerrar caja'}</button>
        </div>}
        {pidiendoContado && (
          <div className="fx-backdrop" role="presentation" onMouseDown={() => setPidiendoContado(false)} style={{ zIndex: 1300 }}>
            <form className="fx-modal fx-modal--sm" role="dialog" aria-modal="true" aria-label="Dinero que se deja en caja" onMouseDown={(e) => e.stopPropagation()}
              onSubmit={(e) => { e.preventDefault(); cerrar(); }}>
              <header><div><h2>Confirmar cierre de caja</h2><p>Las ventas ya vienen del punto de venta.</p></div><button type="button" aria-label="Cerrar" onClick={() => setPidiendoContado(false)}>×</button></header>
          <MoneyField id="v-fel" label="Total facturado FEL" ayuda="Control fiscal del turno; no se suma a las ventas. Escribe 0.00 si no hubo facturas." value={ventas.totalFel} onChange={(value) => setVentas((actual) => ({ ...actual, totalFel: value }))} autoFocus />
          <MoneyField id="v-contado" label="Dinero que se deja en caja" ayuda="Efectivo que quedará como fondo para el siguiente turno." value={contado} onChange={setContado} />
              <div className="fx-actions">
                <button type="button" className="ct-btn" onClick={() => setPidiendoContado(false)}>Volver</button>
                <button className="ct-btn ct-btn--primary">Continuar</button>
              </div>
            </form>
          </div>)}
      </header>

      {!lectura && tab !== 'pos' && <section className="ct-card ct-pos-summary" aria-label="Ventas del punto de venta">
        <div className="ct-pos-summary-head"><div><h2>Ventas del punto de venta</h2><p>Las ventas y sus formas de pago se registran únicamente en el POS.</p></div>
        </div>
        {ventasPOS?.error ? <p className="ct-pos-error" role="alert">No se pudo consultar el POS: {ventasPOS.error} Actualiza la pantalla para volver a cargarlo.</p> : <>
          <div className="ct-pos-sync-stats"><span>Efectivo <b>{toMoney(ventasPOS?.efectivo)}</b></span><span>Tarjeta / transferencia <b>{toMoney(ventasPOS?.tarjeta)}</b></span><span>PedidosYa <b>{toMoney(ventasPOS?.pedidosYa)}</b></span><span>{ventasPOS?.cantidad == null ? 'Histórico' : `${ventasPOS.cantidad} ventas`}</span></div>
          <div className="ct-total">Total registrado en POS <strong>{toMoney(totalVentas)}</strong></div>
        </>}
        <p className="ct-pos-config-note">Productos, categorías y disponibilidad se sincronizan con “Configurar POS” de Administración.</p>
      </section>}

      {lectura && <section className="ct-card ct-pos-summary" aria-label="Ventas del punto de venta">
        <div className="ct-pos-summary-head"><div><h2>Ventas del punto de venta</h2><p>Resumen guardado al cerrar este turno.</p></div></div>
        <div className="ct-pos-sync-stats"><span>Efectivo <b>{toMoney(ventasPOS?.efectivo)}</b></span><span>Tarjeta / transferencia <b>{toMoney(ventasPOS?.tarjeta)}</b></span><span>PedidosYa <b>{toMoney(ventasPOS?.pedidosYa)}</b></span><span>Total <b>{toMoney(totalVentas)}</b></span></div>
      </section>}

      <div className={`ct-tabs${!doc ? ' ct-tabs--pos' : ''}`} role="tablist" aria-label="Secciones de caja">
        {TABS.filter(([id]) => !doc || id !== 'pos').map(([id, label]) => (
          <button key={id} id={`ct-tab-${id}`} role="tab" aria-controls={`ct-panel-${id}`} aria-selected={tab === id} className={tab === id ? 'active' : ''} onClick={() => setTab(id)}>
            {label}{id === 'compras' && compras.length > 0 && <span className="ct-count">{compras.length}</span>}
            {id === 'gastos' && gastos.length > 0 && <span className="ct-count">{gastos.length}</span>}
            {!lectura && id !== 'pos' && <EstadoTab estado={estado[id]} />}
          </button>
        ))}
      </div>

      {!doc && <section id="ct-panel-pos" aria-labelledby="ct-tab-pos" role="tabpanel" hidden={tab !== 'pos'} className="ct-pos-panel">
        <POS embedded onCambioVentas={actualizarVentasPOS} />
      </section>}

      {tab === 'compras' && (
        <section id="ct-panel-compras" aria-labelledby="ct-tab-compras" role="tabpanel" className="ct-lista">
          {!lectura && <div className="ct-revision"><EstadoTab estado={estado.compras} texto /><div className="ct-inline-actions">
            {!compras.length && <label className="ct-check"><input type="checkbox" checked={sinCompras} onChange={(e) => setSinCompras(e.target.checked)} /> No hubo compras</label>}
            <button className="ct-btn" onClick={agregarCompra}>+ Nueva compra</button>
          </div></div>}
          {!compras.length && lectura && <p className="ct-card ct-muted">Sin compras registradas en este turno.</p>}
          {compras.map((c, ci) => (!c.guardada && c.key !== compraModalKey ? null : (
            <div key={c.key} className={!c.guardada ? 'ct-entry-backdrop' : undefined}
              role={!c.guardada ? 'presentation' : undefined} onMouseDown={!c.guardada ? (e) => e.stopPropagation() : undefined}>
            <article className="ct-card" role={!c.guardada ? 'dialog' : undefined} aria-modal={!c.guardada ? 'true' : undefined}
              aria-label={!c.guardada ? 'Registrar compra' : undefined} onMouseDown={!c.guardada ? (e) => e.stopPropagation() : undefined}>
              <div className="ct-card-head"><h3>Compra {ci + 1}{c.guardada && <small> · Guardada</small>}</h3>{!lectura && !c.guardada && <button type="button" className="ct-entry-close" aria-label="Cancelar compra" onClick={() => cancelarCompra(c.key)}>×</button>}</div>
              <div className="ct-form">
                <label className="ct-span2">Proveedor<ProveedorAutocomplete value={c.proveedor} disabled={lectura || !!c.guardada} onChange={(p) => setCompra(c.key, { proveedor: p })} /></label>
                <label>Factura / documento<input value={c.documento} disabled={lectura || !!c.guardada} maxLength={60} onChange={(e) => setCompra(c.key, { documento: e.target.value })} /></label>
                <label>Fecha<input type="date" value={c.fecha} max={hoyGT()} disabled={lectura || !!c.guardada} onChange={(e) => setCompra(c.key, { fecha: e.target.value })} /></label>
                <label>Tipo<select value={c.tipo} disabled={lectura || !!c.guardada} onChange={(e) => setCompra(c.key, { tipo: e.target.value })}><option>Contado</option><option>Crédito</option></select></label>
                {c.tipo === 'Contado'
                  ? <label>Forma de pago<select value={c.formaPago} disabled={lectura || !!c.guardada} onChange={(e) => setCompra(c.key, { formaPago: e.target.value })}>{formasCompra(c.formaPago).map((f) => <option key={f}>{f}</option>)}</select></label>
                  : (c.proveedor?.id || isAdmin) && <div className="ct-nota">{c.proveedor?.id
                      ? <>Vence el <b>{fechaCorta(sumarDias(c.fecha, c.proveedor.diasCredito))}</b> · {c.proveedor.diasCredito ?? 0} días de crédito</>
                      : 'Proveedor pendiente de revisar: el vencimiento se definirá al catalogarlo.'}</div>}
                <label className="ct-span2">Observaciones<input value={c.observaciones} disabled={lectura || !!c.guardada} maxLength={500} onChange={(e) => setCompra(c.key, { observaciones: e.target.value })} /></label>
                <div className="ct-span2"><span className="ct-campo-titulo">Comprobante</span>
                  <AdjuntarComprobante archivo={c.archivo} url={c.archivoUrl} disabled={lectura || !!c.guardada} ayuda="Foto de la factura, recibo o comprobante."
                    onChange={(f) => setCompra(c.key, f ? { archivo: f } : { archivo: null, archivoUrl: '' })} /></div>
              </div>
              <table className="ct-tabla">
                <thead><tr><th>Producto</th><th className="num">Cantidad</th><th className="num">Precio</th><th className="num">Subtotal</th><th /></tr></thead>
                <tbody>{c.items.map((it) => (
                  <tr key={it.key}>
                    <td data-label="Producto"><ProductoAutocomplete value={it.producto} productoId={it.productoId} disabled={lectura || !!c.guardada} onChange={(v) => setItem(c.key, it.key, v)} /></td>
                    <td data-label="Cantidad" className="num"><input inputMode="decimal" value={it.cantidad} disabled={lectura || !!c.guardada} aria-label="Cantidad" onChange={(e) => cantOk(e.target.value) && setItem(c.key, it.key, { cantidad: e.target.value })} /></td>
                    <td data-label="Precio" className="num"><input inputMode="decimal" value={it.precioUnitario} disabled={lectura || !!c.guardada} aria-label="Precio unitario" onChange={(e) => moneyOk(e.target.value) && setItem(c.key, it.key, { precioUnitario: e.target.value })} /></td>
                    <td data-label="Subtotal" className="num"><b>{toMoney(n(it.cantidad) * n(it.precioUnitario))}</b></td>
                    <td>{!lectura && !c.guardada && c.items.length > 1 && <button className="ct-link ct-danger" aria-label="Quitar producto" onClick={() => setCompra(c.key, { items: c.items.filter((x) => x.key !== it.key) })}>×</button>}</td>
                  </tr>))}
                </tbody>
              </table>
              <div className="ct-card-foot">
                {!lectura && !c.guardada ? <button className="ct-btn" onClick={() => setCompra(c.key, { items: [...c.items, nuevoProducto()] })}>+ Agregar producto</button> : <span />}
                <div className="ct-total ct-total--inline">Total factura <strong>{toMoney(totalCompra(c))}</strong></div>
              </div>
              {!lectura && !c.guardada && <div className="ct-entry-actions"><button type="button" className="ct-btn" onClick={() => cancelarCompra(c.key)}>Cancelar</button><button type="button" className="ct-btn ct-btn--primary" disabled={busy} onClick={() => guardarCompra(c)}>Guardar compra</button></div>}
            </article>
            </div>
          )))}
        </section>
      )}

      {tab === 'gastos' && (
        <section id="ct-panel-gastos" aria-labelledby="ct-tab-gastos" role="tabpanel" className="ct-lista">
          {!lectura && <div className="ct-revision"><EstadoTab estado={estado.gastos} texto /><div className="ct-inline-actions">
            {!gastos.length && <label className="ct-check"><input type="checkbox" checked={sinGastos} onChange={(e) => setSinGastos(e.target.checked)} /> No hubo gastos ni pagos</label>}
            <button className="ct-btn" onClick={agregarGasto}>+ Nuevo gasto/pago</button>
          </div></div>}
          {!gastos.length && lectura && <p className="ct-card ct-muted">Sin gastos ni pagos registrados en este turno.</p>}
          {gastos.map((g, gi) => (!g.guardada && g.key !== gastoModalKey ? null : (
            <div key={g.key} className={!g.guardada ? 'ct-entry-backdrop' : undefined}
              role={!g.guardada ? 'presentation' : undefined} onMouseDown={!g.guardada ? (e) => e.stopPropagation() : undefined}>
            <article className="ct-card" role={!g.guardada ? 'dialog' : undefined} aria-modal={!g.guardada ? 'true' : undefined}
              aria-label={!g.guardada ? 'Registrar gasto o pago' : undefined} onMouseDown={!g.guardada ? (e) => e.stopPropagation() : undefined}>
              <div className="ct-card-head">
                <h3>Movimiento {gi + 1}{g.guardada && <small> · Guardado</small>}<small> · {new Date(g.registradoAt).toLocaleString('es-GT', { dateStyle: 'short', timeStyle: 'short' })}</small></h3>
                {!lectura && !g.guardada && <button type="button" className="ct-entry-close" aria-label="Cancelar gasto" onClick={() => cancelarGasto(g.key)}>×</button>}
              </div>
              <div className="ct-form">
                <label>Tipo<TipoGastoAutocomplete value={g.tipo} tipoId={g.tipoId} disabled={lectura || !!g.guardada} onChange={(tipo) => setGasto(g.key, { ...tipo, aplicar: {}, pendientes: [] })} /></label>
                <label>Forma de pago<select value={g.formaPago} disabled={lectura || !!g.guardada} onChange={(e) => setGasto(g.key, { formaPago: e.target.value })}>{FORMAS.map((f) => <option key={f}>{f}</option>)}</select></label>
                {g.tipo === PAGO_PROV ? (
                  <label className="ct-span2">Proveedor<ProveedorAutocomplete value={g.proveedor} soloCatalogo disabled={lectura || !!g.guardada}
                    onChange={(p) => { setGasto(g.key, { proveedor: p, aplicar: {}, pendientes: [] }); if (p.id) cargarPendientes(g.key, p.id); }} /></label>
                ) : <>
                  <label>Beneficiario<BeneficiarioAutocomplete value={g.beneficiario} beneficiarioId={g.beneficiarioId} disabled={lectura || !!g.guardada} onChange={(v) => setGasto(g.key, v)} /></label>
                  <label>Monto<span className="ct-money-input"><b>Q</b><input inputMode="decimal" value={g.monto} disabled={lectura || !!g.guardada} placeholder="0.00" onChange={(e) => moneyOk(e.target.value) && setGasto(g.key, { monto: e.target.value })} /></span></label>
                  <label className="ct-span2">Descripción<input value={g.descripcion} disabled={lectura || !!g.guardada} maxLength={300} onChange={(e) => setGasto(g.key, { descripcion: e.target.value })} /></label>
                </>}
                <label>Referencia<input value={g.referencia} disabled={lectura || !!g.guardada} maxLength={60} onChange={(e) => setGasto(g.key, { referencia: e.target.value })} /></label>
                <label>Observación<input value={g.observacion} disabled={lectura || !!g.guardada} maxLength={500} onChange={(e) => setGasto(g.key, { observacion: e.target.value })} /></label>
                <div className="ct-span2"><span className="ct-campo-titulo">Comprobante</span>
                  <AdjuntarComprobante archivo={g.archivo} url={g.fileUrl} disabled={lectura || !!g.guardada}
                    onChange={(f) => setGasto(g.key, f ? { archivo: f } : { archivo: null, fileUrl: '', fileName: '', fileMime: '' })} /></div>
              </div>

              {g.tipo === PAGO_PROV && ((lectura || g.guardada) ? (
                (g.aplicaciones || []).length > 0 && <table className="ct-tabla">
                  <thead><tr><th>Factura</th><th className="num">Saldo anterior</th><th className="num">Pago aplicado</th><th className="num">Saldo nuevo</th></tr></thead>
                  <tbody>{g.aplicaciones.map((a) => <tr key={a.cuentaId}><td data-label="Factura">{a.documento || 'Sin ref.'}</td><td data-label="Saldo anterior" className="num">{toMoney(a.saldoAnterior)}</td>
                    <td data-label="Pago aplicado" className="num">{toMoney(a.pagoAplicado)}</td><td data-label="Saldo nuevo" className="num">{toMoney(a.saldoNuevo)}</td></tr>)}</tbody>
                </table>
              ) : g.proveedor?.id && (
                g.pendientes?.length ? <table className="ct-tabla">
                  <thead><tr><th>Factura</th><th>Vence</th><th className="num">Saldo anterior</th><th className="num">Pago aplicado</th><th className="num">Saldo nuevo</th></tr></thead>
                  <tbody>{g.pendientes.map((d) => {
                    const pago = n(g.aplicar?.[d.id]);
                    return <tr key={d.id} className={pago > n(d.saldo) ? 'ct-error' : ''}>
                      <td data-label="Factura">{d.documento || 'Sin ref.'}</td><td data-label="Vence">{fechaCorta(d.vencimiento)}</td>
                      <td data-label="Saldo anterior" className="num">{toMoney(d.saldo)}</td>
                      <td data-label="Pago aplicado" className="num"><input inputMode="decimal" value={g.aplicar?.[d.id] ?? ''} placeholder="0.00" aria-label={`Pago a factura ${d.documento || ''}`}
                        onChange={(e) => moneyOk(e.target.value) && setGasto(g.key, { aplicar: { ...g.aplicar, [d.id]: e.target.value } })} /></td>
                      <td data-label="Saldo nuevo" className="num">{toMoney(n(d.saldo) - pago)}</td>
                    </tr>;
                  })}</tbody>
                </table> : <p className="ct-muted">Este proveedor no tiene facturas pendientes en la sucursal.</p>
              ))}
              {g.tipo === PAGO_PROV && <div className="ct-total ct-total--inline">Monto del pago <strong>{toMoney(lectura || g.guardada ? g.cantidad : montoPagoProv(g))}</strong></div>}
              {!lectura && !g.guardada && <div className="ct-entry-actions"><button type="button" className="ct-btn" onClick={() => cancelarGasto(g.key)}>Cancelar</button><button type="button" className="ct-btn ct-btn--primary" disabled={busy} onClick={() => guardarGasto(g)}>Guardar gasto/pago</button></div>}
            </article>
            </div>
          )))}
        </section>
      )}
    </div>
  );
}
