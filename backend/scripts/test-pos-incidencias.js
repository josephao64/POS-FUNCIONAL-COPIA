// Pruebas POS aisladas. Crea y elimina una base temporal; conserva la base operativa.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { Pool } = require('pg');
const express = require('express');
const dbName = `test_pos_incidencias_${Date.now()}`;
const connection = new URL(process.env.DATABASE_URL);
const admin = new Pool({ connectionString: connection.toString() });
let pool, server;

(async () => {
  await admin.query(`CREATE DATABASE ${dbName}`);
  connection.pathname = `/${dbName}`;
  process.env.DATABASE_URL = connection.toString();
  process.env.JWT_SECRET ||= 'prueba-pos-incidencias-secreto-32-caracteres';
  ({ pool } = require('../db/pool'));
  await pool.query(fs.readFileSync(path.join(__dirname, '../db/schema.sql'), 'utf8'));
  const migrations = path.join(__dirname, '../db/migrations');
  for (const file of fs.readdirSync(migrations).filter(f => f.endsWith('.sql')).sort()) {
    await pool.query(fs.readFileSync(path.join(migrations, file), 'utf8'));
  }
  await pool.query(`INSERT INTO usuarios(uid,username,role,sucursal_id) VALUES
    ('cajero-prueba','cajero-prueba','viewer','que-taco-1'),('admin-prueba','admin-prueba','admin','que-taco-1')`);
  await pool.query(`INSERT INTO aperturas(id,fecha,sucursal_id,turno_id,usuario_uid,username,efectivo_inicial)
    VALUES('turno-prueba',CURRENT_DATE,'que-taco-1','dia','cajero-prueba','cajero-prueba',0)`);

  async function producto(id, nombre, { tipo='NoTransformado', precio=10, stock=0 }={}) {
    await pool.query(`INSERT INTO productos(id,nombre,unidad,categoria,codigo,precio_venta,costo_unitario,stock_minimo,vendible,activo,tipo)
      VALUES($1,$2,'Unidad','Prueba',$1,$3,1,0,true,true,$4)`, [id,nombre,precio,tipo]);
    await pool.query('INSERT INTO inventario_existencias(sucursal_id,producto_id,cantidad) VALUES($1,$2,$3)', ['que-taco-1',id,stock]);
  }
  await producto('coca-prueba','Coca-Cola prueba',{stock:1});
  await producto('preparado-prueba','Preparado sin receta',{tipo:'Transformado',stock:5});
  await producto('producto-precio-pendiente','Producto sin precio',{precio:0,stock:2});
  await producto('insumo-prueba','Insumo prueba',{tipo:'Insumo',stock:1});
  await producto('preparado-con-receta','Preparado con receta',{tipo:'Transformado',stock:8});
  const { rows: [receta] } = await pool.query(`INSERT INTO recetas(producto_id,rendimiento,modo_consumo,activa)
    VALUES('preparado-con-receta',1,'venta',true) RETURNING id`);
  await pool.query('INSERT INTO receta_ingredientes(receta_id,producto_id,cantidad) VALUES($1,$2,2)', [receta.id,'insumo-prueba']);

  const app = express(); app.use(express.json()); app.use('/api/pos', require('../routes/pos'));
  app.use((e,req,res,next)=>res.status(500).json({message:e.message}));
  server = app.listen(0,'127.0.0.1'); await new Promise(r=>server.once('listening',r));
  const { signToken } = require('../middleware/authz');
  const cajeroToken = signToken({uid:'cajero-prueba',role:'viewer'});
  const adminToken = signToken({uid:'admin-prueba',role:'admin'});
  async function request(method, route, body, token=cajeroToken) {
    const res=await fetch(`http://127.0.0.1:${server.address().port}/api${route}`,{
      method,headers:{'Content-Type':'application/json',Authorization:`Bearer ${token}`},...(body?{body:JSON.stringify(body)}:{})});
    return {status:res.status,body:await res.json()};
  }
  async function vender(id, cantidad, precio, operacionId, extra={}) {
    return request('POST','/pos/ventas',{operacionId,formaPago:'Efectivo',recibido:cantidad*precio,
      items:[{productoId:id,cantidad,precioUnitario:precio}],...extra});
  }

  // Inventario 1, venta de 3: solo descuenta 1 y registra déficit 2.
  const requiereConfirmacion=await vender('coca-prueba',3,10,'venta-sin-stock-001',{confirmacionFisica:false});
  assert.equal(requiereConfirmacion.status,409); assert.equal(requiereConfirmacion.body.code,'CONFIRMACION_FISICA_REQUERIDA');
  const sinStock=await vender('coca-prueba',3,10,'venta-sin-stock-001',{confirmacionFisica:true});
  assert.equal(sinStock.status,201,JSON.stringify(sinStock.body));
  assert.equal(sinStock.body.data.incidenciaGenerada,true);
  const cocaInc=sinStock.body.data.faltantes.find(x=>x.producto==='Coca-Cola prueba');
  assert.equal(Number(cocaInc.faltante),2);
  const {rows:[cocaStock]}=await pool.query("SELECT cantidad FROM inventario_existencias WHERE producto_id='coca-prueba'");
  assert.equal(Number(cocaStock.cantidad),0);

  // Un preparado sin receta se vende, deja el stock de producto intacto y reporta configuración pendiente.
  const sinReceta=await vender('preparado-prueba',1,10,'venta-sin-receta-001',{confirmacionFisica:true});
  assert.equal(sinReceta.status,201,JSON.stringify(sinReceta.body));
  assert.ok(sinReceta.body.data.faltantes.some(x=>x.recetaIncompleta&&x.insumo==='Receta no configurada'));
  const {rows:[preparedStock]}=await pool.query("SELECT cantidad FROM inventario_existencias WHERE producto_id='preparado-prueba'");
  assert.equal(Number(preparedStock.cantidad),5);

  // Receta activa: consume las unidades disponibles del insumo, deja registrado lo faltante.
  const faltaInsumo=await vender('preparado-con-receta',1,10,'venta-falta-insumo-001',{confirmacionFisica:true});
  assert.equal(faltaInsumo.status,201,JSON.stringify(faltaInsumo.body));
  const ingInc=faltaInsumo.body.data.faltantes.find(x=>x.insumo==='Insumo prueba');
  assert.equal(Number(ingInc.faltante),1);
  const {rows:[insumoStock]}=await pool.query("SELECT cantidad FROM inventario_existencias WHERE producto_id='insumo-prueba'");
  assert.equal(Number(insumoStock.cantidad),0);

  // El precio es obligatorio, pero un precio excepcional positivo sí genera incidencia sin cambiar catálogo.
  const precioFaltante=await vender('producto-precio-pendiente',1,0,'venta-precio-cero-001');
  assert.equal(precioFaltante.status,400);
  const precioExcepcional=await vender('producto-precio-pendiente',1,4.25,'venta-precio-excepcional-01');
  assert.equal(precioExcepcional.status,201,JSON.stringify(precioExcepcional.body));
  assert.ok(precioExcepcional.body.data.faltantes.some(x=>x.precioExcepcional));
  const {rows:[price]}=await pool.query("SELECT precio_venta FROM productos WHERE id='producto-precio-pendiente'");
  assert.equal(Number(price.precio_venta),0);

  const {rows:incidencias}=await pool.query('SELECT * FROM pos_incidencias ORDER BY created_at');
  assert.equal(incidencias.length,4);
  const visibles=await request('GET','/pos/incidencias?sucursalId=que-taco-1&estado=Pendiente',null,adminToken);
  assert.equal(visibles.status,200,JSON.stringify(visibles.body));
  assert.equal(visibles.body.data.length,4);
  assert.equal((await request('GET','/pos/incidencias',null,cajeroToken)).status,403);
  assert.equal((await request('PATCH',`/pos/incidencias/${incidencias[0].id}`,{estado:'En revisión'},adminToken)).status,200);
  assert.equal((await request('PATCH',`/pos/incidencias/${incidencias[0].id}`,{estado:'Resuelta'},adminToken)).status,200);
  const resueltas=await request('GET','/pos/incidencias?sucursalId=que-taco-1&estado=Resuelta',null,adminToken);
  assert.equal(resueltas.status,200); assert.equal(resueltas.body.data.length,1);
  console.log('OK: venta con faltante, receta sin configurar, ingrediente insuficiente, precio excepcional, aviso administrativo y permisos.');
})().catch(e=>{console.error(e);process.exitCode=1;}).finally(async()=>{
  if(server)await new Promise(r=>server.close(r));
  if(pool)await pool.end();
  await admin.query(`DROP DATABASE IF EXISTS ${dbName}`).catch(e=>{console.error(e.message);process.exitCode=1;});
  await admin.end();
});
