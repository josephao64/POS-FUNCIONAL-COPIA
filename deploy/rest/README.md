# Despliegue: rest.sistemi.com.gt

App .NET 10 (`backend-dotnet`) en el Droplet compartido `159.223.172.62`. Proyecto Docker Compose `rest` en `/home/deploy/rest`, con su propio PostgreSQL 16. HTTPS lo da el Caddy compartido de `/opt/proxy` (bloque `rest.sistemi.com.gt` → `rest-web:8080`).

| Archivo | Uso |
|---|---|
| `backend-dotnet/Dockerfile` | Imagen `control-operativo-web:<SHA completo>` |
| `deploy/rest/docker-compose.yml` | `postgres` + `migrate` + `web`, red externa `proxy` con alias `rest-web` |
| `deploy/rest/deploy.sh` | Se ejecuta en el servidor: `.env`, esquema inicial, respaldo, migraciones, reinicio y salud |
| `deploy/rest/backup-db.sh` | Respaldo `pg_dump` con los últimos 14 archivos |

## Deploy automático

El contenedor web usa hasta 90 conexiones PostgreSQL por instancia de forma
predeterminada. Con un servidor configurado para 100 conexiones y una sola
instancia web, el límite deja margen para migraciones, monitoreo y otras tareas.
Para ajustarlo, configura `DB_MAX_POOL_SIZE` en `.env`. Dimensiona el límite
según el presupuesto total de conexiones y el número de réplicas.

Cada push a `main` ejecuta `.github/workflows/deploy-rest.yml` (también se puede lanzar desde Actions → Run workflow). Usa los secrets `DEPLOY_HOST`, `DEPLOY_USER`, `DEPLOY_SSH_KEY` y `DEPLOY_KNOWN_HOSTS`. Comprueba `https://rest.sistemi.com.gt/health` al final.

Configura opcionalmente el secret `SUPERADMIN_BOOTSTRAP_TOKEN` (mínimo 32 bytes) para habilitar el formulario de alta inicial de la app .NET. El formulario solo aparece si todavía no existe ninguna cuenta con rol superadmin; al crearla, se deshabilita automáticamente. Si el secret queda vacío, no se expone el formulario. No reutilices aquí una contraseña de usuario.

## Deploy manual (sin GitHub Actions)

Si Actions no puede correr (por ejemplo, por un bloqueo de facturación), desde Windows y en la raíz del repositorio, con Docker Desktop y la llave SSH de `deploy` en el agente:

```powershell
powershell -ExecutionPolicy Bypass -File deploy/rest/deploy-manual.ps1
```

Hace lo mismo que el job `deploy` del workflow. No ejecuta el job `validate`: corre antes `dotnet build` y `ControlOperativo.Checks`.
El árbol de trabajo debe estar limpio para que la etiqueta y el contenido de la imagen correspondan al mismo commit.

## Recuperación de una versión

- El script conserva las imágenes por SHA en el servidor. `APP_VERSION` en `.env` identifica la última versión que superó la comprobación interna. Conserva esa imagen y la anterior al limpiar espacio.
- Si el arranque o la comprobación interna falla y el registro de migraciones queda igual, el script vuelve a levantar la imagen anterior, comprueba su salud y registra cuánto tardó. El intento original queda marcado como fallido en Actions.
- Si hubo migraciones nuevas, una migración falló o no se puede comparar el registro, revisa los logs, identifica la imagen en ejecución y valida la compatibilidad del esquema antes de cambiar de versión. Si la app responde internamente y falla la salud pública, revisa también Caddy y la ruta HTTPS.
- Para ensayar una restauración, elige el respaldo previo al despliegue y cárgalo en otra base aislada conforme al formato que genera `backup-db.sh`. Comprueba apertura, ventas y saldos antes de tomar una decisión sobre producción. Restaurar sobre producción requiere coordinar la interrupción y contabilizar las escrituras posteriores al respaldo.

## IP del cliente y esquema HTTPS

Caddy llega a `web` por la red Docker externa `proxy`, y esa red la comparten todas las aplicaciones del servidor. Por eso la app confía en `X-Forwarded-For` y `X-Forwarded-Proto` solo cuando vienen del contenedor de Caddy, no de cualquier contenedor de la red.

`docker-compose.yml` ya trae el valor por defecto `ForwardedHeaders__KnownProxyHosts=proxy-caddy-1`. Al iniciar, la app resuelve ese nombre a la IP actual de Caddy. Si el contenedor del proxy se llama distinto, ajústalo en `/home/deploy/rest/.env`:

```
FORWARDED_HEADERS_KNOWN_PROXY_HOSTS=<nombre-del-contenedor-del-proxy>
```

Varios nombres se separan con punto y coma. Si Caddy cambia de IP (por ejemplo, tras recrear su red), reinicia `web` para que la vuelva a resolver.

Opciones menos estrictas, solo si hacen falta:

- `FORWARDED_HEADERS_KNOWN_PROXIES`: IPs de proxies separadas por punto y coma.
- `FORWARDED_HEADERS_KNOWN_NETWORKS`: CIDR separados por punto y coma. Confiar en toda la red `proxy` permite que otro contenedor falsifique la IP y el esquema. Obtén el CIDR con `docker network inspect proxy --format '{{range .IPAM.Config}}{{.Subnet}}{{println}}{{end}}'`.

Si no se configura ninguna, la app ignora esas cabeceras y escribe una advertencia al iniciar; la IP registrada será la del proxy. Con la configuración por defecto, `docker compose logs web` no debe mostrar `ForwardedHeaders: no se pudo resolver el proxy`.

## Crear o restablecer un superadmin

```bash
ssh deploy@159.223.172.62
cd /home/deploy/rest
docker compose exec -T postgres psql -U control_operativo -d control_operativo -v ON_ERROR_STOP=1 \
  -v u=admin -v p='<contraseña temporal>' <<'SQL'
CREATE EXTENSION IF NOT EXISTS pgcrypto;
INSERT INTO usuarios (uid, username, email, email_lower, role, password_hash, must_change_password, password_changed_at)
VALUES (gen_random_uuid()::text, :'u', NULL, NULL, 'superadmin', crypt(:'p', gen_salt('bf', 10)), true, now())
ON CONFLICT ((lower(username))) DO UPDATE
  SET role = 'superadmin', password_hash = EXCLUDED.password_hash, must_change_password = true,
      disabled = false, failed_attempts = 0, locked_until = NULL, token_version = usuarios.token_version + 1;
SQL
```

El usuario debe cambiar la contraseña al primer ingreso.

## SSO de administradores (Keycloak)

Los administradores (`admin` y `superadmin`) pueden entrar con el botón **Entrar como administrador (SSO)** del login. Keycloak
(`https://sso.sistemi.com.gt`, realm `sistemi`) solo prueba quién es la persona; **los usuarios y permisos siguen siendo los de la app**.
Guía general: `deploy/sso/GUIA-NUEVA-APP.md` del repositorio `SISTEMI-GT/comercial-guayito`.

1. **Keycloak** → realm `sistemi` → *Clients* → *Create client*:
   - Client ID: `restaurante` · OpenID Connect · *Client authentication = On* · solo *Standard flow*.
   - Valid redirect URIs: `https://rest.sistemi.com.gt/signin-sso`
   - Valid post logout redirect URIs: `https://rest.sistemi.com.gt/signout-callback-sso`
   - Web origins: `https://rest.sistemi.com.gt`
   - Copia el **Client secret** de la pestaña *Credentials*.
2. **Servidor** (`/home/deploy/rest/.env`, nunca en Git ni en un chat):

   ```
   SSO_ENABLED=true
   SSO_AUTHORITY=https://sso.sistemi.com.gt/realms/sistemi
   SSO_CLIENT_ID=restaurante
   SSO_CLIENT_SECRET=<secreto de la pestaña Credentials>
   # SSO_REQUIRED_GROUP=admins   (opcional)
   ```

   El `docker-compose.yml` ya trae las líneas `Sso__*` y el despliegue lo copia al servidor. Después: `docker compose up -d web`
   y revisa con `docker compose config | grep -i Sso`.
3. **Usuarios**: el *Username* de Keycloak debe ser **idéntico** al nombre de usuario local (sin importar mayúsculas), con rol `admin`
   o `superadmin`, cuenta activa y sin bloqueo. Si su correo en la app coincide con el de Keycloak (verificado) y es único, también sirve.
   Quien tenga «cambiar contraseña» pendiente debe entrar primero con su contraseña. Nunca se crean usuarios desde Keycloak.

Sin `SSO_AUTHORITY`, `SSO_CLIENT_ID` o `SSO_CLIENT_SECRET` el botón no aparece y el login funciona igual que antes.
Cerrar sesión solo cierra la sesión local, no la de Keycloak.
