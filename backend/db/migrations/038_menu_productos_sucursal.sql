BEGIN;

-- Conserva el menú actual como punto de partida para cada local; desde ahora
-- los cambios posteriores se guardan por sucursal.
CREATE TABLE IF NOT EXISTS productos_menu_sucursal (
  sucursal_id TEXT NOT NULL REFERENCES sucursales(id) ON DELETE CASCADE,
  producto_id TEXT NOT NULL REFERENCES productos(id) ON DELETE CASCADE,
  categoria TEXT NOT NULL DEFAULT '',
  vendible BOOLEAN NOT NULL DEFAULT false,
  actualizado_por TEXT,
  actualizado_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  PRIMARY KEY (sucursal_id, producto_id)
);

INSERT INTO productos_menu_sucursal (sucursal_id, producto_id, categoria, vendible)
SELECT s.id, p.id, COALESCE(p.categoria, ''), COALESCE(p.vendible, false)
FROM sucursales s
CROSS JOIN productos p
ON CONFLICT (sucursal_id, producto_id) DO NOTHING;

CREATE INDEX IF NOT EXISTS productos_menu_sucursal_producto_idx
  ON productos_menu_sucursal (producto_id, sucursal_id);

COMMIT;
