BEGIN;
ALTER TABLE usuarios ADD COLUMN IF NOT EXISTS last_login_at TIMESTAMPTZ;
CREATE TABLE IF NOT EXISTS usuario_auditoria (
  id BIGSERIAL PRIMARY KEY,
  usuario_uid TEXT NOT NULL REFERENCES usuarios(uid),
  actor_uid TEXT REFERENCES usuarios(uid),
  accion TEXT NOT NULL,
  detalle JSONB NOT NULL DEFAULT '{}'::jsonb,
  created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS usuario_auditoria_usuario_fecha ON usuario_auditoria(usuario_uid,created_at DESC);
COMMIT;
