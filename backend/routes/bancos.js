// Bancos: cuentas bancarias, saldos y movimientos (entradas / salidas). Solo administración.
// Saldo actual = saldo inicial + entradas − salidas (movimientos 'Registrado').
const router = require('express').Router();
const { pool, withTx } = require('../db/pool');
const { requireAuth, requireAdmin, canAccessSucursal, esSucursalReal } = require('../middleware/authz');
const { TIPOS_MOV, ORIGENES, cuentaValida, registrarMovimiento, ultimoMesCerrado } = require('../lib/bancos');

router.use(requireAuth, requireAdmin);

const FECHA_RE = /^\d{4}-\d{2}-\d{2}$/;
const MONEY_RE = /^\d+(?:\.\d{1,2})?$/;
const TIPOS_CUENTA = ['Monetaria', 'Ahorro', 'Otra'];
const n = (v) => Number(v) || 0;
const round = (v) => Math.round(v * 100) / 100;
const txt = (v, max = 200) => String(v ?? '').trim().slice(0, max);
const iso = (d) => (d ? new Date(d).toISOString() : null);
const fechaTxt = (d) => (d instanceof Date ? d.toISOString().slice(0, 10) : d);
const actor = (p) => ({ uid: p.uid, username: p.username });
const responder = (res, next) => (e) => (e.status ? res.status(e.status).json({ ok: false, message: e.message }) : next(e));
// Sucursal actual (alcance): las cuentas se comparten entre sucursales. Con una sucursal específica solo se
// opera sobre cuentas asociadas a ella; lo que afecta a todas sus sucursales (editar la cuenta, cerrar el mes)
// exige que la cuenta sea solo de esa sucursal; si es compartida, se hace desde "Todas las sucursales".
async function cuentaEnAlcance(db, perfil, cuentaId, exclusiva = false) {
  if (!perfil.alcance || !cuentaId) return true;
  const { rows: [r] } = await db.query('SELECT array_agg(sucursal_id) AS s FROM cuenta_bancaria_sucursales WHERE cuenta_id=$1', [cuentaId]);
  const suc = r?.s || [];
  if (!suc.length) return true; // cuenta inexistente: la ruta responde 404
  return exclusiva ? suc.every((x) => x === perfil.alcance) : suc.includes(perfil.alcance);
}
const fueraDeAlcance = (exclusiva) => Object.assign(new Error(exclusiva
  ? 'Esta cuenta es compartida con otras sucursales: edítala o ciérrala desde "Todas las sucursales".'
  : 'Esa cuenta no está asociada a la sucursal actual.'), { status: 403 });

const hoyGT = () => new Date().toLocaleDateString('en-CA', { timeZone: 'America/Guatemala' });

const mapCuenta = (b) => ({ id: b.id, banco: b.banco, nombre: b.nombre || b.titular || '', numero: b.numero, tipoCuenta: b.tipo_cuenta,
  saldoInicial: n(b.saldo_inicial), activo: b.activo, sucursales: b.sucursales || [],
  entradas: round(n(b.entradas)), salidas: round(n(b.salidas)), saldo: round(n(b.saldo_inicial) + n(b.entradas) - n(b.salidas)),
  ultimoMovimiento: b.ultimo_fecha ? { fecha: fechaTxt(b.ultimo_fecha), descripcion: b.ultimo_desc, monto: n(b.ultimo_monto), naturaleza: b.ultimo_nat } : null });

const CUENTAS_SQL = `SELECT b.*, (SELECT array_agg(sucursal_id ORDER BY sucursal_id) FROM cuenta_bancaria_sucursales WHERE cuenta_id=b.id) AS sucursales,
    COALESCE(t.entradas,0) AS entradas, COALESCE(t.salidas,0) AS salidas,
    u.fecha AS ultimo_fecha, u.descripcion AS ultimo_desc, u.monto AS ultimo_monto, u.naturaleza AS ultimo_nat
  FROM cuentas_bancarias b
  LEFT JOIN (SELECT cuenta_id, SUM(monto) FILTER (WHERE naturaleza='entrada') AS entradas, SUM(monto) FILTER (WHERE naturaleza='salida') AS salidas
             FROM movimientos_bancarios WHERE estado='Registrado' GROUP BY cuenta_id) t ON t.cuenta_id=b.id
  LEFT JOIN LATERAL (SELECT fecha, descripcion, monto, naturaleza FROM movimientos_bancarios
             WHERE cuenta_id=b.id AND estado='Registrado' ORDER BY fecha DESC, created_at DESC LIMIT 1) u ON true`;

// Cuentas con saldo. sucursalId opcional ('all' o vacío = todas); ?activas=1 solo activas.
router.get('/cuentas', async (req, res, next) => {
  try {
    const suc = String(req.query.sucursalId || '');
    if (suc && suc !== 'all' && !canAccessSucursal(req.perfil, suc)) return res.status(403).json({ ok: false, message: 'Sucursal no autorizada' });
    const filtros = [], params = [];
    if (suc && suc !== 'all') { params.push(suc); filtros.push(`EXISTS (SELECT 1 FROM cuenta_bancaria_sucursales s WHERE s.cuenta_id=b.id AND s.sucursal_id=$${params.length})`); }
    if (req.query.activas === '1') filtros.push('b.activo');
    const { rows } = await pool.query(`${CUENTAS_SQL} ${filtros.length ? 'WHERE ' + filtros.join(' AND ') : ''} ORDER BY NOT b.activo, lower(b.banco), b.numero`, params);
    res.json({ ok: true, data: rows.map(mapCuenta) });
  } catch (e) { next(e); }
});

function cuentaDesdeBody(b, perfil) {
  const c = { banco: txt(b.banco, 80), nombre: txt(b.nombre, 120), numero: txt(b.numero, 60),
    tipoCuenta: TIPOS_CUENTA.includes(b.tipoCuenta) ? b.tipoCuenta : 'Monetaria',
    saldoInicial: MONEY_RE.test(String(b.saldoInicial ?? '0').trim() || '0') ? Number(b.saldoInicial || 0) : null,
    activo: b.activo !== false, sucursales: [...new Set((Array.isArray(b.sucursales) ? b.sucursales : []).map(String))] };
  if (!c.banco || !c.numero) return { error: 'Indica el banco y el número de cuenta' };
  if (c.saldoInicial === null) return { error: 'Saldo inicial inválido' };
  if (!c.sucursales.length) return { error: 'Asocia la cuenta al menos a una sucursal' };
  if (c.sucursales.some((s) => !canAccessSucursal(perfil, s))) return { error: 'Sucursal no autorizada' };
  return c;
}
async function guardarSucursales(c, cuentaId, sucursales) {
  await c.query('DELETE FROM cuenta_bancaria_sucursales WHERE cuenta_id=$1 AND NOT (sucursal_id = ANY($2))', [cuentaId, sucursales]);
  for (const s of sucursales) await c.query('INSERT INTO cuenta_bancaria_sucursales(cuenta_id,sucursal_id) VALUES($1,$2) ON CONFLICT DO NOTHING', [cuentaId, s]);
}

router.post('/cuentas', async (req, res, next) => {
  const c0 = cuentaDesdeBody(req.body || {}, req.perfil);
  if (c0.error) return res.status(400).json({ ok: false, message: c0.error });
  try {
    const id = await withTx(async (c) => {
      const { rows: [dup] } = await c.query('SELECT id FROM cuentas_bancarias WHERE lower(btrim(banco))=lower($1) AND btrim(numero)=$2', [c0.banco, c0.numero]);
      if (dup) throw Object.assign(new Error('Esa cuenta ya está registrada; edítala para asociarla a más sucursales'), { status: 409 });
      const { rows: [b] } = await c.query(`INSERT INTO cuentas_bancarias(banco,nombre,titular,numero,tipo_cuenta,saldo_inicial,activo,created_by)
        VALUES($1,$2,$2,$3,$4,$5,$6,$7) RETURNING id`, [c0.banco, c0.nombre, c0.numero, c0.tipoCuenta, c0.saldoInicial, c0.activo, actor(req.perfil)]);
      await guardarSucursales(c, b.id, c0.sucursales);
      return b.id;
    });
    res.status(201).json({ ok: true, data: { id } });
  } catch (e) { responder(res, next)(e); }
});

router.put('/cuentas/:id', async (req, res, next) => {
  const c0 = cuentaDesdeBody(req.body || {}, req.perfil);
  if (c0.error) return res.status(400).json({ ok: false, message: c0.error });
  try {
    if (!(await cuentaEnAlcance(pool, req.perfil, req.params.id, true))) throw fueraDeAlcance(true);
    await withTx(async (c) => {
      const { rowCount } = await c.query(`UPDATE cuentas_bancarias SET banco=$2,nombre=$3,titular=$3,numero=$4,tipo_cuenta=$5,saldo_inicial=$6,activo=$7,updated_at=now()
        WHERE id=$1`, [req.params.id, c0.banco, c0.nombre, c0.numero, c0.tipoCuenta, c0.saldoInicial, c0.activo]);
      if (!rowCount) throw Object.assign(new Error('Cuenta no encontrada'), { status: 404 });
      await guardarSucursales(c, req.params.id, c0.sucursales);
    });
    res.json({ ok: true });
  } catch (e) {
    if (e.code === '23505') return res.status(409).json({ ok: false, message: 'Ya existe otra cuenta con ese banco y número' });
    responder(res, next)(e);
  }
});

/* ---------------- Movimientos ---------------- */
const mapMov = (m) => ({ id: m.id, fecha: fechaTxt(m.fecha), cuentaId: m.cuenta_id, cuenta: `${m.banco} · ${m.numero}${m.cuenta_nombre ? ` · ${m.cuenta_nombre}` : ''}`,
  banco: m.banco, naturaleza: m.naturaleza, tipo: m.tipo, tipoNombre: m.origen === 'transferencia' ? 'Transferencia recibida' : (TIPOS_MOV[m.tipo]?.nombre || m.tipo), descripcion: m.descripcion,
  entrada: m.naturaleza === 'entrada' ? n(m.monto) : 0, salida: m.naturaleza === 'salida' ? n(m.monto) : 0, monto: n(m.monto),
  saldo: m.saldo == null ? null : round(n(m.saldo)), referencia: m.referencia, sucursalId: m.sucursal_id, sucursal: m.sucursal_nombre || '',
  origen: m.origen, origenNombre: ORIGENES[m.origen] || m.origen, estado: m.estado, registradoPor: m.created_by?.username || '', registradoAt: iso(m.created_at),
  anuladoPor: m.anulado_por?.username || null, anuladoMotivo: m.anulado_motivo, origenId: m.origen_id,
  observacion: m.obs_origen || '', archivoUrl: m.archivo_origen || '' });

// Historial con saldo acumulado por cuenta (incluye los movimientos anteriores al periodo).
router.get('/movimientos', async (req, res, next) => {
  try {
    const { desde, hasta } = req.query;
    if (!FECHA_RE.test(String(desde || '')) || !FECHA_RE.test(String(hasta || ''))) return res.status(400).json({ ok: false, message: 'Periodo inválido' });
    const params = [desde, hasta], where = ['m.fecha BETWEEN $1 AND $2'];
    const add = (sql, v) => { params.push(v); where.push(sql.replace('?', `$${params.length}`)); };
    if (req.query.banco) add('lower(m.banco)=lower(?)', String(req.query.banco));
    if (req.query.cuentaId) add('m.cuenta_id=?', String(req.query.cuentaId));
    if (req.query.sucursalId && req.query.sucursalId !== 'all') {
      if (!canAccessSucursal(req.perfil, String(req.query.sucursalId))) return res.status(403).json({ ok: false, message: 'Sucursal no autorizada' });
      add('m.sucursal_id=?', String(req.query.sucursalId));
    }
    if (req.query.tipo === 'entrada' || req.query.tipo === 'salida') add('m.naturaleza=?', req.query.tipo);
    else if (TIPOS_MOV[req.query.tipo]) add('m.tipo=?', req.query.tipo);
    if (req.query.anulados !== '1') where.push("m.estado='Registrado'");
    const { rows } = await pool.query(`WITH m AS (
        SELECT mv.*, b.banco, b.numero, COALESCE(NULLIF(b.nombre,''), b.titular) AS cuenta_nombre, s.nombre AS sucursal_nombre,
          CASE WHEN mv.estado='Registrado' THEN b.saldo_inicial + SUM(CASE WHEN mv.estado<>'Registrado' THEN 0 WHEN mv.naturaleza='entrada' THEN mv.monto ELSE -mv.monto END)
            OVER (PARTITION BY mv.cuenta_id ORDER BY mv.fecha, mv.created_at, mv.id) END AS saldo,
          -- Observación y comprobante del registro que generó el movimiento (liquidación, depósito o pago).
          COALESCE(l.observacion, dp.observacion, '') AS obs_origen,
          COALESCE(NULLIF(l.archivo_url,''), NULLIF(pg.items->0->>'fileUrl',''), '') AS archivo_origen
        FROM movimientos_bancarios mv JOIN cuentas_bancarias b ON b.id=mv.cuenta_id LEFT JOIN sucursales s ON s.id=mv.sucursal_id
        LEFT JOIN liquidaciones l ON mv.origen='liquidacion' AND l.id=mv.origen_id
        LEFT JOIN depositos dp ON mv.origen='deposito' AND dp.id=mv.origen_id
        LEFT JOIN pagos pg ON mv.origen='pago' AND pg.id=mv.origen_id)
      SELECT * FROM m WHERE ${where.join(' AND ')} ORDER BY m.fecha DESC, m.created_at DESC`, params);
    const vig = rows.filter((r) => r.estado === 'Registrado');
    const suma = (nat) => round(vig.filter((r) => r.naturaleza === nat).reduce((s, r) => s + n(r.monto), 0));
    res.json({ ok: true, data: { desde, hasta, entradas: suma('entrada'), salidas: suma('salida'), movimientos: rows.map(mapMov) } });
  } catch (e) { next(e); }
});

// Movimiento manual. Una transferencia a otra cuenta propia genera también la entrada en la cuenta destino.
router.post('/movimientos', async (req, res, next) => {
  try {
    const b = req.body || {};
    if (!TIPOS_MOV[b.tipo]) return res.status(400).json({ ok: false, message: 'Tipo de movimiento inválido' });
    if (!MONEY_RE.test(String(b.monto ?? '').trim()) || !(Number(b.monto) > 0)) return res.status(400).json({ ok: false, message: 'El monto debe ser mayor a 0' });
    const fecha = FECHA_RE.test(String(b.fecha || '')) ? b.fecha : hoyGT();
    if (fecha > hoyGT()) return res.status(400).json({ ok: false, message: 'La fecha no puede ser futura' });
    const descripcion = txt(b.descripcion, 300);
    if (!descripcion) return res.status(400).json({ ok: false, message: 'Indica la descripción' });
    const sucursalId = b.sucursalId ? String(b.sucursalId) : null;
    if (sucursalId && !canAccessSucursal(req.perfil, sucursalId)) return res.status(403).json({ ok: false, message: 'Sucursal no autorizada' });
    // Sucursal relacionada es opcional, pero si viene debe ser real.
    if (sucursalId && !(await esSucursalReal(sucursalId))) return res.status(400).json({ ok: false, message: 'Selecciona una sucursal válida' });
    for (const id of [b.cuentaId, b.cuentaDestinoId]) if (id && !(await cuentaEnAlcance(pool, req.perfil, String(id)))) throw fueraDeAlcance(false);
    const data = await withTx(async (c) => {
      const cuenta = await cuentaValida(c, String(b.cuentaId || ''), null);
      const base = { fecha, monto: Number(b.monto), referencia: txt(b.referencia, 100), sucursalId, actor: actor(req.perfil) };
      const mov = await registrarMovimiento(c, { ...base, cuentaId: cuenta.id, tipo: b.tipo, descripcion });
      if (b.tipo === 'transferencia' && b.cuentaDestinoId) {
        if (b.cuentaDestinoId === cuenta.id) throw Object.assign(new Error('La cuenta destino debe ser distinta'), { status: 400 });
        const destino = await cuentaValida(c, String(b.cuentaDestinoId), null);
        await registrarMovimiento(c, { ...base, cuentaId: destino.id, tipo: 'otro_ingreso', origen: 'transferencia', origenId: mov.id,
          descripcion: `Transferencia desde ${cuenta.banco} ${cuenta.numero} · ${descripcion}` });
      }
      return { id: mov.id };
    });
    res.status(201).json({ ok: true, data });
  } catch (e) { responder(res, next)(e); }
});

// Anular un movimiento manual (los generados por otros módulos se anulan desde su registro de origen).
router.post('/movimientos/:id/anular', async (req, res, next) => {
  try {
    const motivo = txt(req.body?.motivo, 300);
    if (!motivo) return res.status(400).json({ ok: false, message: 'Indica el motivo' });
    await withTx(async (c) => {
      const { rows: [m] } = await c.query('SELECT * FROM movimientos_bancarios WHERE id=$1 FOR UPDATE', [req.params.id]);
      if (!m) throw Object.assign(new Error('Movimiento no encontrado'), { status: 404 });
      if (!(await cuentaEnAlcance(c, req.perfil, m.cuenta_id)) || (m.sucursal_id && !canAccessSucursal(req.perfil, m.sucursal_id))) throw fueraDeAlcance(false);
      if (m.estado !== 'Registrado') throw Object.assign(new Error('El movimiento ya está anulado'), { status: 409 });
      if (m.origen !== 'manual') throw Object.assign(new Error(`Este movimiento viene de: ${ORIGENES[m.origen]}. Anúlalo desde ese registro.`), { status: 409 });
      const cerrado = await ultimoMesCerrado(c, m.cuenta_id);
      if (cerrado && String(fechaTxt(m.fecha)).slice(0, 7) <= cerrado.slice(0, 7)) throw Object.assign(new Error('El movimiento pertenece a un mes con cierre bancario; no se puede anular.'), { status: 409 });
      const datos = [actor(req.perfil), motivo];
      await c.query("UPDATE movimientos_bancarios SET estado='Anulado',anulado_por=$2,anulado_at=now(),anulado_motivo=$3 WHERE id=$1", [m.id, ...datos]);
      // Si era una transferencia, también la entrada que generó en la cuenta destino.
      await c.query(`UPDATE movimientos_bancarios SET estado='Anulado',anulado_por=$2,anulado_at=now(),anulado_motivo=$3
        WHERE origen='transferencia' AND origen_id=$1 AND estado='Registrado'`, [m.id, ...datos]);
    });
    res.json({ ok: true });
  } catch (e) { responder(res, next)(e); }
});

/* ---------------- Cierre bancario mensual ---------------- */
const MES_RE = /^\d{4}-(0[1-9]|1[0-2])$/;
const finDeMes = (mes) => { const [y, m] = mes.split('-').map(Number); return new Date(Date.UTC(y, m, 0)).toISOString().slice(0, 10); };
async function saldoAlCierre(db, cuentaId, mes) {
  const { rows: [r] } = await db.query(`SELECT b.saldo_inicial + COALESCE(SUM(CASE WHEN m.naturaleza='entrada' THEN m.monto ELSE -m.monto END)
      FILTER (WHERE m.estado='Registrado' AND m.fecha <= $2), 0) AS saldo,
      COUNT(m.id) FILTER (WHERE m.estado='Registrado' AND to_char(m.fecha,'YYYY-MM') = $3) AS movimientos
    FROM cuentas_bancarias b LEFT JOIN movimientos_bancarios m ON m.cuenta_id=b.id WHERE b.id=$1 GROUP BY b.id`, [cuentaId, finDeMes(mes), mes]);
  return r ? { saldo: round(n(r.saldo)), movimientos: Number(r.movimientos) } : null;
}
const mapCierreB = (x) => ({ id: x.id, cuentaId: x.cuenta_id, cuenta: `${x.banco} · ${x.numero}${x.cuenta_nombre ? ` · ${x.cuenta_nombre}` : ''}`,
  mes: String(fechaTxt(x.mes)).slice(0, 7), saldoSistema: n(x.saldo_sistema), saldoBanco: n(x.saldo_banco), diferencia: n(x.diferencia),
  observacion: x.observacion, cerradoPor: x.created_by?.username || '', cerradoAt: iso(x.created_at) });

// Vista previa: saldo según sistema al último día del mes y si ya está cerrado.
router.get('/cierres/preview', async (req, res, next) => {
  try {
    const mes = String(req.query.mes || ''), cuentaId = String(req.query.cuentaId || '');
    if (!MES_RE.test(mes) || !cuentaId) return res.status(400).json({ ok: false, message: 'Indica la cuenta y el mes' });
    if (!(await cuentaEnAlcance(pool, req.perfil, cuentaId))) return res.status(403).json({ ok: false, message: fueraDeAlcance(false).message });
    const s = await saldoAlCierre(pool, cuentaId, mes);
    if (!s) return res.status(404).json({ ok: false, message: 'Cuenta no encontrada' });
    const { rows: [c] } = await pool.query('SELECT max(mes) AS ultimo, bool_or(to_char(mes,\'YYYY-MM\')=$2) AS cerrado FROM cierres_bancarios WHERE cuenta_id=$1', [cuentaId, mes]);
    res.json({ ok: true, data: { mes, saldoSistema: s.saldo, movimientos: s.movimientos, cerrado: !!c.cerrado,
      ultimoMesCerrado: c.ultimo ? String(fechaTxt(c.ultimo)).slice(0, 7) : null } });
  } catch (e) { next(e); }
});

// Cerrar el mes: guarda el cuadre y, si hay diferencia, registra el ajuste el último día del mes.
router.post('/cierres', async (req, res, next) => {
  try {
    const b = req.body || {};
    const mes = String(b.mes || ''), cuentaId = String(b.cuentaId || '');
    if (!MES_RE.test(mes) || !cuentaId) return res.status(400).json({ ok: false, message: 'Indica la cuenta y el mes' });
    if (finDeMes(mes) >= hoyGT()) return res.status(400).json({ ok: false, message: 'Solo se pueden cerrar meses que ya terminaron' });
    const saldoBanco = /^-?\d+(?:\.\d{1,2})?$/.test(String(b.saldoBanco ?? '').trim()) ? Number(b.saldoBanco) : null;
    if (saldoBanco === null) return res.status(400).json({ ok: false, message: 'Indica el saldo real según el banco' });
    const observacion = txt(b.observacion, 500);
    if (!(await cuentaEnAlcance(pool, req.perfil, cuentaId, true))) throw fueraDeAlcance(true);
    const data = await withTx(async (c) => {
      const { rows: [cta] } = await c.query('SELECT * FROM cuentas_bancarias WHERE id=$1 FOR UPDATE', [cuentaId]);
      if (!cta) throw Object.assign(new Error('Cuenta no encontrada'), { status: 404 });
      const { rows: [u] } = await c.query('SELECT max(mes) AS ultimo FROM cierres_bancarios WHERE cuenta_id=$1', [cuentaId]);
      const ultimo = u.ultimo ? String(fechaTxt(u.ultimo)).slice(0, 7) : null;
      if (ultimo && mes <= ultimo) throw Object.assign(new Error(`El mes ya está cerrado (último cierre: ${ultimo}).`), { status: 409 });
      const s = await saldoAlCierre(c, cuentaId, mes);
      const diferencia = round(saldoBanco - s.saldo);
      if (diferencia !== 0 && !observacion) throw Object.assign(new Error('Hay diferencia: explica el motivo en la observación'), { status: 400 });
      let ajusteId = null;
      if (diferencia !== 0) {
        const mov = await registrarMovimiento(c, { cuentaId, fecha: finDeMes(mes), tipo: diferencia > 0 ? 'otro_ingreso' : 'otro_egreso',
          monto: Math.abs(diferencia), descripcion: `Ajuste de cierre bancario ${mes} · ${observacion}`, origen: 'cierre_bancario', actor: actor(req.perfil) });
        ajusteId = mov.id;
      }
      const { rows: [cb] } = await c.query(`INSERT INTO cierres_bancarios(cuenta_id,mes,saldo_sistema,saldo_banco,diferencia,observacion,ajuste_movimiento_id,created_by)
        VALUES($1,$2,$3,$4,$5,$6,$7,$8) RETURNING *`, [cuentaId, `${mes}-01`, s.saldo, saldoBanco, diferencia, observacion, ajusteId, actor(req.perfil)]);
      if (ajusteId) await c.query('UPDATE movimientos_bancarios SET origen_id=$2 WHERE id=$1', [ajusteId, cb.id]);
      return { id: cb.id, saldoSistema: s.saldo, saldoBanco, diferencia };
    });
    res.status(201).json({ ok: true, data });
  } catch (e) { responder(res, next)(e); }
});

// Historial de cierres bancarios (todas las cuentas o una).
router.get('/cierres', async (req, res, next) => {
  try {
    const params = [], where = [];
    if (req.query.cuentaId) { params.push(String(req.query.cuentaId)); where.push(`cb.cuenta_id=$${params.length}`); }
    if (req.perfil.alcance) { params.push(req.perfil.alcance); where.push(`EXISTS (SELECT 1 FROM cuenta_bancaria_sucursales s WHERE s.cuenta_id=cb.cuenta_id AND s.sucursal_id=$${params.length})`); }
    const { rows } = await pool.query(`SELECT cb.*, b.banco, b.numero, COALESCE(NULLIF(b.nombre,''), b.titular) AS cuenta_nombre
      FROM cierres_bancarios cb JOIN cuentas_bancarias b ON b.id=cb.cuenta_id ${where.length ? 'WHERE ' + where.join(' AND ') : ''}
      ORDER BY cb.mes DESC, b.banco`, params);
    res.json({ ok: true, data: rows.map(mapCierreB) });
  } catch (e) { next(e); }
});

module.exports = router;
