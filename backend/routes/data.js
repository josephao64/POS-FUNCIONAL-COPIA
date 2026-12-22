// backend/routes/data.js
// API de datos sobre PostgreSQL (reemplaza las lecturas/escrituras directas de Firestore).
// Toda escritura de cierres/pagos corre en una transacción y recalcula el KPI
// en la base de datos.
const router = require('express').Router();
const { pool, withTx } = require('../db/pool');
const { requireAuth, requireAdmin, canAccessSucursal } = require('../middleware/authz');
const { validarCuadre, aplicarEfectos, revertirEfectos, recalcular, registrarEvento, comisionAplicable, conComisiones, efectivoBase } = require('../lib/cuadre');
const { LOGO_MAX_BYTES, detectarImagen } = require('../lib/imagen');
const { DIAS_RETENCION } = require('../lib/retencion');

/** Convierte errores conocidos de PostgreSQL en respuestas HTTP claras. */
function pgErrorToHttp(err) {
  if (err.code === '23503') {
    return { status: 409, message: 'Referencia inválida: la sucursal no existe o tiene cuadres/pagos asociados' };
  }
  if (err.code === '23505') return { status: 409, message: 'Ya existe una apertura activa para esta sucursal y turno' };
  if (err.code === '23514' || err.code === '22P02' || err.code === '22007') {
    return { status: 400, message: 'Datos inválidos' };
  }
  return null;
}

const wrap = (fn) => async (req, res, next) => {
  try {
    await fn(req, res, next);
  } catch (err) {
    const mapped = pgErrorToHttp(err);
    if (mapped) return res.status(mapped.status).json({ ok: false, message: mapped.message });
    return next(err);
  }
};

/* =========================================================
   Archivos (comprobantes). GET público por UUID aleatorio (como un enlace con token);
   se registra antes de requireAuth para que <img src> y enlaces funcionen.
   ========================================================= */
const MAX_ARCHIVO_BYTES = 10 * 1024 * 1024;

// Estado del comprobante (para mostrar "eliminado por política de retención" sin descargarlo).
router.get('/archivos/:id/info', wrap(async (req, res) => {
  const { rows: [a] } = await pool.query('SELECT nombre, mime, retener, created_at, eliminado_at FROM archivos WHERE id = $1', [req.params.id]);
  if (!a) return res.status(404).json({ ok: false, message: 'Archivo no encontrado' });
  const vence = a.retener ? new Date(new Date(a.created_at).getTime() + DIAS_RETENCION * 86400000).toISOString() : null;
  res.json({ ok: true, data: { nombre: a.nombre, mime: a.mime, creadoAt: iso(a.created_at), eliminado: !!a.eliminado_at,
    eliminadoAt: iso(a.eliminado_at), venceAt: a.eliminado_at ? null : vence, diasRetencion: DIAS_RETENCION } });
}));

router.get('/archivos/:id', wrap(async (req, res) => {
  const { rows } = await pool.query('SELECT nombre, mime, data, eliminado_at FROM archivos WHERE id = $1', [req.params.id]);
  if (!rows[0]) return res.status(404).json({ ok: false, message: 'Archivo no encontrado' });
  if (rows[0].eliminado_at) {
    return res.status(410).type('html').send(`<!doctype html><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
      <title>Comprobante eliminado</title><body style="font-family:system-ui,sans-serif;padding:24px;color:#16202E">
      <h2>Comprobante eliminado</h2><p>Este comprobante se eliminó por la política de retención: los archivos se conservan ${DIAS_RETENCION} días.
      Los datos del movimiento se mantienen en el sistema.</p></body>`);
  }
  res.setHeader('Content-Type', rows[0].mime);
  res.setHeader('X-Content-Type-Options', 'nosniff');
  res.setHeader('Content-Disposition', `inline; filename="${String(rows[0].nombre).replace(/"/g, '')}"`);
  res.setHeader('Cache-Control', 'private, max-age=86400');
  res.send(rows[0].data);
}));

router.use(requireAuth);

router.post('/archivos', wrap(async (req, res) => {
  const b = req.body || {};
  const base64 = String(b.dataBase64 || '').replace(/^data:[^;]+;base64,/, '');
  if (!base64) return badRequest(res, 'dataBase64 requerido');
  const buf = Buffer.from(base64, 'base64');
  if (!buf.length) return badRequest(res, 'Archivo vacío');
  if (buf.length > MAX_ARCHIVO_BYTES) return res.status(413).json({ ok: false, message: 'El archivo supera 10 MB' });
  const mime = String(b.mime || 'application/octet-stream').slice(0, 100);
  const { rows } = await pool.query(
    `INSERT INTO archivos (nombre, mime, size_bytes, data) VALUES ($1, $2, $3, $4) RETURNING id`,
    [String(b.nombre || 'archivo').slice(0, 200), mime, buf.length, buf]
  );
  res.status(201).json({ ok: true, data: { id: rows[0].id, url: `/api/data/archivos/${rows[0].id}` } });
}));

/* =========================================================
   Helpers
   ========================================================= */

// Igual que n() en el frontend: parseFloat tolerante, 0 si no es numérico.
const n = (v) => {
  const x = typeof v === 'number' ? v : parseFloat(v || 0);
  return Number.isFinite(x) ? x : 0;
};

const FECHA_RE = /^\d{4}-\d{2}-\d{2}$/;
const badRequest = (res, message) => res.status(400).json({ ok: false, message });
const forbidden = (res) => res.status(403).json({ ok: false, message: 'Sin acceso a esta sucursal' });
// Abrir turno, cerrar cuadre y registrar pagos/gastos del turno son operaciones del cajero.
const soloCajero = (req, res, next) => (req.perfil?.role === 'admin'
  ? res.status(403).json({ ok: false, message: 'Operación de caja reservada al cajero. El administrador consulta desde Cierres.' })
  : next());

/* ---------- Mapeo snake_case (DB) -> camelCase (forma que usa el frontend) ---------- */

const iso = (d) => (d ? new Date(d).toISOString() : null);
const fechaStr = (d) => (d instanceof Date ? d.toISOString().slice(0, 10) : d);

function mapSucursal(r) {
  return {
    id: r.id,
    nombre: r.nombre,
    empresa: r.empresa,
    ubicacion: r.ubicacion,
    logoUrl: r.logo_url || null,
    activo: r.activo !== false,
    comisionTarjeta: Number(r.comision_tarjeta ?? 0),
    comisionPedidosYa: Number(r.comision_pedidosya ?? 0),
    modalidadCaja: r.modalidad_caja || 'turnos', // 'turnos' | 'jornada_unica'
    kpiDepositos: Number(r.kpi_depositos),
    extras: r.extras,
    createdAt: iso(r.created_at),
    updatedAt: iso(r.updated_at),
  };
}

function sucursalParaRol(perfil, s) {
  if (['admin', 'superadmin'].includes(perfil.role)) return s;
  const { kpiDepositos, comisionTarjeta, comisionPedidosYa, ...rest } = s;
  return rest;
}

function mapCierre(r) {
  return {
    id: r.id,
    fecha: fechaStr(r.fecha),
    sucursalId: r.sucursal_id,
    username: r.username,
    createdBy: r.created_by,
    turnoId: r.turno_id,
    usuarioUid: r.usuario_uid,
    inicioAt: iso(r.inicio_at),
    cierreAt: iso(r.cierre_at),
    estado: r.estado,
    aperturaId: r.apertura_id,
    efectivoInicial: r.efectivo_inicial == null ? null : Number(r.efectivo_inicial),
    arqueo: r.arqueo,
    cierre: r.cierre,
    gastos: r.gastos,
    comentario: r.comentario,
    categorias: r.categorias,
    faltantePagado: Number(r.faltante_pagado),
    kpiDepositosAtSave: Number(r.kpi_depositos_at_save),
    extras: r.extras,
    totales: r.totales,
    createdAt: iso(r.created_at),
    updatedAt: iso(r.updated_at),
  };
}

// El cajero solo recibe lo que él mismo registró (efectivo inicial, contado y su cierre de
// sistema): nada de efectivo esperado, diferencias, faltantes/sobrantes ni depósito.
const TOTALES_CAJERO = ['efectivoInicial', 'efectivoContado', 'dejaEnCaja', 'ventasEfectivoReportadas', 'tarjetaReportada', 'pedidosYaReportado', 'ventasReportadas'];
function cierreParaRol(perfil, c) {
  if (['admin', 'superadmin'].includes(perfil.role)) return c;
  // `cierre` guarda los datos del sistema (POS) que captura el administrador: nunca al cajero.
  const { cierre, faltantePagado, kpiDepositosAtSave, totales, ...rest } = c;
  const visibles = {};
  for (const k of TOTALES_CAJERO) if (totales && totales[k] != null) visibles[k] = totales[k];
  return { ...rest, totales: visibles };
}

function pagoParaRol(perfil, p) {
  if (['admin', 'superadmin'].includes(perfil.role)) return p;
  const { sobranteParaManana, kpiDepositosAtSave, ...rest } = p;
  return rest;
}

function mapPago(r) {
  return {
    id: r.id,
    fecha: fechaStr(r.fecha),
    sucursalId: r.sucursal_id,
    items: r.items,
    aperturaId: r.apertura_id,
    turnoId: r.turno_id,
    usuarioUid: r.usuario_uid,
    totalUtilizado: Number(r.total_utilizado),
    sobranteParaManana: Number(r.sobrante_para_manana),
    kpiDepositosAtSave: Number(r.kpi_depositos_at_save),
    createdBy: r.created_by,
    updatedBy: r.updated_by,
    createdAt: iso(r.created_at),
    updatedAt: iso(r.updated_at),
  };
}

/* =========================================================
   Sucursales
   ========================================================= */

// Lectura: cualquier usuario autenticado (los selectores listan todas).
router.get('/sucursales', wrap(async (req, res) => {
  const { rows } = await pool.query("SELECT * FROM sucursales WHERE ($1::text IS NULL OR id=$1) ORDER BY ubicacion ASC", [req.perfil.alcance || null]);
  res.json({ ok: true, data: rows.map((r) => sucursalParaRol(req.perfil, mapSucursal(r))) });
}));

router.get('/sucursales/:id', wrap(async (req, res) => {
  const { rows } = await pool.query('SELECT * FROM sucursales WHERE id = $1', [req.params.id]);
  if (!rows[0]) return res.status(404).json({ ok: false, message: 'Sucursal no encontrada' });
  if (!canAccessSucursal(req.perfil, rows[0].id)) return forbidden(res);
  res.json({ ok: true, data: mapSucursal(rows[0]) });
}));

// Logo: ruta local (/img/...) o URL https; cualquier otro valor se guarda como NULL (ícono genérico).
const logoUrlValue = (v) => {
  const txt = String(v ?? '').trim();
  return /^(\/[\w\-./]+|https:\/\/\S+)$/.test(txt) ? txt : null;
};
const activoValue = (v) => (v == null ? null : Boolean(v));
// Comisión % de la sucursal: 0 a 100 con máximo 2 decimales; ausente = no se cambia.
const pctValue = (v) => { if (v == null || v === '') return null; const t = String(v).trim(); return /^\d{1,3}(?:\.\d{1,2})?$/.test(t) && Number(t) <= 100 ? Number(t) : NaN; };

// Subir logo de sucursal: JPG, PNG o WEBP de hasta 5 MB, validado por su contenido.
// Se guarda con el tipo detectado (no el declarado) y devuelve la URL para logo_url.
router.post('/sucursales/logo', requireAdmin, wrap(async (req, res) => {
  const base64 = String(req.body?.dataBase64 || '').replace(/^data:[^;]+;base64,/, '');
  if (!base64) return badRequest(res, 'Selecciona una imagen');
  const buf = Buffer.from(base64, 'base64');
  if (buf.length > LOGO_MAX_BYTES) return res.status(413).json({ ok: false, message: 'La imagen supera 5 MB' });
  const mime = detectarImagen(buf);
  if (!mime) return badRequest(res, 'El archivo no es una imagen JPG, PNG o WEBP válida');
  const ext = { 'image/jpeg': 'jpg', 'image/png': 'png', 'image/webp': 'webp' }[mime];
  // El logo no es un comprobante: no aplica la retención de 30 días.
  const { rows } = await pool.query('INSERT INTO archivos (nombre, mime, size_bytes, data, retener) VALUES ($1, $2, $3, $4, false) RETURNING id',
    [`logo-sucursal.${ext}`, mime, buf.length, buf]);
  res.status(201).json({ ok: true, data: { url: `/api/data/archivos/${rows[0].id}` } });
}));

router.post('/sucursales', requireAdmin, wrap(async (req, res) => {
  if (req.perfil.alcance) return res.status(403).json({ ok: false, message: 'Las sucursales nuevas se crean desde "Todas las sucursales".' });
  const b = req.body || {};
  const comTj = pctValue(b.comisionTarjeta), comPy = pctValue(b.comisionPedidosYa);
  if (Number.isNaN(comTj) || Number.isNaN(comPy)) return badRequest(res, 'Comisión inválida (0 a 100, máximo 2 decimales)');
  const id = b.id || undefined;
  const { rows } = await pool.query(
    `INSERT INTO sucursales (id, nombre, empresa, ubicacion, extras, logo_url, activo, comision_tarjeta, comision_pedidosya, modalidad_caja)
     VALUES (COALESCE($1, gen_random_uuid()::text), $2, $3, $4, $5, $6, COALESCE($7, true), COALESCE($8, 0), COALESCE($9, 0), COALESCE($10, 'turnos'))
     RETURNING *`,
    [id || null, String(b.nombre || '').trim(), String(b.empresa || '').trim(),
     String(b.ubicacion || '').trim(), b.extras || {}, logoUrlValue(b.logoUrl), activoValue(b.activo), comTj, comPy, ['turnos','jornada_unica'].includes(b.modalidadCaja) ? b.modalidadCaja : null]
  );
  res.status(201).json({ ok: true, data: mapSucursal(rows[0]) });
}));

router.put('/sucursales/:id', requireAdmin, wrap(async (req, res) => {
  if (!canAccessSucursal(req.perfil, req.params.id)) return forbidden(res);
  const b = req.body || {};
  const comTj = pctValue(b.comisionTarjeta), comPy = pctValue(b.comisionPedidosYa);
  if (Number.isNaN(comTj) || Number.isNaN(comPy)) return badRequest(res, 'Comisión inválida (0 a 100, máximo 2 decimales)');
  const { rows } = await pool.query(
    `UPDATE sucursales SET nombre=COALESCE($2,nombre), empresa=COALESCE($3,empresa),
      ubicacion=COALESCE($4,ubicacion), extras=COALESCE($5,extras),
      logo_url=CASE WHEN $6::boolean THEN $7 ELSE logo_url END, activo=COALESCE($8,activo),
      comision_tarjeta=COALESCE($9,comision_tarjeta), comision_pedidosya=COALESCE($10,comision_pedidosya),
      modalidad_caja=COALESCE($11,modalidad_caja), updated_at=now()
      WHERE id=$1 RETURNING *`,
    [req.params.id, b.nombre == null ? null : String(b.nombre).trim(),
     b.empresa == null ? null : String(b.empresa).trim(),
     b.ubicacion == null ? null : String(b.ubicacion).trim(), b.extras ?? null,
     b.logoUrl !== undefined, logoUrlValue(b.logoUrl), activoValue(b.activo), comTj, comPy, ['turnos','jornada_unica'].includes(b.modalidadCaja) ? b.modalidadCaja : null]
  );
  if (!rows[0]) return res.status(404).json({ ok: false, message: 'Sucursal no encontrada' });
  res.json({ ok: true, data: mapSucursal(rows[0]) });
}));

router.delete('/sucursales/:id', requireAdmin, wrap(async (req, res) => {
  if (!canAccessSucursal(req.perfil, req.params.id)) return forbidden(res);
  const { rowCount } = await pool.query('DELETE FROM sucursales WHERE id = $1', [req.params.id]);
  if (!rowCount) return res.status(404).json({ ok: false, message: 'Sucursal no encontrada' });
  res.json({ ok: true });
}));

/* =========================================================
   Turnos y aperturas
   ========================================================= */
const moneyValue = (value) => {
  const txt = String(value ?? '').trim();
  if (!/^\d+(?:\.\d{1,2})?$/.test(txt)) return null;
  const amount = Number(txt);
  return Number.isFinite(amount) && amount >= 0 ? amount : null;
};
const mapTurno = (r) => ({ id:r.id, nombre:r.nombre, orden:r.orden, activo:r.activo });
const mapApertura = (r) => ({
  id:r.id, fecha:fechaStr(r.fecha), sucursalId:r.sucursal_id, turnoId:r.turno_id,
  usuarioUid:r.usuario_uid, username:r.username, inicioAt:iso(r.inicio_at),
  efectivoInicial:Number(r.efectivo_inicial), estado:r.estado, cierreAt:iso(r.cierre_at),
  cierreId:r.cierre_id, createdAt:iso(r.created_at), updatedAt:iso(r.updated_at)
});

router.get('/turnos', wrap(async (_req,res) => {
  const {rows}=await pool.query("SELECT * FROM turnos WHERE activo=true AND id IN ('dia','noche','dia_completo') ORDER BY orden,nombre");
  res.json({ok:true,data:rows.map(mapTurno)});
}));
router.post('/turnos', requireAdmin, (_req,res) => badRequest(res,'Los turnos disponibles son Día, Noche y Día completo.'));
router.get('/aperturas/activas', wrap(async (req,res) => {
  const {rows}=await pool.query(
    "SELECT * FROM aperturas WHERE usuario_uid=$1 AND estado='Abierto' ORDER BY inicio_at DESC",
    [req.perfil.uid]
  );
  res.json({ok:true,data:rows.map(mapApertura)});
}));
const HOY_GT_SQL = "to_char((now() AT TIME ZONE 'America/Guatemala')::date,'YYYY-MM-DD')";
// ¿Ya existe un cuadre (o un turno abierto) para esa sucursal, fecha y turno? Entonces no se repite.
async function turnoOcupado(db, sucursalId, fecha, turnoId) {
  const { rows } = await db.query(`SELECT 1 FROM cierres WHERE sucursal_id=$1 AND fecha=$2 AND turno_id=$3
    UNION ALL SELECT 1 FROM aperturas WHERE sucursal_id=$1 AND fecha=$2 AND turno_id=$3 AND estado<>'Anulada' LIMIT 1`, [sucursalId, fecha, turnoId]);
  return rows.length > 0;
}

router.post('/aperturas', soloCajero, wrap(async (req,res) => {
  const b=req.body||{};
  if(!b.sucursalId || !canAccessSucursal(req.perfil,b.sucursalId)) return forbidden(res);
  const efectivo=moneyValue(b.efectivoInicial);
  if(efectivo===null) return badRequest(res,'Efectivo inicial inválido');
  const {rows:[suc]}=await pool.query('SELECT modalidad_caja FROM sucursales WHERE id=$1',[b.sucursalId]);
  if(suc?.modalidad_caja==='jornada_unica') b.turnoId='dia_completo';
  const {rows:turnos}=await pool.query('SELECT id FROM turnos WHERE id=$1 AND activo=true',[b.turnoId]);
  if(!['dia','noche','dia_completo'].includes(b.turnoId)||!turnos.length) return badRequest(res,'Selecciona Día, Noche o Día completo');
  const {rows:[{hoy}]}=await pool.query(`SELECT ${HOY_GT_SQL} AS hoy`);
  // Por defecto hoy; se permite una fecha anterior para registrar un cuadre que quedó pendiente.
  const fecha=b.fecha?String(b.fecha):hoy;
  if(!FECHA_RE.test(fecha)||fecha>hoy) return badRequest(res,'Fecha inválida: no puede ser futura');
  const result=await withTx(async c=>{
    await c.query('SELECT pg_advisory_xact_lock(hashtext($1))',[`${b.sucursalId}|${fecha}|${b.turnoId}`]);
    if(await turnoOcupado(c,b.sucursalId,fecha,b.turnoId)) return {status:409,message:'Ya existe un cuadre para esa fecha y turno. Solo el administrador puede habilitarlo para corrección.'};
    const {rows}=await c.query(
      "INSERT INTO aperturas(fecha,sucursal_id,turno_id,usuario_uid,username,efectivo_inicial) VALUES($1,$2,$3,$4,$5,$6) RETURNING *",
      [fecha,b.sucursalId,b.turnoId,req.perfil.uid,req.perfil.username,efectivo]);
    return {row:rows[0]};
  });
  if(result.status) return res.status(result.status).json({ok:false,message:result.message});
  res.status(201).json({ok:true,data:mapApertura(result.row)});
}));

// Turnos abiertos de la sucursal (supervisión del administrador).
router.get('/aperturas/abiertas', requireAdmin, wrap(async (req,res) => {
  const id=String(req.query.sucursalId||'');
  if(!id||!canAccessSucursal(req.perfil,id)) return forbidden(res);
  const {rows}=await pool.query(`SELECT a.*,
      (SELECT COUNT(*) FROM pagos p WHERE p.apertura_id=a.id)::int AS pagos
    FROM aperturas a WHERE ($1='all' OR a.sucursal_id=$1) AND a.estado='Abierto' ORDER BY a.inicio_at`,[id]); // 'all' = todas las sucursales
  res.json({ok:true,data:rows.map(r=>({...mapApertura(r),movimientos:r.pagos}))});
}));

// Anular un turno abierto por error (sin movimientos). No se borra: queda como 'Anulada'.
router.post('/aperturas/:id/anular', requireAdmin, wrap(async (req,res) => {
  const motivo=String(req.body?.motivo||'').trim().slice(0,300);
  if(!motivo) return badRequest(res,'Indica el motivo de la anulación');
  const result=await withTx(async c=>{
    const {rows:[a]}=await c.query('SELECT * FROM aperturas WHERE id=$1 FOR UPDATE',[req.params.id]);
    if(!a) return {status:404,message:'Turno no encontrado'};
    if(!canAccessSucursal(req.perfil,a.sucursal_id)) return {status:403,message:'Sin acceso a esta sucursal'};
    if(a.estado!=='Abierto') return {status:409,message:'Solo se anulan turnos abiertos'};
    const {rows:[m]}=await c.query(`SELECT COUNT(*) AS n FROM pagos WHERE apertura_id=$1`,[a.id]);
    if(Number(m.n)>0) return {status:409,message:'El turno tiene movimientos registrados; debe cerrarse con su cuadre'};
    await c.query("UPDATE aperturas SET estado='Anulada',anulada_at=now(),anulada_por=$2,anulada_motivo=$3,updated_at=now() WHERE id=$1",
      [a.id,{uid:req.perfil.uid,username:req.perfil.username},motivo]);
    return {ok:true};
  });
  if(result.status) return res.status(result.status).json({ok:false,message:result.message});
  res.json({ok:true});
}));


router.get('/caja/estado', wrap(async (req,res) => {
  const id = ['admin', 'superadmin'].includes(req.perfil.role) ? String(req.query.sucursalId || '') : req.perfil.sucursalId;
  if (!id || !canAccessSucursal(req.perfil,id)) return forbidden(res);
  const {rows} = await pool.query(`SELECT a.id, a.efectivo_inicial, a.inicio_at,
    COALESCE((SELECT SUM(p.total_utilizado) FROM pagos p WHERE p.apertura_id=a.id AND p.forma_pago='Efectivo'),0) AS salidas
    FROM aperturas a WHERE a.sucursal_id=$1 AND a.estado='Abierto' ORDER BY a.inicio_at DESC LIMIT 1`,[id]);
  const a=rows[0];
  const base={aperturaId:a?.id||null,efectivoInicial:a?Number(a.efectivo_inicial):0,inicioAt:iso(a?.inicio_at)};
  // El cajero no recibe salidas/depósitos ni el efectivo que debería haber.
  if(!['admin', 'superadmin'].includes(req.perfil.role)) return res.json({ok:true,data:base});
  res.json({ok:true,data:{...base,efectivoDisponible:a ? Number(a.efectivo_inicial)-Number(a.salidas) : 0,
    salidas:a?Number(a.salidas):0}});
}));

/* =========================================================
   Cierres (cuadres)
   ========================================================= */

router.get('/cierres', wrap(async (req, res) => {
  const { fecha, sucursalId, desde, hasta } = req.query;
  const where = [];
  const params = [];

  // Viewer: solo ve su sucursal (sin sucursal asignada no ve nada).
  const scope = ['admin', 'superadmin'].includes(req.perfil.role) ? sucursalId : req.perfil.sucursalId;
  if (!scope && !['admin', 'superadmin'].includes(req.perfil.role)) return res.json({ ok: true, data: [] });
  if(!['admin', 'superadmin'].includes(req.perfil.role)) { params.push(req.perfil.uid); where.push(`usuario_uid = $${params.length}`); }
  if (scope && scope !== 'all') {
    params.push(String(scope));
    where.push(`sucursal_id = $${params.length}`);
  }
  if (fecha) {
    if (!FECHA_RE.test(String(fecha))) return badRequest(res, 'fecha debe ser YYYY-MM-DD');
    params.push(String(fecha));
    where.push(`fecha = $${params.length}`);
  }
  for (const [valor, op] of [[desde, '>='], [hasta, '<=']]) {
    if (!valor) continue;
    if (!FECHA_RE.test(String(valor))) return badRequest(res, 'desde/hasta deben ser YYYY-MM-DD');
    params.push(String(valor));
    where.push(`fecha ${op} $${params.length}`);
  }

  const sql = `SELECT * FROM cierres ${where.length ? 'WHERE ' + where.join(' AND ') : ''} ORDER BY fecha DESC, created_at DESC`;
  const { rows } = await pool.query(sql, params);
  res.json({ ok: true, data: rows.map((r) => cierreParaRol(req.perfil, mapCierre(r))) });
}));

async function comprasDe(db, cierreId) {
  const { rows } = await db.query(`SELECT k.*, COALESCE(json_agg(json_build_object('producto',i.producto,'cantidad',i.cantidad,
      'precioUnitario',i.precio_unitario,'subtotal',i.subtotal,'id',i.id,'productoId',i.producto_id) ORDER BY i.id) FILTER (WHERE i.id IS NOT NULL),'[]') AS items
    FROM compras k LEFT JOIN compra_items i ON i.compra_id=k.id WHERE k.cierre_id=$1 GROUP BY k.id ORDER BY k.created_at`, [cierreId]);
  return rows.map((k) => ({ id: k.id, proveedorId: k.proveedor_id, proveedorNombre: k.proveedor_nombre, documento: k.documento,
    fecha: fechaStr(k.fecha), tipo: k.tipo, formaPago: k.forma_pago, observaciones: k.observaciones, total: Number(k.total),
    cuentaPorPagarId: k.cuenta_por_pagar_id, archivoUrl: k.archivo_url || '',
    items: k.items.map((i) => ({ id: i.id, productoId: i.productoId || null, producto: i.producto, cantidad: Number(i.cantidad), precioUnitario: Number(i.precioUnitario), subtotal: Number(i.subtotal) })) }));
}

router.get('/cierres/:id', wrap(async (req, res) => {
  const { rows } = await pool.query('SELECT c.*, a.efectivo_inicial FROM cierres c LEFT JOIN aperturas a ON a.id=c.apertura_id WHERE c.id = $1', [req.params.id]);
  if (!rows[0]) return res.status(404).json({ ok: false, message: 'Cuadre no encontrado' });
  if (!canAccessSucursal(req.perfil, rows[0].sucursal_id) || (!['admin', 'superadmin'].includes(req.perfil.role) && rows[0].usuario_uid !== req.perfil.uid)) return forbidden(res);
  res.json({ ok: true, data: { ...cierreParaRol(req.perfil, mapCierre(rows[0])), compras: await comprasDe(pool, rows[0].id), solicitudes: await solicitudesDe(pool, rows[0].id) } });
}));

router.get('/cierres/:id/detalle', requireAdmin, wrap(async (req, res) => {
  const { rows: [c] } = await pool.query(`SELECT c.*, a.efectivo_inicial, a.inicio_at AS apertura_inicio, a.created_at AS apertura_registrada,
      a.username AS apertura_usuario, s.nombre AS sucursal_nombre, s.comision_tarjeta, s.comision_pedidosya
    FROM cierres c LEFT JOIN aperturas a ON a.id=c.apertura_id JOIN sucursales s ON s.id=c.sucursal_id WHERE c.id=$1`, [req.params.id]);
  if (!c) return res.status(404).json({ ok: false, message: 'Cuadre no encontrado' });
  if (!canAccessSucursal(req.perfil, c.sucursal_id)) return forbidden(res);
  const { rows: pagos } = c.apertura_id ? await pool.query('SELECT * FROM pagos WHERE apertura_id=$1 ORDER BY created_at', [c.apertura_id]) : { rows: [] };
  const { rows: eventos } = await pool.query('SELECT * FROM cierre_eventos WHERE cierre_id=$1 ORDER BY created_at', [c.id]);
  // Siguiente apertura de la sucursal: su efectivo inicial se compara con el dinero que se dejó en caja (solo aviso).
  const { rows: [sig] } = c.cierre_at ? await pool.query(`SELECT id, fecha, turno_id, username, efectivo_inicial, inicio_at FROM aperturas
    WHERE sucursal_id=$1 AND created_at>$2 AND id IS DISTINCT FROM $3 ORDER BY created_at LIMIT 1`, [c.sucursal_id, c.cierre_at, c.apertura_id]) : { rows: [] };
  res.json({ ok: true, data: {
    // Comisión: histórica si el cierre ya quedó liquidado; si no, la vigente de su sucursal (la decide el backend).
    cierre: { ...mapCierre(c), totales: conComisiones(c.totales, c, comisionAplicable(c)),
      sistemaRegistradoPor: c.sistema_registrado_por, sistemaRegistradoAt: iso(c.sistema_registrado_at) },
    sucursal: c.sucursal_nombre,
    apertura: c.apertura_id ? { id: c.apertura_id, usuario: c.apertura_usuario, inicioAt: iso(c.apertura_inicio), registradaAt: iso(c.apertura_registrada),
      efectivoInicial: Number(c.efectivo_inicial) } : null,
    compras: await comprasDe(pool, c.id),
    solicitudes: await solicitudesDe(pool, c.id),
    siguienteApertura: sig ? { fecha: sig.fecha, turnoId: sig.turno_id, usuario: sig.username, efectivoInicial: Number(sig.efectivo_inicial), inicioAt: iso(sig.inicio_at) } : null,
    pagos: pagos.map((p) => ({ ...mapPago(p), formaPago: p.forma_pago, proveedor: !!p.cuenta_por_pagar_id, delCuadre: p.origen_cierre_id === c.id })),
    eventos: eventos.map((e) => ({ accion: e.accion, actor: e.actor_nombre, detalle: e.detalle, at: iso(e.created_at) })),
  } });
}));

const hoyGT = async (db) => (await db.query(`SELECT ${HOY_GT_SQL} AS hoy`)).rows[0].hoy;
const httpError = (e) => (e && e.status ? { status: e.status, message: e.message } : null);

// Movimientos registrados durante un turno abierto. Cada POST confirma un registro independiente.
const aperturaPropia = async (c, id, perfil, bloquear = false) => {
  const { rows: [a] } = await c.query(`SELECT * FROM aperturas WHERE id=$1 ${bloquear ? 'FOR UPDATE' : ''}`, [id]);
  if (!a) throw Object.assign(new Error('Apertura no encontrada'), { status: 404 });
  if (a.usuario_uid !== perfil.uid || !canAccessSucursal(perfil, a.sucursal_id))
    throw Object.assign(new Error('No puedes registrar movimientos en este turno'), { status: 403 });
  if (a.estado !== 'Abierto') throw Object.assign(new Error('El turno ya está cerrado'), { status: 409 });
  return a;
};
const movimientoError = (e, res) => {
  const h = httpError(e);
  if (h) return res.status(h.status).json({ ok: false, message: h.message });
  throw e;
};

router.get('/aperturas/:id/registros', soloCajero, wrap(async (req, res) => {
  try {
    await aperturaPropia(pool, req.params.id, req.perfil);
    const { rows: compras } = await pool.query(`SELECT k.*, COALESCE(json_agg(json_build_object('producto',i.producto,'cantidad',i.cantidad,
      'precioUnitario',i.precio_unitario,'subtotal',i.subtotal,'id',i.id,'productoId',i.producto_id) ORDER BY i.id)
      FILTER (WHERE i.id IS NOT NULL),'[]') AS items FROM compras k LEFT JOIN compra_items i ON i.compra_id=k.id
      WHERE k.apertura_id=$1 AND k.cierre_id IS NULL GROUP BY k.id ORDER BY k.created_at,k.id`, [req.params.id]);
    const { rows: gastos } = await pool.query('SELECT id,gasto FROM turno_gastos WHERE apertura_id=$1 ORDER BY created_at,id', [req.params.id]);
    res.json({ ok: true, data: { compras: compras.map((k) => ({ id: k.id, proveedorId: k.proveedor_id,
      proveedorNombre: k.proveedor_nombre, documento: k.documento, fecha: fechaStr(k.fecha), tipo: k.tipo,
      formaPago: k.forma_pago, observaciones: k.observaciones, total: Number(k.total), archivoUrl: k.archivo_url || '',
      items: k.items.map((i) => ({ id: i.id, productoId: i.productoId || null, producto: i.producto,
        cantidad: Number(i.cantidad), precioUnitario: Number(i.precioUnitario), subtotal: Number(i.subtotal) })) })),
      gastos: gastos.map((g) => ({ id: g.id, ...g.gasto })) } });
  } catch (e) { movimientoError(e, res); }
}));

router.post('/aperturas/:id/compras', soloCajero, wrap(async (req, res) => {
  const v = validarCuadre({ compras: [req.body] }, await hoyGT(pool), { soloMovimientos: true });
  if (v.error) return badRequest(res, v.error);
  try {
    const id = await withTx(async (c) => {
      const a = await aperturaPropia(c, req.params.id, req.perfil, true);
      await aplicarEfectos(c, { cierreId: null, apertura: a, perfil: req.perfil, compras: v.compras, gastos: [] });
      const { rows: [k] } = await c.query('SELECT id FROM compras WHERE apertura_id=$1 AND cierre_id IS NULL ORDER BY created_at DESC,id DESC LIMIT 1', [a.id]);
      return k.id;
    });
    res.status(201).json({ ok: true, data: { id } });
  } catch (e) { movimientoError(e, res); }
}));

router.post('/aperturas/:id/gastos', soloCajero, wrap(async (req, res) => {
  const v = validarCuadre({ gastos: [req.body] }, await hoyGT(pool), { soloMovimientos: true });
  if (v.error) return badRequest(res, v.error);
  try {
    const id = await withTx(async (c) => {
      const a = await aperturaPropia(c, req.params.id, req.perfil, true);
      const [gasto] = await aplicarEfectos(c, { cierreId: null, apertura: a, perfil: req.perfil, compras: [], gastos: v.gastos });
      const { rows: [row] } = await c.query('INSERT INTO turno_gastos(apertura_id,gasto,pago_ids) VALUES($1,$2,$3) RETURNING id',
        [a.id, JSON.stringify(gasto), gasto.pagoIds || []]);
      return row.id;
    });
    res.status(201).json({ ok: true, data: { id } });
  } catch (e) { movimientoError(e, res); }
}));

// Cerrar turno (cajero): guarda ventas reportadas, compras, gastos/pagos y sus efectos; calcula a ciegas.
// Compras y Gastos se confirman siempre: con al menos un registro, o marcando explícitamente que no hubo.
const revisionMovimientos=(b,nCompras,nGastos)=>{
  if(!nCompras&&b.sinCompras!==true) return {status:400,message:'Compras: confirma "No hubo compras" o registra al menos una compra.'};
  if(!nGastos&&b.sinGastos!==true) return {status:400,message:'Gastos: confirma "No hubo gastos ni pagos" o registra al menos un gasto/pago.'};
  return {sinCompras:!nCompras,sinGastos:!nGastos};
};

router.post('/cierres', soloCajero, wrap(async (req,res) => {
  const b=req.body||{};
  if(!b.aperturaId) return badRequest(res,'Debe realizar la apertura de turno antes de registrar el cuadre.');
  const hoy=await hoyGT(pool);
  const v=validarCuadre(b,hoy); if(v.error) return badRequest(res,v.error);
  const result=await withTx(async c=>{
    const {rows:[a]}=await c.query('SELECT * FROM aperturas WHERE id=$1 FOR UPDATE',[b.aperturaId]);
    if(!a) return {status:404,message:'Apertura no encontrada'};
    if(a.estado!=='Abierto') return {status:409,message:'El turno ya está cerrado'};
    if(a.usuario_uid!==req.perfil.uid || !canAccessSucursal(req.perfil,a.sucursal_id)) return {status:403,message:'No puedes cerrar este turno'};
    const {rows:dup}=await c.query('SELECT 1 FROM cierres WHERE sucursal_id=$1 AND fecha=$2 AND turno_id=$3',[a.sucursal_id,a.fecha,a.turno_id]);
    if(dup.length) return {status:409,message:'Ya existe un cuadre para esa fecha y turno.'};
    // Movimientos guardados durante el turno + los que llegan al cerrar.
    const {rows:[mov]}=await c.query(`SELECT (SELECT COUNT(*)::int FROM compras WHERE apertura_id=$1 AND cierre_id IS NULL) AS compras,
      (SELECT COUNT(*)::int FROM turno_gastos WHERE apertura_id=$1) AS gastos`,[a.id]);
    const rev=revisionMovimientos(b,mov.compras+v.compras.length,mov.gastos+v.gastos.length); if(rev.status) return rev;
    // La venta se toma de las transacciones del POS del turno, nunca del formulario de cierre.
    const {rows:[pos]}=await c.query(`SELECT COALESCE(SUM(total) FILTER(WHERE forma_pago='Efectivo'),0) efectivo,
      COALESCE(SUM(total) FILTER(WHERE forma_pago IN ('Tarjeta','Transferencia')),0) tarjeta,
      COALESCE(SUM(total) FILTER(WHERE forma_pago='PedidosYa'),0) pedidos FROM pos_ventas WHERE apertura_id=$1 AND estado='Completada'`,[a.id]);
    const efectivoPOS=Number(pos.efectivo), tarjetaPOS=Number(pos.tarjeta), pedidosYaPOS=Number(pos.pedidos);
    const sistemaPOS=[{efectivo:String(efectivoPOS),tarjeta:String(tarjetaPOS),pedidosYa:String(pedidosYaPOS)}];
    const arqueo=[{efectivoManual:String(efectivoPOS),dejaEnCaja:String(v.ventas.dejaEnCaja),tarjeta:String(tarjetaPOS),pedidosYa:String(pedidosYaPOS),totalFel:String(v.ventas.totalFel),sinCompras:rev.sinCompras,sinGastos:rev.sinGastos}];
    const {rows:[row]}=await c.query(`INSERT INTO cierres(fecha,sucursal_id,username,created_by,arqueo,cierre,gastos,comentario,categorias,faltante_pagado,
        kpi_depositos_at_save,extras,totales,total_general,turno_id,usuario_uid,inicio_at,cierre_at,estado,apertura_id)
      VALUES($1,$2,$3,$4,$5,$6,'[]','','[]',0,$7,'{}','{}',$8,$9,$10,$11,now(),'Cerrado',$12) RETURNING id,cierre_at`,
      [a.fecha,a.sucursal_id,a.username,{uid:req.perfil.uid,username:req.perfil.username,email:req.perfil.email},JSON.stringify(arqueo),JSON.stringify(sistemaPOS),
       efectivoPOS,efectivoPOS,a.turno_id,a.usuario_uid,a.inicio_at,a.id]);
    await c.query('UPDATE pos_ventas SET cierre_id=$2 WHERE apertura_id=$1 AND estado=\'Completada\'', [a.id,row.id]);
    // Los movimientos guardados durante el turno ya produjeron sus efectos: solo se asocian.
    await c.query('UPDATE compras SET cierre_id=$2 WHERE apertura_id=$1 AND cierre_id IS NULL',[a.id,row.id]);
    await c.query(`UPDATE pagos p SET origen_cierre_id=$2 FROM compras k
      WHERE k.apertura_id=$1 AND k.cierre_id=$2 AND k.pago_id=p.id AND p.origen_cierre_id IS NULL`,[a.id,row.id]);
    const {rows:previos}=await c.query('SELECT gasto,pago_ids FROM turno_gastos WHERE apertura_id=$1 ORDER BY created_at,id',[a.id]);
    for(const previo of previos) if(previo.pago_ids.length)
      await c.query('UPDATE pagos SET origen_cierre_id=$2 WHERE id=ANY($1::text[]) AND origen_cierre_id IS NULL',[previo.pago_ids,row.id]);
    const nuevos=await aplicarEfectos(c,{cierreId:row.id,apertura:a,perfil:req.perfil,compras:v.compras,gastos:v.gastos});
    const gastos=[...previos.map(x=>x.gasto),...nuevos];
    await c.query('UPDATE cierres SET gastos=$2 WHERE id=$1',[row.id,JSON.stringify(gastos)]);
    await c.query("UPDATE aperturas SET estado='Cerrado',cierre_at=$2,cierre_id=$3,updated_at=now() WHERE id=$1",[a.id,row.cierre_at,row.id]);
    await recalcular(c,row.id);
    {
      const {rows:[t]}=await c.query(`SELECT * FROM (SELECT c.*,a.efectivo_inicial,s.comision_tarjeta,s.comision_pedidosya FROM cierres c JOIN aperturas a ON a.id=c.apertura_id JOIN sucursales s ON s.id=c.sucursal_id WHERE c.id=$1) x`,[row.id]);
      const totals={...(t.totales||{}),ventasEfectivo:efectivoPOS,ventasTarjeta:tarjetaPOS,ventasPedidosYa:pedidosYaPOS,ventasTotales:efectivoPOS+tarjetaPOS+pedidosYaPOS,netoSobreSistema:true};
      const esperado=Math.round((Number(t.efectivo_inicial)+efectivoPOS-Number(totals.salidasEfectivo||0))*100)/100;
      totals.efectivoEsperado=esperado;totals.diferenciaVentasEfectivo=Math.round((Number(totals.ventasEfectivoReportadas||0)-efectivoPOS)*100)/100;
      if(totals.modoFondo){totals.diferenciaCaja=totals.diferenciaVentasEfectivo;totals.efectivoLiquidar=Math.max(0,Math.round((esperado-Number(totals.dejaEnCaja||0))*100)/100);}
      const tj=Math.round(tarjetaPOS*Number(t.comision_tarjeta||0))/100,py=Math.round(pedidosYaPOS*Number(t.comision_pedidosya||0))/100;
      Object.assign(totals,{comisionTarjetaPct:Number(t.comision_tarjeta||0),comisionTarjeta:tj,netoTarjeta:Math.round((tarjetaPOS-tj)*100)/100,comisionPedidosYaPct:Number(t.comision_pedidosya||0),comisionPedidosYa:py,netoPedidosYa:Math.round((pedidosYaPOS-py)*100)/100});
      const efectivoBase=Number(totals.modoFondo && totals.efectivoLiquidar != null ? totals.efectivoLiquidar : (totals.efectivoContado??totals.efectivoLiquidar??0));
      await c.query('UPDATE cierres SET totales=$2,total_general=$3,kpi_depositos_at_save=$4 WHERE id=$1',[row.id,JSON.stringify(totals),efectivoBase+Number(t.faltante_pagado||0),efectivoBase]);
      await c.query('SELECT recompute_sucursal_kpi($1)',[a.sucursal_id]);
    }
    await registrarEvento(c,row.id,'cerrado',req.perfil,{compras:v.compras.length,gastos:v.gastos.length});
    const {rows:[full]}=await c.query('SELECT c.*,a.efectivo_inicial FROM cierres c LEFT JOIN aperturas a ON a.id=c.apertura_id WHERE c.id=$1',[row.id]);
    return {row:full};
  }).catch(e=>{const h=httpError(e);if(h)return h;throw e;});
  if(result.status) return res.status(result.status).json({ok:false,message:result.message});
  res.status(201).json({ok:true,data:cierreParaRol(req.perfil,mapCierre(result.row))});
}));

// Habilitar un cuadre cerrado para corrección (solo administrador).
router.post('/cierres/:id/habilitar-correccion', requireAdmin, wrap(async (req,res) => {
  const motivo=String(req.body?.motivo||'').trim().slice(0,300);
  if(!motivo) return badRequest(res,'Indica el motivo de la corrección');
  const result=await withTx(async c=>{
    const {rows:[x]}=await c.query('SELECT id,sucursal_id,estado FROM cierres WHERE id=$1 FOR UPDATE',[req.params.id]);
    if(!x) return {status:404,message:'Cuadre no encontrado'};
    if(!canAccessSucursal(req.perfil,x.sucursal_id)) return {status:403,message:'Sin acceso a esta sucursal'};
    if(x.estado!=='Cerrado') return {status:409,message:'Solo se habilitan cuadres cerrados'};
    await c.query("UPDATE cierres SET estado='Corrección',updated_at=now() WHERE id=$1",[x.id]);
    // Si el cajero tenía una solicitud pendiente, queda aprobada con esta habilitación.
    await c.query("UPDATE solicitudes_correccion SET estado='Aprobada',respondido_por=$2,respondido_at=now(),comentario_respuesta=$3 WHERE cierre_id=$1 AND estado='Pendiente'",
      [x.id,{uid:req.perfil.uid,username:req.perfil.username},motivo]);
    await registrarEvento(c,x.id,'habilitado_correccion',req.perfil,{motivo});
    return {ok:true};
  });
  if(result.status) return res.status(result.status).json({ok:false,message:result.message});
  res.json({ok:true});
}));


/* ---------- Solicitudes de corrección: el cajero pide reabrir un cierre; el administrador aprueba o rechaza ---------- */
const mapSolicitud = (s) => ({ id: s.id, cierreId: s.cierre_id, sucursalId: s.sucursal_id, motivo: s.motivo, estado: s.estado,
  solicitadoPor: s.solicitado_por?.username || '', solicitadoAt: iso(s.solicitado_at),
  respondidoPor: s.respondido_por?.username || null, respondidoAt: iso(s.respondido_at), comentarioRespuesta: s.comentario_respuesta || '',
  corregidoPor: s.corregido_por?.username || null, corregidoAt: iso(s.corregido_at), cambios: s.cambios || null,
  ...(s.fecha ? { fecha: fechaStr(s.fecha), turnoId: s.turno_id, cajero: s.username, sucursal: s.sucursal_nombre } : {}) });
const solicitudesDe = async (db, cierreId) =>
  (await db.query('SELECT * FROM solicitudes_correccion WHERE cierre_id=$1 ORDER BY solicitado_at DESC', [cierreId])).rows.map(mapSolicitud);
const actorDe = (p) => ({ uid: p.uid, username: p.username || p.email || '' });

// El cajero que registró el cierre solicita reabrirlo (motivo obligatorio). El cierre sigue bloqueado.
router.post('/cierres/:id/solicitar-correccion', soloCajero, wrap(async (req, res) => {
  const motivo = String(req.body?.motivo || '').trim().slice(0, 500);
  if (!motivo) return badRequest(res, 'Indica el motivo de la corrección');
  const result = await withTx(async (c) => {
    const { rows: [x] } = await c.query('SELECT id,sucursal_id,estado,usuario_uid FROM cierres WHERE id=$1 FOR UPDATE', [req.params.id]);
    if (!x) return { status: 404, message: 'Cuadre no encontrado' };
    if (x.usuario_uid !== req.perfil.uid || !canAccessSucursal(req.perfil, x.sucursal_id)) return { status: 403, message: 'Solo el cajero que registró el cierre puede solicitar su corrección' };
    if (x.estado !== 'Cerrado') return { status: 409, message: 'El cierre ya está habilitado para corrección' };
    const { rows: [abierta] } = await c.query("SELECT id FROM solicitudes_correccion WHERE cierre_id=$1 AND estado IN ('Pendiente','Aprobada')", [x.id]);
    if (abierta) return { status: 409, message: 'Ya hay una solicitud de corrección pendiente para este cierre' };
    const { rows: [s] } = await c.query(`INSERT INTO solicitudes_correccion(cierre_id,sucursal_id,motivo,solicitado_por) VALUES($1,$2,$3,$4) RETURNING *`,
      [x.id, x.sucursal_id, motivo, actorDe(req.perfil)]);
    await registrarEvento(c, x.id, 'correccion_solicitada', req.perfil, { motivo, solicitudId: s.id });
    return { data: mapSolicitud(s) };
  });
  if (result.status) return res.status(result.status).json({ ok: false, message: result.message });
  res.status(201).json({ ok: true, data: result.data });
}));

// Solicitudes para el administrador (por defecto, las pendientes). sucursalId 'all' = todas.
router.get('/solicitudes-correccion', requireAdmin, wrap(async (req, res) => {
  const suc = String(req.query.sucursalId || 'all');
  if (suc !== 'all' && !canAccessSucursal(req.perfil, suc)) return forbidden(res);
  const estado = ['Pendiente', 'Aprobada', 'Rechazada', 'Corregida'].includes(req.query.estado) ? req.query.estado : 'Pendiente';
  const { rows } = await pool.query(`SELECT s.*, c.fecha, c.turno_id, c.username, su.nombre AS sucursal_nombre FROM solicitudes_correccion s
    JOIN cierres c ON c.id=s.cierre_id JOIN sucursales su ON su.id=s.sucursal_id
    WHERE s.estado=$1 AND ($2='all' OR s.sucursal_id=$2) ORDER BY s.solicitado_at`, [estado, suc]);
  res.json({ ok: true, data: rows.map(mapSolicitud) });
}));

// Aprobar (habilita el cierre para corrección) o rechazar (sigue cerrado; comentario obligatorio).
router.post('/solicitudes-correccion/:id/:accion(aprobar|rechazar)', requireAdmin, wrap(async (req, res) => {
  const aprobar = req.params.accion === 'aprobar';
  const comentario = String(req.body?.comentario || '').trim().slice(0, 500);
  if (!aprobar && !comentario) return badRequest(res, 'Indica el motivo del rechazo');
  const result = await withTx(async (c) => {
    const { rows: [s] } = await c.query('SELECT * FROM solicitudes_correccion WHERE id=$1 FOR UPDATE', [req.params.id]);
    if (!s) return { status: 404, message: 'Solicitud no encontrada' };
    if (!canAccessSucursal(req.perfil, s.sucursal_id)) return { status: 403, message: 'Sin acceso a esta sucursal' };
    if (s.estado !== 'Pendiente') return { status: 409, message: 'La solicitud ya fue respondida' };
    const { rows: [x] } = await c.query('SELECT id,estado FROM cierres WHERE id=$1 FOR UPDATE', [s.cierre_id]);
    if (aprobar && x.estado !== 'Cerrado') return { status: 409, message: 'El cierre no está cerrado' };
    const { rows: [r] } = await c.query(`UPDATE solicitudes_correccion SET estado=$2,respondido_por=$3,respondido_at=now(),comentario_respuesta=$4
      WHERE id=$1 RETURNING *`, [s.id, aprobar ? 'Aprobada' : 'Rechazada', actorDe(req.perfil), comentario]);
    if (aprobar) await c.query("UPDATE cierres SET estado='Corrección',updated_at=now() WHERE id=$1", [s.cierre_id]);
    await registrarEvento(c, s.cierre_id, aprobar ? 'correccion_aprobada' : 'correccion_rechazada', req.perfil, { solicitudId: s.id, comentario });
    return { data: mapSolicitud(r) };
  });
  if (result.status) return res.status(result.status).json({ ok: false, message: result.message });
  res.json({ ok: true, data: result.data });
}));

// Corregir un cuadre habilitado (el cajero que lo registró). Revierte sus efectos y los vuelve a aplicar.
router.put('/cierres/:id/correccion', soloCajero, wrap(async (req,res) => {
  const hoy=await hoyGT(pool);
  const v=validarCuadre(req.body||{},hoy); if(v.error) return badRequest(res,v.error);
  const result=await withTx(async c=>{
    const {rows:[x]}=await c.query('SELECT * FROM cierres WHERE id=$1 FOR UPDATE',[req.params.id]);
    if(!x) return {status:404,message:'Cuadre no encontrado'};
    if(x.usuario_uid!==req.perfil.uid||!canAccessSucursal(req.perfil,x.sucursal_id)) return {status:403,message:'Sin acceso a este cuadre'};
    if(x.estado!=='Corrección') return {status:409,message:'El cuadre está cerrado. Solo el administrador puede habilitarlo para corrección.'};
    const rev=revisionMovimientos(req.body||{},v.compras.length,v.gastos.length); if(rev.status) return rev;
    const {rows:[a]}=await c.query('SELECT * FROM aperturas WHERE id=$1',[x.apertura_id]);
    const antes={ventas:x.arqueo?.[0]||{},gastos:(x.gastos||[]).length};
    const sumaGastos=(gs)=>Math.round((gs||[]).reduce((s,g)=>s+(Number(g.cantidad)||0),0)*100)/100;
    const {rows:[cAntes]}=await c.query('SELECT COUNT(*)::int AS n,COALESCE(SUM(total),0) AS total FROM compras WHERE cierre_id=$1',[x.id]);
    const {rows:[pos]}=await c.query(`SELECT COALESCE(SUM(total) FILTER(WHERE forma_pago='Efectivo'),0) efectivo,
      COALESCE(SUM(total) FILTER(WHERE forma_pago IN ('Tarjeta','Transferencia')),0) tarjeta,
      COALESCE(SUM(total) FILTER(WHERE forma_pago='PedidosYa'),0) pedidos FROM pos_ventas WHERE apertura_id=$1 AND estado='Completada'`,[x.apertura_id]);
    const efectivoPOS=Number(pos.efectivo), tarjetaPOS=Number(pos.tarjeta), pedidosYaPOS=Number(pos.pedidos);
    const sistemaPOS=[{efectivo:String(efectivoPOS),tarjeta:String(tarjetaPOS),pedidosYa:String(pedidosYaPOS)}];
    await c.query('DELETE FROM turno_gastos WHERE apertura_id=$1',[x.apertura_id]);
    await revertirEfectos(c,x.id);
    const arqueo=[{efectivoManual:String(efectivoPOS),dejaEnCaja:String(v.ventas.dejaEnCaja),tarjeta:String(tarjetaPOS),pedidosYa:String(pedidosYaPOS),totalFel:String(v.ventas.totalFel),sinCompras:rev.sinCompras,sinGastos:rev.sinGastos}];
    await c.query("UPDATE cierres SET arqueo=$2,cierre=$3,estado='Cerrado',updated_at=now() WHERE id=$1",[x.id,JSON.stringify(arqueo),JSON.stringify(sistemaPOS)]);
    const gastos=await aplicarEfectos(c,{cierreId:x.id,apertura:a,perfil:req.perfil,compras:v.compras,gastos:v.gastos});
    await c.query('UPDATE cierres SET gastos=$2 WHERE id=$1',[x.id,JSON.stringify(gastos)]);
    await recalcular(c,x.id);
    // Qué cambió (para el historial y la solicitud aprobada).
    const etiquetas={efectivoManual:'Ventas en efectivo',efectivoContado:'Efectivo contado al cierre',dejaEnCaja:'Dinero que se deja en caja',tarjeta:'Tarjeta',pedidosYa:'PedidosYa',totalFel:'Total facturado FEL'};
    const cambios=Object.entries(etiquetas).filter(([k])=>Number(antes.ventas[k]||0)!==Number(arqueo[0][k]||0))
      .map(([k,l])=>({campo:l,antes:Number(antes.ventas[k]||0),despues:Number(arqueo[0][k]||0)}));
    const comprasDespues=Math.round(v.compras.reduce((s,k)=>s+k.total,0)*100)/100;
    if(Number(cAntes.total)!==comprasDespues||cAntes.n!==v.compras.length)cambios.push({campo:'Compras',antes:`${cAntes.n} · Q${Number(cAntes.total).toFixed(2)}`,despues:`${v.compras.length} · Q${comprasDespues.toFixed(2)}`});
    if(sumaGastos(x.gastos)!==sumaGastos(gastos)||(x.gastos||[]).length!==gastos.length)cambios.push({campo:'Gastos y pagos',antes:`${(x.gastos||[]).length} · Q${sumaGastos(x.gastos).toFixed(2)}`,despues:`${gastos.length} · Q${sumaGastos(gastos).toFixed(2)}`});
    const {rows:[sol]}=await c.query("UPDATE solicitudes_correccion SET estado='Corregida',corregido_por=$2,corregido_at=now(),cambios=$3 WHERE cierre_id=$1 AND estado='Aprobada' RETURNING id",
      [x.id,{uid:req.perfil.uid,username:req.perfil.username},JSON.stringify(cambios)]);
    await registrarEvento(c,x.id,'corregido',req.perfil,{antes,despues:{ventas:arqueo[0],gastos:gastos.length,compras:v.compras.length},cambios,solicitudId:sol?.id||null});
    const {rows:[full]}=await c.query('SELECT c.*,a.efectivo_inicial FROM cierres c LEFT JOIN aperturas a ON a.id=c.apertura_id WHERE c.id=$1',[x.id]);
    return {row:full};
  }).catch(e=>{const h=httpError(e);if(h)return h;throw e;});
  if(result.status) return res.status(result.status).json({ok:false,message:result.message});
  res.json({ok:true,data:cierreParaRol(req.perfil,mapCierre(result.row))});
}));

// Datos del sistema (POS) confirmados o ajustados por administración: se usan para calcular
// el efectivo esperado y las diferencias contra lo que registró el cajero al cierre.
router.patch('/cierres/:id/sistema', requireAdmin, wrap(async (req,res) => {
  const b=req.body||{};
  const vals={};
  for(const k of ['efectivo','tarjeta','pedidosYa']){
    const raw=b[k]===''||b[k]==null?'0':String(b[k]).trim();
    if(!/^\d+(?:\.\d{1,2})?$/.test(raw)) return badRequest(res,'Montos del sistema inválidos');
    vals[k]=raw;
  }
  const result=await withTx(async c=>{
    const {rows:[x]}=await c.query('SELECT id,sucursal_id,cierre,comentario,totales FROM cierres WHERE id=$1 FOR UPDATE',[req.params.id]);
    if(!x) return {status:404,message:'Cuadre no encontrado'};
    if(!canAccessSucursal(req.perfil,x.sucursal_id)) return {status:403,message:'Sin acceso a esta sucursal'};
    // Observaciones del administrador sobre la revisión (opcional).
    const comentario=b.comentario==null?null:String(b.comentario).trim().slice(0,1000);
    // Se guarda solo al cambiar algo (el detalle guarda automáticamente al escribir/salir del campo).
    const previo=x.cierre?.[0]||{};
    const sinCambios=['efectivo','tarjeta','pedidosYa'].every(k=>previo[k]!=null&&Number(previo[k])===Number(vals[k]));
    if(sinCambios&&(comentario==null||comentario===(x.comentario||''))) return {totales:x.totales};
    await c.query('UPDATE cierres SET cierre=$2,sistema_registrado_por=$3,sistema_registrado_at=now(),comentario=COALESCE($4,comentario) WHERE id=$1',
      [x.id,JSON.stringify([vals]),{uid:req.perfil.uid,username:req.perfil.username},comentario]);
    const totales=await recalcular(c,x.id);
    // La trazabilidad registra el cambio de montos (no cada edición de las observaciones).
    if(!sinCambios) await registrarEvento(c,x.id,'sistema_registrado',req.perfil,{anterior:x.cierre?.[0]||null,nuevo:vals});
    return {totales};
  });
  if(result.status) return res.status(result.status).json({ok:false,message:result.message});
  res.json({ok:true,data:result.totales});
}));

router.patch('/cierres/:id/faltante', requireAdmin, wrap(async (req, res) => {
  const faltantePagado = n(req.body?.faltantePagado);

  const result = await withTx(async (c) => {
    const cur = await c.query('SELECT * FROM cierres WHERE id = $1 FOR UPDATE', [req.params.id]);
    const prev = cur.rows[0];
    if (!prev) return { status: 404 };
    if (!canAccessSucursal(req.perfil, prev.sucursal_id)) return { status: 403 };

    const t = prev.totales || {};
    const totalGeneral =
      (t.efectivoContado != null || t.efectivoLiquidar != null ? efectivoBase(t) : n(prev.arqueo?.[0]?.efectivoContado ?? prev.arqueo?.[0]?.efectivoManual)) + faltantePagado; // conteo o esperado − fondo

    const { rows } = await c.query(
      `UPDATE cierres
          SET faltante_pagado = $2,
              total_general = $3,
              totales = jsonb_set(totales, '{totalGeneral}', to_jsonb($3::numeric)),
              updated_at = now()
        WHERE id = $1
        RETURNING *`,
      [req.params.id, faltantePagado, totalGeneral]
    );
    await c.query('SELECT recompute_sucursal_kpi($1)', [prev.sucursal_id]);
    return { row: rows[0] };
  });

  if (result.status) return res.status(result.status).json({ ok: false, message: result.status === 404 ? 'Cuadre no encontrado' : 'Sin acceso a esta sucursal' });
  res.json({ ok: true, data: mapCierre(result.row) });
}));

router.delete('/cierres/:id', requireAdmin, wrap(async (req, res) => {
  const result = await withTx(async (c) => {
    const cur = await c.query('SELECT sucursal_id, apertura_id FROM cierres WHERE id = $1 FOR UPDATE', [req.params.id]);
    const prev = cur.rows[0];
    if (!prev) return { status: 404 };
    if (!canAccessSucursal(req.perfil, prev.sucursal_id)) return { status: 403 };

    if (prev.apertura_id) return { status: 409 };
    await c.query('DELETE FROM cierres WHERE id = $1', [req.params.id]);
    await c.query('SELECT recompute_sucursal_kpi($1)', [prev.sucursal_id]);
    return { ok: true };
  });

  if (result.status) return res.status(result.status).json({ ok: false, message: result.status === 404 ? 'Cuadre no encontrado' : result.status === 409 ? 'El cuadre está ligado a una apertura cerrada' : 'Sin acceso a esta sucursal' });
  res.json({ ok: true });
}));

/* =========================================================
   Pagos
   ========================================================= */

router.get('/pagos', wrap(async (req, res) => {
  const { fecha, sucursalId } = req.query;
  const where = [];
  const params = [];

  const scope = ['admin', 'superadmin'].includes(req.perfil.role) ? sucursalId : req.perfil.sucursalId;
  if (!scope && !['admin', 'superadmin'].includes(req.perfil.role)) return res.json({ ok: true, data: [] });
  if (scope && scope !== 'all') {
    params.push(String(scope));
    where.push(`sucursal_id = $${params.length}`);
  }
  if (fecha) {
    if (!FECHA_RE.test(String(fecha))) return badRequest(res, 'fecha debe ser YYYY-MM-DD');
    params.push(String(fecha));
    where.push(`fecha = $${params.length}`);
  }

  const sql = `SELECT * FROM pagos ${where.length ? 'WHERE ' + where.join(' AND ') : ''} ORDER BY fecha DESC, created_at DESC`;
  const { rows } = await pool.query(sql, params);
  res.json({ ok: true, data: rows.map((r) => pagoParaRol(req.perfil, mapPago(r))) });
}));

router.get('/pagos/:id', wrap(async (req, res) => {
  const { rows } = await pool.query('SELECT * FROM pagos WHERE id = $1', [req.params.id]);
  if (!rows[0]) return res.status(404).json({ ok: false, message: 'Pago no encontrado' });
  if (!canAccessSucursal(req.perfil, rows[0].sucursal_id)) return forbidden(res);
  res.json({ ok: true, data: pagoParaRol(req.perfil, mapPago(rows[0])) });
}));

router.post('/pagos', soloCajero, wrap(async (req,res) => {
  const b=req.body||{};
  if(!b.aperturaId) return badRequest(res,'Debe abrir el turno antes de registrar pagos');
  const items=Array.isArray(b.items)?b.items:[];
  if(!items.length || items.some(i=>moneyValue(i.monto)===null || String(i.categoria||'').toLowerCase().includes('caja chica'))) return badRequest(res,'Ingresa montos válidos para los pagos');
  const total=items.reduce((sum,i)=>sum+Number(i.monto),0);
  const result=await withTx(async c=>{
    const {rows:[a]}=await c.query('SELECT * FROM aperturas WHERE id=$1 FOR UPDATE',[b.aperturaId]);
    if(!a) return {status:404,message:'Apertura no encontrada'};
    if(a.estado!=='Abierto') return {status:409,message:'El turno está cerrado'};
    if(!canAccessSucursal(req.perfil,a.sucursal_id) || String(b.sucursalId||'')!==a.sucursal_id) return {status:403,message:'Sucursal no autorizada'};
    if(a.usuario_uid!==req.perfil.uid) return {status:403,message:'Solo puedes registrar pagos en tu propio turno'};
    const {rows}=await c.query(`INSERT INTO pagos(fecha,sucursal_id,apertura_id,turno_id,usuario_uid,items,total_utilizado,created_by)
      VALUES($1,$2,$3,$4,$5,$6,$7,$8) RETURNING *`,
      [a.fecha,a.sucursal_id,a.id,a.turno_id,req.perfil.uid,JSON.stringify(items),total,
       {uid:req.perfil.uid,username:req.perfil.username}]);
    return {row:rows[0]};
  });
  if(result.status)return res.status(result.status).json({ok:false,message:result.message});
  res.status(201).json({ok:true,data:pagoParaRol(req.perfil,mapPago(result.row))});
}));

router.put('/pagos/:id', soloCajero, wrap(async (req,res) => {
  const b=req.body||{};
  const items=Array.isArray(b.items)?b.items:[];
  if(!items.length || items.some(i=>moneyValue(i.monto)===null || String(i.categoria||'').toLowerCase().includes('caja chica')))return badRequest(res,'Ingresa montos válidos para los pagos');
  const total=items.reduce((sum,i)=>sum+Number(i.monto),0);
  const result=await withTx(async c=>{
    const {rows:[p]}=await c.query('SELECT * FROM pagos WHERE id=$1 FOR UPDATE',[req.params.id]);
    if(!p)return {status:404,message:'Pago no encontrado'};
    if(!canAccessSucursal(req.perfil,p.sucursal_id))return {status:403,message:'Sin acceso a esta sucursal'};
    if(p.cuenta_por_pagar_id)return {status:409,message:'Edita los pagos a proveedores desde Cuentas por pagar'};
    const {rows:[a]}=await c.query('SELECT * FROM aperturas WHERE id=$1 FOR UPDATE',[p.apertura_id]);
    if(!a || a.estado!=='Abierto')return {status:409,message:'No se pueden modificar pagos de un turno cerrado'};
    if(p.usuario_uid!==req.perfil.uid)return {status:403,message:'Sin acceso a este pago'};
    const {rows}=await c.query('UPDATE pagos SET items=$2,total_utilizado=$3,updated_by=$4,updated_at=now() WHERE id=$1 RETURNING *',
      [p.id,JSON.stringify(items),total,{uid:req.perfil.uid,username:req.perfil.username}]);
    return {row:rows[0]};
  });
  if(result.status)return res.status(result.status).json({ok:false,message:result.message});
  res.json({ok:true,data:pagoParaRol(req.perfil,mapPago(result.row))});
}));

router.delete('/pagos/:id', soloCajero, wrap(async (req,res) => {
  const result=await withTx(async c=>{
    const {rows:[p]}=await c.query('SELECT * FROM pagos WHERE id=$1 FOR UPDATE',[req.params.id]);
    if(!p)return {status:404,message:'Pago no encontrado'};
    if(!canAccessSucursal(req.perfil,p.sucursal_id))return {status:403,message:'Sin acceso a esta sucursal'};
    const {rows:[a]}=await c.query('SELECT * FROM aperturas WHERE id=$1 FOR UPDATE',[p.apertura_id]);
    if(p.cuenta_por_pagar_id)return {status:409,message:'Los pagos a proveedores se gestionan desde Proveedores'};
    if(!a || a.estado!=='Abierto')return {status:409,message:'No se pueden borrar pagos de un turno cerrado'};
    if(p.usuario_uid!==req.perfil.uid)return {status:403,message:'Sin acceso a este pago'};
    await c.query('DELETE FROM pagos WHERE id=$1',[p.id]);
    return {ok:true};
  });
  if(result.status)return res.status(result.status).json({ok:false,message:result.message});
  res.json({ok:true});
}));

/* =========================================================
   Categorías (listas configurables)
   ========================================================= */

router.get('/categorias', wrap(async (req, res) => {
  const scope = String(req.query.scope || '');
  if (!scope) return badRequest(res, 'scope requerido');
  const { rows } = await pool.query('SELECT categorias FROM categorias WHERE scope = $1', [scope]);
  // null = nunca guardado (el frontend usa sus valores por defecto); [] = guardado vacío
  res.json({ ok: true, data: rows[0] ? rows[0].categorias.filter(x=>!String(x).toLowerCase().includes('caja chica')) : null });
}));

// Cualquier usuario autenticado puede editar la lista (el comportamiento previo en Firestore era abierto).
router.put('/categorias', wrap(async (req, res) => {
  const scope = String(req.body?.scope || '');
  const arr = req.body?.categorias;
  if (!scope) return badRequest(res, 'scope requerido');
  if (!Array.isArray(arr)) return badRequest(res, 'categorias debe ser un arreglo');
  if(arr.some(x=>String(x).toLowerCase().includes('caja chica')))return badRequest(res,'Categoría no permitida');
  await pool.query(
    `INSERT INTO categorias (scope, categorias) VALUES ($1, $2)
     ON CONFLICT (scope) DO UPDATE SET categorias = EXCLUDED.categorias, updated_at = now()`,
    [scope, JSON.stringify(arr)]
  );
  res.json({ ok: true, data: arr });
}));

module.exports = router;
