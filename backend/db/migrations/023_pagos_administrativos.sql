BEGIN;
CREATE TABLE IF NOT EXISTS pagos_administrativos (
  id TEXT PRIMARY KEY DEFAULT gen_random_uuid()::text,
  fecha DATE NOT NULL,
  sucursal_id TEXT NOT NULL REFERENCES sucursales(id),
  tipo TEXT NOT NULL,
  beneficiario TEXT NOT NULL,
  descripcion TEXT NOT NULL DEFAULT '',
  monto NUMERIC(14,2) NOT NULL CHECK (monto > 0),
  forma_pago TEXT NOT NULL,
  pagado_por TEXT NOT NULL CHECK (pagado_por IN ('Sucursal','Propietaria','Cuenta bancaria del negocio')),
  referencia TEXT NOT NULL DEFAULT '',
  archivo_url TEXT NOT NULL DEFAULT '',
  observacion TEXT NOT NULL DEFAULT '',
  cuenta_por_pagar_id TEXT REFERENCES cuentas_por_pagar(id),
  apertura_id TEXT REFERENCES aperturas(id),
  cuenta_bancaria_id TEXT REFERENCES cuentas_bancarias(id),
  pago_id TEXT REFERENCES pagos(id),
  created_by TEXT NOT NULL REFERENCES usuarios(uid),
  created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
ALTER TABLE pagos ADD COLUMN IF NOT EXISTS pago_administrativo_id TEXT REFERENCES pagos_administrativos(id);
CREATE INDEX IF NOT EXISTS pagos_administrativos_fecha_idx ON pagos_administrativos(fecha,sucursal_id);
CREATE INDEX IF NOT EXISTS pagos_administrativos_cxp_idx ON pagos_administrativos(cuenta_por_pagar_id);
COMMIT;
