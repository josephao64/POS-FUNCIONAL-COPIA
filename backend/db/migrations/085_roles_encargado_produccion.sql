BEGIN;

ALTER TABLE usuarios DROP CONSTRAINT IF EXISTS usuarios_role_check;
ALTER TABLE usuarios ADD CONSTRAINT usuarios_role_check CHECK (
    role IN ('superadmin', 'admin', 'viewer', 'cocina', 'inventario',
             'abastecimiento', 'encargado', 'produccion')
);

COMMIT;
