BEGIN;

CREATE TABLE IF NOT EXISTS cocina_configuracion (
  sucursal_id TEXT PRIMARY KEY REFERENCES sucursales(id),
  sonido_nueva_orden BOOLEAN NOT NULL DEFAULT true,
  metodo_entrega TEXT NOT NULL DEFAULT 'Pantalla'
    CHECK (metodo_entrega IN ('Pantalla', 'Impresion', 'Ambos')),
  impresora_cocina TEXT NOT NULL DEFAULT '',
  impresora_cocina_modo TEXT NOT NULL DEFAULT 'Windows'
    CHECK (impresora_cocina_modo IN ('Windows', 'EscPosRaw', 'Tcp9100', 'Navegador')),
  origen_impresion TEXT NOT NULL DEFAULT 'Pos'
    CHECK (origen_impresion IN ('Pos', 'Cocina')),
  impresora_ventas TEXT NOT NULL DEFAULT '',
  impresora_ventas_modo TEXT NOT NULL DEFAULT 'Navegador'
    CHECK (impresora_ventas_modo IN ('Windows', 'EscPosRaw', 'Tcp9100', 'Navegador')),
  updated_at TIMESTAMPTZ NOT NULL DEFAULT now()
);

ALTER TABLE comandas ADD COLUMN IF NOT EXISTS impresa_at TIMESTAMPTZ;
ALTER TABLE comandas ADD COLUMN IF NOT EXISTS impresora_destino TEXT NOT NULL DEFAULT '';

COMMIT;
