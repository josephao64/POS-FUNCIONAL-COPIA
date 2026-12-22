import React, { useEffect, useId, useRef, useState } from 'react';
import { buscarTiposGasto } from '../../services/data';

export default function TipoGastoAutocomplete({ value, tipoId, onChange, disabled }) {
  const [opciones, setOpciones] = useState([]);
  const [abierto, setAbierto] = useState(false);
  const ref = useRef(null);
  const listId = useId();
  useEffect(() => {
    if (!abierto) return undefined;
    let vigente = true;
    const t = setTimeout(() => buscarTiposGasto(value).then((r) => { if (vigente) setOpciones(r); }).catch(() => { if (vigente) setOpciones([]); }), 200);
    return () => { vigente = false; clearTimeout(t); };
  }, [value, abierto]);
  useEffect(() => {
    const cerrar = (e) => { if (ref.current && !ref.current.contains(e.target)) setAbierto(false); };
    document.addEventListener('mousedown', cerrar);
    return () => document.removeEventListener('mousedown', cerrar);
  }, []);
  const exacto = opciones.find((t) => t.nombre.trim().toLowerCase() === String(value || '').trim().toLowerCase());
  return <div className="prod-auto" ref={ref}>
    <input value={value || ''} disabled={disabled} maxLength={120} role="combobox" aria-label="Tipo de gasto o pago" aria-expanded={abierto} aria-controls={listId}
      placeholder="Buscar o escribir tipo" onChange={(e) => { onChange({ tipo: e.target.value, tipoId: null }); setAbierto(true); }} onFocus={() => setAbierto(true)} onBlur={() => { if (!tipoId && exacto) onChange({ tipo: exacto.nombre, tipoId: exacto.id }); }} />
    {!disabled && value && !tipoId && !abierto && <small className="prod-auto-nuevo">No catalogado: pendiente de revisar</small>}
    {abierto && !disabled && <ul id={listId} role="listbox" className="prod-auto-lista">
      {opciones.map((t) => <li key={t.id} role="option" aria-selected={t.id === tipoId}><button type="button" onPointerDown={(e) => { e.preventDefault(); onChange({ tipo: t.nombre, tipoId: t.id }); setAbierto(false); }}
        onClick={() => { onChange({ tipo: t.nombre, tipoId: t.id }); setAbierto(false); }}>{t.nombre}</button></li>)}
      {value && !opciones.some((t) => t.nombre.toLowerCase() === value.trim().toLowerCase()) && <li className="prod-auto-libre"><button type="button" onPointerDown={(e) => { e.preventDefault(); setAbierto(false); }} onClick={() => setAbierto(false)}>Usar “{value}” (no catalogado)</button></li>}
    </ul>}
  </div>;
}
