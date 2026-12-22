-- Bodega Central · Etapa 7: anulación de abonos de cuentas de sucursales.
-- El abono y sus aplicaciones se conservan; la anulación se registra aparte y revierte el monto abonado de cada cargo.
-- Requiere 063_bodega_central_integral.sql. Aditiva e idempotente. Aplicación manual por entorno ANTES de activar el código.
BEGIN;

CREATE TABLE IF NOT EXISTS inventario_credito_abono_anulaciones (
    abono_id text PRIMARY KEY REFERENCES inventario_credito_abonos(id),
    monto numeric(14,2) NOT NULL CHECK (monto > 0),
    motivo text NOT NULL CHECK (length(btrim(motivo)) BETWEEN 1 AND 300),
    actor_uid text NOT NULL REFERENCES usuarios(uid),
    creado timestamptz NOT NULL DEFAULT now()
);

COMMIT;
