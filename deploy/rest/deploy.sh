#!/usr/bin/env bash
# Se ejecuta en el servidor (usuario deploy) desde .github/workflows/deploy-rest.yml.
# Idempotente: crea .env y el esquema solo la primera vez; luego aplica migraciones pendientes y reinicia la app.
# Espera en /home/deploy/rest: docker-compose.yml, deploy.sh, backup-db.sh, migrate-db.sh, schema.sql,
# migrations/ e image.tar.gz.
set -euo pipefail
cd /home/deploy/rest

release=${1:-}
[[ "$release" =~ ^[0-9a-f]{40}$ ]] || { echo "Indica el SHA completo de la versión." >&2; exit 1; }
umask 077

DB=control_operativo
DB_USER=control_operativo

if [ ! -f .env ]; then
  umask 077
  printf 'DB_PASSWORD=%s\n' "$(openssl rand -hex 24)" > .env
  chmod 600 .env
  echo "creado .env (contenido no mostrado)"
fi

docker network inspect proxy >/dev/null 2>&1 || { echo "falta la red docker 'proxy'" >&2; exit 1; }

previous_container=$(docker compose ps --all --quiet web)
previous_image=
if [ -n "$previous_container" ]; then
  previous_image=$(docker inspect --format '{{.Config.Image}}' "$previous_container")
fi

gunzip -c image.tar.gz | docker load
docker image inspect "control-operativo-web:$release" >/dev/null
rm -f image.tar.gz

docker compose up -d postgres
for i in $(seq 1 30); do
  if docker compose exec -T postgres pg_isready -U "$DB_USER" -d "$DB" >/dev/null 2>&1; then break; fi
  sleep 2
done
docker compose exec -T postgres pg_isready -U "$DB_USER" -d "$DB"

# schema.sql solo en una base vacía; una base existente se respalda antes de migrar.
fresh=$(docker compose exec -T postgres psql -U "$DB_USER" -d "$DB" -tAc "SELECT to_regclass('public.usuarios') IS NULL")
if [ "$fresh" = "t" ]; then
  docker compose exec -T postgres psql -U "$DB_USER" -d "$DB" -v ON_ERROR_STOP=1 -q < schema.sql
else
  bash ./backup-db.sh
fi

read_migrations() {
  docker compose exec -T postgres psql -X -v ON_ERROR_STOP=1 -U "$DB_USER" -d "$DB" -At \
    -c "SELECT nombre FROM schema_migrations ORDER BY nombre"
}
schema_unchanged=false
if [ "$fresh" = "f" ] && before=$(read_migrations); then
  can_compare=true
else
  can_compare=false
fi

docker compose run --rm migrate
if [ "$can_compare" = true ] && after=$(read_migrations) && [ "$before" = "$after" ]; then
  schema_unchanged=true
fi

wait_for_web() {
  for i in $(seq 1 30); do
    if docker exec proxy-caddy-1 wget -qO- http://rest-web:8080/health >/dev/null 2>&1; then
      return 0
    fi
    sleep 3
  done
  return 1
}

start_web() {
  APP_VERSION="$1" docker compose up -d --no-deps --force-recreate web
}

if start_web "$release" && wait_for_web; then
  next_env=$(mktemp .env.XXXXXX)
  sed '/^APP_VERSION=/d' .env > "$next_env"
  printf '\nAPP_VERSION=%s\n' "$release" >> "$next_env"
  mv "$next_env" .env
  echo "App sana en $release"
  docker compose ps
  exit 0
fi

echo "La versión $release no respondió sana." >&2
docker compose logs --tail 60 web >&2 || true
if [ "$schema_unchanged" = true ] && [[ "$previous_image" =~ ^control-operativo-web:(latest|[0-9a-f]{40})$ ]]; then
  previous_release=${previous_image##*:}
  rollback_started=$SECONDS
  if start_web "$previous_release" && wait_for_web; then
    echo "Recuperada $previous_release en $((SECONDS - rollback_started)) segundos." >&2
  else
    echo "La recuperación automática falló. Revisa los logs de web." >&2
  fi
else
  echo "Recuperación manual requerida. Verifica la compatibilidad del esquema antes de volver a una imagen anterior." >&2
fi
exit 1
