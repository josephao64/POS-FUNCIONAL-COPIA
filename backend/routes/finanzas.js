const { nombreTurno } = require('../lib/turnos');
const router=require('express').Router();
const {pool,withTx}=require('../db/pool');
const {requireAuth,requireAdmin,canAccessSucursal,esSucursalReal}=require('../middleware/authz');
const {calcularDeposito}=require('../lib/deposito');
const {cuentaValida,registrarMovimiento,anularPorOrigen}=require('../lib/bancos');
const {resolverVencimiento,clasificar,ordenarSeguimientos}=require('../lib/cuentas');
const FECHA_RE=/^\d{4}-\d{2}-\d{2}$/;
router.use(requireAuth);
const money=v=>{const x=Number(v);return Number.isFinite(x)&&x>=0&&/^\d+(?:\.\d{1,2})?$/.test(String(v))?x:null};
const bad=(res,msg)=>res.status(400).json({ok:false,message:msg});
const scope=(req,res)=>{const id=['admin', 'superadmin'].includes(req.perfil.role)?String(req.query.sucursalId||req.body?.sucursalId||''):req.perfil.sucursalId;
  if(!id||!canAccessSucursal(req.perfil,id)){res.status(403).json({ok:false,message:'Sucursal no autorizada'});return null}return id};
// Para registrar: la sucursal debe ser real (no 'all' ni vacía).
const scopeReal=async(req,res)=>{const id=scope(req,res);if(!id)return null;
  if(!(await esSucursalReal(id))){res.status(400).json({ok:false,message:'Selecciona una sucursal válida'});return null}return id};
const amount=v=>Number(v)||0;
// Resumen de efectivo/depósitos de una sucursal. Lo usan el modal (/resumen) y el Dashboard.
async function resumenSucursal(id,periodo){
  const {rows:[branch]}=await pool.query('SELECT id,nombre,reserva_apertura,comision_tarjeta,comision_pedidosya FROM sucursales WHERE id=$1',[id]);
  if(!branch)return null;
  const ranges={hoy:"d = (now() AT TIME ZONE 'America/Guatemala')::date",
    ayer:"d = (now() AT TIME ZONE 'America/Guatemala')::date - 1",
    semana:"d >= (now() AT TIME ZONE 'America/Guatemala')::date - 6",
    mes:"d >= date_trunc('month',now() AT TIME ZONE 'America/Guatemala')::date"};
  // pct_*: comisión histórica del cierre si ya quedó liquidado; si no, la vigente de la sucursal.
  const {rows:closed}=await pool.query(`SELECT c.*,a.efectivo_inicial,
      COALESCE(c.comision_tarjeta_pct_aplicada,s.comision_tarjeta) AS pct_tarjeta,COALESCE(c.comision_pedidosya_pct_aplicada,s.comision_pedidosya) AS pct_pedidosya
    FROM cierres c LEFT JOIN aperturas a ON a.id=c.apertura_id JOIN sucursales s ON s.id=c.sucursal_id
    CROSS JOIN LATERAL (SELECT c.fecha AS d) x WHERE c.sucursal_id=$1 AND ${ranges[periodo]} ORDER BY c.cierre_at DESC`,[id]);
  // Incluye los pagos del turno activo: ya salieron de caja aunque el cuadre no esté cerrado.
  const {rows:payments}=await pool.query(`SELECT p.* FROM pagos p CROSS JOIN LATERAL (SELECT p.fecha AS d) x WHERE p.sucursal_id=$1 AND p.forma_pago='Efectivo' AND ${ranges[periodo]}`,[id]);
  const {rows:[active]}=await pool.query(`SELECT a.* FROM aperturas a CROSS JOIN LATERAL (SELECT a.fecha AS d) x
    WHERE a.sucursal_id=$1 AND a.estado='Abierto' AND ${ranges[periodo]} ORDER BY inicio_at DESC LIMIT 1`,[id]);
  const {rows:credits}=await pool.query(`SELECT id,proveedor,proveedor_id,tipo,referencia,fecha,vencimiento,total,pagado,estado
    FROM v_cuentas_por_pagar WHERE sucursal_id=$1 ORDER BY proveedor,fecha DESC`,[id]);
  const {rows:[credPeriodo]}=await pool.query(`SELECT COALESCE(SUM(total),0) AS total FROM cuentas_por_pagar c
    CROSS JOIN LATERAL (SELECT c.fecha AS d) x WHERE c.sucursal_id=$1 AND ${ranges[periodo]}`,[id]);
  const {rows:deposits}=await pool.query(`SELECT * FROM depositos dp
    CROSS JOIN LATERAL (SELECT (dp.fecha_at AT TIME ZONE 'America/Guatemala')::date AS d) x
    WHERE dp.sucursal_id=$1 AND ${ranges[periodo]} ORDER BY dp.fecha_at DESC`,[id]);
  const comisiones={tarjeta:amount(branch.comision_tarjeta),pedidosYa:amount(branch.comision_pedidosya)};
  const {rows:[ent]}=await pool.query(`SELECT COALESCE(SUM(l.monto),0) AS total FROM liquidaciones l
    CROSS JOIN LATERAL (SELECT (l.fecha_at AT TIME ZONE 'America/Guatemala')::date AS d) x
    WHERE l.sucursal_id=$1 AND l.tipo='duena' AND l.estado='Registrado' AND ${ranges[periodo]}`,[id]);
  const r=calcularDeposito({cierres:closed,pagos:payments,apertura:active||null,cuentas:credits,depositos:deposits,reserva:branch.reserva_apertura,comisiones,entregado:ent.total});
  const latest=closed[0]||null;
  return {sucursal:branch.nombre,periodo,fecha:new Date().toISOString(),
    turno:active?{id:active.id,turnoId:active.turno_id,usuario:active.username,inicioAt:active.inicio_at,efectivoInicial:amount(active.efectivo_inicial)}:null,
    efectivo:{...r.efectivo,contado:latest&&!latest.totales?.modoFondo?amount(latest.arqueo?.[0]?.efectivoContado??latest.arqueo?.[0]?.efectivoManual):null,
      dejadoEnCaja:latest?.totales?.modoFondo?amount(latest.totales.dejaEnCaja):null},
    ventas:r.ventas,comisiones,
    compras:{efectivo:r.efectivo.compras,credito:amount(credPeriodo.total)},
    compromisos:r.compromisos,reserva:r.reserva,situacion:r.situacion,
    depositos:{total:r.efectivo.depositado,lista:deposits.map(mapDeposito)},
    disponibleParaDeposito:r.disponibleParaDeposito};
}

/** Depósito pendiente de la sucursal o, con 'all', la suma de todas las sucursales activas. */
async function depositoPendiente(id,periodo){
  if(id!=='all'){const r=await resumenSucursal(id,periodo);return r?{pendiente:r.disponibleParaDeposito,situacion:r.situacion}:null;}
  const {rows}=await pool.query('SELECT id FROM sucursales WHERE activo');
  let pendiente=0;for(const x of rows){const r=await resumenSucursal(x.id,periodo);if(r)pendiente+=amount(r.disponibleParaDeposito);}
  return {pendiente:Math.round(pendiente*100)/100,situacion:null};
}

// Solo administración: el cajero no ve efectivo esperado, depósito ni compromisos.
router.get('/resumen',requireAdmin,async(req,res,next)=>{try{
  const id=scope(req,res);if(!id)return;
  const periodo=['hoy','ayer','semana','mes'].includes(req.query.periodo)?req.query.periodo:'hoy';
  const data=await resumenSucursal(id,periodo);
  if(!data)return res.status(404).json({ok:false,message:'Sucursal no encontrada'});
  res.json({ok:true,data});
}catch(e){next(e)}});

const mapDeposito=d=>({id:d.id,fechaAt:d.fecha_at,monto:amount(d.monto),usuario:d.username,referencia:d.referencia,
  observacion:d.observacion,estado:d.estado,aperturaId:d.apertura_id,anuladoAt:d.anulado_at});

// Registrar un depósito: sucursal y usuario salen del contexto/sesión, nunca del formulario.
router.post('/depositos',requireAdmin,async(req,res,next)=>{try{const id=await scopeReal(req,res);if(!id)return;const b=req.body||{};
  const monto=money(b.monto);if(monto===null||monto<=0)return bad(res,'Monto inválido');
  const referencia=String(b.referencia||'').trim().slice(0,120),observacion=String(b.observacion||'').trim().slice(0,500);
  // Sin cierre de origen solo con razón administrativa explícita (lo normal es liquidar desde el cierre).
  if(!observacion)return bad(res,'Indica el motivo: un depósito sin cierre de origen requiere una razón administrativa');
  // Cuenta de Bancos (opcional): el depósito genera su entrada bancaria en la misma transacción.
  const dep=await withTx(async c=>{
    const cuenta=b.cuentaBancariaId?await cuentaValida(c,String(b.cuentaBancariaId),id):null;
    const {rows:[d]}=await c.query(`INSERT INTO depositos(sucursal_id,apertura_id,monto,usuario_uid,username,referencia,observacion,cuenta_bancaria_id)
      VALUES($1,NULL,$2,$3,$4,$5,$6,$7) RETURNING *`,[id,monto,req.perfil.uid,req.perfil.username||req.perfil.email||'',referencia,observacion,cuenta?.id||null]);
    if(cuenta)await registrarMovimiento(c,{cuentaId:cuenta.id,fecha:new Date().toLocaleDateString('en-CA',{timeZone:'America/Guatemala'}),tipo:'deposito_manual',
      monto,referencia,descripcion:observacion,sucursalId:id,origen:'deposito',origenId:d.id,actor:{uid:req.perfil.uid,username:req.perfil.username}});
    return d;
  }).catch(e=>{if(e.status)return {error:e};throw e;});
  if(dep.error)return res.status(dep.error.status).json({ok:false,message:dep.error.message});
  res.status(201).json({ok:true,data:mapDeposito(dep)});
}catch(e){next(e)}});

// Anular (no borrar) un depósito registrado por error.
router.post('/depositos/:id/anular',requireAdmin,async(req,res,next)=>{try{
  const {rows:[d]}=await pool.query('SELECT * FROM depositos WHERE id=$1',[req.params.id]);
  if(!d)return res.status(404).json({ok:false,message:'Depósito no encontrado'});
  if(!canAccessSucursal(req.perfil,d.sucursal_id))return res.status(403).json({ok:false,message:'Sucursal no autorizada'});
  if(d.estado==='Anulado')return res.status(409).json({ok:false,message:'El depósito ya está anulado'});
  // El depósito de una liquidación se anula desde el cierre (así también se revierte la liquidación y su movimiento bancario).
  if(d.liquidacion_id)return res.status(409).json({ok:false,message:'Este depósito viene de la liquidación de un cierre: anúlalo desde el detalle del cierre.'});
  const rows=await withTx(async c=>{
    const r=await c.query("UPDATE depositos SET estado='Anulado',anulado_por=$2,anulado_at=now(),updated_at=now() WHERE id=$1 RETURNING *",[d.id,req.perfil.uid]);
    await anularPorOrigen(c,'deposito',d.id,{uid:req.perfil.uid,username:req.perfil.username},'Depósito anulado');
    return r.rows;
  });
  res.json({ok:true,data:mapDeposito(rows[0])});
}catch(e){next(e)}});

router.put('/reserva',requireAdmin,async(req,res,next)=>{try{const id=await scopeReal(req,res);if(!id)return;const v=money(req.body?.monto);if(v===null)return bad(res,'Monto inválido');
  const {rows}=await pool.query('UPDATE sucursales SET reserva_apertura=$2,updated_at=now() WHERE id=$1 RETURNING reserva_apertura',[id,v]);
  if(!rows[0])return res.status(404).json({ok:false,message:'Sucursal no encontrada'});res.json({ok:true,data:{reserva:amount(rows[0].reserva_apertura)}});
}catch(e){next(e)}});

// Compra/documento a crédito. El vencimiento se calcula con los días de crédito del proveedor,
// salvo que el usuario escriba una fecha explícita (que entonces es la válida).
router.post('/cuentas-por-pagar',requireAdmin,async(req,res,next)=>{try{const id=await scopeReal(req,res);if(!id)return;const b=req.body||{};const total=money(b.total);
  if(!b.proveedorId||total===null||total<=0)return bad(res,'Proveedor y total son obligatorios');
  const types=['credito_proveedor','factura_proveedor','compra_credito','otro'];if(!types.includes(b.tipo))return bad(res,'Tipo inválido');
  if(b.fecha&&!FECHA_RE.test(b.fecha))return bad(res,'Fecha inválida');
  const {rows:[prov]}=await pool.query('SELECT id,nombre,dias_credito,activo FROM proveedores WHERE id=$1',[b.proveedorId]);
  if(!prov||!prov.activo)return bad(res,'Proveedor no encontrado o deshabilitado');
  const {rows:[{hoy}]}=await pool.query("SELECT to_char((now() AT TIME ZONE 'America/Guatemala')::date,'YYYY-MM-DD') AS hoy");
  const fecha=b.fecha||hoy;
  const {vencimiento,manual}=resolverVencimiento({fecha,vencimientoExplicito:b.vencimiento,diasCredito:prov.dias_credito});
  if(vencimiento<fecha)return bad(res,'El vencimiento no puede ser anterior a la fecha de compra');
  const {rows}=await pool.query(`INSERT INTO cuentas_por_pagar(sucursal_id,proveedor,proveedor_id,tipo,referencia,fecha,vencimiento,vencimiento_manual,total,created_by)
    VALUES($1,$2,$3,$4,$5,$6,$7,$8,$9,$10) RETURNING *`,
    [id,prov.nombre,prov.id,b.tipo,String(b.referencia||'').trim(),fecha,vencimiento,manual,total,req.perfil.uid]);
  res.status(201).json({ok:true,data:rows[0]});
}catch(e){next(e)}});

// Corregir el vencimiento de un documento (queda como fecha explícita).
router.put('/cuentas-por-pagar/:id/vencimiento',requireAdmin,async(req,res,next)=>{try{const v=String(req.body?.vencimiento||'');
  if(!FECHA_RE.test(v))return bad(res,'Fecha inválida');
  const {rows:[c]}=await pool.query('SELECT sucursal_id,fecha FROM cuentas_por_pagar WHERE id=$1',[req.params.id]);
  if(!c)return res.status(404).json({ok:false,message:'Cuenta no encontrada'});
  if(!canAccessSucursal(req.perfil,c.sucursal_id))return res.status(403).json({ok:false,message:'Sucursal no autorizada'});
  const {rows}=await pool.query('UPDATE cuentas_por_pagar SET vencimiento=$2,vencimiento_manual=true,updated_at=now() WHERE id=$1 AND fecha<=$2::date RETURNING id',[req.params.id,v]);
  if(!rows[0])return bad(res,'El vencimiento no puede ser anterior a la fecha de compra');
  res.json({ok:true});
}catch(e){next(e)}});

router.post('/cuentas-por-pagar/:id/pagar',requireAdmin,async(req,res,next)=>{try{const monto=money(req.body?.monto);if(monto===null||monto<=0)return bad(res,'Monto inválido');
  const result=await withTx(async c=>{const {rows:[debt]}=await c.query('SELECT * FROM cuentas_por_pagar WHERE id=$1 FOR UPDATE',[req.params.id]);
    if(!debt)return {status:404,message:'Cuenta no encontrada'};
    if(!canAccessSucursal(req.perfil,debt.sucursal_id))return {status:403,message:'Sucursal no autorizada'};
    if(monto>amount(debt.total)-amount(debt.pagado))return {status:400,message:'El monto supera el saldo pendiente'};
    const cuenta=req.body?.cuentaBancariaId?await cuentaValida(c,String(req.body.cuentaBancariaId),debt.sucursal_id):null;
    // Pagado desde banco: no sale de la caja de la sucursal (no se asigna al turno abierto).
    const {rows:[a]}=cuenta?{rows:[]}:await c.query("SELECT * FROM aperturas WHERE sucursal_id=$1 AND estado='Abierto' FOR UPDATE",[debt.sucursal_id]);
    const archivo=String(req.body?.archivoUrl||'');
    const item={categoria:'Pago a proveedor',descripcion:debt.proveedor,monto,ref:debt.referencia,fileUrl:/^\/api\/data\/archivos\/[\w-]+$/.test(archivo)?archivo:''}; // comprobante del pago
    const {rows:[pg]}=await c.query(`INSERT INTO pagos(fecha,sucursal_id,apertura_id,turno_id,usuario_uid,cuenta_por_pagar_id,items,total_utilizado,created_by,forma_pago)
      VALUES(COALESCE($1,(now() AT TIME ZONE 'America/Guatemala')::date),$2,$3,$4,$5,$6,$7,$8,$9,$10) RETURNING id,fecha`,
      [a?.fecha||null,debt.sucursal_id,a?.id||null,a?.turno_id||null,req.perfil.uid,debt.id,JSON.stringify([item]),monto,{uid:req.perfil.uid,username:req.perfil.username},cuenta?'Transferencia':'Efectivo']);
    if(cuenta)await registrarMovimiento(c,{cuentaId:cuenta.id,fecha:fechaTxt(pg.fecha),tipo:'pago_proveedor',monto,referencia:debt.referencia||'',
      descripcion:`Pago a ${debt.proveedor}${debt.referencia?` · Fact. ${debt.referencia}`:''}`,sucursalId:debt.sucursal_id,origen:'pago',origenId:pg.id,
      actor:{uid:req.perfil.uid,username:req.perfil.username}});
    await c.query('UPDATE cuentas_por_pagar SET pagado=pagado+$2,updated_at=now() WHERE id=$1',[debt.id,monto]);return {ok:true};});
  if(result.status)return res.status(result.status).json({ok:false,message:result.message});res.json({ok:true});
}catch(e){next(e)}});

/* ===================== Dashboard: ¿qué necesito atender? ===================== */
const round=v=>Math.round(v*100)/100;
const fechaTxt=d=>d instanceof Date?d.toISOString().slice(0,10):d;
const HOY_GT="(now() AT TIME ZONE 'America/Guatemala')::date";
const DIAS_PROXIMOS=7;
// Tareas visibles para el usuario en la sucursal activa (mismas reglas que tenía el calendario).
const TAREAS_VISIBLES="estado<>'Cancelada' AND (visibilidad='all' OR (visibilidad='mine' AND owner_uid=$2) OR (visibilidad='branch' AND ($1='all' OR sucursal_id=$1)))";

router.get('/dashboard',requireAdmin,async(req,res,next)=>{try{
  const id=scope(req,res);if(!id)return;
  const dep=await depositoPendiente(id,'hoy');
  if(!dep)return res.status(404).json({ok:false,message:'Sucursal no encontrada'});
  const {rows:cuentas}=await pool.query(`SELECT id,proveedor,proveedor_id,referencia,fecha,vencimiento,total,pagado,saldo,estado,dias_para_vencer
    FROM v_cuentas_por_pagar WHERE ($1='all' OR sucursal_id=$1) AND saldo>0`,[id]);
  // Documentos liquidados en los últimos días: quedan como historial "Completado", no desaparecen.
  const {rows:pagadas}=await pool.query(`SELECT c.id,c.proveedor,c.proveedor_id,c.referencia,c.vencimiento,c.total,MAX(p.created_at) AS pagada_at
    FROM v_cuentas_por_pagar c JOIN pagos p ON p.cuenta_por_pagar_id=c.id
    WHERE ($1='all' OR c.sucursal_id=$1) AND c.estado='Pagada' GROUP BY c.id,c.proveedor,c.proveedor_id,c.referencia,c.vencimiento,c.total
    HAVING MAX(p.created_at) >= now() - interval '${DIAS_PROXIMOS} days'`,[id]);
  const {rows:tareas}=await pool.query(`SELECT id,titulo,estado,prioridad,inicio_at,completado_at,
    (inicio_at AT TIME ZONE 'America/Guatemala')::date - ${HOY_GT} AS dias
    FROM tareas WHERE ${TAREAS_VISIBLES} AND ((estado<>'Completado' AND (inicio_at AT TIME ZONE 'America/Guatemala')::date <= ${HOY_GT} + ${DIAS_PROXIMOS})
      OR (estado='Completado' AND completado_at >= now() - interval '${DIAS_PROXIMOS} days'))`,[id,req.perfil.uid]);

  const {rows:[{hoy}]}=await pool.query(`SELECT to_char(${HOY_GT},'YYYY-MM-DD') AS hoy`); // fecha de Guatemala, no UTC
  // Inventario por sucursal: productos con receta consumida al vender se excluyen aquí;
  // sus insumos son los que reflejan existencias bajas o agotadas.
  const {rows:[stockStatus]}=await pool.query(`WITH sucursales_pos AS (
      SELECT id FROM sucursales WHERE activo AND ($1='all' OR id=$1)
    ), existencias AS (
      SELECT p.id,p.stock_minimo,COALESCE(e.cantidad,0) cantidad
      FROM sucursales_pos s CROSS JOIN productos p
      LEFT JOIN inventario_existencias e ON e.sucursal_id=s.id AND e.producto_id=p.id
      LEFT JOIN recetas r ON r.producto_id=p.id AND r.activa
      WHERE p.activo AND COALESCE(r.modo_consumo,'')<>'venta'
    )
    SELECT COUNT(*) FILTER(WHERE cantidad>0 AND cantidad<=stock_minimo)::int stock_bajo,
      COUNT(*) FILTER(WHERE cantidad=0)::int stock_agotado FROM existencias`,[id]);
  const {rows:[faltantesVentas]}=await pool.query(`SELECT COUNT(*)::int ventas,COALESCE(SUM(v.total),0) monto
    FROM pos_ventas v WHERE v.estado='Completada' AND v.created_at>=now()-interval '30 days'
      AND ($1='all' OR v.sucursal_id=$1)
      AND EXISTS(SELECT 1 FROM pos_venta_items i WHERE i.venta_id=v.id AND jsonb_array_length(i.faltantes_snapshot)>0)`,[id]);
  // Liquidación del efectivo de los cierres (qué falta depositar/entregar/aplicar).
  const {rows:porLiquidar}=await pool.query(`SELECT v.*, s.nombre AS sucursal_nombre, v.fecha - ${HOY_GT} AS dias
    FROM v_cierres_liquidacion v JOIN sucursales s ON s.id=v.sucursal_id
    WHERE ($1='all' OR v.sucursal_id=$1) AND v.estado_liquidacion<>'Liquidado' ORDER BY v.fecha, v.cierre_at`,[id]);
  // Cuadres cerrados que aún esperan los datos del sistema (revisión del administrador).
  const {rows:porRevisar}=await pool.query(`SELECT c.id,c.fecha,c.turno_id,c.username,c.fecha - ${HOY_GT} AS dias
    FROM cierres c WHERE ($1='all' OR c.sucursal_id=$1) AND c.estado='Cerrado' AND c.apertura_id IS NOT NULL AND c.sistema_registrado_at IS NULL ORDER BY c.fecha`,[id]);
  const {rows:solicitudes}=await pool.query(`SELECT s.id,s.cierre_id,s.motivo,s.solicitado_por,c.fecha,c.turno_id,c.fecha - ${HOY_GT} AS dias
    FROM solicitudes_correccion s JOIN cierres c ON c.id=s.cierre_id WHERE s.estado='Pendiente' AND ($1='all' OR s.sucursal_id=$1) ORDER BY s.solicitado_at`,[id]);
  const vencidas=cuentas.filter(c=>c.estado==='Vencida');
  const proximas=cuentas.filter(c=>c.estado!=='Vencida'&&c.dias_para_vencer!=null&&c.dias_para_vencer<=DIAS_PROXIMOS);
  const suma=a=>round(a.reduce((v,c)=>v+amount(c.saldo),0));
  const nProv=a=>new Set(a.map(c=>c.proveedor_id||c.proveedor)).size;

  const seguimientos=ordenarSeguimientos([
    ...[...vencidas,...proximas].map(c=>({id:'cxp-'+c.id,tipo:'Proveedor',proveedorId:c.proveedor_id,
      descripcion:c.proveedor+(c.referencia?` · Doc. ${c.referencia}`:''),monto:amount(c.saldo),vencimiento:fechaTxt(c.vencimiento),
      diasParaVencer:c.dias_para_vencer,estado:clasificar({diasParaVencer:c.dias_para_vencer}),accion:'ver'})),
    ...pagadas.map(c=>({id:'cxp-'+c.id,tipo:'Proveedor',proveedorId:c.proveedor_id,descripcion:c.proveedor+(c.referencia?` · Doc. ${c.referencia}`:''),
      monto:amount(c.total),vencimiento:fechaTxt(c.vencimiento),diasParaVencer:null,estado:'Completado',accion:'ver'})),
    ...(dep.pendiente>0?[{id:'deposito',tipo:'Depósito',descripcion:'Depósito pendiente de registrar',
      monto:dep.pendiente,vencimiento:hoy,diasParaVencer:0,estado:'Hoy',accion:'registrar'}]:[]),
    ...porLiquidar.map(c=>({id:'liq-'+c.cierre_id,tipo:'Liquidación',cierreId:c.cierre_id,
      descripcion:`Liquidar cierre ${nombreTurno(c.turno_id).toLowerCase()} · ${c.username}`,monto:Math.round(amount(c.pendiente)*100)/100,
      vencimiento:fechaTxt(c.fecha),diasParaVencer:c.dias,estado:clasificar({diasParaVencer:c.dias}),accion:'liquidar'})),
    ...solicitudes.map(s=>({id:'solcor-'+s.id,tipo:'Cierre',cierreId:s.cierre_id,descripcion:`Solicitud de corrección · ${s.solicitado_por?.username||''}: ${s.motivo}`,
      monto:null,vencimiento:fechaTxt(s.fecha),diasParaVencer:0,estado:'Hoy',accion:'revisar'})),
    ...porRevisar.map(c=>({id:'cierre-'+c.id,tipo:'Cierre',cierreId:c.id,descripcion:`Revisar cuadre ${nombreTurno(c.turno_id).toLowerCase()} · ${c.username}`,
      monto:null,vencimiento:fechaTxt(c.fecha),diasParaVencer:c.dias,estado:clasificar({diasParaVencer:c.dias}),accion:'revisar'})),
    ...tareas.map(t=>({id:'tarea-'+t.id,tipo:'Tarea',tareaId:t.id,descripcion:t.titulo,monto:null,
      vencimiento:new Date(t.inicio_at).toISOString(),diasParaVencer:t.dias,
      estado:clasificar({diasParaVencer:t.dias,completado:t.estado==='Completado'}),accion:'ver'})),
  ]);

  res.json({ok:true,data:{
    deposito:{pendiente:dep.pendiente,situacion:dep.situacion},
    proveedores:{totalPendiente:suma(cuentas),conSaldo:nProv(cuentas),proximos:proximas.length,vencidos:vencidas.length},
    vencidos:{monto:suma(vencidas),proveedores:nProv(vencidas),documentos:vencidas.length},
    proximos:{dias:DIAS_PROXIMOS,monto:suma(proximas),pagos:proximas.length},
    inventario:{stockBajo:stockStatus.stock_bajo,stockAgotado:stockStatus.stock_agotado,
      ventasConFaltantes:faltantesVentas.ventas,montoVentasConFaltantes:amount(faltantesVentas.monto),periodoDias:30},
    liquidacion:{pendiente:round(porLiquidar.reduce((v,c)=>v+Math.max(0,amount(c.pendiente)),0)),
      cierresPendientes:porLiquidar.filter(c=>c.estado_liquidacion==='Pendiente').length,
      cierresParciales:porLiquidar.filter(c=>c.estado_liquidacion==='Parcial').length,
      lista:porLiquidar.map(c=>({cierreId:c.cierre_id,fecha:fechaTxt(c.fecha),sucursal:c.sucursal_nombre,turnoId:c.turno_id,cajero:c.username,
        efectivo:amount(c.efectivo),aplicado:amount(c.aplicado),pendiente:round(amount(c.pendiente)),estado:c.estado_liquidacion}))},
    seguimientos}});
}catch(e){next(e)}});

/* ===================== Agenda: ¿cuándo tengo que atenderlo? ===================== */
const mapTarea=t=>({id:t.id,titulo:t.titulo,descripcion:t.descripcion,inicioAt:t.inicio_at,finAt:t.fin_at,prioridad:t.prioridad,
  estado:t.estado,categoria:t.categoria,frecuencia:t.frecuencia,alerta:t.alerta,visibilidad:t.visibilidad,sucursalId:t.sucursal_id,
  ownerUid:t.owner_uid,completadoAt:t.completado_at,seguimiento:t.seguimiento||'fecha',completadoPor:t.completado_por?.username||null});

router.get('/agenda',requireAdmin,async(req,res,next)=>{try{
  const id=scope(req,res);if(!id)return;
  const {desde,hasta}=req.query;
  if(!FECHA_RE.test(String(desde||''))||!FECHA_RE.test(String(hasta||'')))return bad(res,'Rango de fechas inválido');
  const {rows:cuentas}=await pool.query(`SELECT id,proveedor,proveedor_id,referencia,vencimiento,total,pagado,saldo,estado
    FROM v_cuentas_por_pagar WHERE ($1='all' OR sucursal_id=$1) AND vencimiento BETWEEN $2 AND $3`,[id,desde,hasta]);
  // Las "hasta completar" pendientes siguen apareciendo aunque su fecha ya haya pasado.
  const {rows:tareas}=await pool.query(`SELECT * FROM tareas WHERE ${TAREAS_VISIBLES}
    AND ((inicio_at < ($4::date + 1) AND fin_at >= $3::date)
      OR (seguimiento='hasta_completar' AND estado<>'Completado' AND inicio_at < ($4::date + 1))) ORDER BY inicio_at`,[id,req.perfil.uid,desde,hasta]);
  const {rows:[{hoy}]}=await pool.query(`SELECT to_char(${HOY_GT},'YYYY-MM-DD') AS hoy`);
  const {rows:liq}=await pool.query(`SELECT v.*, s.nombre AS sucursal_nombre FROM v_cierres_liquidacion v JOIN sucursales s ON s.id=v.sucursal_id
    WHERE ($1='all' OR v.sucursal_id=$1) AND v.estado_liquidacion<>'Liquidado' AND v.fecha BETWEEN $2 AND $3`,[id,desde,hasta]);
  let deposito=null;
  if(hoy>=desde&&hoy<=hasta){const r=await depositoPendiente(id,'hoy');if(r&&r.pendiente>0)deposito={fecha:hoy,monto:r.pendiente};}
  res.json({ok:true,data:{
    pagos:cuentas.map(c=>({id:c.id,proveedor:c.proveedor,proveedorId:c.proveedor_id,referencia:c.referencia,
      vencimiento:c.vencimiento instanceof Date?c.vencimiento.toISOString().slice(0,10):c.vencimiento,
      total:amount(c.total),pagado:amount(c.pagado),saldo:amount(c.saldo),estado:c.estado})),
    deposito,tareas:tareas.map(mapTarea),
    liquidaciones:liq.map(c=>({cierreId:c.cierre_id,fecha:fechaTxt(c.fecha),sucursal:c.sucursal_nombre,turnoId:c.turno_id,
      pendiente:round(amount(c.pendiente)),estado:c.estado_liquidacion}))}});
}catch(e){next(e)}});

const PRIORIDADES=['Alta','Media','Baja'],ESTADOS_TAREA=['Pendiente','En curso','Completado','Cancelada'],VISIBILIDADES=['all','mine','branch'];
function tareaDesdeBody(b,sucursalActiva){
  const inicio=new Date(b.inicioAt),fin=new Date(b.finAt);
  if(!String(b.titulo||'').trim())return {error:'El título es obligatorio'};
  if(isNaN(inicio)||isNaN(fin)||fin<inicio)return {error:'Fecha u horas inválidas'};
  const visibilidad=VISIBILIDADES.includes(b.visibilidad)?b.visibilidad:'all';
  // Con "todas las sucursales" seleccionado, una actividad por sucursal debe indicar cuál.
  if(visibilidad==='branch'&&!b.sucursalId&&sucursalActiva==='all')return {error:'Elige la sucursal de la actividad'};
  return {titulo:String(b.titulo).trim().slice(0,200),descripcion:String(b.descripcion||'').slice(0,2000),inicio,fin,
    prioridad:PRIORIDADES.includes(b.prioridad)?b.prioridad:'Media',estado:ESTADOS_TAREA.includes(b.estado)?b.estado:'Pendiente',
    categoria:String(b.categoria||'').slice(0,80),frecuencia:String(b.frecuencia||'Nunca').slice(0,20),
    alerta:b.alerta&&typeof b.alerta==='object'?b.alerta:{},visibilidad,
    sucursalId:visibilidad==='branch'?(b.sucursalId||(sucursalActiva==='all'?null:sucursalActiva)):null,
    seguimiento:b.seguimiento==='hasta_completar'?'hasta_completar':'fecha'};
}

router.post('/tareas',requireAdmin,async(req,res,next)=>{try{const id=scope(req,res);if(!id)return;
  const t=tareaDesdeBody(req.body||{},id);if(t.error)return bad(res,t.error);
  if(t.visibilidad==='branch'&&!(await esSucursalReal(t.sucursalId)))return bad(res,'Selecciona una sucursal válida para la actividad');
  const {rows}=await pool.query(`INSERT INTO tareas(titulo,descripcion,inicio_at,fin_at,prioridad,estado,categoria,frecuencia,alerta,visibilidad,sucursal_id,owner_uid,completado_at,seguimiento,completado_por)
    VALUES($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12,CASE WHEN $6='Completado' THEN now() END,$13,CASE WHEN $6='Completado' THEN $14::jsonb END) RETURNING *`,
    [t.titulo,t.descripcion,t.inicio,t.fin,t.prioridad,t.estado,t.categoria,t.frecuencia,t.alerta,t.visibilidad,t.sucursalId,req.perfil.uid,t.seguimiento,
     {uid:req.perfil.uid,username:req.perfil.username}]);
  res.status(201).json({ok:true,data:mapTarea(rows[0])});
}catch(e){next(e)}});

// Editar / completar / cancelar. Completar no borra: queda en historial con su fecha.
router.put('/tareas/:id',requireAdmin,async(req,res,next)=>{try{const id=scope(req,res);if(!id)return;
  const t=tareaDesdeBody(req.body||{},id);if(t.error)return bad(res,t.error);
  if(t.visibilidad==='branch'&&!(await esSucursalReal(t.sucursalId)))return bad(res,'Selecciona una sucursal válida para la actividad');
  const {rows}=await pool.query(`UPDATE tareas SET titulo=$2,descripcion=$3,inicio_at=$4,fin_at=$5,prioridad=$6,estado=$7,categoria=$8,frecuencia=$9,
    alerta=$10,visibilidad=$11,sucursal_id=$12,completado_at=CASE WHEN $7='Completado' THEN COALESCE(completado_at,now()) END,
    completado_por=CASE WHEN $7='Completado' THEN COALESCE(completado_por,$15::jsonb) END,seguimiento=$14,updated_at=now()
    WHERE id=$1 AND (visibilidad<>'mine' OR owner_uid=$13) RETURNING *`,
    [req.params.id,t.titulo,t.descripcion,t.inicio,t.fin,t.prioridad,t.estado,t.categoria,t.frecuencia,t.alerta,t.visibilidad,t.sucursalId,req.perfil.uid,t.seguimiento,
     {uid:req.perfil.uid,username:req.perfil.username}]);
  if(!rows[0])return res.status(404).json({ok:false,message:'Tarea no encontrada'});
  res.json({ok:true,data:mapTarea(rows[0])});
}catch(e){next(e)}});

// Completar (guarda fecha/hora y quién) o reabrir una actividad marcada por error. Queda en historial.
router.post('/tareas/:id/:accion(completar|reabrir)',requireAdmin,async(req,res,next)=>{try{
  const completar=req.params.accion==='completar';
  const {rows}=await pool.query(`UPDATE tareas SET estado=$2,completado_at=$3,completado_por=$4,updated_at=now()
    WHERE id=$1 AND estado<>'Cancelada' AND (visibilidad<>'mine' OR owner_uid=$5) RETURNING *`,
    [req.params.id,completar?'Completado':'Pendiente',completar?new Date():null,completar?{uid:req.perfil.uid,username:req.perfil.username}:null,req.perfil.uid]);
  if(!rows[0])return res.status(404).json({ok:false,message:'Tarea no encontrada'});
  res.json({ok:true,data:mapTarea(rows[0])});
}catch(e){next(e)}});

// Actividades "hasta completar": pendientes activas (sin importar la fecha) e historial reciente de completadas.
router.get('/tareas/seguimiento',requireAdmin,async(req,res,next)=>{try{const id=scope(req,res);if(!id)return;
  const {rows}=await pool.query(`SELECT * FROM tareas WHERE ${TAREAS_VISIBLES} AND seguimiento='hasta_completar'
    AND (estado<>'Completado' OR completado_at >= now() - interval '30 days') ORDER BY estado='Completado', inicio_at`,[id,req.perfil.uid]);
  res.json({ok:true,data:{pendientes:rows.filter(t=>t.estado!=='Completado').map(mapTarea),completadas:rows.filter(t=>t.estado==='Completado').map(mapTarea)
    .sort((a,b)=>new Date(b.completadoAt)-new Date(a.completadoAt))}});
}catch(e){next(e)}});

// Importa una sola vez las actividades que el calendario guardaba en el navegador.
router.post('/tareas/importar',requireAdmin,async(req,res,next)=>{try{const id=scope(req,res);if(!id)return;
  const lista=Array.isArray(req.body?.tareas)?req.body.tareas.slice(0,500):[];let importadas=0;
  for(const b of lista){const t=tareaDesdeBody(b,id);if(t.error||!b.origenLocal)continue;
    const {rowCount}=await pool.query(`INSERT INTO tareas(titulo,descripcion,inicio_at,fin_at,prioridad,estado,categoria,frecuencia,alerta,visibilidad,sucursal_id,owner_uid,origen_local,completado_at)
      VALUES($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12,$13,CASE WHEN $6='Completado' THEN now() END) ON CONFLICT DO NOTHING`,
      [t.titulo,t.descripcion,t.inicio,t.fin,t.prioridad,t.estado,t.categoria,t.frecuencia,t.alerta,t.visibilidad,t.sucursalId,req.perfil.uid,String(b.origenLocal).slice(0,200)]);
    importadas+=rowCount;}
  res.json({ok:true,data:{importadas}});
}catch(e){next(e)}});
module.exports=router;
