const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
const path = 'backend-dotnet/ControlOperativo.Web/wwwroot/';
const saved = new Map(), requests = [];
let ok = false;
const browser = {
  window: {}, document: {getElementById: () => ({toggleAttribute() {}})},
  localStorage: {
    getItem: k => saved.get(k) ?? null,
    setItem: (k, v) => saved.set(k, v),
    removeItem: k => saved.delete(k)
  },
  location: {replace(url) { browser.url = url; }},
  FormData: MapForm, AbortSignal,
  async fetch(url, opts) {
    requests.push(opts.body);
    return {ok, json:async () => ok ? {id:'pedido1'} : {error:'Rechazado'}};
  }
};
function MapForm() { return new Map(); }
vm.runInNewContext(fs.readFileSync(path + 'pos-bodega.js','utf8'), browser);
function open(key, operation, source = '') {
  const note = {value:'', addEventListener(event, fn) {this.input = fn;}};
  const form = {elements:{Observacion:note}, action:'/pos/bodega/pedidos/crear',
    dataset:{posKey:key, operation, posSource:source}, querySelector:()=>({})};
  const selected = new Map();
  const catalog = new Map([['p1',{id:'p1',nombre:'Tortilla'}]]);
  const draft = browser.window.pedidoBodegaPos(form, selected, catalog, () => {});
  draft.restore();
  draft.save();
  return {note,selected,draft};
}
async function run() {
  const first = open('u1:s1','abc');
  first.selected.set('p1',{id:'p1',qty:''});
  first.draft.save();
  assert.equal(open('u1:s1','otro').selected.get('p1').qty, '');
  first.selected.get('p1').qty = '2.125';
  first.note.value = 'Entrega del martes';
  first.note.input();
  for (const other of [open('u1:s2','xyz'),open('u2:s1','xyz'),open('u1:s1','xyz','repetir')])
    assert.equal(other.selected.size,0);
  const resumed = open('u1:s1','nuevo');
  assert.equal(resumed.note.value,first.note.value);
  assert.equal(resumed.selected.get('p1').qty,'2.125');
  assert.equal(requests.length,0);
  await resumed.draft.send();
  assert.equal(open('u1:s1','nuevo').selected.size,1);
  ok = true;
  await Promise.all([resumed.draft.send(),resumed.draft.send()]);
  assert.equal(requests.length,2);
  assert.ok(requests.every(req => req.get('operacionPos') === 'abc'));
  assert.equal(open('u1:s1','siguiente').selected.size,0);
  assert.match(browser.url,/pedidos\/pedido1/);
  assert.equal(first.draft.save(),false);
  console.log('OK: observación, cantidades incompletas y decimales, aislamiento, reintento y envío único.');
}
run().catch(e => { console.error(e); process.exitCode=1; });
