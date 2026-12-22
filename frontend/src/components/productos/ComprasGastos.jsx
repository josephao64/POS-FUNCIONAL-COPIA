import React, { useCallback, useEffect, useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import Swal from 'sweetalert2';
import { useSucursalActiva } from '../../context/SucursalActivaContext';
import { listComprasGastos } from '../../services/data';
import SeleccionSucursal from './SeleccionSucursal';
import RegistrarCompraModal from './RegistrarCompraModal';
import './CatalogoProductos.css';
import './ComprasGastos.css';

const money = (n) => `Q ${Number(n || 0).toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`;

export default function ComprasGastos() {
  const { sucursalId, sucursalActiva, sucursales, isAdmin, todas } = useSucursalActiva();
  const [scope, setScope] = useState(isAdmin && todas ? '' : sucursalId);
  const [data, setData] = useState(null);
  const [loading, setLoading] = useState(false);
  const [qCompras, setQCompras] = useState('');
  const [qGastos, setQGastos] = useState('');
  const [modalCompraVisible, setModalCompraVisible] = useState(false);

  useEffect(() => {
    setScope(isAdmin && todas ? '' : sucursalId);
  }, [sucursalId, isAdmin, todas]);

  const sucursalNombre = useMemo(() => {
    return sucursales.find((s) => s.id === scope)?.nombre || sucursalActiva?.nombre || 'Sucursal';
  }, [sucursales, scope, sucursalActiva]);

  const cargarDatos = useCallback(() => {
    if (!scope) return;
    setLoading(true);
    listComprasGastos(scope)
      .then(setData)
      .catch((e) => Swal.fire('No se pudo cargar compras y gastos', e.message, 'error'))
      .finally(() => setLoading(false));
  }, [scope]);

  useEffect(() => {
    cargarDatos();
  }, [cargarDatos]);

  if (!scope) {
    return (
      <SeleccionSucursal
        seccion="COMPRAS Y GASTOS"
        titulo="Compras y gastos"
        subtitulo="Consulta compras de insumos, gastos operativos y documentos de cada sucursal."
        descripcion="Selecciona una sucursal para ver sus compras registradas y gastos de caja."
        sucursales={sucursales}
        onSelect={setScope}
      />
    );
  }

  const comprasFiltradas = (data?.movimientos || []).filter((m) => {
    const term = qCompras.trim().toLowerCase();
    if (!term) return true;
    return `${m.proveedor_nombre || ''} ${m.concepto || ''} ${m.documento || ''}`.toLowerCase().includes(term);
  });

  const gastosFiltrados = (data?.gastosRecientes || []).filter((g) => {
    const term = qGastos.trim().toLowerCase();
    if (!term) return true;
    return `${g.tipo || ''} ${g.beneficiario || ''} ${g.descripcion || ''} ${g.origen || ''}`.toLowerCase().includes(term);
  });

  return (
    <main className="catalog-page cg-page">
      <header className="catalog-head">
        <div>
          <p className="cg-kicker">
            COMPRAS Y GASTOS · {sucursalNombre}
            {isAdmin && todas && (
              <button
                type="button"
                className="cg-change-branch-link"
                onClick={() => setScope('')}
                title="Volver a la selección de sucursales"
              >
                · Cambiar sucursal
              </button>
            )}
          </p>
          <h1>Compras y gastos</h1>
          <span>Compras de proveedores y gastos administrativos/operativos en {sucursalNombre}.</span>
        </div>
        <div className="catalog-actions cg-top-actions">
          <button
            type="button"
            className="cg-btn-link cg-btn-primary"
            onClick={() => setModalCompraVisible(true)}
          >
            + Registrar compra
          </button>
          <Link
            to={`/Finanzas/PagosAdministrativos?sucursalId=${scope}`}
            className="cg-btn-link cg-btn-secondary"
          >
            + Registrar gasto
          </Link>
          <Link to="/Finanzas/Reportes?r=pagos" className="cg-btn-link cg-btn-secondary">
            Ver reportes
          </Link>
        </div>
      </header>

      {/* Tarjetas resumen KPI */}
      <section className="cg-stats-grid">
        <article className="cg-stat-card">
          <div className="cg-stat-icon cg-stat-icon--compras" aria-hidden="true">
            <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2">
              <path d="M6 2L3 6v14a2 2 0 0 0 2 2h14a2 2 0 0 0 2-2V6l-3-4zM3 6h18M16 10a4 4 0 0 1-8 0" />
            </svg>
          </div>
          <div className="cg-stat-body">
            <small>Compras acumuladas</small>
            <strong>{money(data?.compras)}</strong>
            <span>{data?.comprasCount || 0} compras y facturas registradas</span>
          </div>
        </article>

        <article className="cg-stat-card">
          <div className="cg-stat-icon cg-stat-icon--gastos" aria-hidden="true">
            <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2">
              <path d="M12 2v20M17 5H9.5a3.5 3.5 0 0 0 0 7h5a3.5 3.5 0 0 1 0 7H6" />
            </svg>
          </div>
          <div className="cg-stat-body">
            <small>Gastos acumulados</small>
            <strong>{money(data?.gastos)}</strong>
            <span>{data?.gastosCount || 0} gastos administrativos y de turno</span>
          </div>
        </article>
      </section>

      {/* Compras recientes */}
      <section className="catalog-card cg-section-card">
        <div className="catalog-section-head cg-table-head">
          <div>
            <h2>Compras recientes</h2>
            <p>Facturas y compras de insumos para {sucursalNombre}</p>
          </div>
          <div className="cg-table-tools">
            <input
              type="search"
              className="cg-search-input"
              value={qCompras}
              onChange={(e) => setQCompras(e.target.value)}
              placeholder="Buscar por proveedor o concepto…"
              aria-label="Buscar compras"
            />
            <span className="cg-counter">{comprasFiltradas.length} compras</span>
          </div>
        </div>

        <div className="catalog-table-wrap cg-table-wrap">
          <table>
            <thead>
              <tr>
                <th>Fecha</th>
                <th>Proveedor</th>
                <th>Concepto / Doc.</th>
                <th>Tipo</th>
                <th style={{ textAlign: 'right' }}>Total</th>
              </tr>
            </thead>
            <tbody>
              {comprasFiltradas.map((m, i) => (
                <tr key={`${m.fecha}-${i}`}>
                  <td>
                    <strong>
                      {m.fecha ? new Date(m.fecha).toLocaleDateString('es-GT', { timeZone: 'UTC' }) : '—'}
                    </strong>
                  </td>
                  <td>
                    <strong>{m.proveedor_nombre || m.concepto || 'Proveedor general'}</strong>
                  </td>
                  <td>
                    <span className="cg-badge cg-badge--compra">
                      {m.documento ? `Fact. ${m.documento}` : m.concepto || 'Compra de insumos'}
                    </span>
                  </td>
                  <td>
                    <small style={{ color: '#64748b', fontWeight: 600 }}>
                      {m.tipo_compra || 'Contado'}{m.forma_pago ? ` (${m.forma_pago})` : ''}
                    </small>
                  </td>
                  <td style={{ textAlign: 'right' }}>
                    <b className="cg-amount cg-amount--compra">{money(m.total || m.monto)}</b>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          {!loading && !comprasFiltradas.length && (
            <p className="catalog-empty">
              {qCompras ? 'No se encontraron compras con ese criterio de búsqueda.' : 'Aún no hay compras registradas en esta sucursal.'}
            </p>
          )}
          {loading && <p className="catalog-empty">Cargando compras…</p>}
        </div>
      </section>

      {/* Gastos */}
      <section className="catalog-card cg-section-card">
        <div className="catalog-section-head cg-table-head">
          <div>
            <h2>Gastos operativos y administrativos</h2>
            <p>Salidas de dinero registradas en turnos y pagos administrativos de {sucursalNombre}</p>
          </div>
          <div className="cg-table-tools">
            <input
              type="search"
              className="cg-search-input"
              value={qGastos}
              onChange={(e) => setQGastos(e.target.value)}
              placeholder="Buscar por tipo, beneficiario o descripción…"
              aria-label="Buscar gastos"
            />
            <span className="cg-counter">{gastosFiltrados.length} gastos</span>
          </div>
        </div>

        <div className="catalog-table-wrap cg-table-wrap">
          <table>
            <thead>
              <tr>
                <th>Fecha</th>
                <th>Tipo de gasto</th>
                <th>Origen</th>
                <th>Beneficiario</th>
                <th>Descripción</th>
                <th style={{ textAlign: 'right' }}>Monto</th>
              </tr>
            </thead>
            <tbody>
              {gastosFiltrados.map((g, i) => (
                <tr key={`${g.fecha}-${i}`}>
                  <td>
                    <strong>
                      {g.fecha ? new Date(g.fecha).toLocaleDateString('es-GT', { timeZone: 'UTC' }) : '—'}
                    </strong>
                  </td>
                  <td>
                    <span className="cg-badge cg-badge--gasto">{g.tipo || 'Gasto'}</span>
                  </td>
                  <td>
                    <small className="cg-origen-tag">
                      {g.origen || 'Caja / Turno'}
                    </small>
                  </td>
                  <td>{g.beneficiario || '—'}</td>
                  <td>
                    <span className="cg-desc">{g.descripcion || '—'}</span>
                  </td>
                  <td style={{ textAlign: 'right' }}>
                    <b className="cg-amount cg-amount--gasto">{money(g.monto)}</b>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          {!loading && !gastosFiltrados.length && (
            <p className="catalog-empty">
              {qGastos ? 'No se encontraron gastos con ese criterio de búsqueda.' : 'Aún no hay gastos registrados en esta sucursal.'}
            </p>
          )}
          {loading && <p className="catalog-empty">Cargando gastos…</p>}
        </div>

        <footer className="cg-card-footer">
          <Link to="/Finanzas/Reportes?r=pagos" className="cg-report-link">
            Consultar desglose completo en Reporte de Pagos y Gastos →
          </Link>
        </footer>
      </section>

      {/* Modal para registrar compra administrativa sin requerir caja abierta */}
      {modalCompraVisible && (
        <RegistrarCompraModal
          sucursalId={scope}
          sucursalNombre={sucursalNombre}
          onClose={() => setModalCompraVisible(false)}
          onSuccess={cargarDatos}
        />
      )}
    </main>
  );
}
