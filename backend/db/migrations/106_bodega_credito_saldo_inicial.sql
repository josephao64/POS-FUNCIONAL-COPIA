-- Bodega Central · Saldo inicial de las cuentas de sucursales.
-- Deuda inicial: se registra como un cargo sin traslado ni recepción, por lo que admite abonos, ajustes y compensaciones.
-- Saldo a favor inicial: crédito disponible que la compensación automática aplica a los cargos de la sucursal.
-- Sin movimientos de inventario ni costos. Un solo saldo inicial activo por sucursal.
-- Requiere 063_bodega_central_integral.sql. Aplicación manual por entorno ANTES de activar el código.
BEGIN;

-- El cargo de deuda inicial no tiene traslado ni recepción. Los cargos por recepción siguen exigiéndolos.
ALTER TABLE inventario_credito_cargos ALTER COLUMN traslado_id DROP NOT NULL;
ALTER TABLE inventario_credito_cargos ALTER COLUMN recepcion_id DROP NOT NULL;
ALTER TABLE inventario_credito_cargos DROP CONSTRAINT IF EXISTS inventario_credito_cargos_origen_chk;
ALTER TABLE inventario_credito_cargos ADD CONSTRAINT inventario_credito_cargos_origen_chk
    CHECK ((traslado_id IS NULL) = (recepcion_id IS NULL));

-- Ajuste por compensación con saldo inicial a favor.
DO $$
DECLARE r record;
BEGIN
    FOR r IN SELECT conname FROM pg_constraint
             WHERE conrelid = 'inventario_credito_ajustes'::regclass AND contype = 'c'
               AND pg_get_constraintdef(oid) ILIKE '%tipo%Devolucion%'
    LOOP
        EXECUTE format('ALTER TABLE inventario_credito_ajustes DROP CONSTRAINT %I', r.conname);
    END LOOP;
END $$;
ALTER TABLE inventario_credito_ajustes ADD CONSTRAINT inventario_credito_ajustes_tipo_check
    CHECK (tipo IN ('Devolucion','Correccion','Anulacion','SaldoInicial'));

CREATE TABLE IF NOT EXISTS inventario_credito_saldos_iniciales (
    id text PRIMARY KEY,
    sucursal_id text NOT NULL REFERENCES sucursales(id),
    operacion_id text NOT NULL UNIQUE,
    tipo text NOT NULL CHECK (tipo IN ('Deuda','AFavor')),
    monto numeric(14,2) NOT NULL CHECK (monto > 0),
    fecha_corte date NOT NULL,
    observaciones text NOT NULL DEFAULT '' CHECK (length(observaciones) <= 500),
    cargo_id text NULL REFERENCES inventario_credito_cargos(id),
    disponible numeric(14,2) NOT NULL DEFAULT 0 CHECK (disponible >= 0 AND disponible <= monto),
    estado text NOT NULL DEFAULT 'Activo' CHECK (estado IN ('Activo','Anulado')),
    actor_uid text NOT NULL REFERENCES usuarios(uid),
    creado timestamptz NOT NULL DEFAULT now(),
    corregido_por text NULL REFERENCES usuarios(uid),
    corregido_at timestamptz NULL,
    anulado_por text NULL REFERENCES usuarios(uid),
    anulado_at timestamptz NULL,
    motivo_anulacion text NULL CHECK (motivo_anulacion IS NULL OR length(btrim(motivo_anulacion)) BETWEEN 1 AND 300),
    CHECK ((tipo = 'Deuda') = (cargo_id IS NOT NULL)),
    CHECK (tipo = 'AFavor' OR disponible = 0),
    CHECK ((estado = 'Anulado') = (anulado_at IS NOT NULL))
);
CREATE UNIQUE INDEX IF NOT EXISTS inventario_credito_saldo_inicial_activo_uq
    ON inventario_credito_saldos_iniciales(sucursal_id) WHERE estado = 'Activo';

-- Historial: registro, correcciones, compensaciones del saldo a favor y anulación. No se borra.
CREATE TABLE IF NOT EXISTS inventario_credito_saldo_inicial_eventos (
    id bigserial PRIMARY KEY,
    saldo_inicial_id text NOT NULL REFERENCES inventario_credito_saldos_iniciales(id),
    tipo text NOT NULL CHECK (tipo IN ('Registro','Correccion','Compensacion','Anulacion')),
    monto_anterior numeric(14,2) NOT NULL DEFAULT 0,
    monto_nuevo numeric(14,2) NOT NULL DEFAULT 0,
    cargo_id text NULL REFERENCES inventario_credito_cargos(id),
    detalle text NOT NULL DEFAULT '',
    actor_uid text NOT NULL REFERENCES usuarios(uid),
    creado timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS inventario_credito_saldo_inicial_eventos_idx
    ON inventario_credito_saldo_inicial_eventos(saldo_inicial_id, creado);

COMMIT;
