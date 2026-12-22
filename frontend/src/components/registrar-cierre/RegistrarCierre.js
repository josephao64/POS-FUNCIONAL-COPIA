// src/RegistrarCierre.jsx
import React, { useMemo, useState, useEffect } from 'react';
import { useNavigate, useSearchParams } from 'react-router-dom';
import { useMe } from '../../hooks/useMe';
import { useSucursalActiva } from '../../context/SucursalActivaContext';
import {
  getSucursal,
  getCajaEstado,
  listAperturasActivas,
  listTurnos,
  getCierre,
  createCierre,
  updateCierre,
  patchCierreFaltante,
  subirComprobante,
} from '../../services/data';
import Swal from 'sweetalert2';
import 'sweetalert2/dist/sweetalert2.min.css';
import './styles/base.css';
import './styles/layout-tabs.css';
import './styles/efectivo.css';
import './styles/gastos.css';
import './styles/resumen.css';
import './styles/general.css';



import { todayISO } from '../../utils/dates';
import { n, toMoney } from '../../utils/numbers';
import { useSucursales } from '../../hooks/useSucursales';
import { useRegistrarCierreTotals } from '../../hooks/useRegistrarCierreTotals';

import EfectivoGrid from './EfectivoGrid';
import CierreGrid from './CierreGrid';
import GastosList from './GastosList';
import ResumenPanel from './ResumenPanel';

const INIT_GASTO_CATEGORIAS = [
  'Varios',
  'Coca-cola',
  'Servicios',
  'Publicidad',
  'Gas y gasolina',
  'Transporte',
  'Mantenimiento',
];

const emptyArqueoCaja = () => ({ efectivoManual: '' });

const emptyCierreCaja = () => ({
  efectivo: '',
  tarjeta: '',
  pedidosYa: '',
});

const normalizeArqueo = (arr) => {
  const src = Array.isArray(arr) ? arr : [];
  return [{ ...emptyArqueoCaja(), ...(src[0] || {}) }];
};

const TABS = {
  ARQUEO: 'arqueo',
  CIERRE: 'cierre',
  GASTOS: 'gastos',
  RESUMEN: 'resumen',
};

export default function RegistrarCierre() {
  const navigate = useNavigate();
  const [sp] = useSearchParams();
  const editId = sp.get('id') || null;
  const mode = (sp.get('mode') || '').toLowerCase();
  const isViewing = mode === 'view';
  const isEditingExisting = !!editId && mode === 'edit';
  const [originalDoc, setOriginalDoc] = useState(null);

  // Perfil usuario
  const me = useMe();
  const isAdmin = ['admin', 'superadmin'].includes(me.role);
  const { sucursalId: globalSucursalId } = useSucursalActiva();

  const isReadOnlyUI = isViewing || (isEditingExisting && !isAdmin); 

  const [aperturasActivas,setAperturasActivas]=useState([]);
  const [pagosEfectivo,setPagosEfectivo]=useState(0);
  const [depositosTurno,setDepositosTurno]=useState(0);
  // Para el cajero la API no envía salidas ni depósitos: quedan en 0 y no se muestran cálculos.
  useEffect(()=>{if(globalSucursalId)getCajaEstado(globalSucursalId).then(v=>{setPagosEfectivo(v.salidas||0);setDepositosTurno(v.depositos||0)}).catch(()=>{setPagosEfectivo(0);setDepositosTurno(0)})},[globalSucursalId]);
  const [turnos,setTurnos]=useState([]);
  const [aperturaLoaded,setAperturaLoaded]=useState(false);
  const [aperturaId,setAperturaId]=useState('');
  useEffect(()=>{let active=true;Promise.all([listAperturasActivas(),listTurnos()]).then(([a,t])=>{
    if(!active)return;setAperturasActivas(a);setTurnos(t);
  }).catch(e=>console.error(e)).finally(()=>{if(active)setAperturaLoaded(true)});return()=>{active=false}},[]);
  const aperturasSucursal=useMemo(()=>aperturasActivas.filter(a=>a.sucursalId===globalSucursalId),[aperturasActivas,globalSucursalId]);
  useEffect(()=>{if(!editId)setAperturaId(aperturasSucursal[0]?.id||'')},[editId,aperturasSucursal]);
  const aperturaActiva=aperturasSucursal.find(a=>a.id===aperturaId)||null;
  const turnoNombre=id=>turnos.find(t=>t.id===id)?.nombre||id||'Sin turno / Histórico';

  // Sucursales
  const sucursales = useSucursales();

  const sucursalesVisibles = useMemo(() => {
    if (!me.loaded) return [];
    return isAdmin ? sucursales : sucursales.filter((s) => s.id === me.sucursalId);
  }, [sucursales, me, isAdmin]);

  const [activeSucursalId, setActiveSucursalId] = useState(null);
  const [activeSucursalDoc, setActiveSucursalDoc] = useState(null);

  useEffect(() => {
    if (!me.loaded || !sucursalesVisibles.length) return;
    if (!editId) setActiveSucursalId(globalSucursalId || null);
  }, [me.loaded, sucursalesVisibles, editId, globalSucursalId]);

  useEffect(() => {
    (async () => {
      if (!activeSucursalId) { setActiveSucursalDoc(null); return; }
      try {
        const suc = await getSucursal(activeSucursalId);
        setActiveSucursalDoc(suc ? { id: suc.id, ...suc } : null);
      } catch (e) {
        console.error('No se pudo leer la sucursal activa:', e);
        setActiveSucursalDoc(null);
      }
    })();
  }, [activeSucursalId]);


  // 👇 NUEVO: función para dejar el form limpio
  const resetForm = React.useCallback(() => {
    setOriginalDoc(null);
    setFecha(todayISO());
    setArqueo([emptyArqueoCaja()]);
    setCierre([emptyCierreCaja()]);
    setGastos([{
      categoria: INIT_GASTO_CATEGORIAS[0],
      descripcion: '',
      cantidad: '',
      ref: '',
      locked: false,
      fileUrl: '',
      fileBlob: null,
      filePreview: '',
      fileMime: '',
      fileName: '',
    }]);
    setCategorias(INIT_GASTO_CATEGORIAS);
    setComentario('');
    setFaltantePagado(0);
    // Nota: NO tocamos activeSucursalId para respetar la selección visible
  }, []);

  const [fecha, setFecha] = useState(todayISO());
  useEffect(()=>{if(!editId && aperturaActiva){setFecha(aperturaActiva.fecha);setActiveSucursalId(aperturaActiva.sucursalId)}},[editId,aperturaActiva]);

  const [arqueo, setArqueo] = useState([emptyArqueoCaja()]);
  const [cierre, setCierre] = useState([emptyCierreCaja()]);
  const [categorias, setCategorias] = useState(INIT_GASTO_CATEGORIAS);
  const [gastos, setGastos] = useState([
    {
      categoria: INIT_GASTO_CATEGORIAS[0],
      descripcion: '',
      cantidad: '',
      ref: '',
      locked: false,
      fileUrl: '',
      fileBlob: null,
      filePreview: '',
      fileMime: '',
      fileName: '',
    },
  ]);
  const [comentario, setComentario] = useState('');
  const [faltantePagado, setFaltantePagado] = useState(0);

  useEffect(() => {
    if (!editId) return;
    (async () => {
      try {
        const d = await getCierre(editId);
        if (!d) return;
        setOriginalDoc(d);

        setActiveSucursalId(d.sucursalId || null);
        setFecha(d.fecha || todayISO());

        const arqNorm = normalizeArqueo(d.arqueo);
        setArqueo(arqNorm);

        setCierre(Array.isArray(d.cierre) && d.cierre.length ? d.cierre : [emptyCierreCaja()]);

        setGastos(Array.isArray(d.gastos) ? d.gastos : []);
        setCategorias(Array.isArray(d.categorias) && d.categorias.length ? d.categorias : INIT_GASTO_CATEGORIAS);

        setComentario(d.comentario || '');
        setFaltantePagado(n(d.faltantePagado));

      } catch (e) {
        console.error(e);
      }
    })();
  }, [editId]);

  // si no hay editId (ruta /RegistrarCierre), limpia el formulario
  useEffect(() => {
    if (!editId) resetForm();
  }, [editId, mode, resetForm]);

  const [busy, setBusy] = useState(false);


  const activeFromHook = useMemo(
    () => sucursales.find((s) => s.id === activeSucursalId) || null,
    [sucursales, activeSucursalId]
  );

  const { totals, flags } = useRegistrarCierreTotals({
    arqueo,
    cierre,
    gastos,
    efectivoInicial: aperturaActiva?.efectivoInicial ?? originalDoc?.efectivoInicial ?? 0,
    pagosEfectivo: editId ? Number(originalDoc?.totales?.pagosEfectivo||0) : pagosEfectivo,
    depositosTurno: editId ? Number(originalDoc?.totales?.depositosTurno||0) : depositosTurno,
    faltantePagado,
  });
  const { faltanteEfectivo } = totals;

  const setArq = (idx, field, value) => {
    if (isReadOnlyUI) return;
    setArqueo((prev) => {
      const copy = prev.map((c) => ({ ...c }));
      copy[idx][field] = value;
      return copy;
    });
  };

  const setCier = (idx, field, value) => {
    if (isReadOnlyUI) return;
    setCierre((prev) => {
      const copy = prev.map((c) => ({ ...c }));
      copy[idx][field] = value;
      return copy;
    });
  };

  const addGasto = () => {
    if (isReadOnlyUI) return;
    setGastos((g) => {
      const prevLocked = g.map((item) => ({ ...item, locked: true }));
      const nuevo = {
        categoria: categorias[0] || '',
        descripcion: '',
        cantidad: '',
        ref: '',
        locked: false,
        fileUrl: '',
        fileBlob: null,
        filePreview: '',
        fileMime: '',
        fileName: '',
      };
      return [...prevLocked, nuevo];
    });
  };

  const setGasto = (i, field, val) => {
    if (isReadOnlyUI) return;
    setGastos((prev) => {
      const c = [...prev];
      c[i] = { ...c[i], [field]: val };
      return c;
    });
  };

  const removeGasto = (i) => {
    if (isReadOnlyUI) return;
    setGastos((prev) => prev.filter((_, idx) => idx !== i));
  };


  const handlePagarFaltante = async () => {
    if (!isAdmin) {
      return Swal.fire('Solo administradores', 'No puedes pagar faltante.', 'info');
    }
    if (isViewing) {
      return Swal.fire('Solo lectura', 'No puedes pagar faltante en modo ver.', 'info');
    }
    if (faltanteEfectivo <= 0) return;

    const { isConfirmed } = await Swal.fire({
      title: 'Pagar faltante',
      text: `Se sumará ${Number(faltanteEfectivo).toFixed(2)} al depósito.`,
      icon: 'question',
      showCancelButton: true,
      confirmButtonText: 'Sí, pagar',
      cancelButtonText: 'Cancelar',
    });
    if (!isConfirmed) return;

    // 1) Actualiza estado local para que el admin lo vea de inmediato
    const nuevoFaltantePagado = faltanteEfectivo;
    setFaltantePagado(nuevoFaltantePagado);

    
    // 2) Si es un cuadre EXISTENTE, persistimos de una vez en Firestore
    if (isEditingExisting && editId) {
      try {

        // El servidor recalcula totales.totalGeneral y el KPI de la sucursal
        await patchCierreFaltante(editId, nuevoFaltantePagado);

        await Swal.fire({
          icon: 'success',
          title: 'Faltante pagado',
          text: `Se agregó Q ${nuevoFaltantePagado.toFixed(2)} al total a depositar y se guardó en el cuadre.`,
          timer: 1500,
          showConfirmButton: false,
        });
      } catch (e) {
        console.error(e);
        await Swal.fire('Error', e.message || 'No se pudo guardar el faltante pagado.', 'error');
      }
    } else {
      // Si es un cuadre NUEVO (sin editId), se guardará al presionar "Guardar"
      await Swal.fire({
        icon: 'success',
        title: 'Faltante pagado',
        text: `Se agregará Q ${nuevoFaltantePagado.toFixed(2)} cuando guardes el cuadre.`,
        timer: 1400,
        showConfirmButton: false,
      });
    }
  };


  const validate = () => {
    const activeId = activeSucursalDoc?.id ?? activeFromHook?.id;

    if (!activeId) {
      Swal.fire('Sucursal', 'Selecciona una sucursal.', 'warning');
      return false;
    }
    if (!isAdmin && me.loaded && me.sucursalId && activeId !== me.sucursalId) {
      Swal.fire('Permisos', 'Solo puedes registrar en tu sucursal asignada.', 'warning');
      return false;
    }
    if (!fecha) {
      Swal.fire('Fecha', 'Selecciona una fecha válida.', 'warning');
      return false;
    }
    const efectivoManual = String(arqueo?.[0]?.efectivoManual ?? '').trim();
    if (!/^\d+(?:\.\d{1,2})?$/.test(efectivoManual) || !Number.isFinite(Number(efectivoManual))) {
      Swal.fire('Total de efectivo', 'Ingresa un monto válido, sin negativos y con máximo dos decimales.', 'warning');
      setActiveTab(TABS.ARQUEO);
      return false;
    }
    // Cierre de sistema: el cajero lo registra al cerrar su turno (efectivo obligatorio, aunque sea 0).
    const ventas = cierre?.[0] || {};
    const montoValido = (v) => v === '' || v == null || /^\d+(?:\.\d{1,2})?$/.test(String(v).trim());
    if (!isEditingExisting && String(ventas.efectivo ?? '').trim() === '') {
      Swal.fire('Cierre de sistema', 'Ingresa las ventas en efectivo del cierre de sistema (escribe 0 si no hubo).', 'warning');
      setActiveTab(TABS.CIERRE);
      return false;
    }
    if (!['efectivo', 'tarjeta', 'pedidosYa'].every((k) => montoValido(ventas[k]))) {
      Swal.fire('Cierre de sistema', 'Revisa los montos: sin negativos y con máximo dos decimales.', 'warning');
      setActiveTab(TABS.CIERRE);
      return false;
    }
    return true;
  };

  const onSave = async () => {
    if (busy || isViewing) return;
    if (!validate()) return;

    setBusy(true);
    try {
      const sucId = activeSucursalDoc?.id ?? activeFromHook?.id;

      if (!isEditingExisting && !aperturaActiva) throw new Error('Debe realizar la apertura de turno antes de registrar el cuadre.');

      // === Subir adjuntos de gastos (si hay) ===
      const gastosListos = await Promise.all(
        (gastos || []).map(async (g, i) => {
          const { fileBlob, filePreview, ...rest } = g;
          if (fileBlob) {
            // nombre seguro (evita caracteres que rompen rutas)
            const safeName = (g.fileName || fileBlob.name || `gasto_${i}`)
              .replace(/[^\w.-]+/g, '_'); // <- OJO al rango
            const url = await subirComprobante(fileBlob, safeName, g.fileMime);
            return {
              ...rest,
              fileUrl: url,
              fileName: safeName,
              fileMime: g.fileMime || fileBlob.type || '',
            };
          }
          // si no hay blob nuevo (edición), conserva lo existente
          return {
            ...rest,
            fileUrl: g.fileUrl || '',
            fileName: g.fileName || '',
            fileMime: g.fileMime || '',
          };
        })
      );

      // 👉 BASE PARA EL KPI: total del cuadre (totalGeneral)
      const kpiBase = Number(totals?.totalGeneral ?? 0);

      const payloadBase = {
        fecha,
        sucursalId: sucId,
        aperturaId: aperturaActiva?.id,
        arqueo,
        cierre,
        gastos: gastosListos,
        comentario,
        categorias,
        faltantePagado: isAdmin ? faltantePagado : 0,
        kpiDepositosAtSave: isAdmin ? kpiBase : 0,
        extras: {},
        totales: isAdmin ? { ...totals } : {},
      };


      if (isEditingExisting) {
        // El servidor calcula la caja y guarda el cuadre en una transacción
        await updateCierre(editId, payloadBase);
        await Swal.fire({ icon: 'success', title: 'Actualizado', text: 'El cuadre se actualizó correctamente.', timer: 1600, showConfirmButton: false });
      } else {
        await createCierre(payloadBase);
        // Sin resultados (faltante/sobrante/esperado): esos los revisa Administración en el historial.
        await Swal.fire({ icon: 'success', title: 'Cuadre registrado correctamente.', timer: 1600, showConfirmButton: false });
      }
      navigate('/Finanzas/HistorialCuadres');
    } catch (err) {
      console.error(err);
      Swal.fire('Error', err.message || 'No se pudo guardar.', 'error');
    } finally {
      setBusy(false);
    }
  };

  const [activeTab, setActiveTab] = useState(TABS.ARQUEO);

  const hideAdminButtonsCss = !isAdmin ? `
    .hide-cats .rc-card-hd > .rc-btn.rc-btn-outline:last-child { display: none !important; }
    .hide-pay  .rc-res-item .rc-btn.rc-btn-primary { display: none !important; }
  ` : '';

  if (!me.loaded) {
    return (
      <div className="rc-shell">
        <div className="rc-header"><h1>Registrar cuadre</h1></div>
        <div className="rc-tab-empty">Cargando permisos…</div>
      </div>
    );
  }

  if (!editId && aperturaLoaded && !aperturasSucursal.length) return <div className="rc-shell"><div className="rc-card"><h2>Debe realizar la apertura de turno antes de registrar el cuadre.</h2><button className="rc-btn rc-btn-accent" onClick={()=>navigate('/Finanzas/AperturaTurno')}>Realizar apertura</button></div></div>;

  const contextoTurno = editId ? null : aperturaActiva;
  const efectivoInicialTurno = contextoTurno?.efectivoInicial ?? originalDoc?.efectivoInicial;
  const ingresoRegistrado = cierre[0]?.efectivo !== '' && cierre[0]?.efectivo != null;
  const efectivoEsperadoTurno = ingresoRegistrado ? totals.efectivoEsperado : null;
  const diferenciaTurno = efectivoEsperadoTurno === null ? null : totals.diferenciaCaja;
  const estadoDiferencia = diferenciaTurno === null ? 'Pendiente' : Math.abs(diferenciaTurno) < 0.005 ? 'Cuadre correcto' : diferenciaTurno > 0 ? 'Sobrante' : 'Faltante';

  return (
    <div className="rc-shell">
      {hideAdminButtonsCss && <style>{hideAdminButtonsCss}</style>}

      {(contextoTurno || originalDoc) && <div className="rc-card rc-turno-contexto"><strong>{contextoTurno?'Turno abierto':'Cuadre registrado'}</strong>{/* La sucursal activa ya está en el menú lateral; solo se muestra si este cuadre es de otra. */}{originalDoc && originalDoc.sucursalId!==globalSucursalId && <span>Sucursal: {activeSucursalDoc?.nombre||activeFromHook?.nombre||'—'}</span>}<span>Fecha: {fecha}</span><span>Turno: {turnoNombre(contextoTurno?.turnoId||originalDoc?.turnoId)}</span><span>Usuario: {contextoTurno?.username||originalDoc?.username||'—'}</span><span>Apertura: {contextoTurno?.inicioAt||originalDoc?.inicioAt ? new Date(contextoTurno?.inicioAt||originalDoc?.inicioAt).toLocaleString('es-GT') : '—'}</span><span>Efectivo inicial: {efectivoInicialTurno != null ? toMoney(efectivoInicialTurno) : '—'}</span></div>}
      {!editId && aperturasSucursal.length>1 && <label className="rc-apertura-select">Turno activo<select value={aperturaId} onChange={e=>{resetForm();setAperturaId(e.target.value)}}>{aperturasSucursal.map(a=><option key={a.id} value={a.id}>{a.fecha} · {turnoNombre(a.turnoId)} · {a.username}</option>)}</select></label>}
      <div className="rc-header">
        <div className="rc-header-left">
          <h1>Registrar cuadre {isEditingExisting ? '(editando)' : isViewing ? '(viendo)' : ''}</h1>

          <div className="rc-date" style={{ display: 'grid', gap: 8, gridTemplateColumns: '1fr 1fr', alignItems: 'end' }}>
            <div style={{ display: 'flex', flexDirection: 'column', gap: 4 }}>
              <label htmlFor="rc-fecha">Fecha</label>
              <input
                id="rc-fecha"
                type="date"
                value={fecha}
                onChange={(e) => setFecha(e.target.value)}
                disabled={isReadOnlyUI || !editId}
                readOnly={isReadOnlyUI || !editId}
              />
            </div>

            <div className="rc-tabs-actions" style={{ gridColumn: '1 / -1', display: 'flex', gap: 8, flexWrap: 'wrap', marginTop: 8 }}>
              {!isReadOnlyUI && (
                <button
                  type="button"
                  className="rc-btn rc-btn-accent"
                  onClick={onSave}
                  disabled={busy}
                  title={isEditingExisting ? 'Actualizar cuadre' : 'Cerrar turno y guardar cuadre'}
                >
                  {busy ? 'Guardando…' : isEditingExisting ? 'Actualizar' : 'Cerrar turno'}
                </button>
              )}
            </div>
          </div>
        </div>
      </div>

      <div className="rc-tabs-row rc-tabs-attached">
        <div className="rc-tabs rc-tabs-browser" role="tablist" aria-label="Secciones">
          <button className={`rc-tab ${activeTab === TABS.ARQUEO ? 'active' : ''}`} onClick={() => setActiveTab(TABS.ARQUEO)} type="button" role="tab" aria-selected={activeTab === TABS.ARQUEO}>Efectivo</button>

          <button
            className={`rc-tab ${activeTab === TABS.CIERRE ? 'active' : ''}`}
            onClick={() => setActiveTab(TABS.CIERRE)}
            type="button"
            role="tab"
            aria-selected={activeTab === TABS.CIERRE}
          >
            Cierre de sistema
          </button>

          <button className={`rc-tab ${activeTab === TABS.GASTOS ? 'active' : ''}`} onClick={() => setActiveTab(TABS.GASTOS)} type="button" role="tab" aria-selected={activeTab === TABS.GASTOS}>Gastos</button>

          <button className={`rc-tab ${activeTab === TABS.RESUMEN ? 'active' : ''}`} onClick={() => setActiveTab(TABS.RESUMEN)} type="button" role="tab" aria-selected={activeTab === TABS.RESUMEN}>Resumen</button>
        </div>
      </div>

      {activeTab === TABS.ARQUEO && (
        <div className="rc-grid">
          <EfectivoGrid
            arqueo={arqueo}
            setArq={setArq}
            readOnly={isReadOnlyUI}
          />
        </div>
      )}

      {activeTab === TABS.CIERRE && (
        <div className="rc-grid">
          <CierreGrid cierre={cierre} setCier={setCier} readOnly={isReadOnlyUI} />
        </div>
      )}

      {activeTab === TABS.GASTOS && (
        <div className="rc-grid rc-grid-bottom">
          <GastosList
            gastos={gastos}
            categorias={categorias}
            setGasto={setGasto}
            addGasto={addGasto}
            removeGasto={removeGasto}
            readOnly={isReadOnlyUI}
            isAdmin={isAdmin} 
          />
        </div>
      )}

      {activeTab === TABS.RESUMEN && (
        <>
          <div className={isAdmin ? '' : 'hide-pay'}>
            <ResumenPanel
              totals={totals || {}}
              flags={flags || {}}
              onPagarFaltante={isAdmin ? handlePagarFaltante : undefined}
              faltantePagado={faltantePagado}
              isAdmin={isAdmin}
              ingresosRegistrados={ingresoRegistrado}
            />
          </div>

          {isAdmin && efectivoInicialTurno != null && <section className="rc-card rc-diferencia-caja"><h3>Control del efectivo del turno</h3><p>Efectivo inicial + ventas en efectivo − gastos − pagos en efectivo − depósitos del turno</p>{ingresoRegistrado ? <><div>Efectivo esperado: <b>{toMoney(efectivoEsperadoTurno)}</b></div><div>{estadoDiferencia}: <b>{toMoney(Math.abs(diferenciaTurno))}</b></div></> : <div>El efectivo esperado quedará pendiente hasta que Administración registre el ingreso en efectivo del sistema.</div>}</section>}
          {isAdmin && (
            <section className="rc-card">
              <h3>Comentario</h3>
              <div className="rc-comentario">
                <textarea
                  id="rc-comentario"
                  value={comentario}
                  onChange={(e) => setComentario(e.target.value)}
                  placeholder="Agrega un comentario"
                  rows={3}
                  disabled={isViewing}
                  readOnly={isViewing}
                />
              </div>
            </section>
          )}
        </>
      )}
      
    </div>
  );
}