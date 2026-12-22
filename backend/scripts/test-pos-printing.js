const fs = require('node:fs');
const vm = require('node:vm');
const assert = require('node:assert/strict');
function surface() {
  const events = new Map();
  return { addEventListener(type, fn) { if (!events.has(type)) events.set(type,new Set()); events.get(type).add(fn); }, removeEventListener(type,fn) { events.get(type)?.delete(fn); }, emit(type,event={}) { for(const fn of [...(events.get(type)||[])]) fn(event); }, count() { return [...events.values()].reduce((n,s)=>n+s.size,0); } };
}
(async () => {
  const timers = new Map(); let sequence=0; let current; let removed=0; let mode='normal';
  const window = surface();
  const document = Object.assign(surface(), {
    baseURI:'http://localhost/pos', hidden:false, querySelectorAll:()=>[],
    createElement() {
      const media=Object.assign(surface(),{matches:false});
      const child=Object.assign(surface(),{matchMedia:()=>media,focus(){},print(){ if(mode==='throw') throw Error('printer error'); if(mode==='normal') this.emit('afterprint'); }});
      const doc={open(){},write(){},head:{appendChild(){}},body:{appendChild(){}},createElement:()=>({}),close(){queueMicrotask(()=>current.onload?.());}};
      current={style:{},contentWindow:child,contentDocument:doc,remove(){removed++;},media}; return current;
    }, body:{appendChild(){}}
  });
  vm.runInNewContext(fs.readFileSync('backend-dotnet/ControlOperativo.Web/wwwroot/pos-printing.js','utf8'), {window,document,setTimeout(fn,ms){const id=++sequence;timers.set(id,{fn,ms});return id;},clearTimeout(id){timers.delete(id);}});
  const modal={cloneNode:()=>({hidden:true})};
  const clean=()=>{assert.equal(window.count(),0);assert.equal(document.count(),0);assert.equal(current.contentWindow.count(),0);assert.equal(current.media.count(),0);assert.equal(timers.size,0);};
  await window.printPosTicket(modal); clean();
  await window.printPosTicket(modal); clean(); // consecutive sale / reprint
  mode='throw'; await assert.rejects(window.printPosTicket(modal),/printer error/); clean();
  mode='normal';await window.printPosTicket(modal);clean();
  mode='silent';let job=window.printPosTicket(modal);await Promise.resolve();await Promise.resolve();
  await assert.rejects(window.printPosTicket(modal),/en curso/);
  current.contentWindow.emit('afterprint');await job;clean(); // cancellation also emits afterprint
  job=window.printPosTicket(modal);await Promise.resolve();await Promise.resolve();
  window.emit('blur');window.emit('focus');await job;clean(); // Android focus fallback
  job=window.printPosTicket(modal);await Promise.resolve();await Promise.resolve();
  [...timers.values()].find(t=>t.ms===120000).fn();await assert.rejects(job,/confirmación/);clean();
  mode='normal';await window.printPosTicket(modal);clean();
  assert.equal(removed,8);
  console.log('OK: consecutive jobs, reprint, error/retry, concurrent click, cancellation, focus fallback, missing completion timeout, resource cleanup.');
})().catch(error=>{console.error(error);process.exitCode=1;});
