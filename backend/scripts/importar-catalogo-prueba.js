// Carga idempotente del catálogo de Los Esquites desde un archivo de prueba.
// Por seguridad solo permite conexión local y exige una confirmación explícita al escribir.
require('dotenv').config();
const fs = require('fs');
const path = require('path');
const { URL } = require('url');
const { pool } = require('../db/pool');

const archivo = path.join(__dirname, '..', 'fixtures', 'catalogo_recetas_los_esquites_prueba.json');
const datos = JSON.parse(fs.readFileSync(archivo, 'utf8'));
const aplicar = process.argv.includes('--apply');
// `postgres` es el nombre del servicio de BD dentro del Docker Compose local.
const localhost = new Set(['localhost', '127.0.0.1', '::1', 'postgres', 'taqueria-local-postgres-1']);

function validarDestino() {
  if (!process.env.DATABASE_URL) throw new Error('Falta DATABASE_URL.');
  const url = new URL(process.env.DATABASE_URL);
  const db = decodeURIComponent(url.pathname.replace(/^\//, ''));
  if (!localhost.has(url.hostname)) throw new Error('Carga cancelada: el importador solo permite una base en localhost.');
  if (aplicar && process.env.ALLOW_LOCAL_TEST_CATALOG_IMPORT !== '1') {
    throw new Error('Carga cancelada: define ALLOW_LOCAL_TEST_CATALOG_IMPORT=1 para confirmar la carga local de prueba.');
  }
  return { db, host: url.hostname };
}

async function main() {
  const destino = validarDestino();
  const { rows: migraciones } = await pool.query("SELECT nombre FROM schema_migrations WHERE nombre = ANY($1::text[])", [[
    '028_inventario_pos.sql', '029_productos_transformados_menu.sql', '030_recetas_pendientes.sql',
  ]]);
  const aplicadas = new Set(migraciones.map(x => x.nombre));
  const faltan = ['028_inventario_pos.sql', '029_productos_transformados_menu.sql', '030_recetas_pendientes.sql'].filter(x => !aplicadas.has(x));
  if (faltan.length) throw new Error(`Faltan migraciones: ${faltan.join(', ')}. Ejecuta npm run db:upgrade.`);

  const resumen = { productos: datos.products.length, recetas: datos.recipes.length, categorias: new Set(datos.products.map(p => p.category)).size,
    productosPorTipo: Object.fromEntries(['NoTransformado', 'Transformado', 'Insumo'].map(t => [t, datos.products.filter(p => p.type === t).length])),
    recetasBorrador: datos.recipes.length, lineasConfirmadas: datos.recipes.reduce((n, r) => n + r.ingredients.length, 0),
    lineasPendientes: datos.recipes.reduce((n, r) => n + r.pending.length, 0) };

  console.log(JSON.stringify({ modo: aplicar ? 'aplicar' : 'vista previa', destino, resumen }, null, 2));
  if (!aplicar) {
    console.log('Vista previa únicamente. Agrega --apply y ALLOW_LOCAL_TEST_CATALOG_IMPORT=1 para escribir.');
    return;
  }

  const client = await pool.connect();
  try {
    await client.query('BEGIN');
    for (const category of new Set(datos.products.map(p => p.category))) {
      await client.query(`INSERT INTO categorias_productos(nombre)
        VALUES($1) ON CONFLICT (lower(btrim(nombre))) DO NOTHING`, [category]);
    }

    const ids = new Map();
    let productosNuevos = 0;
    for (const p of datos.products) {
      const { rows: encontrados } = await client.query(`SELECT id,codigo,nombre FROM productos
        WHERE codigo=$1 OR lower(btrim(nombre))=lower(btrim($2)) FOR UPDATE`, [p.code, p.name]);
      if (encontrados.length) {
        const existente = encontrados[0];
        if (encontrados.length > 1 || existente.codigo !== p.code || existente.nombre !== p.name) {
          throw new Error(`Conflicto de catálogo para ${p.code} (${p.name}); no se reemplazó ningún producto.`);
        }
        ids.set(p.code, existente.id);
        continue;
      }
      const { rows: [insertado] } = await client.query(`INSERT INTO productos
        (nombre,unidad,categoria,created_by,codigo,precio_venta,costo_unitario,stock_minimo,vendible,tipo)
        VALUES($1,$2,$3,$4,$5,0,0,0,$6,$7) RETURNING id`, [p.name, p.unit, p.category,
        JSON.stringify({ uid: 'catalogo-prueba', username: 'carga-prueba', source: datos.source }), p.code, p.sellable, p.type]);
      ids.set(p.code, insertado.id);
      productosNuevos++;
    }

    let recetasNuevas = 0;
    for (const r of datos.recipes) {
      const productoId = ids.get(r.productCode);
      if (!productoId) throw new Error(`No existe el producto de receta ${r.productCode}.`);
      const { rows: yaExiste } = await client.query('SELECT id FROM recetas WHERE producto_id=$1 FOR UPDATE', [productoId]);
      if (yaExiste.length) continue;
      const { rows: [receta] } = await client.query(`INSERT INTO recetas
        (producto_id,rendimiento,modo_consumo,activa,pendientes) VALUES($1,$2,$3,false,$4) RETURNING id`,
      [productoId, r.yield, r.mode, JSON.stringify(r.pending)]);
      for (const i of r.ingredients) {
        const ingredienteId = ids.get(i.code);
        if (!ingredienteId) throw new Error(`No existe el insumo ${i.code} de ${r.productCode}.`);
        await client.query('INSERT INTO receta_ingredientes(receta_id,producto_id,cantidad) VALUES($1,$2,$3)', [receta.id, ingredienteId, i.quantity]);
      }
      recetasNuevas++;
    }
    await client.query('COMMIT');
    console.log(JSON.stringify({ resultado: 'carga completada', destino, productosNuevos, productosExistentes: datos.products.length - productosNuevos,
      recetasNuevas, categorias: resumen.categorias, nota: 'Precios y existencias quedan en cero; las recetas permanecen inactivas mientras haya datos por confirmar.' }, null, 2));
  } catch (error) {
    await client.query('ROLLBACK').catch(() => {});
    throw error;
  } finally {
    client.release();
  }
}

main().catch(error => {
  console.error(`Error: ${error.message}`);
  process.exitCode = 1;
}).finally(() => pool.end());
