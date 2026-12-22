#!/bin/sh
set -eu

psql -X -v ON_ERROR_STOP=1 -q <<'SQL'
CREATE TABLE IF NOT EXISTS schema_migrations (
  nombre TEXT PRIMARY KEY,
  applied_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
SQL

set -- /migrations/*.sql
if [ ! -f "$1" ]; then
  echo "No se encontraron migraciones SQL."
  exit 0
fi

for migration in "$@"; do
  name=${migration##*/}
  case "$name" in
    *[!A-Za-z0-9_.-]*) echo "Nombre de migración inválido: $name" >&2; exit 1 ;;
  esac
  applied=$(psql -X -v ON_ERROR_STOP=1 -qAt \
    -c "SELECT EXISTS (SELECT 1 FROM schema_migrations WHERE nombre = '$name')")
  if [ "$applied" = "t" ]; then
    continue
  fi

  echo "Aplicando migración $name"
  psql -X -v ON_ERROR_STOP=1 -f "$migration"
  psql -X -v ON_ERROR_STOP=1 -q \
    -c "INSERT INTO schema_migrations(nombre) VALUES ('$name') ON CONFLICT DO NOTHING"
done

echo "Migraciones de PostgreSQL al día."
