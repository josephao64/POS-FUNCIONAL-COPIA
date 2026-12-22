import React from 'react';
import SucursalLogo from '../sucursales/SucursalLogo';
import './CatalogoProductos.css';

export default function SeleccionSucursal({
  titulo = 'Control de inventario',
  sucursales = [],
  onSelect,
  seccion = 'PRODUCTOS E INVENTARIO',
  subtitulo = 'Consulta el catálogo y las existencias de cada sucursal.',
  descripcion = 'Selecciona una para ver sus productos y administrar el inventario.',
}) {
  return (
    <main className="catalog-page catalog-choose">
      <header className="catalog-head">
        <div>
          <p>{seccion}</p>
          <h1>{titulo}</h1>
          <span>{subtitulo}</span>
        </div>
      </header>
      <section className="catalog-branch-panel">
        <div className="catalog-branch-intro">
          <span className="catalog-branch-symbol" aria-hidden="true">
            <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.5">
              <path d="M3 10h18l-2-6H5l-2 6ZM5 10v11h14V10M9 21v-7h6v7"/>
            </svg>
          </span>
          <div>
            <h2>¿Qué sucursal quieres consultar?</h2>
            <p>{descripcion}</p>
          </div>
        </div>
        <div className="catalog-branch-grid">
          {sucursales.filter((s) => s.activo !== false).map((s) => (
            <button
              type="button"
              key={s.id}
              className="catalog-branch-option"
              onClick={() => onSelect(s.id)}
            >
              <SucursalLogo sucursal={s} size={44} decorative />
              <span>
                <strong>{s.nombre}</strong>
                <small>
                  {s.ubicacion && s.ubicacion.trim().toLowerCase() !== s.nombre.trim().toLowerCase()
                    ? s.ubicacion
                    : 'Consultar información de la sucursal'}
                </small>
              </span>
              <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.5" aria-hidden="true">
                <path d="M5 12h14m-5-5 5 5-5 5" />
              </svg>
            </button>
          ))}
        </div>
        {!sucursales.some((s) => s.activo !== false) && (
          <p className="catalog-empty">No hay sucursales activas disponibles.</p>
        )}
        <p className="catalog-branch-help">También puedes elegir una sucursal desde el menú lateral.</p>
      </section>
    </main>
  );
}
