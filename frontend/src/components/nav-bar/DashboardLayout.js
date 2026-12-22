// src/DashboardLayout.jsx
import React, { useEffect, useState } from 'react';
import { Outlet, useNavigate, NavLink, useLocation } from 'react-router-dom';
import { Helmet } from 'react-helmet';
import './DashboardLayout.css';
import { useSucursalActiva } from '../../context/SucursalActivaContext';
import SucursalLogo from '../sucursales/SucursalLogo';
import SucursalSelector from './SucursalSelector';
import { avisarCierreSesion } from '../../auth/authService';
import { listIncidenciasPOS } from '../../services/data';


function DashboardLayout() {
  const navigate = useNavigate();
  const { sucursalId, sucursalActiva, setSucursalId, sucursales, me, isAdmin: adminFromSession } = useSucursalActiva();
  const location = useLocation();

  const [isSidebarOpen, setIsSidebarOpen] = useState(false);
  const [menuUsuarioAbierto, setMenuUsuarioAbierto] = useState(false);
  const [avisosPOS, setAvisosPOS] = useState(0);

  // Nombre de usuario mostrado
  const username = me.username || localStorage.getItem('username') || 'Usuario';

  const isAdmin = adminFromSession;

  const path = location.pathname.toLowerCase();

  useEffect(() => { setIsSidebarOpen(false); }, [location.pathname]);
  useEffect(() => {
    if (!isAdmin) return undefined;
    let activa = true;
    const cargarAvisos = () => listIncidenciasPOS(sucursalId, 'Pendiente')
      .then((items) => { if (activa) setAvisosPOS((items || []).length); })
      .catch(() => {});
    cargarAvisos();
    const timer = window.setInterval(cargarAvisos, 60000);
    return () => { activa = false; window.clearInterval(timer); };
  }, [isAdmin, sucursalId]);
  useEffect(() => {
    if (!isSidebarOpen) return;
    const cerrar = (event) => { if (event.key === 'Escape') setIsSidebarOpen(false); };
    window.addEventListener('keydown', cerrar);
    return () => window.removeEventListener('keydown', cerrar);
  }, [isSidebarOpen]);

  // Bloqueo de scroll cuando el drawer móvil está abierto
  useEffect(() => {
    document.documentElement.classList.toggle('drawer-open', isAdmin && isSidebarOpen);
    return () => document.documentElement.classList.remove('drawer-open');
  }, [isAdmin, isSidebarOpen]);

  const handleLogout = () => {
    avisarCierreSesion();
    localStorage.removeItem('token');
    localStorage.removeItem('role');
    localStorage.removeItem('username');
    navigate('/login', { replace: true });
  };

  if (!me.loaded) return <div className="cajero-container" role="status">Cargando…</div>;

  if (!isAdmin) return (
    <div className="cajero-container">
      <Helmet>
        <title>Control Operativo | SISTEMI Restaurante</title>
        <link rel="stylesheet" href="https://unpkg.com/boxicons@2.1.4/css/boxicons.min.css" />
        <link rel="stylesheet" href="https://fonts.googleapis.com/css2?family=Poppins:wght@300;400;600;700&display=swap" />
      </Helmet>
      <header className="cajero-header">
        <div className="cajero-identidad">
          <img className="cajero-sistemi" src="/img/sistemi-restaurante-icon.png" alt="SISTEMI Restaurante" />
          <span className="cajero-separador" aria-hidden="true" />
          <div className="cajero-sucursal"><SucursalLogo sucursal={sucursalActiva} size={34} decorative />
            <strong>{sucursalActiva?.nombre || 'Sucursal'}</strong></div>
        </div>
        <div className="cajero-usuario">
          <button type="button" className="cajero-usuario-btn" aria-expanded={menuUsuarioAbierto}
            aria-haspopup="menu" onClick={() => setMenuUsuarioAbierto((v) => !v)}>
            <span className="cajero-usuario-inicial" aria-hidden="true">{username.charAt(0).toUpperCase()}</span>
            <span className="cajero-usuario-nombre">{username}</span>
            <span aria-hidden="true">⌄</span>
          </button>
          {menuUsuarioAbierto && <><button type="button" className="cajero-menu-cerrar" aria-label="Cerrar menú de usuario"
            onClick={() => setMenuUsuarioAbierto(false)} /><div className="cajero-usuario-menu" role="menu">
            <button type="button" role="menuitem" onClick={handleLogout}>Salir</button>
          </div></>}
        </div>
      </header>
      <main className="cajero-content"><Outlet /></main>
    </div>
  );

  return (
    <div className="admin-container">
      <Helmet>
        <title>Control Operativo | SISTEMI Restaurante</title>
        <link rel="stylesheet" href="https://unpkg.com/boxicons@2.1.4/css/boxicons.min.css" />
        <link
          rel="stylesheet"
          href="https://fonts.googleapis.com/css2?family=Poppins:wght@300;400;600;700&display=swap"
        />
      </Helmet>

      {/* Sidebar */}
      <aside className={`sidebar ${isSidebarOpen ? 'open' : ''}`} aria-label="Navegación principal">
        <div className="sb-header">
          {/* Cerrar drawer en móvil */}
          <button
            type="button"
            className="menu-btn"
            onClick={() => setIsSidebarOpen(false)}
            aria-label="Cerrar menú"
          >
            <i className="bx bx-chevron-left"></i>
          </button>

          {/* Arriba siempre el logo de SISTEMI; la sucursal se identifica en el selector. */}
          <div className="brand">
            <img src="/img/sistemi-restaurante-logo.png" alt="SISTEMI Restaurante" className="sidebar-sistemi-logo" />
          </div>
        </div>

        {me.role === 'superadmin'
          ? <div className="sidebar-sucursal"><label id="sidebar-sucursal-label" htmlFor="sidebar-sucursal">Sucursal actual</label><SucursalSelector sucursales={sucursales} value={sucursalId} onChange={setSucursalId} /></div>
          : sucursalActiva && <div className="sidebar-sucursal"><span className="sidebar-sucursal-label">Sucursal actual</span><div className="sucursal-actual"><SucursalLogo sucursal={sucursalActiva} size={32} decorative /><span>{sucursalActiva.nombre}</span></div></div>}

        <nav id="sidebar-menu" className="menu-container" aria-label="Módulos">
          <ul className="menu">
            {isAdmin ? <>
              <li className="menu-group-label">GESTIÓN</li>
              {me.role === 'superadmin' && <li className="menu-item"><NavLink to="Caja" className={({isActive})=>isActive?'menu-link active':'menu-link'}><img src="/img/pago-en-efectivo.png" alt="" /><span>Panel de caja</span></NavLink></li>}
              <li className="menu-item"><NavLink to="/Finanzas/Dashboard" className={({isActive})=>isActive?'menu-link active':'menu-link'}><img src="/img/casa.png" alt="" /><span>Dashboard</span></NavLink></li>
              <li className="menu-item"><NavLink to="Cierres" className={({isActive})=>isActive?'menu-link active':'menu-link'}><img src="/img/reporte.png" alt="" /><span>Cierres de caja</span></NavLink></li>
              <li className="menu-item"><NavLink to="Agenda" className={({isActive})=>isActive?'menu-link active':'menu-link'}><img src="/img/manana.png" alt="" /><span>Agenda</span></NavLink></li>
              <li className="menu-group-label">PRODUCTOS Y VENTA</li>
              <li className="menu-item"><NavLink to="ProductosDirectos" className={({isActive})=>isActive?'menu-link active':'menu-link'}><img src="/img/expediente.png" alt="" /><span>Productos directos</span></NavLink></li>
              <li className="menu-item"><NavLink to="ProductosPreparados" className={({isActive})=>isActive?'menu-link active':'menu-link'}><img src="/img/expediente.png" alt="" /><span>Productos preparados</span></NavLink></li>
              <li className="menu-item"><NavLink to="Insumos" className={({isActive})=>isActive?'menu-link active':'menu-link'}><img src="/img/grafica.png" alt="" /><span>Insumos</span></NavLink></li>
              <li className="menu-item"><NavLink to="Recetas" className={({isActive})=>isActive?'menu-link active':'menu-link'}><img src="/img/expediente.png" alt="" /><span>Recetas y producción</span></NavLink></li>
              <li className="menu-item"><NavLink to="MenuPOS" className={({isActive})=>isActive?'menu-link active':'menu-link'}><img src="/img/factura.png" alt="" /><span>Menú del POS</span></NavLink></li>
              <li className="menu-item"><NavLink to="VentasRecientes" className={({isActive})=>isActive?'menu-link active':'menu-link'}><img src="/img/factura.png" alt="" /><span>Ventas recientes</span></NavLink></li>
              <li className="menu-item"><NavLink to="Inventario" className={({isActive})=>isActive?'menu-link active':'menu-link'}><img src="/img/grafica.png" alt="" /><span>Inventario</span></NavLink></li>
              <li className="menu-group-label">COMPRAS Y GASTOS</li>
              <li className="menu-item"><NavLink to="ComprasGastos" className={({isActive})=>isActive?'menu-link active':'menu-link'}><img src="/img/repartidor.png" alt="" /><span>Compras y gastos</span></NavLink></li>
              <li className="menu-item"><NavLink to="Proveedores" className={({isActive})=>isActive?'menu-link active':'menu-link'}><img src="/img/repartidor.png" alt="" /><span>Proveedores</span></NavLink></li>
              <li className="menu-item"><NavLink to="PagosAdministrativos" className={({isActive})=>isActive?'menu-link active':'menu-link'}><img src="/img/pago-en-efectivo.png" alt="" /><span>Pagos administrativos</span></NavLink></li>
              <li className="menu-group-label">FINANZAS</li>
              <li className="menu-item"><NavLink to="Bancos" className={({isActive})=>isActive?'menu-link active':'menu-link'}><img src="/img/transferencia.png" alt="" /><span>Bancos</span></NavLink></li>
              <li className="menu-item"><NavLink to="Resultados" className={({isActive})=>isActive?'menu-link active':'menu-link'}><img src="/img/grafica.png" alt="" /><span>Resultados</span></NavLink></li>
              <li className="menu-item"><NavLink to="Reportes" className={({isActive})=>isActive?'menu-link active':'menu-link'}><img src="/img/grafica.png" alt="" /><span>Reportes</span></NavLink></li>
              <li className="menu-group-label">ADMINISTRACIÓN</li>
              {me.role === 'superadmin' && <li className="menu-item"><NavLink to="Sucursales" className={({isActive})=>isActive?'menu-link active':'menu-link'}><img src="/img/que-taco.jpg" alt="" /><span>Sucursales</span></NavLink></li>}
              <li className="menu-item"><NavLink to="Usuarios" className={({isActive})=>isActive?'menu-link active':'menu-link'}><img src="/img/agregaru.png" alt="" /><span>Usuarios</span></NavLink></li>
              {me.role === 'superadmin' && <li className="menu-item"><NavLink to="Bitacora" className={({isActive})=>isActive?'menu-link active':'menu-link'}><img src="/img/expediente.png" alt="" /><span>Bitácora</span></NavLink></li>}
            </> : <>
              {/* Cajero: venta y control de caja. */}<li className="menu-group-label">OPERACIÓN</li>
              <li className="menu-item">
                <NavLink to="/Finanzas/Caja" className={({ isActive }) => `menu-link ${isActive || path.includes('/registrarcierre') || path.includes('/aperturaturno') ? 'active' : ''}`}>
                  <img src="/img/expediente.png" alt="" />
                  <span>Caja</span>
                </NavLink>
              </li>
              <li className="menu-item">
                <NavLink to="/Finanzas/VentasRecientes" className={({ isActive }) => isActive ? 'menu-link active' : 'menu-link'}>
                  <img src="/img/reporte.png" alt="" />
                  <span>Ventas recientes</span>
                </NavLink>
              </li>
            </>}
          </ul>
        </nav>

        {/* Footer del sidebar: cerrar sesión */}
        <div className="sb-footer">
          <div className="footer-actions">
            <button
              onClick={handleLogout}
              className="logout-button"
              type="button"
              title="Cerrar sesión"
            >
              <i className="bx bx-log-out" />
              <span>Salir</span>
            </button>
          </div>
          {/* Crédito discreto del desarrollador (no compite con el logo de la sucursal). */}
          <p className="sb-credito">
            <img src="/img/sistemi-restaurante-icon.png" alt="" onError={(e) => { e.currentTarget.style.display = 'none'; }} />
            <span>SISTEMI Restaurante</span>
          </p>
        </div>
      </aside>

      {/* Backdrop para cerrar tocando fuera (solo en móvil) */}
      <div
        className={`backdrop ${isSidebarOpen ? 'show' : ''}`}
        onClick={() => setIsSidebarOpen(false)}
        aria-hidden="true"
      />

      {/* Botón hamburguesa (solo móvil) */}
      <button
        type="button"
        className="mobile-trigger"
        onClick={() => setIsSidebarOpen(true)}
        aria-label="Abrir menú"
        aria-expanded={isSidebarOpen}
        aria-controls="sidebar-menu"
      >
        <i className="bx bx-menu"></i>
      </button>

      {/* Contenido */}
      <main className="admin-content">
        {/* Barra de usuario arriba */}
        <header className="userbar">
          <div className="actions">
            {isAdmin && <button className="icon-btn" title={`${avisosPOS} avisos pendientes del punto de venta`} aria-label={`${avisosPOS} avisos pendientes del punto de venta`} onClick={() => navigate('/Finanzas/Dashboard')}>
              <i className="bx bx-bell"></i>{avisosPOS > 0 && <span className="userbar-notification-count">{avisosPOS > 99 ? '99+' : avisosPOS}</span>}
            </button>}
          </div>
          <div className="user-chip">
            <img src="/img/perfilusuario.png" alt="perfil-usuario" />
            <div className="meta">
              <strong>{username}</strong>
              <small>{me.role === 'superadmin' ? 'Superadministrador' : 'Administrador'}</small>
            </div>
          </div>
        </header>

        <div className="content-card">
          <Outlet />
        </div>
      </main>
    </div>
  );
}

export default DashboardLayout;

