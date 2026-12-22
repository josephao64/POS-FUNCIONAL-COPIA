// src/hooks/useCategorias.js
import { useEffect, useState, useCallback } from 'react';
import { getCategorias, saveCategorias } from '../services/data';

/**
 * Categorías de un ámbito (persistDocPath = nombre del ámbito, p. ej. "configuracion/categorias-cierre").
 * - Si nunca se guardaron, usa defaultCategorias y las guarda.
 * - Sin suscripción en tiempo real: usa refresh() tras cambios.
 */
export default function useCategorias(persistDocPath, options = {}) {
  const { defaultCategorias = ['General'] } = options;
  // Clave estable: evita re-ejecutar por un arreglo nuevo en cada render
  const defaultsKey = JSON.stringify(defaultCategorias);
  const [categorias, setCategorias] = useState([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState(null);

  const refresh = useCallback(async () => {
    if (!persistDocPath) { setLoading(false); return; }
    setLoading(true);
    try {
      const arr = await getCategorias(persistDocPath);
      if (arr == null) {
        const defaults = JSON.parse(defaultsKey);
        await saveCategorias(persistDocPath, defaults);
        setCategorias(defaults);
      } else {
        setCategorias(Array.isArray(arr) ? arr : []);
      }
    } catch (e) {
      console.error(e);
      setError(e);
    } finally {
      setLoading(false);
    }
  }, [persistDocPath, defaultsKey]);

  useEffect(() => { refresh(); }, [refresh]);

  // Guardado opcional (el modal ya persiste; no llamar ambos)
  const saveCategoriasFn = async (arr) => {
    if (!persistDocPath) throw new Error('persistDocPath requerido');
    await saveCategorias(persistDocPath, arr);
    setCategorias(arr);
  };

  return { categorias, setCategorias, loading, error, refresh, saveCategorias: saveCategoriasFn };
}
