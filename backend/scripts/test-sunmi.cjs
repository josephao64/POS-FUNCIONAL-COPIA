const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
const read = file => fs.readFileSync('backend-dotnet/ControlOperativo.Web/wwwroot/' + file, 'utf8');
const jobs = [];
const noop = () => {};
const scope = {
  navigator: {userAgent:'SistemiAndroid/2'},
  document: {getElementById:()=>null},
  window: {
    prompt: (_,data) => { jobs.push(JSON.parse(data)); return 'queued'; },
    __posTableHook: {isActive:()=>false,isTablesEnabled:()=>true,onDirectSaleCompleted:()=>{scope.lastTicket=null;}}
  },
  localStorage: {getItem: key => key.endsWith('.qt1') ? JSON.stringify({sales:'usb:123:456',kitchen:'192.168.1.40'}) : null},
  context:{sucursal:'Que Taco 1',username:'Caja'},
  cart:[{productoId:'a',cantidad:1}], saleInFlight:false, frozenPayload:null, pendingOperation:null,
  method:'Efectivo', orderNote:'', appliedDiscount:null, token:'test', crypto:require('node:crypto'),
  AbortSignal, receiptRule:{}, $:()=>({value:'20',dataset:{}}), isActiveCourtesy:()=>false,
  subtotalTotal:()=>20,activeOrderSubtotal:()=>20,persistPendingSale:noop,closeDialog:noop,
  updateModalChange:noop,renderCart:noop,refreshContext:async()=>{},toast:noop,showTicket:noop,printState:{seq:0},
  ticketHtmlBackup:'',setTicketPrintStatus:noop,console
};
const pos = read('pos.js');
vm.createContext(scope);
vm.runInContext(read('sunmi.js'),scope);
scope.terminal = scope.window.sistemiSunmi.settings('qt1');
assert.equal(scope.window.sistemiSunmi.settings('qt2').sales,undefined);
vm.runInContext(pos.slice(pos.indexOf('  async function submitSale('),pos.indexOf("  $('charge-button').addEventListener('click', () => submitSale()")),scope);
vm.runInContext(pos.slice(pos.indexOf('  async function printTicket()'),pos.indexOf("  $('print-ticket').addEventListener")),scope);
let charges=0;
scope.fetch=async (url, request)=>{
  assert.equal(Object.hasOwn(JSON.parse(request.body), 'salidaComanda'), false);
  assert.equal(url,'/pos/ventas');
  charges++;
  return {ok:true,json:async()=>({
    data:{numero:9,total:20,formaPago:'Efectivo',recibido:20,items:[{producto:'Taco',cantidad:1,precioUnitario:20,subtotal:20}]},
    comandaImpresion:{comandasNavegador:[{numero:9,items:[{nombre:'Taco',cantidad:1,ingredientes:[{nombre:'cebolla',excluido:true}]}]}]}
  })};
};
(async()=>{
  await Promise.all([scope.submitSale(),scope.submitSale()]);
  assert.equal(charges,1);
  assert.deepEqual(jobs.map(j=>j.target),['usb:123:456','192.168.1.40']);
  assert.match(jobs[0].text,/TOTAL: Q 20.00/);
  assert.match(jobs[1].text,/SIN cebolla/);
  assert.doesNotMatch(jobs[1].text,/Q 20/);
  scope.window.sistemiSunmi.ticket({numero:10,items:[]},scope.context,'sunmi');
  scope.window.sistemiSunmi.kitchen('01:02:03:04:05:06',[{numero:10,items:[]}]);
  assert.deepEqual(jobs.slice(2).map(j=>j.target),['sunmi','01:02:03:04:05:06']);
  assert.deepEqual(jobs.map(j=>j.kind),['sales','kitchen','sales','kitchen']);
  console.log('OK: cobro único, ticket y comanda separados, configuración por sucursal.');
})();
