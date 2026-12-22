// Pobla una sucursal aislada con datos identificables de prueba para la app local.
// Ejecutar desde la raíz: node backend/scripts/seed-sistema-pruebas.js
const fs = require('node:fs');
const path = require('node:path');
const { Client } = require('../node_modules/pg');
const bcrypt = require('../node_modules/bcryptjs');

const root = path.resolve(__dirname, '../..');
const envText = fs.readFileSync(path.join(root, '.env'), 'utf8');
const env = Object.fromEntries(envText.split(/\r?\n/).filter(x => x && !x.trimStart().startsWith('#')).map(line => {
  const i = line.indexOf('=');
  return i < 0 ? [line, ''] : [line.slice(0, i).trim(), line.slice(i + 1).trim().replace(/^['"]|['"]$/g, '')];
}));
if (!env.DB_PASSWORD) throw new Error('Falta DB_PASSWORD en .env.');

const db = new Client({ host: '127.0.0.1', port: 5432, database: 'taqueria', user: 'taqueria', password: env.DB_PASSWORD });
const ids = {
  branch: 'demo-pruebas-20261105', admin: 'demo-admin-pruebas', cashier: 'demo-cajero-pruebas',
  vendor: 'demo-proveedor-20261105', category: 'demo-categoria-20261105', item: 'demo-producto-20261105',
  ingredient: 'demo-insumo-20261105', prepared: 'demo-preparado-20261105', recipe: 'demo-receta-20261105',
  debt: 'demo-deuda-20261105', purchase: 'demo-compra-20261105', bank: 'demo-banco-20261105',
  opening: 'demo-apertura-20261105', sale: 'demo-venta-20261105', deposit: 'demo-deposito-20261105',
  closedOpening: 'demo-apertura-cerrada-20261105', close: 'demo-cierre-20261105',
  liquidation: 'demo-liquidacion-20261105', task: 'demo-tarea-20261105',
};
const adminPassword = 'Pruebas.Admin.2026!';
const cashierPassword = 'Pruebas.Caja.2026!';

async function main() {
  await db.connect();
  const identity = await db.query('SELECT current_database() AS db');
  if (identity.rows[0].db !== 'taqueria')
    throw new Error('Carga cancelada: solo se permite la base local taqueria.');
  if ((await db.query('SELECT 1 FROM sucursales WHERE id=$1', [ids.branch])).rowCount)
    throw new Error('La sucursal de prueba ya existe; no se volvió a insertar nada.');

  const adminHash = await bcrypt.hash(adminPassword, 10);
  const cashierHash = await bcrypt.hash(cashierPassword, 10);
  await db.query('BEGIN');
  try {
    const now = new Date();
    const branchDate = await db.query("SELECT (now() AT TIME ZONE 'America/Guatemala')::date AS today, ((now() AT TIME ZONE 'America/Guatemala')::date - 1) AS yesterday");
    const { today, yesterday } = branchDate.rows[0];
    const shift = await db.query("SELECT id FROM turnos WHERE activo ORDER BY orden LIMIT 1");
    if (!shift.rowCount) throw new Error('No hay turnos activos para preparar las pruebas.');
    const shiftId = shift.rows[0].id;

    await db.query(`INSERT INTO sucursales(id,nombre,empresa,ubicacion,logo_url,activo,extras,modalidad_caja)
      VALUES($1,'Sucursal de Pruebas','Datos ficticios','Local de pruebas','',true,'{}'::jsonb,'turnos')`, [ids.branch]);
    await db.query(`INSERT INTO usuarios(uid,username,role,sucursal_id,disabled,password_hash,password_changed_at,must_change_password)
      VALUES($1,'admin-pruebas','admin',$3,false,$4,now(),false),($2,'cajero-pruebas','viewer',$3,false,$5,now(),false)`,
      [ids.admin, ids.cashier, ids.branch, adminHash, cashierHash]);
    await db.query(`INSERT INTO proveedores(id,nombre,nombre_comercial,nit,telefono,contacto,direccion,observaciones,dias_credito,activo,created_by)
      VALUES($1,'PRUEBA · Distribuidora Demo','Distribuidora Demo','CF','5555-0101','Contacto de prueba','Sucursal de Pruebas','Registro ficticio para QA',15,true,$2)`, [ids.vendor, ids.admin]);
    await db.query(`INSERT INTO categorias_productos(id,nombre,activa,orden) VALUES($1,'PRUEBA · Catálogo',true,999)`, [ids.category]);
    await db.query(`INSERT INTO productos(id,nombre,unidad,categoria,activo,codigo,codigo_barras,precio_venta,costo_unitario,stock_minimo,vendible,tipo,proveedor_id,created_by,updated_at)
      VALUES
      ($1,'PRUEBA · Gaseosa lata','Unidad','PRUEBA · Catálogo',true,'DEMO-001','DEMO-001',5.00,4.00,3,true,'NoTransformado',$4,$5,now()),
      ($2,'PRUEBA · Limón','Unidad','PRUEBA · Catálogo',true,'DEMO-002','DEMO-002',0,1.00,2,false,'Insumo',$4,$5,now()),
      ($3,'PRUEBA · Limonada preparada','Vaso','PRUEBA · Catálogo',true,'DEMO-003','DEMO-003',12.00,3.00,2,true,'Transformado',$4,$5,now())`,
      [ids.item, ids.ingredient, ids.prepared, ids.vendor, JSON.stringify({uid: ids.admin, username: 'admin-pruebas', datosPrueba: true, datosPruebaId: 'demo-full-20261105'})]);
    await db.query(`INSERT INTO inventario_existencias(sucursal_id,producto_id,cantidad,updated_at) VALUES
      ($1,$2,23,now()),($1,$3,40,now()),($1,$4,8,now())`, [ids.branch, ids.item, ids.ingredient, ids.prepared]);
    await db.query(`INSERT INTO inventario_movimientos(id,sucursal_id,producto_id,tipo,cantidad,costo_unitario,referencia,observacion,actor_uid,created_at) VALUES
      ('demo-mov-apertura-20261105',$1,$2,'Apertura',15,4,'DEMO-APERTURA','PRUEBA · stock inicial ficticio', $3,now()),
      ('demo-mov-compra-20261105',$1,$2,'Compra',10,4,'DEMO-FACT-001','PRUEBA · entrada por compra ficticia',$3,now()),
      ('demo-mov-venta-20261105',$1,$2,'Venta',-2,4,'demo-venta-20261105','PRUEBA · salida por venta ficticia',$4,now()),
      ('demo-mov-insumo-20261105',$1,$5,'Apertura',40,1,'DEMO-APERTURA','PRUEBA · stock inicial ficticio',$3,now())`,
      [ids.branch, ids.item, ids.admin, ids.cashier, ids.ingredient]);
    await db.query(`INSERT INTO recetas(id,producto_id,rendimiento,modo_consumo,activa,version,pendientes,updated_at)
      VALUES($1,$2,1,'produccion',true,1,'[]'::jsonb,now())`, [ids.recipe, ids.prepared]);
    await db.query('INSERT INTO receta_ingredientes(receta_id,producto_id,cantidad) VALUES($1,$2,2)', [ids.recipe, ids.ingredient]);
    await db.query(`INSERT INTO ordenes_produccion(id,sucursal_id,receta_id,producto_id,cantidad_planeada,estado,receta_snapshot,observacion,created_by,created_at)
      VALUES('demo-produccion-20261105',$1,$2,$3,5,'Pendiente','{"version":1,"rendimiento":1,"ingredientes":[{"productoId":"demo-insumo-20261105","nombre":"PRUEBA · Limón","cantidad":2}]}'::jsonb,'PRUEBA · orden ficticia',$4,now())`,
      [ids.branch, ids.recipe, ids.prepared, ids.admin]);
    await db.query(`INSERT INTO cuentas_por_pagar(id,sucursal_id,proveedor,proveedor_id,tipo,referencia,fecha,vencimiento,total,pagado,created_by,updated_at)
      VALUES($1,$2,'PRUEBA · Distribuidora Demo',$3,'compra_credito','DEMO-FACT-001',$4::date,$4::date+15,40,10,$5,now())`, [ids.debt, ids.branch, ids.vendor, today, ids.admin]);
    await db.query(`INSERT INTO compras(id,sucursal_id,proveedor_id,proveedor_nombre,documento,fecha,tipo,forma_pago,observaciones,total,cuenta_por_pagar_id,created_by,archivo_url)
      VALUES($1,$2,$3,'PRUEBA · Distribuidora Demo','DEMO-FACT-001',$4,'Crédito',NULL,'PRUEBA · compra ficticia',40,$5,$6,'')`,
      [ids.purchase, ids.branch, ids.vendor, today, ids.debt, ids.admin]);
    await db.query(`INSERT INTO compra_items(compra_id,producto,cantidad,precio_unitario,subtotal,producto_id,inventario_aplicado)
      VALUES($1,'PRUEBA · Gaseosa lata',10,4,40,$2,true)`, [ids.purchase, ids.item]);

    await db.query(`INSERT INTO cuentas_bancarias(id,banco,numero,titular,activo,created_by,nombre,tipo_cuenta,saldo_inicial,updated_at)
      VALUES($1,'Banco de Pruebas','0000-TEST','Sucursal de Pruebas',true,$2,'Cuenta Demo','Monetaria',500,now())`,
      [ids.bank, JSON.stringify({uid: ids.admin, username: 'admin-pruebas'})]);
    await db.query('INSERT INTO cuenta_bancaria_sucursales(cuenta_id,sucursal_id) VALUES($1,$2)', [ids.bank, ids.branch]);
    await db.query(`INSERT INTO movimientos_bancarios(id,cuenta_id,fecha,naturaleza,tipo,descripcion,monto,referencia,sucursal_id,origen,estado,created_by)
      VALUES('demo-mov-banco-20261105',$1,$2,'entrada','otro_ingreso','PRUEBA · abono inicial',250,'DEMO-BANCO-001',$3,'manual','Registrado',$4)`,
      [ids.bank, today, ids.branch, JSON.stringify({uid: ids.admin, username: 'admin-pruebas'})]);
    await db.query(`INSERT INTO tipos_gasto(id,nombre,activo) VALUES('demo-tipo-gasto-20261105','PRUEBA · Mantenimiento',true)`);
    await db.query(`INSERT INTO beneficiarios_gasto(id,nombre,activo) VALUES('demo-beneficiario-20261105','Proveedor de prueba',true)`);
    await db.query(`INSERT INTO pagos_administrativos(id,fecha,sucursal_id,tipo,beneficiario,descripcion,monto,forma_pago,pagado_por,referencia,observacion,created_by)
      VALUES('demo-gasto-20261105',$1,$2,'PRUEBA · Mantenimiento','Proveedor de prueba','PRUEBA · gasto ficticio de mantenimiento',18,'Transferencia','Propietaria','DEMO-GASTO-001','Registro de prueba',$3)`, [today, ids.branch, ids.admin]);
    await db.query(`INSERT INTO pagos_administrativos(id,fecha,sucursal_id,tipo,beneficiario,descripcion,monto,forma_pago,pagado_por,referencia,observacion,cuenta_por_pagar_id,cuenta_bancaria_id,created_by)
      VALUES('demo-pago-proveedor-20261105',$1,$2,'Pago a proveedor','PRUEBA · Distribuidora Demo','PRUEBA · abono parcial a factura demo',10,'Transferencia','Cuenta bancaria del negocio','DEMO-PAGO-001','Registro de prueba',$3,$4,$5)`,
      [today, ids.branch, ids.debt, ids.bank, ids.admin]);
    await db.query(`INSERT INTO movimientos_bancarios(id,cuenta_id,fecha,naturaleza,tipo,descripcion,monto,referencia,sucursal_id,origen,origen_id,estado,created_by)
      VALUES('demo-mov-pago-banco-20261105',$1,$2,'salida','pago_proveedor','PRUEBA · abono a proveedor',10,'DEMO-PAGO-001',$3,'pago','demo-pago-proveedor-20261105','Registrado',$4)`,
      [ids.bank, today, ids.branch, JSON.stringify({uid: ids.admin, username: 'admin-pruebas'})]);

    await db.query(`INSERT INTO aperturas(id,fecha,sucursal_id,turno_id,usuario_uid,username,efectivo_inicial,estado,created_at,updated_at)
      VALUES($1,$2,$3,$4,$5,'cajero-pruebas',100,'Abierto',now(),now())`, [ids.opening, today, ids.branch, shiftId, ids.cashier]);
    const number = await db.query('SELECT COALESCE(MAX(numero),0)+1 AS n FROM pos_ventas');
    await db.query(`INSERT INTO pos_ventas(id,sucursal_id,apertura_id,numero,estado,subtotal,total,forma_pago,recibido,cambio,cliente,operacion_id,created_by,created_at)
      VALUES($1,$2,$3,$4,'Completada',10,10,'Efectivo',10,0,'Cliente de prueba','e3d7ce59-3d2a-43ee-945c-00de55536025',$5,now())`,
      [ids.sale, ids.branch, ids.opening, number.rows[0].n, ids.cashier]);
    await db.query(`INSERT INTO pos_venta_items(venta_id,producto_id,producto_nombre,cantidad,precio_unitario,costo_unitario,subtotal,consumo_snapshot,faltantes_snapshot)
      VALUES($1,$2,'PRUEBA · Gaseosa lata',2,5,4,10,'[]'::jsonb,'[]'::jsonb)`, [ids.sale, ids.item]);
    await db.query(`INSERT INTO depositos(id,sucursal_id,apertura_id,fecha_at,monto,usuario_uid,username,referencia,observacion,estado,created_at,updated_at,cuenta_bancaria_id)
      VALUES($1,$2,$3,now(),25,$4,'cajero-pruebas','DEMO-DEP-001','PRUEBA · depósito ficticio', 'Registrado',now(),now(),$5)`,
      [ids.deposit, ids.branch, ids.opening, ids.cashier, ids.bank]);
    await db.query(`INSERT INTO movimientos_bancarios(id,cuenta_id,fecha,naturaleza,tipo,descripcion,monto,referencia,sucursal_id,origen,origen_id,estado,created_by)
      VALUES('demo-mov-deposito-20261105',$1,$2,'entrada','deposito_manual','PRUEBA · depósito de caja demo',25,'DEMO-DEP-001',$3,'deposito',$4,'Registrado',$5)`,
      [ids.bank, today, ids.branch, ids.deposit, JSON.stringify({uid: ids.cashier, username: 'cajero-pruebas'})]);

    await db.query(`INSERT INTO cierres(id,fecha,sucursal_id,username,created_by,arqueo,cierre,gastos,comentario,categorias,extras,totales,total_general,turno_id,usuario_uid,inicio_at,cierre_at,estado,apertura_id)
      VALUES($1,$2,$3,'cajero-pruebas',$4,'[]'::jsonb,'[]'::jsonb,'[]'::jsonb,'PRUEBA · cierre ficticio para liquidaciones','[]'::jsonb,'{}'::jsonb,
        '{"efectivoContado":100,"efectivoLiquidar":100,"efectivoEsperado":100,"ventasEfectivo":100}'::jsonb,100,$5,$6,now()-interval '2 hours',now()-interval '1 hour','Cerrado',NULL)`,
      [ids.close, yesterday, ids.branch, JSON.stringify({uid: ids.cashier, username: 'cajero-pruebas'}), shiftId, ids.cashier]);
    await db.query(`INSERT INTO aperturas(id,fecha,sucursal_id,turno_id,usuario_uid,username,inicio_at,efectivo_inicial,estado,cierre_at,cierre_id,created_at,updated_at)
      VALUES($1,$2,$3,$4,$5,'cajero-pruebas',now()-interval '2 hours',50,'Cerrado',now()-interval '1 hour',$6,now(),now())`,
      [ids.closedOpening, yesterday, ids.branch, shiftId, ids.cashier, ids.close]);
    await db.query('UPDATE cierres SET apertura_id=$2 WHERE id=$1', [ids.close, ids.closedOpening]);
    await db.query(`INSERT INTO liquidaciones(id,cierre_id,sucursal_id,turno_id,fecha_cierre,tipo,monto,fecha_at,banco,referencia,recibio,beneficiario,tipo_pago,descripcion,forma_pago,archivo_url,observacion,detalle,estado,created_by,cuenta_bancaria_id)
      VALUES($1,$2,$3,$4,$5,'deposito',40,now()-interval '30 minutes','Banco de Pruebas','DEMO-LIQ-001','Banco de Pruebas','Sucursal de Pruebas','Depósito','PRUEBA · liquidación ficticia','Transferencia','','Movimiento de prueba','{"datosPrueba":true}'::jsonb,'Registrado',$6,$7)`,
      [ids.liquidation, ids.close, ids.branch, shiftId, yesterday, JSON.stringify({uid: ids.admin, username: 'admin-pruebas'}), ids.bank]);
    await db.query(`INSERT INTO movimientos_bancarios(id,cuenta_id,fecha,naturaleza,tipo,descripcion,monto,referencia,sucursal_id,origen,origen_id,estado,created_by)
      VALUES('demo-mov-liquidacion-20261105',$1,$2,'entrada','deposito_cierre','PRUEBA · liquidación de cierre',40,'DEMO-LIQ-001',$3,'liquidacion',$4,'Registrado',$5)`,
      [ids.bank, yesterday, ids.branch, ids.liquidation, JSON.stringify({uid: ids.admin, username: 'admin-pruebas'})]);
    await db.query(`INSERT INTO tareas(id,titulo,descripcion,inicio_at,fin_at,prioridad,estado,categoria,frecuencia,alerta,visibilidad,sucursal_id,owner_uid,origen_local,seguimiento)
      VALUES($1,'PRUEBA · Revisar inventario','Actividad ficticia para validar agenda',now(),now()+interval '1 hour','Media','Pendiente','Pruebas','Nunca','{}'::jsonb,'branch',$2,$3,'demo-agenda-20261105','fecha')`,
      [ids.task, ids.branch, ids.admin]);
    await db.query(`INSERT INTO bitacora(usuario_uid,usuario_nombre,rol,sucursal_id,modulo,accion,entidad,entidad_id,descripcion,resultado,ruta)
      VALUES($1,'admin-pruebas','admin',$2,'Pruebas','Carga demo','Sucursal',$2,'PRUEBA · Datos ficticios agregados para revisar todos los módulos','Exitoso','/finanzas')`, [ids.admin, ids.branch]);
    await db.query('COMMIT');
  } catch (error) {
    await db.query('ROLLBACK').catch(() => {});
    throw error;
  }

  const verification = await db.query(`SELECT
    (SELECT count(*) FROM proveedores WHERE id=$1) AS proveedores,
    (SELECT count(*) FROM productos WHERE id IN ($2,$3,$4)) AS productos,
    (SELECT count(*) FROM compras WHERE id=$5) AS compras,
    (SELECT count(*) FROM cuentas_por_pagar WHERE id=$6) AS cuentas,
    (SELECT count(*) FROM pos_ventas WHERE id=$7) AS ventas,
    (SELECT count(*) FROM pagos_administrativos WHERE id IN ('demo-gasto-20261105','demo-pago-proveedor-20261105')) AS gastos_y_pagos,
    (SELECT count(*) FROM depositos WHERE id=$8) AS depositos,
    (SELECT count(*) FROM liquidaciones WHERE id=$9) AS liquidaciones,
    (SELECT count(*) FROM tareas WHERE id=$10) AS tareas`,
    [ids.vendor, ids.item, ids.ingredient, ids.prepared, ids.purchase, ids.debt, ids.sale, ids.deposit, ids.liquidation, ids.task]);
  console.log('Datos demo guardados en la sucursal aislada Sucursal de Pruebas.');
  console.log('Verificación:', JSON.stringify(verification.rows[0]));
  console.log('Accesos demo: admin-pruebas / ' + adminPassword + ' · cajero-pruebas / ' + cashierPassword);
}

main().catch(error => { console.error('No se completó la carga de datos de prueba:', error.message); process.exitCode = 1; })
  .finally(() => db.end().catch(() => {}));
