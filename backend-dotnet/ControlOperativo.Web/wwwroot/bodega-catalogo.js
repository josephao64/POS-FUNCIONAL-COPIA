(() => {
  const find = selector => document.querySelector(selector);
  const form = find('#bc-product-form');
  const dialog = find('#bc-product-dialog');
  const master = find('#bc-enable-master-dialog');
  const url = '/inventario/traslados/bodega-productos/';
  const el = (tag, text) => Object.assign(document.createElement(tag), {textContent: text || ''});
  const alert = (selector, text) => {
    const box = find(selector);
    box.hidden = !text;
    box.textContent = text;
  };
  async function api(path, options) {
    const res = await fetch(url + path, options);
    const data = await res.json();
    if (!res.ok || !data.ok) throw Error(data.error || 'No se pudo completar la operación.');
    return data;
  }
  for (const kind of ['cat','unit']) {
    const field = name => find('[data-' + kind + '-' + name + ']');
    const reset = field('reset');
    if (!reset) continue;
    reset.onclick = () => { reset.form.reset(); field('id').value = ''; reset.hidden = true; };
    document.querySelectorAll('[data-edit-bodega-' + kind + ']').forEach(btn => {
      btn.onclick = () => {
        for (const key of ['id','name','order','abbr','dec','active']) {
          const input = field(key);
          if (!input) continue;
          if (input.type === 'checkbox') input.checked = btn.dataset[key] === 'true';
          else input.value = btn.dataset[key] || '';
        }
        reset.hidden = false;
        field('name').focus();
      };
    });
  }
  if (!form) return;
  const list = find('[data-bp-pres-list]');
  function addPack(pack = {}) {
    const row = el('fieldset');
    row.className = 'bc-pack-row';
    row.innerHTML = '<label>Presentación<input data-field="nombre" required placeholder="Fardo"></label><label>Empaque<input data-field="unidadEmpaque" required list="bc-options"></label><label>Unidades base<input data-field="factorConversion" type="number" required min="0.0001" step="0.0001"></label><label><input type="checkbox" data-field="esCompra"> Compra</label><label><input type="checkbox" data-field="esDespacho"> Despacho</label><label><input type="checkbox" data-field="activa"> Activa</label><button type="button" class="secondary-link">Quitar</button>';
    row.querySelector('button').insertAdjacentHTML('beforebegin','<label><input type="checkbox" data-field="contenidoVariable"> Contenido variable</label>');
    row.pack = pack;
    row.querySelectorAll('input').forEach(input => {
      const value = pack[input.dataset.field];
      if (input.type === 'checkbox') input.checked = value ?? (input.dataset.field !== "contenidoVariable");
      else input.value = value ?? '';
    });
    row.querySelector('button').onclick = () => {
      if (pack.id) row.querySelector('[data-field=activa]').checked = false;
      else row.remove();
      find('[data-bp-pres-empty]').hidden = !!list.children.length;
    };
    list.append(row);
    find('[data-bp-pres-empty]').hidden = true;
  }
  const options = el('datalist');
  options.id = 'bc-options';
  for (const opt of form.elements.UnidadBase.options) options.append(new Option(opt.value,opt.value));
  form.append(options);
  find('[data-bp-add-pres]').onclick = () => addPack();
  function open(p = {}) {
    form.reset();
    alert('[data-bp-error]', '');
    list.replaceChildren();
    find('[data-bp-pres-empty]').hidden = false;
    find('[data-bp-shared-note]').hidden = !p.productoId;
    find('[data-bp-title]').textContent = p.productoId ? 'Configurar producto en bodega' : 'Nuevo producto de bodega';
    for (const input of form.querySelectorAll('[name]')) {
      const key = input.name[0].toLowerCase() + input.name.slice(1);
      if (input.type === 'checkbox') input.checked = p[key] ?? true;
      else if (key !== '__RequestVerificationToken') input.value = p[key] ?? input.defaultValue ?? input.options?.[0]?.value ?? '';
      if (['Nombre','Codigo','CodigoBarras','Tipo'].includes(input.name)) input.disabled = !!p.productoId;
    }
    const unit = form.elements.UnidadBase;
    if (!unit.value && p.unidadBase) unit.add(new Option(p.unidadBase,p.unidadBase,true,true));
    find('[data-master-unit]').textContent = p.unidadMaestra || 'igual a la unidad base';
    unit.onchange = () => find('[data-bp-unit-label]').textContent = unit.value;
    unit.onchange();
    (p.presentaciones || []).forEach(addPack);
    dialog.showModal();
  }
  find('[data-open-bodega-product]')?.addEventListener('click', () => open());
  document.querySelectorAll('[data-close-bp-modal],[data-close-enable-modal]').forEach(b => b.onclick = () => b.closest('dialog').close());
  async function configure(id) {
    try {
      const data = await api(encodeURIComponent(id));
      master?.close();
      open(data.producto);
    } catch (e) { window.alert(e.message); }
  }
  document.querySelectorAll('[data-edit-bodega-product]').forEach(b => b.onclick = () => configure(b.dataset.editBodegaProduct));
  const search = find('[data-enable-search]');
  let version = 0;
  async function load() {
    const request = ++version;
    try {
      const data = await api('maestro-disponibles?buscar=' + encodeURIComponent(search.value));
      if (request !== version) return;
      const results = find('[data-enable-results]');
      results.replaceChildren();
      for (const p of data.productos.filter(x => x.tipo !== 'Transformado' && x.activo)) {
        const btn = el('button', p.nombre + ' · ' + p.unidad);
        btn.type = 'button';
        btn.className = 'secondary-link';
        btn.onclick = () => configure(p.productoId);
        results.append(btn);
      }
      if (!results.children.length) results.textContent = 'Sin coincidencias.';
    } catch (e) { alert('[data-enable-error]', e.message); }
  }
  find('[data-open-bodega-enable]')?.addEventListener('click', () => { master.showModal(); load(); });
  search?.addEventListener('input', load);
  form.onsubmit = async event => {
    event.preventDefault();
    const submit = find('[data-bp-submit]');
    if (submit.disabled) return;
    const data = {};
    const value = i => i.type === 'checkbox' ? i.checked : i.type === 'number' ? Number(i.value) : i.value;
    for (const input of form.querySelectorAll('[name]')) if (!input.name.startsWith('__')) data[input.name] = value(input);
    data.Presentaciones = Array.from(list.children, row => {
      const pack = {...row.pack};
      for (const input of row.querySelectorAll('[data-field]')) pack[input.dataset.field] = value(input);
      return pack;
    });
    submit.disabled = true;
    try {
      await api('guardar', {method:'POST',headers:{'Content-Type':'application/json',RequestVerificationToken:find('[name=__RequestVerificationToken]').value},body:JSON.stringify(data)});
      location.reload();
    } catch(e) { alert('[data-bp-error]', e.message); submit.disabled = false; }
  };
})();
