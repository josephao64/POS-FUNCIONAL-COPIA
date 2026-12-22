// Reportes: lista de reportes disponibles → elegir uno → consultarlo en pantalla con sus filtros → PDF / imprimir.
// Nada se genera ni se descarga al elegir un reporte. Cierres y liquidación y Pagos y gastos reutilizan sus pantallas.
import React, { useCallback, useEffect, useMemo, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import Swal from 'sweetalert2';
import { getReporteLiquidacion, getReporteComprasProductos, getReporteCuentasPorPagar, getReporteProveedores,
  getMovimientosBanco, getCuentasBanco } from '../../services/data';
import { useSucursalActiva } from '../../context/SucursalActivaContext';
import { toMoney } from '../../utils/numbers';
import { fechaCorta } from '../finanzas/estados';
import PeriodoFiltro, { usePeriodo } from '../cierres/PeriodoFiltro';
import ReporteLiquidacion from './ReporteLiquidacion';
import HistorialPagos from '../historial/HistorialPagos';
import Resultados from '../resultados/Resultados';
import { exportReporteTablaPdf } from '../../pdf/reporteTabla';
import '../finanzas/ui.css';
import '../proveedores/Proveedores.css';
import './Reportes.css';

const turnoTxt = (t) => ({ dia: 'Día', noche: 'Noche', dia_completo: 'Día completo' }[t] || '—');
const unicos = (arr) => [...new Set(arr.filter(Boolean))].sort((a, b) => a.localeCompare(b, 'es'));
const suma = (filas, k) => Math.round(filas.reduce((s, f) => s + (Number(f[k]) || 0), 0) * 100) / 100;
const q = (v) => toMoney(v);
const cajerosDe = (d) => d?.cajeros || [];
const conCajero = (cierres, x) => cierres.filter((c) => !x.cajero || c.cajero === x.cajero);

/* ---------- Definición de cada reporte: qué consulta, qué filtros usa y cómo se presenta ---------- */
// filtros: periodo / sucursal (true = aplica) y extras [{ key, label, opciones(data) | tipo:'texto', servidor }]
const REPORTES = [
  { id: 'cierres', titulo: 'Cierres y liquidación', descripcion: 'Qué produjo cada turno y qué pasó después con el efectivo.', propio: ReporteLiquidacion },
  { id: 'compras-producto', titulo: 'Compras por producto', descripcion: 'Cantidad, total y precio promedio de cada producto comprado.',
    periodo: true, sucursal: true,
    extras: [{ key: 'proveedor', label: 'Proveedor', servidor: true, opciones: (d) => d?.proveedores || [] },
      { key: 'tipo', label: 'Tipo de compra', servidor: true, opciones: () => [['Contado', 'Contado'], ['Crédito', 'Crédito']] },
      { key: 'producto', label: 'Producto', tipo: 'texto' }],
    cargar: (p) => getReporteComprasProductos(p),
    armar: (d, x) => {
      const filas = (d?.filas || []).filter((f) => !x.producto || f.producto.toLowerCase().includes(x.producto.toLowerCase()));
      return { resumen: [['Productos', String(filas.length)], ['Total comprado', q(suma(filas, 'total'))]],
        columnas: [{ titulo: 'Producto' }, { titulo: 'Cantidad', num: true }, { titulo: 'Total', num: true }, { titulo: 'Precio promedio', num: true },
          { titulo: 'Precio mín. – máx.', num: true }, { titulo: 'Compras', num: true }, { titulo: 'Proveedor(es)' }],
        filas: filas.map((f) => [f.producto, String(f.cantidad), q(f.total), q(f.promedio), `${q(f.precioMin)} – ${q(f.precioMax)}`, String(f.compras), f.proveedores]),
        totales: ['Total', '', q(suma(filas, 'total')), '', '', String(filas.reduce((s, f) => s + f.compras, 0)), ''] };
    } },
  { id: 'resultados', titulo: 'Resultados', descripcion: 'Ganancia o pérdida de la operación por período.', propio: Resultados },
  { id: 'pagos', titulo: 'Pagos registrados', descripcion: 'Consulta pagos y gastos históricos con filtros, impresión y descarga PDF.', propio: HistorialPagos },
  { id: 'cuentas-pagar', titulo: 'Cuentas por pagar', descripcion: 'Facturas de proveedores con saldo, vencimiento y estado.',
    periodo: false, sucursal: true,
    extras: [{ key: 'estado', label: 'Estado', opciones: () => [['saldo', 'Con saldo'], ['Vencida', 'Vencidas'], ['Parcial', 'Parciales'], ['Pendiente', 'Pendientes'], ['Pagada', 'Pagadas']], inicial: 'saldo' },
      { key: 'proveedor', label: 'Proveedor', opciones: (d) => unicos((d || []).map((c) => c.proveedor)) }],
    cargar: (p) => getReporteCuentasPorPagar(p),
    armar: (d, x) => {
      const filas = (d || []).filter((c) => (!x.estado || (x.estado === 'saldo' ? c.saldo > 0 : c.estado === x.estado)) && (!x.proveedor || c.proveedor === x.proveedor));
      return { resumen: [['Documentos', String(filas.length)], ['Saldo', q(suma(filas, 'saldo'))], ['Vencido', q(suma(filas.filter((c) => c.estado === 'Vencida'), 'saldo'))]],
        columnas: [{ titulo: 'Proveedor' }, { titulo: 'Documento' }, { titulo: 'Sucursal' }, { titulo: 'Fecha' }, { titulo: 'Vence' }, { titulo: 'Total', num: true },
          { titulo: 'Pagado', num: true }, { titulo: 'Saldo', num: true }, { titulo: 'Estado' }],
        filas: filas.map((c) => [c.proveedor, c.documento || '—', c.sucursal, fechaCorta(c.fecha), fechaCorta(c.vencimiento), q(c.total), q(c.pagado), q(c.saldo), c.estado]),
        totales: ['Total', '', '', '', '', q(suma(filas, 'total')), q(suma(filas, 'pagado')), q(suma(filas, 'saldo')), ''] };
    } },
  { id: 'proveedores', titulo: 'Proveedores', descripcion: 'Comprado y pagado en el periodo, saldo y vencido por proveedor.',
    periodo: true, sucursal: true,
    extras: [{ key: 'situacion', label: 'Situación', opciones: () => [['movimiento', 'Con compras o pagos'], ['saldo', 'Con saldo'], ['vencido', 'Con vencido']], inicial: 'movimiento' }],
    cargar: (p) => getReporteProveedores(p),
    armar: (d, x) => {
      const filas = (d || []).filter((p) => (x.situacion === 'saldo' ? p.saldo > 0 : x.situacion === 'vencido' ? p.vencido > 0
        : x.situacion === 'movimiento' ? p.comprado > 0 || p.pagado > 0 || p.saldo > 0 : true));
      return { resumen: [['Proveedores', String(filas.length)], ['Comprado', q(suma(filas, 'comprado'))], ['Pagado', q(suma(filas, 'pagado'))], ['Saldo', q(suma(filas, 'saldo'))]],
        columnas: [{ titulo: 'Proveedor' }, { titulo: 'Comprado (periodo)', num: true }, { titulo: 'Pagado (periodo)', num: true }, { titulo: 'Saldo actual', num: true }, { titulo: 'Vencido', num: true }],
        filas: filas.map((p) => [`${p.nombre}${p.activo ? '' : ' (deshabilitado)'}`, q(p.comprado), q(p.pagado), q(p.saldo), q(p.vencido)]),
        totales: ['Total', q(suma(filas, 'comprado')), q(suma(filas, 'pagado')), q(suma(filas, 'saldo')), q(suma(filas, 'vencido'))] };
    } },
  { id: 'bancos', titulo: 'Bancos / movimientos bancarios', descripcion: 'Créditos y débitos de las cuentas bancarias con su saldo.',
    periodo: true, sucursal: true, sucursalOpcional: true, cuentas: true,
    extras: [{ key: 'tipo', label: 'Tipo', servidor: true, opciones: () => [['entrada', 'Crédito / Depósito'], ['salida', 'Débito / Salida']] }],
    cargar: (p) => getMovimientosBanco(p),
    armar: (d) => armarBancos(d) },
  { id: 'depositos', titulo: 'Depósitos / créditos bancarios', descripcion: 'Solo los créditos: depósitos de cierres, depósitos y otros ingresos.',
    periodo: true, sucursal: true, sucursalOpcional: true, cuentas: true, fijos: { tipo: 'entrada' },
    cargar: (p) => getMovimientosBanco(p),
    armar: (d) => armarBancos(d, true) },
  { id: 'ventas', titulo: 'Ventas por medio de pago', descripcion: 'Efectivo, tarjeta y PedidosYa de cada cierre, comparados con el total facturado FEL.',
    periodo: true, sucursal: true,
    extras: [{ key: 'cajero', label: 'Cajero', opciones: cajerosDe }],
    cargar: (p) => getReporteLiquidacion(p),
    armar: (d, x) => {
      const cs = conCajero(d?.cierres || [], x).map((c) => {
        const tot = c.ventas.efectivo + c.ventas.tarjeta + c.ventas.pedidosYa;
        // FEL es control: no se suma; la diferencia = ventas por medio de pago − total facturado FEL.
        const fel = c.ventas.totalFel;
        return { ...c, ef: c.ventas.efectivo, tj: c.ventas.tarjeta, py: c.ventas.pedidosYa, tot, fel: fel ?? 0, totConFel: fel == null ? 0 : tot, dif: fel == null ? null : Math.round((tot - fel) * 100) / 100 };
      });
      const difTotal = Math.round((suma(cs, 'totConFel') - suma(cs, 'fel')) * 100) / 100;
      return { resumen: [['Efectivo', q(suma(cs, 'ef'))], ['Tarjeta', q(suma(cs, 'tj'))], ['PedidosYa', q(suma(cs, 'py'))], ['Total ventas', q(suma(cs, 'tot'))],
          ['Total facturado FEL', q(suma(cs, 'fel'))], ['Diferencia vs FEL', `${difTotal > 0 ? '+' : ''}${q(difTotal)}`]],
        columnas: [{ titulo: 'Fecha' }, { titulo: 'Sucursal' }, { titulo: 'Turno' }, { titulo: 'Cajero' }, { titulo: 'Efectivo', num: true }, { titulo: 'Tarjeta', num: true },
          { titulo: 'PedidosYa', num: true }, { titulo: 'Total', num: true }, { titulo: 'Facturado FEL', num: true }, { titulo: 'Diferencia FEL', num: true }, { titulo: 'Fuente' }],
        filas: cs.map((c) => [fechaCorta(c.fecha), c.sucursal, turnoTxt(c.turnoId), c.cajero, q(c.ef), q(c.tj), q(c.py), q(c.tot),
          c.ventas.totalFel == null ? 'Sin dato' : q(c.fel), c.dif == null ? '—' : `${c.dif > 0 ? '+' : ''}${q(c.dif)}`, c.ventas.fuente === 'sistema' ? 'Sistema' : 'Cajero']),
        totales: ['Total', '', '', '', q(suma(cs, 'ef')), q(suma(cs, 'tj')), q(suma(cs, 'py')), q(suma(cs, 'tot')), q(suma(cs, 'fel')), `${difTotal > 0 ? '+' : ''}${q(difTotal)}`, ''] };
    } },
  { id: 'diferencias', titulo: 'Faltantes y sobrantes', descripcion: 'Cierres con diferencia entre el efectivo esperado y el contado.',
    periodo: true, sucursal: true,
    extras: [{ key: 'clase', label: 'Diferencia', opciones: () => [['faltante', 'Faltantes'], ['sobrante', 'Sobrantes']] }, { key: 'cajero', label: 'Cajero', opciones: cajerosDe }],
    cargar: (p) => getReporteLiquidacion(p),
    armar: (d, x) => {
      const cs = conCajero(d?.cierres || [], x).filter((c) => c.diferencia != null && Math.abs(c.diferencia) >= 0.005
        && (!x.clase || (x.clase === 'faltante' ? c.diferencia < 0 : c.diferencia > 0)));
      const falt = Math.round(cs.filter((c) => c.diferencia < 0).reduce((s, c) => s - c.diferencia, 0) * 100) / 100;
      const sobr = Math.round(cs.filter((c) => c.diferencia > 0).reduce((s, c) => s + c.diferencia, 0) * 100) / 100;
      return { resumen: [['Cierres con diferencia', String(cs.length)], ['Faltantes', q(falt)], ['Sobrantes', q(sobr)]],
        columnas: [{ titulo: 'Fecha' }, { titulo: 'Sucursal' }, { titulo: 'Turno' }, { titulo: 'Cajero' }, { titulo: 'Esperado', num: true }, { titulo: 'Contado', num: true },
          { titulo: 'Diferencia', num: true }, { titulo: 'Tipo' }],
        filas: cs.map((c) => [fechaCorta(c.fecha), c.sucursal, turnoTxt(c.turnoId), c.cajero, q(c.efectivoEsperado), q(c.efectivoReportado),
          `${c.diferencia > 0 ? '+' : ''}${q(c.diferencia)}`, c.diferencia < 0 ? 'Faltante' : 'Sobrante']),
        totales: ['Total', '', '', '', '', '', `Falt. ${q(falt)} · Sobr. ${q(sobr)}`, ''] };
    } },
  { id: 'liq-pendientes', titulo: 'Liquidaciones pendientes', descripcion: 'Cierres con efectivo pendiente de liquidar.',
    periodo: true, sucursal: true,
    extras: [{ key: 'estado', label: 'Estado', opciones: () => [['Pendiente', 'Pendiente'], ['Parcial', 'Parcial']] }],
    cargar: (p) => getReporteLiquidacion(p),
    armar: (d, x) => {
      const cs = (d?.cierres || []).filter((c) => c.liquidacion.estado !== 'Liquidado' && (!x.estado || c.liquidacion.estado === x.estado))
        .map((c) => ({ ...c, ef: c.liquidacion.efectivo, ap: c.liquidacion.aplicado, pe: c.liquidacion.pendiente }));
      return { resumen: [['Cierres', String(cs.length)], ['Efectivo', q(suma(cs, 'ef'))], ['Aplicado', q(suma(cs, 'ap'))], ['Pendiente', q(suma(cs, 'pe'))]],
        columnas: [{ titulo: 'Fecha' }, { titulo: 'Sucursal' }, { titulo: 'Turno' }, { titulo: 'Cajero' }, { titulo: 'Efectivo', num: true }, { titulo: 'Aplicado', num: true },
          { titulo: 'Pendiente', num: true }, { titulo: 'Estado' }],
        filas: cs.map((c) => [fechaCorta(c.fecha), c.sucursal, turnoTxt(c.turnoId), c.cajero, q(c.ef), q(c.ap), q(c.pe), c.liquidacion.estado]),
        totales: ['Total', '', '', '', q(suma(cs, 'ef')), q(suma(cs, 'ap')), q(suma(cs, 'pe')), ''] };
    } },
  { id: 'resumen-sucursal', titulo: 'Resumen por sucursal', descripcion: 'Ventas, compras, gastos, efectivo y pendientes de cada sucursal.',
    periodo: true, sucursal: true,
    cargar: (p) => getReporteLiquidacion(p),
    armar: (d) => {
      const por = new Map();
      (d?.cierres || []).forEach((c) => {
        const r = por.get(c.sucursal) || { sucursal: c.sucursal, cierres: 0, ventas: 0, compras: 0, gastos: 0, efectivo: 0, pendiente: 0, faltantes: 0 };
        r.cierres += 1; r.ventas += c.ventas.efectivo + c.ventas.tarjeta + c.ventas.pedidosYa; r.compras += c.compras; r.gastos += c.gastos;
        r.efectivo += c.efectivoReportado; r.pendiente += Math.max(0, c.liquidacion.pendiente); r.faltantes += c.diferencia < 0 ? -c.diferencia : 0;
        por.set(c.sucursal, r);
      });
      const filas = [...por.values()];
      return { resumen: [['Ventas', q(suma(filas, 'ventas'))], ['Compras', q(suma(filas, 'compras'))], ['Gastos', q(suma(filas, 'gastos'))], ['Pendiente de liquidar', q(suma(filas, 'pendiente'))]],
        columnas: [{ titulo: 'Sucursal' }, { titulo: 'Cierres', num: true }, { titulo: 'Ventas', num: true }, { titulo: 'Compras', num: true }, { titulo: 'Gastos', num: true },
          { titulo: 'Efectivo contado', num: true }, { titulo: 'Pendiente de liquidar', num: true }, { titulo: 'Faltantes', num: true }],
        filas: filas.map((r) => [r.sucursal, String(r.cierres), q(r.ventas), q(r.compras), q(r.gastos), q(r.efectivo), q(r.pendiente), q(r.faltantes)]),
        totales: ['Total', String(suma(filas, 'cierres')), q(suma(filas, 'ventas')), q(suma(filas, 'compras')), q(suma(filas, 'gastos')), q(suma(filas, 'efectivo')),
          q(suma(filas, 'pendiente')), q(suma(filas, 'faltantes'))] };
    } },
];

function armarBancos(d, soloCreditos = false) {
  const ms = d?.movimientos || [];
  return { resumen: soloCreditos ? [['Créditos', String(ms.length)], ['Total', q(d?.entradas || 0)]]
    : [['Créditos', q(d?.entradas || 0)], ['Débitos', q(d?.salidas || 0)], ['Neto', q((d?.entradas || 0) - (d?.salidas || 0))]],
    columnas: [{ titulo: 'Fecha' }, { titulo: 'Cuenta' }, { titulo: 'Descripción' }, { titulo: 'Sucursal' }, { titulo: 'Origen' },
      ...(soloCreditos ? [] : [{ titulo: 'Débito', num: true }]), { titulo: 'Crédito', num: true }, { titulo: 'Saldo', num: true }],
    filas: ms.map((m) => [fechaCorta(m.fecha), m.cuenta, m.descripcion || m.tipoNombre, m.sucursal || '—', m.origenNombre,
      ...(soloCreditos ? [] : [m.salida ? q(m.salida) : '']), m.entrada ? q(m.entrada) : '', m.saldo == null ? '—' : q(m.saldo)]),
    totales: ['Total', '', '', '', '', ...(soloCreditos ? [] : [q(d?.salidas || 0)]), q(d?.entradas || 0), ''] };
}

/* ---------- Pantalla ---------- */
export default function Reportes() {
  const [sp, setSp] = useSearchParams();
  const def = REPORTES.find((r) => r.id === sp.get('r'));
  const volver = () => setSp({});
  if (!def) {
    return (
      <div className="prov-shell">
        <header className="prov-header"><div><h1>Reportes</h1><p style={{ margin: 0, color: 'var(--ink-muted)' }}>Elige un reporte para consultarlo en pantalla. Luego puedes descargarlo o imprimirlo.</p></div></header>
        <div className="rep-catalogo">
          {REPORTES.map((r) => (
            <button key={r.id} type="button" className="fx-card rep-opcion" onClick={() => setSp({ r: r.id })}>
              <b>{r.titulo}</b><span>{r.descripcion}</span>
            </button>))}
        </div>
      </div>
    );
  }
  const Propio = def.propio;
  return (
    <div className="rep-host">
      <button type="button" className="fx-link rep-volver" onClick={volver}>← Todos los reportes</button>
      {Propio ? <Propio /> : <ReporteGenerico key={def.id} def={def} />}
    </div>
  );
}

function ReporteGenerico({ def }) {
  const { sucursalId, nombreSucursal, me } = useSucursalActiva();
  const per = usePeriodo('mes');
  const [extras, setExtras] = useState(() => Object.fromEntries((def.extras || []).map((e) => [e.key, e.inicial || ''])));
  const [cuentas, setCuentas] = useState([]);
  const [cuenta, setCuenta] = useState({ banco: '', cuentaId: '' });
  const [data, setData] = useState(null);
  const [cargando, setCargando] = useState(true);
  useEffect(() => { if (def.cuentas) getCuentasBanco({}).then(setCuentas).catch(() => setCuentas([])); }, [def.cuentas]);

  // La sucursal sale del selector global del panel lateral ('all' = consolidado de todas).
  const sucParam = sucursalId;
  const servidor = useMemo(() => Object.fromEntries((def.extras || []).filter((e) => e.servidor && extras[e.key]).map((e) => [e.key, extras[e.key]])), [def.extras, extras]);
  const cargar = useCallback(async () => {
    if (!sucursalId) return;
    setCargando(true);
    try {
      setData(await def.cargar({ ...(def.periodo ? { desde: per.desde, hasta: per.hasta } : {}), ...(def.sucursal ? { sucursalId: sucParam } : {}),
        ...(def.cuentas ? cuenta : {}), ...servidor, ...(def.fijos || {}) }));
    } catch (e) { setData(null); Swal.fire('Error', e.message || 'No se pudo cargar el reporte.', 'error'); }
    finally { setCargando(false); }
  }, [def, sucursalId, per.desde, per.hasta, sucParam, cuenta, servidor]);
  useEffect(() => { cargar(); }, [cargar]);

  const armado = data ? def.armar(data, extras) : null;
  const nombreSuc = nombreSucursal;
  const etiquetaExtra = (e) => { const v = extras[e.key]; if (!v) return null; const o = e.opciones?.(data).find((x) => (Array.isArray(x) ? x[0] : x) === v);
    return `${e.label}: ${Array.isArray(o) ? o[1] : v}`; };
  const pdf = (imprimir) => exportReporteTablaPdf({ titulo: def.titulo, sucursal: nombreSuc, ...(def.periodo ? { desde: per.desde, hasta: per.hasta } : {}),
    filtros: [...(def.extras || []).map(etiquetaExtra), cuenta.banco && `Banco: ${cuenta.banco}`,
      cuenta.cuentaId && `Cuenta: ${cuentas.find((c) => c.id === cuenta.cuentaId)?.numero || ''}`].filter(Boolean),
    resumen: armado.resumen, columnas: armado.columnas, filas: armado.filas, totales: armado.totales, generadoPor: me?.username }, { imprimir });

  const camposFiltro = <>
    {def.cuentas && <>
      <label>Banco<select value={cuenta.banco} onChange={(e) => setCuenta({ banco: e.target.value, cuentaId: '' })}><option value="">Todos</option>
        {unicos(cuentas.map((c) => c.banco)).map((b) => <option key={b}>{b}</option>)}</select></label>
      <label>Cuenta<select value={cuenta.cuentaId} onChange={(e) => setCuenta({ ...cuenta, cuentaId: e.target.value })}><option value="">Todas</option>
        {cuentas.filter((c) => !cuenta.banco || c.banco === cuenta.banco).map((c) => <option key={c.id} value={c.id}>{c.numero}{c.nombre ? ` · ${c.nombre}` : ''}</option>)}</select></label>
    </>}
    {(def.extras || []).map((e) => (e.tipo === 'texto'
      ? <label key={e.key}>{e.label}<input type="search" value={extras[e.key]} onChange={(ev) => setExtras({ ...extras, [e.key]: ev.target.value })} placeholder="Todos" /></label>
      : <label key={e.key}>{e.label}<select value={extras[e.key]} onChange={(ev) => setExtras({ ...extras, [e.key]: ev.target.value })}>
          <option value="">Todos</option>{(e.opciones(data) || []).map((o) => { const [v, l] = Array.isArray(o) ? o : [o, o]; return <option key={v} value={v}>{l}</option>; })}
        </select></label>))}
  </>;

  return (
    <div className="prov-shell">
      <header className="prov-header">
        <div><h1>{def.titulo}</h1><p style={{ margin: 0, color: 'var(--ink-muted)' }}>{def.descripcion}{def.sucursal ? ` · ${nombreSuc}` : ''}</p></div>
        <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
          <button type="button" className="fx-btn" disabled={!armado || cargando} onClick={() => pdf(true)}>Imprimir</button>
          <button type="button" className="fx-btn fx-btn--primary" disabled={!armado || cargando} onClick={() => pdf(false)}>Descargar PDF</button>
        </div>
      </header>
      {def.periodo ? <PeriodoFiltro p={per}>{camposFiltro}</PeriodoFiltro> : <div className="prov-filtros">{camposFiltro}</div>}
      {cargando ? <p className="fx-empty">Cargando…</p> : armado && <>
        <div className="fx-grid">{armado.resumen.map(([k, v]) => <div key={k} className="fx-card fx-stat"><span>{k}</span><b>{v}</b></div>)}</div>
        <div className="fx-card">
          {armado.filas.length ? (
            <table className="fx-table fx-table--stack">
              <thead><tr>{armado.columnas.map((c) => <th key={c.titulo} className={c.num ? 'num' : undefined}>{c.titulo}</th>)}</tr></thead>
              <tbody>{armado.filas.map((f, i) => <tr key={i}>{f.map((v, j) => <td key={j} data-label={armado.columnas[j].titulo} className={armado.columnas[j].num ? 'num' : undefined}>{v}</td>)}</tr>)}</tbody>
              {armado.totales && <tfoot><tr>{armado.totales.map((v, j) => <td key={j} className={armado.columnas[j]?.num ? 'num' : undefined}><b>{v}</b></td>)}</tr></tfoot>}
            </table>) : <p className="fx-empty">Sin información con los filtros seleccionados.</p>}
        </div>
      </>}
    </div>
  );
}
