ALTER TABLE area_preparacion_sucursal
  ADD COLUMN IF NOT EXISTS tono_alerta TEXT NOT NULL DEFAULT 'Clasico' CHECK (tono_alerta IN ('Clasico','Campana','Ascendente')),
  ADD COLUMN IF NOT EXISTS intervalo_ms INTEGER NOT NULL DEFAULT 2200 CHECK (intervalo_ms BETWEEN 1000 AND 60000),
  ADD COLUMN IF NOT EXISTS volumen_alerta INTEGER NOT NULL DEFAULT 60 CHECK (volumen_alerta BETWEEN 0 AND 100);
