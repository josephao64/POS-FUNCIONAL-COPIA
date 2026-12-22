const fs=require('fs');const {Client}=require('pg');
const base='../backend-dotnet/ControlOperativo.Web/';
let config={};for(const f of ['appsettings.json','appsettings.Development.json']){if(fs.existsSync(base+f))config={...config,...JSON.parse(fs.readFileSync(base+f,'utf8'))};}
const parts=Object.fromEntries(config.ConnectionStrings.Postgres.split(';').filter(Boolean).map(v=>{const i=v.indexOf('=');return[v.slice(0,i).trim().toLowerCase(),v.slice(i+1)]}));
const c=new Client({host:parts.host,port:parts.port||5432,database:parts.database,user:parts.username,password:parts.password});

const ids=['0ae20ad7-1e66-4ec0-96a2-c9114edae8fd','b9df9b80-aa4d-4480-ab18-ec430d14e6f8','8236c005-ec9c-45e4-938c-d45bbf2f6533','33e28e14-2a53-4d7b-bb3a-22357226c58a','d97054dc-8a0d-4148-85ec-4fc2889627ba'];
(async()=>{await c.connect();await c.query('BEGIN');
const branch=await c.query("SELECT id FROM sucursales WHERE id='los-esquite' AND activo");if(branch.rowCount!==1)throw Error('Missing branch');
for(const id of ids){
const p=(await c.query("SELECT id,nombre,precio_venta FROM productos WHERE id=$1 AND tipo='NoTransformado' FOR UPDATE",[id])).rows[0];if(!p||Number(p.precio_venta)<=0)throw Error('Invalid product');
const applied=await c.query("SELECT 1 FROM inventario_movimientos WHERE referencia='demo-pos-five-20261105' AND producto_id=$1 AND sucursal_id='los-esquite'",[id]);if(applied.rowCount)continue;
await c.query("INSERT INTO inventario_existencias(sucursal_id,producto_id,cantidad) VALUES('los-esquite',$1,0) ON CONFLICT DO NOTHING",[id]);
const old=(await c.query("SELECT cantidad FROM inventario_existencias WHERE sucursal_id='los-esquite' AND producto_id=$1 FOR UPDATE",[id])).rows[0];
const delta=50-Number(old.cantidad);
await c.query("UPDATE productos SET unidad='Unidad',created_by=COALESCE(created_by,'{}'::jsonb)||jsonb_build_object('datosPrueba',true,'datosPruebaId','demo-pos-five-20261105'),updated_at=now() WHERE id=$1",[id]);
await c.query("UPDATE inventario_existencias SET cantidad=50,updated_at=now() WHERE sucursal_id='los-esquite' AND producto_id=$1",[id]);
if(delta!==0)await c.query("INSERT INTO inventario_movimientos(sucursal_id,producto_id,tipo,cantidad,referencia,observacion) VALUES('los-esquite',$1,'Ajuste',$2,'demo-pos-five-20261105','Datos de prueba autorizados: saldo objetivo 50 unidades; no es conteo físico.')",[id,delta]);
}
await c.query('COMMIT');console.log(JSON.stringify((await c.query("SELECT p.nombre,p.precio_venta,e.cantidad FROM productos p JOIN inventario_existencias e ON e.producto_id=p.id WHERE p.id=ANY($1) AND e.sucursal_id='los-esquite' ORDER BY p.nombre",[ids])).rows));await c.end();
})().catch(async e=>{await c.query('ROLLBACK').catch(()=>{});console.error(e.code||e.message);await c.end();process.exit(1)});
