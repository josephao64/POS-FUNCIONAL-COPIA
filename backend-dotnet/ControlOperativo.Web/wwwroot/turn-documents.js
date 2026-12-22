(() => {
  const form=document.querySelector('#cash-purchase-form')||document.querySelector('form[action^="/caja/gastos"]');
  if(!form)return;
  const type=form.id==='cash-purchase-form'?'compra':'gasto', params=new URLSearchParams(location.search);
  const hidden=(name,value)=>{let input=form.querySelector(`[name="${name}"]`);if(!input){input=document.createElement('input');input.type='hidden';input.name=name;form.append(input);}input.value=value;return input;};
  const draft=hidden('DraftId',params.get('draftId')||form.querySelector('[name="DraftId"]')?.value||'');hidden('EditId',params.get('editId')||form.querySelector('[name="EditId"]')?.value||'');
  const status=document.createElement('p');status.setAttribute('role','status');form.append(status);
  const button=document.createElement('button');button.type='button';button.className='secondary-button';button.textContent='Guardar borrador';form.append(button);
  const token=()=>form.querySelector('[name="__RequestVerificationToken"]').value;
  button.onclick=async()=>{button.disabled=true;try{
    const datos=Object.fromEntries([...new FormData(form)].filter(([k])=>!['__RequestVerificationToken','DraftId','AperturaId'].includes(k)));
    const response=await fetch('/caja/documentos/borrador',{method:'POST',headers:{'Content-Type':'application/json',RequestVerificationToken:token()},body:JSON.stringify({id:draft.value||null,tipo:type,datos})});
    if(!response.ok)throw Error('No se pudo guardar el borrador. Comprueba que el turno siga abierto.');
    draft.value=(await response.json()).id;status.textContent='Borrador guardado. No afecta la caja ni el inventario.';
    parent.postMessage({type:'turn-document-saved'},location.origin);
  }catch(e){status.textContent=e.message;}finally{button.disabled=false;}};
  const id=params.get('draftId')||params.get('editId');if(!id)return;
  const controls=[...form.querySelectorAll('button[type="submit"],button:not([type])'),button];controls.forEach(x=>x.disabled=true);
  fetch('/caja/documentos/'+(draft.value?'borrador':type)+'/'+encodeURIComponent(id),{cache:'no-store'}).then(async r=>{if(!r.ok)throw Error('No se puede editar este documento. Revisa el turno.');return r.json();}).then(fields=>{
    const indices=Object.keys(fields).map(k=>/^Items\[(\d+)\]/.exec(k)).filter(Boolean).map(x=>Number(x[1]));
    const count=indices.length?Math.max(...indices)+1:0;
    while(document.querySelectorAll('#purchase-lines .purchase-line').length<count)document.getElementById('add-purchase-line').click();
    for(const [name,value] of Object.entries(fields)){let input=[...form.elements].find(x=>x.name===name);if(!input&&name==='EditId')input=hidden(name,value);if(input){input.value=value;input.dispatchEvent(new Event('input',{bubbles:true}));input.dispatchEvent(new Event('change',{bubbles:true}));}}
    controls.forEach(x=>x.disabled=false);status.textContent=draft.value?'Borrador recuperado. Completa los datos y guarda para confirmarlo.':'Editando documento del turno.';
  }).catch(e=>{status.textContent=e.message;});
})();
