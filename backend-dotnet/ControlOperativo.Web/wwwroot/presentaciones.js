(() => {
    const closeByAttr = () => {
        document.querySelectorAll('[data-pres-close]').forEach(btn => {
            btn.addEventListener('click', () => {
                const dlg = document.getElementById(btn.dataset.presClose);
                dlg?.close();
            });
        });
    };
    closeByAttr();

    const submitAjaxForm = (form) => {
        if (!form) return;
        const errBox = form.querySelector('[data-form-error]');
        const submitBtn = form.querySelector('[type="submit"]');
        form.addEventListener('submit', async (event) => {
            event.preventDefault();
            if (!submitBtn || submitBtn.disabled) return;
            if (errBox) {
                errBox.hidden = true;
                errBox.textContent = '';
            }
            submitBtn.disabled = true;
            submitBtn.setAttribute('aria-busy', 'true');
            try {
                const body = new FormData(form);
                const res = await fetch(form.action, {
                    method: 'POST',
                    headers: { 'Accept': 'application/json', 'X-Requested-With': 'fetch' },
                    body
                });
                if (res.redirected) {
                    window.location.assign(res.url);
                    return;
                }
                const payload = await res.json().catch(() => null);
                if (!res.ok || !payload?.ok) {
                    throw new Error(payload?.error || 'No se pudo guardar. Revisa los datos e intenta de nuevo.');
                }
                window.location.assign(payload.redirectUrl || window.location.href);
            } catch (err) {
                if (errBox) {
                    errBox.textContent = err.message || 'Ocurrió un error al guardar.';
                    errBox.hidden = false;
                }
            } finally {
                submitBtn.disabled = false;
                submitBtn.removeAttribute('aria-busy');
            }
        });
    };

    // Index: Create product with presentations modal
    const createDlg = document.getElementById('pres-create-dialog');
    const createForm = document.getElementById('pres-create-form');
    const rowsList = document.getElementById('pres-rows-list');
    const rowTpl = document.getElementById('pres-row-template');
    const ingTpl = document.getElementById('pres-ing-template');
    const createType = document.getElementById('pres-create-type');

    if (createDlg && createForm && rowsList && rowTpl) {
        const reindexRows = () => {
            const isTransformed = createType?.value === 'Transformado';
            const isSupply = createType?.value === 'Insumo';
            createForm.querySelectorAll('[data-create-kitchen-field]').forEach(el => {
                el.hidden = isSupply;
            });
            const cards = [...rowsList.querySelectorAll('[data-pres-row]')];
            cards.forEach((card, i) => {
                const title = card.querySelector('[data-pres-row-title]');
                if (title) title.textContent = `Presentación #${i + 1}`;
                const removeBtn = card.querySelector('[data-pres-remove]');
                if (removeBtn) removeBtn.disabled = cards.length <= 1;

                card.querySelectorAll('[data-field]').forEach(input => {
                    const field = input.dataset.field;
                    input.name = `Presentaciones[${i}].${field}`;
                });
                card.querySelectorAll('[data-sale-only]').forEach(el => {
                    el.hidden = isSupply;
                    el.querySelectorAll('input').forEach(inp => {
                        if (inp.type === 'number') inp.required = !isSupply;
                    });
                });
                const recipeBox = card.querySelector('[data-recipe-box]');
                if (recipeBox) recipeBox.hidden = !isTransformed;
                const ingRows = [...card.querySelectorAll('[data-ing-row]')];
                ingRows.forEach((ir, j) => {
                    ir.querySelectorAll('[data-ing-field]').forEach(inp => {
                        inp.name = `Presentaciones[${i}].Ingredientes[${j}].${inp.dataset.ingField}`;
                    });
                });
            });
        };

        const addVariantRow = () => {
            const node = rowTpl.content.firstElementChild.cloneNode(true);
            node.querySelector('[data-pres-remove]')?.addEventListener('click', () => {
                if (rowsList.querySelectorAll('[data-pres-row]').length <= 1) return;
                node.remove();
                reindexRows();
            });
            const ingList = node.querySelector('[data-ing-list]');
            const addIng = () => {
                if (!ingTpl || !ingList) return;
                const ingNode = ingTpl.content.firstElementChild.cloneNode(true);
                ingNode.querySelector('[data-remove-ing]')?.addEventListener('click', () => {
                    ingNode.remove();
                    reindexRows();
                });
                ingList.appendChild(ingNode);
                reindexRows();
            };
            node.querySelector('[data-add-ing]')?.addEventListener('click', addIng);
            rowsList.appendChild(node);
            reindexRows();
            return node;
        };

        document.querySelector('[data-open-create]')?.addEventListener('click', () => {
            createForm.reset();
            rowsList.replaceChildren();
            addVariantRow();
            createDlg.showModal();
            createForm.querySelector('[name="Nombre"]')?.focus();
        });
        document.getElementById('pres-add-row')?.addEventListener('click', () => {
            const added = addVariantRow();
            added.querySelector('[data-field="PresentacionNombre"]')?.focus();
        });
        createType?.addEventListener('change', reindexRows);
        submitAjaxForm(createForm);

        const urlParams = new URLSearchParams(window.location.search);
        if (urlParams.get('crear') === '1') {
            document.querySelector('[data-open-create]')?.click();
            urlParams.delete('crear');
            const cleanSearch = urlParams.toString();
            window.history.replaceState({}, '', window.location.pathname + (cleanSearch ? '?' + cleanSearch : ''));
        }
    }

    // Index: la búsqueda responde mientras se escribe; Enter y «Buscar» siguen funcionando como envío normal.
    const searchForm = document.querySelector('[data-pres-search-form]');
    if (searchForm) {
        const searchInput = searchForm.querySelector('input[name="q"]');
        const resetLink = searchForm.querySelector('[data-pres-search-reset]');
        let searchTimer;
        let searchController;
        const runSearch = async () => {
            searchController?.abort();
            searchController = new AbortController();
            const url = new URL(searchForm.action || location.href, location.href);
            new FormData(searchForm).forEach((value, key) => { if (typeof value === 'string') url.searchParams.set(key, value); });
            if (!searchInput.value.trim()) url.searchParams.delete('q');
            const results = document.querySelector('[data-pres-results]');
            results?.setAttribute('aria-busy', 'true');
            try {
                const res = await fetch(url, { signal: searchController.signal, headers: { Accept: 'text/html' } });
                if (!res.ok || res.redirected && !res.url.includes('/productos/presentaciones')) throw new Error('search');
                const doc = new DOMParser().parseFromString(await res.text(), 'text/html');
                const freshResults = doc.querySelector('[data-pres-results]');
                const freshCount = doc.querySelector('[data-pres-count]');
                if (!freshResults || !freshCount) throw new Error('search');
                results.replaceWith(freshResults);
                searchForm.querySelector('[data-pres-count]').textContent = freshCount.textContent;
                if (resetLink) resetLink.hidden = !searchInput.value.trim();
                history.replaceState(null, '', url);
            } catch (error) {
                if (error.name === 'AbortError') return;
                searchForm.submit();
            } finally {
                document.querySelector('[data-pres-results]')?.removeAttribute('aria-busy');
            }
        };
        searchInput?.addEventListener('input', () => {
            clearTimeout(searchTimer);
            searchTimer = setTimeout(runSearch, 300);
        });
        searchForm.addEventListener('submit', event => {
            if (!searchInput) return;
            event.preventDefault();
            clearTimeout(searchTimer);
            runSearch();
        });
    }

    // Index: Unify existing products and/or groups modal
    const unifyDlg = document.getElementById('pres-unify-dialog');
    const unifyForm = document.getElementById('pres-unify-form');
    const unifySearch = document.getElementById('unify-search');
    const unifySubSearch = document.getElementById('unify-subgroups-search');
    const unifyNome = document.getElementById('unify-nombre');
    const unifyTipo = document.getElementById('unify-tipo');
    const unifyCat = document.getElementById('unify-categoria');

    if (unifyDlg && unifyForm) {
        const syncRowState = (row) => {
            const check = row.querySelector('[data-unify-check]');
            const pres = row.querySelector('[data-unify-pres]');
            const order = row.querySelector('[data-unify-order]');
            const enabled = Boolean(check?.checked);
            if (pres) {
                pres.disabled = !enabled;
                pres.required = false;
            }
            if (order) order.disabled = !enabled;
            row.classList.toggle('is-selected', enabled);
        };

        const syncSubRowState = (row) => {
            const check = row.querySelector('[data-unify-sub-check]');
            const order = row.querySelector('[data-unify-sub-order]');
            const enabled = Boolean(check?.checked);
            if (order) order.disabled = !enabled;
            row.classList.toggle('is-selected', enabled);
        };

        const rows = [...unifyForm.querySelectorAll('[data-unify-row]')];
        rows.forEach(row => {
            row.querySelector('[data-unify-check]')?.addEventListener('change', () => syncRowState(row));
            syncRowState(row);
        });

        const subRows = [...unifyForm.querySelectorAll('[data-unify-sub-row]')];
        subRows.forEach(row => {
            row.querySelector('[data-unify-sub-check]')?.addEventListener('change', () => syncSubRowState(row));
            syncSubRowState(row);
        });

        unifySearch?.addEventListener('input', () => {
            const q = unifySearch.value.trim().toLowerCase();
            rows.forEach(row => {
                const checked = row.querySelector('[data-unify-check]')?.checked;
                const match = !q || (row.dataset.search || '').toLowerCase().includes(q);
                row.hidden = !checked && !match;
            });
        });

        unifySubSearch?.addEventListener('input', () => {
            const q = unifySubSearch.value.trim().toLowerCase();
            subRows.forEach(row => {
                const checked = row.querySelector('[data-unify-sub-check]')?.checked;
                const match = !q || (row.dataset.search || '').toLowerCase().includes(q);
                row.hidden = !checked && !match;
            });
        });

        document.querySelector('[data-open-unify]')?.addEventListener('click', () => {
            unifyDlg.showModal();
            unifyNome?.focus();
        });

        document.querySelectorAll('[data-prepare-suggestion]').forEach(btn => {
            btn.addEventListener('click', () => {
                const ids = new Set(JSON.parse(btn.dataset.ids || '[]'));
                if (unifyNome) unifyNome.value = btn.dataset.nombre || '';
                if (unifyTipo && btn.dataset.tipo) unifyTipo.value = btn.dataset.tipo;
                if (unifyCat) unifyCat.value = btn.dataset.categoria || '';
                if (unifySearch) unifySearch.value = '';
                if (unifySubSearch) unifySubSearch.value = '';
                subRows.forEach(row => {
                    row.hidden = false;
                    const check = row.querySelector('[data-unify-sub-check]');
                    if (check) check.checked = false;
                    syncSubRowState(row);
                });
                let order = 1;
                rows.forEach(row => {
                    row.hidden = false;
                    const check = row.querySelector('[data-unify-check]');
                    const pres = row.querySelector('[data-unify-pres]');
                    const ordInput = row.querySelector('[data-unify-order]');
                    const selected = ids.has(row.dataset.id);
                    if (check) check.checked = selected;
                    if (pres) pres.value = '';
                    if (ordInput && selected) ordInput.value = String(order++);
                    syncRowState(row);
                });
                unifyDlg.showModal();
                unifyNome?.focus();
            });
        });

        submitAjaxForm(unifyForm);
    }

    // Detail: Add presentation, attach existing subgroups/products & reorder
    const addDlg = document.getElementById('pres-add-dialog');
    const addForm = document.getElementById('pres-add-form');
    document.querySelector('[data-open-add-pres]')?.addEventListener('click', () => {
        addDlg?.showModal();
        addForm?.querySelector('[name="PresentacionNombre"]')?.focus();
    });
    submitAjaxForm(addForm);

    const attachSubDlg = document.getElementById('pres-attach-subgroups-dialog');
    const attachSubForm = document.getElementById('pres-attach-subgroups-form');
    const attachSubSearch = document.getElementById('attach-sub-search');
    if (attachSubDlg && attachSubForm) {
        const attachSubRows = [...attachSubForm.querySelectorAll('[data-attach-sub-row]')];
        attachSubRows.forEach(row => {
            const cb = row.querySelector('input[type="checkbox"]');
            cb?.addEventListener('change', () => row.classList.toggle('is-selected', Boolean(cb.checked)));
        });
        attachSubSearch?.addEventListener('input', () => {
            const q = attachSubSearch.value.trim().toLowerCase();
            attachSubRows.forEach(row => {
                const checked = row.querySelector('input[type="checkbox"]')?.checked;
                const match = !q || (row.dataset.search || '').toLowerCase().includes(q);
                row.hidden = !checked && !match;
            });
        });
        document.querySelectorAll('[data-open-attach-subgroups]').forEach(btn => {
            btn.addEventListener('click', () => {
                attachSubDlg.showModal();
                attachSubSearch?.focus();
            });
        });
        submitAjaxForm(attachSubForm);
    }

    const attachProdDlg = document.getElementById('pres-attach-products-dialog');
    const attachProdForm = document.getElementById('pres-attach-products-form');
    const attachProdSearch = document.getElementById('attach-prod-search');
    if (attachProdDlg && attachProdForm) {
        const attachProdRows = [...attachProdForm.querySelectorAll('[data-attach-prod-row]')];
        const syncAttachProdRow = (row) => {
            const cb = row.querySelector('[data-attach-prod-check]');
            const pres = row.querySelector('[data-attach-prod-pres]');
            const enabled = Boolean(cb?.checked);
            if (pres) pres.disabled = !enabled;
            row.classList.toggle('is-selected', enabled);
        };
        attachProdRows.forEach(row => {
            row.querySelector('[data-attach-prod-check]')?.addEventListener('change', () => syncAttachProdRow(row));
            syncAttachProdRow(row);
        });
        attachProdSearch?.addEventListener('input', () => {
            const q = attachProdSearch.value.trim().toLowerCase();
            attachProdRows.forEach(row => {
                const checked = row.querySelector('[data-attach-prod-check]')?.checked;
                const match = !q || (row.dataset.search || '').toLowerCase().includes(q);
                row.hidden = !checked && !match;
            });
        });
        document.querySelectorAll('[data-open-attach-products]').forEach(btn => {
            btn.addEventListener('click', () => {
                attachProdDlg.showModal();
                attachProdSearch?.focus();
            });
        });
        submitAjaxForm(attachProdForm);
    }

    const wireReorderTable = (tableId, inputsId, saveBtnId, rowAttr, moveAttr, inputName) => {
        const table = document.getElementById(tableId);
        const inputs = document.getElementById(inputsId);
        const saveBtn = document.getElementById(saveBtnId);
        if (!table || !inputs || !saveBtn) return;
        const tbody = table.querySelector('tbody');
        const refresh = () => {
            const trs = [...tbody.querySelectorAll(`tr[${rowAttr}]`)];
            inputs.replaceChildren();
            trs.forEach((tr, idx) => {
                const up = tr.querySelector(`[${moveAttr}="-1"]`);
                const down = tr.querySelector(`[${moveAttr}="1"]`);
                if (up) up.disabled = idx === 0;
                if (down) down.disabled = idx === trs.length - 1;
                const hid = document.createElement('input');
                hid.type = 'hidden';
                hid.name = inputName;
                hid.value = tr.getAttribute(rowAttr);
                inputs.appendChild(hid);
            });
        };
        tbody.addEventListener('click', (event) => {
            const btn = event.target.closest(`[${moveAttr}]`);
            if (!btn) return;
            const tr = btn.closest(`tr[${rowAttr}]`);
            if (!tr) return;
            const delta = Number(btn.getAttribute(moveAttr));
            if (delta < 0 && tr.previousElementSibling) {
                tbody.insertBefore(tr, tr.previousElementSibling);
            } else if (delta > 0 && tr.nextElementSibling) {
                tbody.insertBefore(tr.nextElementSibling, tr);
            }
            refresh();
            saveBtn.hidden = false;
        });
    };

    wireReorderTable('pres-variants-table', 'pres-reorder-inputs', 'pres-save-order', 'data-variant-id', 'data-move', 'productoIds');
    wireReorderTable('pres-subgroups-table', 'pres-subgroups-reorder-inputs', 'pres-save-subgroups-order', 'data-subgroup-id', 'data-sub-move', 'subgrupoIds');
})();
