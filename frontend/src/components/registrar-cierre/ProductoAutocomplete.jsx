import React, { useEffect, useId, useRef, useState } from 'react';
import { buscarProductos } from '../../services/data';

// Autocompletar de productos del catálogo. Si el producto no existe se puede escribir igual:
// queda "no catalogado" (productoId null) para que el administrador decida si lo agrega.
export default function ProductoAutocomplete({ value, productoId, onChange, disabled }) {
  const [opciones, setOpciones] = useState([]);
  const [abierto, setAbierto] = useState(false);
  const ref = useRef(null);
  const listId = useId();

  useEffect(() => {
    if (!abierto || String(value || '').trim().length < 2) { setOpciones([]); return undefined; }
    let vigente = true;
    const t = setTimeout(() => { buscarProductos(value).then((r) => { if (vigente) setOpciones(r); }).catch(() => { if (vigente) setOpciones([]); }); }, 200);
    return () => { vigente = false; clearTimeout(t); };
  }, [value, abierto]);
  useEffect(() => {
    const fuera = (e) => { if (ref.current && !ref.current.contains(e.target)) setAbierto(false); };
    document.addEventListener('mousedown', fuera);
    return () => document.removeEventListener('mousedown', fuera);
  }, []);

  const exacto = opciones.find((p) => p.nombre.trim().toLowerCase() === String(value || '').trim().toLowerCase());
  return (
    <div className="prod-auto" ref={ref}>
      <input value={value} disabled={disabled} maxLength={200} aria-label="Producto" role="combobox" aria-expanded={abierto} aria-controls={listId}
        placeholder="Buscar o escribir producto"
        onChange={(e) => { onChange({ producto: e.target.value, productoId: null }); setAbierto(true); }}
        onFocus={() => setAbierto(true)}
        onBlur={() => { if (!productoId && exacto) onChange({ producto: exacto.nombre, productoId: exacto.id }); }} />
      {!disabled && value && !productoId && !exacto && !abierto && <small className="prod-auto-nuevo">No catalogado: se reporta igual</small>}
      {abierto && !disabled && (opciones.length > 0 || value) && (
        <ul id={listId} role="listbox" className="prod-auto-lista">
          {opciones.map((p) => (
            <li key={p.id} role="option" aria-selected={p.id === productoId}>
              <button type="button" onPointerDown={(e) => { e.preventDefault(); onChange({ producto: p.nombre, productoId: p.id }); setAbierto(false); }} onClick={() => { onChange({ producto: p.nombre, productoId: p.id }); setAbierto(false); }}>
                {p.nombre}<small>{[p.unidad, p.categoria].filter(Boolean).join(' · ')}</small></button>
            </li>))}
          {value && !exacto && <li className="prod-auto-libre"><button type="button" onPointerDown={(e) => { e.preventDefault(); setAbierto(false); }} onClick={() => setAbierto(false)}>
            Usar “{value}” (no está en el catálogo)</button></li>}
        </ul>)}
    </div>
  );
}
