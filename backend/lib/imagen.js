// Detección de imágenes por su contenido (firma de bytes), no por la extensión ni por el
// tipo que declara el navegador. Solo formatos raster seguros para logos: JPEG, PNG y WEBP.
// SVG queda excluido a propósito (puede contener scripts).

const LOGO_MAX_BYTES = 5 * 1024 * 1024;

/** Devuelve 'image/jpeg' | 'image/png' | 'image/webp' o null si no es una imagen válida. */
function detectarImagen(buf) {
  if (!Buffer.isBuffer(buf) || buf.length < 16) return null;
  // JPEG: FF D8 FF … y termina en FF D9 (se tolera relleno al final).
  if (buf[0] === 0xff && buf[1] === 0xd8 && buf[2] === 0xff) {
    const cola = buf.subarray(Math.max(0, buf.length - 64));
    return cola.includes(Buffer.from([0xff, 0xd9])) ? 'image/jpeg' : null;
  }
  // PNG: firma de 8 bytes + primer bloque IHDR con ancho/alto > 0.
  if (buf.subarray(0, 8).equals(Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]))) {
    if (buf.subarray(12, 16).toString('ascii') !== 'IHDR' || buf.length < 24) return null;
    return buf.readUInt32BE(16) > 0 && buf.readUInt32BE(20) > 0 ? 'image/png' : null;
  }
  // WEBP: "RIFF" <tamaño> "WEBP" y un bloque VP8 / VP8L / VP8X.
  if (buf.subarray(0, 4).toString('ascii') === 'RIFF' && buf.subarray(8, 12).toString('ascii') === 'WEBP') {
    return /^VP8[ LX]$/.test(buf.subarray(12, 16).toString('ascii')) ? 'image/webp' : null;
  }
  return null;
}

module.exports = { LOGO_MAX_BYTES, detectarImagen };
