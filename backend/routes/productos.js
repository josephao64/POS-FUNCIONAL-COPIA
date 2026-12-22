// Catálogo de productos de compra.
// El cajero solo busca (autocompletar); el administrador agrega productos al catálogo.
const router = require('express').Router();
const { randomUUID } = require('crypto');
const { pool, withTx } = require('../db/pool');
const { requireAuth, requireAdmin, canAccessSucursal } = require('../middleware/authz');

router.use(requireAuth);

const txt = (v, max = 200) => String(v ?? '').trim().slice(0, max);
const UNIDADES = ['Unidad', 'Libra', 'Kilogramo', 'Litro', 'Galón', 'Caja', 'Paquete', 'Docena', 'Otro', 'Por confirmar', 'unidad', 'oz', 'ml', 'g', 'cucharada', 'bolsa', 'bolsa 15 g', 'bolsas 15 g', 'porción', 'pizca'];
const TIPOS = ['Transformado', 'NoTransformado', 'Insumo'];
const mapProducto = (p) => ({ id: p.id, nombre: p.nombre, unidad: p.unidad, categoria: p.categoria, activo: p.activo,
  codigo: p.codigo || '', codigoBarras: p.codigo_barras || '', precioVenta: Number(p.precio_venta || 0), costoUnitario: Number(p.costo_unitario || 0),
  stockMinimo: Number(p.stock_minimo || 0), vendible: p.vendible !== false, tipo: p.tipo || 'NoTransformado',
  proveedorId: p.proveedor_id || null, proveedorNombre: p.proveedor_nombre || null,
  pendienteConfiguracion: String(p.codigo || '').startsWith('PEND-') && p.activo === false });

router.get('/categorias', requireAdmin, async (req,res,next)=>{
  try { const {rows}=await pool.query('SELECT id,nombre,activa,orden FROM categorias_productos WHERE activa ORDER BY orden,lower(nombre)');
    res.json({ok:true,data:rows});
  } catch(e){next(e);}
});
router.post('/categorias', requireAdmin, async(req,res,next)=>{
  try { const nombre=txt(req.body?.nombre,60);if(!nombre)return res.status(400).json({ok:false,message:'Indica el nombre de la categoría'});
    const {rows:[c]}=await pool.query(`INSERT INTO categorias_productos(nombre,orden) VALUES($1,COALESCE((SELECT MAX(orden)+1 FROM categorias_productos),0))
      ON CONFLICT (lower(btrim(nombre))) DO UPDATE SET activa=true RETURNING id,nombre,activa,orden`,[nombre]);res.status(201).json({ok:true,data:c});
  } catch(e){if(e.code==='23505')return res.status(409).json({ok:false,message:'Ya existe una categoría con ese nombre'});next(e);}
});
router.put('/categorias/:id', requireAdmin, async(req,res,next)=>{
  try { const nombre=txt(req.body?.nombre,60);if(!nombre)return res.status(400).json({ok:false,message:'Indica el nombre de la categoría'});
    const c=await withTx(async db=>{const {rows:[old]}=await db.query('SELECT nombre FROM categorias_productos WHERE id=$1 FOR UPDATE',[req.params.id]);if(!old)return null;
      const {rows:[updated]}=await db.query('UPDATE categorias_productos SET nombre=$2 WHERE id=$1 RETURNING id,nombre,activa,orden',[req.params.id,nombre]);await db.query('UPDATE productos SET categoria=$2,updated_at=now() WHERE lower(btrim(categoria))=lower(btrim($1))',[old.nombre,nombre]);return updated;});
    if(!c)return res.status(404).json({ok:false,message:'Categoría no encontrada'});res.json({ok:true,data:c});
  } catch(e){if(e.code==='23505')return res.status(409).json({ok:false,message:'Ya existe una categoría con ese nombre'});next(e);}
});
router.delete('/categorias/:id', requireAdmin, async(req,res,next)=>{
  try {const {rows:[c]}=await pool.query('UPDATE categorias_productos SET activa=false WHERE id=$1 RETURNING id,nombre',[req.params.id]);if(!c)return res.status(404).json({ok:false,message:'Categoría no encontrada'});res.json({ok:true,data:c});}
  catch(e){next(e);}
});

// Alta rápida durante un turno propio: producto activo, precio y existencia física confirmados.
router.post('/rapidos', async (req, res, next) => {
  try {
    if (req.perfil.role === 'admin') return res.status(403).json({ ok: false, message: 'El alta rápida se realiza desde el turno del cajero.' });
    const nombre = txt(req.body?.nombre, 200);
    const precio = Number(req.body?.precioVenta);
    const cantidad = Number(req.body?.cantidad);
    if (!nombre || !Number.isFinite(precio) || precio <= 0 || precio > 999999999999.99 ||
        !Number.isFinite(cantidad) || cantidad < 1 || cantidad > 1000000 || !Number.isInteger(cantidad) ||
        Math.abs(precio * 100 - Math.round(precio * 100)) > 0.0001) {
      return res.status(400).json({ ok: false, message: 'Indica nombre, precio mayor a cero (máximo dos decimales) y unidades disponibles enteras.' });
    }
    const producto = await withTx(async c => {
      const { rows: [a] } = await c.query("SELECT * FROM aperturas WHERE usuario_uid=$1 AND estado='Abierto' ORDER BY inicio_at DESC LIMIT 1 FOR UPDATE", [req.perfil.uid]);
      if (!a) throw Object.assign(new Error('Abre tu turno antes de agregar un producto rápido.'), { status: 409 });
      if (!canAccessSucursal(req.perfil, a.sucursal_id)) throw Object.assign(new Error('Sucursal no autorizada.'), { status: 403 });
      const { rows: [p] } = await c.query(`INSERT INTO productos
        (nombre,unidad,categoria,created_by,codigo,precio_venta,costo_unitario,stock_minimo,vendible,activo,tipo)
        VALUES($1,'Unidad','',$2,$3,$4,0,0,true,true,'NoTransformado') RETURNING *`,
      [nombre, { uid: req.perfil.uid, username: req.perfil.username, origen: 'alta-rapida-pos', sucursalId: a.sucursal_id },
        `RAP-${randomUUID()}`, precio]);
      await c.query('INSERT INTO inventario_existencias(sucursal_id,producto_id,cantidad) VALUES($1,$2,$3)', [a.sucursal_id,p.id,cantidad]);
      await c.query(`INSERT INTO inventario_movimientos(sucursal_id,producto_id,tipo,cantidad,referencia,observacion,actor_uid)
        VALUES($1,$2,'Apertura',$3,$4,'Existencia física registrada al agregar producto rápido en caja',$5)`, [a.sucursal_id,p.id,cantidad,a.id,req.perfil.uid]);
      return { ...mapProducto(p), existencia: cantidad, existenciaVenta: cantidad, recetaPendiente: false, permiteFaltante: true };
    });
    res.status(201).json({ ok: true, data: producto });
  } catch (e) {
    if (e.code === '23505') return res.status(409).json({ ok: false, message: 'Ese producto ya existe. Búscalo en el catálogo; no se modificó su precio ni su inventario.' });
    if (e.status) return res.status(e.status).json({ ok: false, message: e.message });
    next(e);
  }
});

// El cajero puede solicitar un producto que falta. Se crea inactivo y no vendible;
// administración debe completar unidad, categoría, precio y existencias antes de activarlo.
router.post('/solicitudes', async (req, res, next) => {
  try {
    const nombre = txt(req.body?.nombre, 200);
    if (!nombre) return res.status(400).json({ ok: false, message: 'Escribe el nombre del producto.' });
    const { rows: [existente] } = await pool.query('SELECT id,codigo FROM productos WHERE lower(btrim(nombre))=lower(btrim($1))', [nombre]);
    if (existente) {
      const pendiente = String(existente.codigo || '').startsWith('PEND-');
      return res.status(409).json({ ok: false, message: pendiente
        ? 'Ese producto ya está pendiente de configuración en administración.'
        : 'Ese producto ya está en el catálogo. Búscalo o pide a administración que lo active.' });
    }
    const codigo = `PEND-${randomUUID().slice(0, 8).toUpperCase()}`;
    const { rows: [p] } = await pool.query(`INSERT INTO productos
      (nombre,unidad,categoria,created_by,codigo,precio_venta,costo_unitario,stock_minimo,vendible,activo,tipo)
      VALUES($1,'Por confirmar','',$2,$3,0,0,0,false,false,'NoTransformado') RETURNING *`,
    [nombre, { uid: req.perfil.uid, username: req.perfil.username, origen: 'solicitud-cajero' }, codigo]);
    res.status(201).json({ ok: true, data: mapProducto(p), message: 'Solicitud enviada. Administración debe configurar el producto antes de venderlo.' });
  } catch (e) {
    if (e.code === '23505') return res.status(409).json({ ok: false, message: 'Ese producto ya está en el catálogo o tiene una solicitud pendiente.' });
    next(e);
  }
});

// Autocompletar (cajero y administrador): productos activos que coinciden con lo escrito.
router.get('/buscar', async (req, res, next) => {
  try {
    const q = txt(req.query.q, 60).toLowerCase();
    const { rows } = await pool.query(
      `SELECT p.*, pr.nombre AS proveedor_nombre
       FROM productos p
       LEFT JOIN proveedores pr ON pr.id = p.proveedor_id
       WHERE p.activo AND ($1='' OR lower(p.nombre) LIKE '%'||$1||'%')
       ORDER BY (lower(p.nombre) LIKE $1||'%') DESC, lower(p.nombre) LIMIT 30`,
      [q]
    );
    res.json({ ok: true, data: rows.map(mapProducto) });
  } catch (e) { next(e); }
});

// Catálogo para administración y POS. La existencia siempre se calcula en la sucursal autorizada.
router.get('/', async (req, res, next) => {
  try {
    const sucursalId = String(req.query.sucursalId || req.perfil.sucursalId || '');
    if (!sucursalId || !canAccessSucursal(req.perfil, sucursalId)) return res.status(403).json({ ok:false,message:'Sucursal no autorizada' });
    const { rows } = await pool.query(
      `SELECT p.*, pr.nombre AS proveedor_nombre, COALESCE(e.cantidad,0) AS existencia
       FROM productos p
       LEFT JOIN proveedores pr ON pr.id = p.proveedor_id
       LEFT JOIN inventario_existencias e ON e.producto_id=p.id AND e.sucursal_id=$1
       WHERE ($2::boolean OR p.activo) AND ($3='' OR lower(p.nombre) LIKE '%'||lower($3)||'%' OR p.codigo_barras ILIKE '%'||$3||'%')
       ORDER BY lower(p.nombre)`,
      [sucursalId, ['admin', 'superadmin'].includes(req.perfil.role), txt(req.query.q,80)]
    );
    res.json({ok:true,data:rows.map(p=>({...mapProducto(p),activo:p.activo,existencia:Number(p.existencia)}))});
  } catch(e){next(e);}
});

// Agregar al catálogo (administrador). Si viene compraItemId, liga solo ese detalle.
router.post('/', requireAdmin, async (req, res, next) => {
  try {
    const b = req.body || {};
    const nombre = txt(b.nombre, 200);
    if (!nombre) return res.status(400).json({ ok: false, message: 'Indica el nombre del producto' });
    const unidad = UNIDADES.includes(b.unidad) ? b.unidad : 'Unidad';
    const codigo=txt(b.codigo,60), codigoBarras=txt(b.codigoBarras,100);
    const precio=Number(b.precioVenta||0), costo=Number(b.costoUnitario||0), minimo=Number(b.stockMinimo||0);
    if (![precio,costo,minimo].every(Number.isFinite)||precio<0||costo<0||minimo<0) return res.status(400).json({ok:false,message:'Precio, costo o mínimo de inventario inválido'});
    const tipo=TIPOS.includes(b.tipo)?b.tipo:'NoTransformado';
    const vendible=b.vendible===undefined?tipo!=='Insumo':b.vendible===true;
    const activo=b.activo!==false;
    const proveedorId = b.proveedorId ? String(b.proveedorId) : null;
    const categoria=txt(b.categoria,80);
    if(categoria){const {rows:[cat]}=await pool.query('SELECT id FROM categorias_productos WHERE lower(btrim(nombre))=lower(btrim($1)) AND activa',[categoria]);if(!cat)return res.status(400).json({ok:false,message:'Selecciona una categoría activa del menú'});}
    const data = await withTx(async (c) => {
      const { rows: [p] } = await c.query(`INSERT INTO productos(nombre,unidad,categoria,created_by,codigo,codigo_barras,precio_venta,costo_unitario,stock_minimo,vendible,tipo,activo,proveedor_id)
        VALUES($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12,$13)
        ON CONFLICT (lower(btrim(nombre))) DO UPDATE SET activo=EXCLUDED.activo,unidad=EXCLUDED.unidad,categoria=EXCLUDED.categoria,
          codigo=EXCLUDED.codigo,codigo_barras=EXCLUDED.codigo_barras,precio_venta=EXCLUDED.precio_venta,costo_unitario=EXCLUDED.costo_unitario,
          stock_minimo=EXCLUDED.stock_minimo,vendible=EXCLUDED.vendible,tipo=EXCLUDED.tipo,proveedor_id=EXCLUDED.proveedor_id,updated_at=now() RETURNING *`,
        [nombre, unidad, categoria, { uid: req.perfil.uid, username: req.perfil.username },codigo,codigoBarras,precio,costo,minimo,vendible,tipo,activo,proveedorId]);
      let ligados = 0;
      if (b.compraItemId) {
        const { rows: [it] } = await c.query(`SELECT i.id, i.producto, k.sucursal_id FROM compra_items i JOIN compras k ON k.id=i.compra_id WHERE i.id=$1`, [b.compraItemId]);
        if (!it) throw Object.assign(new Error('Detalle de compra no encontrado'), { status: 404 });
        if (!canAccessSucursal(req.perfil, it.sucursal_id)) throw Object.assign(new Error('Sucursal no autorizada'), { status: 403 });
        ({ rowCount: ligados } = await c.query(`UPDATE compra_items SET producto_id=$2 WHERE id=$1 AND producto_id IS NULL`, [it.id, p.id]));
      }
      return { ...mapProducto(p), ligados };
    });
    res.status(201).json({ ok: true, data });
  } catch (e) {
    if (e.status) return res.status(e.status).json({ ok: false, message: e.message });
    if(e.code==='23505')return res.status(409).json({ok:false,message:'El nombre o código ya está asignado a otro producto'});
    next(e);
  }
});

router.put('/:id', requireAdmin, async (req,res,next)=>{
  try {
    const b=req.body||{}, nombre=txt(b.nombre,200), unidad=UNIDADES.includes(b.unidad)?b.unidad:'Unidad';
    const precio=Number(b.precioVenta||0),costo=Number(b.costoUnitario||0),minimo=Number(b.stockMinimo||0);
    if(!nombre||![precio,costo,minimo].every(Number.isFinite)||precio<0||costo<0||minimo<0)return res.status(400).json({ok:false,message:'Revisa nombre, precio, costo y mínimo'});
    const tipo=TIPOS.includes(b.tipo)?b.tipo:'NoTransformado';
    const proveedorId = b.proveedorId ? String(b.proveedorId) : null;
    const categoria=txt(b.categoria,80);
    if(categoria){const {rows:[cat]}=await pool.query('SELECT id FROM categorias_productos WHERE lower(btrim(nombre))=lower(btrim($1)) AND activa',[categoria]);if(!cat)return res.status(400).json({ok:false,message:'Selecciona una categoría activa del menú'});}
    const {rows:[p]}=await pool.query(`UPDATE productos SET nombre=$2,unidad=$3,categoria=$4,codigo=$5,codigo_barras=$6,
      precio_venta=$7,costo_unitario=$8,stock_minimo=$9,vendible=$10,activo=$11,tipo=$12,proveedor_id=$13,updated_at=now() WHERE id=$1 RETURNING *`,
      [req.params.id,nombre,unidad,categoria,txt(b.codigo,60),txt(b.codigoBarras,100),precio,costo,minimo,b.vendible!==false,b.activo!==false,tipo,proveedorId]);
    if(!p)return res.status(404).json({ok:false,message:'Producto no encontrado'});
    res.json({ok:true,data:mapProducto(p)});
  }catch(e){if(e.code==='23505')return res.status(409).json({ok:false,message:'El nombre o código ya está asignado a otro producto'});next(e);}
});

router.patch('/:id/menu',requireAdmin,async(req,res,next)=>{
  try {const categoria=txt(req.body?.categoria,80),vendible=req.body?.vendible===true;
    if(categoria){const {rows:[cat]}=await pool.query('SELECT id FROM categorias_productos WHERE lower(btrim(nombre))=lower(btrim($1)) AND activa',[categoria]);if(!cat)return res.status(400).json({ok:false,message:'La categoría no está activa'});}
    const {rows:[p]}=await pool.query('UPDATE productos SET categoria=$2,vendible=$3,updated_at=now() WHERE id=$1 RETURNING *',[req.params.id,categoria,vendible]);
    if(!p)return res.status(404).json({ok:false,message:'Producto no encontrado'});res.json({ok:true,data:mapProducto(p)});
  }catch(e){next(e);}
});

router.get('/compras-gastos/resumen', requireAdmin, async (req, res, next) => {
  try {
    const sucursalId = String(req.query.sucursalId || req.perfil.alcance || '');
    if (!sucursalId || !canAccessSucursal(req.perfil, sucursalId)) {
      return res.status(403).json({ ok: false, message: 'Sucursal no autorizada' });
    }

    const { rows: [r] } = await pool.query(
      `SELECT
        COALESCE((SELECT SUM(total) FROM compras WHERE sucursal_id=$1), 0) AS compras,
        (
          COALESCE((SELECT SUM(COALESCE((g->>'cantidad')::numeric,0)) FROM cierres c CROSS JOIN LATERAL jsonb_array_elements(CASE WHEN jsonb_typeof(c.gastos)='array' THEN c.gastos ELSE '[]'::jsonb END) g WHERE c.sucursal_id=$1 AND COALESCE(g->>'tipo','')<>'Pago a proveedor'), 0)
          +
          COALESCE((SELECT SUM(monto) FROM pagos_administrativos WHERE sucursal_id=$1), 0)
        ) AS gastos,
        (SELECT COUNT(*)::int FROM compras WHERE sucursal_id=$1) AS compras_count,
        (
          (SELECT COUNT(*)::int FROM cierres c CROSS JOIN LATERAL jsonb_array_elements(CASE WHEN jsonb_typeof(c.gastos)='array' THEN c.gastos ELSE '[]'::jsonb END) g WHERE c.sucursal_id=$1 AND COALESCE((g->>'cantidad')::numeric,0)>0 AND COALESCE(g->>'tipo','')<>'Pago a proveedor')
          +
          (SELECT COUNT(*)::int FROM pagos_administrativos WHERE sucursal_id=$1)
        ) AS gastos_count`,
      [sucursalId]
    );

    const { rows: movs } = await pool.query(
      `SELECT 'compra' AS tipo, fecha, proveedor_nombre AS concepto, total AS monto, documento, tipo AS tipo_compra, forma_pago
       FROM compras WHERE sucursal_id=$1 ORDER BY fecha DESC, created_at DESC LIMIT 100`,
      [sucursalId]
    );

    const { rows: gastos } = await pool.query(
      `SELECT * FROM (
         SELECT c.fecha, c.sucursal_id, g->>'tipo' AS tipo, g->>'beneficiario' AS beneficiario,
                g->>'descripcion' AS descripcion, COALESCE((g->>'cantidad')::numeric,0) AS monto,
                'Turno de caja' AS origen, c.created_at
         FROM cierres c CROSS JOIN LATERAL jsonb_array_elements(CASE WHEN jsonb_typeof(c.gastos)='array' THEN c.gastos ELSE '[]'::jsonb END) g
         WHERE c.sucursal_id=$1 AND COALESCE((g->>'cantidad')::numeric,0)>0 AND COALESCE(g->>'tipo','')<>'Pago a proveedor'
         UNION ALL
         SELECT p.fecha, p.sucursal_id, p.tipo, p.beneficiario, p.descripcion, p.monto,
                'Administrativo' AS origen, p.created_at
         FROM pagos_administrativos p
         WHERE p.sucursal_id=$1
       ) sub ORDER BY fecha DESC, created_at DESC LIMIT 100`,
      [sucursalId]
    );

    res.json({
      ok: true,
      data: {
        compras: Number(r.compras),
        gastos: Number(r.gastos),
        comprasCount: r.compras_count,
        gastosCount: r.gastos_count,
        movimientos: movs,
        gastosRecientes: gastos,
      },
    });
  } catch (e) {
    next(e);
  }
});

// Registrar compra administrativa (sin requerir caja abierta de turno)
router.post('/compras', requireAdmin, async (req, res, next) => {
  try {
    const b = req.body || {};
    const sucursalId = String(b.sucursalId || '');
    if (!sucursalId || !canAccessSucursal(req.perfil, sucursalId)) {
      return res.status(403).json({ ok: false, message: 'Sucursal no autorizada' });
    }
    const fecha = String(b.fecha || '').slice(0, 10);
    if (!/^\d{4}-\d{2}-\d{2}$/.test(fecha) || !Number.isFinite(Date.parse(fecha))) {
      return res.status(400).json({ ok: false, message: 'Fecha inválida' });
    }
    const proveedorNombre = String(b.proveedorNombre || '').trim().slice(0, 200);
    if (!proveedorNombre) {
      return res.status(400).json({ ok: false, message: 'El nombre del proveedor es obligatorio' });
    }
    const tipo = b.tipo === 'Crédito' ? 'Crédito' : 'Contado';
    const formaPago = tipo === 'Contado' ? String(b.formaPago || 'Efectivo') : null;
    if (tipo === 'Contado' && !['Efectivo', 'Depósito', 'Transferencia', 'Tarjeta', 'Cheque'].includes(formaPago)) {
      return res.status(400).json({ ok: false, message: 'Forma de pago inválida' });
    }
    const documento = String(b.documento || '').trim().slice(0, 100);
    const observaciones = String(b.observaciones || '').trim().slice(0, 1000);
    const archivoUrl = String(b.archivoUrl || '').trim();
    const items = Array.isArray(b.items) ? b.items : [];
    if (!items.length) {
      return res.status(400).json({ ok: false, message: 'Agrega al menos un producto a la compra' });
    }

    let totalCalculado = 0;
    const itemsValidados = [];
    for (const it of items) {
      const prodNombre = String(it.producto || '').trim().slice(0, 200);
      const cantidad = Number(it.cantidad);
      const precioUnitario = Number(it.precioUnitario);
      if (!prodNombre || !Number.isFinite(cantidad) || cantidad <= 0 || !Number.isFinite(precioUnitario) || precioUnitario < 0) {
        return res.status(400).json({ ok: false, message: 'Producto inválido: revisa nombre, cantidad y costo.' });
      }
      const subtotal = Math.round(cantidad * precioUnitario * 100) / 100;
      totalCalculado += subtotal;
      itemsValidados.push({
        producto: prodNombre,
        productoId: it.productoId || null,
        cantidad,
        precioUnitario,
        subtotal,
      });
    }
    totalCalculado = Math.round(totalCalculado * 100) / 100;
    if (totalCalculado <= 0) {
      return res.status(400).json({ ok: false, message: 'El total de la compra debe ser mayor a 0' });
    }

    const result = await withTx(async (c) => {
      let prov = null;
      if (b.proveedorId) {
        const { rows: [p] } = await c.query('SELECT id, nombre, dias_credito, activo FROM proveedores WHERE id=$1', [b.proveedorId]);
        if (!p || !p.activo) throw Object.assign(new Error('El proveedor seleccionado ya no está activo. Actualiza la lista y vuelve a intentarlo.'), { status: 400 });
        prov = p;
      }
      const nombreFinal = prov ? prov.nombre : proveedorNombre;

      let cuentaId = null;
      if (tipo === 'Crédito') {
        const diasCredito = prov ? Number(prov.dias_credito || 0) : Number(b.diasCredito || 30);
        let vencimiento = null;
        if (diasCredito > 0) {
          const d = new Date(fecha + 'T12:00:00Z');
          d.setDate(d.getDate() + diasCredito);
          vencimiento = d.toISOString().slice(0, 10);
        }
        const { rows: [{ id }] } = await c.query(
          `INSERT INTO cuentas_por_pagar(sucursal_id, proveedor, proveedor_id, tipo, referencia, fecha, vencimiento, vencimiento_manual, total, created_by)
           VALUES($1, $2, $3, 'compra_credito', $4, $5, $6, false, $7, $8) RETURNING id`,
          [sucursalId, nombreFinal, prov?.id || null, documento, fecha, vencimiento, totalCalculado, req.perfil.uid]
        );
        cuentaId = id;
      }

      const { rows: [{ id: compraId }] } = await c.query(
        `INSERT INTO compras(sucursal_id, apertura_id, cierre_id, proveedor_id, proveedor_nombre, documento, fecha, tipo, forma_pago, observaciones, total, pago_id, cuenta_por_pagar_id, created_by, archivo_url)
         VALUES($1, NULL, NULL, $2, $3, $4, $5, $6, $7, $8, $9, NULL, $10, $11, $12) RETURNING id`,
        [sucursalId, prov?.id || null, nombreFinal, documento, fecha, tipo, formaPago, observaciones, totalCalculado, cuentaId, req.perfil.uid, archivoUrl]
      );

      for (const it of itemsValidados) {
        let finalProductoId = it.productoId;
        let productoFinal = it.producto;
        if (finalProductoId) {
          const { rows: [productoCatalogo] } = await c.query(
            `SELECT id, nombre FROM productos WHERE id=$1 AND activo=true AND tipo IN ('Insumo','NoTransformado')`,
            [finalProductoId]
          );
          if (!productoCatalogo) throw Object.assign(new Error(`El producto "${it.producto}" no está activo o no se puede comprar.`), { status: 400 });
          productoFinal = productoCatalogo.nombre;
        }
        if (!finalProductoId) {
          const { rows: [prodMatch] } = await c.query(
            `SELECT id, nombre FROM productos WHERE lower(btrim(nombre)) = lower(btrim($1)) AND activo = true AND tipo IN ('Insumo','NoTransformado') LIMIT 1`,
            [it.producto]
          );
          if (prodMatch) {
            finalProductoId = prodMatch.id;
            productoFinal = prodMatch.nombre;
          }
        }

        const { rows: [item] } = await c.query(
          `INSERT INTO compra_items(compra_id, producto, cantidad, precio_unitario, subtotal, producto_id)
           VALUES($1, $2, $3, $4, $5, $6) RETURNING id, producto_id`,
          [compraId, productoFinal, it.cantidad, it.precioUnitario, it.subtotal, finalProductoId || null]
        );

        if (item.producto_id) {
          await c.query(
            `INSERT INTO inventario_existencias(sucursal_id, producto_id, cantidad)
             VALUES($1, $2, $3)
             ON CONFLICT(sucursal_id, producto_id)
             DO UPDATE SET cantidad = inventario_existencias.cantidad + EXCLUDED.cantidad, updated_at = now()`,
            [sucursalId, item.producto_id, it.cantidad]
          );
          await c.query(
            `INSERT INTO inventario_movimientos(sucursal_id, producto_id, tipo, cantidad, costo_unitario, referencia, observacion, actor_uid, origen_item_id)
             VALUES($1, $2, 'Compra', $3, $4, $5, $6, $7, $8)`,
            [sucursalId, item.producto_id, it.cantidad, it.precioUnitario, compraId, documento || 'Compra administrativa', req.perfil.uid, item.id]
          );
          await c.query('UPDATE compra_items SET inventario_aplicado = true WHERE id = $1', [item.id]);
          await c.query('UPDATE productos SET costo_unitario = $2, updated_at = now() WHERE id = $1', [item.producto_id, it.precioUnitario]);
          if (prov?.id) {
            await c.query('UPDATE productos SET proveedor_id = $1 WHERE id = $2 AND proveedor_id IS NULL', [prov.id, item.producto_id]);
          }
        }
      }

      return { id: compraId, total: totalCalculado };
    });

    res.status(201).json({ ok: true, data: result });
  } catch (e) {
    next(e);
  }
});

router.get('/inventario/movimientos',requireAdmin,async(req,res,next)=>{
  try{
    const sucursalId=String(req.query.sucursalId||req.perfil.alcance||'');
    if(!sucursalId||!canAccessSucursal(req.perfil,sucursalId))return res.status(403).json({ok:false,message:'Sucursal no autorizada'});
    const {rows}=await pool.query(`SELECT m.*,p.nombre AS producto FROM inventario_movimientos m JOIN productos p ON p.id=m.producto_id
      WHERE m.sucursal_id=$1 ORDER BY m.created_at DESC LIMIT 250`,[sucursalId]);
    res.json({ok:true,data:rows.map(m=>({id:m.id,productoId:m.producto_id,producto:m.producto,tipo:m.tipo,cantidad:Number(m.cantidad),
      costoUnitario:Number(m.costo_unitario),referencia:m.referencia,observacion:m.observacion,createdAt:m.created_at}))});
  }catch(e){next(e);}
});

router.post('/inventario/ajuste',requireAdmin,async(req,res,next)=>{
  try{
    const b=req.body||{},cantidad=Number(b.cantidad),costo=Number(b.costoUnitario||0),motivo=txt(b.observacion,300),sucursalId=String(b.sucursalId||'');
    if(!sucursalId||!canAccessSucursal(req.perfil,sucursalId))return res.status(403).json({ok:false,message:'Sucursal no autorizada'});
    if(!b.productoId||!Number.isFinite(cantidad)||!cantidad||!Number.isFinite(costo)||costo<0||!motivo)return res.status(400).json({ok:false,message:'Producto, cantidad distinta de cero, costo válido y motivo son obligatorios'});
    const mov=await withTx(async c=>{
      const {rows:[p]}=await c.query('SELECT id FROM productos WHERE id=$1 AND activo FOR UPDATE',[b.productoId]);if(!p)throw Object.assign(new Error('Producto no encontrado'),{status:404});
      const {rows:[e]}=await c.query(`INSERT INTO inventario_existencias(sucursal_id,producto_id,cantidad) VALUES($1,$2,0)
        ON CONFLICT(sucursal_id,producto_id) DO UPDATE SET updated_at=now() RETURNING cantidad`,[sucursalId,p.id]);
      if(Number(e.cantidad)+cantidad<0)throw Object.assign(new Error('El ajuste dejaría inventario negativo'),{status:400});
      await c.query('UPDATE inventario_existencias SET cantidad=cantidad+$3,updated_at=now() WHERE sucursal_id=$1 AND producto_id=$2',[sucursalId,p.id,cantidad]);
      const {rows:[m]}=await c.query(`INSERT INTO inventario_movimientos(sucursal_id,producto_id,tipo,cantidad,costo_unitario,observacion,actor_uid)
        VALUES($1,$2,'Ajuste',$3,$4,$5,$6) RETURNING id`,[sucursalId,p.id,cantidad,costo,motivo,req.perfil.uid]);return m;
    });res.status(201).json({ok:true,data:mov});
  }catch(e){if(e.status)return res.status(e.status).json({ok:false,message:e.message});next(e);}
});

// Vincular un detalle no catalogado con un producto existente, sin crear duplicados.
router.post('/vincular', requireAdmin, async (req, res, next) => {
  try {
    const { compraItemId, productoId } = req.body || {};
    if (!compraItemId || !productoId) return res.status(400).json({ ok: false, message: 'Indica el detalle y producto' });
    const { rows: [item] } = await pool.query(`SELECT i.id, i.producto_id, k.sucursal_id FROM compra_items i
      JOIN compras k ON k.id=i.compra_id WHERE i.id=$1`, [compraItemId]);
    if (!item) return res.status(404).json({ ok: false, message: 'Detalle de compra no encontrado' });
    if (!canAccessSucursal(req.perfil, item.sucursal_id)) return res.status(403).json({ ok: false, message: 'Sucursal no autorizada' });
    if (item.producto_id) return res.status(409).json({ ok: false, message: 'Este detalle ya tiene un producto vinculado' });
    const { rows: [p] } = await pool.query('SELECT * FROM productos WHERE id=$1 AND activo', [productoId]);
    if (!p) return res.status(404).json({ ok: false, message: 'Producto no encontrado' });
    const { rowCount } = await pool.query('UPDATE compra_items SET producto_id=$2 WHERE id=$1 AND producto_id IS NULL', [compraItemId, productoId]);
    if (!rowCount) return res.status(409).json({ ok: false, message: 'Este detalle ya fue vinculado' });
    res.json({ ok: true, data: mapProducto(p) });
  } catch (e) { next(e); }
});

module.exports = { router, UNIDADES };
