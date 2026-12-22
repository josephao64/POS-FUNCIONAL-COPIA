-- PIN numérico de administrador (4 a 6 dígitos, solo se guarda su hash) para autorizar acciones en el POS,
-- por ejemplo cancelar una cuenta de mesa. Aditiva e idempotente.
ALTER TABLE usuarios ADD COLUMN IF NOT EXISTS pin_hash text;
ALTER TABLE usuarios ADD COLUMN IF NOT EXISTS pin_actualizado_at timestamptz;
