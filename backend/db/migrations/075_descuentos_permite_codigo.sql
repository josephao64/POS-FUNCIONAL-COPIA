-- 075_descuentos_permite_codigo.sql
-- Permite controlar por regla/usuario si el descuento habilita uso directo por código en POS
-- o únicamente autorización con usuario y contraseña. Migración aditiva e idempotente.

ALTER TABLE pos_descuentos
  ADD COLUMN IF NOT EXISTS permite_codigo boolean NOT NULL DEFAULT true;
