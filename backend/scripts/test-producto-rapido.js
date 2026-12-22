// Prueba de integración en una base temporal independiente. No borra datos de negocio.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { Pool } = require('pg');
const express = require('express');
const dbName = `test_rapido_${Date.now()}`;
const connection = new URL(process.env.DATABASE_URL);
const admin = new Pool({ connectionString: connection.toString() });
let pool, server;
(async () => {
  await admin.query(`CREATE DATABASE ${dbName}`);
  connection.pathname = `/${dbName}`;
  process.env.DATABASE_URL = connection.toString();
  process.env.JWT_SECRET ||= 'prueba-producto-rapido-secreto-32-caracteres';
  ({ pool } = require('../db/pool'));
  await pool.query(fs.readFileSync(path.join(__dirname, '../db/schema.sql'), 'utf8'));
  for (const file of fs.readdirSync(path.join(__dirname, '../db/migrations')).filter(f => f.endsWith('.sql')).sort()) {
    await pool.query(fs.readFileSync(path.join(__dirname, '../db/migrations', file), 'utf8'));
  }
  await pool.query(`INSERT INTO usuarios(uid,username,role,sucursal_id) VALUES
    ('test-cajero','test-cajero','viewer','que-taco-1'),('test-sin-turno','test-sin-turno','viewer','que-taco-2')`);
  await pool.query(`INSERT INTO aperturas(id,fecha,sucursal_id,turno_id,usuario_uid,username,efectivo_inicial)
    VALUES('test-apertura',CURRENT_DATE,'que-taco-1','dia','test-cajero','test-cajero',0)`);
  const app = express(); app.use(express.json());
  app.use('/api/productos', require('../routes/productos').router);
  app.use('/api/pos', require('../routes/pos'));
  app.use((err, req, res, next) => res.status(500).json({ message: err.message }));
  server = app.listen(0, '127.0.0.1');
  await new Promise(r => server.once('listening', r));
  const { signToken } = require('../middleware/authz');
  const token = signToken({ uid: 'test-cajero', role: 'viewer' });
  async function request(route, body, session = token) {
    const res = await fetch(`http://127.0.0.1:${server.address().port}/api${route}`, {
      method: 'POST', headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${session}` }, body: JSON.stringify(body),
    });
    return { status: res.status, body: await res.json() };
  }
  const payload = { nombre: 'Producto de prueba', precioVenta: 5.5, cantidad: 3 };
  assert.equal((await request('/productos/rapidos', { ...payload, precioVenta: 0 })).status, 400);
  assert.equal((await request('/productos/rapidos', { ...payload, cantidad: 0 })).status, 400);
  assert.equal((await request('/productos/rapidos', { ...payload, cantidad: 1.5 })).status, 400);
  assert.equal((await request('/productos/rapidos', { ...payload, sucursalId: 'que-taco-2' })).status, 403);
  assert.equal((await request('/productos/rapidos', payload, signToken({ uid: 'test-sin-turno', role: 'viewer' }))).status, 409);
  const created = await request('/productos/rapidos', payload);
  assert.equal(created.status, 201, JSON.stringify(created.body));
  const p = created.body.data;
  assert.equal(p.activo, true); assert.equal(p.vendible, true); assert.equal(p.pendienteConfiguracion, false);
  assert.equal((await request('/productos/rapidos', payload)).status, 409);
  const sold = await request('/pos/ventas', { operacionId: 'test-venta-rapida', formaPago: 'Efectivo', recibido: 10,
    items: [{ productoId: p.id, cantidad: 1, precioUnitario: 5.5 }] });
  assert.equal(sold.status, 201, JSON.stringify(sold.body));
  assert.equal(sold.body.data.total, 5.5); assert.equal(sold.body.data.autorizadoPor || null, null);
  const duplicateSale = await request('/pos/ventas', { operacionId: 'test-venta-rapida', formaPago: 'Efectivo', recibido: 10,
    items: [{ productoId: p.id, cantidad: 1, precioUnitario: 5.5 }] });
  assert.equal(duplicateSale.status, 201);
  assert.equal(duplicateSale.body.data.repetida, true);
  assert.equal(duplicateSale.body.data.id, sold.body.data.id);
  const { rows: [saleCount] } = await pool.query('SELECT count(*)::int AS total FROM pos_ventas WHERE operacion_id=$1', ['test-venta-rapida']);
  assert.equal(saleCount.total, 1, 'reintento no debe registrar una segunda venta');
  const { rows: [stock] } = await pool.query('SELECT cantidad FROM inventario_existencias WHERE producto_id=$1', [p.id]);
  assert.equal(Number(stock.cantidad), 2);
  const { rows: movements } = await pool.query('SELECT tipo FROM inventario_movimientos WHERE producto_id=$1', [p.id]);
  assert.deepEqual(movements.map(m => m.tipo).sort(), ['Apertura', 'Venta']);
  await pool.query(`INSERT INTO pos_ventas(sucursal_id,apertura_id,numero,subtotal,total,forma_pago,recibido,cambio,cliente,operacion_id,created_by)
    SELECT sucursal_id,apertura_id,73,subtotal,total,forma_pago,recibido,cambio,cliente,'venta-numero-legado',created_by
    FROM pos_ventas WHERE id=$1`, [sold.body.data.id]);
  await pool.query(fs.readFileSync(path.join(__dirname, '../db/migrations/036_pos_numero_secuencia.sql'), 'utf8'));
  const { rows: [nextSale] } = await pool.query(`INSERT INTO pos_ventas(sucursal_id,apertura_id,subtotal,total,forma_pago,recibido,cambio,cliente,operacion_id,created_by)
    SELECT sucursal_id,apertura_id,subtotal,total,forma_pago,recibido,cambio,cliente,'venta-numero-secuencia',created_by
    FROM pos_ventas WHERE id=$1 RETURNING numero`, [sold.body.data.id]);
  assert.equal(Number(nextSale.numero), 74, 'la secuencia debe continuar después de números asignados manualmente');
  console.log('OK: alta rápida, venta sin autorización, inventario, duplicados, validaciones y sucursal.');
})().catch(e => { console.error(e); process.exitCode = 1; }).finally(async () => {
  if (server) await new Promise(r => server.close(r));
  if (pool) await pool.end();
  await admin.query(`DROP DATABASE IF EXISTS ${dbName}`).catch(e => { console.error(e.message); process.exitCode = 1; });
  await admin.end();
});
