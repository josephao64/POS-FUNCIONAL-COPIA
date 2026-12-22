$ErrorActionPreference='Stop'
dotnet build backend-dotnet/ControlOperativo.Checks/ControlOperativo.Checks.csproj --nologo
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
dotnet run --project backend-dotnet/ControlOperativo.Checks --no-build
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
$qaContainer='qa-empresa-'+[Guid]::NewGuid().ToString('N').Substring(0,10)
$qaPassword=[Guid]::NewGuid().ToString('N')
$previousConnection=$env:QA_TEST_CONNECTION
docker run -d --name $qaContainer -e POSTGRES_USER=qa -e "POSTGRES_PASSWORD=$qaPassword" -e POSTGRES_DB=control_operativo_empresa_test -p 127.0.0.1::5432 --mount "type=bind,source=$((Get-Location).Path),target=/qa,readonly" postgres:16-alpine | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'No inició PostgreSQL temporal' }
try {
 $ready=$false
 for ($i=0; $i -lt 25; $i++) {
  docker exec $qaContainer pg_isready -h 127.0.0.1 -U qa -d control_operativo_empresa_test | Out-Null
  if ($LASTEXITCODE -eq 0) { $ready=$true; break }
  Start-Sleep -Seconds 1
 }
 if (-not $ready) { throw 'PostgreSQL temporal no quedó disponible' }
 $init='export PGDATABASE="$POSTGRES_DB"; export PGOPTIONS="-c client_min_messages=error"; psql -qX -v ON_ERROR_STOP=1 -U qa -f /qa/backend/db/schema.sql; for f in /qa/backend/db/migrations/*.sql; do case "$f" in *078*) continue;; esac; psql -qX -v ON_ERROR_STOP=1 -U qa -f "$f"; done; psql -qX -v ON_ERROR_STOP=1 -U qa -f /qa/backend-dotnet/ControlOperativo.Checks/fixtures/pos-fixture.sql'
 docker exec $qaContainer sh -ec $init
 if ($LASTEXITCODE -ne 0) { throw 'Falló preparación QA' }
 $snapshot=@"
CREATE TABLE qa_empresa_snapshot (tabla text PRIMARY KEY, huella text);
DO `$`$ DECLARE t text; BEGIN
FOR t IN SELECT tablename FROM pg_tables WHERE schemaname='public' AND tablename <> 'qa_empresa_snapshot' LOOP
EXECUTE format('INSERT INTO qa_empresa_snapshot SELECT %L, md5(coalesce(string_agg((to_jsonb(r)-''empresa_id'')::text, '','' ORDER BY (to_jsonb(r)-''empresa_id'')::text),'''')) FROM %I r',t,t);
END LOOP; END `$`$;
"@
 $snapshot | docker exec -i $qaContainer psql -qX -v ON_ERROR_STOP=1 -U qa -d control_operativo_empresa_test
 if ($LASTEXITCODE -ne 0) { throw 'Falló snapshot QA' }
 for ($pass=0;$pass -lt 2;$pass++) {
  docker exec $qaContainer psql -qX -v ON_ERROR_STOP=1 -U qa -d control_operativo_empresa_test -f /qa/backend/db/migrations/078_identidad_empresa_actual.sql
  if ($LASTEXITCODE -ne 0) { throw 'Falló migración empresa' }
 }
 $compare=@"
DO `$`$ DECLARE r record; actual text; BEGIN
FOR r IN SELECT * FROM qa_empresa_snapshot LOOP
EXECUTE format('SELECT md5(coalesce(string_agg((to_jsonb(t)-''empresa_id'')::text, '','' ORDER BY (to_jsonb(t)-''empresa_id'')::text),'''')) FROM %I t',r.tabla) INTO actual;
IF actual IS DISTINCT FROM r.huella THEN RAISE EXCEPTION 'Datos alterados en %',r.tabla; END IF;
END LOOP; END `$`$;
SELECT 'OK: datos e históricos preservados, migración idempotente' AS resultado;
"@
 $compare | docker exec -i $qaContainer psql -qX -v ON_ERROR_STOP=1 -U qa -d control_operativo_empresa_test
 if ($LASTEXITCODE -ne 0) { throw 'Falló conservación de datos' }
 $qaPort=(docker port $qaContainer 5432/tcp).Split(':')[-1]
 $env:QA_TEST_CONNECTION="Host=127.0.0.1;Port=$qaPort;Database=control_operativo_empresa_test;Username=qa;Password=$qaPassword"
 dotnet run --project backend-dotnet/ControlOperativo.Checks --no-build -- --empresa-fixture
 if ($LASTEXITCODE -ne 0) { throw 'Falló pertenencia empresarial' }
 dotnet run --project backend-dotnet/ControlOperativo.Checks --no-build -- --pos-fixture
 if ($LASTEXITCODE -ne 0) { throw 'Falló regresión POS' }
} finally {
 if ($null -eq $previousConnection) { Remove-Item Env:QA_TEST_CONNECTION -ErrorAction SilentlyContinue }
 else { $env:QA_TEST_CONNECTION=$previousConnection }
 docker rm -f -v $qaContainer | Out-Null
}
