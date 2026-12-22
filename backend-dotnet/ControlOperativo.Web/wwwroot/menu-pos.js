(() => {
    const grid = document.getElementById('mp-grid-view');
    if (!grid) return;

    const table = document.getElementById('mp-table-view');
    const search = document.getElementById('menu-query');
    const clear = document.getElementById('mp-search-clear');
    const categories = document.getElementById('mp-categories-dialog');
    const price = document.getElementById('mp-price-dialog');
    const app = document.getElementById('menu-pos-app');
    const list = table.querySelector('tbody');
    const status = document.getElementById('mp-catalog-status');
    const toast = document.getElementById('mp-toast');
    const count = document.getElementById('mp-results-count');
    const empty = document.getElementById('mp-empty-state');
    const categoryPicker = document.getElementById('mp-category-picker');
    const categoryPickerToggle = document.getElementById('mp-category-picker-toggle');
    const categoryPickerMenu = document.getElementById('mp-category-picker-menu');
    const categoryPickerSearch = document.getElementById('mp-category-picker-search');
    const categoryPickerLabel = document.getElementById('mp-category-picker-label');
    const categoryPickerEmpty = document.getElementById('mp-category-picker-empty');
    const selectAll = document.getElementById('mp-select-all');
    const bulkToolbar = document.getElementById('mp-bulk-toolbar');
    const selectedCount = document.getElementById('mp-selected-count');
    const bulkCategory = document.getElementById('mp-bulk-category');
    const bulkDialog = document.getElementById('mp-bulk-confirm-dialog');
    const bulkMessage = document.getElementById('mp-bulk-confirm-message');
    const bulkConfirmCount = document.getElementById('mp-bulk-confirm-count');
    const bulkConfirmError = document.getElementById('mp-bulk-confirm-error');
    const bulkConfirmButton = document.getElementById('mp-bulk-confirm-submit');
    const pager = document.getElementById('mp-page-controls');
    const pageLabel = document.getElementById('mp-page-label');
    const pageButtons = [...pager.querySelectorAll('[data-menu-page]')];
    const resetFiltersBtn = document.getElementById('mp-reset-filters');
    const size = 36;
    const viewCache = new Map();
    const lastRenderedKey = new Map();
    const defaultStatus = app.dataset.defaultStatus || 'visible';
    const changes = window.BroadcastChannel ? new BroadcastChannel('sistemi-menu-pos') : null;
    const filters = { catFilter: '__all__', typeFilter: 'sellable', statusFilter: defaultStatus, viewMode: 'grid' };
    const selector = { catFilter: 'cat-filter', typeFilter: 'type-filter', statusFilter: 'status-filter', viewMode: 'view-mode' };
    const controls = Object.entries(selector).map(([key, attr]) => [key, [...app.querySelectorAll(`[data-${attr}]`)].filter(button => !button.matches('[data-category-option]'))]);
    const normalize = value => value.normalize('NFD').replace(/\p{M}/gu, '').toLocaleLowerCase('es').trim();
    const categoryNames = new Map([...app.querySelectorAll('[data-cat-chip-name]')].map(chip => [
        chip.dataset.catChipName.toLocaleLowerCase('es'), chip.dataset.catChipName
    ]));
    const categoryOptions = [...categoryNames.values()];
    const catalog = JSON.parse(document.getElementById('mp-catalog-data').textContent);
    document.getElementById('mp-catalog-data').remove();
    const byId = new Map(catalog.map(product => [product.id, product]));
    const updateSearch = product => {
        product.category = categoryNames.get(product.category.toLocaleLowerCase('es')) || '';
        product.search = normalize([product.name, product.code, product.category].join(' '));
    };
    function populateCategoryOptions(select) {
        if (select.dataset.categoryOptionsLoaded === 'true') return;
        const selected = select.value;
        const names = [...categoryOptions];
        if (selected && !names.some(name => name.toLocaleLowerCase('es') === selected.toLocaleLowerCase('es'))) names.unshift(selected);
        select.replaceChildren(new Option('Sin categoría', ''), ...names.map(name => new Option(name, name)));
        select.value = selected;
        select.dataset.categoryOptionsLoaded = 'true';
    }
    catalog.forEach(updateSearch);
    if (!catalog.some(p => p.type !== 'Insumo')) filters.typeFilter = 'all';
    let page = 0;
    let pending;
    let searchTimer;
    const saving = new Set();
    const dirty = new Set();
    const selectedIds = new Set();
    let pendingBulkAction = null;

    function showStatus(message) {
        status.textContent = message;
        status.hidden = !message;
    }

    function matchesStatus(p, statusFilter) {
        if (statusFilter === 'all') return true;
        if (statusFilter === 'visible') return p.type === 'Insumo' ? p.active : Boolean(p.enabledInPos);
        if (statusFilter === 'hidden') return p.type === 'Insumo' ? !p.active : !p.enabledInPos;
        if (statusFilter === 'branch-price') return Boolean(p.localPrice);
        return true;
    }

    function refreshCounts() {
        const totals = { sellable: 0, visible: 0, hidden: 0, 'branch-price': 0, uncategorized: 0 };
        const byCategory = new Map();
        let scopedTotal = 0;
        for (const p of catalog) {
            if (p.type === 'Insumo') continue;
            totals.sellable++;
            if (p.enabledInPos) totals.visible++;
            else totals.hidden++;
            if (p.localPrice) totals['branch-price']++;
            if (matchesStatus(p, filters.statusFilter)) {
                scopedTotal++;
                if (!p.category) totals.uncategorized++;
                byCategory.set(p.category, (byCategory.get(p.category) || 0) + 1);
            }
        }
        for (const [key, value] of Object.entries(totals)) {
            const item = app.querySelector(`[data-kpi="${key}"]`);
            if (item) item.textContent = value;
        }
        for (const item of app.querySelectorAll('[data-cat-count]')) {
            const key = item.dataset.catCount;
            item.textContent = key === '__all__' ? scopedTotal : byCategory.get(key === '__none__' ? '' : key) || 0;
        }
        categoryPickerMenu?.querySelectorAll('[data-cat-hidden-pos="true"]').forEach(option => {
            const shouldHide = filters.statusFilter === 'visible' && option.dataset.catFilter !== filters.catFilter;
            option.hidden = shouldHide;
        });
        syncCategoryPicker();
    }

    function getFilteredProducts() {
        const query = normalize(search.value);
        const { catFilter, typeFilter, statusFilter } = filters;
        return catalog.filter(p => {
            const categoryMatches = catFilter === '__all__' || (catFilter === '__none__' ? !p.category : p.category === catFilter);
            const typeMatches = typeFilter === 'all' || (typeFilter === 'sellable' ? p.type !== 'Insumo' : p.type === typeFilter);
            const statusMatches = matchesStatus(p, statusFilter);
            return categoryMatches && typeMatches && statusMatches && p.search.includes(query);
        });
    }

    function syncSelectionUI(products = getFilteredProducts()) {
        const selectable = products.filter(product => product.type !== 'Insumo');
        const selectedInFilter = selectable.filter(product => selectedIds.has(product.id)).length;
        if (selectAll) {
            selectAll.checked = selectable.length > 0 && selectedInFilter === selectable.length;
            selectAll.indeterminate = selectedInFilter > 0 && selectedInFilter < selectable.length;
            selectAll.disabled = selectable.length === 0;
            selectAll.setAttribute('aria-label', `Seleccionar los ${selectable.length} productos filtrados`);
        }
        bulkToolbar.hidden = selectedIds.size === 0;
        selectedCount.textContent = String(selectedIds.size);
        const destination = filters.viewMode === 'grid' ? grid : list;
        destination.querySelectorAll('[data-select-product]').forEach(input => {
            input.checked = selectedIds.has(input.value);
            input.closest('[data-product-item], [data-product-row]')?.classList.toggle('is-selected', input.checked);
        });
    }

    function openBulkConfirmation(action) {
        if (selectedIds.size === 0) return;
        if (action === 'assign-category' && !bulkCategory.value) {
            toast.textContent = 'Selecciona una categoría antes de asignarla.';
            toast.hidden = false;
            bulkCategory.focus();
            return;
        }
        const categoryName = bulkCategory.selectedOptions[0]?.textContent;
        const descriptions = {
            'assign-category': `Asignar la categoría “${categoryName}” a`,
            'remove-category': 'Quitar la categoría de',
            activate: 'Activar en el menú',
            deactivate: 'Desactivar del menú'
        };
        pendingBulkAction = action;
        bulkMessage.textContent = `${descriptions[action]} ${selectedIds.size} ${selectedIds.size === 1 ? 'producto' : 'productos'} en ${app.dataset.branchName}.`;
        bulkConfirmCount.textContent = String(selectedIds.size);
        bulkConfirmError.hidden = true;
        bulkConfirmButton.disabled = false;
        bulkDialog.showModal();
    }

    async function confirmBulkAction() {
        if (!pendingBulkAction || selectedIds.size === 0) return;
        const token = document.querySelector('#mp-bulk-antiforgery input[name="__RequestVerificationToken"]')?.value || '';
        bulkConfirmButton.disabled = true;
        bulkConfirmError.hidden = true;
        try {
            const response = await fetch('/productos/menu-pos/acciones-masivas', {
                method: 'POST',
                headers: { 'Content-Type': 'application/json', 'RequestVerificationToken': token, Accept: 'application/json' },
                body: JSON.stringify({
                    accion: pendingBulkAction,
                    sucursalId: app.dataset.branch,
                    productoIds: [...selectedIds],
                    categoria: bulkCategory.value || null
                })
            });
            const result = await response.json().catch(() => { throw new Error('No se pudo confirmar el cambio. Recarga el menú y verifica la selección.'); });
            if (!response.ok || !result.ok) throw new Error(result.message || 'No se pudo aplicar el cambio masivo.');

            for (const item of result.items) {
                const product = byId.get(item.id);
                if (!product) continue;
                Object.assign(product, {
                    category: item.categoria, visible: item.vendible, disponible: item.disponibleMenu,
                    hiddenCategory: item.categoriaOcultaPos, enabledInPos: item.visibleEnSucursal
                });
                updateSearch(product);
                dirty.add(item.id);
            }
            changes?.postMessage(app.dataset.branch);
            selectedIds.clear();
            bulkCategory.value = '';
            bulkDialog.close();
            pendingBulkAction = null;
            viewCache.clear();
            lastRenderedKey.clear();
            refreshCounts();
            await render({ reset: false });
            toast.textContent = result.message || 'Cambios aplicados al menú de la sucursal.';
            toast.hidden = false;
        } catch (error) {
            bulkConfirmError.textContent = error.message;
            bulkConfirmError.hidden = false;
        } finally {
            bulkConfirmButton.disabled = false;
        }
    }

    selectAll?.addEventListener('change', () => {
        const filtered = getFilteredProducts().filter(product => product.type !== 'Insumo');
        for (const product of filtered) {
            if (selectAll.checked) selectedIds.add(product.id);
            else selectedIds.delete(product.id);
        }
        syncSelectionUI(filtered);
    });
    document.getElementById('mp-clear-selection')?.addEventListener('click', () => {
        selectedIds.clear();
        syncSelectionUI();
    });
    app.addEventListener('change', event => {
        if (event.target.matches('[data-select-product]')) {
            if (event.target.checked) selectedIds.add(event.target.value);
            else selectedIds.delete(event.target.value);
            syncSelectionUI();
            return;
        }
        if (event.target.matches('.js-cat-select-form select')) event.target.form.requestSubmit();
    });
    app.querySelectorAll('[data-bulk-action]').forEach(button => button.addEventListener('click', () => openBulkConfirmation(button.dataset.bulkAction)));
    bulkConfirmButton?.addEventListener('click', confirmBulkAction);
    bulkDialog?.querySelectorAll('[data-close-bulk-dialog]').forEach(button => button.addEventListener('click', () => {
        bulkDialog.close();
        pendingBulkAction = null;
    }));

    function closeCategoryPicker({ restoreFocus = false } = {}) {
        if (!categoryPickerMenu || categoryPickerMenu.hidden) return;
        categoryPickerMenu.hidden = true;
        categoryPickerToggle.setAttribute('aria-expanded', 'false');
        categoryPickerSearch.value = '';
        categoryPickerMenu.querySelectorAll('[data-category-option]').forEach(option => { option.hidden = false; });
        categoryPickerEmpty.hidden = true;
        if (restoreFocus) categoryPickerToggle.focus();
    }

    function syncCategoryPicker() {
        if (!categoryPicker) return;
        const selected = categoryPickerMenu.querySelector(`[data-category-option][data-cat-filter="${CSS.escape(filters.catFilter)}"]`);
        if (selected) {
            categoryPickerLabel.textContent = selected.dataset.categoryLabel;
            const selectedCount = selected.querySelector('.mp-chip-count')?.textContent ?? '0';
            categoryPickerToggle.querySelector('.mp-chip-count').textContent = selectedCount;
        }
        categoryPickerMenu.querySelectorAll('[data-category-option]').forEach(option => {
            const active = option.dataset.catFilter === filters.catFilter;
            option.classList.toggle('is-selected', active);
            option.setAttribute('aria-selected', String(active));
        });
    }

    categoryPickerToggle?.addEventListener('click', () => {
        const opening = categoryPickerMenu.hidden;
        categoryPickerMenu.hidden = !opening;
        categoryPickerToggle.setAttribute('aria-expanded', String(opening));
        if (opening) {
            categoryPickerSearch.value = '';
            categoryPickerMenu.querySelectorAll('[data-category-option]').forEach(option => {
                const isHiddenCat = option.dataset.catHiddenPos === 'true' && filters.statusFilter === 'visible' && option.dataset.catFilter !== filters.catFilter;
                option.hidden = isHiddenCat;
            });
            categoryPickerEmpty.hidden = true;
            categoryPickerSearch.focus();
        }
    });
    categoryPickerSearch?.addEventListener('input', () => {
        const query = normalize(categoryPickerSearch.value);
        let visible = 0;
        categoryPickerMenu.querySelectorAll('[data-category-option]').forEach(option => {
            const blockedByStatus = option.dataset.catHiddenPos === 'true' && filters.statusFilter === 'visible' && option.dataset.catFilter !== filters.catFilter;
            const matches = !blockedByStatus && normalize(option.dataset.categoryLabel).includes(query);
            option.hidden = !matches;
            if (matches) visible++;
        });
        categoryPickerEmpty.hidden = visible !== 0;
    });
    categoryPickerSearch?.addEventListener('keydown', event => {
        if (event.key === 'Escape') {
            event.preventDefault();
            closeCategoryPicker({ restoreFocus: true });
        }
    });

    async function render({ reset = true } = {}) {
        clearTimeout(searchTimer);
        if (reset) page = 0;
        pending?.abort();
        const request = new AbortController();
        pending = request;
        const query = normalize(search.value);
        clear.hidden = !query;
        if (resetFiltersBtn) {
            resetFiltersBtn.hidden = !(query || filters.catFilter !== '__all__' || filters.typeFilter !== 'sellable' || filters.statusFilter !== 'visible');
        }
        const { viewMode } = filters;
        refreshCounts();
        const matches = getFilteredProducts();
        const pageCount = Math.max(1, Math.ceil(matches.length / size));
        page = Math.min(page, pageCount - 1);
        const items = matches.slice(page * size, (page + 1) * size);
        const destination = viewMode === 'grid' ? grid : list;
        const other = viewMode === 'grid' ? list : grid;
        const pageKey = items.map(product => product.id).join('|');
        const cached = viewCache.get(viewMode);
        const existing = cached?.key === pageKey
            ? new Map(cached.nodes)
            : new Map([...destination.children].map(node => [node.dataset.productId, node]));
        const missing = items.filter(p => !existing.has(p.id) || dirty.has(p.id));
        count.textContent = `Mostrando ${matches.length} productos`;
        empty.hidden = matches.length !== 0;
        pager.hidden = pageCount < 2;
        pageLabel.textContent = `Página ${page + 1} de ${pageCount}`;
        pageButtons[0].disabled = page === 0;
        pageButtons[1].disabled = page + 1 >= pageCount;
        for (const [key, buttons] of controls) {
            for (const button of buttons) {
                const active = button.dataset[key] === filters[key];
                button.classList.toggle('is-active', active);
                button.setAttribute('aria-pressed', String(active));
            }
        }
        const needsLoading = missing.length > 0;
        showStatus(needsLoading ? 'Cargando productos…' : '');
        destination.setAttribute('aria-busy', String(needsLoading));
        other.removeAttribute('aria-busy');
        try {
            if (needsLoading) {
                const params = new URLSearchParams({ sucursalId: app.dataset.branch, modo: viewMode });
                missing.forEach(p => params.append('ids', p.id));
                const res = await fetch('/productos/menu-pos/items?' + params, { signal: request.signal });
                if (!res.ok || res.redirected) throw new Error('No se pudieron cargar los productos. Vuelve a aplicar el filtro.');
                const html = await res.text();
                if (request.signal.aborted) return;
                const range = document.createRange();
                range.selectNodeContents(destination);
                const fragment = range.createContextualFragment(html);
                for (const item of fragment.children) {
                    existing.set(item.dataset.productId, item);
                    dirty.delete(item.dataset.productId);
                }
            }
            const desired = items.map(p => existing.get(p.id)).filter(Boolean);
            const desiredSet = new Set(desired);
            for (const node of [...destination.children]) if (!desiredSet.has(node)) node.remove();
            desired.forEach((node, i) => {
                if (destination.children[i] !== node) destination.insertBefore(node, destination.children[i] || null);
            });
            const otherMode = viewMode === 'grid' ? 'table' : 'grid';
            const otherNodes = new Map([...other.children].map(node => [node.dataset.productId, node]));
            if (otherNodes.size && lastRenderedKey.has(otherMode)) {
                viewCache.set(otherMode, { key: lastRenderedKey.get(otherMode), nodes: otherNodes });
            }
            other.replaceChildren();
            viewCache.set(viewMode, { key: pageKey, nodes: new Map(desired.map(node => [node.dataset.productId, node])) });
            lastRenderedKey.set(viewMode, pageKey);
            grid.hidden = viewMode !== 'grid';
            table.hidden = viewMode !== 'table';
            syncSelectionUI(matches);
            showStatus('');
        } catch (error) {
            if (!request.signal.aborted) showStatus(error.message);
        } finally {
            if (!request.signal.aborted) destination.removeAttribute('aria-busy');
        }
    }

    app.addEventListener('focusin', event => {
        const select = event.target.closest('select[data-lazy-category-options]');
        if (select) populateCategoryOptions(select);
    });
    app.addEventListener('submit', async event => {
        const form = event.target;
        if (!form.matches('.js-menu-item-form, .js-cat-select-form, .js-price-form, .js-reset-price-form, .js-global-price-form, #mp-modal-price-form, .js-menu-config-form')) return;
        event.preventDefault();
        if (form.matches('.js-global-price-form') && !window.confirm(form.dataset.confirm || '¿Guardar este precio como precio global para todas las sucursales?')) return;
        const id = form.closest('[data-product-id]')?.dataset.productId || form.dataset.productId;
        const product = byId.get(id);
        if (!product || saving.has(id)) return;
        const data = new FormData(form);
        const fields = [...form.elements].filter(input => !input.disabled);
        saving.add(id);
        fields.forEach(input => { input.disabled = true; });
        form.setAttribute('aria-busy', 'true');
        toast.textContent = 'Guardando…';
        toast.hidden = false;
        try {
            const res = await fetch(form.action, { method: 'POST', body: data, headers: { Accept: 'application/json' } });
            const result = res.headers.get('content-type')?.includes('application/json') ? await res.json() : null;
            if (!res.ok || !result) throw new Error(result?.message || 'No se pudo guardar el producto.');
            Object.assign(product, {
                category: result.categoria,
                visible: result.vendible,
                disponible: result.disponibleMenu ?? product.disponible,
                hiddenCategory: result.categoriaOcultaPos ?? product.hiddenCategory,
                enabledInPos: result.visibleEnSucursal ?? (product.active && result.vendible && (result.disponibleMenu ?? product.disponible) !== false && !(result.categoriaOcultaPos ?? product.hiddenCategory)),
                price: result.precioVenta,
                localPrice: result.precioDeSucursal,
                order: result.ordenMenu
            });
            updateSearch(product);
            if (form.id === 'mp-modal-price-form') price.close();
            catalog.sort((a, b) => a.order - b.order || a.name.localeCompare(b.name, 'es'));
            refreshCounts();
            viewCache.clear();
            lastRenderedKey.clear();
            changes?.postMessage(app.dataset.branch);
            dirty.add(id);
            await render({ reset: false });
            toast.textContent = result.message || 'Cambios guardados.';
        } catch (error) {
            if (form.matches('.js-cat-select-form')) form.querySelector('select').value = product.category;
            toast.textContent = error.message;
        } finally {
            fields.forEach(input => { input.disabled = false; });
            form.removeAttribute('aria-busy');
            saving.delete(id);
        }
    });
    search.addEventListener('input', () => {
        clearTimeout(searchTimer);
        searchTimer = setTimeout(render, 140);
    });
    document.getElementById('mp-search-form').addEventListener('submit', event => { event.preventDefault(); render(); });
    clear.addEventListener('click', () => { search.value = ''; render(); search.focus(); });
    app.querySelector('.mp-branch-picker')?.addEventListener('submit', () => showStatus('Cargando sucursal…'));
    document.addEventListener('click', event => {
        if (categoryPickerMenu && !categoryPickerMenu.hidden && !categoryPicker.contains(event.target)) closeCategoryPicker();
        const button = event.target.closest('button');
        if (!button) return;
        if (button.dataset.menuPage) {
            page += Number(button.dataset.menuPage);
            render({ reset: false });
            return;
        }
        if (button.matches('[data-category-option]')) {
            filters.catFilter = button.dataset.catFilter;
            closeCategoryPicker();
            render();
            categoryPickerToggle.focus();
            return;
        }
        for (const key of Object.keys(selector)) {
            if (key in button.dataset) {
                filters[key] = button.dataset[key];
                render();
                return;
            }
        }
        if (button.dataset.kpiFilter) {
            filters.typeFilter = 'sellable';
            filters.catFilter = button.dataset.kpiFilter === 'uncategorized' ? '__none__' : '__all__';
            if (button.dataset.kpiFilter !== 'uncategorized') filters.statusFilter = button.dataset.kpiFilter;
            render();
        }
        if (button.id === 'mp-reset-filters') {
            filters.catFilter = '__all__';
            filters.typeFilter = catalog.some(p => p.type !== 'Insumo') ? 'sellable' : 'all';
            filters.statusFilter = 'visible';
            search.value = '';
            render();
            return;
        }
        if (button.id === 'mp-empty-reset') {
            const url = new URL(window.location.href);
            if (url.searchParams.has('q')) {
                url.searchParams.delete('q');
                window.location.assign(url);
                return;
            }
            filters.catFilter = '__all__';
            filters.typeFilter = catalog.some(p => p.type !== 'Insumo') ? 'sellable' : 'all';
            filters.statusFilter = 'all';
            search.value = '';
            render();
        }
        if (button.matches('[data-open-cat-modal], [data-edit-cat-id]')) {
            categories.showModal();
            [...categories.querySelectorAll('[data-modal-cat-id]')]
                .find(row => row.dataset.modalCatId === button.dataset.editCatId)?.querySelector('[name="Nombre"]').focus();
        }
        if (button.matches('[data-close-cat-modal]')) categories.close();
        if (button.matches('[data-close-price-modal]')) price.close();
        if (button.matches('.js-toggle-price-editor, .js-cancel-price-editor')) {
            const card = button.closest('[data-product-item]');
            const editor = card.querySelector('[data-role="price-editor"]');
            editor.hidden = !editor.hidden;
            card.querySelector('.js-toggle-price-editor').setAttribute('aria-expanded', String(!editor.hidden));
            if (!editor.hidden) editor.querySelector('input[name="Precio"]').focus();
        }
        if (button.matches('.js-open-price-modal')) {
            const product = byId.get(button.dataset.productId);
            if (!product) return;
            price.querySelector('form').action = '/productos/menu-pos/' + encodeURIComponent(product.id) + '/precio';
            price.querySelector('[name="Precio"]').value = product.price.toFixed(2);
            price.querySelector('form').dataset.productId = product.id;
            price.showModal();
        }
    });
    render();
})();
