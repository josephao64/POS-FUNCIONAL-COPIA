-- Seguridad de contraseñas (el hash sigue siendo bcrypt en password_hash).
--   failed_attempts / locked_until : bloqueo temporal tras intentos fallidos consecutivos.
--   token_version                  : va dentro del JWT; al cambiar o restablecer la contraseña se incrementa
--                                    y las sesiones emitidas antes dejan de ser válidas.
--   password_changed_at            : fecha del último cambio/restablecimiento (informativa).
--   must_change_password           : DebeCambiarContrasena; obliga a cambiarla al iniciar sesión.
-- Solo agrega columnas con valores por defecto: no altera usuarios ni contraseñas existentes.
BEGIN;
ALTER TABLE usuarios ADD COLUMN IF NOT EXISTS failed_attempts INT NOT NULL DEFAULT 0;
ALTER TABLE usuarios ADD COLUMN IF NOT EXISTS locked_until TIMESTAMPTZ;
ALTER TABLE usuarios ADD COLUMN IF NOT EXISTS token_version INT NOT NULL DEFAULT 0;
ALTER TABLE usuarios ADD COLUMN IF NOT EXISTS password_changed_at TIMESTAMPTZ;
ALTER TABLE usuarios ADD COLUMN IF NOT EXISTS must_change_password BOOLEAN NOT NULL DEFAULT false;
COMMIT;
