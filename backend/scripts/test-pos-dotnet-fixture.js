// Prueba POS .NET en una base temporal creada y eliminada por este proceso.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { spawnSync } = require('node:child_process');
const { Pool } = require('pg');

if (!process.env.DATABASE_URL) throw new Error('DATABASE_URL es obligatorio');
const root = new URL(process.env.DATABASE_URL);
const dbName = `test_pos_dotnet_${Date.now()}`;
const admin = new Pool({ connectionString: root.toString() });
let pool;

(async () => {
  await admin.query(`CREATE DATABASE ${dbName}`);
  root.pathname = `/${dbName}`;
  pool = new Pool({ connectionString: root.toString() });
  await pool.query(fs.readFileSync(path.join(__dirname, '../db/schema.sql'), 'utf8'));
  for (const file of fs.readdirSync(path.join(__dirname, '../db/migrations')).filter(f => f.endsWith('.sql')).sort())
    await pool.query(fs.readFileSync(path.join(__dirname, '../db/migrations', file), 'utf8'));
  await pool.query("INSERT INTO usuarios(uid,username,role,sucursal_id) VALUES('cajero-prueba','cajero-prueba','viewer','que-taco-1'),('cajero-dos','cajero-dos','viewer','que-taco-2')");
  await pool.query("INSERT INTO aperturas(id,fecha,sucursal_id,turno_id,usuario_uid,username,efectivo_inicial) VALUES('turno-prueba',CURRENT_DATE,'que-taco-1','dia','cajero-prueba','cajero-prueba',0)");
  await pool.query("INSERT INTO productos(id,nombre,unidad,categoria,codigo,precio_venta,costo_unitario,stock_minimo,vendible,activo,tipo) VALUES('producto-dotnet','Producto .NET','Unidad','Prueba','producto-dotnet',10,1,0,true,true,'NoTransformado')");
  await pool.query("INSERT INTO inventario_existencias(sucursal_id,producto_id,cantidad) VALUES('que-taco-1','producto-dotnet',2)");
  await pool.query("INSERT INTO productos(id,nombre,unidad,categoria,codigo,precio_venta,costo_unitario,stock_minimo,vendible,activo,tipo) VALUES('producto-concurrente','Última unidad','Unidad','Prueba','producto-concurrente',10,1,0,true,true,'NoTransformado')");
  await pool.query("INSERT INTO inventario_existencias(sucursal_id,producto_id,cantidad) VALUES('que-taco-1','producto-concurrente',1)");
  const connection = `Host=${root.hostname};Port=${root.port || 5432};Database=${dbName};Username=${decodeURIComponent(root.username)};Password=${decodeURIComponent(root.password)}`;
  const dll = path.resolve(__dirname, '../../backend-dotnet/ControlOperativo.Checks/bin/Release/net10.0/ControlOperativo.Checks.dll');
  assert.ok(fs.existsSync(dll), 'Compila ControlOperativo.Checks en Release antes de ejecutar esta prueba');
  const run = spawnSync('dotnet', [dll, '--pos-fixture'], {
    env: { ...process.env, QA_TEST_CONNECTION: connection }, encoding: 'utf8', timeout: 60000
  });
  if (run.status !== 0) throw new Error(run.stderr || run.stdout || `dotnet terminó con ${run.status}`);
  process.stdout.write(run.stdout);
})().catch(e => { console.error(e.message); process.exitCode = 1; }).finally(async () => {
  if (pool) await pool.end();
  await admin.query(`DROP DATABASE IF EXISTS ${dbName}`).catch(e => { console.error(e.message); process.exitCode = 1; });
  await admin.end();
});
