-- Módulo de Mesas Configurables y Cuentas Persistentes (migración aditiva e idempotente).
-- Conserva 100% de ventas, comandas, caja, inventario, recetas y usuarios existentes.
-- Decisiones operativas aprobadas:
--   1. Preparación antes del pago habilitada para mesas (comandas.venta_id nullable).
--   2. Consumo de inventario al enviar a preparación / confirmar entrega directa;
--      cancelación pre-preparación con reversión física autorizada por admin o merma;
--      cancelación post-preparación sin devolución automática (merma auditada).
--   3. Liberación automática solo al cumplir pago + entrega/cancelación de envíos;
--      si se cobra antes de entregar, pasa a Pagada manteniendo mesa_ocupada = true hasta Finalizar atención.
--   4. Un responsable por cuenta; transferencia auditada con autorización admin;
--      bloqueo de cierre de turno mientras el usuario tenga cuentas activas/ocupando mesa.
--   5. Conservación de precio aceptado al enviar; cambio de precio posterior solo con autorización admin + motivo.

BEGIN;

CREATE TABLE IF NOT EXISTS zonas_mesas (
    id TEXT PRIMARY KEY DEFAULT gen_random_uuid()::text,
    sucursal_id TEXT NOT NULL REFERENCES sucursales(id),
    nombre TEXT NOT NULL CHECK (btrim(nombre) <> ''),
    orden INT NOT NULL DEFAULT 0,
    activa BOOLEAN NOT NULL DEFAULT true,
    created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT now()
);

CREATE UNIQUE INDEX IF NOT EXISTS zonas_mesas_sucursal_nombre_uq
    ON zonas_mesas (sucursal_id, upper(btrim(nombre)));
CREATE INDEX IF NOT EXISTS zonas_mesas_sucursal_orden_idx
    ON zonas_mesas (sucursal_id, orden, nombre);

CREATE TABLE IF NOT EXISTS mesas_configuracion (
    sucursal_id TEXT PRIMARY KEY REFERENCES sucursales(id),
    habilitado BOOLEAN NOT NULL DEFAULT false,
    vista_pos_default TEXT NOT NULL DEFAULT 'Plano'
        CHECK (vista_pos_default IN ('Plano', 'Lista')),
    zona_inicial_id TEXT REFERENCES zonas_mesas(id) ON DELETE SET NULL,
    politica_preparar_antes_pago BOOLEAN NOT NULL DEFAULT true,
    politica_consumo TEXT NOT NULL DEFAULT 'AlEnviar'
        CHECK (politica_consumo IN ('AlEnviar')),
    politica_liberacion TEXT NOT NULL DEFAULT 'PagoYEntrega'
        CHECK (politica_liberacion IN ('PagoYEntrega')),
    politica_cierre_turno TEXT NOT NULL DEFAULT 'BloquearConPendientes'
        CHECK (politica_cierre_turno IN ('BloquearConPendientes')),
    politica_precio_enviado TEXT NOT NULL DEFAULT 'AutorizacionAdmin'
        CHECK (politica_precio_enviado IN ('AutorizacionAdmin')),
    version_politica INT NOT NULL DEFAULT 1 CHECK (version_politica >= 1),
    updated_by TEXT REFERENCES usuarios(uid),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS mesas (
    id TEXT PRIMARY KEY DEFAULT gen_random_uuid()::text,
    sucursal_id TEXT NOT NULL REFERENCES sucursales(id),
    zona_id TEXT NOT NULL REFERENCES zonas_mesas(id),
    codigo TEXT NOT NULL CHECK (btrim(codigo) <> ''),
    nombre TEXT NOT NULL CHECK (btrim(nombre) <> ''),
    capacidad INT CHECK (capacidad IS NULL OR capacidad > 0),
    forma TEXT NOT NULL DEFAULT 'Cuadrada'
        CHECK (forma IN ('Cuadrada', 'Redonda', 'Rectangular')),
    orden INT NOT NULL DEFAULT 0,
    activa BOOLEAN NOT NULL DEFAULT true,
    created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT now()
);

-- El código es único por sucursal incluyendo inactivas para proteger el historial;
-- para reutilizar un código se reactiva la mesa existente.
CREATE UNIQUE INDEX IF NOT EXISTS mesas_sucursal_codigo_uq
    ON mesas (sucursal_id, upper(btrim(codigo)));
CREATE INDEX IF NOT EXISTS mesas_sucursal_zona_orden_idx
    ON mesas (sucursal_id, zona_id, orden, codigo);

CREATE TABLE IF NOT EXISTS mesas_lotes_operaciones (
    operacion_id TEXT PRIMARY KEY,
    sucursal_id TEXT NOT NULL REFERENCES sucursales(id),
    solicitud_hash TEXT NOT NULL,
    resultado_json JSONB NOT NULL DEFAULT '[]'::jsonb,
    actor_uid TEXT REFERENCES usuarios(uid),
    created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS distribuciones_mesas (
    id TEXT PRIMARY KEY DEFAULT gen_random_uuid()::text,
    sucursal_id TEXT NOT NULL REFERENCES sucursales(id),
    zona_id TEXT NOT NULL REFERENCES zonas_mesas(id),
    estado TEXT NOT NULL CHECK (estado IN ('Borrador', 'Publicado')),
    ancho_ref INT NOT NULL DEFAULT 1200 CHECK (ancho_ref >= 400 AND ancho_ref <= 4000),
    alto_ref INT NOT NULL DEFAULT 760 CHECK (alto_ref >= 300 AND alto_ref <= 3000),
    version INT NOT NULL DEFAULT 1 CHECK (version >= 1),
    posiciones_json JSONB NOT NULL DEFAULT '[]'::jsonb,
    autor_uid TEXT REFERENCES usuarios(uid),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT now()
);

CREATE UNIQUE INDEX IF NOT EXISTS distribuciones_mesas_zona_estado_uq
    ON distribuciones_mesas (sucursal_id, zona_id, estado);

CREATE TABLE IF NOT EXISTS cuentas_mesa (
    id TEXT PRIMARY KEY DEFAULT gen_random_uuid()::text,
    numero BIGINT GENERATED BY DEFAULT AS IDENTITY NOT NULL,
    sucursal_id TEXT NOT NULL REFERENCES sucursales(id),
    mesa_id TEXT NOT NULL REFERENCES mesas(id),
    mesa_codigo_historico TEXT NOT NULL,
    mesa_nombre_historico TEXT NOT NULL,
    zona_nombre_historico TEXT NOT NULL DEFAULT '',
    responsable_uid TEXT NOT NULL REFERENCES usuarios(uid),
    creado_por_uid TEXT NOT NULL REFERENCES usuarios(uid),
    apertura_origen_id TEXT REFERENCES aperturas(id),
    estado TEXT NOT NULL DEFAULT 'Abierta'
        CHECK (estado IN ('Abierta', 'Pagada', 'Cancelada')),
    mesa_ocupada BOOLEAN NOT NULL DEFAULT true,
    version INT NOT NULL DEFAULT 1 CHECK (version >= 1),
    nota TEXT NOT NULL DEFAULT '',
    cliente TEXT NOT NULL DEFAULT '',
    nit TEXT NOT NULL DEFAULT 'CF',
    politica_snapshot_json JSONB NOT NULL DEFAULT '{}'::jsonb,
    venta_id TEXT REFERENCES pos_ventas(id),
    cobrado_por_uid TEXT REFERENCES usuarios(uid),
    apertura_cobro_id TEXT REFERENCES aperturas(id),
    operacion_apertura_id TEXT NOT NULL UNIQUE,
    operacion_cobro_id TEXT,
    abierta_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    pagada_at TIMESTAMPTZ,
    finalizada_at TIMESTAMPTZ,
    cancelada_at TIMESTAMPTZ,
    cancelada_por_uid TEXT REFERENCES usuarios(uid),
    cancelacion_motivo TEXT NOT NULL DEFAULT '',
    updated_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    CONSTRAINT cuentas_mesa_estado_ocupacion_check CHECK (
        (estado = 'Abierta' AND mesa_ocupada = true)
        OR estado = 'Pagada'
        OR (estado = 'Cancelada' AND mesa_ocupada = false)
    )
);

-- Garantía en base de datos: como máximo una cuenta ocupando cada mesa a la vez.
CREATE UNIQUE INDEX IF NOT EXISTS cuentas_mesa_unica_ocupada_uq
    ON cuentas_mesa (mesa_id) WHERE mesa_ocupada = true;

-- Garantía en base de datos: como máximo una venta cobrada por cuenta.
CREATE UNIQUE INDEX IF NOT EXISTS cuentas_mesa_venta_uq
    ON cuentas_mesa (venta_id) WHERE venta_id IS NOT NULL;

CREATE INDEX IF NOT EXISTS cuentas_mesa_sucursal_ocupada_idx
    ON cuentas_mesa (sucursal_id, mesa_ocupada, abierta_at DESC);
CREATE INDEX IF NOT EXISTS cuentas_mesa_responsable_ocupada_idx
    ON cuentas_mesa (sucursal_id, responsable_uid, mesa_ocupada);
CREATE INDEX IF NOT EXISTS cuentas_mesa_historial_idx
    ON cuentas_mesa (sucursal_id, abierta_at DESC, numero DESC);

CREATE TABLE IF NOT EXISTS envios_mesa (
    id TEXT PRIMARY KEY DEFAULT gen_random_uuid()::text,
    cuenta_id TEXT NOT NULL REFERENCES cuentas_mesa(id),
    sucursal_id TEXT NOT NULL REFERENCES sucursales(id),
    numero_envio INT NOT NULL CHECK (numero_envio > 0),
    operacion_id TEXT NOT NULL,
    solicitud_hash TEXT NOT NULL,
    actor_uid TEXT NOT NULL REFERENCES usuarios(uid),
    nota TEXT NOT NULL DEFAULT '',
    comanda_id TEXT REFERENCES comandas(id),
    requiere_cocina BOOLEAN NOT NULL DEFAULT false,
    tiene_directos BOOLEAN NOT NULL DEFAULT false,
    entregado_directo BOOLEAN NOT NULL DEFAULT false,
    entregado_at TIMESTAMPTZ,
    entregado_por_uid TEXT REFERENCES usuarios(uid),
    created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);

CREATE UNIQUE INDEX IF NOT EXISTS envios_mesa_cuenta_numero_uq
    ON envios_mesa (cuenta_id, numero_envio);
CREATE UNIQUE INDEX IF NOT EXISTS envios_mesa_cuenta_operacion_uq
    ON envios_mesa (cuenta_id, operacion_id);
CREATE INDEX IF NOT EXISTS envios_mesa_cuenta_idx
    ON envios_mesa (cuenta_id, created_at);

CREATE TABLE IF NOT EXISTS cuenta_mesa_items (
    id BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
    cuenta_id TEXT NOT NULL REFERENCES cuentas_mesa(id),
    envio_id TEXT REFERENCES envios_mesa(id),
    producto_id TEXT NOT NULL REFERENCES productos(id),
    producto_nombre TEXT NOT NULL,
    cantidad NUMERIC(14,3) NOT NULL CHECK (cantidad > 0),
    precio_unitario NUMERIC(14,2) NOT NULL CHECK (precio_unitario >= 0),
    precio_catalogo NUMERIC(14,2) NOT NULL DEFAULT 0 CHECK (precio_catalogo >= 0),
    costo_unitario NUMERIC(14,4) NOT NULL DEFAULT 0 CHECK (costo_unitario >= 0),
    subtotal NUMERIC(14,2) NOT NULL CHECK (subtotal >= 0),
    nota TEXT NOT NULL DEFAULT '',
    complemento_id TEXT REFERENCES productos(id),
    complemento_nombre TEXT,
    excluidos_json JSONB NOT NULL DEFAULT '[]'::jsonb,
    receta_snapshot JSONB NOT NULL DEFAULT '[]'::jsonb,
    preparacion_snapshot TEXT NOT NULL DEFAULT '',
    consumo_snapshot JSONB NOT NULL DEFAULT '[]'::jsonb,
    faltantes_snapshot JSONB NOT NULL DEFAULT '[]'::jsonb,
    inventario_consumido BOOLEAN NOT NULL DEFAULT false,
    requiere_cocina BOOLEAN NOT NULL DEFAULT false,
    estado TEXT NOT NULL DEFAULT 'Pendiente'
        CHECK (estado IN ('Pendiente', 'Enviado', 'Cancelado')),
    accion_consumo_cancelacion TEXT NOT NULL DEFAULT ''
        CHECK (accion_consumo_cancelacion IN ('', 'ReversionFisica', 'Merma')),
    cancelado_por_uid TEXT REFERENCES usuarios(uid),
    cancelado_motivo TEXT NOT NULL DEFAULT '',
    cancelado_at TIMESTAMPTZ,
    autorizado_por_uid TEXT REFERENCES usuarios(uid),
    autorizacion_motivo TEXT NOT NULL DEFAULT '',
    created_by_uid TEXT NOT NULL REFERENCES usuarios(uid),
    created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT now()
);

CREATE INDEX IF NOT EXISTS cuenta_mesa_items_cuenta_estado_idx
    ON cuenta_mesa_items (cuenta_id, estado, id);
CREATE INDEX IF NOT EXISTS cuenta_mesa_items_envio_idx
    ON cuenta_mesa_items (envio_id) WHERE envio_id IS NOT NULL;

CREATE TABLE IF NOT EXISTS cuentas_mesa_operaciones (
    operacion_id TEXT PRIMARY KEY,
    tipo TEXT NOT NULL,
    sucursal_id TEXT NOT NULL REFERENCES sucursales(id),
    cuenta_id TEXT REFERENCES cuentas_mesa(id),
    solicitud_hash TEXT NOT NULL,
    resultado_json JSONB NOT NULL DEFAULT '{}'::jsonb,
    actor_uid TEXT REFERENCES usuarios(uid),
    created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);

CREATE INDEX IF NOT EXISTS cuentas_mesa_operaciones_cuenta_idx
    ON cuentas_mesa_operaciones (cuenta_id, created_at DESC);

CREATE TABLE IF NOT EXISTS cuentas_mesa_eventos (
    id BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
    cuenta_id TEXT NOT NULL REFERENCES cuentas_mesa(id),
    sucursal_id TEXT NOT NULL REFERENCES sucursales(id),
    tipo TEXT NOT NULL,
    mesa_anterior_id TEXT REFERENCES mesas(id),
    mesa_anterior_label TEXT NOT NULL DEFAULT '',
    mesa_nueva_id TEXT REFERENCES mesas(id),
    mesa_nueva_label TEXT NOT NULL DEFAULT '',
    responsable_anterior_uid TEXT REFERENCES usuarios(uid),
    responsable_nuevo_uid TEXT REFERENCES usuarios(uid),
    actor_uid TEXT NOT NULL REFERENCES usuarios(uid),
    autorizado_por_uid TEXT REFERENCES usuarios(uid),
    motivo TEXT NOT NULL DEFAULT '',
    operacion_id TEXT NOT NULL DEFAULT '',
    detalle_json JSONB NOT NULL DEFAULT '{}'::jsonb,
    created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);

CREATE INDEX IF NOT EXISTS cuentas_mesa_eventos_cuenta_idx
    ON cuentas_mesa_eventos (cuenta_id, created_at, id);
CREATE INDEX IF NOT EXISTS cuentas_mesa_eventos_sucursal_fecha_idx
    ON cuentas_mesa_eventos (sucursal_id, created_at DESC);

-- Extensiones aditivas y opcionales sobre tablas existentes (compatibilidad 100% con datos antiguos)
ALTER TABLE pos_ventas ADD COLUMN IF NOT EXISTS cuenta_mesa_id TEXT REFERENCES cuentas_mesa(id);
ALTER TABLE pos_ventas ADD COLUMN IF NOT EXISTS mesa_id TEXT REFERENCES mesas(id);
ALTER TABLE pos_ventas ADD COLUMN IF NOT EXISTS mesa_codigo TEXT NOT NULL DEFAULT '';
ALTER TABLE pos_ventas ADD COLUMN IF NOT EXISTS mesa_nombre TEXT NOT NULL DEFAULT '';
ALTER TABLE pos_ventas ADD COLUMN IF NOT EXISTS responsable_atencion_uid TEXT REFERENCES usuarios(uid);

CREATE UNIQUE INDEX IF NOT EXISTS pos_ventas_cuenta_mesa_uq
    ON pos_ventas (cuenta_mesa_id) WHERE cuenta_mesa_id IS NOT NULL;

ALTER TABLE pos_venta_items ADD COLUMN IF NOT EXISTS cuenta_mesa_item_id BIGINT REFERENCES cuenta_mesa_items(id);

ALTER TABLE comandas ALTER COLUMN venta_id DROP NOT NULL;
ALTER TABLE comandas ADD COLUMN IF NOT EXISTS cuenta_mesa_id TEXT REFERENCES cuentas_mesa(id);
ALTER TABLE comandas ADD COLUMN IF NOT EXISTS envio_mesa_id TEXT REFERENCES envios_mesa(id);
ALTER TABLE comandas ADD COLUMN IF NOT EXISTS mesa_codigo TEXT NOT NULL DEFAULT '';
ALTER TABLE comandas ADD COLUMN IF NOT EXISTS mesa_nombre TEXT NOT NULL DEFAULT '';
ALTER TABLE comandas ADD COLUMN IF NOT EXISTS numero_envio INT;
ALTER TABLE comandas ADD COLUMN IF NOT EXISTS aviso_mesa TEXT NOT NULL DEFAULT '';

CREATE UNIQUE INDEX IF NOT EXISTS comandas_envio_mesa_uq
    ON comandas (envio_mesa_id) WHERE envio_mesa_id IS NOT NULL;
CREATE INDEX IF NOT EXISTS comandas_cuenta_mesa_idx
    ON comandas (cuenta_mesa_id) WHERE cuenta_mesa_id IS NOT NULL;

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'comandas_origen_check') THEN
        ALTER TABLE comandas ADD CONSTRAINT comandas_origen_check
            CHECK (venta_id IS NOT NULL OR cuenta_mesa_id IS NOT NULL);
    END IF;
END $$;

ALTER TABLE comanda_items ADD COLUMN IF NOT EXISTS cuenta_mesa_item_id BIGINT REFERENCES cuenta_mesa_items(id);
ALTER TABLE comanda_items ADD COLUMN IF NOT EXISTS cancelado BOOLEAN NOT NULL DEFAULT false;

ALTER TABLE inventario_movimientos ADD COLUMN IF NOT EXISTS cuenta_mesa_item_id BIGINT REFERENCES cuenta_mesa_items(id);
ALTER TABLE inventario_movimientos ADD COLUMN IF NOT EXISTS envio_mesa_id TEXT REFERENCES envios_mesa(id);

CREATE INDEX IF NOT EXISTS inventario_movimientos_cuenta_item_idx
    ON inventario_movimientos (cuenta_mesa_item_id) WHERE cuenta_mesa_item_id IS NOT NULL;

COMMIT;
