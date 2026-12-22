window.initProductEditor = (root = document) => {
  const type = root.querySelector('#Tipo'), sale = root.querySelector('#product-sale-section'), stock = root.querySelector('#product-stock-section'), recipe = root.querySelector('#product-recipe-section'), list = root.querySelector('#product-ingredient-list'), template = root.querySelector('#product-ingredient-template');
  const photo = root.querySelector('#Foto');
  const preview = root.querySelector('#product-photo-preview');
  const empty = root.querySelector('#product-photo-empty');
  const remove = root.querySelector('#product-photo-remove');
  const removeFlag = root.querySelector('#QuitarFoto');
  const picker = root.querySelector('#product-photo-picker');
  let photoUrl = null;

  function showPhoto(src) {
    if (src) preview.src = src;
    else preview.removeAttribute('src');
    preview.hidden = !src;
    empty.hidden = Boolean(src);
    remove.hidden = !src;
    picker.textContent = src ? 'Cambiar imagen' : 'Seleccionar imagen';
  }

  photo?.addEventListener('change', () => {
    const file = photo.files[0];
    if (!file) return;
    if (photoUrl) URL.revokeObjectURL(photoUrl);
    photoUrl = URL.createObjectURL(file);
    showPhoto(photoUrl);
    removeFlag.value = 'false';
  });
  remove?.addEventListener('click', () => {
    photo.value = '';
    if (photoUrl) URL.revokeObjectURL(photoUrl);
    photoUrl = null;
    showPhoto(null);
    removeFlag.value = preview.dataset.persisted === 'true' ? 'true' : 'false';
    photo.focus();
  });
  const setSection = (section, hidden) => { section.hidden = hidden; section.querySelectorAll('input,select,textarea,button').forEach(el => { if (el.type !== 'button') el.disabled = hidden; }); };
  const syncBranches = () => {
    const wrap = root.querySelector('#product-branches-wrap'), check = root.querySelector('#Vendible');
    if (!wrap || !check) return;
    const hide = type.value === 'Insumo' || !check.checked;
    wrap.hidden = hide;
    wrap.querySelectorAll('input[type="checkbox"]').forEach(cb => { cb.disabled = hide; });
  };
  root.querySelector('#Vendible')?.addEventListener('change', () => {
    const check = root.querySelector('#Vendible'), wrap = root.querySelector('#product-branches-wrap');
    if (check?.checked && wrap) {
      const boxes = [...wrap.querySelectorAll('input[type="checkbox"]')];
      if (boxes.length && !boxes.some(b => b.checked)) boxes.forEach(b => { b.checked = true; });
    }
    syncBranches();
  });
  root.querySelector('#product-branches-all')?.addEventListener('click', () => {
    const check = root.querySelector('#Vendible');
    if (check) check.checked = true;
    root.querySelectorAll('#product-branches-wrap input[type="checkbox"]').forEach(cb => { cb.checked = true; });
    syncBranches();
  });
  root.querySelector('#product-branches-none')?.addEventListener('click', () => {
    root.querySelectorAll('#product-branches-wrap input[type="checkbox"]').forEach(cb => { cb.checked = false; });
  });
  const update = () => { const transformed = type.value === 'Transformado', supply = type.value === 'Insumo'; setSection(sale, supply); setSection(stock, transformed); setSection(recipe, !transformed); root.querySelector('#PrecioVenta').required = !supply; if (supply) { const check = root.querySelector('#Vendible'); if (check) check.checked = false; const kc = root.querySelector('#RequiereCocina'); if (kc) kc.value = 'false'; const est = root.querySelector('#TiempoEstimadoMinutos'); if (est) est.value = ''; const area = root.querySelector('#AreaPreparacionId'); if (area) area.value = ''; const pm = root.querySelector('#ImpresoraComandaModo'); if (pm) pm.value = ''; const pi = root.querySelector('#ImpresoraComanda'); if (pi) pi.value = ''; } syncBranches(); syncPrinterMode(); };
  const syncPrinterMode = () => { const pm = root.querySelector('#ImpresoraComandaModo'), wrap = root.querySelector('#product-comanda-printer-wrap'), pi = root.querySelector('#ImpresoraComanda'); if (!pm || !wrap) return; const show = pm.value !== '' && pm.value !== 'Navegador' && type.value !== 'Insumo'; wrap.hidden = !show; if (!show && pi) { pi.required = false; } else if (show && pi) { pi.required = true; } };
  root.querySelector('#RequiereCocina')?.addEventListener('change', event => {
    if (event.target.value !== 'false') return;
    for (const id of ['TiempoEstimadoMinutos', 'AreaPreparacionId', 'ImpresoraComandaModo', 'ImpresoraComanda']) {
      const field = root.querySelector('#' + id);
      if (field) field.value = '';
    }
    syncPrinterMode();
  });
  root.querySelector('#TiempoEstimadoMinutos')?.addEventListener('input', e => { if (Number(e.target.value) > 0) { const kc = root.querySelector('#RequiereCocina'); if (kc) kc.value = 'true'; } });
  root.querySelector('#AreaPreparacionId')?.addEventListener('change', e => { if (e.target.value) { const kc = root.querySelector('#RequiereCocina'); if (kc) kc.value = 'true'; } });
  root.querySelector('#ImpresoraComandaModo')?.addEventListener('change', e => { if (e.target.value) { const kc = root.querySelector('#RequiereCocina'); if (kc) kc.value = 'true'; } syncPrinterMode(); });
  root.querySelector('#product-comanda-printer-picker')?.addEventListener('change', e => { const pi = root.querySelector('#ImpresoraComanda'); if (e.target.value && pi) { pi.value = e.target.value; const kc = root.querySelector('#RequiereCocina'); if (kc) kc.value = 'true'; } });
  const fold = value => value.normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLocaleLowerCase('es-GT');
  let pickerId = 0;
  const setupPicker = row => {
    const select = row.querySelector('.ingredient-product-select'), input = row.querySelector('.ingredient-search'), options = row.querySelector('.ingredient-options');
    if (input.dataset.pickerReady === 'true') return;
    input.dataset.pickerReady = 'true'; const listId = `ingredient-options-${pickerId++}`; options.id = listId; input.id = `ingredient-search-${listId}`; input.setAttribute('aria-controls', listId);
    const route = row.querySelector('.combo-destino');
    const syncLabel = () => {
      input.placeholder = route.value ? 'Buscar producto o presentación…' : 'Buscar ingrediente…';
      input.setAttribute('aria-label', input.placeholder);
    };
    // Mostrar el texto completo cuando el control nativo no tiene espacio.
    const showOverflow = (field, value) => {
      const detail = document.createElement('small');
      detail.className = 'ingredient-detail';
      detail.setAttribute('aria-hidden', 'true');
      field.after(detail);
      const refresh = () => {
        const label = value();
        detail.textContent = label;
        const style = getComputedStyle(field);
        const measure = document.createElement('canvas').getContext('2d');
        measure.font = style.fontWeight + ' ' + style.fontSize + ' ' + style.fontFamily;
        detail.hidden = !label || measure.measureText(label).width <= field.clientWidth - 42;
      };
      field.addEventListener('change', refresh);
      new ResizeObserver(refresh).observe(field);
      return refresh;
    };
    const refreshName = showOverflow(input, () => select.value ? input.value : '');
    const refreshRoute = showOverflow(route, () => route.selectedOptions[0]?.textContent || '');
    const syncArea = () => {
      const area = select.selectedOptions[0]?.dataset.area;
      route.querySelector('[value="auto"]').textContent = area ? 'Según producto · ' + area : 'Según producto';
    };
    select.addEventListener('change', () => { syncArea(); refreshName(); refreshRoute(); });
    syncArea();
    route.addEventListener('change', syncLabel);
    syncLabel();
    const chosen = select.selectedOptions[0]; input.value = select.value ? chosen.textContent.trim() : '';
    let matches = [], active = -1;
    const close = () => { options.hidden = true; input.setAttribute('aria-expanded', 'false'); input.removeAttribute('aria-activedescendant'); active = -1; };
    const validateChoice = () => input.setCustomValidity(
      route.value && !select.value ? 'Selecciona un producto del catálogo o elimina esta fila del combo.' : ''
    );
    route.addEventListener('change', validateChoice);
    select.addEventListener('change', validateChoice);
    validateChoice();
    const choose = option => { select.value = option.dataset.value || option.value; input.value = option.textContent; select.dispatchEvent(new Event('change', { bubbles: true })); close(); };
    const render = (query = '') => {
      const terms = fold(query.trim()).split(/\s+/);
      const results = [...select.options].filter(option => {
        if (!option.value || (route.value && option.dataset.tipo === 'Insumo')) return false;
        const text = fold(option.textContent + ' ' + option.dataset.codigo);
        return terms.every(term => text.includes(term));
      });
      const blocked = results.filter(option => option.dataset.sinReceta === '1');
      const eligible = results.filter(option => option.dataset.sinReceta !== '1');
      matches = eligible.slice(0, 60);
      options.replaceChildren();
      active = -1;
      if (!results.length) { const emptyOption = document.createElement('div'); emptyOption.className = 'ingredient-no-results'; emptyOption.textContent = route.value ? 'Sin coincidencias. Revisa el nombre o código y que el preparado tenga receta activa.' : 'No se encontraron ingredientes'; options.append(emptyOption); }
      matches.forEach((option, i) => { const item = document.createElement('div'); item.className = 'ingredient-option'; item.id = `${listId}-option-${i}`; item.setAttribute('role', 'option'); item.setAttribute('aria-selected', String(option.value === select.value)); item.dataset.value = option.value; item.textContent = option.textContent.trim(); options.append(item); });
      if (query.trim() || !eligible.length) {
        for (const item of blocked.slice(0, 4)) {
          const info = document.createElement('div');
          info.className = 'ingredient-no-results';
          info.textContent = item.textContent.trim() + ' · Activa su receta en Productos y venta → Recetas para incluirlo.';
          options.append(info);
        }
      }
      if (eligible.length > 60) { const more = document.createElement('div'); more.className = 'ingredient-no-results'; more.textContent = 'Escribe para afinar la búsqueda'; options.append(more); }
      options.hidden = false; input.setAttribute('aria-expanded', 'true');
    };
    input.addEventListener('focus', () => render(''));
    input.addEventListener('input', () => { select.value = ''; validateChoice(); refreshName(); render(input.value); });
    input.addEventListener('keydown', event => {
      if (event.isComposing) return;
      if (event.key === 'Escape' && !options.hidden) { event.preventDefault(); event.stopPropagation(); close(); return; }
      if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
        event.preventDefault(); if (options.hidden) render(input.value); if (!matches.length) return;
        active = (active + (event.key === 'ArrowDown' ? 1 : -1) + matches.length) % matches.length;
        options.querySelectorAll('.ingredient-option').forEach((item, i) => item.classList.toggle('is-active', i === active));
        input.setAttribute('aria-activedescendant', `${listId}-option-${active}`); return;
      }
      if (event.key === 'Enter' && !options.hidden) { event.preventDefault(); if (active >= 0) choose(matches[active]); else if (matches.length === 1) choose(matches[0]); }
    });
    options.addEventListener('mousedown', event => event.preventDefault());
    options.addEventListener('click', event => { const option = event.target.closest('.ingredient-option'); if (option) choose(option); });
    input.addEventListener('blur', () => setTimeout(close, 120));
  };
  const reindex = () => [...list.children].forEach((row, i) => { row.querySelector('.ingredient-product-select').name = `Ingredientes[${i}].ProductoId`; row.querySelector('.ingredient-quantity').name = `Ingredientes[${i}].Cantidad`; row.querySelector(".combo-destino").name = `Ingredientes[${i}].DestinoCombo`; const mod = row.querySelector('.ingredient-modality'); if (mod) mod.name = `Ingredientes[${i}].ModalidadConsumo`; const opt = row.querySelector('.ingredient-optional'); if (opt) opt.name = `Ingredientes[${i}].EsOpcional`; setupPicker(row); });
  reindex();
  root.querySelector('#add-product-ingredient').addEventListener('click', () => { const row = template.content.firstElementChild.cloneNode(true); list.appendChild(row); reindex(); row.querySelector('.ingredient-search').focus(); });
  root.querySelector('#add-combo-component')?.addEventListener('click', () => {
    const row = template.content.firstElementChild.cloneNode(true);
    row.querySelector('.combo-destino').value = 'auto';
    const blank = [...list.children].find(item => !item.querySelector('.ingredient-search').value && !item.querySelector('.combo-destino').value);
    if (blank) blank.replaceWith(row);
    else list.appendChild(row);
    reindex();
    row.querySelector('.ingredient-search').focus();
    root.querySelector('#RequiereCocina').value = 'true';
  });
  list.addEventListener('click', event => { if (event.target.closest('.remove-product-ingredient')) { event.target.closest('.product-ingredient-row').remove(); reindex(); if (!list.children.length) root.querySelector('#add-product-ingredient').click(); } });
  type.addEventListener('change', update); update();
  return () => { if (photoUrl) URL.revokeObjectURL(photoUrl); };
};
if (document.getElementById('product-editor-form')) window.initProductEditor(document);
