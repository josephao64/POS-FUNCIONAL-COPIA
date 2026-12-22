import { useEffect, useState, useCallback } from 'react';
import { listCierres, listSucursales } from '../services/data';

export function useCuadres({ fecha, sucursalId }) {
  const [cuadres, setCuadres] = useState([]);
  const [sucursalesMap, setSucursalesMap] = useState({});
  const [sucursalesList, setSucursalesList] = useState([]);

  const obtenerCuadres = useCallback(async () => {
    if (!sucursalId) { setCuadres([]); return; }
    const filtros = { fecha: fecha || undefined };
    if (sucursalId && sucursalId !== 'all') filtros.sucursalId = sucursalId;
    setCuadres(await listCierres(filtros));
  }, [fecha, sucursalId]);

  useEffect(() => {
    listSucursales().then((rows) => {
      const ubic = {};
      rows.forEach((s) => {
        ubic[s.id] = s.ubicacion || s.nombre || 'Sin lugar';
      });
      setSucursalesMap(ubic);
      setSucursalesList(rows
        .map((s) => ({ id: s.id, nombre: s.ubicacion || s.nombre || 'Sin nombre' }))
        .sort((a, b) => a.nombre.localeCompare(b.nombre)));
    }).catch(console.error);
  }, []);

  useEffect(() => { obtenerCuadres().catch(console.error); }, [obtenerCuadres]);

  return { cuadres, sucursalesList, sucursalesMap, refetch: obtenerCuadres };
}
