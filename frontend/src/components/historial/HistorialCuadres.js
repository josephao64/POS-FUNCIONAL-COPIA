// src/components/ventas/HistorialCuadres.jsx
import React, { useEffect, useMemo, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import Swal from 'sweetalert2';
import { useMe } from '../../hooks/useMe';
import { deleteCierre, listTurnos } from '../../services/data';

import { useCuadres } from '../../hooks/useCuadres';
import { getTodayLocalISO, formatDate } from '../../utils/dates';
import VentasTable from '../ventas/HistorialCuadreTable';
import GroupDownloadModal from '../ventas/GroupDownloadModal';
import { exportSingleCuadrePdf, exportGroupedPdf } from '../../pdf/exportadores';
import '../ventas/Ventas.css';
import { useSucursalActiva } from '../../context/SucursalActivaContext';

// ★ Encabezados EXACTOS que quieres ver también en móvil
const HEADERS = [
  'Fecha',
  'Sucursal',
  'Usuario',
  'Efectivo',
  'Tarjeta',
  'PedidosYa',
  'Total a depositar',
  'Hora',
  'Acciones'
];

// Convierte Timestamp|Date|string a ms
const toMillis = (tsLike) => {
  if (!tsLike) return 0;
  if (typeof tsLike?.toDate === 'function') return tsLike.toDate().getTime(); // Firestore Timestamp
  if (typeof tsLike?.seconds === 'number') return tsLike.seconds * 1000;      // Timestamp-like
  const d = new Date(tsLike);
  return Number.isNaN(d.getTime()) ? 0 : d.getTime();
};

export default function HistorialCuadres() {
  const navigate = useNavigate();
  const { sucursalId: globalSucursalId } = useSucursalActiva();

  // Perfil del usuario (rol + sucursal asignada si viewer)
  const me = useMe();

  const [turnosMap,setTurnosMap]=useState({});
  useEffect(()=>{listTurnos().then(rows=>setTurnosMap(Object.fromEntries(rows.map(t=>[t.id,t.nombre])))).catch(console.error)},[]);

  const isAdmin = ['admin', 'superadmin'].includes(me.role);
  const canManage = isAdmin;    // Editar / Eliminar
  const canDownload = isAdmin;  // Descargar PDF (individual y agrupado)

  // ⚠️ Si quieres empezar SIN filtro de fecha, usa: useState('')
  const [fechaFiltro, setFechaFiltro] = useState(getTodayLocalISO());
  // const [fechaFiltro, setFechaFiltro] = useState('');

  // Hook de cuadres (para viewer forzamos su sucursal asignada)
  const { cuadres, sucursalesList, sucursalesMap, refetch } = useCuadres({
    fecha: fechaFiltro,
    sucursalId: globalSucursalId,
  });

  // Lista ordenada: si NO hay fecha, ordena DESC por (createdAt|updatedAt|fecha)
  const cuadresOrdenados = useMemo(() => {
    if (!Array.isArray(cuadres)) return [];
    if (!fechaFiltro) {
      return [...cuadres].sort((a, b) => {
        const ta = toMillis(a.createdAt || a.updatedAt || a.fecha);
        const tb = toMillis(b.createdAt || b.updatedAt || b.fecha);
        return tb - ta; // más reciente primero
      });
    }
    return cuadres;
  }, [cuadres, fechaFiltro]);

  // Sucursales visibles en filtro
  const uiSucursalesList = useMemo(() => {
    if (!me.loaded) return [];
    return isAdmin
      ? sucursalesList
      : sucursalesList.filter((s) => s.id === me.sucursalId);
  }, [sucursalesList, me, isAdmin]);

  // Navegar a RegistrarCierre con modo
  const handleVer = (c) => {
    navigate(`/Finanzas/RegistrarCierre?id=${c.id}&mode=view`);
  };
  const handleEditar = (c) => {
    if (!canManage) {
      Swal.fire('Solo lectura', 'No tienes permisos para editar.', 'info');
      navigate(`/Finanzas/RegistrarCierre?id=${c.id}&mode=view`);
      return;
    }
    navigate(`/Finanzas/RegistrarCierre?id=${c.id}&mode=edit`);
  };

  // Eliminar registro
  const handleEliminar = async (id) => {
    if (!canManage) {
      Swal.fire('Solo lectura', 'No tienes permisos para eliminar.', 'info');
      return;
    }

    const confirmar = await Swal.fire({
      title:'¿Eliminar registro?',
      text:'Esta acción no se puede deshacer.',
      icon:'warning',
      showCancelButton:true
    });
    if (!confirmar.isConfirmed) return;

    try {
      // El servidor borra el cuadre y recalcula el KPI de la sucursal
      await deleteCierre(id);

      await Swal.fire('Eliminado', 'El registro ha sido eliminado.', 'success');
      await refetch();
    } catch (e) {
      console.error(e);
      Swal.fire('Error', e?.message || 'No se pudo eliminar.', 'error');
    }
  };

  // PDFs
  const handleDescargarPDF = (c) => {
    if (!canDownload) {
      Swal.fire('Solo lectura', 'No tienes permisos para descargar.', 'info');
      return;
    }
    exportSingleCuadrePdf(c, sucursalesMap[c.sucursalId] || '—', formatDate);
  };

  // Agrupado
  const [showGroup, setShowGroup] = useState(false);
  const [selectedIds, setSelectedIds] = useState([]);

  // Esperar perfil
  if (!me.loaded) {
    return (
      <div className="ventas-shell">
        <header className="ventas-header">
            <h1>Historial de Cuadres</h1>
        </header>
        <div className="empty" style={{ background:'#fff', padding:16, borderRadius:12, border:'1px solid #e7e2d9' }}>
          Cargando perfil…
        </div>
      </div>
    );
  }


  return (
    <div className="ventas-shell">
      <header className="ventas-header">
        <h1>Historial de Cuadres</h1>
        <div className="ventas-actions">
          {isAdmin && (
            <button
              className="btn btn-primary"
              onClick={() => {
                setSelectedIds(cuadresOrdenados.map(c => c.id)); // ← usar ordenados
                setShowGroup(true);
              }}
            >
              Descargar PDF Agrupado
            </button>
          )}
        </div>
      </header>

      <div className="ventas-filtros">
        <div className="filtro">
          <label>Fecha:</label>
          <input
            type="date"
            value={fechaFiltro}
            onChange={(e)=> setFechaFiltro(e.target.value)}
            placeholder="(sin filtro)"
          />
        </div>
        <div className="filtro"><label>Sucursal:</label><span>{uiSucursalesList.find(s=>s.id===globalSucursalId)?.nombre || 'Selecciona una sucursal en el menú'}</span></div>
      </div>

      {/* Igual que HistorialPagos: si no hay registros, NO renderizar la tabla */}
      <div className="ventas-tabla-wrap">
        {cuadresOrdenados.length === 0 ? (
          <div className="empty">Sin registros</div>
        ) : (
          <VentasTable
            headers={HEADERS}
            cuadres={cuadresOrdenados}
            sucursalesMap={sucursalesMap}
            turnosMap={turnosMap}
            onVer={handleVer}
            onEditar={handleEditar}
            onDescargar={handleDescargarPDF}
            onEliminar={handleEliminar}
            canManage={canManage}
            canDownload={canDownload}
            isAdmin={isAdmin}
          />
        )}
      </div>

      {/* MODAL AGRUPADO */}
      {isAdmin && (
        <GroupDownloadModal
          visible={showGroup}
          cuadres={cuadresOrdenados} // ← usar ordenados también en el modal
          sucursalesMap={sucursalesMap}
          selectedIds={selectedIds}
          onToggleAll={() =>
            setSelectedIds(
              selectedIds.length === cuadresOrdenados.length ? [] : cuadresOrdenados.map(c => c.id)
            )
          }
          onToggleOne={(id) =>
            setSelectedIds((prev)=> prev.includes(id) ? prev.filter(x=>x!==id) : [...prev, id])
          }
          onCancel={()=> setShowGroup(false)}
          onDownload={() => {
            const docs = cuadresOrdenados.filter(c => selectedIds.includes(c.id));
            if (!docs.length) return Swal.fire('Selecciona al menos un registro','','warning');
            const nombre = `Cuadre-${fechaFiltro || 'todas'}`;
            exportGroupedPdf(docs, sucursalesMap, nombre, formatDate);
            setShowGroup(false);
          }}
        />
      )}
    </div>
  );
}
