#!/usr/bin/env bash
# Ejecutar en el servidor como deploy, dentro de /home/deploy/taqueria
set -euo pipefail
cd /home/deploy/taqueria
if [ ! -f .env ]; then
  umask 077
  printf 'DB_PASSWORD=%s\n' "$(openssl rand -hex 24)" > .env
  chmod 600 .env
  echo "creado .env (contenido no mostrado)"
fi
docker compose up -d postgres
for i in $(seq 1 30); do
  if docker compose exec -T postgres pg_isready -U taqueria -d taqueria >/dev/null 2>&1; then break; fi
  sleep 2
done
docker compose exec -T postgres pg_isready -U taqueria -d taqueria
# schema.sql solo en una base vacía. Una base existente NO se recrea: la API aplica
# las migraciones incrementales de db/migrations al iniciar (scripts/migrate.js).
if [ "$(docker compose exec -T postgres psql -U taqueria -d taqueria -tAc "SELECT to_regclass('public.usuarios') IS NULL")" = "t" ]; then
  docker compose exec -T postgres psql -U taqueria -d taqueria -v ON_ERROR_STOP=1 < schema.sql
else
  echo "base existente: se conserva; migraciones pendientes las aplica la API al arrancar"
fi
docker compose ps
