// src/App.js
import React from 'react';
import { Routes, Route, Navigate } from 'react-router-dom';
import 'sweetalert2/dist/sweetalert2.min.css';

import PrivateRoute from './auth/PrivateRoute.js'; // tu guard mejorado por token/exp/roles
import DashboardLayout from './components/nav-bar/DashboardLayout.js';
import { SucursalActivaProvider } from './context/SucursalActivaContext.jsx';

import Finanzas from './components/finanzas/Finanzas.js';
import CuadreTurno from './components/registrar-cierre/CuadreTurno.jsx';
import AperturaTurno from './components/registrar-cierre/AperturaTurno.jsx';
import Caja from './components/registrar-cierre/Caja.jsx';

import Sucursales from './components/sucursales/Sucursales.js';
import Usuarios from './components/usuarios/Usuarios.js';
import Bitacora from './components/bitacora/Bitacora.jsx';

import Agenda from './components/agenda/Agenda.jsx';
import Proveedores from './components/proveedores/Proveedores.jsx';
import Cierres from './components/cierres/Cierres.jsx';
import Bancos from './components/bancos/Bancos.jsx';
import PagosAdministrativos from './components/pagos-administrativos/PagosAdministrativos.jsx';
import Reportes from './components/reportes/Reportes.jsx';
import Resultados from './components/resultados/Resultados.jsx';
import CatalogoProductos from './components/productos/CatalogoProductos.jsx';
import RecetasProduccion from './components/productos/RecetasProduccion.jsx';
import ComprasGastos from './components/productos/ComprasGastos.jsx';
import MenuPOS from './components/productos/MenuPOS.jsx';
import VentasRecientes from './components/ventas/VentasRecientes.jsx';

import Login from './auth/Login'; // tu login
import CambiarContrasena from './auth/CambiarContrasena';

// El cajero OPERA (turno y cuadre); el administrador SUPERVISA y ADMINISTRA.
// La API aplica las mismas restricciones; esto solo evita mostrar pantallas ajenas al rol.
const SoloAdmin = ({ children }) => <PrivateRoute requiredRoles={['admin', 'superadmin']} redirectIfDenied="/Finanzas">{children}</PrivateRoute>;
const SoloSuperadmin = ({ children }) => <PrivateRoute requiredRoles={['superadmin']} redirectIfDenied="/Finanzas">{children}</PrivateRoute>;
const SoloCajero = ({ children }) => <PrivateRoute requiredRoles={['viewer', 'superadmin']} redirectIfDenied="/Finanzas/Cierres">{children}</PrivateRoute>;

export default function App() {
  return (
    <Routes>
      {/* Rutas públicas */}
      <Route path="/" element={<Login />} />
      <Route path="/login" element={<Login />} />
      {/* Cambio obligatorio de contraseña (DebeCambiarContrasena); requiere sesión */}
      <Route path="/cambiar-contrasena" element={<CambiarContrasena />} />

      {/* Rutas protegidas: Dashboard y anidadas */}
      <Route
        path="/Finanzas"
        element={
          <PrivateRoute>
            <SucursalActivaProvider><DashboardLayout /></SucursalActivaProvider>
          </PrivateRoute>
        }
      >
        {/* Inicio: Agenda para administrador, Caja para cajero. */}
        <Route index element={<Finanzas redirectToAgenda />} />
        <Route path="Dashboard" element={<SoloAdmin><Finanzas /></SoloAdmin>} />

        {/* Cajero: una sola entrada operativa. */}
        <Route path="Caja" element={<SoloCajero><Caja /></SoloCajero>} />
        <Route path="POS" element={<SoloCajero><Navigate to="/Finanzas/Caja" replace /></SoloCajero>} />
        <Route path="AperturaTurno" element={<SoloCajero><AperturaTurno /></SoloCajero>} />
        <Route path="RegistrarCierre" element={<SoloCajero><CuadreTurno /></SoloCajero>} />
        <Route path="HistorialCuadres" element={<SoloCajero><Navigate to="/Finanzas/Caja" replace /></SoloCajero>} />

        {/* Administrador: supervisión y administración */}
        <Route path="Cierres" element={<SoloAdmin><Cierres /></SoloAdmin>} />
        <Route path="Productos" element={<Navigate to="/Finanzas/ProductosNoTransformados" replace />} />
        <Route path="ProductosDirectos" element={<SoloAdmin><CatalogoProductos tipoProducto="NoTransformado" /></SoloAdmin>} />
        <Route path="ProductosPreparados" element={<SoloAdmin><CatalogoProductos tipoProducto="Transformado" /></SoloAdmin>} />
        <Route path="ProductosNoTransformados" element={<SoloAdmin><CatalogoProductos tipoProducto="NoTransformado" /></SoloAdmin>} />
        <Route path="ProductosTransformados" element={<SoloAdmin><CatalogoProductos tipoProducto="Transformado" /></SoloAdmin>} />
        <Route path="Insumos" element={<SoloAdmin><CatalogoProductos tipoProducto="Insumo" /></SoloAdmin>} />
        <Route path="Inventario" element={<SoloAdmin><CatalogoProductos inventario /></SoloAdmin>} />
        <Route path="MenuPOS" element={<SoloAdmin><MenuPOS /></SoloAdmin>} />
        <Route path="VentasRecientes" element={<VentasRecientes />} />
        <Route path="Recetas" element={<SoloAdmin><RecetasProduccion /></SoloAdmin>} />
        <Route path="ComprasGastos" element={<SoloAdmin><ComprasGastos /></SoloAdmin>} />
        <Route path="HistorialPagos" element={<SoloAdmin><Navigate to="/Finanzas/Reportes?r=pagos" replace /></SoloAdmin>} />
        {/* Depósitos forma parte de Bancos */}
        <Route path="Depositos" element={<Navigate to="/Finanzas/Bancos" replace />} />
        <Route path="Bancos" element={<SoloAdmin><Bancos /></SoloAdmin>} />
        <Route path="PagosAdministrativos" element={<SoloAdmin><PagosAdministrativos /></SoloAdmin>} />
        <Route path="Reportes" element={<SoloAdmin><Reportes /></SoloAdmin>} />
        <Route path="Resultados" element={<SoloAdmin><Resultados /></SoloAdmin>} />
        <Route path="Agenda" element={<SoloAdmin><Agenda /></SoloAdmin>} />
        <Route path="Proveedores" element={<SoloAdmin><Proveedores /></SoloAdmin>} />
        <Route path="Sucursales" element={<SoloSuperadmin><Sucursales /></SoloSuperadmin>} />
        <Route path="Usuarios" element={<SoloAdmin><Usuarios /></SoloAdmin>} />
        <Route path="Bitacora" element={<SoloSuperadmin><Bitacora /></SoloSuperadmin>} />

        {/* La captura de pagos se unificó en el cuadre (pestañas Compras y Gastos). */}
        <Route path="RegistrarPagos" element={<Navigate to="/Finanzas/RegistrarCierre" replace />} />
      </Route>

      {/* Fallback */}
      <Route path="*" element={<Navigate to="/login" replace />} />
    </Routes>
  );
}
