// Gastos administrativos pagados por sucursal, propietaria o banco.
const router = require('express').Router();
const {pool, withTx} = require('../db/pool');
const {requireAuth, requireAdmin, canAccessSucursal, esSucursalReal} = require('../middleware/authz');
const {cuentaValida, registrarMovimiento} = require('../lib/bancos');
router.use(requireAuth, requireAdmin);
const FECHA = /^\d{4}-\d{2}-\d{2}$/;
const MONTO = /^\d+(?:\.\d{1,2})?$/;
const PAGADORES = ['Sucursal','Propietaria','Cuenta bancaria del negocio'];
const FORMAS = ['Efectivo','Transferencia','Tarjeta','Cheque'];
const bad = (res, message) => res.status(400).json({ok:false,message});

router.get('/', async (req,res,next) => { try {
  const sucursalId=String(req.query.sucursalId||'all');
  if(sucursalId!=='all'&&!canAccessSucursal(req.perfil,sucursalId)) return res.status(403).json({ok:false,message:'Sucursal no autorizada'});
  const desde=String(req.query.desde||''),hasta=String(req.query.hasta||'');
  if(!FECHA.test(desde)||!FECHA.test(hasta)||desde>hasta) return bad(res,'Periodo inválido');
  const params=[desde,hasta];
  const where=[`p.fecha BETWEEN $1 AND $2`];
  if(sucursalId!=='all'){params.push(sucursalId);where.push(`p.sucursal_id=$${params.length}`)}
  const {rows}=await pool.query(`SELECT p.*,s.nombre AS sucursal_nombre,c.proveedor AS factura_proveedor,c.referencia AS factura_referencia,
    u.username AS registrado_por FROM pagos_administrativos p JOIN sucursales s ON s.id=p.sucursal_id
    JOIN usuarios u ON u.uid=p.created_by LEFT JOIN cuentas_por_pagar c ON c.id=p.cuenta_por_pagar_id
    WHERE ${where.join(' AND ')} ORDER BY p.fecha DESC,p.created_at DESC`,params);
  res.json({ok:true,data:rows});
} catch(e){next(e)} });

router.post('/', async (req,res,next) => { try {
  const b=req.body||{};
  const fecha=String(b.fecha||''),sucursalId=String(b.sucursalId||'');
  const tipo=String(b.tipo||'').trim().slice(0,120),beneficiario=String(b.beneficiario||'').trim().slice(0,160);
  const descripcion=String(b.descripcion||'').trim().slice(0,1000),montoTxt=String(b.monto||'');
  const monto=Number(montoTxt),pagadoPor=String(b.pagadoPor||''),formaPago=String(b.formaPago||'');
  if(!FECHA.test(fecha)||!Number.isFinite(Date.parse(fecha))||!sucursalId||!canAccessSucursal(req.perfil,sucursalId)) return bad(res,'Fecha o sucursal inválida');
  if(!(await esSucursalReal(sucursalId))) return bad(res,'Selecciona una sucursal válida');
  if(!tipo||!beneficiario||!MONTO.test(montoTxt)||monto<=0||!PAGADORES.includes(pagadoPor)||!FORMAS.includes(formaPago)) return bad(res,'Revisa tipo, beneficiario, monto, pagado por y forma de pago');
  if(pagadoPor==='Sucursal'&&formaPago!=='Efectivo') return bad(res,'Los pagos de sucursal salen de la caja en efectivo');
  if(pagadoPor==='Cuenta bancaria del negocio'&&formaPago!=='Transferencia'&&formaPago!=='Cheque') return bad(res,'Selecciona transferencia o cheque para la cuenta bancaria');
  const referencia=String(b.referencia||'').trim().slice(0,160),observacion=String(b.observacion||'').trim().slice(0,1000);
  const archivo=String(b.archivoUrl||'');
  if(archivo&&!/^\/api\/data\/archivos\/[\w-]+$/.test(archivo)) return bad(res,'Comprobante inválido');
  const result=await withTx(async c=>{
    const {rows:[s]}=await c.query('SELECT id FROM sucursales WHERE id=$1 AND activo=true',[sucursalId]);
    if(!s) throw Object.assign(new Error('Sucursal no activa'),{status:400});
    let debt=null;
    if(b.cuentaPorPagarId){
      const {rows:[d]}=await c.query('SELECT * FROM cuentas_por_pagar WHERE id=$1 FOR UPDATE',[String(b.cuentaPorPagarId)]);
      if(!d||d.sucursal_id!==sucursalId||monto>Number(d.total)-Number(d.pagado)) throw Object.assign(new Error('Factura no válida o monto mayor al saldo'),{status:400});
      debt=d;
    }
    let apertura=null,cuenta=null;
    if(pagadoPor==='Sucursal'){
      const {rows:[a]}=await c.query("SELECT * FROM aperturas WHERE sucursal_id=$1 AND estado='Abierto' FOR UPDATE",[sucursalId]);
      if(a && String(a.fecha).slice(0,10)===fecha){
        apertura=a;
      }
    }
    if(pagadoPor==='Cuenta bancaria del negocio'){
      if(!b.cuentaBancariaId) throw Object.assign(new Error('Selecciona la cuenta bancaria'),{status:400});
      cuenta=await cuentaValida(c,String(b.cuentaBancariaId),sucursalId);
    }
    const {rows:[p]}=await c.query(`INSERT INTO pagos_administrativos(fecha,sucursal_id,tipo,beneficiario,descripcion,monto,forma_pago,pagado_por,
      referencia,archivo_url,observacion,cuenta_por_pagar_id,apertura_id,cuenta_bancaria_id,created_by)
      VALUES($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12,$13,$14,$15) RETURNING *`,
      [fecha,sucursalId,tipo,beneficiario,descripcion,monto,formaPago,pagadoPor,referencia,archivo,observacion,debt?.id||null,apertura?.id||null,cuenta?.id||null,req.perfil.uid]);
    if(apertura){
      const item={categoria:debt?'Pago a proveedor':tipo,descripcion:descripcion||beneficiario,monto,ref:referencia,fileUrl:archivo};
      const {rows:[pg]}=await c.query(`INSERT INTO pagos(fecha,sucursal_id,apertura_id,turno_id,usuario_uid,cuenta_por_pagar_id,
        items,total_utilizado,created_by,forma_pago,pago_administrativo_id)
        VALUES($1,$2,$3,$4,$5,$6,$7,$8,$9,'Efectivo',$10) RETURNING id`,
        [fecha,sucursalId,apertura.id,apertura.turno_id,req.perfil.uid,debt?.id||null,JSON.stringify([item]),monto,
         {uid:req.perfil.uid,username:req.perfil.username},p.id]);
      await c.query('UPDATE pagos_administrativos SET pago_id=$2 WHERE id=$1',[p.id,pg.id]);
    }
    if(cuenta) await registrarMovimiento(c,{cuentaId:cuenta.id,fecha,tipo:debt?'pago_proveedor':'otro_egreso',monto,referencia,
      descripcion:descripcion||`${tipo} · ${beneficiario}`,sucursalId,origen:'pago',origenId:p.id,
      actor:{uid:req.perfil.uid,username:req.perfil.username}});
    if(debt) await c.query('UPDATE cuentas_por_pagar SET pagado=pagado+$2,updated_at=now() WHERE id=$1',[debt.id,monto]);
    return p;
  });
  res.status(201).json({ok:true,data:result});
} catch(e){if(e.status)return res.status(e.status).json({ok:false,message:e.message});next(e)} });
module.exports=router;
