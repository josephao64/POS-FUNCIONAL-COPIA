import React, { useEffect, useId, useRef, useState } from 'react';
import './ui.css';

/** Ayuda contextual ⓘ: se muestra al pasar el mouse (escritorio) y al tocar el ícono (teléfono). */
export default function InfoTip({ texto, etiqueta = 'Más información' }) {
  const [abierto, setAbierto] = useState(false);
  const ref = useRef(null);
  const id = useId();
  useEffect(() => {
    if (!abierto) return undefined;
    const fuera = (e) => { if (ref.current && !ref.current.contains(e.target)) setAbierto(false); };
    const esc = (e) => { if (e.key === 'Escape') setAbierto(false); };
    document.addEventListener('pointerdown', fuera);
    document.addEventListener('keydown', esc);
    return () => { document.removeEventListener('pointerdown', fuera); document.removeEventListener('keydown', esc); };
  }, [abierto]);
  return (
    <span className={`fx-infotip${abierto ? ' fx-infotip--abierto' : ''}`} ref={ref}>
      <button type="button" className="fx-infotip-btn" aria-label={etiqueta} aria-describedby={id} aria-expanded={abierto}
        onClick={(e) => { e.preventDefault(); e.stopPropagation(); setAbierto((v) => !v); }}>ⓘ</button>
      <span role="tooltip" id={id} className="fx-infotip-texto">{texto}</span>
    </span>
  );
}
