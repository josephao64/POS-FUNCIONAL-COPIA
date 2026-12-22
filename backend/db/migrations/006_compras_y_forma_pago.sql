-- 006: compras del turno (con productos), forma de pago de los pagos y datos de sistema
-- capturados por el administrador. Incremental e idempotente: no borra datos.
BEGIN;

-- Solo los pagos en efectivo salen de la caja. Los existentes eran todos en efectivo.
ALTER TABLE pagos ADD COLUMN IF NOT EXISTS forma_pago TEXT NOT NULL DEFAULT 'Efectivo';
DO $$ BEGIN IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname='pagos_forma_pago_valida') THEN
  ALTER TABLE pagos ADD CONSTRAINT pagos_forma_pago_valida CHECK (forma_pago IN ('Efectivo','Tarjeta','Transferencia','Cheque'));
END IF; END $$;

-- Compras registradas por el cajero en el cierre de su turno.
--   Contado + Efectivo  → genera un pago (salida de caja) ligado al turno.
--   Crédito            → genera una cuenta por pagar con vencimiento por días de crédito.
CREATE TABLE IF NOT EXISTS compras (
  id TEXT PRIMARY KEY DEFAULT gen_random_uuid()::text,
  sucursal_id TEXT NOT NULL REFERENCES sucursales(id),
  apertura_id TEXT REFERENCES aperturas(id),
  cierre_id TEXT REFERENCES cierres(id),
  proveedor_id TEXT REFERENCES proveedores(id),
  proveedor_nombre TEXT NOT NULL,
  documento TEXT NOT NULL DEFAULT '',
  fecha DATE NOT NULL,
  tipo TEXT NOT NULL CHECK (tipo IN ('Contado','Crédito')),
  forma_pago TEXT CHECK (forma_pago IS NULL OR forma_pago IN ('Efectivo','Tarjeta','Transferencia','Cheque')),
  observaciones TEXT NOT NULL DEFAULT '',
  total NUMERIC(14,2) NOT NULL CHECK (total > 0),
  pago_id TEXT REFERENCES pagos(id),
  cuenta_por_pagar_id TEXT REFERENCES cuentas_por_pagar(id),
  created_by TEXT REFERENCES usuarios(uid),
  created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  CHECK ((tipo='Contado' AND forma_pago IS NOT NULL) OR (tipo='Crédito' AND forma_pago IS NULL))
);
CREATE INDEX IF NOT EXISTS compras_apertura_idx ON compras(apertura_id);
CREATE INDEX IF NOT EXISTS compras_cierre_idx ON compras(cierre_id);
CREATE INDEX IF NOT EXISTS compras_sucursal_fecha_idx ON compras(sucursal_id, fecha);

CREATE TABLE IF NOT EXISTS compra_items (
  id BIGSERIAL PRIMARY KEY,
  compra_id TEXT NOT NULL REFERENCES compras(id) ON DELETE CASCADE,
  producto TEXT NOT NULL,
  cantidad NUMERIC(12,3) NOT NULL CHECK (cantidad > 0),
  precio_unitario NUMERIC(14,2) NOT NULL CHECK (precio_unitario >= 0),
  subtotal NUMERIC(14,2) NOT NULL CHECK (subtotal >= 0)
);
CREATE INDEX IF NOT EXISTS compra_items_compra_idx ON compra_items(compra_id);

-- Quién y cuándo capturó los datos del sistema (POS) en la revisión administrativa.
ALTER TABLE cierres ADD COLUMN IF NOT EXISTS sistema_registrado_por JSONB;
ALTER TABLE cierres ADD COLUMN IF NOT EXISTS sistema_registrado_at TIMESTAMPTZ;

-- Pagos generados al cerrar un cuadre (compras de contado, pagos a proveedor): permite
-- revertirlos limpiamente si el administrador habilita el cuadre para corrección.
ALTER TABLE pagos ADD COLUMN IF NOT EXISTS origen_cierre_id TEXT REFERENCES cierres(id);
CREATE INDEX IF NOT EXISTS pagos_origen_cierre_idx ON pagos(origen_cierre_id);

-- Un cuadre cerrado no se modifica. Solo el administrador lo pasa a 'Corrección'
-- y el cajero que lo registró lo corrige y lo vuelve a cerrar.
ALTER TABLE cierres DROP CONSTRAINT IF EXISTS cierres_estado_valido;
ALTER TABLE cierres ADD CONSTRAINT cierres_estado_valido CHECK (estado IS NULL OR estado IN ('Abierto','Cerrado','Corrección'));

-- Trazabilidad del cuadre: cerrado, habilitado para corrección, corregido, datos de sistema.
CREATE TABLE IF NOT EXISTS cierre_eventos (
  id BIGSERIAL PRIMARY KEY,
  cierre_id TEXT NOT NULL REFERENCES cierres(id),
  accion TEXT NOT NULL,
  actor_uid TEXT REFERENCES usuarios(uid),
  actor_nombre TEXT NOT NULL DEFAULT '',
  detalle JSONB NOT NULL DEFAULT '{}'::jsonb,
  created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS cierre_eventos_cierre_idx ON cierre_eventos(cierre_id, created_at);

-- Turno abierto por error y sin movimientos: el administrador lo anula (no se borra).
ALTER TABLE aperturas ADD COLUMN IF NOT EXISTS anulada_por JSONB;
ALTER TABLE aperturas ADD COLUMN IF NOT EXISTS anulada_at TIMESTAMPTZ;
ALTER TABLE aperturas ADD COLUMN IF NOT EXISTS anulada_motivo TEXT;
ALTER TABLE aperturas DROP CONSTRAINT IF EXISTS aperturas_estado_check;
ALTER TABLE aperturas DROP CONSTRAINT IF EXISTS apertura_estado_fechas;
ALTER TABLE aperturas ADD CONSTRAINT apertura_estado_fechas CHECK (
  (estado='Abierto' AND cierre_at IS NULL AND cierre_id IS NULL) OR
  (estado='Cerrado' AND cierre_at IS NOT NULL AND cierre_id IS NOT NULL) OR
  (estado='Anulada' AND cierre_id IS NULL AND anulada_at IS NOT NULL));
COMMIT;
