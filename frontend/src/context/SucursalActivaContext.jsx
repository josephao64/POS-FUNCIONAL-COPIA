import React, { createContext, useContext, useEffect, useMemo, useState, useCallback } from 'react';
import { useMe } from '../hooks/useMe';
import { useSucursales } from '../hooks/useSucursales';
import { setSucursalContexto } from '../services/api';

const Context = createContext(null);
// Valor de la sucursal global que significa "todas las sucursales" (solo administrador).
export const TODAS = 'all';

export function SucursalActivaProvider({ children }) {
  const me = useMe();
  const sucursales = useSucursales();
  const isSuperadmin = me.role === 'superadmin';
  const isAdmin = ['admin', 'superadmin'].includes(me.role);
  const [adminSucursalId, setAdminSucursalId] = useState('');

  // Al iniciar sesión el administrador empieza siempre en "Todas las sucursales".
  useEffect(() => {
    if (!me.loaded || !isSuperadmin || !sucursales.length) return;
    setAdminSucursalId(prev => (prev === TODAS || sucursales.some(s => s.id === prev) ? prev : TODAS));
  }, [me.loaded, isSuperadmin, sucursales]);

  const sucursalId = isSuperadmin ? adminSucursalId : (me.sucursalId || '');
  // Se fija durante el render (no en un efecto) para que las pantallas hijas ya consulten con la sucursal correcta.
  // El cajero no lo necesita: la API siempre lo limita a su sucursal asignada.
  setSucursalContexto(isSuperadmin ? sucursalId : '');
  const setSucursalId = useCallback(id => {
    if (!isSuperadmin || (id !== TODAS && !sucursales.some(s => s.id === id))) return;
    setAdminSucursalId(id);
  }, [isSuperadmin, sucursales]);
  // Objeto completo de la sucursal activa (nombre, logoUrl…) para encabezados y menú.
  const sucursalActiva = useMemo(() => sucursales.find(s => s.id === sucursalId) || null, [sucursales, sucursalId]);
  // todas: el administrador eligió "Todas las sucursales" (vistas consolidadas). El cajero nunca.
  const todas = isSuperadmin && sucursalId === TODAS;
  const nombreSucursal = todas ? 'Todas las sucursales' : (sucursalActiva?.nombre || '');
  // Sucursales que las pantallas pueden ofrecer: todas en vista global; solo la actual si hay una elegida.
  const sucursalesDisponibles = useMemo(() => (todas ? sucursales : sucursales.filter(s => s.id === sucursalId)), [todas, sucursales, sucursalId]);
  const value = useMemo(() => ({ sucursalId, sucursalActiva, setSucursalId, sucursales, sucursalesDisponibles, isAdmin, me, loaded: me.loaded, todas, nombreSucursal }),
    [sucursalId, sucursalActiva, setSucursalId, sucursales, sucursalesDisponibles, isAdmin, me, todas, nombreSucursal]);
  return <Context.Provider value={value}>{children}</Context.Provider>;
}

export function useSucursalActiva() {
  const value = useContext(Context);
  if (!value) throw new Error('useSucursalActiva requiere SucursalActivaProvider');
  return value;
}
