-- 008: liquidación del efectivo de cada cierre (qué pasó con el dinero después del turno).
-- Incremental: no borra datos. El cierre del cajero no cambia; esto es seguimiento posterior.
BEGIN;

CREATE TABLE IF NOT EXISTS liquidaciones (
  id TEXT PRIMARY KEY DEFAULT gen_random_uuid()::text,
  -- Relación obligatoria con el cierre de origen (y sus datos al momento de registrar).
  cierre_id TEXT NOT NULL REFERENCES cierres(id),
  sucursal_id TEXT NOT NULL REFERENCES sucursales(id),
  turno_id TEXT REFERENCES turnos(id),
  fecha_cierre DATE NOT NULL,
  tipo TEXT NOT NULL CHECK (tipo IN ('deposito','duena','proveedor','otro','reserva')),
  monto NUMERIC(14,2) NOT NULL CHECK (monto > 0),
  fecha_at TIMESTAMPTZ NOT NULL,                 -- fecha/hora real del movimiento
  banco TEXT NOT NULL DEFAULT '',
  referencia TEXT NOT NULL DEFAULT '',
  recibio TEXT NOT NULL DEFAULT '',              -- persona que recibió (entrega a la dueña)
  beneficiario TEXT NOT NULL DEFAULT '',
  tipo_pago TEXT NOT NULL DEFAULT '',            -- tipo de "otro pago autorizado"
  descripcion TEXT NOT NULL DEFAULT '',
  forma_pago TEXT,
  proveedor_id TEXT REFERENCES proveedores(id),
  archivo_url TEXT NOT NULL DEFAULT '',          -- foto/archivo de la boleta
  observacion TEXT NOT NULL DEFAULT '',
  detalle JSONB NOT NULL DEFAULT '{}'::jsonb,    -- p. ej. facturas pagadas con saldo anterior/nuevo
  estado TEXT NOT NULL DEFAULT 'Registrado' CHECK (estado IN ('Registrado','Anulado')),
  created_by JSONB NOT NULL,
  created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  anulado_por JSONB,
  anulado_at TIMESTAMPTZ,
  anulado_motivo TEXT
);
CREATE INDEX IF NOT EXISTS liquidaciones_cierre_idx ON liquidaciones(cierre_id);
CREATE INDEX IF NOT EXISTS liquidaciones_sucursal_fecha_idx ON liquidaciones(sucursal_id, fecha_at);

-- Una sola transacción por movimiento: el depósito o el pago real quedan ligados a su liquidación.
ALTER TABLE depositos ADD COLUMN IF NOT EXISTS liquidacion_id TEXT REFERENCES liquidaciones(id);
ALTER TABLE pagos ADD COLUMN IF NOT EXISTS liquidacion_id TEXT REFERENCES liquidaciones(id);
CREATE INDEX IF NOT EXISTS pagos_liquidacion_idx ON pagos(liquidacion_id);

-- Estado de liquidación derivado (no se guarda aparte). Efectivo del cierre = lo que contó el cajero.
DROP VIEW IF EXISTS v_cierres_liquidacion;
CREATE VIEW v_cierres_liquidacion AS
SELECT c.id AS cierre_id, c.sucursal_id, c.fecha, c.turno_id, c.username, c.cierre_at, c.estado,
       x.efectivo,
       COALESCE(l.aplicado, 0) AS aplicado,
       x.efectivo - COALESCE(l.aplicado, 0) AS pendiente,
       CASE WHEN COALESCE(l.aplicado, 0) <= 0 AND x.efectivo > 0 THEN 'Pendiente'
            WHEN COALESCE(l.aplicado, 0) < x.efectivo THEN 'Parcial'
            ELSE 'Liquidado' END AS estado_liquidacion
  FROM cierres c
  CROSS JOIN LATERAL (SELECT COALESCE((c.totales->>'efectivoContado')::numeric,
                                      NULLIF(c.arqueo->0->>'efectivoManual', '')::numeric, 0) AS efectivo) x
  LEFT JOIN (SELECT cierre_id, SUM(monto) AS aplicado FROM liquidaciones WHERE estado = 'Registrado' GROUP BY cierre_id) l
         ON l.cierre_id = c.id;
COMMIT;
