BEGIN;

-- ============================================================================
-- 064_rol_abastecimiento.sql
-- Migración aditiva e idempotente: habilita el rol 'abastecimiento' en la
-- restricción CHECK de usuarios. No altera productos ni modifica registros.
-- ============================================================================
ALTER TABLE usuarios DROP CONSTRAINT IF EXISTS usuarios_role_check;
ALTER TABLE usuarios ADD CONSTRAINT usuarios_role_check
  CHECK (role IN ('superadmin','admin','viewer','cocina','inventario','abastecimiento'));

COMMIT;
