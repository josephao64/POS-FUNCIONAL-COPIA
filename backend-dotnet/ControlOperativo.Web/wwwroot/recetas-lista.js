(() => {
    const dataNode = document.getElementById('recipes-workspace-data');
    if (!dataNode) return;
    let workspace;
    try { workspace = JSON.parse(dataNode.textContent || '{}'); }
    catch { return; }

    const recetasById = new Map((workspace.recetas || []).map(r => [r.id, r]));
    const productosVenta = workspace.productosVenta || [];
    const recetasProductos = (workspace.recetas || []).filter(r => !r.esSubreceta);
    const normalize = v => String(v || '').normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLocaleLowerCase().trim();
    const esc = v => String(v ?? '').replace(/[&<>"']/g, x => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[x]));
    const money = n => `Q ${Number(n || 0).toFixed(2)}`;

    // ---------- Lista: abrir la receta en el editor modal sin salir de la lista ----------
    // La búsqueda y los filtros de la tabla viven en list-view.js. Al abrir una fila se trae el
    // formulario del servidor (misma URL ?editar=) y se muestra en un diálogo; Cancelar lo retira
    // sin recargar y Guardar envía el formulario normal. Sin JavaScript el enlace abre la página.
    const app = document.getElementById('recipes-app');
    const editorSrc = document.getElementById('recipes-editor-src')?.getAttribute('href');
    let loadingEditor = false;

    async function openEditorInline(href, opener) {
        if (!editorSrc || !app || loadingEditor) { window.location.assign(href); return; }
        loadingEditor = true;
        opener?.setAttribute('aria-busy', 'true');
        try {
            const res = await fetch(href, { credentials: 'same-origin', headers: { 'X-Requested-With': 'fetch' } });
            if (!res.ok) throw new Error(String(res.status));
            const doc = new DOMParser().parseFromString(await res.text(), 'text/html');
            const modal = doc.getElementById('recipe-modal');
            if (!modal) throw new Error('sin editor');
            document.getElementById('recipe-modal')?.remove();
            document.getElementById('product-picker-modal')?.remove();
            const returnUrl = window.location.href;
            const imported = document.importNode(modal, true);
            imported.dataset.inline = 'true';
            imported.dataset.returnUrl = returnUrl;
            const picker = doc.getElementById('product-picker-modal');
            app.after(imported);
            if (picker) imported.after(document.importNode(picker, true));
            window.history.replaceState(null, '', href);
            lastOpener = opener;
            const script = document.createElement('script');
            script.src = editorSrc;
            document.body.append(script);
            script.addEventListener('load', () => script.remove());
        } catch {
            window.location.assign(href);
        } finally {
            loadingEditor = false;
            opener?.removeAttribute('aria-busy');
        }
    }

    let lastOpener = null;
    document.addEventListener('recipe-editor:closed', () => {
        const row = lastOpener?.closest('[data-lv-row]');
        (row && document.contains(row) ? row : lastOpener)?.focus();
    });

    document.addEventListener('click', e => {
        const link = e.target.closest('a.js-edit-recipe');
        if (!link || e.defaultPrevented || e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) return;
        e.preventDefault();
        openEditorInline(link.href, link);
    });

    // ---------- Modal: Asignar producto a receta ----------
    const assignProdModal = document.getElementById('assign-product-modal');
    const assignProdSearch = document.getElementById('assign-modal-product-search');
    const assignProdList = document.getElementById('assign-modal-product-list');
    const assignProdEmpty = document.getElementById('assign-modal-product-empty');
    const assignProdNote = document.getElementById('assign-product-mode-note');
    const assignSubmitForm = document.getElementById('assign-product-submit-form');
    const formRecId = document.getElementById('assign-form-recipe-id');
    const formProdId = document.getElementById('assign-form-product-id');
    const formDup = document.getElementById('assign-form-duplicate');
    const formPrevious = document.getElementById('assign-form-previous');
    let currentAssignRecipe = null;
    let currentDuplicateMode = false;

    function renderAssignProductOptions() {
        if (!assignProdList || !currentAssignRecipe) return;
        const q = normalize(assignProdSearch?.value || '');
        const available = productosVenta;
        const matches = available.filter(p => !q || normalize(`${p.nombre} ${p.codigo} ${p.categoria}`).includes(q));
        assignProdList.replaceChildren();
        for (const p of matches) {
            const isCurrent = p.id === currentAssignRecipe.productoId;
            const btn = document.createElement('button');
            btn.type = 'button';
            btn.className = 'rc-picker-item';
            btn.innerHTML = `<strong>${esc(p.nombre)}${isCurrent ? ' <small style="color:#2f6f73;">(Actual)</small>' : ''}</strong><span>${esc((p.tipo === 'Transformado' ? 'Preparado · ' : '') + (p.categoria || 'Sin categoría'))} · ${esc(p.unidad)} · ${money(p.precio)}</span>`;
            btn.addEventListener('click', () => {
                const previous = p.tieneReceta && !isCurrent ? p.recetaId : '';
                if (previous && !window.confirm(`Reemplazar ${p.recetaCodigo} (${p.recetaNombre}) por ${currentAssignRecipe.codigo} (${currentAssignRecipe.nombre}) en ${p.nombre}?`)) return;
                formPrevious.value = previous;
                formRecId.value = currentAssignRecipe.id;
                formProdId.value = p.id;
                formDup.value = currentDuplicateMode ? 'true' : 'false';
                assignSubmitForm.submit();
            });
            assignProdList.append(btn);
        }
        if (assignProdEmpty) assignProdEmpty.hidden = matches.length > 0;
    }

    document.addEventListener('click', e => {
        const btn = e.target.closest('.js-open-assign-product');
        if (btn) {
            currentAssignRecipe = recetasById.get(btn.dataset.recipeId);
            if (!currentAssignRecipe) return;
            currentDuplicateMode = btn.dataset.duplicate === 'true';
            document.getElementById('assign-product-title').textContent = currentDuplicateMode
                ? `Duplicar ${currentAssignRecipe.codigo} en otro producto`
                : `Asignar ${currentAssignRecipe.codigo} (${currentAssignRecipe.nombre})`;
            if (assignProdNote) {
                if (currentDuplicateMode) {
                    assignProdNote.hidden = false;
                    assignProdNote.textContent = `Se creará una copia de esta receta para el producto que elijas, conservando la asignación actual en ${currentAssignRecipe.productoNombre}.`;
                } else {
                    assignProdNote.hidden = true;
                }
            }
            if (assignProdSearch) assignProdSearch.value = '';
            renderAssignProductOptions();
            assignProdModal?.showModal();
            window.setTimeout(() => assignProdSearch?.focus(), 0);
            return;
        }

        const unassignBtn = e.target.closest('.js-unassign-recipe');
        if (unassignBtn && assignSubmitForm) {
            formPrevious.value = '';
            formRecId.value = unassignBtn.dataset.recipeId;
            formProdId.value = '';
            formDup.value = 'false';
            assignSubmitForm.submit();
        }
    });

    assignProdSearch?.addEventListener('input', renderAssignProductOptions);
    document.querySelector('.js-close-assign-product')?.addEventListener('click', () => assignProdModal?.close());
    assignProdModal?.addEventListener('click', e => { if (e.target === assignProdModal) assignProdModal.close(); });

    // ---------- Modal: Asignar receta existente a un producto (desde pestaña Asignar) ----------
    const assignRecModal = document.getElementById('assign-recipe-modal');
    const assignRecSearch = document.getElementById('assign-modal-recipe-search');
    const assignRecList = document.getElementById('assign-modal-recipe-list');
    const assignRecEmpty = document.getElementById('assign-modal-recipe-empty');
    let targetProductForRecipe = null;

    function renderAssignRecipeOptions() {
        if (!assignRecList || !targetProductForRecipe) return;
        const q = normalize(assignRecSearch?.value || '');
        const matches = recetasProductos.filter(r => !q || normalize(`${r.codigo} ${r.nombre} ${r.productoNombre}`).includes(q));
        // Primero recetas sin asignar, luego recetas ya asignadas (para duplicar y asignar)
        matches.sort((a, b) => Number(Boolean(a.productoId)) - Number(Boolean(b.productoId)));
        assignRecList.replaceChildren();
        for (const r of matches) {
            const alreadyAssigned = Boolean(r.productoId);
            const btn = document.createElement('button');
            btn.type = 'button';
            btn.className = 'rc-picker-item';
            btn.innerHTML = `
                <div style="display:flex;align-items:center;gap:6px;width:100%;justify-content:space-between;">
                    <span class="rc-code-chip">${esc(r.codigo)}</span>
                    <small style="color:${alreadyAssigned ? '#5b6b73' : '#1d6b44'};font-weight:700;">${alreadyAssigned ? 'Duplicar y asignar' : 'Disponible'}</small>
                </div>
                <strong>${esc(r.nombre)}</strong>
                <span>${alreadyAssigned ? `Actualmente en: ${esc(r.productoNombre)}` : `${(r.ingredientes || []).length} componente(s) · lista para asignar`}</span>`;
            btn.addEventListener('click', () => {
                const previous = targetProductForRecipe.recipeId;
                if (previous && previous !== r.id && !window.confirm(`Reemplazar ${targetProductForRecipe.recipeName} por ${r.codigo} (${r.nombre}) en ${targetProductForRecipe.name}?`)) return;
                formPrevious.value = previous || '';
                formRecId.value = r.id;
                formProdId.value = targetProductForRecipe.id;
                formDup.value = alreadyAssigned ? 'true' : 'false';
                assignSubmitForm.submit();
            });
            assignRecList.append(btn);
        }
        if (assignRecEmpty) assignRecEmpty.hidden = matches.length > 0;
    }

    document.addEventListener('click', e => {
        const btn = e.target.closest('.js-open-assign-recipe');
        if (!btn) return;
        targetProductForRecipe = { id: btn.dataset.productId, name: btn.dataset.productName, recipeId: btn.dataset.recipeId || '', recipeName: btn.dataset.recipeName || '' };
        document.getElementById('assign-recipe-title').textContent = `Asignar receta a ${targetProductForRecipe.name}`;
        if (assignRecSearch) assignRecSearch.value = '';
        renderAssignRecipeOptions();
        assignRecModal?.showModal();
        window.setTimeout(() => assignRecSearch?.focus(), 0);
    });

    assignRecSearch?.addEventListener('input', renderAssignRecipeOptions);
    document.querySelector('.js-close-assign-recipe')?.addEventListener('click', () => assignRecModal?.close());
    assignRecModal?.addEventListener('click', e => { if (e.target === assignRecModal) assignRecModal.close(); });

})();
