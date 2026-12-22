// tools/migracion-firestore/migrate.js
// HERRAMIENTA DE UN SOLO USO: copia las colecciones de Firestore a PostgreSQL.
// Es la única parte del proyecto que usa Firebase. Puedes borrar esta carpeta después de migrar.
//
// Las contraseñas NO se migran (Firebase no las exporta en claro). Los usuarios importados
// quedan sin contraseña: un admin debe definirla desde la pantalla de Usuarios.
//
// Uso:
//   node migrate.js --dry-run     (lee Firestore, cuenta y valida; no escribe)
//   node migrate.js               (escribe en PostgreSQL en una sola transacción)
//
// Variables de entorno:
//   DATABASE_URL                      PostgreSQL destino (el esquema debe estar aplicado: backend/db/schema.sql)
//   FIREBASE_SERVICE_ACCOUNT_PATH     Ruta al JSON de la cuenta de servicio de Firebase (proyecto origen)
//   CATEGORIAS_PATHS                  Opcional. Rutas de documento de categorías, separadas por coma,
//                                     p. ej. "configuracion/categorias-cierre,configuracion/categorias-pagos"
//
// Es idempotente: vuelve a ejecutarse sin duplicar filas (ON CONFLICT ... DO UPDATE).
const fs = require('fs');
const admin = require('firebase-admin');
const { Pool } = require('pg');
const pool = new Pool({ connectionString: process.env.DATABASE_URL });

/** Ejecuta fn(client) en una transacción. */
async function withTx(fn) {
  const client = await pool.connect();
  try {
    await client.query('BEGIN');
    const result = await fn(client);
    await client.query('COMMIT');
    return result;
  } catch (err) {
    await client.query('ROLLBACK').catch(() => {});
    throw err;
  } finally {
    client.release();
  }
}

const DRY_RUN = process.argv.includes('--dry-run');

/* ---------- Helpers de conversión (mismas reglas que el frontend) ---------- */

const n = (v) => {
  const x = typeof v === 'number' ? v : parseFloat(v || 0);
  return Number.isFinite(x) ? x : 0;
};

/** Timestamp de Firestore, número en ms o string -> Date (o null). */
function toDate(v) {
  if (!v) return null;
  if (typeof v.toDate === 'function') return v.toDate();
  if (typeof v === 'number') return new Date(v);
  const d = new Date(v);
  return Number.isNaN(d.getTime()) ? null : d;
}

/** Fecha YYYY-MM-DD: prefiere campo `fecha`, si no deriva de createdAt/updatedAt (como getFechaStr). */
function fechaDe(d) {
  if (typeof d.fecha === 'string' && /^\d{4}-\d{2}-\d{2}$/.test(d.fecha)) return d.fecha;
  const ts = toDate(d.createdAt) || toDate(d.updatedAt);
  return ts ? ts.toISOString().slice(0, 10) : null;
}

/** Total a depositar (mismo orden de candidatos que getKpiFromCuadre). */
function totalGeneralDe(d) {
  const candidates = [d?.totales?.totalGeneral, d?.totalGeneral, d?.kpiDepositosAtSave, d?.totales?.kpiDepositosAtSave];
  for (const c of candidates) {
    const v = n(c);
    if (v !== 0) return v;
  }
  return 0;
}

const json = (v, fallback) => JSON.stringify(v ?? fallback);

/* ---------- Upserts ---------- */

async function upsert(client, table, conflictCol, row) {
  const cols = Object.keys(row);
  const placeholders = cols.map((_, i) => `$${i + 1}`).join(', ');
  const updates = cols
    .filter((c) => c !== conflictCol)
    .map((c) => `${c} = EXCLUDED.${c}`)
    .join(', ');
  await client.query(
    `INSERT INTO ${table} (${cols.join(', ')}) VALUES (${placeholders})
     ON CONFLICT (${conflictCol}) DO UPDATE SET ${updates}`,
    cols.map((c) => row[c])
  );
}

/* ---------- Lectura de Firestore ---------- */

function initFirebase() {
  const path = process.env.FIREBASE_SERVICE_ACCOUNT_PATH;
  if (!path) throw new Error('Falta FIREBASE_SERVICE_ACCOUNT_PATH');
  const serviceAccount = JSON.parse(fs.readFileSync(path, 'utf8'));
  admin.initializeApp({ credential: admin.credential.cert(serviceAccount) });
  return admin.firestore();
}

async function readCollection(db, name) {
  const snap = await db.collection(name).get();
  return snap.docs.map((d) => ({ id: d.id, data: d.data() || {} }));
}

/* ---------- Main ---------- */

async function main() {
  const db = initFirebase();
  const report = { sucursales: 0, usuarios: 0, cierres: 0, pagos: 0, categorias: 0, omitidos: [] };

  const sucursales = await readCollection(db, 'sucursales');
  const usuarios = await readCollection(db, 'usuarios');
  const cierres = await readCollection(db, 'cierres');
  const pagos = await readCollection(db, 'pagos');
  const sucursalIds = new Set(sucursales.map((s) => s.id));

  const categoriasPaths = String(process.env.CATEGORIAS_PATHS || '')
    .split(',').map((s) => s.trim()).filter(Boolean);
  const categoriasDocs = [];
  for (const p of categoriasPaths) {
    const snap = await db.doc(p).get();
    if (snap.exists) categoriasDocs.push({ scope: p, categorias: snap.data()?.categorias || [] });
  }

  console.log(`Leído de Firestore: sucursales=${sucursales.length} usuarios=${usuarios.length} cierres=${cierres.length} pagos=${pagos.length} categorias=${categoriasDocs.length}`);

  const rowsSucursales = sucursales.map(({ id, data: d }) => ({
    id,
    nombre: d.nombre || '',
    empresa: d.empresa || '',
    ubicacion: d.ubicacion || d.nombre || '',
    caja_chica: n(d.cajaChica),
    kpi_depositos: n(d.kpiDepositos),
    extras: json(d.extras, {}),
    created_at: toDate(d.createdAt) || new Date(),
    updated_at: toDate(d.updatedAt) || new Date(),
  }));

  const rowsUsuarios = usuarios.map(({ id, data: d }) => {
    const role = String(d.role || d.rol || (d.isAdmin ? 'admin' : 'viewer')).toLowerCase();
    const sucursalId = d.sucursalId && sucursalIds.has(d.sucursalId) ? d.sucursalId : null;
    if (d.sucursalId && !sucursalId) report.omitidos.push(`usuarios/${id}: sucursalId "${d.sucursalId}" no existe`);
    return {
      uid: id,
      username: d.username || '',
      email: d.email || '',
      email_lower: d.emailLower || String(d.email || '').toLowerCase(),
      role: role === 'admin' ? 'admin' : 'viewer',
      sucursal_id: role === 'admin' ? null : sucursalId,
      disabled: !!d.disabled,
      created_at: toDate(d.createdAt) || new Date(),
      updated_at: new Date(),
    };
  });

  const rowsCierres = [];
  for (const { id, data: d } of cierres) {
    const fecha = fechaDe(d);
    if (!fecha) { report.omitidos.push(`cierres/${id}: sin fecha`); continue; }
    if (!sucursalIds.has(d.sucursalId)) { report.omitidos.push(`cierres/${id}: sucursalId "${d.sucursalId}" no existe`); continue; }
    rowsCierres.push({
      id,
      fecha,
      sucursal_id: d.sucursalId,
      username: d.username || '',
      created_by: d.createdBy ? json(d.createdBy, null) : null,
      arqueo: json(d.arqueo, {}),
      cierre: json(d.cierre, {}),
      gastos: json(d.gastos, []),
      comentario: d.comentario || '',
      categorias: json(d.categorias, []),
      caja_chica_usada: n(d.cajaChicaUsada),
      faltante_pagado: n(d.faltantePagado),
      kpi_depositos_at_save: n(d.kpiDepositosAtSave),
      caja_chica_disponible_at_save: n(d.cajaChicaDisponibleAtSave),
      extras: json(d.extras, {}),
      totales: json(d.totales, {}),
      total_general: totalGeneralDe(d),
      created_at: toDate(d.createdAt) || new Date(),
      updated_at: toDate(d.updatedAt) || toDate(d.createdAt) || new Date(),
    });
  }

  const rowsPagos = [];
  for (const { id, data: d } of pagos) {
    const fecha = fechaDe(d);
    if (!fecha) { report.omitidos.push(`pagos/${id}: sin fecha`); continue; }
    if (!sucursalIds.has(d.sucursalId)) { report.omitidos.push(`pagos/${id}: sucursalId "${d.sucursalId}" no existe`); continue; }
    rowsPagos.push({
      id,
      fecha,
      sucursal_id: d.sucursalId,
      items: json(d.items, []),
      total_utilizado: n(d.totalUtilizado),
      caja_chica_usada: n(d.cajaChicaUsada),
      sobrante_para_manana: n(d.sobranteParaManana),
      kpi_depositos_at_save: n(d.kpiDepositosAtSave),
      caja_chica_disponible_at_save: n(d.cajaChicaDisponibleAtSave),
      created_by: d.createdBy ? json(d.createdBy, null) : null,
      updated_by: d.updatedBy ? json(d.updatedBy, null) : null,
      created_at: toDate(d.createdAt) || new Date(),
      updated_at: toDate(d.updatedAt) || toDate(d.createdAt) || new Date(),
    });
  }

  report.sucursales = rowsSucursales.length;
  report.usuarios = rowsUsuarios.length;
  report.cierres = rowsCierres.length;
  report.pagos = rowsPagos.length;
  report.categorias = categoriasDocs.length;

  if (DRY_RUN) {
    console.log('DRY RUN: no se escribió nada en PostgreSQL.');
    console.log(JSON.stringify(report, null, 2));
    return;
  }

  await withTx(async (client) => {
    for (const r of rowsSucursales) await upsert(client, 'sucursales', 'id', r);
    for (const r of rowsUsuarios) await upsert(client, 'usuarios', 'uid', r);
    for (const r of rowsCierres) await upsert(client, 'cierres', 'id', r);
    for (const r of rowsPagos) await upsert(client, 'pagos', 'id', r);
    for (const c of categoriasDocs) {
      await client.query(
        `INSERT INTO categorias (scope, categorias) VALUES ($1, $2)
         ON CONFLICT (scope) DO UPDATE SET categorias = EXCLUDED.categorias, updated_at = now()`,
        [c.scope, JSON.stringify(c.categorias)]
      );
    }
    // KPI derivado: se recalcula en la base, igual que hace la API.
    await client.query(`SELECT recompute_sucursal_kpi(id) FROM sucursales`);
  });

  console.log('Migración completada.');
  console.log(JSON.stringify(report, null, 2));
}

main()
  .catch((err) => {
    console.error('❌ Migración fallida (no se escribió nada):', err.message);
    process.exitCode = 1;
  })
  .finally(async () => {
    await pool.end().catch(() => {});
    if (admin.apps.length) await admin.app().delete().catch(() => {});
  });
