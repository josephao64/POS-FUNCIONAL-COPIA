#!/usr/bin/env bash
# Respaldo de la base de rest.sistemi.com.gt (pg_dump formato custom). Conserva los últimos 14.
# Se usa antes de cada deploy (deploy.sh) y a diario por cron:
#   50 2 * * * /home/deploy/rest/backup-db.sh >> /home/deploy/rest/backups/backup.log 2>&1
# Restaurar: docker compose exec -T postgres pg_restore -U control_operativo -d control_operativo --clean --if-exists < backups/<archivo>.dump
set -euo pipefail
cd /home/deploy/rest
mkdir -p backups
f="backups/rest-$(date +%Y%m%d-%H%M%S).dump"
docker compose exec -T postgres pg_dump -U control_operativo -d control_operativo -Fc > "$f"
echo "$(date -Is) respaldo creado: $f ($(du -h "$f" | cut -f1))"
ls -1t backups/*.dump | tail -n +15 | xargs -r rm -f
