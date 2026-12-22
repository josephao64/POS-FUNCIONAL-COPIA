const router=require('express').Router();
const {pool,withTx}=require('../db/pool');
const {requireAuth,requireAdmin,canAccessSucursal}=require('../middleware/authz');
router.use(requireAuth);
const txt=(v,n=300)=>String(v??'').trim().slice(0,n);
const round3=n=>{const x=Number(n);return Math.sign(x)*Math.round(Number((Math.abs(x)*1000).toPrecision(15)))/1000;};
const flag=(v)=>v===true||v==='true'||v===1;

router.get('/',requireAdmin,async(req,res,next)=>{try{
 const {rows}=await pool.query(`SELECT r.*,r.producto_id "productoId",r.modo_consumo "modoConsumo",r.es_subreceta "esSubreceta",p.nombre producto,p.unidad,COALESCE(json_agg(json_build_object('productoId',i.producto_id,'nombre',pi.nombre,'unidad',pi.unidad,'cantidad',i.cantidad)) FILTER(WHERE i.id IS NOT NULL),'[]') ingredientes
   FROM recetas r JOIN productos p ON p.id=r.producto_id LEFT JOIN receta_ingredientes i ON i.receta_id=r.id LEFT JOIN productos pi ON pi.id=i.producto_id
   GROUP BY r.id,p.nombre,p.unidad ORDER BY lower(p.nombre)`);
 res.json({ok:true,data:rows.map(r=>({...r,rendimiento:Number(r.rendimiento),version:Number(r.version),ingredientes:r.ingredientes.map(i=>({...i,cantidad:Number(i.cantidad)}))}))});
}catch(e){next(e);}});

router.post('/',requireAdmin,async(req,res,next)=>{try{
 const b=req.body||{},productoId=txt(b.productoId,100),rendimiento=Number(b.rendimiento||1),ingredientes=Array.isArray(b.ingredientes)?b.ingredientes:[],activa=b.activa===undefined?true:b.activa===true;
 if(!productoId||!Number.isFinite(rendimiento)||rendimiento<=0||(!ingredientes.length&&activa))return res.status(400).json({ok:false,message:'Producto y rendimiento son obligatorios; una receta activa también requiere ingredientes'});
 if(b.pendientes!==undefined&&!Array.isArray(b.pendientes))return res.status(400).json({ok:false,message:'Los datos pendientes deben ser una lista'});
 if(b.modoConsumo!==undefined&&!['venta','produccion'].includes(b.modoConsumo))return res.status(400).json({ok:false,message:'Modo de consumo inválido'});
 const data=await withTx(async c=>{
   // Permite guardar recetas en borrador mientras el producto sigue inactivo.
   const {rows:[p]}=await c.query('SELECT id FROM productos WHERE id=$1 FOR UPDATE',[productoId]);if(!p)throw Object.assign(new Error('Producto de receta no encontrado'),{status:404});
   const {rows:[prev]}=await c.query('SELECT pendientes, es_subreceta FROM recetas WHERE producto_id=$1 FOR UPDATE',[productoId]);
   const solicitado=b.esSubreceta!==undefined?b.esSubreceta:b.es_subreceta;
   const esSubreceta=solicitado===undefined?flag(prev?.es_subreceta):flag(solicitado);
   const modo=esSubreceta?'produccion':(['venta','produccion'].includes(b.modoConsumo)?b.modoConsumo:'produccion');
   const pendientes=(b.pendientes===undefined?(prev?.pendientes||[]):b.pendientes).map(x=>txt(typeof x==='string'?x:x?.detalle,300)).filter(Boolean);
   if(activa&&pendientes.length)throw Object.assign(new Error('Confirma o retira los datos pendientes antes de activar la receta'),{status:400});
   const ids=ingredientes.map(x=>txt(x.productoId,100));if(ids.includes(productoId)||new Set(ids).size!==ids.length)throw Object.assign(new Error('Ingredientes repetidos o recursivos no permitidos'),{status:400});
   const {rows:ps}=await c.query('SELECT id,unidad,tipo FROM productos WHERE id=ANY($1::text[]) AND activo',[ids]);if(ids.some(id=>!ps.some(x=>x.id===id)))throw Object.assign(new Error('Revisa los ingredientes activos'),{status:400});
   for(const i of ingredientes){const qty=Number(i.cantidad);if(!Number.isFinite(qty)||qty<=0||Math.abs(round3(qty)-qty)>1e-9)throw Object.assign(new Error('Cada ingrediente requiere una cantidad positiva de hasta tres decimales'),{status:400});}
   const {rows:recs}=await c.query('SELECT producto_id, es_subreceta, activa FROM recetas WHERE producto_id=ANY($1::text[]) FOR SHARE',[ids]);
   if(esSubreceta&&(recs.length||ps.some(x=>x.tipo==='Transformado')))throw Object.assign(new Error('Una subreceta solo puede componerse de insumos base'),{status:400});
   if(!esSubreceta&&(recs.some(r=>!flag(r.es_subreceta)||!flag(r.activa))||ps.some(x=>x.tipo==='Transformado'&&!recs.some(r=>r.producto_id===x.id&&flag(r.es_subreceta)&&flag(r.activa)))))throw Object.assign(new Error('Las recetas de productos solo pueden incluir insumos o subrecetas activas'),{status:400});
   const {rows:usada}=await c.query('SELECT 1 FROM receta_ingredientes WHERE producto_id=$1 LIMIT 1',[productoId]);
   if(usada.length){
    if(!flag(prev?.es_subreceta)&&esSubreceta)throw Object.assign(new Error('Este insumo ya se usa en una receta. Crea otro producto para la subreceta'),{status:400});
    if(!esSubreceta)throw Object.assign(new Error('Este producto ya es ingrediente de otra receta. Retíralo de ahí antes de convertirlo en producto de receta'),{status:400});
    if(!activa)throw Object.assign(new Error('Esta subreceta es ingrediente de otra receta. Retírala antes de desactivarla'),{status:400});
   }
   const {rows:[r]}=await c.query(`INSERT INTO recetas(producto_id,rendimiento,modo_consumo,activa,pendientes,es_subreceta) VALUES($1,$2,$3,$4,$5,$6)
     ON CONFLICT(producto_id) DO UPDATE SET rendimiento=EXCLUDED.rendimiento,modo_consumo=EXCLUDED.modo_consumo,activa=EXCLUDED.activa,pendientes=EXCLUDED.pendientes,es_subreceta=EXCLUDED.es_subreceta,version=recetas.version+1,updated_at=now() RETURNING *`,[productoId,rendimiento,modo,activa,JSON.stringify(pendientes),esSubreceta]);
   await c.query(esSubreceta?"UPDATE productos SET tipo='Insumo', vendible=false, updated_at=now() WHERE id=$1":"UPDATE productos SET tipo='Transformado', updated_at=now() WHERE id=$1",[productoId]);
   await c.query('DELETE FROM receta_ingredientes WHERE receta_id=$1',[r.id]);
   for(const i of ingredientes)await c.query('INSERT INTO receta_ingredientes(receta_id,producto_id,cantidad) VALUES($1,$2,$3)',[r.id,txt(i.productoId),Number(i.cantidad)]);
   return {id:r.id,productoId,rendimiento:Number(rendimiento),modoConsumo:modo,activa:r.activa,esSubreceta:flag(r.es_subreceta),pendientes:r.pendientes,version:Number(r.version)};
 });res.status(201).json({ok:true,data});
}catch(e){if(e.status)return res.status(e.status).json({ok:false,message:e.message});next(e);}});

router.get('/produccion',requireAdmin,async(req,res,next)=>{try{
 const sucursalId=String(req.query.sucursalId||req.perfil.alcance||'');if(!sucursalId||!canAccessSucursal(req.perfil,sucursalId))return res.status(403).json({ok:false,message:'Sucursal no autorizada'});
 const {rows}=await pool.query(`SELECT o.*,p.nombre producto FROM ordenes_produccion o JOIN productos p ON p.id=o.producto_id WHERE o.sucursal_id=$1 ORDER BY o.created_at DESC LIMIT 150`,[sucursalId]);
 res.json({ok:true,data:rows.map(o=>({...o,cantidadPlaneada:Number(o.cantidad_planeada),cantidadProducida:o.cantidad_producida==null?null:Number(o.cantidad_producida)}))});
}catch(e){next(e);}});

router.post('/produccion',requireAdmin,async(req,res,next)=>{try{
 const b=req.body||{},sucursalId=String(b.sucursalId||''),recetaId=txt(b.recetaId,100),cantidad=Number(b.cantidad),observacion=txt(b.observacion);
 if(!sucursalId||!canAccessSucursal(req.perfil,sucursalId))return res.status(403).json({ok:false,message:'Sucursal no autorizada'});
 if(!recetaId||!Number.isFinite(cantidad)||cantidad<=0)return res.status(400).json({ok:false,message:'Receta y cantidad requerida'});
 const out=await withTx(async c=>{const {rows:[r]}=await c.query(`SELECT r.*,p.nombre producto,p.costo_unitario FROM recetas r JOIN productos p ON p.id=r.producto_id WHERE r.id=$1 AND r.activa FOR UPDATE`,[recetaId]);if(!r)throw Object.assign(new Error('Receta activa no encontrada'),{status:404});
   if(r.modo_consumo!=='produccion'&&!flag(r.es_subreceta))throw Object.assign(new Error('Solo se puede planificar una receta de producción o una subreceta'),{status:400});
   const {rows:ing}=await c.query('SELECT i.producto_id,i.cantidad,p.nombre,p.costo_unitario FROM receta_ingredientes i JOIN productos p ON p.id=i.producto_id WHERE i.receta_id=$1 ORDER BY i.producto_id',[r.id]);
   const snap={version:r.version,rendimiento:Number(r.rendimiento),ingredientes:ing.map(i=>({productoId:i.producto_id,nombre:i.nombre,cantidad:Number(i.cantidad)}))};
   const {rows:[o]}=await c.query(`INSERT INTO ordenes_produccion(sucursal_id,receta_id,producto_id,cantidad_planeada,receta_snapshot,observacion,created_by) VALUES($1,$2,$3,$4,$5,$6,$7) RETURNING *`,[sucursalId,r.id,r.producto_id,cantidad,JSON.stringify(snap),observacion,req.perfil.uid]);return {...o,cantidadPlaneada:Number(o.cantidad_planeada)};});
 res.status(201).json({ok:true,data:out});
}catch(e){if(e.status)return res.status(e.status).json({ok:false,message:e.message});next(e);}});

router.post('/produccion/:id/completar',requireAdmin,async(req,res,next)=>{try{
 const cantidad=Number(req.body?.cantidadProducida);if(!Number.isFinite(cantidad)||cantidad<=0)return res.status(400).json({ok:false,message:'Indica la cantidad producida real'});
 const out=await withTx(async c=>{const {rows:[o]}=await c.query('SELECT * FROM ordenes_produccion WHERE id=$1 FOR UPDATE',[req.params.id]);if(!o)throw Object.assign(new Error('Orden no encontrada'),{status:404});if(o.estado!=='Pendiente')throw Object.assign(new Error('La orden ya fue procesada'),{status:409});
   const snap=o.receta_snapshot||{},rendimiento=Number(snap.rendimiento),ing=snap.ingredientes||[];
   if(!Number.isFinite(rendimiento)||rendimiento<=0)throw Object.assign(new Error('El rendimiento guardado de la receta no es válido'),{status:409});
   if(ing.some(i=>i.productoId===o.producto_id))throw Object.assign(new Error('Una receta no puede consumirse a sí misma'),{status:409});
   const consumos=ing.map(it=>({it,necesario:round3(Number(it.cantidad)*(cantidad/rendimiento))}));
   if(consumos.some(x=>x.necesario<=0))throw Object.assign(new Error('La cantidad producida es demasiado pequeña: un ingrediente se consumiría en cero. Aumenta la cantidad producida'),{status:400});
   for(const {it,necesario} of consumos){const {rows:[e]}=await c.query(`SELECT cantidad FROM inventario_existencias WHERE sucursal_id=$1 AND producto_id=$2 FOR UPDATE`,[o.sucursal_id,it.productoId]);if(Number(e?.cantidad||0)<necesario)throw Object.assign(new Error(`Existencia insuficiente de ${it.nombre}. Requiere ${necesario}`),{status:409});}
   for(const {it,necesario} of consumos){await c.query('UPDATE inventario_existencias SET cantidad=cantidad-$3,updated_at=now() WHERE sucursal_id=$1 AND producto_id=$2',[o.sucursal_id,it.productoId,necesario]);await c.query(`INSERT INTO inventario_movimientos(sucursal_id,producto_id,tipo,cantidad,referencia,observacion,actor_uid) VALUES($1,$2,'ProduccionSalida',$3,$4,$5,$6)`,[o.sucursal_id,it.productoId,-necesario,o.id,`Consumo para ${o.producto_id}`,req.perfil.uid]);}
   await c.query(`INSERT INTO inventario_existencias(sucursal_id,producto_id,cantidad) VALUES($1,$2,$3) ON CONFLICT(sucursal_id,producto_id) DO UPDATE SET cantidad=inventario_existencias.cantidad+EXCLUDED.cantidad,updated_at=now()`,[o.sucursal_id,o.producto_id,cantidad]);
   await c.query(`INSERT INTO inventario_movimientos(sucursal_id,producto_id,tipo,cantidad,referencia,observacion,actor_uid) VALUES($1,$2,'ProduccionEntrada',$3,$4,$5,$6)`,[o.sucursal_id,o.producto_id,cantidad,o.id,txt(req.body?.observacion),req.perfil.uid]);
   const {rows:[done]}=await c.query(`UPDATE ordenes_produccion SET cantidad_producida=$2,estado='Completada',completada_at=now() WHERE id=$1 RETURNING *`,[o.id,cantidad]);return {...done,cantidadPlaneada:Number(done.cantidad_planeada),cantidadProducida:Number(done.cantidad_producida)};});res.json({ok:true,data:out});
}catch(e){if(e.status)return res.status(e.status).json({ok:false,message:e.message});next(e);}});
module.exports=router;
