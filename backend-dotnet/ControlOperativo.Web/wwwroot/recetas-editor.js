(() => {
    const recipeModal = document.getElementById('recipe-modal');
    const dataNode = document.getElementById('recipes-workspace-data');
    if (!recipeModal || !dataNode) return;

    let workspace = {};
    try { workspace = JSON.parse(dataNode.textContent || '{}'); } catch { }

    const insumosBase = [...(workspace.insumosBase || [])];
    const subrecetasActivas = [...(workspace.subrecetasActivas || [])];
    const normalize = v => String(v || '').normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLocaleLowerCase().trim();
    const esc = v => String(v ?? '').replace(/[&<>"']/g, x => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[x]));
    const money = n => Number(n || 0) > 0 ? ` · Q ${Number(n).toFixed(2)}` : '';

    if (!recipeModal.open) recipeModal.showModal();

    const closeRecipe = () => {
        recipeModal.close();
        const url = new URL(window.location.href);
        url.searchParams.delete('crear');
        url.searchParams.delete('editar');
        url.searchParams.delete('productoId');
        window.location.assign(url.toString());
    };
    document.querySelector('.js-close-modal')?.addEventListener('click', closeRecipe);
    recipeModal.addEventListener('click', event => { if (event.target === recipeModal) closeRecipe(); });

    const ingredientList = document.getElementById('ingredient-list');
    const ingredientEmpty = document.getElementById('ingredient-empty-hint');
    const subrecipeList = document.getElementById('subrecipe-list');
    const subrecipeEmpty = document.getElementById('subrecipe-empty-hint');
    const liveSummary = document.getElementById('editor-live-summary');
    const isSubrecipeEditor = recipeModal.querySelector('input[name="EsSubreceta"]')?.value === 'true';

    function reindex(container, prefix) {
        if (!container) return;
        Array.from(container.children).forEach((row, index) => {
            const hiddenId = row.querySelector('input[type="hidden"]');
            const qtyInput = row.querySelector('input[type="number"]');
            const optSelect = row.querySelector('select[data-field="opcional"]');
            const route = row.querySelector('[data-combo-route]');
            if (route) route.name = `${prefix}[${index}].DestinoCombo`;
            if (hiddenId) hiddenId.name = `${prefix}[${index}].ProductoId`;
            if (qtyInput) qtyInput.name = `${prefix}[${index}].Cantidad`;
            if (optSelect) optSelect.name = `${prefix}[${index}].EsOpcional`;
        });
        updateSummary();
    }

    function updateSummary() {
        const ingCount = ingredientList ? ingredientList.children.length : 0;
        const subCount = subrecipeList ? subrecipeList.children.length : 0;
        if (ingredientEmpty) ingredientEmpty.hidden = ingCount > 0;
        if (subrecipeEmpty) subrecipeEmpty.hidden = subCount > 0;
        if (liveSummary) {
            if (!isSubrecipeEditor && subrecipeList) {
                const total = ingCount + subCount;
                const comboCount = ingredientList?.querySelectorAll('[data-combo-route]').length || 0;
                const elabCount = ingredientList ? ingredientList.querySelectorAll('[data-elaborado="true"]').length : 0;
                const optCount = recipeModal.querySelectorAll('select[data-field="opcional"]')
                    ? Array.from(recipeModal.querySelectorAll('select[data-field="opcional"]')).filter(s => s.value === 'true').length
                    : 0;
                const reqCount = Math.max(0, total - optCount);
                liveSummary.textContent = total > 0
                    ? `Composición actual: ${comboCount} producto(s) de combo · ${ingCount - comboCount} insumo(s)${elabCount > 0 ? ` (${elabCount} elaborado(s))` : ''} · ${subCount} subreceta(s) al momento · ${reqCount} obligatorio(s), ${optCount} opcional(es)`
                    : `Composición actual: 0 insumos · 0 subrecetas al momento`;
            } else {
                liveSummary.textContent = `Composición actual: ${ingCount} ingrediente(s) base`;
            }
        }
    }

    function hasComponent(container, id) {
        return Boolean(container?.querySelector(`[data-component-id="${CSS.escape(id)}"]`));
    }

    function hasAnyComponent(id) {
        return hasComponent(ingredientList, id) || hasComponent(subrecipeList, id);
    }

    function currentTargetProductId() {
        return recipeModal.querySelector('input[name="ProductoId"]')?.value || '';
    }

    const optionalControlHtml = () => `
            <label class="rc-opt-label">
                <span>En POS</span>
                <select data-field="opcional" class="rc-opt-select is-required" aria-label="Personalización en POS">
                    <option value="false" selected>Obligatorio</option>
                    <option value="true">Opcional</option>
                </select>
            </label>`;

    function addRoute(row, destination) {
        const label = document.getElementById('combo-route').content.firstElementChild.cloneNode(true);
        const route = label.querySelector('select');
        route.value = destination;
        if (!route.value) route.add(new Option('Área inactiva · cambiar destino', destination, true, true));
        row.querySelector('.rc-selected-meta').append(label);
    }

    const comboPicker = document.getElementById('combo-product');
    if (comboPicker && ingredientList) {
        for (const row of ingredientList.children) {
            if (row.dataset.destino) addRoute(row, row.dataset.destino);
        }
        reindex(ingredientList, 'Ingredientes');
        const products = [...comboPicker.options].slice(1);
        const search = document.getElementById('combo-search');
        const message = document.getElementById('combo-message');
        search.addEventListener('input', () => {
            const term = normalize(search.value);
            const results = products.filter(p => term.split(/\s+/).every(word => normalize(p.text).includes(word)));
            comboPicker.replaceChildren(new Option('Selecciona un producto', ''), ...results);
            comboPicker.selectedIndex = results.length === 1 && !results[0].disabled ? 1 : 0;
            message.textContent = results.length ? (results.every(p => p.disabled) ? 'Activa la receta del producto para agregarlo al combo.' : '') : 'Sin coincidencias. Los preparados requieren una receta activa.';
        });
        document.getElementById('combo-add').addEventListener('click', () => {
            const id = comboPicker.value;
            if (!id) return message.textContent = 'Selecciona un producto del catálogo.';
            if (currentTargetProductId() === id) return message.textContent = 'El combo no puede incluirse a sí mismo.';
            if (hasAnyComponent(id)) return message.textContent = 'Ya está en la lista. Ajusta su cantidad.';
            appendIngredientRow({ id, nombre: comboPicker.selectedOptions[0].text, combo: true });
            search.value = '';
            search.dispatchEvent(new Event('input'));
            message.textContent = 'Producto agregado. Revisa su cantidad y destino en la lista.';
        });
    }

    function appendIngredientRow(item) {
        if (!ingredientList || hasAnyComponent(item.id)) return;
        const isElaborated = Boolean(!isSubrecipeEditor && item.esElaborado);
        const row = document.createElement('div');
        row.className = isSubrecipeEditor ? 'rc-selected-row' : 'rc-selected-row has-opt';
        row.dataset.componentId = item.id;
        row.dataset.elaborado = isElaborated ? 'true' : 'false';
        row.innerHTML = `
            <input type="hidden" value="${esc(item.id)}" />
            <div class="rc-selected-meta">
                ${isElaborated ? `<span class="rc-code-chip">${esc(item.recetaCodigo || item.codigo || 'ELAB')}</span> ` : ''}
                <strong>${esc(item.nombre)}</strong>
                <small>${isElaborated ? 'Insumo elaborado · Descuenta existencia propia' : 'Insumo base'} · ${esc(item.unidad)}${money(item.costo)}</small>
            </div>
            <label class="rc-qty-label">
                <span>Cantidad</span>
                <input type="number" min="0.001" step="0.001" required value="1" />
            </label>
            ${isSubrecipeEditor ? '' : optionalControlHtml()}
            <button type="button" class="recipe-remove" aria-label="Quitar ingrediente">×</button>`;
        if (item.combo) {
            row.querySelector('small').textContent = 'Producto del combo';
            addRoute(row, 'auto');
        }
        ingredientList.append(row);
        reindex(ingredientList, 'Ingredientes');
        row.querySelector('input[type="number"]')?.focus();
        row.querySelector('input[type="number"]')?.select();
    }

    function appendSubrecipeRow(sub) {
        if (!subrecipeList || hasAnyComponent(sub.productoId)) return;
        const preview = (sub.ingredientes || []).map(si => `${si.cantidad} ${si.unidad} ${si.nombre}`).join(' · ');
        const row = document.createElement('div');
        row.className = 'rc-selected-row is-sub has-opt';
        row.dataset.componentId = sub.productoId;
        row.innerHTML = `
            <input type="hidden" value="${esc(sub.productoId)}" />
            <div class="rc-selected-meta">
                <span class="rc-code-chip is-sub">${esc(sub.codigo || 'SUB')}</span>
                <strong>${esc(sub.nombre)}</strong>
                <small>Subreceta al momento · Descuenta ingredientes · ${esc(sub.unidad)} (rinde ${esc(sub.rendimiento)})</small>
                ${preview ? `<small class="rc-sub-preview">Ingredientes a descontar: ${esc(preview)}</small>` : ''}
            </div>
            <label class="rc-qty-label">
                <span>Cantidad</span>
                <input type="number" min="0.001" step="0.001" required value="1" />
            </label>
            ${optionalControlHtml()}
            <button type="button" class="recipe-remove" aria-label="Quitar receta de insumo">×</button>`;
        subrecipeList.append(row);
        reindex(subrecipeList, 'Subrecetas');
        row.querySelector('input[type="number"]')?.focus();
        row.querySelector('input[type="number"]')?.select();
    }

    const handleOptionalChange = e => {
        const select = e.target.closest('select[data-field="opcional"]');
        if (!select) return;
        const isOpt = select.value === 'true';
        select.classList.toggle('is-optional', isOpt);
        select.classList.toggle('is-required', !isOpt);
        updateSummary();
    };
    ingredientList?.addEventListener('change', handleOptionalChange);
    subrecipeList?.addEventListener('change', handleOptionalChange);

    ingredientList?.addEventListener('click', e => {
        const btn = e.target.closest('.recipe-remove');
        if (!btn) return;
        btn.closest('.rc-selected-row')?.remove();
        reindex(ingredientList, 'Ingredientes');
    });
    subrecipeList?.addEventListener('click', e => {
        const btn = e.target.closest('.recipe-remove');
        if (!btn) return;
        btn.closest('.rc-selected-row')?.remove();
        reindex(subrecipeList, 'Subrecetas');
    });

    // ---------- Buscador vivo de Insumos Base ----------
    const ingSearch = document.getElementById('ingredient-live-search');
    const ingDropdown = document.getElementById('ingredient-live-results');

    function renderIngDropdown(query = '') {
        if (!ingDropdown) return;
        const q = normalize(query);
        const targetId = currentTargetProductId();
        const matches = insumosBase
            .filter(item => item.id !== targetId)
            .filter(item => !isSubrecipeEditor || !item.esElaborado)
            .filter(item => !hasAnyComponent(item.id))
            .filter(item => !q || normalize(`${item.nombre} ${item.codigo} ${item.recetaCodigo || ''} ${item.unidad} ${item.esElaborado ? 'elaborado' : 'base'}`).includes(q))
            .slice(0, 40);
        ingDropdown.replaceChildren();
        if (matches.length === 0) {
            const empty = document.createElement('div');
            empty.className = 'rc-combo-empty';
            empty.textContent = q ? 'No hay insumos que coincidan. Puedes crear uno arriba con "+ Nuevo insumo rápido".' : 'Todos los insumos disponibles ya fueron agregados.';
            ingDropdown.append(empty);
        } else {
            for (const item of matches) {
                const isElab = Boolean(!isSubrecipeEditor && item.esElaborado);
                const opt = document.createElement('button');
                opt.type = 'button';
                opt.className = 'rc-combo-opt';
                opt.innerHTML = isElab
                    ? `<span><strong><span class="rc-code-chip">${esc(item.recetaCodigo || item.codigo || 'ELAB')}</span> ${esc(item.nombre)}</strong><small>Insumo elaborado · Descuenta stock · ${esc(item.unidad)}${money(item.costo)}</small></span><span style="color:#2f6f73;font-weight:700;font-size:12px;">＋ Añadir</span>`
                    : `<span><strong>${esc(item.nombre)}</strong><small>${esc(item.codigo ? `${item.codigo} · ` : '')}${esc(item.unidad)}${money(item.costo)}</small></span><span style="color:#2f6f73;font-weight:700;font-size:12px;">＋ Añadir</span>`;
                opt.addEventListener('mousedown', ev => ev.preventDefault());
                opt.addEventListener('click', () => {
                    appendIngredientRow(item);
                    ingSearch.value = '';
                    ingDropdown.hidden = true;
                });
                ingDropdown.append(opt);
            }
        }
        ingDropdown.hidden = false;
    }

    ingSearch?.addEventListener('focus', () => renderIngDropdown(ingSearch.value));
    ingSearch?.addEventListener('input', () => renderIngDropdown(ingSearch.value));
    ingSearch?.addEventListener('blur', () => window.setTimeout(() => { if (ingDropdown) ingDropdown.hidden = true; }, 140));

    // ---------- Buscador vivo de Recetas de Insumos (Subrecetas) ----------
    const subSearch = document.getElementById('subrecipe-live-search');
    const subDropdown = document.getElementById('subrecipe-live-results');

    function renderSubDropdown(query = '') {
        if (!subDropdown) return;
        const q = normalize(query);
        const targetId = currentTargetProductId();
        const matches = subrecetasActivas
            .filter(sub => sub.productoId !== targetId && !hasAnyComponent(sub.productoId))
            .filter(sub => !q || normalize(`${sub.codigo} ${sub.nombre} ${sub.unidad}`).includes(q))
            .slice(0, 30);
        subDropdown.replaceChildren();
        if (matches.length === 0) {
            const empty = document.createElement('div');
            empty.className = 'rc-combo-empty';
            empty.textContent = subrecetasActivas.length === 0
                ? 'Aún no hay recetas de insumos activas. Créalas en "Recetas de insumos".'
                : 'No hay subrecetas disponibles (o ya fue agregada como insumo elaborado).';
            subDropdown.append(empty);
        } else {
            for (const sub of matches) {
                const preview = (sub.ingredientes || []).slice(0, 3).map(si => si.nombre).join(', ');
                const opt = document.createElement('button');
                opt.type = 'button';
                opt.className = 'rc-combo-opt';
                opt.innerHTML = `<span><strong><span class="rc-code-chip is-sub">${esc(sub.codigo || 'SUB')}</span> ${esc(sub.nombre)}</strong><small>Al momento · ${esc(sub.unidad)} · Rinde ${esc(sub.rendimiento)}${preview ? ` · Descuenta: ${esc(preview)}` : ''}</small></span><span style="color:#584299;font-weight:700;font-size:12px;">＋ Añadir</span>`;
                opt.addEventListener('mousedown', ev => ev.preventDefault());
                opt.addEventListener('click', () => {
                    appendSubrecipeRow(sub);
                    subSearch.value = '';
                    subDropdown.hidden = true;
                });
                subDropdown.append(opt);
            }
        }
        subDropdown.hidden = false;
    }

    subSearch?.addEventListener('focus', () => renderSubDropdown(subSearch.value));
    subSearch?.addEventListener('input', () => renderSubDropdown(subSearch.value));
    subSearch?.addEventListener('blur', () => window.setTimeout(() => { if (subDropdown) subDropdown.hidden = true; }, 140));

    // ---------- Crear insumo rápido inline ----------
    const toggleQuickInsumo = document.getElementById('toggle-quick-insumo');
    const quickInsumoPanel = document.getElementById('quick-insumo-panel');
    const quickInsumoName = document.getElementById('quick-insumo-name');
    const quickInsumoUnit = document.getElementById('quick-insumo-unit');
    const quickInsumoSave = document.getElementById('quick-insumo-save');
    const quickInsumoMsg = document.getElementById('quick-insumo-msg');
    const quickToken = document.querySelector('#recipes-quick-token input[name="__RequestVerificationToken"]')?.value || '';

    toggleQuickInsumo?.addEventListener('click', () => {
        if (!quickInsumoPanel) return;
        quickInsumoPanel.hidden = !quickInsumoPanel.hidden;
        if (!quickInsumoPanel.hidden) quickInsumoName?.focus();
    });

    quickInsumoSave?.addEventListener('click', async () => {
        const nombre = (quickInsumoName?.value || '').trim();
        const unidad = quickInsumoUnit?.value || 'Unidad';
        if (!nombre) { if (quickInsumoMsg) quickInsumoMsg.textContent = 'Escribe el nombre del insumo.'; return; }
        quickInsumoSave.disabled = true;
        if (quickInsumoMsg) quickInsumoMsg.textContent = 'Creando…';
        try {
            const body = new URLSearchParams({ __RequestVerificationToken: quickToken, Nombre: nombre, Unidad: unidad, Tipo: 'Insumo' });
            const res = await fetch('/productos/recetas/producto-rapido', { method: 'POST', body, headers: { Accept: 'application/json' } });
            const data = await res.json();
            if (!res.ok) throw new Error(data.message || 'No se pudo crear el insumo.');
            const created = { id: data.id, nombre: data.nombre, codigo: '', unidad: data.unidad, costo: 0 };
            insumosBase.unshift(created);
            appendIngredientRow(created);
            if (quickInsumoName) quickInsumoName.value = '';
            if (quickInsumoMsg) quickInsumoMsg.textContent = `✓ ${data.nombre} añadido`;
            window.setTimeout(() => { if (quickInsumoPanel) quickInsumoPanel.hidden = true; if (quickInsumoMsg) quickInsumoMsg.textContent = ''; }, 900);
        } catch (err) {
            if (quickInsumoMsg) quickInsumoMsg.textContent = err.message || 'Error al crear insumo.';
        } finally {
            quickInsumoSave.disabled = false;
        }
    });

    // ---------- Picker opcional de Producto de venta ----------
    const picker = document.getElementById('product-picker-modal');
    const openPicker = document.getElementById('open-product-picker');
    const clearPicker = document.getElementById('clear-product-picker');
    const closePicker = document.getElementById('close-product-picker');
    const pickerSearch = document.getElementById('product-picker-search');
    const pickerList = document.getElementById('product-picker-list');
    const pickerEmpty = document.getElementById('product-picker-empty');
    const productId = document.getElementById('recipe-product-id');
    const productDisplay = document.getElementById('recipe-product-display');
    const recipeNameInput = document.getElementById('editor-recipe-name');

    const selectProduct = (id, name, unit) => {
        if (productId) productId.value = id;
        if (productDisplay) productDisplay.value = `${name} · ${unit}`;
        if (clearPicker) clearPicker.hidden = false;
        if (recipeNameInput && !recipeNameInput.value.trim()) recipeNameInput.value = name;
        picker?.close();
    };

    clearPicker?.addEventListener('click', () => {
        if (productId) productId.value = '';
        if (productDisplay) productDisplay.value = '';
        clearPicker.hidden = true;
    });

    openPicker?.addEventListener('click', () => {
        picker?.showModal();
        window.setTimeout(() => pickerSearch?.focus(), 0);
    });
    closePicker?.addEventListener('click', () => picker?.close());
    picker?.addEventListener('click', event => { if (event.target === picker) picker.close(); });
    pickerList?.addEventListener('click', event => {
        const item = event.target.closest('.product-picker-item');
        if (!item) return;
        selectProduct(item.dataset.productId, item.dataset.productName, item.dataset.productUnit);
    });
    pickerSearch?.addEventListener('input', () => {
        const query = normalize(pickerSearch.value);
        let visible = 0;
        pickerList?.querySelectorAll('.product-picker-item').forEach(item => {
            const matches = !query || normalize(item.textContent).includes(query);
            item.hidden = !matches;
            if (matches) visible += 1;
        });
        if (pickerEmpty) pickerEmpty.hidden = visible !== 0;
    });

    const quickProductForm = document.getElementById('quick-product-form');
    const quickFeedback = document.getElementById('quick-product-feedback');
    quickProductForm?.addEventListener('submit', async event => {
        event.preventDefault();
        const submit = quickProductForm.querySelector('button[type="submit"]');
        submit.disabled = true;
        if (quickFeedback) quickFeedback.textContent = 'Agregando producto…';
        try {
            const response = await fetch(quickProductForm.action, {
                method: 'POST',
                body: new URLSearchParams(new FormData(quickProductForm)),
                headers: { Accept: 'application/json' }
            });
            const data = await response.json();
            if (!response.ok) throw new Error(data.message || 'No fue posible crear el producto.');
            const item = document.createElement('button');
            item.type = 'button';
            item.className = 'product-picker-item';
            item.dataset.productId = data.id;
            item.dataset.productName = data.nombre;
            item.dataset.productUnit = data.unidad;
            item.innerHTML = `<strong>${esc(data.nombre)}</strong><span>${esc(data.unidad)} · pendiente de completar</span>`;
            pickerList?.prepend(item);
            selectProduct(data.id, data.nombre, data.unidad);
            quickProductForm.reset();
        } catch (error) {
            if (quickFeedback) quickFeedback.textContent = error.message || 'No fue posible crear el producto.';
        } finally {
            submit.disabled = false;
        }
    });

    updateSummary();
})();
