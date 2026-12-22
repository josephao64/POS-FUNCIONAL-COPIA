CREATE TABLE IF NOT EXISTS dashboard_preferencias (
    usuario_uid text NOT NULL REFERENCES usuarios(uid) ON DELETE CASCADE,
    dashboard text NOT NULL CHECK (dashboard IN ('operacion', 'bodega')),
    configuracion_json jsonb NOT NULL DEFAULT '{}'::jsonb,
    updated_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT pk_dashboard_preferencias PRIMARY KEY (usuario_uid, dashboard),
    CONSTRAINT ck_dashboard_preferencias_json_object CHECK (jsonb_typeof(configuracion_json) = 'object')
);

COMMENT ON TABLE dashboard_preferencias IS 'Preferencias visuales por usuario autenticado y tipo de dashboard; no representa el aislamiento multiempresa.';
