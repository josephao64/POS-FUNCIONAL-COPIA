// backend/lib/password.js
// Política y hash de contraseñas. Se usa bcrypt (hash con sal, no reversible):
// en la base solo se guarda el hash; la contraseña nunca se registra ni se devuelve.
const bcrypt = require('bcryptjs');

const BCRYPT_COST = 10;
const MIN_LONGITUD = 10;
const MAX_BYTES = 72; // bcrypt ignora lo que pase de 72 bytes

/** Devuelve un mensaje de error si la contraseña no cumple la política; null si es válida. */
function validarPassword(password) {
  const p = String(password ?? '');
  if (p.length < MIN_LONGITUD) return `La contraseña debe tener al menos ${MIN_LONGITUD} caracteres.`;
  if (Buffer.byteLength(p, 'utf8') > MAX_BYTES) return 'La contraseña es demasiado larga (máximo 72 caracteres).';
  if (!p.trim()) return 'La contraseña no puede ser solo espacios.';
  return null;
}

const hashPassword = (password) => bcrypt.hash(String(password), BCRYPT_COST);

module.exports = { validarPassword, hashPassword, MIN_LONGITUD };
