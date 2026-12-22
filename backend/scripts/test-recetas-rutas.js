// backend/scripts/test-recetas-rutas.js
// Pruebas de las rutas reales de /api/recetas contra PostgreSQL con el fixture de QA
// (backend-dotnet/ControlOperativo.Checks/fixtures/pos-fixture.sql). No borra tablas.
//    JWT_SECRET=<32+ caracteres> DATABASE_URL=postgres://... node scripts/test-recetas-rutas.js
const assert = require('assert');
const express = require('express');
const { pool } = require('../db/pool');
const { getPerfilByUid, signToken } = require('../middleware/authz');

const SUC = 'que-taco-1';
const BASE = 'node-rec-base', SUB = 'node-rec-sub', SUB2 = 'node-rec-sub-2', SUB3 = 'node-rec-sub-3', PLATO = 'node-rec-plato', PLATO3 = 'node-rec-plato-3';

(async () => {
  const app = express();
  app.use(express.json());
  app.use('/api/recetas', require('../routes/recetas'));
  app.use((err, _req, res, _next) => res.status(500).json({ ok: false, message: err.message }));
  const server = await new Promise(resolve => { const s = app.listen(0, () => resolve(s)); });
  const url = `http://127.0.0.1:${server.address().port}/api/recetas`;
  const token = signToken(await getPerfilByUid('admin-prueba'));
  const call = async (method, path, body) => {
    const res = await fetch(url + path, {
      method, headers: { 'content-type': 'application/json', authorization: `Bearer ${token}` },
      body: body === undefined ? undefined : JSON.stringify(body),
    });
    return { status: res.status, body: await res.json() };
  };
  const save = (productoId, extra = {}) => call('POST', '/', { productoId, rendimiento: 10, activa: true, ingredientes: [], ...extra });
  const stock = async id => Number((await pool.query('SELECT cantidad FROM inventario_existencias WHERE sucursal_id=$1 AND producto_id=$2', [SUC, id])).rows[0]?.cantidad || 0);
  const recetaId = async id => (await pool.query('SELECT id FROM recetas WHERE producto_id=$1', [id])).rows[0].id;
  const plan = async (productoId, cantidad) => (await call('POST', '/produccion', { sucursalId: SUC, recetaId: await recetaId(productoId), cantidad })).body.data;
  const ok = msg => console.log('OK: ' + msg);

  try {
    // Subreceta nueva con modo venta: se guarda como producción y el producto queda como insumo no vendible.
    let r = await save(SUB, { esSubreceta: true, modoConsumo: 'venta', ingredientes: [{ productoId: BASE, cantidad: 2 }] });
    assert.strictEqual(r.status, 201, JSON.stringify(r.body));
    assert.strictEqual(r.body.data.modoConsumo, 'produccion');
    assert.strictEqual(r.body.data.esSubreceta, true);
    const prod = (await pool.query('SELECT tipo, vendible FROM productos WHERE id=$1', [SUB])).rows[0];
    assert.deepStrictEqual([prod.tipo, prod.vendible], ['Insumo', false]);
    ok('recetas Node guarda una subreceta nueva con modo producción e insumo no vendible');

    // Si quien guarda no envía el indicador, se conserva el valor existente.
    r = await save(SUB, { modoConsumo: 'venta', ingredientes: [{ productoId: BASE, cantidad: 2 }] });
    assert.strictEqual(r.body.data.esSubreceta, true);
    ok('recetas Node conserva el indicador de subreceta cuando no se envía');

    // Validación de ingredientes.
    await save(SUB2, { esSubreceta: true, activa: false, ingredientes: [{ productoId: BASE, cantidad: 1 }] });
    assert.strictEqual((await save(PLATO, { modoConsumo: 'venta', ingredientes: [{ productoId: SUB2, cantidad: 1 }] })).status, 400);
    assert.strictEqual((await save(SUB2, { esSubreceta: true, activa: false, ingredientes: [{ productoId: SUB, cantidad: 1 }] })).status, 400);
    r = await save(PLATO, { modoConsumo: 'venta', ingredientes: [{ productoId: BASE, cantidad: 1 }, { productoId: SUB, cantidad: 1 }] });
    assert.strictEqual(r.status, 201, JSON.stringify(r.body));
    ok('recetas Node valida ingredientes de subrecetas y recetas de producto');

    // Subreceta e insumo que ya son ingredientes están protegidos.
    assert.strictEqual((await save(SUB, { esSubreceta: true, activa: false, ingredientes: [{ productoId: BASE, cantidad: 2 }] })).status, 400);
    assert.strictEqual((await save(SUB, { esSubreceta: false, ingredientes: [{ productoId: BASE, cantidad: 2 }] })).status, 400);
    assert.strictEqual((await save(BASE, { esSubreceta: false, ingredientes: [{ productoId: SUB2, cantidad: 1 }] })).status, 400);
    ok('recetas Node protege subrecetas e insumos que ya son ingredientes');

    // Una receta de venta no se planifica.
    assert.strictEqual((await call('POST', '/produccion', { sucursalId: SUC, recetaId: await recetaId(PLATO), cantidad: 1 })).status, 400);
    ok('recetas Node no planifica una receta de venta');

    // Producir 8 de un lote planeado de 10 descuenta ingredientes de 8 y suma 8.
    const before = await stock(BASE);
    let order = await plan(SUB, 10);
    r = await call('POST', `/produccion/${order.id}/completar`, { cantidadProducida: 8 });
    assert.strictEqual(r.status, 200, JSON.stringify(r.body));
    assert.strictEqual(Math.round((before - await stock(BASE)) * 1000), 1600);
    assert.strictEqual(await stock(SUB), 8);
    ok('recetas Node descuenta ingredientes según la cantidad producida realmente');

    // Redondeo a tres decimales alejándose de cero: 0.7 x (2.915 / 1) = 2.0405 exacto -> 2.041.
    // Con aritmética binaria el producto es 2.0404999999999998 y un redondeo ingenuo da 2.040.
    await save(SUB3, { esSubreceta: true, rendimiento: 1, ingredientes: [{ productoId: BASE, cantidad: 0.7 }] });
    const beforeRound = await stock(BASE);
    order = await plan(SUB3, 2.915);
    r = await call('POST', `/produccion/${order.id}/completar`, { cantidadProducida: 2.915 });
    assert.strictEqual(r.status, 200, JSON.stringify(r.body));
    assert.strictEqual(Math.round((beforeRound - await stock(BASE)) * 1000), 2041);
    ok('recetas Node redondea el consumo como decimal, alejándose de cero');

    // Un consumo que redondea a cero se rechaza y la orden sigue pendiente.
    order = await plan(SUB, 0.001);
    r = await call('POST', `/produccion/${order.id}/completar`, { cantidadProducida: 0.001 });
    assert.strictEqual(r.status, 400, JSON.stringify(r.body));
    assert.strictEqual((await pool.query('SELECT estado FROM ordenes_produccion WHERE id=$1', [order.id])).rows[0].estado, 'Pendiente');
    ok('recetas Node rechaza una producción cuyo consumo redondea a cero');

    // Mientras otra transacción tiene bloqueada la subreceta (p. ej. la está desactivando), guardar una receta que
    // la usa debe esperar y, al terminar la otra, rechazarla; no puede leer la subreceta como activa y guardar.
    await save(SUB2, { esSubreceta: true, activa: true, ingredientes: [{ productoId: BASE, cantidad: 1 }] });
    const other = await pool.connect();
    try {
      await other.query('BEGIN');
      await other.query('SELECT 1 FROM recetas WHERE producto_id=$1 FOR UPDATE', [SUB2]);
      let finished = false;
      const pending = save(PLATO3, { modoConsumo: 'venta', ingredientes: [{ productoId: SUB2, cantidad: 1 }] }).then(x => { finished = true; return x; });
      await new Promise(resolve => setTimeout(resolve, 700));
      assert.strictEqual(finished, false, 'Guardar la receta no esperó a la transacción que bloquea la subreceta.');
      await other.query('UPDATE recetas SET activa=false WHERE producto_id=$1', [SUB2]);
      await other.query('COMMIT');
      assert.strictEqual((await pending).status, 400);
    } finally { other.release(); }
    ok('recetas Node espera el bloqueo de la subreceta y rechaza si quedó inactiva');
  } finally {
    server.close();
    await pool.end();
  }
})().catch(err => { console.error('FALLÓ:', err.message); process.exit(1); });
