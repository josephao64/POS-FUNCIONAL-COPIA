// Estado de Resultados: ingresos y costos de operación, independiente de caja y liquidación.
const router = require('express').Router();
const { pool } = require('../db/pool');
const { requireAuth, requireAdmin } = require('../middleware/authz');
router.use(requireAuth, requireAdmin);

const dateRe = /^\d{4}-\d{2}-\d{2}$/;
const round = (n) => Math.round((Number(n) || 0) * 100) / 100;
const num = (n) => Number(n) || 0;
const day = (d) => d instanceof Date ? d.toISOString().slice(0, 10) : String(d).slice(0, 10);
const gtDate = `(now() AT TIME ZONE 'America/Guatemala')::date`;

router.get('/', async (req, res, next) => { try {
  const desde = String(req.query.desde || ''), hasta = String(req.query.hasta || '');
  const sucursalId = String(req.query.sucursalId || 'all');
  if (!dateRe.test(desde) || !dateRe.test(hasta) || desde > hasta || !Number.isFinite(Date.parse(desde)) || !Number.isFinite(Date.parse(hasta)))
    return res.status(400).json({ok:false,message:'Período inválido'});
  const { rows: sucursales } = await pool.query('SELECT id,nombre FROM sucursales ORDER BY nombre');
  if (sucursalId !== 'all' && !sucursales.some((s) => s.id === sucursalId))
    return res.status(400).json({ok:false,message:'Sucursal inválida'});
  const params = [desde, hasta, ...(sucursalId === 'all' ? [] : [sucursalId])];
  const where = (alias) => sucursalId === 'all' ? '' : `AND ${alias}.sucursal_id=$3`;
  const [cierresQ, comprasQ, facturasQ, adminQ, pagosQ, bancosQ] = await Promise.all([
    pool.query(`SELECT c.id,c.fecha,c.sucursal_id,c.arqueo,c.cierre,c.gastos,c.totales,a.efectivo_inicial,
        c.comision_tarjeta_pct_aplicada,c.comision_pedidosya_pct_aplicada,s.comision_tarjeta,s.comision_pedidosya
      FROM cierres c LEFT JOIN aperturas a ON a.id=c.apertura_id JOIN sucursales s ON s.id=c.sucursal_id
      WHERE c.fecha BETWEEN $1 AND $2 ${where('c')}`, params),
    pool.query(`SELECT k.id,k.fecha,k.sucursal_id,k.total,k.proveedor_nombre,k.tipo FROM compras k
      WHERE k.estado<>'Anulada' AND k.fecha BETWEEN $1 AND $2 ${where('k')}`, params),
    pool.query(`SELECT c.id,c.fecha,c.sucursal_id,c.total,c.proveedor,c.tipo FROM cuentas_por_pagar c
      WHERE c.estado<>'Anulada' AND c.fecha BETWEEN $1 AND $2 ${where('c')}
        AND NOT EXISTS(SELECT 1 FROM compras k WHERE k.cuenta_por_pagar_id=c.id)`, params),
    pool.query(`SELECT p.id,p.fecha,p.sucursal_id,p.tipo,p.beneficiario,p.monto,p.pagado_por,p.cuenta_por_pagar_id
      FROM pagos_administrativos p WHERE p.fecha BETWEEN $1 AND $2 ${where('p')}`, params),
    pool.query(`SELECT p.id,p.fecha,p.sucursal_id,p.items,p.liquidacion_id,p.apertura_id,p.origen_cierre_id
      FROM pagos p WHERE p.fecha BETWEEN $1 AND $2 ${where('p')}
        AND p.cuenta_por_pagar_id IS NULL AND p.pago_administrativo_id IS NULL
        AND NOT EXISTS(SELECT 1 FROM compras k WHERE k.pago_id=p.id)
        AND (p.apertura_id IS NULL OR p.origen_cierre_id IS NULL)`, params),
    pool.query(`SELECT m.id,m.fecha,m.sucursal_id,m.naturaleza,m.tipo,m.descripcion,m.monto
      FROM movimientos_bancarios m WHERE m.fecha BETWEEN $1 AND $2 ${where('m')}
        AND m.estado='Registrado' AND m.origen='manual'
        AND m.tipo IN ('otro_ingreso','pago_servicio','otro_egreso') AND m.sucursal_id IS NOT NULL`, params),
  ]);

  const catalogo = Object.fromEntries(sucursales.map((s) => [s.id, s.nombre]));
  const items = [];
  const add = (fecha, suc, clave, tipo, monto, origen, id) => {
    const value = round(monto);
    if (!value) return;
    items.push({ id: `${origen}:${id}:${clave}`, fecha: day(fecha), sucursalId: suc, sucursal: catalogo[suc] || suc,
      clave, tipo, monto: value, origen });
  };
  let estimados = 0;
  // Control FEL: lo facturado electrónicamente vs ventas por medio de pago. No es ingreso: no entra al resultado.
  const fel = new Map();
  const sumarFel = (key, base) => { const x = fel.get(key) || { ...base, fel: 0, ventas: 0, cierres: 0 }; return x; };
  for (const c of cierresQ.rows) {
    const sistema = c.cierre?.[0] || {}, reportado = c.arqueo?.[0] || {}, tot = c.totales || {};
    const confirmado = sistema.efectivo !== '' && sistema.efectivo != null;
    if (!confirmado) estimados++;
    // Si faltan ventas POS, se estima el efectivo vendido a partir del conteo y las salidas del turno.
    // Ventas en efectivo: sistema; si no, las reportadas por el cajero; cierres anteriores: se estiman con el conteo.
    const efectivo = confirmado ? num(sistema.efectivo) : tot.ventasEfectivoReportadas != null ? num(tot.ventasEfectivoReportadas)
      : num(tot.efectivoContado ?? reportado.efectivoManual) - num(c.efectivo_inicial) + num(tot.salidasEfectivo);
    const tarjeta = num(confirmado ? sistema.tarjeta : reportado.tarjeta);
    const pedidosYa = num(confirmado ? sistema.pedidosYa : reportado.pedidosYa);
    add(c.fecha,c.sucursal_id,'ventasEfectivo','Ventas en efectivo',efectivo,'cierre',c.id);
    add(c.fecha,c.sucursal_id,'ventasTarjeta','Ventas con tarjeta',tarjeta,'cierre',c.id);
    add(c.fecha,c.sucursal_id,'ventasPedidosYa','PedidosYa',pedidosYa,'cierre',c.id);
    if (reportado.totalFel !== undefined && reportado.totalFel !== '' && reportado.totalFel !== null) {
      for (const key of ['total', c.sucursal_id]) {
        const x = sumarFel(key, key === 'total' ? {} : { sucursalId: c.sucursal_id, sucursal: catalogo[c.sucursal_id] || c.sucursal_id });
        x.fel = round(x.fel + num(reportado.totalFel)); x.ventas = round(x.ventas + efectivo + tarjeta + pedidosYa); x.cierres += 1;
        fel.set(key, x);
      }
    }
    const pctTarjeta = num(c.comision_tarjeta_pct_aplicada ?? tot.comisionTarjetaPct ?? c.comision_tarjeta);
    const pctPedidosYa = num(c.comision_pedidosya_pct_aplicada ?? tot.comisionPedidosYaPct ?? c.comision_pedidosya);
    add(c.fecha,c.sucursal_id,'comisionTarjeta','Comisión de tarjeta',Math.round(tarjeta*pctTarjeta)/100,'cierre',c.id);
    add(c.fecha,c.sucursal_id,'comisionPedidosYa','Comisión de PedidosYa',Math.round(pedidosYa*pctPedidosYa)/100,'cierre',c.id);
    (Array.isArray(c.gastos) ? c.gastos : []).forEach((g, k) => {
      if (g.tipo === 'Pago a proveedor') return; // La compra o factura ya es costo.
      add(c.fecha,c.sucursal_id,'gastos',g.tipo || g.categoria || 'Gasto',g.cantidad,'cierre',`${c.id}:g${k}`);
    });
  }
  for (const k of comprasQ.rows) add(k.fecha,k.sucursal_id,'compras',`Compra · ${k.proveedor_nombre}`,k.total,'compra',k.id);
  // Una cuenta creada sin compra asociada representa el costo documentado; los abonos no se suman de nuevo.
  for (const f of facturasQ.rows) add(f.fecha,f.sucursal_id,'compras',`Factura · ${f.proveedor}`,f.total,'factura',f.id);
  for (const p of adminQ.rows) {
    if (p.cuenta_por_pagar_id) continue;
    add(p.fecha,p.sucursal_id,'gastos',`${p.tipo} · ${p.pagado_por}`,p.monto,'pago_administrativo',p.id);
  }
  for (const p of pagosQ.rows) {
    // Gastos de un turno abierto aún no aparecen en un cierre; cuando cierre, el gasto del cierre los reemplaza.
    for (const [k, it] of (Array.isArray(p.items) ? p.items : []).entries())
      add(p.fecha,p.sucursal_id,'pagosOperativos',it.categoria || 'Pago operativo',it.monto,'pago',`${p.id}:${k}`);
  }
  for (const m of bancosQ.rows) {
    if (m.tipo === 'otro_ingreso') add(m.fecha,m.sucursal_id,'otrosIngresos',m.descripcion || 'Otro ingreso',m.monto,'banco',m.id);
    else add(m.fecha,m.sucursal_id,'otrosEgresos',m.descripcion || 'Egreso bancario',m.monto,'banco',m.id);
  }
  const income = ['ventasEfectivo','ventasTarjeta','ventasPedidosYa','otrosIngresos'];
  const cost = ['compras','gastos','pagosOperativos','comisionTarjeta','comisionPedidosYa','otrosEgresos'];
  const keys = [...income,...cost];
  const empty = () => Object.fromEntries(keys.map((key) => [key,0]));
  const acumular = (base, item) => { base[item.clave] = round(base[item.clave] + item.monto); };
  const cerrar = (base) => {
    const ingresos = round(income.reduce((n,k) => n + base[k], 0));
    const egresos = round(cost.reduce((n,k) => n + base[k], 0));
    return {...base,totalIngresos:ingresos,totalEgresos:egresos,resultado:round(ingresos-egresos),
      margen:ingresos ? round((ingresos-egresos)/ingresos*100) : null};
  };
  const total = empty(), dias = new Map(), sedes = new Map(), tipos = new Map();
  for (const it of items) {
    acumular(total,it);
    const dk = `${it.fecha}|${it.sucursalId}`;
    if (!dias.has(dk)) dias.set(dk,{fecha:it.fecha,sucursalId:it.sucursalId,sucursal:it.sucursal,...empty()});
    acumular(dias.get(dk),it);
    if (!sedes.has(it.sucursalId)) sedes.set(it.sucursalId,{sucursalId:it.sucursalId,sucursal:it.sucursal,...empty()});
    acumular(sedes.get(it.sucursalId),it);
    const tk = `${it.clave}|${it.tipo}`;
    if (!tipos.has(tk)) tipos.set(tk,{clave:it.clave,tipo:it.tipo,monto:0});
    tipos.get(tk).monto = round(tipos.get(tk).monto + it.monto);
  }
  res.json({ok:true,data:{desde,hasta,sucursalId,totales:cerrar(total),
    dias:[...dias.values()].map(cerrar).sort((a,b)=>a.fecha.localeCompare(b.fecha)||a.sucursal.localeCompare(b.sucursal)),
    sucursales:[...sedes.values()].map(cerrar).sort((a,b)=>a.sucursal.localeCompare(b.sucursal)),
    tipos:[...tipos.values()].sort((a,b)=>a.clave.localeCompare(b.clave)||b.monto-a.monto),
    detalle:items.sort((a,b)=>a.fecha.localeCompare(b.fecha)||a.sucursal.localeCompare(b.sucursal)),
    ventasEstimadas:estimados,
    controlFel:{ total: fel.get('total') ? { ...fel.get('total'), diferencia: round(fel.get('total').ventas - fel.get('total').fel) } : null,
      sucursales:[...fel.entries()].filter(([k]) => k !== 'total').map(([,x]) => ({ ...x, diferencia: round(x.ventas - x.fel) }))
        .sort((a,b)=>a.sucursal.localeCompare(b.sucursal)) }}});
} catch(e){next(e)} });

module.exports = router;
