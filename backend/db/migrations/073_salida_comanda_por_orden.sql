ALTER TABLE comandas ADD COLUMN IF NOT EXISTS salida_orden text
  CHECK (salida_orden IN ('Pantalla', 'Impresion', 'Ambos'));
