-- 099_bodega_equipos_autorizados.sql
-- Equipos autorizados para despachar y recibir mercadería de Bodega Central.
--   * El equipo se registra por ubicación (Bodega Central o sucursal) y uso (Despacho, Recepcion o Ambos).
--   * Se autoriza con un código de un solo uso válido 15 minutos; en la base solo se guardan hashes SHA-256
--     del código y de la llave del equipo (la llave viaja en una cookie HttpOnly, Secure, SameSite=Strict).
--   * La exigencia se activa por ubicación (bodega_equipos_exigencia), no por la cantidad de equipos activos.
--   * Los traslados, recepciones y devoluciones guardan el equipo usado.
-- Aditiva e idempotente; no modifica históricos.
BEGIN;
CREATE TABLE IF NOT EXISTS bodega_equipos_autorizados (
    id text PRIMARY KEY,
    nombre text NOT NULL CHECK (length(btrim(nombre)) BETWEEN 1 AND 80),
    ubicacion_id text NOT NULL,
    uso text NOT NULL CHECK (uso IN ('Despacho', 'Recepcion', 'Ambos')),
    llave_hash text NULL,
    codigo_hash text NULL,
    codigo_expira timestamptz NULL,
    activo boolean NOT NULL DEFAULT true,
    creado_por text NOT NULL,
    creado timestamptz NOT NULL DEFAULT now(),
    autorizado timestamptz NULL,
    ultimo_uso timestamptz NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_bodega_equipos_llave ON bodega_equipos_autorizados(llave_hash) WHERE llave_hash IS NOT NULL;
CREATE UNIQUE INDEX IF NOT EXISTS ux_bodega_equipos_codigo ON bodega_equipos_autorizados(codigo_hash) WHERE codigo_hash IS NOT NULL;

-- Exigencia por ubicación: configuración administrativa independiente de cuántos equipos activos existan.
-- Sin fila (o exigir = false) la ubicación opera como antes; deshabilitar equipos no desactiva la exigencia.
CREATE TABLE IF NOT EXISTS bodega_equipos_exigencia (
    ubicacion_id text PRIMARY KEY,
    exigir boolean NOT NULL DEFAULT false,
    actualizado_por text NOT NULL,
    actualizado timestamptz NOT NULL DEFAULT now()
);

ALTER TABLE inventario_traslados ADD COLUMN IF NOT EXISTS equipo_despacho_id text NULL REFERENCES bodega_equipos_autorizados(id);
ALTER TABLE inventario_traslado_recepciones ADD COLUMN IF NOT EXISTS equipo_id text NULL REFERENCES bodega_equipos_autorizados(id);
ALTER TABLE inventario_devoluciones_bodega ADD COLUMN IF NOT EXISTS equipo_id text NULL REFERENCES bodega_equipos_autorizados(id);
COMMIT;
