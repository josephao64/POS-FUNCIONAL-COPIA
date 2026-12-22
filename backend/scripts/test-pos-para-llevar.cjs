const fs=require('node:fs'),vm=require('node:vm'),assert=require('node:assert/strict');
const src=fs.readFileSync('backend-dotnet/ControlOperativo.Web/wwwroot/pos.js','utf8');
const fn=src.slice(src.indexOf('  async function submitSale('),src.indexOf("  $('charge-button').addEventListener('click', () => submitSale()"));
const noop=()=>{}, calls=[],printed=[],messages=[];
const ctx={terminal:{},cart:[{productoId:'prueba',cantidad:1}],saleInFlight:false,frozenPayload:null,pendingOperation:null,method:'Efectivo',orderNote:'',appliedDiscount:null,token:'test',crypto:require('crypto'),AbortSignal,receiptRule:{},$:()=>({value:'20'}),isActiveCourtesy:()=>false,subtotalTotal:()=>20,activeOrderSubtotal:()=>20,persistPendingSale:noop,updateModalChange:noop,document:{querySelectorAll:()=>[]},openDialog:noop,closeDialog:noop,renderCart:noop,refreshContext:async()=>{},toast:m=>messages.push(m),showTicket:s=>assert.equal(s.numero,42),printTicket:()=>printed.push(ctx.lastTicket.numero),window:{__posTableHook:{isActive:()=>false,isTablesEnabled:()=>true,onDirectSaleCompleted:()=>{ctx.lastTicket=null;ctx.lastKitchenComandas=[]}}},fetch:async(url,req)=>{
  assert.equal(url,'/pos/ventas');
  calls.push(JSON.parse(req.body));
  if(calls.length===1)return {json:async()=>({code:'CONFIRMACION_FISICA_REQUERIDA'})};
  if(calls.length===2)throw new TypeError('offline');
  return {ok:true,json:async()=>({data:{numero:42,items:[],impresionAutomatica:true}})};
}};
vm.runInNewContext(fn,ctx);
(async()=>{
 await ctx.submitSale();
 await Promise.all([ctx.submitSale({motivo:'Autorizado'},true),ctx.submitSale({motivo:'Autorizado'},true)]);
 assert.equal(calls.length,2);
 await ctx.submitSale();
 await ctx.submitSale();
 assert.equal(calls.length,3);
 assert.equal(new Set(calls.map(c=>c.operacionId)).size,1);
 assert.deepEqual(calls[1],calls[2]);
 assert.equal(calls[2].modalidadConsumo,'ParaLlevar');
 assert.equal(calls[2].confirmacionFisica,true);
 assert.deepEqual(printed,[42]);
 assert.equal(ctx.cart.length,0);
 console.log('OK: incidencia, doble toque, respuesta perdida y reintento con el mismo ID. Un ticket.');
})();
