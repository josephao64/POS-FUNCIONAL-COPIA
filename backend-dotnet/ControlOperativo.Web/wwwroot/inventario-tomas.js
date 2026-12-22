(() => {
    const dialog = document.getElementById('new-toma');
    if (dialog) {
        document.querySelector('[data-create-toma]')?.addEventListener('click', () => dialog.showModal());
        dialog.querySelectorAll('[data-close-toma]').forEach(btn => btn.addEventListener('click', () => dialog.close()));
    }

    const normalizeText = value => (value || '').normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLowerCase();
    document.querySelectorAll('[data-count-pack]').forEach(panel => {
        const select = panel.querySelector('select');
        const weights = panel.querySelector('[data-weights]');
        const error = panel.querySelector('[role=alert]');
        function syncPack() {
            weights.hidden = select.selectedOptions[0].dataset.variable !== '1';
            weights.querySelector('input').value = '';
            error.textContent = '';
        }
        select.addEventListener('change', syncPack);
        syncPack();
        panel.querySelector('button').addEventListener('click', () => {
            const count = Number(panel.querySelector('input[type=number]').value);
            const values = weights.querySelector('input').value.split(';').map(x => x.trim());
            error.textContent = 'Revisa la cantidad y el contenido real. Usa hasta tres decimales.';
            if (!Number.isSafeInteger(count) || count <= 0) return;
            if (!weights.hidden && ((values.length !== 1 && values.length !== count)
                || values.some(x => !/^\d+(\.\d{1,3})?$/.test(x) || Number(x) <= 0))) return;
            const total = weights.hidden ? count * Number(select.value) : values.reduce((sum,x) => sum + Number(x), 0);
            if (!Number.isFinite(total) || Math.abs(total * 1000 - Math.round(total * 1000)) > 0.00001) return;
            const input = panel.closest('[data-count-row]').querySelector('[data-cell-count]');
            input.value = String(Number(total.toFixed(3)));
            input.dispatchEvent(new Event('input', { bubbles: true }));
            error.textContent = '';
            panel.open = false;
        });
    });
    const searchInput = document.querySelector('[data-count-search]');
    const kpiButtons = Array.from(document.querySelectorAll('[data-kpi-filter]'));
    const allRows = Array.from(document.querySelectorAll('[data-count-row]'));
    let activeFilter = 'all';

    const matchesFilter = row => {
        if (activeFilter === 'all') return true;
        const estado = row.dataset.estado;
        if (activeFilter === 'pending') return estado !== 'Contado';
        if (estado !== 'Contado') return false;
        const diffRaw = row.dataset.savedDiff;
        if (diffRaw === '' || diffRaw === undefined) return false;
        const diff = Number(diffRaw);
        if (activeFilter === 'exact') return diff === 0;
        if (activeFilter === 'shortage') return diff < 0;
        if (activeFilter === 'surplus') return diff > 0;
        return true;
    };

    const applyFilters = ({ preserveFocused = false } = {}) => {
        const query = normalizeText(searchInput?.value.trim() || '');
        allRows.forEach(row => {
            if (preserveFocused && row.contains(document.activeElement)) {
                row.hidden = false;
                return;
            }
            const byText = !query || normalizeText(row.dataset.search).includes(query);
            row.hidden = !(byText && matchesFilter(row));
        });
    };

    searchInput?.addEventListener('input', () => applyFilters());
    kpiButtons.forEach(btn => btn.addEventListener('click', () => {
        activeFilter = btn.dataset.kpiFilter || 'all';
        kpiButtons.forEach(b => b.classList.toggle('is-active', b === btn));
        applyFilters();
    }));

    const page = document.querySelector('[data-toma-grid]');
    if (!page || page.dataset.tomaFinalizada === 'true') return;

    const tomaId = page.dataset.tomaId;
    const tokenInput = document.querySelector('#toma-antiforgery input[name="__RequestVerificationToken"]');
    const gridError = page.querySelector('[data-grid-error]');
    const rows = allRows;
    const rowState = new WeakMap();

    const formatNumber = num => {
        if (num === null || num === undefined || num === '' || Number.isNaN(Number(num))) return '—';
        const rounded = Math.round(Number(num) * 1000) / 1000;
        return rounded.toString();
    };

    const formatSigned = num => {
        if (num === null || num === undefined || num === '' || Number.isNaN(Number(num))) return '—';
        const rounded = Math.round(Number(num) * 1000) / 1000;
        if (Object.is(rounded, -0) || rounded === 0) return '0';
        return rounded > 0 ? `+${rounded}` : `${rounded}`;
    };

    const parseQuantity = raw => {
        const trimmed = (raw ?? '').trim();
        if (trimmed === '') return { empty: true };
        const normalized = trimmed.replace(',', '.');
        if (!/^\d+(\.\d{1,3})?$/.test(normalized)) {
            return { error: 'Usa un número no negativo con hasta 3 decimales.' };
        }
        const value = Number(normalized);
        if (!Number.isFinite(value) || value < 0 || value > 99999999999.999) {
            return { error: 'Cantidad fuera del rango permitido.' };
        }
        return { value, normalized: formatNumber(value) };
    };

    const showGridError = msg => {
        if (!gridError) return;
        gridError.hidden = !msg;
        gridError.textContent = msg || '';
    };

    const updateSummary = summary => {
        if (!summary) return;
        const set = (sel, val) => {
            const el = page.querySelector(sel);
            if (el) el.textContent = String(val);
        };
        set('[data-summary-total]', summary.total);
        set('[data-summary-pending]', summary.pendientes);
        set('[data-summary-exact]', summary.correctos);
        set('[data-summary-shortage]', summary.faltantes);
        set('[data-summary-surplus]', summary.sobrantes);
    };

    const setStatus = (row, kind, badgeText, metaText = '') => {
        const badge = row.querySelector('[data-status-badge]');
        const meta = row.querySelector('[data-status-meta]');
        row.classList.remove('is-counted', 'is-recount', 'is-pending', 'is-error');
        if (kind === 'ok') row.classList.add('is-counted');
        if (kind === 'pending') row.classList.add('is-pending');
        if (kind === 'warn') row.classList.add('is-recount');
        if (kind === 'error') row.classList.add('is-error');
        if (badge) {
            badge.className = `toma-badge ${kind === 'ok' ? 'is-ok' : kind === 'warn' || kind === 'error' ? 'is-warn' : kind === 'saving' ? 'is-saving' : 'is-pending'}`;
            badge.textContent = badgeText;
        }
        if (meta) meta.textContent = metaText;
    };

    const renderDiffPreview = row => {
        const diffCell = row.querySelector('[data-cell-diff]');
        const diffVal = row.querySelector('[data-diff-value]');
        const diffLabel = row.querySelector('[data-diff-label]');
        const countInput = row.querySelector('[data-cell-count]');
        if (!diffCell || !diffVal || !diffLabel || !countInput) return;

        const refRaw = row.dataset.referencia;
        const parsed = parseQuantity(countInput.value);
        diffCell.classList.remove('is-diff-shortage', 'is-diff-surplus', 'is-diff-exact', 'is-diff-empty');
        row.classList.remove('is-diff-shortage', 'is-diff-surplus', 'is-diff-exact');

        if (refRaw === '' || refRaw === undefined || parsed.empty || parsed.error) {
            diffCell.classList.add('is-diff-empty');
            diffVal.textContent = '—';
            diffLabel.textContent = 'Sin contar';
            return;
        }
        const diff = Math.round((parsed.value - Number(refRaw)) * 1000) / 1000;
        diffVal.textContent = formatSigned(diff);
        if (diff < 0) {
            diffCell.classList.add('is-diff-shortage');
            row.classList.add('is-diff-shortage');
            diffLabel.textContent = 'Faltante';
        } else if (diff > 0) {
            diffCell.classList.add('is-diff-surplus');
            row.classList.add('is-diff-surplus');
            diffLabel.textContent = 'Sobrante';
        } else {
            diffCell.classList.add('is-diff-exact');
            row.classList.add('is-diff-exact');
            diffLabel.textContent = 'Correcto';
        }
    };

    const getState = row => {
        let st = rowState.get(row);
        if (!st) {
            st = { queue: Promise.resolve(), timer: null, startingForEdit: false };
            rowState.set(row, st);
        }
        return st;
    };

    const enqueue = (row, fn) => {
        const st = getState(row);
        st.queue = st.queue.then(fn, fn);
        return st.queue;
    };

    const postFormJson = async (url, params) => {
        const body = new URLSearchParams(params);
        if (tokenInput?.value) body.set('__RequestVerificationToken', tokenInput.value);
        const res = await fetch(url, {
            method: 'POST',
            headers: {
                'Accept': 'application/json',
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
            throw new Error(payload?.error || 'No se pudo guardar el conteo de esta fila.');
        }
        return payload;
    };

    const runIniciar = async row => {
        const itemId = row.dataset.itemId;
        setStatus(row, 'saving', 'Capturando…', 'Leyendo sistema');
        const data = await postFormJson(`/inventario/tomas/${encodeURIComponent(tomaId)}/iniciar/${encodeURIComponent(itemId)}`, {});
        const item = data.item;
        row.dataset.estado = item.estado;
        row.dataset.revision = String(item.revision);
        row.dataset.referencia = item.referencia === null || item.referencia === undefined ? '' : formatNumber(item.referencia);
        row.dataset.savedCount = '';
        row.dataset.savedDiff = '';
        row.dataset.savedComment = '';
        const refCell = row.querySelector('[data-cell-ref]');
        if (refCell) refCell.textContent = formatNumber(item.referencia);
        renderDiffPreview(row);
        setStatus(row, 'saving', 'En conteo', 'Referencia lista');
        updateSummary(data.summary);
        showGridError('');
    };

    const ensureStarted = (row, forceRecount = false) => enqueue(row, async () => {
        const needsInit = forceRecount || row.dataset.referencia === '' || row.dataset.estado === 'Recontar';
        if (!needsInit) return;
        try {
            await runIniciar(row);
        } catch (err) {
            setStatus(row, 'error', 'Error', err.message);
        } finally {
            getState(row).startingForEdit = false;
        }
    });

    const saveRow = (row, { forceRecountConfirm = false } = {}) => {
        const st = getState(row);
        if (st.timer) {
            clearTimeout(st.timer);
            st.timer = null;
        }
        return enqueue(row, async () => {
            const countInput = row.querySelector('[data-cell-count]');
            const commentInput = row.querySelector('[data-cell-comment]');
            if (!countInput || !commentInput) return;

            const rawCount = countInput.value.trim();
            const comment = commentInput.value.trim();

            if (rawCount === '') {
                countInput.removeAttribute('aria-invalid');
                if (row.dataset.savedCount !== '') {
                    countInput.setAttribute('aria-invalid', 'true');
                    setStatus(row, 'error', 'Falta cantidad', 'Vacío no es cero; escribe 0 si no hay');
                }
                return;
            }

            const parsed = parseQuantity(rawCount);
            if (parsed.error) {
                countInput.setAttribute('aria-invalid', 'true');
                setStatus(row, 'error', 'Dato inválido', parsed.error);
                return;
            }
            countInput.removeAttribute('aria-invalid');

            const estado = row.dataset.estado;
            const countChanged = row.dataset.savedCount === '' || Number(parsed.normalized) !== Number(row.dataset.savedCount);
            const commentChanged = comment !== (row.dataset.savedComment ?? '');

            if (estado === 'Contado' && !countChanged && !commentChanged) {
                return;
            }
            if (estado === 'Recontar' && !forceRecountConfirm && !countChanged) {
                return;
            }

            try {
                if (row.dataset.referencia === '' || estado === 'Recontar' || (estado === 'Contado' && countChanged)) {
                    await runIniciar(row);
                }
                setStatus(row, 'saving', 'Guardando…', '');
                const itemId = row.dataset.itemId;
                const data = await postFormJson(`/inventario/tomas/${encodeURIComponent(tomaId)}/contar/${encodeURIComponent(itemId)}`, {
                    Revision: row.dataset.revision,
                    Contado: parsed.normalized,
                    Comentario: comment
                });
                const item = data.item;
                row.dataset.estado = item.estado;
                row.dataset.revision = String(item.revision);
                row.dataset.referencia = item.referencia === null || item.referencia === undefined ? '' : formatNumber(item.referencia);
                const refCell = row.querySelector('[data-cell-ref]');
                if (refCell) refCell.textContent = formatNumber(item.referencia);

                if (data.saved) {
                    row.dataset.savedCount = formatNumber(item.contado);
                    row.dataset.savedDiff = item.diferencia === null || item.diferencia === undefined ? '' : formatNumber(item.diferencia);
                    row.dataset.savedComment = item.comentario || '';
                    if (document.activeElement !== countInput) {
                        countInput.value = row.dataset.savedCount;
                    }
                    renderDiffPreview(row);
                    setStatus(row, 'ok', 'Contado', item.contadoAt || '');
                } else {
                    row.dataset.savedCount = '';
                    row.dataset.savedDiff = '';
                    renderDiffPreview(row);
                    setStatus(row, 'warn', 'Recontar', 'Existencia cambió; confirma cantidad');
                }
                updateSummary(data.summary);
                applyFilters({ preserveFocused: true });
                showGridError('');
            } catch (err) {
                setStatus(row, 'error', 'Error', err.message);
            }
        });
    };

    const scheduleAutoSave = row => {
        const st = getState(row);
        if (st.timer) clearTimeout(st.timer);
        st.timer = setTimeout(() => {
            st.timer = null;
            saveRow(row);
        }, 650);
    };

    const visibleRows = () => rows.filter(r => !r.hidden);

    const moveFocusVertical = (currentRow, selector, delta) => {
        const list = visibleRows();
        const idx = list.indexOf(currentRow);
        if (idx < 0) return;
        const targetRow = list[idx + delta];
        const targetInput = targetRow?.querySelector(selector);
        if (targetInput) {
            targetInput.focus();
            targetInput.select?.();
        }
    };

    rows.forEach(row => {
        const countInput = row.querySelector('[data-cell-count]');
        const commentInput = row.querySelector('[data-cell-comment]');
        if (!countInput || !commentInput) return;

        row.querySelectorAll('.toma-cell-edit').forEach(cell => {
            cell.addEventListener('mousedown', event => {
                if (event.target.tagName === 'INPUT') return;
                const inp = cell.querySelector('input');
                if (inp) {
                    event.preventDefault();
                    inp.focus();
                }
            });
        });

        countInput.addEventListener('wheel', event => {
            if (document.activeElement === countInput) event.preventDefault();
        }, { passive: false });

        row.addEventListener('focusin', () => {
            if (row.dataset.referencia === '' || row.dataset.estado === 'Recontar') {
                ensureStarted(row);
            }
        });

        countInput.addEventListener('input', () => {
            renderDiffPreview(row);
            const st = getState(row);
            const parsed = parseQuantity(countInput.value);
            if (row.dataset.estado === 'Contado' && !st.startingForEdit && (parsed.empty || parsed.error || Number(parsed.normalized) !== Number(row.dataset.savedCount))) {
                st.startingForEdit = true;
                ensureStarted(row, true);
            }
            if (!parsed.empty && !parsed.error) {
                countInput.removeAttribute('aria-invalid');
                scheduleAutoSave(row);
            } else if (st.timer) {
                clearTimeout(st.timer);
                st.timer = null;
            }
        });

        commentInput.addEventListener('input', () => {
            const parsed = parseQuantity(countInput.value);
            if (!parsed.empty && !parsed.error) {
                scheduleAutoSave(row);
            }
        });

        const handleCellKeydown = (event, selector) => {
            if (event.key === 'Enter') {
                event.preventDefault();
                saveRow(row, { forceRecountConfirm: true });
                moveFocusVertical(row, selector, event.shiftKey ? -1 : 1);
            } else if (event.key === 'ArrowDown') {
                event.preventDefault();
                saveRow(row);
                moveFocusVertical(row, selector, 1);
            } else if (event.key === 'ArrowUp') {
                event.preventDefault();
                saveRow(row);
                moveFocusVertical(row, selector, -1);
            } else if (event.key === 'Escape') {
                const st = getState(row);
                if (st.timer) {
                    clearTimeout(st.timer);
                    st.timer = null;
                }
                countInput.value = row.dataset.savedCount || '';
                commentInput.value = row.dataset.savedComment || '';
                countInput.removeAttribute('aria-invalid');
                renderDiffPreview(row);
                if (row.dataset.estado === 'Contado') {
                    setStatus(row, 'ok', 'Contado', row.querySelector('[data-status-meta]')?.textContent || '');
                } else if (row.dataset.estado === 'Recontar') {
                    setStatus(row, 'warn', 'Recontar', 'Existencia cambió; confirma cantidad');
                } else {
                    setStatus(row, 'pending', 'Pendiente', '');
                }
            }
        };

        countInput.addEventListener('keydown', event => handleCellKeydown(event, '[data-cell-count]'));
        commentInput.addEventListener('keydown', event => handleCellKeydown(event, '[data-cell-comment]'));

        row.addEventListener('focusout', event => {
            if (event.relatedTarget && row.contains(event.relatedTarget)) return;
            saveRow(row).then(() => applyFilters());
        });

        countInput.addEventListener('paste', event => {
            const text = event.clipboardData?.getData('text/plain') ?? '';
            if (!text.includes('\n') && !text.includes('\t')) return;
            event.preventDefault();
            const lines = text.replace(/\r\n/g, '\n').replace(/\r/g, '\n').split('\n');
            if (lines.length && lines[lines.length - 1] === '') lines.pop();
            const list = visibleRows();
            const startIdx = list.indexOf(row);
            if (startIdx < 0) return;

            (async () => {
                for (let offset = 0; offset < lines.length; offset++) {
                    const targetRow = list[startIdx + offset];
                    if (!targetRow) break;
                    const cols = lines[offset].split('\t');
                    const rawQty = (cols[0] ?? '').trim();
                    const rawNote = cols.length > 1 ? cols.slice(1).join(' ').trim().slice(0, 500) : null;
                    const rCount = targetRow.querySelector('[data-cell-count]');
                    const rComment = targetRow.querySelector('[data-cell-comment]');
                    if (!rCount || !rComment) continue;
                    if (rawNote !== null) rComment.value = rawNote;
                    if (rawQty === '') continue;
                    rCount.value = rawQty.replace(',', '.');
                    renderDiffPreview(targetRow);
                    await saveRow(targetRow, { forceRecountConfirm: true });
                }
            })();
        });
    });

    document.querySelector('[data-open-toma]')?.addEventListener('click', async () => {
        for (const r of rows) {
            const st = getState(r);
            if (st.timer) {
                await saveRow(r);
            } else {
                await st.queue;
            }
        }
        const pendingRows = rows.filter(r => r.dataset.estado !== 'Contado' || (r.querySelector('[data-cell-count]')?.value.trim() ?? '') === '');
        if (pendingRows.length > 0) {
            if (searchInput) searchInput.value = '';
            activeFilter = 'pending';
            kpiButtons.forEach(b => b.classList.toggle('is-active', b.dataset.kpiFilter === 'pending'));
            applyFilters();
            pendingRows.forEach(r => {
                r.querySelector('[data-cell-count]')?.setAttribute('aria-invalid', 'true');
                const isRecount = r.dataset.estado === 'Recontar';
                setStatus(r, 'error', isRecount ? 'Recontar' : 'Pendiente', isRecount ? 'Existencia cambió; confirma la cantidad' : 'Casilla pendiente; escribe 0 si no hay');
            });
            showGridError(`Faltan ${pendingRows.length} casilla(s) por llenar. Es obligatorio escribir 0 en los productos sin existencia física.`);
            const firstInput = pendingRows[0].querySelector('[data-cell-count]');
            if (firstInput) {
                firstInput.scrollIntoView({ behavior: 'smooth', block: 'center' });
                firstInput.focus({ preventScroll: true });
                firstInput.select?.();
            }
            return;
        }
        showGridError('');
        dialog?.showModal();
    });
})();
