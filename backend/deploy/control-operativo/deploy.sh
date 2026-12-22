#!/usr/bin/env bash
# Se ejecuta en el servidor (usuario deploy) desde el workflow de GitHub Actions.
# Idempotente: crea .env y la base solo la primera vez; las migraciones las aplica la API al arrancar.
# Espera en /home/deploy/control-operativo: docker-compose.yml, schema.sql, deploy.sh e image.tar.gz.
set -euo pipefail
cd /home/deploy/control-operativo

DB=control_operativo
DB_USER=control_operativo

if [ ! -f .env ]; then
  umask 077
  {
    printf 'DB_PASSWORD=%s\n' "$(openssl rand -hex 24)"
    printf 'JWT_SECRET=%s\n' "$(openssl rand -hex 48)"
    printf 'ALLOWED_ORIGINS=%s\n' "https://control-operativo.sistemi.com.gt"
  } > .env
  chmod 600 .env
  echo "creado .env (contenido no mostrado)"
fi

docker network inspect proxy >/dev/null 2>&1 || { echo "falta la red docker 'proxy'" >&2; exit 1; }

gunzip -c image.tar.gz | docker load
rm -f image.tar.gz

docker compose up -d postgres
for i in $(seq 1 30); do
  if docker compose exec -T postgres pg_isready -U "$DB_USER" -d "$DB" >/dev/null 2>&1; then break; fi
  sleep 2
done
docker compose exec -T postgres pg_isready -U "$DB_USER" -d "$DB"

# schema.sql solo en una base vacía; una base existente se conserva (y se respalda antes de migrar).
if [ "$(docker compose exec -T postgres psql -U "$DB_USER" -d "$DB" -tAc "SELECT to_regclass('public.usuarios') IS NULL")" = "t" ]; then
  docker compose exec -T postgres psql -U "$DB_USER" -d "$DB" -v ON_ERROR_STOP=1 < schema.sql
else
  echo "base existente: se respalda y se conserva; las migraciones pendientes las aplica la API al arrancar"
  bash ./backup-db.sh
fi

docker compose up -d api

# La API aplica migraciones al arrancar: esperar a que responda sana antes de dar el deploy por bueno.
for i in $(seq 1 30); do
  if docker compose exec -T api wget -qO- http://127.0.0.1:8080/api/health >/dev/null 2>&1; then
    echo "API sana"
    docker image prune -f >/dev/null
    docker compose ps
    exit 0
  fi
  sleep 3
done
echo "la API no respondió sana; últimos logs:" >&2
docker compose logs --tail 60 api >&2
exit 1
