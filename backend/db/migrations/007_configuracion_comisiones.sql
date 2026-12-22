-- 007: configuración global (comisiones de tarjeta y PedidosYa). Incremental: no borra datos.
-- El porcentaje se descuenta del bruto vendido para estimar lo que realmente depositan
-- el procesador de tarjetas y PedidosYa. Cada cuadre guarda el porcentaje con que se calculó.
BEGIN;
CREATE TABLE IF NOT EXISTS configuracion (
  clave TEXT PRIMARY KEY,
  valor JSONB NOT NULL,
  updated_by JSONB,
  updated_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
INSERT INTO configuracion (clave, valor) VALUES
  ('comision_tarjeta', '0'::jsonb),
  ('comision_pedidosya', '0'::jsonb)
ON CONFLICT (clave) DO NOTHING;
COMMIT;
