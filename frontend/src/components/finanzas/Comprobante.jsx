// Comprobantes (factura, recibo, vale, boleta): adjuntar desde el celular y mostrar su estado.
// Los archivos se conservan 30 días (política de retención); después solo queda el aviso.
import React, { useEffect, useRef, useState } from 'react';
import Swal from 'sweetalert2';
import { useSucursalActiva } from '../../context/SucursalActivaContext';
import './ui.css';

const MAX_BYTES = 10 * 1024 * 1024;
const TIPOS_OK = /^image\/|^application\/pdf$/;

/** Reduce fotos grandes del celular (máx. 1600 px, JPEG) para que suban rápido. Si no se puede, deja el original. */
async function comprimir(file) {
  if (!/^image\/(jpeg|png|webp)$/.test(file.type) || file.size < 600 * 1024) return file;
  try {
    const bmp = await createImageBitmap(file);
    const k = Math.min(1, 1600 / Math.max(bmp.width, bmp.height));
    const c = document.createElement('canvas');
    c.width = Math.round(bmp.width * k); c.height = Math.round(bmp.height * k);
    c.getContext('2d').drawImage(bmp, 0, 0, c.width, c.height);
    const blob = await new Promise((r) => c.toBlob(r, 'image/jpeg', 0.82));
    if (!blob || blob.size >= file.size) return file;
    return new File([blob], (file.name || 'comprobante').replace(/\.\w+$/, '') + '.jpg', { type: 'image/jpeg' });
  } catch { return file; }
}

/**
 * Botones grandes para el celular: "Tomar foto" abre la cámara; "Adjuntar comprobante" abre galería/archivos.
 * `archivo` es el File elegido (aún sin subir); `url` el comprobante ya guardado.
 */
export function AdjuntarComprobante({ archivo, url, onChange, disabled, ayuda = 'Foto de la factura, recibo, vale o comprobante de pago.' }) {
  // El cajero solo ve los botones; la ayuda y la conservación son información del administrador.
  const { isAdmin } = useSucursalActiva() || {};
  const camara = useRef(null);
  const galeria = useRef(null);
  const [preview, setPreview] = useState('');
  useEffect(() => {
    if (!archivo || !/^image\//.test(archivo.type)) { setPreview(''); return undefined; }
    const u = URL.createObjectURL(archivo);
    setPreview(u);
    return () => URL.revokeObjectURL(u);
  }, [archivo]);

  const elegir = async (e) => {
    const f = e.target.files?.[0];
    e.target.value = ''; // permite volver a elegir el mismo archivo
    if (!f) return;
    if (!TIPOS_OK.test(f.type)) return Swal.fire('Comprobante', 'Usa una foto o un PDF.', 'warning');
    const listo = await comprimir(f);
    if (listo.size > MAX_BYTES) return Swal.fire('Comprobante', 'El archivo supera 10 MB.', 'warning');
    onChange(listo);
  };

  if (disabled) return url ? <ComprobanteLink url={url} /> : null;
  return (
    <div className="fx-adjunto">
      <input ref={camara} type="file" accept="image/*" capture="environment" hidden onChange={elegir} />
      <input ref={galeria} type="file" accept="image/*,application/pdf" hidden onChange={elegir} />
      {archivo ? (
        <div className="fx-adjunto-elegido">
          {preview ? <img src={preview} alt="Vista previa del comprobante" /> : <span className="fx-adjunto-icono" aria-hidden="true">📄</span>}
          <span className="fx-adjunto-nombre">{archivo.name || 'Comprobante'}</span>
          <button type="button" className="fx-link" onClick={() => onChange(null)}>Quitar</button>
        </div>
      ) : url ? (
        <div className="fx-adjunto-elegido"><ComprobanteLink url={url} /><button type="button" className="fx-link" onClick={() => galeria.current?.click()}>Cambiar</button></div>
      ) : null}
      {!archivo && !url && <>
        <div className="fx-adjunto-botones">
          <button type="button" className="fx-btn fx-btn--primary" onClick={() => camara.current?.click()}>📷 Tomar foto</button>
          <button type="button" className="fx-btn" onClick={() => galeria.current?.click()}>📎 Adjuntar comprobante</button>
        </div>
        {isAdmin && <small className="fx-adjunto-ayuda">{ayuda} El comprobante se conserva durante 30 días.</small>}
      </>}
    </div>
  );
}

const cache = new Map();
/** Enlace al comprobante o aviso de que se eliminó por la política de retención. */
export function ComprobanteLink({ url, texto = 'Ver comprobante' }) {
  const { isAdmin } = useSucursalActiva() || {};
  const [info, setInfo] = useState(() => cache.get(url) || null);
  useEffect(() => {
    if (!url || cache.has(url)) return;
    let vivo = true;
    fetch(`${url}/info`).then((r) => (r.ok ? r.json() : null)).then((j) => {
      const d = j?.data || { eliminado: false };
      cache.set(url, d);
      if (vivo) setInfo(d);
    }).catch(() => {});
    return () => { vivo = false; };
  }, [url]);
  if (!url) return null;
  if (info?.eliminado) {
    return <span className="fx-adjunto-eliminado" title={isAdmin && info.eliminadoAt ? `Eliminado el ${new Date(info.eliminadoAt).toLocaleDateString('es-GT')}` : undefined}>
      {isAdmin ? 'Comprobante eliminado por política de retención (30 días)' : 'Comprobante no disponible'}</span>;
  }
  return <a href={url} target="_blank" rel="noreferrer">{texto}</a>;
}
