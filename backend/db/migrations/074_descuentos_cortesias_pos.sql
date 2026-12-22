-- 074_descuentos_cortesias_pos.sql
-- Migración aditiva e idempotente para configuración administrativa de descuentos
-- y cortesías (100%) en POS con autorización por usuario/contraseña.
-- Conserva íntegros todos los registros históricos de pos_ventas.

CREATE TABLE IF NOT EXISTS pos_descuentos (
    id text PRIMARY KEY DEFAULT gen_random_uuid()::text,
    sucursal_id text NULL REFERENCES sucursales(id) ON DELETE CASCADE,
    codigo text NOT NULL,
    nombre text NOT NULL,
    porcentaje numeric(5,2) NOT NULL CHECK (porcentaje > 0 AND porcentaje <= 100),
    activo boolean NOT NULL DEFAULT true,
    aplica_todos_admins boolean NOT NULL DEFAULT false,
    created_by text NULL REFERENCES usuarios(uid) ON DELETE SET NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now()
);

CREATE UNIQUE INDEX IF NOT EXISTS pos_descuentos_alcance_codigo_uq
    ON pos_descuentos (COALESCE(sucursal_id, '__global__'), upper(btrim(codigo)));

CREATE INDEX IF NOT EXISTS pos_descuentos_sucursal_activo_idx
    ON pos_descuentos (sucursal_id, activo);

CREATE TABLE IF NOT EXISTS pos_descuento_usuarios (
    descuento_id text NOT NULL REFERENCES pos_descuentos(id) ON DELETE CASCADE,
    usuario_uid text NOT NULL REFERENCES usuarios(uid) ON DELETE CASCADE,
    created_at timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (descuento_id, usuario_uid)
);

CREATE INDEX IF NOT EXISTS pos_descuento_usuarios_uid_idx
    ON pos_descuento_usuarios (usuario_uid);

ALTER TABLE pos_ventas
    ADD COLUMN IF NOT EXISTS descuento_id text NULL REFERENCES pos_descuentos(id) ON DELETE SET NULL,
    ADD COLUMN IF NOT EXISTS descuento_codigo text NOT NULL DEFAULT '',
    ADD COLUMN IF NOT EXISTS descuento_nombre text NOT NULL DEFAULT '',
    ADD COLUMN IF NOT EXISTS descuento_porcentaje numeric(5,2) NOT NULL DEFAULT 0,
    ADD COLUMN IF NOT EXISTS descuento_monto numeric(14,2) NOT NULL DEFAULT 0,
    ADD COLUMN IF NOT EXISTS es_cortesia boolean NOT NULL DEFAULT false,
    ADD COLUMN IF NOT EXISTS descuento_autorizado_por text NULL REFERENCES usuarios(uid) ON DELETE SET NULL,
    ADD COLUMN IF NOT EXISTS descuento_autorizado_nombre text NOT NULL DEFAULT '',
    ADD COLUMN IF NOT EXISTS descuento_motivo text NOT NULL DEFAULT '';

ALTER TABLE pos_ventas DROP CONSTRAINT IF EXISTS pos_ventas_total_check;
ALTER TABLE pos_ventas ADD CONSTRAINT pos_ventas_total_check CHECK (total >= 0::numeric);

ALTER TABLE pos_ventas DROP CONSTRAINT IF EXISTS pos_ventas_forma_pago_check;
ALTER TABLE pos_ventas ADD CONSTRAINT pos_ventas_forma_pago_check
    CHECK (forma_pago = ANY (ARRAY['Efectivo'::text, 'Tarjeta'::text, 'Transferencia'::text, 'PedidosYa'::text, 'Cortesia'::text]));

ALTER TABLE pos_ventas DROP CONSTRAINT IF EXISTS pos_ventas_descuento_check;
ALTER TABLE pos_ventas ADD CONSTRAINT pos_ventas_descuento_check
    CHECK (descuento_porcentaje >= 0::numeric AND descuento_porcentaje <= 100::numeric AND descuento_monto >= 0::numeric AND descuento_monto <= subtotal);

CREATE INDEX IF NOT EXISTS pos_ventas_cortesia_idx
    ON pos_ventas (sucursal_id, created_at DESC)
    WHERE es_cortesia = true OR descuento_monto > 0;
