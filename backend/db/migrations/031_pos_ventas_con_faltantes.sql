BEGIN;

-- Registra por línea los insumos que faltaron cuando una persona administradora
-- autorizó completar una venta preparada con existencias insuficientes.
ALTER TABLE pos_venta_items
  ADD COLUMN IF NOT EXISTS faltantes_snapshot JSONB NOT NULL DEFAULT '[]'::jsonb;
ALTER TABLE pos_venta_items
  ADD COLUMN IF NOT EXISTS autorizado_por TEXT REFERENCES usuarios(uid);

COMMIT;
