#!/usr/bin/env bash
# Respaldo de la base de control-operativo (pg_dump formato custom). Conserva los últimos 14.
# Se usa antes de cada deploy (deploy.sh) y a diario por cron:
#   45 2 * * * /home/deploy/control-operativo/backup-db.sh >> /home/deploy/control-operativo/backups/backup.log 2>&1
set -euo pipefail
cd /home/deploy/control-operativo
mkdir -p backups
f="backups/control_operativo-$(date +%Y%m%d-%H%M%S).dump"
docker compose exec -T postgres pg_dump -U control_operativo -d control_operativo -Fc > "$f"
echo "$(date -Is) respaldo creado: $f ($(du -h "$f" | cut -f1))"
ls -1t backups/*.dump | tail -n +15 | xargs -r rm -f
