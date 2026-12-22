const router=require('express').Router();
const {pool,withTx}=require('../db/pool');
const bcrypt=require('bcryptjs');
const {requireAuth,requireAdmin,canAccessSucursal}=require('../middleware/authz');
router.use(requireAuth);
const err=(res,e)=>e.status?res.status(e.status).json({ok:false,message:e.message}):null;
const round=n=>Math.round(Number(n||0)*100)/100;
const roundQty=n=>Math.round(Number(n||0)*1000)/1000;
const txt=(v,max=300)=>String(v??'').trim().slice(0,max);
const MAX_INTENTOS_AUTORIZACION=5;
const VENTANA_AUTORIZACION_MS=15*60*1000;
const intentosAutorizacion=new Map();
const DUMMY_HASH=bcrypt.hashSync('pos-approval-dummy-'+Math.random(),10);
function falloAutorizacion(uid){
  const key=String(uid),actual=intentosAutorizacion.get(key);
  const intento=!actual||Date.now()-actual.desde>VENTANA_AUTORIZACION_MS?{n:0,desde:Date.now()}:actual;
  intento.n+=1;intentosAutorizacion.set(key,intento);
  return intento.n>=MAX_INTENTOS_AUTORIZACION;
}

router.get('/ventas', async (req, res, next) => {
  try {
    const { sucursalId, limit } = req.query;
    const suc = ['admin', 'superadmin'].includes(req.perfil.role)
      ? String(sucursalId || '')
      : req.perfil.sucursalId;

    const maxRows = Math.min(Number(limit) || 100, 250);
    const { rows } = await pool.query(
      `SELECT v.id, v.numero, v.sucursal_id, s.nombre AS sucursal_nombre,
              v.apertura_id, v.cierre_id, v.estado, v.subtotal, v.total,
              v.forma_pago, v.recibido, v.cambio, v.cliente, v.created_at,
              u.username AS cajero_nombre,
              COALESCE(
                json_agg(
                  json_build_object(
                    'id', vi.id,
                    'producto', vi.producto_nombre,
                    'complementoId', vi.complemento_id,
                    'complementoNombre', vi.complemento_nombre,
                    'cantidad', vi.cantidad,
                    'precioUnitario', vi.precio_unitario,
                    'subtotal', vi.subtotal
                  ) ORDER BY vi.id
                ) FILTER (WHERE vi.id IS NOT NULL), '[]'
              ) AS items
       FROM pos_ventas v
       LEFT JOIN sucursales s ON s.id = v.sucursal_id
       LEFT JOIN usuarios u ON u.uid = v.created_by
       LEFT JOIN pos_venta_items vi ON vi.venta_id = v.id
       WHERE ($1 = '' OR v.sucursal_id = $1)
       GROUP BY v.id, s.nombre, u.username
       ORDER BY v.created_at DESC
       LIMIT $2`,
      [suc || '', maxRows]
    );
    res.json({ ok: true, data: rows });
  } catch (e) {
    next(e);
  }
});

router.get('/contexto',async(req,res,next)=>{
  try{
    if(req.perfil.role==='admin')return res.status(403).json({ok:false,message:'El POS está habilitado para cajeros'});
    const {rows:[a]}=await pool.query(`SELECT a.id,a.sucursal_id,s.nombre sucursal, a.fecha,a.turno_id,a.username,a.efectivo_inicial,a.inicio_at
      FROM aperturas a JOIN sucursales s ON s.id=a.sucursal_id
      WHERE a.usuario_uid=$1 AND a.estado='Abierto' ORDER BY a.inicio_at DESC LIMIT 1`,[req.perfil.uid]);
    if(!a)return res.json({ok:true,data:{apertura:null,productos:[],categorias:[]}});
    const {rows}=await pool.query(`SELECT p.id,p.nombre,p.codigo,p.codigo_barras,p.categoria,p.unidad,p.precio_venta,p.costo_unitario,p.stock_minimo,p.tipo,
      COALESCE(e.cantidad,0) existencia,r.id receta_id,r.activa receta_activa,r.modo_consumo,r.rendimiento,
      COALESCE(json_agg(json_build_object('cantidad',ri.cantidad,'existencia',COALESCE(ei.cantidad,0))) FILTER(WHERE ri.id IS NOT NULL),'[]') ingredientes
      FROM productos p LEFT JOIN inventario_existencias e ON e.producto_id=p.id AND e.sucursal_id=$1
      LEFT JOIN recetas r ON r.producto_id=p.id
      LEFT JOIN receta_ingredientes ri ON ri.receta_id=r.id
      LEFT JOIN inventario_existencias ei ON ei.producto_id=ri.producto_id AND ei.sucursal_id=$1
      WHERE p.activo AND p.vendible
      GROUP BY p.id,e.cantidad,r.id ORDER BY lower(p.nombre)`,[a.sucursal_id]);
    const {rows:categorias}=await pool.query('SELECT id,nombre FROM categorias_productos WHERE activa ORDER BY orden,lower(nombre)');
    const {rows:[v]}=await pool.query(`SELECT COALESCE(SUM(total),0) total,COUNT(*)::int cantidad,
      COALESCE(SUM(total) FILTER(WHERE forma_pago='Efectivo'),0) efectivo,
      COALESCE(SUM(total) FILTER(WHERE forma_pago IN ('Tarjeta','Transferencia')),0) tarjeta,
      COALESCE(SUM(total) FILTER(WHERE forma_pago='PedidosYa'),0) pedidos_ya
      FROM pos_ventas WHERE apertura_id=$1 AND estado='Completada'`,[a.id]);
    res.json({ok:true,data:{apertura:{id:a.id,sucursalId:a.sucursal_id,sucursal:a.sucursal,fecha:a.fecha,turnoId:a.turno_id,username:a.username,
      efectivoInicial:Number(a.efectivo_inicial),inicioAt:a.inicio_at},ventas:{total:Number(v.total),cantidad:v.cantidad,efectivo:Number(v.efectivo),tarjeta:Number(v.tarjeta),pedidosYa:Number(v.pedidos_ya)},categorias,
      productos:rows.map(p=>{
        const existencia=Number(p.existencia);
        let existenciaVenta=existencia;
        const tieneIngredientes=Array.isArray(p.ingredientes)&&p.ingredientes.length>0;
        const recetaPendiente=p.tipo==='Transformado'&&(!p.receta_id||!p.receta_activa||!tieneIngredientes);
        if(p.tipo==='Transformado'&&p.modo_consumo==='venta'){
          existenciaVenta=(p.receta_activa&&tieneIngredientes)
            ?p.ingredientes.reduce((min,i)=>Math.min(min,Number(i.existencia)/(Number(i.cantidad)/Number(p.rendimiento||1))),Infinity)
            :0;
        }
        if(!Number.isFinite(existenciaVenta))existenciaVenta=0;
        return {
          id:p.id,nombre:p.nombre,codigo:p.codigo,codigoBarras:p.codigo_barras,
          categoria:p.categoria,unidad:p.unidad,tipo:p.tipo,modoConsumo:p.modo_consumo,
          recetaPendiente,
          datosPrueba:p.created_by?.datosPrueba===true,
          permiteFaltante:true,
          precioVenta:Number(p.precio_venta),costoUnitario:Number(p.costo_unitario),stockMinimo:Number(p.stock_minimo),
          existencia,existenciaVenta:Math.floor(Math.max(0,existenciaVenta)*1000)/1000
        };
      })}});
  }catch(e){next(e);}
});

router.get('/ventas',async(req,res,next)=>{
  try{
    const sucursalId=String(req.query.sucursalId||req.perfil.sucursalId||'');
    if(!sucursalId||!canAccessSucursal(req.perfil,sucursalId))return res.status(403).json({ok:false,message:'Sucursal no autorizada'});
    const aperturaId=String(req.query.aperturaId||'');if(!aperturaId)return res.status(400).json({ok:false,message:'aperturaId requerido'});
    const {rows}=await pool.query(`SELECT v.*,u.username autorizado_por_nombre,COALESCE(json_agg(json_build_object('producto',i.producto_nombre,'cantidad',i.cantidad,'subtotal',i.subtotal))
      FILTER(WHERE i.id IS NOT NULL),'[]') items FROM pos_ventas v LEFT JOIN usuarios u ON u.uid=v.autorizado_por LEFT JOIN pos_venta_items i ON i.venta_id=v.id
      WHERE v.apertura_id=$1 AND v.sucursal_id=$2 AND ($3::boolean OR v.created_by=$4) GROUP BY v.id,u.username ORDER BY v.created_at DESC`,[aperturaId,sucursalId,['admin', 'superadmin'].includes(req.perfil.role),req.perfil.uid]);
    res.json({ok:true,data:rows.map(v=>({id:v.id,numero:Number(v.numero),estado:v.estado,total:Number(v.total),formaPago:v.forma_pago,
      cambio:Number(v.cambio),cliente:v.cliente,createdAt:v.created_at,autorizadoPor:v.autorizado_por_nombre||null,autorizacionMotivo:v.autorizacion_motivo||'',items:v.items}))});
  }catch(e){next(e);}
});

// Incidencias de ventas excepcionales: lectura y seguimiento por administración.
router.get('/incidencias',requireAdmin,async(req,res,next)=>{
  try{
    const sucursalId=String(req.query.sucursalId||req.perfil.alcance||'all');
    if(sucursalId!=='all'&&!canAccessSucursal(req.perfil,sucursalId))return res.status(403).json({ok:false,message:'Sucursal no autorizada'});
    const estado=String(req.query.estado||'Pendiente');
    if(!['Pendiente','En revisión','Resuelta','Abiertas','Todas'].includes(estado))return res.status(400).json({ok:false,message:'Estado inválido'});
    const {rows}=await pool.query(`SELECT i.id,i.venta_id,i.sucursal_id,s.nombre sucursal,i.cajero_uid,u.username cajero,
      v.numero venta_numero,v.total venta_total,v.autorizacion_motivo motivo,i.tipo,i.detalle,i.estado,i.created_at,i.resuelta_at,
      ru.username resuelta_por
      FROM pos_incidencias i JOIN sucursales s ON s.id=i.sucursal_id JOIN usuarios u ON u.uid=i.cajero_uid
      JOIN pos_ventas v ON v.id=i.venta_id LEFT JOIN usuarios ru ON ru.uid=i.resuelta_por
      WHERE ($1='all' OR i.sucursal_id=$1) AND ($2='Todas' OR ($2='Abiertas' AND i.estado<>'Resuelta') OR i.estado=$2)
      ORDER BY CASE i.estado WHEN 'Pendiente' THEN 0 WHEN 'En revisión' THEN 1 ELSE 2 END,i.created_at DESC LIMIT 200`,[sucursalId,estado]);
    res.json({ok:true,data:rows.map(x=>({id:x.id,ventaId:x.venta_id,sucursalId:x.sucursal_id,sucursal:x.sucursal,cajero:x.cajero,
      ventaNumero:Number(x.venta_numero),ventaTotal:Number(x.venta_total),motivo:x.motivo||'',tipo:x.tipo,detalle:x.detalle,estado:x.estado,
      createdAt:x.created_at,resueltaAt:x.resuelta_at,resueltaPor:x.resuelta_por||null}))});
  }catch(e){next(e);}
});

router.patch('/incidencias/:id',requireAdmin,async(req,res,next)=>{
  const estado=String(req.body?.estado||'');
  if(!['En revisión','Resuelta'].includes(estado))return res.status(400).json({ok:false,message:'Estado inválido'});
  try{
    const {rows:[i]}=await pool.query(`UPDATE pos_incidencias SET estado=$2,resuelta_por=CASE WHEN $2='Resuelta' THEN $3 ELSE NULL END,
      resuelta_at=CASE WHEN $2='Resuelta' THEN now() ELSE NULL END,updated_at=now() WHERE id=$1
      AND ($4::text='all' OR sucursal_id=$4) RETURNING id,estado`,[req.params.id,estado,req.perfil.uid,req.perfil.alcance||'all']);
    if(!i)return res.status(404).json({ok:false,message:'Incidencia no encontrada'});
    res.json({ok:true,data:i});
  }catch(e){next(e);}
});

router.post('/ventas/:id/anular',async(req,res,next)=>{
  if(req.perfil.role==='admin')return res.status(403).json({ok:false,message:'El cajero no puede anular ventas; solicita revisión administrativa'});
  const motivo=txt(req.body?.motivo,300);if(!motivo)return res.status(400).json({ok:false,message:'Indica el motivo de anulación'});
  try{
    const v=await withTx(async c=>{
      const {rows:[venta]}=await c.query('SELECT * FROM pos_ventas WHERE id=$1 FOR UPDATE',[req.params.id]);
      if(!venta)return null;if(venta.created_by!==req.perfil.uid||!canAccessSucursal(req.perfil,venta.sucursal_id))throw Object.assign(new Error('Sin acceso a esta venta'),{status:403});
      if(venta.cierre_id)throw Object.assign(new Error('El turno ya cerró. Solicita una corrección administrativa para anular esta venta.'),{status:409});
      if(venta.estado==='Anulada')return {id:venta.id,estado:venta.estado};
      const {rows:items}=await c.query('SELECT * FROM pos_venta_items WHERE venta_id=$1',[venta.id]);
      for(const it of items){const dev=Array.isArray(it.consumo_snapshot)&&it.consumo_snapshot.length
        ?it.consumo_snapshot.filter(x=>x.productoId&&Number(x.cantidad)>0):[{productoId:it.producto_id,cantidad:Number(it.cantidad),costo:Number(it.costo_unitario)}];
        for(const x of dev){await c.query(`INSERT INTO inventario_existencias(sucursal_id,producto_id,cantidad) VALUES($1,$2,$3)
          ON CONFLICT(sucursal_id,producto_id) DO UPDATE SET cantidad=inventario_existencias.cantidad+EXCLUDED.cantidad,updated_at=now()`,[venta.sucursal_id,x.productoId,x.cantidad]);
          await c.query(`INSERT INTO inventario_movimientos(sucursal_id,producto_id,tipo,cantidad,costo_unitario,referencia,observacion,actor_uid)
            VALUES($1,$2,'Devolucion',$3,$4,$5,$6,$7)`,[venta.sucursal_id,x.productoId,x.cantidad,x.costo||0,venta.id,motivo,req.perfil.uid]);}}
      await c.query("UPDATE pos_ventas SET estado='Anulada' WHERE id=$1",[venta.id]);
      return {id:venta.id,estado:'Anulada'};
    });if(!v)return res.status(404).json({ok:false,message:'Venta no encontrada'});res.json({ok:true,data:v});
  }catch(e){if(err(res,e))return;next(e);}
});

async function validarAutorizacion(c, datos, sucursalId, cajeroUid) {
  const username=String(datos?.usuario||'').trim().toLowerCase();
  const password=String(datos?.password||'');
  const motivo=txt(datos?.motivo,300);
  if(!username||!password)return {denegada:true};
  if(!motivo)return {denegada:true,sinMotivo:true};
  const intentos=intentosAutorizacion.get(String(cajeroUid));
  if(intentos&&intentos.n>=MAX_INTENTOS_AUTORIZACION&&Date.now()-intentos.desde<=VENTANA_AUTORIZACION_MS)return {denegada:true,bloqueada:true};
  const {rows:[u]}=await c.query(`SELECT uid,username,role,sucursal_id,disabled,password_hash,must_change_password,locked_until
    FROM usuarios WHERE lower(username)=$1 FOR UPDATE`,[username]);
  const passwordOk=await bcrypt.compare(password,u?.password_hash||DUMMY_HASH);
  if(u?.locked_until&&new Date(u.locked_until)>new Date())return {denegada:true,bloqueada:falloAutorizacion(cajeroUid)};
  const alcance=u?.sucursal_id||null;
  if(!u||!passwordOk||!['admin', 'superadmin'].includes(u.role)||u.disabled||u.must_change_password||(alcance&&alcance!==sucursalId))return {denegada:true,bloqueada:falloAutorizacion(cajeroUid)};
  intentosAutorizacion.delete(String(cajeroUid));
  return {usuario:u,motivo};
}

// Autorizar un producto o validar credenciales administrativas directamente desde Caja / POS
router.post('/autorizar',async(req,res,next)=>{
  if(req.perfil.role==='admin')return res.status(403).json({ok:false,message:'El POS está habilitado para cajeros'});
  const b=req.body||{};
  try{
    const result=await withTx(async c=>{
      const {rows:[a]}=await c.query(`SELECT * FROM aperturas WHERE usuario_uid=$1 AND estado='Abierto' FOR UPDATE`,[req.perfil.uid]);
      if(!a||!canAccessSucursal(req.perfil,a.sucursal_id))throw Object.assign(new Error('Abre tu caja antes de solicitar autorizaciones'),{status:409});
      const validacion=await validarAutorizacion(c,b.autorizacion||b,a.sucursal_id,req.perfil.uid);
      if(validacion.denegada)return {authorizationDenied:true,blocked:validacion.bloqueada,sinMotivo:validacion.sinMotivo};
      let productoActualizado=null;
      const precioVenta=Number(b.precioVenta);
      if(b.productoId&&b.guardarPrecioEnCatalogo&&Number.isFinite(precioVenta)&&precioVenta>0){
        const {rows:[p]}=await c.query(`UPDATE productos SET precio_venta=$2,updated_at=now() WHERE id=$1 AND activo RETURNING id,nombre,precio_venta`,[String(b.productoId),round(precioVenta)]);
        if(p)productoActualizado={id:p.id,nombre:p.nombre,precioVenta:Number(p.precio_venta)};
      }
      return {autorizadoPor:validacion.usuario.username,autorizadoUid:validacion.usuario.uid,motivo:validacion.motivo,productoActualizado};
    });
    if(result.authorizationDenied){
      const msg=result.sinMotivo?'Debes indicar el motivo de la autorización.':result.blocked?'La cuenta quedó bloqueada tras varios intentos. Contacta a administración.':'Credenciales de administración inválidas o sin permisos para esta sucursal.';
      return res.status(403).json({ok:false,code:'AUTORIZACION_RECHAZADA',message:msg});
    }
    res.json({ok:true,data:result});
  }catch(e){if(err(res,e))return;next(e);}
});

router.post('/ventas',async(req,res,next)=>{
  if(req.perfil.role==='admin')return res.status(403).json({ok:false,message:'El POS está habilitado para cajeros'});
  const b=req.body||{},items=Array.isArray(b.items)?b.items:[],metodo=String(b.formaPago||'');
  if(!items.length||items.length>100||!['Efectivo','Tarjeta','Transferencia','PedidosYa'].includes(metodo))return res.status(400).json({ok:false,message:'Carrito o forma de pago inválidos'});
  const op=String(b.operacionId||'');if(!/^[\w-]{8,80}$/.test(op))return res.status(400).json({ok:false,message:'Identificador de operación inválido'});
  try{
    const result=await withTx(async c=>{
      const {rows:[a]}=await c.query(`SELECT * FROM aperturas WHERE usuario_uid=$1 AND estado='Abierto' FOR UPDATE`,[req.perfil.uid]);
      if(!a||!canAccessSucursal(req.perfil,a.sucursal_id))throw Object.assign(new Error('Abre tu caja antes de registrar ventas'),{status:409});
      const {rows:[prev]}=await c.query('SELECT id,numero,total,forma_pago,cambio,autorizacion_motivo FROM pos_ventas WHERE apertura_id=$1 AND operacion_id=$2',[a.id,op]);
      if(prev){
        const {rows:pi}=await c.query(`SELECT i.producto_nombre producto,i.cantidad,i.subtotal,i.faltantes_snapshot,u.username autorizado_por
          FROM pos_venta_items i LEFT JOIN usuarios u ON u.uid=i.autorizado_por WHERE i.venta_id=$1 ORDER BY i.id`,[prev.id]);
        const faltantesPrevios=pi.flatMap(i=>(i.faltantes_snapshot||[]).map(x=>({...x,producto:i.producto})));
        return {...prev,repetida:true,items:pi,faltantes:faltantesPrevios,incidenciaGenerada:faltantesPrevios.length>0,autorizadoPor:pi.find(i=>i.autorizado_por)?.autorizado_por||null,autorizacionMotivo:prev.autorizacion_motivo||''};
      }
      if(await c.query('SELECT 1 FROM cierres WHERE apertura_id=$1',[a.id]).then(x=>x.rowCount))throw Object.assign(new Error('El turno está cerrando y ya no acepta ventas'),{status:409});
      const ids=[...new Set(items.map(i=>String(i.productoId||'')))];if(ids.some(x=>!x))throw Object.assign(new Error('Producto inválido'),{status:400});
      const {rows:ps}=await c.query(`SELECT p.*,COALESCE(e.cantidad,0) existencia FROM productos p LEFT JOIN inventario_existencias e ON e.producto_id=p.id AND e.sucursal_id=$1
        WHERE p.id=ANY($2::text[]) AND p.activo AND p.vendible ORDER BY p.id FOR UPDATE OF p`,[a.sucursal_id,ids]);
      if(ps.length!==ids.length)throw Object.assign(new Error('Uno o más productos ya no están disponibles'),{status:409});
      const {rowCount: conComplementos}=await c.query('SELECT 1 FROM producto_complementos WHERE producto_id=ANY($1::text[]) LIMIT 1',[ids]);
      if(conComplementos)throw Object.assign(new Error('Este pedido requiere seleccionar complementos en el POS MVC.'),{status:409});
      const cart=items.map(i=>{
        const p=ps.find(x=>x.id===String(i.productoId));
        const q=Number(i.cantidad);
        if(!Number.isFinite(q)||q<=0||Math.round(q*1000)!==q*1000)throw Object.assign(new Error('Cantidad inválida'),{status:400});
        const precioCatalogo=Number(p.precio_venta||0);
        const precioEnviado=Number(i.precioUnitario);
        const precioUnitario=precioCatalogo>0?precioCatalogo:(Number.isFinite(precioEnviado)&&precioEnviado>0?round(precioEnviado):0);
        if(precioUnitario<=0)throw Object.assign(new Error(`Indica un precio de venta válido para ${p.nombre}`),{status:400});
        const precioExcepcional=precioCatalogo<=0||(Number.isFinite(precioEnviado)&&precioEnviado>0&&round(precioEnviado)!==round(precioCatalogo));
        return {p,q,precioUnitario,precioCatalogo,precioExcepcional,guardarPrecioEnCatalogo:Boolean(i.guardarPrecioEnCatalogo),sub:round(precioUnitario*q)};
      });
      const {rows:recipes}=await c.query(`SELECT r.producto_id,r.activa,r.rendimiento,r.modo_consumo,i.producto_id ingrediente_id,i.cantidad,p.nombre ingrediente,p.unidad ingrediente_unidad,p.costo_unitario
        FROM recetas r LEFT JOIN receta_ingredientes i ON i.receta_id=r.id LEFT JOIN productos p ON p.id=i.producto_id WHERE r.producto_id=ANY($1::text[]) ORDER BY r.producto_id,i.producto_id`,[ids]);
      const recipeByProduct=new Map();
      for(const r of recipes){
        if(!recipeByProduct.has(r.producto_id))recipeByProduct.set(r.producto_id,{activa:Boolean(r.activa),rendimiento:Number(r.rendimiento||1),modo:r.modo_consumo,items:[]});
        if(r.ingrediente_id)recipeByProduct.get(r.producto_id).items.push(r);
      }
      const demands=new Map();
      for(const it of cart){
        const recipe=recipeByProduct.get(it.p.id);
        if(recipe?.activa&&recipe?.modo==='venta'&&recipe.items.length){
          for(const ing of recipe.items){
            const q=roundQty(it.q*Number(ing.cantidad)/recipe.rendimiento);
            demands.set(ing.ingrediente_id,roundQty((demands.get(ing.ingrediente_id)||0)+q));
          }
        } else if(it.p.tipo!=='Transformado'||(recipe?.activa&&recipe?.modo==='produccion')) {
          demands.set(it.p.id,roundQty((demands.get(it.p.id)||0)+it.q));
        }
      }
      const stockIds=[...demands.keys()];
      if(stockIds.length){
        await c.query(`INSERT INTO inventario_existencias(sucursal_id,producto_id,cantidad)
          SELECT $1,x.producto_id,0 FROM unnest($2::text[]) AS x(producto_id) ON CONFLICT(sucursal_id,producto_id) DO NOTHING`,[a.sucursal_id,stockIds]);
      }
      const {rows:stocks}=stockIds.length?await c.query(`SELECT producto_id,cantidad FROM inventario_existencias WHERE sucursal_id=$1 AND producto_id=ANY($2::text[]) ORDER BY producto_id FOR UPDATE`,[a.sucursal_id,stockIds]):{rows:[]};
      const remaining=new Map(stocks.map(s=>[s.producto_id,Number(s.cantidad)]));
      const plans=[];const faltantes=[];
      for(const it of cart){
        const recipe=recipeByProduct.get(it.p.id);
        const recetaVentaActiva=Boolean(recipe?.activa&&recipe.modo==='venta'&&recipe.items.length>0);
        const recetaIncompleta=it.p.tipo==='Transformado'&&(!recipe||!recipe.activa||!recipe.items.length);
        const usaReceta=recetaVentaActiva;
        const noDescontarPreparado=it.p.tipo==='Transformado'&&(!recipe||!recipe.activa||(recipe.modo==='venta'&&!recipe.items.length));
        const requiereInsumos=it.p.tipo==='Transformado'&&(!recipe||recipe.modo==='venta');
        const requeridos=usaReceta
          ?recipe.items.map(i=>({id:i.ingrediente_id,q:roundQty(it.q*Number(i.cantidad)/recipe.rendimiento),costo:Number(i.costo_unitario),nombre:i.ingrediente,unidad:i.ingrediente_unidad}))
          :(requiereInsumos||noDescontarPreparado)?[]:[{id:it.p.id,q:it.q,costo:Number(it.p.costo_unitario),nombre:it.p.nombre,unidad:it.p.unidad}];
        const consumos=[],faltantesItem=[];
        for(const need of requeridos){
          const disponible=roundQty(remaining.get(need.id)||0);const consumido=roundQty(Math.min(disponible,need.q));const faltante=roundQty(need.q-consumido);
          remaining.set(need.id,roundQty(disponible-consumido));
          if(consumido>0)consumos.push({id:need.id,q:consumido,costo:need.costo});
          if(faltante>0){
            const dato={insumoId:need.id,insumo:need.nombre,unidad:need.unidad,requerido:need.q,disponible,faltante,productoFaltante:!usaReceta,recetaIncompleta};
            faltantesItem.push(dato);faltantes.push({...dato,producto:it.p.nombre});
          }
        }
        if(recetaIncompleta){
          const dato={insumoId:it.p.id,insumo:!recipe?'Receta no configurada':'Receta pendiente de configurar',unidad:it.p.unidad,requerido:it.q,disponible:0,faltante:0,productoFaltante:true,recetaIncompleta:true};
          faltantesItem.push(dato);faltantes.push({...dato,producto:it.p.nombre});
        }
        if(it.precioExcepcional){
          const dato={insumoId:it.p.id,insumo:`Precio asignado en caja (Q ${it.precioUnitario.toFixed(2)})`,unidad:it.p.unidad,requerido:it.q,disponible:it.q,faltante:0,productoFaltante:true,precioExcepcional:true};
          faltantesItem.push(dato);faltantes.push({...dato,producto:it.p.nombre});
        }
        plans.push({item:it,recipe,consumos,faltantes:faltantesItem});
      }
      const requiereConfirmacionFisica=faltantes.some(f=>!f.precioExcepcional);
      if(requiereConfirmacionFisica&&b.confirmacionFisica!==true)return {confirmacionFisicaRequerida:true,faltantes};
      const autorizacionMotivo=faltantes.length?txt(b.motivoIncidencia||'Excepción operativa reportada al administrador',300):'';
      const total=round(cart.reduce((s,x)=>s+x.sub,0));if(total<=0)throw Object.assign(new Error('El total de la venta debe ser mayor que cero'),{status:400});
      const recibido=Number(b.recibido||0);if(!Number.isFinite(recibido)||recibido<0||(metodo==='Efectivo'&&recibido<total))throw Object.assign(new Error('El monto recibido no cubre la venta'),{status:400});
      const cambio=metodo==='Efectivo'?round(recibido-total):0;
      const {rows:[v]}=await c.query(`INSERT INTO pos_ventas(sucursal_id,apertura_id,subtotal,total,forma_pago,recibido,cambio,cliente,operacion_id,created_by,autorizado_por,autorizacion_motivo)
        VALUES($1,$2,$3,$3,$4,$5,$6,$7,$8,$9,NULL,$10) RETURNING *`,[a.sucursal_id,a.id,total,metodo,recibido,cambio,txt(b.cliente,160),op,req.perfil.uid,autorizacionMotivo]);
      for(const plan of plans){
        const it=plan.item;const costo=it.q?plan.consumos.reduce((s,x)=>s+x.q*x.costo,0)/it.q:0;
        const consumoSnapshot=plan.consumos.map(x=>({productoId:x.id,cantidad:x.q,costo:x.costo}));
        if(plan.faltantes.length&&!consumoSnapshot.length)consumoSnapshot.push({sinConsumo:true});
        await c.query(`INSERT INTO pos_venta_items(venta_id,producto_id,producto_nombre,cantidad,precio_unitario,costo_unitario,subtotal,consumo_snapshot,faltantes_snapshot,autorizado_por,autorizacion_motivo)
          VALUES($1,$2,$3,$4,$5,$6,$7,$8,$9,NULL,$10)`,[v.id,it.p.id,it.p.nombre,it.q,it.precioUnitario,costo,it.sub,JSON.stringify(consumoSnapshot),JSON.stringify(plan.faltantes),plan.faltantes.length?autorizacionMotivo:'']);
        for(const x of plan.consumos){
          await c.query('UPDATE inventario_existencias SET cantidad=GREATEST(0,cantidad-$3),updated_at=now() WHERE sucursal_id=$1 AND producto_id=$2',[a.sucursal_id,x.id,x.q]);
          const detalle=plan.faltantes.length?`Venta con incidencia (${autorizacionMotivo}): ${it.p.nombre}`:plan.recipe?.modo==='venta'?`Consumo receta: ${it.p.nombre}`:'';
          await c.query(`INSERT INTO inventario_movimientos(sucursal_id,producto_id,tipo,cantidad,costo_unitario,referencia,observacion,actor_uid) VALUES($1,$2,'Venta',$3,$4,$5,$6,$7)`,[a.sucursal_id,x.id,-x.q,x.costo,v.id,detalle,req.perfil.uid]);
        }
      }
      if(faltantes.length){
        const tipos=[...new Set(faltantes.map(f=>f.precioExcepcional?'Precio excepcional':f.recetaIncompleta?'Receta pendiente':'Inventario insuficiente'))];
        await c.query(`INSERT INTO pos_incidencias(venta_id,sucursal_id,cajero_uid,tipo,detalle)
          VALUES($1,$2,$3,$4,$5) ON CONFLICT(venta_id) DO NOTHING`,[v.id,a.sucursal_id,req.perfil.uid,tipos.join(', '),JSON.stringify(faltantes)]);
      }
      const {rows:vi}=await c.query('SELECT producto_nombre producto,cantidad,precio_unitario "precioUnitario",subtotal FROM pos_venta_items WHERE venta_id=$1 ORDER BY id',[v.id]);
      return {id:v.id,numero:Number(v.numero),total,formaPago:metodo,recibido,cambio,cliente:v.cliente,createdAt:v.created_at,items:vi,
        faltantes,incidenciaGenerada:faltantes.length>0,autorizacionMotivo};
    });
    if(result.confirmacionFisicaRequerida)return res.status(409).json({ok:false,code:'CONFIRMACION_FISICA_REQUERIDA',message:'Confirma que el producto se puede preparar o entregar con la existencia disponible.',faltantes:result.faltantes});
    res.status(201).json({ok:true,data:result});
  }catch(e){if(err(res,e))return;next(e);}
});

module.exports=router;
