-- Primera etapa de pertenencia formal. No habilita múltiples empresas.
-- Todas las sucursales y catálogos actuales pertenecen a UNA empresa confirmada.
-- La columna sucursales.empresa sigue siendo una etiqueta histórica, no un tenant.
BEGIN;

CREATE TABLE IF NOT EXISTS empresas (
    id TEXT PRIMARY KEY,
    nombre TEXT NOT NULL,
    CONSTRAINT empresas_despliegue_actual_ck CHECK (id = 'empresa-principal')
);
INSERT INTO empresas(id, nombre) VALUES ('empresa-principal', 'EMPRESA PRINCIPAL')
ON CONFLICT (id) DO NOTHING;

DO $migration$
DECLARE tabla TEXT;
BEGIN
    FOREACH tabla IN ARRAY ARRAY[
        'sucursales', 'usuarios', 'productos', 'producto_grupos',
        'categorias_productos', 'recetas', 'proveedores', 'dashboard_preferencias'
    ] LOOP
        EXECUTE format('ALTER TABLE %I ADD COLUMN IF NOT EXISTS empresa_id TEXT NOT NULL DEFAULT %L',
            tabla, 'empresa-principal');
        IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid = to_regclass(tabla)
            AND conname = tabla || '_empresa_id_fk') THEN
            EXECUTE format('ALTER TABLE %I ADD CONSTRAINT %I FOREIGN KEY (empresa_id) REFERENCES empresas(id) ON DELETE RESTRICT',
                tabla, tabla || '_empresa_id_fk');
        END IF;
        EXECUTE format('CREATE INDEX IF NOT EXISTS %I ON %I (empresa_id)',
            tabla || '_empresa_id_idx', tabla);
    END LOOP;
END $migration$;

COMMIT;
