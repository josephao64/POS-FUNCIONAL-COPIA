import React, { useEffect, useId, useRef, useState } from 'react';
import { buscarProveedores } from '../../services/data';

// Autocompletar proveedores. Las compras admiten texto libre; pagos a facturas requieren proveedor catalogado.
export default function ProveedorAutocomplete({ value, onChange, soloCatalogo = false, disabled, id }) {
  const [texto, setTexto] = useState(value?.nombre || '');
  const [opciones, setOpciones] = useState([]);
  const [abierto, setAbierto] = useState(false);
  const ref = useRef(null);
  const listId = useId();

  useEffect(() => { setTexto(value?.nombre || ''); }, [value?.id, value?.nombre]);
  useEffect(() => {
    if (!abierto) return undefined;
    const t = setTimeout(() => { buscarProveedores(texto).then(setOpciones).catch(() => setOpciones([])); }, 200);
    return () => clearTimeout(t);
  }, [texto, abierto]);
  useEffect(() => {
    const fuera = (e) => { if (ref.current && !ref.current.contains(e.target)) setAbierto(false); };
    document.addEventListener('mousedown', fuera);
    return () => document.removeEventListener('mousedown', fuera);
  }, []);

  const escribir = (e) => {
    setTexto(e.target.value);
    setAbierto(true);
    onChange({ id: null, nombre: e.target.value, diasCredito: null }); // al escribir se pierde la selección
  };
  const elegir = (p) => { setTexto(p.nombre); setAbierto(false); onChange({ id: p.id, nombre: p.nombre, diasCredito: p.diasCredito }); };
  const exacto = opciones.find((p) => p.nombre.trim().toLowerCase() === texto.trim().toLowerCase());

  return (
    <div className="ct-auto" ref={ref}>
      <input id={id} value={texto} onChange={escribir} onFocus={() => setAbierto(true)} onBlur={() => { if (!value?.id && exacto) elegir(exacto); else setAbierto(false); }} disabled={disabled}
        placeholder="Escribe para buscar…" autoComplete="off" role="combobox" aria-controls={listId} aria-expanded={abierto ? "true" : "false"} aria-autocomplete="list" />
      {value?.id && <span className="ct-auto-ok" title="Proveedor del catálogo">✓</span>}
      {!disabled && texto.trim() && !value?.id && !abierto && !soloCatalogo && <small className="prod-auto-nuevo">Pendiente de revisar</small>}
      {abierto && !disabled && (
        <ul className="ct-auto-list" role="listbox" id={listId}>
          {opciones.map((p) => (
            <li key={p.id} role="option" aria-selected={value?.id === p.id}>
              <button type="button" onPointerDown={(e) => { e.preventDefault(); elegir(p); }} onClick={() => elegir(p)}>
                <b>{p.nombre}</b>{p.nombreComercial && <span> · {p.nombreComercial}</span>}<small>{p.diasCredito} días de crédito</small>
              </button>
            </li>
          ))}
          {!opciones.length && <li className="ct-auto-vacio">{soloCatalogo ? 'Sin coincidencias en el catálogo. Selecciona un proveedor con facturas pendientes.' : 'Sin coincidencias: se registrará con el nombre escrito.'}</li>}
        </ul>
      )}
    </div>
  );
}
