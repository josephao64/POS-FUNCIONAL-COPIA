import { useEffect, useState } from 'react';
import { listSucursales } from '../services/data';

// Avisar a todos los useSucursales (menú lateral, selectores…) que la lista cambió,
// p. ej. después de guardar un logo, para que se recarguen sin F5.
const EVENTO = 'sucursales:changed';
export const notificarSucursalesCambiadas = () => window.dispatchEvent(new Event(EVENTO));

export function useSucursales() {
  const [sucursales, setSucursales] = useState([]);
  useEffect(() => {
    let vivo = true;
    const cargar = () => listSucursales()
      .then((rows) => vivo && setSucursales(rows.map((v) => ({
        id: v.id,
        nombre: v.ubicacion || v.nombre || v.id,
        ubicacion: v.ubicacion || '',
        logoUrl: v.logoUrl || null,
        activo: v.activo !== false,
      }))))
      .catch(console.error);
    cargar();
    window.addEventListener(EVENTO, cargar);
    return () => { vivo = false; window.removeEventListener(EVENTO, cargar); };
  }, []);
  return sucursales;
}
