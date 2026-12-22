// src/components/registrar-pagos/RegistrarPagos.jsx
import React, { useEffect, useMemo, useState } from 'react';
import { useMe } from '../../hooks/useMe';
import { useSucursalActiva } from '../../context/SucursalActivaContext';
import {
  listSucursales, getCajaEstado, getPago, createPago, updatePago, subirComprobante,
} from '../../services/data';
import { useSearchParams, useNavigate } from 'react-router-dom';
import './RegistrarPagos.css';

import Swal from 'sweetalert2';
import 'sweetalert2/dist/sweetalert2.min.css';

import { todayISO as getTodayISO } from '../../utils/dates';
import CategoriasModal from '../registrar-cierre/CategoriasModal';
import AttachmentViewerModal from '../registrar-cierre/AttachmentViewerModal';

/* Iconos */
const ICONS = {
  attach: '/img/camara.png',
  view: '/img/img.png',
  money: '/img/billetes-de-banco.png',
  pago: '/img/pago-en-efectivo.png',
  guardar: '/img/manana.png',
};

/* ===========================
   Constantes / helpers módulo
   =========================== */
const INIT_CATS = [
  'Varios', 'Servicios', 'Transporte', 'Publicidad', 'Mantenimiento'
];

const money = (v) =>
  new Intl.NumberFormat('es-GT', { style: 'currency', currency: 'GTQ', maximumFractionDigits: 2 })
    .format(Number(v) || 0);

const okTypes = ['image/png', 'image/jpeg', 'image/jpg', 'image/webp', 'application/pdf'];
const n = (v) => {
  const x = typeof v === 'number' ? v : parseFloat(v || 0);
  return Number.isFinite(x) ? x : 0;
};

/* ===========================
   Componente
   =========================== */
export default function RegistrarPagos() {
  const [sp] = useSearchParams();
  const navigate = useNavigate();
  const editId = sp.get('id') || null;
  const mode = (sp.get('mode') || '').toLowerCase();
  const isViewing = mode === 'view';
  const isEditingExisting = !!editId && mode === 'edit';

  const me = useMe();

  // sucursales
  const [sucursales, setSucursales] = useState([]);
  const { sucursalId: globalSucursalId } = useSucursalActiva();
  const [activeSucursalId, setActiveSucursalId] = useState(null);
  useEffect(() => { if (globalSucursalId) getCajaEstado(globalSucursalId).then(setCajaEstado).catch(()=>setCajaEstado(null)); }, [globalSucursalId]);
  useEffect(() => { if (!editId) setActiveSucursalId(globalSucursalId || null); }, [editId, globalSucursalId]);

  // fecha (por día)
  const [fecha, setFecha] = useState(getTodayISO());

  // Dinero para depósitos
  const [kpiDepositosBySuc, setKpiDepositosBySuc] = useState({}); // { [id]: number }
  const [cajaEstado, setCajaEstado] = useState(null);

  // categorías
  const [categorias, setCategorias] = useState(INIT_CATS);
  const [showCatModal, setShowCatModal] = useState(false);

  // pagos por sucursal (estado local)
  // Pagos por sucursal
  const [pagosMap, setPagosMap] = useState({});

  // visor
  const [viewer, setViewer] = useState({ open:false, url:'', mime:'', name:'', rowIndex:-1 });

  // Para deltas al editar y snapshots
  const [originalDoc, setOriginalDoc] = useState(null);

  /* ===========
     resetForm
     =========== */
  const resetForm = React.useCallback(() => {
    setOriginalDoc(null);
    setFecha(getTodayISO());
    setCategorias(INIT_CATS);

    // Construir mapa inicial con una fila vacía por sucursal visible
    setPagosMap(() => {
      const m = {};
      (sucursales || []).forEach((s) => {
        m[s.id] = {
          items: [{
            descripcion: '',
            monto: '',
            ref: '',
            categoria: (INIT_CATS[0] || 'Varios'),
            fileBlob: null,
            fileUrl: '',
            fileName: '',
            fileMime: '',
            filePreview: '',
            locked: false,
          }],
        };
      });
      return m;
    });

    setShowCatModal(false);
    setViewer({ open: false, url: '', mime: '', name: '' });
    // Nota: NO tocamos activeSucursalId para respetar la selección actual (si ya existe)
  }, [sucursales]);

  // Resetea si entras a /RegistrarPagos (sin id)
  useEffect(() => {
    if (!editId) resetForm();
  }, [editId, mode, resetForm]);

  /* ===========================
     Sucursales y depósitos
     =========================== */
  useEffect(() => {
    if (!me.loaded) return;
    let cancelled = false;

    listSucursales().then((rows) => {
      if (cancelled) return;
      // 1) Mapeo de sucursales
      const arr = rows.map((s0) => ({ ...s0, nombre: s0.nombre || s0.id, ubicacion: s0.ubicacion || '' }));
      setSucursales(arr);


      const kpi={};arr.forEach(s0=>{kpi[s0.id]=Number(s0.kpiDepositos||0)});
      setKpiDepositosBySuc(kpi);
    }).catch((err) => console.error('sucursales:', err));

    return () => { cancelled = true; };
  }, [
    me.loaded,
    editId,
    isViewing,
    originalDoc?.sucursalId,
    originalDoc?.kpiDepositosAtSave,
    originalDoc?.sobranteParaManana,
  ]);

  /* ===========================
     Inicializa slots en pagosMap al cargar sucursales
     =========================== */
  useEffect(() => {
    if (!sucursales.length) return;
    setPagosMap((prev) => {
      const copy = { ...prev };
      sucursales.forEach(s => {
        if (!copy[s.id]) {
          copy[s.id] = {
            items: [
              { descripcion:'', monto:'', ref:'', categoria: INIT_CATS[0] || 'Varios',
                fileBlob:null, fileUrl:'', fileName:'', fileMime:'', filePreview:'', locked:false }
            ],
            };
        }
      });
      return copy;
    });
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [sucursales.length]);

  /* ===========================
     Precarga desde HistorialPagos (view/edit)
     =========================== */
  useEffect(() => {
    if (!editId) return;
    (async () => {
      try {
        const d = await getPago(editId).catch(() => null);
        if (!d) {
          await Swal.fire('No encontrado', 'El registro de pagos no existe.', 'warning');
          return;
        }
        setOriginalDoc({ id: editId, ...d });

        // Fijar sucursal y fecha del documento
        setActiveSucursalId(d.sucursalId || null);
        setFecha(d.fecha || getTodayISO());

        // Asegurar slot y cargar items del doc
        setPagosMap(prev => {
          const copy = { ...prev };
          if (!copy[d.sucursalId]) {
            copy[d.sucursalId] = { items: [] };
          }
          copy[d.sucursalId].items = (Array.isArray(d.items) ? d.items : []).map(it => ({
            descripcion: it.descripcion || '',
            monto: n(it.monto),
            ref: it.ref || '',
            categoria: it.categoria || 'Varios',
            fileUrl: it.fileUrl || '',
            fileName: it.fileName || '',
            fileMime: it.fileMime || '',
            fileBlob: null,
            filePreview: '',
            locked: false,
          }));
          return copy;
        });

      } catch (e) {
        console.error(e);
        Swal.fire('Error', e?.message || 'No se pudo cargar el registro.', 'error');
      }
    })();
  }, [editId]);

  /* ===========================
     Limpia previews al desmontar / cambiar
     =========================== */
  useEffect(() => {
    return () => {
      Object.values(pagosMap).forEach(suc => {
        (suc?.items || []).forEach(it => {
          if (it?.filePreview) {
            try { URL.revokeObjectURL(it.filePreview); } catch {}
          }
        });
      });
    };
  }, [pagosMap]);

  /* ===========================
     Derivados
     =========================== */
  const active = activeSucursalId;
  const state = pagosMap[active] || { items:[] };
  const readOnly = isViewing;

  const totalUtilizado = useMemo(
    () =>
      (state.items || []).reduce(
        (sum, it) => sum + (parseFloat(it.monto || 0) || 0),
        0
      ),
    [state.items]
  );

  if (!me.loaded) {
    return <div className="rc-tab-empty">Cargando permisos…</div>;
  }
  /* ===========================
     Totales
     =========================== */
  const kpiDepositos = (() => {
    if (!active) return 0;
    const live = Number(kpiDepositosBySuc[active] || 0);
    const isSameSucursal = originalDoc?.sucursalId === active;

    if ((isViewing || isEditingExisting) && isSameSucursal) {
      const snap = Number(
        originalDoc?.kpiDepositosAtSave ?? originalDoc?.sobranteParaManana ?? 0
      );
      return Number.isFinite(snap) ? snap : live;
    }
    return live;
  })();

  const sobranteFinal = Math.max(0,kpiDepositos-totalUtilizado);

  /* ===========================
     Visor adjuntos (¡REINSERTADO!)
     =========================== */
  const openViewer = ({ url, mime, name, rowIndex }) =>
    setViewer({ open: true, url, mime: mime || '', name: name || '', rowIndex });

  const closeViewer = () =>
    setViewer({ open: false, url: '', mime: '', name: '', rowIndex: -1 });

  const handleModalChange = () => {
    if (readOnly) return;
    if (viewer.rowIndex < 0) return;
    handlePickFile(viewer.rowIndex);
  };

  const handleModalRemove = () => {
    if (readOnly) return;
    if (viewer.rowIndex < 0) return;
    clearFile(viewer.rowIndex);
    closeViewer();
  };

  /* ===========================
     Archivos
     =========================== */
  const setRow = (i, field, val) => {
    if (readOnly) return;
    setPagosMap(prev => {
      const m = { ...prev };
      const arr = [...(m[active]?.items || [])];
      arr[i] = { ...arr[i], [field]: val };
      m[active] = { ...(m[active]||{}), items: arr };
      return m;
    });
  };

  const addRow = () => {
    if (readOnly) return;
    setPagosMap(prev => {
      const m = { ...prev };
      const arr = [...(m[active]?.items || [])].map(x => ({ ...x, locked:true }));
      arr.push({
        descripcion:'', monto:'', ref:'', categoria: INIT_CATS[0] || 'Varios',
        fileBlob:null, filePreview:'', fileUrl:'', fileName:'', fileMime:'', locked:false
      });
      m[active] = { ...(m[active]||{}), items: arr };
      return m;
    });
  };

  const removeRow = (i) => {
    if (readOnly) return;
    setPagosMap(prev => {
      const m = { ...prev };
      const arr = [...(m[active]?.items || [])];
      arr.splice(i,1);
      m[active] = { ...(m[active]||{}), items: arr };
      return m;
    });
  };

  const handlePickFile = (i) => {
    if (readOnly) return;
    const el = document.getElementById(`pago-file-${active}-${i}`);
    if (el) el.click();
  };

  const handleFileChange = (i, e) => {
    if (readOnly) return;
    const file = e.target?.files?.[0];
    if (!file) return;

    if (!okTypes.includes(file.type)) {
      Swal.fire('Formato no permitido', 'Solo PNG, JPG o PDF', 'warning');
      e.target.value = '';
      return;
    }
    if (file.size > 8 * 1024 * 1024) {
      Swal.fire('Archivo muy grande', 'Máximo 8MB', 'warning');
      e.target.value = '';
      return;
    }

    try {
      const prev = (pagosMap[active]?.items || [])[i]?.filePreview;
      if (prev) URL.revokeObjectURL(prev);
    } catch {}

    const preview = URL.createObjectURL(file);

    setRow(i, 'fileBlob', file);
    setRow(i, 'filePreview', preview);
    setRow(i, 'fileName', file.name);
    setRow(i, 'fileMime', file.type);
    setRow(i, 'fileUrl', '');
  };

  const clearFile = (i) => {
    const item = (pagosMap[active]?.items || [])[i];
    if (item?.filePreview) {
      try { URL.revokeObjectURL(item.filePreview); } catch {}
    }
    setRow(i, 'fileBlob', null);
    setRow(i, 'filePreview', '');
    setRow(i, 'fileMime', '');
    setRow(i, 'fileName', '');
    setRow(i, 'fileUrl', '');
  };

  /* ===========================
     Guardar
     =========================== */
  const onSave = async () => {
    try {
      if (!active) return Swal.fire('Sucursal', 'Selecciona una sucursal', 'warning');
      if (!fecha) return Swal.fire('Fecha', 'Selecciona una fecha', 'warning');
      if (!editId && !cajaEstado?.aperturaId) return Swal.fire('Turno cerrado', 'Debe abrir el turno antes de registrar pagos.', 'warning');

      const items = state.items || [];
      if (!items.length) return Swal.fire('Pagos', 'Agrega al menos un pago', 'warning');

      const ready = await Promise.all(items.map(async (r, i) => {
        const { fileBlob, filePreview, ...rest } = r;
        if (fileBlob) {
          const safe = (r.fileName || fileBlob.name || `pago_${i}`).replace(/[^\w.-]+/g, '_');
          const url = await subirComprobante(fileBlob, safe, r.fileMime);
          return { ...rest, fileUrl: url, fileName: safe, fileMime: (r.fileMime || fileBlob.type || '') };
        }
        return { ...rest };
      }));

      const totalUtilizadoCalc = ready.reduce((s, it) => s + n(it.monto), 0);
      const sobranteParaManana=Math.max(0,kpiDepositos-totalUtilizadoCalc);
      const pagoBody={sucursalId:active,aperturaId:originalDoc?.aperturaId||cajaEstado?.aperturaId,
        items:ready,totalUtilizado:totalUtilizadoCalc,sobranteParaManana};
      if(!pagoBody.aperturaId)throw new Error('Debe abrir el turno antes de registrar pagos.');

      // El servidor guarda la salida en la caja del turno
      if (isEditingExisting) {
        await updatePago(editId, pagoBody);
        await Swal.fire({ icon: 'success', title: 'Actualizado', text: 'Los pagos se guardaron correctamente.' });
        navigate('/Finanzas/HistorialPagos');
      } else {
        await createPago(pagoBody);
        await Swal.fire({ icon: 'success', title: 'Pagos guardados', timer: 1200, showConfirmButton: false });
        navigate('/Finanzas/HistorialPagos');
      }
    } catch (e) {
      console.error(e);
      Swal.fire('Error', e.message || 'No se pudo guardar.', 'error');
    }
  };

  /* ===========================
     Render
     =========================== */
  const headerSuffix = isEditingExisting ? '(editando)' : isViewing ? '(viendo)' : '';

  return (
    <div className="rc-shell registrar-pagos">
      <div className="rc-header">
        <div className="rc-header-left">
          <h1>
            Registrar Pagos {headerSuffix && <span>{headerSuffix}</span>}
          </h1>
          <div className="rc-date" style={{ display:'grid', gap:8, gridTemplateColumns:'1fr 1fr', alignItems:'end' }}>
            {/* FECHA */}
            <div style={{ display:'flex', flexDirection:'column', gap:4 }}>
              <label>Fecha</label>
              <input
                type="date"
                value={fecha}
                onChange={(e)=>setFecha(e.target.value)}
                disabled={isViewing}
                readOnly={isViewing}
              />
            </div>

            {/* Acciones */}
            <div className="rc-tabs-actions" style={{ gridColumn:'1 / -1', display:'flex', gap:8, flexWrap:'wrap', marginTop:8 }}>
              {!isViewing && (
                <button type="button" className="rc-btn rc-btn-accent" onClick={onSave}>
                  {isEditingExisting ? 'Actualizar pagos' : 'Guardar pagos'}
                </button>
              )}
            </div>

            {/* KPI compacto */}
            <section className="rc-card" style={{ marginTop: 8 }}>
              <div className="rc-card-bd" style={{ display:'flex', gap:18, alignItems:'center', flexWrap:'wrap' }}>
                <div>
                  <div className="kpi-title">
                    <img src={ICONS.pago} alt="Dinero" width={35} height={35} style={{ display: 'inline-block', objectFit: 'contain' }} />
                    Dinero para depósitos</div>
                  <div className="kpi-value">{money(kpiDepositos)}</div>
                </div>
                <div>
                  <div className="kpi-title">
                    <img src={ICONS.guardar} alt="Dinero" width={35} height={35} style={{ display: 'inline-block', objectFit: 'contain' }} />
                    Sobrante para mañana</div>
                  <div className="kpi-value" style={{ color: sobranteFinal > 0 ? 'var(--accent)' : 'var(--dark)' }}>
                    {money(sobranteFinal)}
                  </div>
                </div>
              </div>
            </section>

          </div>
        </div>
      </div>

      <div className="rc-tabs-row rc-tabs-attached"><div className="rc-tabs rc-tabs-browser"><span className="rc-tab active">{sucursales.find(s => s.id === active)?.ubicacion || sucursales.find(s => s.id === active)?.nombre || 'Sucursal'}</span></div></div>

      {!editId && !cajaEstado?.aperturaId && <div className="rc-card" style={{padding:16,marginBottom:12}}>
        Debe abrir el turno antes de registrar pagos. <button type="button" className="rc-btn rc-btn-accent" onClick={()=>navigate('/Finanzas/AperturaTurno')}>Abrir turno</button>
      </div>}

      {/* TABLA */}
      <section className="rc-card">
        <div className="rc-card-hd"><h3>Asignar pagos</h3></div>

        <table className="rc-table rc-gastos-table rc-pagos-table">
          <colgroup>
            <col style={{width:'200px'}}/>{/* Categoría */}
            <col style={{width:'240px'}}/>{/* Descripción */}
            <col style={{width:'200px'}}/>{/* Monto */}
            <col style={{width:'200px'}}/>{/* Ref */}
            <col style={{width:'140px'}}/>{/* Img */}
            <col style={{width:'120px'}}/>{/* Acciones */}
          </colgroup>

          <thead>
            <tr>
              <th style={{textAlign:'center'}}>Categoría</th>
              <th style={{textAlign:'center'}}>Descripción</th>
              <th style={{textAlign:'center'}}>Cantidad</th>
              <th style={{textAlign:'center'}}>No. de ref</th>
              <th style={{textAlign:'center'}}>Comprobante</th>
              <th style={{textAlign:'center'}}>Acciones</th>
            </tr>
          </thead>

          <tbody>
            {(!state.items || !state.items.length) && (
              <tr><td colSpan={6} className="rc-empty">Sin pagos</td></tr>
            )}

            {state.items?.map((r, i) => {
              return (
                <tr key={`${active}-${i}`}>
                  {/* Categoría */}
                  <td data-label="Categoría">
                    <select
                      className="rc-input rc-select"
                      value={r.categoria}
                      onChange={(e)=>setRow(i,'categoria',e.target.value)}
                      disabled={isViewing}
                    >
                      {categorias.map(cat => <option key={cat} value={cat}>{cat}</option>)}
                    </select>
                  </td>

                  {/* Descripción */}
                  <td data-label="Descripción">
                    <input
                      className="rc-input rc-desc"
                      placeholder="Descripción"
                      value={r.descripcion}
                      onChange={(e)=>setRow(i,'descripcion',e.target.value)}
                      disabled={isViewing}
                      readOnly={isViewing}
                    />
                  </td>

                  {/* Monto */}
                  <td data-label="Cantidad">
                    <input
                      className="rc-input rc-qty no-spin"
                      type="number" min="0" step="0.01" inputMode="decimal"
                      value={r.monto ?? ''}
                      onChange={(e)=>setRow(i,'monto',e.target.value)}
                      onWheel={(e)=>e.currentTarget.blur()}
                      disabled={isViewing}
                      readOnly={isViewing}
                    />
                  </td>

                  {/* Ref */}
                  <td data-label="Ref">
                    <input
                      className="rc-input"
                      placeholder="Referencia"
                      value={r.ref || ''}
                      onChange={(e)=>setRow(i,'ref',e.target.value)}
                      disabled={isViewing}
                      readOnly={isViewing}
                    />
                  </td>

                  {/* Comprobante (Img/PDF) */}
                  <td data-label="Comprobante" className="img-cell">
                    <div className="rc-proof-cell">
                      {(() => {
                        const viewUrl = r.filePreview || r.fileUrl || '';
                        const hasFile = !!viewUrl;
                        return hasFile ? (
                          <button
                            type="button"
                            className="rc-iconbtn"
                            onClick={() =>
                              openViewer({
                                url: viewUrl,
                                mime: r.fileMime || '',
                                name: r.fileName || '',
                                rowIndex: i,
                              })
                            }
                            title="Abrir comprobante"
                          >
                            <img src={ICONS.view} alt="Ver" width={25} height={25} />
                          </button>
                        ) : (
                          !isViewing && (
                            <button
                              type="button"
                              className="rc-iconbtn"
                              onClick={() => handlePickFile(i)}
                              title="Adjuntar comprobante"
                            >
                              <img src={ICONS.attach} alt="Adjuntar" width={25} height={25} />
                            </button>
                          )
                        );
                      })()}

                      {/* input oculto por fila */}
                      <input
                        id={`pago-file-${active}-${i}`}
                        type="file"
                        accept="image/png,image/jpeg,image/jpg,image/webp,application/pdf"
                        onChange={(e) => handleFileChange(i, e)}
                        style={{ display: 'none' }}
                        disabled={isViewing}
                      />
                    </div>
                  </td>

                  {/* Acciones */}
                  <td data-label="Acciones" style={{textAlign:'center'}}>
                    <button className="rc-btn rc-btn-ghost" type="button" onClick={()=>removeRow(i)} disabled={isViewing}>✕</button>
                  </td>
                </tr>
              );
            })}
          </tbody>

          <tfoot>
            <tr>
              <td></td>
              <td style={{ fontWeight:800, textAlign:'right', color:'var(--dark)' }}>
                Total utilizado
              </td>
              <td style={{ fontWeight:800, textAlign:'right', color:'var(--dark)' }}>
                {money(totalUtilizado)}
              </td>
              <td colSpan={4}></td>
            </tr>

            <tr>
              <td></td>
              <td style={{ fontWeight:800, textAlign:'right', color:'var(--dark)' }}>
                Sobrante para mañana
              </td>
              <td style={{ fontWeight:800, textAlign:'right', color: sobranteFinal >= 0 ? 'var(--accent)' : 'var(--dark)' }}>
                {money(sobranteFinal)}
              </td>
              <td colSpan={4} style={{ textAlign:'right' }}>
              </td>
            </tr>
          </tfoot>
        </table>

        {!isViewing && (
          <div className="rc-gastos-actions" style={{ marginTop:10 }}>
            <button type="button" className="rc-btn rc-btn-outline" onClick={addRow}>+ Agregar pago</button>
          </div>
        )}
      </section>

      {/* Modales */}
      <CategoriasModal
        open={showCatModal}
        onClose={()=>setShowCatModal(false)}
        categorias={categorias}
        onChangeCategorias={(nextCats, oldName, newName) => {
          if (isViewing) return;
          setCategorias(nextCats);
          if (oldName) {
            setPagosMap(prev => {
              const copy = { ...prev };
              Object.keys(copy).forEach(k => {
                copy[k].items = copy[k].items.map(it => (
                  it.categoria === oldName ? { ...it, categoria: (newName || nextCats[0] || 'Varios') } : it
                ));
              });
              return copy;
            });
          }
        }}
      />

      <AttachmentViewerModal
        open={viewer.open}
        url={viewer.url}
        mime={viewer.mime}
        name={viewer.name}
        onClose={closeViewer}
        onChangeFile={handleModalChange}
        onRemoveFile={handleModalRemove}
      />
    </div>
  );
}
