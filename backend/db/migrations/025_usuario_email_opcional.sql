-- El email de usuario pasa a ser opcional: sin email se guarda NULL.
-- Se conserva el índice único de email_lower (admite varios NULL) y los emails existentes.
BEGIN;
ALTER TABLE usuarios ALTER COLUMN email DROP NOT NULL;
ALTER TABLE usuarios ALTER COLUMN email DROP DEFAULT;
ALTER TABLE usuarios ALTER COLUMN email_lower DROP NOT NULL;
ALTER TABLE usuarios ALTER COLUMN email_lower DROP DEFAULT;
-- El login acepta nombre de usuario o correo: el nombre no puede repetirse (sin distinguir mayúsculas).
CREATE UNIQUE INDEX IF NOT EXISTS usuarios_username_lower_uq ON usuarios (lower(username));
COMMIT;
