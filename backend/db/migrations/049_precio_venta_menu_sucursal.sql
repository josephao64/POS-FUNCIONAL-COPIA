-- El precio aprobado en caja pertenece al local. NULL sigue usando el precio global.
ALTER TABLE productos_menu_sucursal
  ADD COLUMN IF NOT EXISTS precio_venta NUMERIC(14,2) CHECK (precio_venta >= 0);
