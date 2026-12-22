BEGIN;

CREATE TABLE IF NOT EXISTS pos_incidencias (
  id TEXT PRIMARY KEY DEFAULT gen_random_uuid()::text,
  venta_id TEXT NOT NULL UNIQUE REFERENCES pos_ventas(id),
  sucursal_id TEXT NOT NULL REFERENCES sucursales(id),
  cajero_uid TEXT NOT NULL REFERENCES usuarios(uid),
  tipo TEXT NOT NULL DEFAULT 'Excepción de inventario',
  detalle JSONB NOT NULL DEFAULT '[]'::jsonb,
  estado TEXT NOT NULL DEFAULT 'Pendiente' CHECK (estado IN ('Pendiente','En revisión','Resuelta')),
  resuelta_por TEXT REFERENCES usuarios(uid),
  resuelta_at TIMESTAMPTZ,
  created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  updated_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS pos_incidencias_sucursal_estado_fecha_idx
  ON pos_incidencias(sucursal_id, estado, created_at DESC);

COMMIT;
