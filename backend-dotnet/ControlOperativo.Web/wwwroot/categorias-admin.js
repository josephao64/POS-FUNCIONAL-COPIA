(() => {
    const root = document.querySelector('[data-categories-admin]');
    if (!root) return;

    const listUrl = root.dataset.listUrl || '/productos/categorias/lista';
    const indexUrl = root.dataset.indexUrl || '/productos/categorias';
    const defaultPageSize = Number(root.dataset.defaultPageSize) || 10;

    const form = document.getElementById('cat-filter-form');
    const qInput = document.getElementById('cat-filter-q');
    const estadoSelect = document.getElementById('cat-filter-estado');
    const sucursalInput = document.getElementById('cat-filter-sucursal');
    const resetLink = document.getElementById('cat-filter-reset');
    const pageSizeSelect = document.getElementById('cat-page-size');
    const table = document.getElementById('cat-table');
    const tableWrap = document.getElementById('cat-table-wrap');
    const tbody = document.getElementById('cat-tbody');
    const emptyBox = document.getElementById('cat-empty');
    const pagination = document.getElementById('cat-pagination');
    const pageInfo = document.getElementById('cat-page-info');
    const pageControls = document.getElementById('cat-page-controls');
    const totalBadge = document.getElementById('cat-total-badge');
    const rangeEl = document.getElementById('cat-range');
    const loadingEl = document.getElementById('cat-loading');
    const errorEl = document.getElementById('cat-error');
    const feedbackEl = document.getElementById('cat-feedback');
    const tokenInput = document.querySelector('#cat-antiforgery-form input[name="__RequestVerificationToken"]');

    const dialog = document.querySelector('[data-category-dialog]');
    const dialogForm = dialog?.querySelector('[data-category-form]');
    const dialogTitle = dialog?.querySelector('#category-dialog-title');
    const dialogName = dialog?.querySelector('#category-name');
    const dialogError = dialog?.querySelector('[data-category-dialog-error]');
    const dialogSubmit = dialog?.querySelector('[data-category-submit]');

    const delDialog = document.querySelector('[data-category-delete-dialog]');
    const delForm = delDialog?.querySelector('[data-category-delete-form]');
    const delName = delDialog?.querySelector('[data-category-delete-name]');
    const delError = delDialog?.querySelector('[data-category-delete-error]');
    const delSubmit = delDialog?.querySelector('[data-category-delete-submit]');

    let currentPage = Number(table?.dataset.page) || 1;
    let currentPageSize = Number(table?.dataset.pageSize) || defaultPageSize;
    let currentSortCol = table?.dataset.sortCol || 'nombre';
    let currentSortDir = table?.dataset.sortDir || 'asc';
    let debounceTimer = null;
    let activeAbort = null;

    const getToken = () => tokenInput?.value || '';

    const showFeedback = (message, isError = false) => {
        if (!feedbackEl) return;
        if (!message) {
            feedbackEl.hidden = true;
            feedbackEl.textContent = '';
            feedbackEl.className = '';
            return;
        }
        feedbackEl.className = isError ? 'error-banner' : 'success-banner';
        feedbackEl.textContent = message;
        feedbackEl.hidden = false;
    };

    const showError = (msg) => {
        if (!errorEl) return;
        errorEl.hidden = !msg;
        errorEl.textContent = msg || '';
    };

    const buildParams = () => {
        const params = new URLSearchParams();
        const sucursal = sucursalInput?.value?.trim();
        const q = qInput?.value?.trim();
        const estado = estadoSelect?.value || '';
        if (sucursal && sucursal !== 'all') params.set('sucursalId', sucursal);
        if (q) params.set('q', q);
        if (estado) params.set('estado', estado);
        if (currentPage > 1) params.set('pagina', String(currentPage));
        if (currentPageSize !== defaultPageSize) params.set('tamano', String(currentPageSize));
        if (currentSortCol !== 'nombre') params.set('orden', currentSortCol);
        if (currentSortDir !== 'asc') params.set('dir', currentSortDir);
        return params;
    };

    const syncHiddenInputs = () => {
        const setVal = (id, val) => {
            const el = document.getElementById(id);
            if (el) el.value = String(val);
        };
        setVal('cat-filter-tamano', currentPageSize);
        setVal('cat-filter-orden', currentSortCol);
        setVal('cat-filter-dir', currentSortDir);
        setVal('cat-filter-pagina', currentPage);
    };

    const syncUrl = (params) => {
        if (!window.history?.replaceState) return;
        const qs = params.toString();
        window.history.replaceState(null, '', qs ? `${indexUrl}?${qs}` : indexUrl);
    };

    const buildPageList = (page, totalPages) => {
        if (totalPages <= 7) {
            return Array.from({ length: totalPages }, (_, i) => i + 1);
        }
        const pages = [1];
        const start = Math.max(2, page - 1);
        const end = Math.min(totalPages - 1, page + 1);
        if (start > 2) pages.push('...');
        for (let p = start; p <= end; p++) pages.push(p);
        if (end < totalPages - 1) pages.push('...');
        pages.push(totalPages);
        return pages;
    };

    const renderSortHeaders = () => {
        table?.querySelectorAll('thead th[aria-sort]').forEach((th) => {
            const btn = th.querySelector('[data-sort-col]');
            const col = btn?.dataset.sortCol;
            if (!col) return;
            th.setAttribute('aria-sort', col === currentSortCol ? (currentSortDir === 'asc' ? 'ascending' : 'descending') : 'none');
        });
    };

    const createActionButton = (text, className, onClick, { disabled = false, title = '' } = {}) => {
        const btn = document.createElement('button');
        btn.type = 'button';
        btn.className = className;
        btn.textContent = text;
        if (disabled) btn.disabled = true;
        if (title) btn.title = title;
        btn.addEventListener('click', onClick);
        return btn;
    };

    const postAction = async (url, paramsObj) => {
        const body = new URLSearchParams(paramsObj);
        if (getToken()) body.set('__RequestVerificationToken', getToken());
        const res = await fetch(url, {
            method: 'POST',
            headers: {
                'Accept': 'application/json',
                'X-Requested-With': 'fetch',
                'Content-Type': 'application/x-www-form-urlencoded; charset=UTF-8'
            },
            body: body.toString()
        });
        if (res.redirected) {
            throw new Error('Tu sesión expiró. Recarga la página para continuar.');
        }
        let payload = null;
        try { payload = await res.json(); } catch { /* ignore */ }
        if (!res.ok || !payload?.ok) {
            throw new Error(payload?.error || 'No se pudo completar la operación.');
        }
        return payload;
    };

    const openCreateModal = () => {
        if (!dialog || !dialogForm || !dialogTitle || !dialogName) return;
        dialogForm.action = '/productos/categorias';
        dialogTitle.textContent = 'Crear categoría';
        dialogName.value = '';
        if (dialogError) {
            dialogError.hidden = true;
            dialogError.textContent = '';
        }
        dialog.showModal();
        dialogName.focus();
    };

    const openEditModal = (id, name, active) => {
        if (!dialog || !dialogForm || !dialogTitle || !dialogName) return;
        dialogForm.action = `/productos/categorias/${encodeURIComponent(id)}/editar`;
        dialogTitle.textContent = active ? 'Editar categoría' : 'Editar categoría inactiva';
        dialogName.value = name || '';
        if (dialogError) {
            dialogError.hidden = true;
            dialogError.textContent = '';
        }
        dialog.showModal();
        dialogName.focus();
        dialogName.select();
    };

    const openDeleteModal = (id, name) => {
        if (!delDialog || !delForm || !delName) return;
        delForm.action = `/productos/categorias/${encodeURIComponent(id)}/eliminar`;
        delName.textContent = name || '';
        if (delError) {
            delError.hidden = true;
            delError.textContent = '';
        }
        delDialog.showModal();
    };

    const toggleCategoryState = async (cat, triggerBtn) => {
        if (triggerBtn) triggerBtn.disabled = true;
        showFeedback('');
        try {
            const payload = await postAction(`/productos/categorias/${encodeURIComponent(cat.id)}/estado`, {
                activa: String(!cat.activa),
                q: qInput?.value?.trim() || '',
                estado: estadoSelect?.value || '',
                sucursalId: sucursalInput?.value || ''
            });
            showFeedback(payload.message || 'Estado actualizado.', false);
            await loadCategories();
        } catch (err) {
            showFeedback(err.message || 'No se pudo cambiar el estado.', true);
            if (triggerBtn) triggerBtn.disabled = false;
        }
    };

    sucursalInput.addEventListener("change", () => {
        document.getElementById("cat-filter-pagina").value = "1";
        form.submit();
    });
    tbody.addEventListener("change", async event => {
        const toggle = event.target.closest("[data-visibility-id]");
        if (!toggle) return;
        toggle.disabled = true;
        try {
            await postAction("/productos/categorias/" + encodeURIComponent(toggle.dataset.visibilityId) + "/visibilidad-pos", {
                sucursalId: sucursalInput.value, visible: String(toggle.checked)
            });
            showFeedback("Visibilidad en POS guardada.");
        } catch (error) {
            toggle.checked = !toggle.checked;
            showFeedback(error.message, true);
        } finally { toggle.disabled = false; }
    });

    const renderRows = (filas) => {
        if (!tbody) return;
        tbody.replaceChildren();
        filas.forEach((cat) => {
            const tr = document.createElement('tr');
            const blocked = cat.productosAsociados > 0;

            const tdName = document.createElement('td');
            const strong = document.createElement('strong');
            strong.textContent = cat.nombre;
            tdName.appendChild(strong);

            const tdCount = document.createElement('td');
            tdCount.textContent = `${cat.productosAsociados} ${cat.productosAsociados === 1 ? 'producto' : 'productos'}`;

            const tdStatus = document.createElement('td');
            const pill = document.createElement('span');
            pill.className = cat.activa ? 'status-on' : 'status-pending';
            pill.textContent = cat.activa ? 'Activa' : 'Inactiva';
            tdStatus.appendChild(pill);

            const tdActions = document.createElement('td');
            tdActions.className = 'user-actions';
            const group = document.createElement('div');
            group.className = 'category-row-actions';

            group.appendChild(createActionButton(
                'Editar',
                'catalog-row-action',
                () => openEditModal(cat.id, cat.nombre, cat.activa)
            ));

            const toggleBtn = createActionButton(
                cat.activa ? 'Desactivar' : 'Activar',
                `catalog-row-action ${cat.activa ? 'category-disable' : 'category-enable'}`,
                () => toggleCategoryState(cat, toggleBtn),
                {
                    disabled: cat.activa && blocked,
                    title: cat.activa && blocked ? 'Reasigna los productos asociados antes de desactivar' : ''
                }
            );
            group.appendChild(toggleBtn);

            group.appendChild(createActionButton(
                'Eliminar',
                'catalog-row-action category-delete',
                () => openDeleteModal(cat.id, cat.nombre),
                {
                    disabled: blocked,
                    title: blocked ? 'No se puede eliminar porque tiene productos asociados' : 'Eliminar categoría'
                }
            ));

            tdActions.appendChild(group);
            const visibility = document.createElement("td");
            const toggle = document.createElement("input");
            toggle.type = "checkbox";
            toggle.className = "category-pos-switch";
            toggle.setAttribute("role", "switch");
            toggle.setAttribute("aria-label", "Mostrar " + cat.nombre + " en el POS");
            toggle.dataset.visibilityId = cat.id;
            toggle.checked = cat.visiblePos;
            visibility.append(toggle);
            tr.append(tdName, tdCount, tdStatus, visibility, tdActions);
            tbody.appendChild(tr);
        });
    };

    const renderPagination = (data) => {
        if (!pagination || !pageInfo || !pageControls) return;
        const total = data.totalRegistros || 0;
        const totalPages = data.totalPaginas || 1;
        pagination.hidden = total === 0;
        pageInfo.textContent = `Página ${data.pagina} de ${totalPages} · ${total} ${total === 1 ? 'categoría' : 'categorías'}`;
        pageControls.replaceChildren();
        if (total === 0) return;

        const addBtn = (label, targetPage, { disabled = false, current = false } = {}) => {
            const btn = document.createElement('button');
            btn.type = 'button';
            btn.className = `pc-page-btn${current ? ' is-current' : ''}`;
            btn.textContent = label;
            if (current) btn.setAttribute('aria-current', 'page');
            btn.disabled = disabled || current;
            if (!btn.disabled) {
                btn.addEventListener('click', () => {
                    currentPage = targetPage;
                    loadCategories();
                });
            }
            pageControls.appendChild(btn);
        };

        addBtn('← Anterior', data.pagina - 1, { disabled: data.pagina <= 1 });
        buildPageList(data.pagina, totalPages).forEach((item) => {
            if (item === '...') {
                const span = document.createElement('span');
                span.className = 'pc-page-ellipsis';
                span.textContent = '…';
                pageControls.appendChild(span);
            } else {
                addBtn(String(item), item, { current: item === data.pagina });
            }
        });
        addBtn('Siguiente →', data.pagina + 1, { disabled: data.pagina >= totalPages });
    };

    const loadCategories = async () => {
        if (activeAbort) activeAbort.abort();
        activeAbort = new AbortController();
        const params = buildParams();
        syncHiddenInputs();
        syncUrl(params);
        if (loadingEl) loadingEl.hidden = false;
        showError('');

        try {
            const res = await fetch(`${listUrl}?${params.toString()}`, {
                headers: { 'Accept': 'application/json', 'X-Requested-With': 'fetch' },
                signal: activeAbort.signal
            });
            if (res.redirected) {
                window.location.assign(res.url);
                return;
            }
            const payload = await res.json();
            if (!res.ok || !payload?.ok) {
                throw new Error(payload?.error || 'No se pudieron consultar las categorías.');
            }
            const data = payload.categorias;
            currentPage = data.pagina;
            currentPageSize = data.tamanoPagina;
            currentSortCol = data.ordenarPor;
            currentSortDir = data.direccion;
            syncHiddenInputs();
            renderSortHeaders();

            const total = data.totalRegistros || 0;
            if (totalBadge) {
                totalBadge.textContent = `${total} ${total === 1 ? 'categoría' : 'categorías'} · ${data.totalActivas} activas · ${data.totalInactivas} inactivas`;
            }
            if (rangeEl) {
                rangeEl.hidden = total === 0;
                rangeEl.textContent = `Mostrando ${data.desdeRegistro}–${data.hastaRegistro} de ${total} ${total === 1 ? 'categoría' : 'categorías'}`;
            }
            if (tableWrap) tableWrap.hidden = total === 0;
            if (emptyBox) emptyBox.hidden = total > 0;
            renderRows(data.filas || []);
            renderPagination(data);
        } catch (err) {
            if (err.name === 'AbortError') return;
            showError(err.message || 'No se pudieron actualizar las categorías.');
        } finally {
            if (loadingEl) loadingEl.hidden = true;
        }
    };

    const bindInitialRowEvents = () => {
        document.querySelectorAll('[data-category-edit]').forEach((btn) => {
            btn.addEventListener('click', () => openEditModal(
                btn.dataset.id,
                btn.dataset.name,
                btn.dataset.active === 'True' || btn.dataset.active === 'true'
            ));
        });
        document.querySelectorAll('[data-category-delete]').forEach((btn) => {
            btn.addEventListener('click', () => openDeleteModal(btn.dataset.id, btn.dataset.name));
        });
        document.querySelectorAll('[data-category-state-form]').forEach((stateForm) => {
            stateForm.addEventListener('submit', async (event) => {
                event.preventDefault();
                const btn = stateForm.querySelector('button[type="submit"]');
                const activaVal = stateForm.querySelector('input[name="activa"]')?.value === 'true';
                if (btn) btn.disabled = true;
                showFeedback('');
                try {
                    const payload = await postAction(stateForm.action, {
                        activa: String(activaVal),
                        q: qInput?.value?.trim() || '',
                        estado: estadoSelect?.value || '',
                        sucursalId: sucursalInput?.value || ''
                    });
                    showFeedback(payload.message || 'Estado actualizado.', false);
                    await loadCategories();
                } catch (err) {
                    showFeedback(err.message || 'No se pudo cambiar el estado.', true);
                    if (btn) btn.disabled = false;
                }
            });
        });
    };

    document.querySelector('[data-category-create]')?.addEventListener('click', openCreateModal);

    dialog?.querySelectorAll('[data-category-close]').forEach((btn) => btn.addEventListener('click', () => dialog.close()));
    dialog?.addEventListener('click', (event) => { if (event.target === dialog) dialog.close(); });
    dialogForm?.addEventListener('submit', async (event) => {
        event.preventDefault();
        if (!dialogName || !dialogSubmit) return;
        const nombre = dialogName.value.trim();
        if (!nombre) {
            if (dialogError) {
                dialogError.textContent = 'Ingresa el nombre de la categoría.';
                dialogError.hidden = false;
            }
            dialogName.focus();
            return;
        }
        dialogSubmit.disabled = true;
        dialogSubmit.setAttribute('aria-busy', 'true');
        if (dialogError) dialogError.hidden = true;
        try {
            const payload = await postAction(dialogForm.action, {
                Nombre: nombre,
                Consulta: qInput?.value?.trim() || '',
                Estado: estadoSelect?.value || '',
                SucursalId: sucursalInput?.value || ''
            });
            dialog.close();
            showFeedback(payload.message || 'Categoría guardada.', false);
            await loadCategories();
        } catch (err) {
            if (dialogError) {
                dialogError.textContent = err.message || 'No se pudo guardar la categoría.';
                dialogError.hidden = false;
            }
            dialogName.focus();
        } finally {
            dialogSubmit.disabled = false;
            dialogSubmit.removeAttribute('aria-busy');
        }
    });

    delDialog?.querySelectorAll('[data-category-delete-close]').forEach((btn) => btn.addEventListener('click', () => delDialog.close()));
    delDialog?.addEventListener('click', (event) => { if (event.target === delDialog) delDialog.close(); });
    delForm?.addEventListener('submit', async (event) => {
        event.preventDefault();
        if (!delSubmit) return;
        delSubmit.disabled = true;
        delSubmit.setAttribute('aria-busy', 'true');
        if (delError) delError.hidden = true;
        try {
            const payload = await postAction(delForm.action, {
                q: qInput?.value?.trim() || '',
                estado: estadoSelect?.value || '',
                sucursalId: sucursalInput?.value || ''
            });
            delDialog.close();
            showFeedback(payload.message || 'Categoría eliminada.', false);
            await loadCategories();
        } catch (err) {
            if (delError) {
                delError.textContent = err.message || 'No se pudo eliminar la categoría.';
                delError.hidden = false;
            }
        } finally {
            delSubmit.disabled = false;
            delSubmit.removeAttribute('aria-busy');
        }
    });

    form?.addEventListener('submit', (event) => {
        event.preventDefault();
        currentPage = 1;
        loadCategories();
    });

    qInput?.addEventListener('input', () => {
        if (debounceTimer) clearTimeout(debounceTimer);
        debounceTimer = setTimeout(() => {
            currentPage = 1;
            loadCategories();
        }, 200);
    });

    estadoSelect?.addEventListener('change', () => {
        currentPage = 1;
        loadCategories();
    });

    pageSizeSelect?.addEventListener('change', () => {
        currentPageSize = Number(pageSizeSelect.value) || defaultPageSize;
        currentPage = 1;
        loadCategories();
    });

    resetLink?.addEventListener('click', (event) => {
        event.preventDefault();
        if (qInput) qInput.value = '';
        if (estadoSelect) estadoSelect.value = '';
        currentPage = 1;
        currentPageSize = defaultPageSize;
        if (pageSizeSelect) pageSizeSelect.value = String(defaultPageSize);
        currentSortCol = 'nombre';
        currentSortDir = 'asc';
        showFeedback('');
        loadCategories();
    });

    table?.querySelectorAll('thead [data-sort-col]').forEach((btn) => {
        btn.addEventListener('click', () => {
            const col = btn.dataset.sortCol;
            if (!col) return;
            if (currentSortCol === col) {
                currentSortDir = currentSortDir === 'asc' ? 'desc' : 'asc';
            } else {
                currentSortCol = col;
                currentSortDir = col === 'productos' ? 'desc' : 'asc';
            }
            currentPage = 1;
            loadCategories();
        });
    });

    pageControls?.querySelectorAll('[data-page]').forEach((link) => {
        link.addEventListener('click', (event) => {
            event.preventDefault();
            const target = Number(link.dataset.page);
            if (!Number.isFinite(target) || target < 1) return;
            currentPage = target;
            loadCategories();
        });
    });

    bindInitialRowEvents();
})();
