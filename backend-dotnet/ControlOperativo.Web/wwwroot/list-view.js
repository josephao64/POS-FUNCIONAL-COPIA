// Vista de listas compartida (ver list-view.css).
// - [data-lv]: contenedor con búsqueda [data-lv-search], filtros [data-lv-filter="clave:valor" | "all"],
//   filas [data-lv-row] (data-search + data-*), conteo [data-lv-count] y vacío [data-lv-empty].
//   La búsqueda y el filtro se recuerdan por pestaña (sessionStorage) para volver al mismo punto.
// - Fila: al hacer clic (o Enter) se activa su acción principal [data-lv-open].
// - [data-lv-dialog]: diálogo con formulario; [data-lv-cancel] y Escape descartan los cambios.
//   [data-lv-dialog-open="id"] lo abre y, con data-lv-fill='{"campo":"valor"}', rellena el formulario.
(() => {
    const normalize = v => String(v || '').normalize('NFD').replace(/[̀-ͯ]/g, '').toLocaleLowerCase().trim();
    const store = {
        get(key) { try { return JSON.parse(window.sessionStorage.getItem(key) || 'null'); } catch { return null; } },
        set(key, value) { try { window.sessionStorage.setItem(key, JSON.stringify(value)); } catch { /* sin almacenamiento */ } }
    };

    function initList(root) {
        const rows = [...root.querySelectorAll('[data-lv-row]')];
        const search = root.querySelector('[data-lv-search]');
        const pills = [...root.querySelectorAll('[data-lv-filter]')];
        const count = root.querySelector('[data-lv-count]');
        const empty = root.querySelector('[data-lv-empty]');
        const unit = count?.dataset.lvUnit || 'registros';
        const key = root.id ? `lv:${location.pathname}:${root.id}` : null;
        let filter = 'all';

        const matches = (row, f) => {
            if (!f || f === 'all') return true;
            const [name, value] = f.split(':');
            return (row.dataset[name] ?? '') === value;
        };

        function apply(persist = true) {
            const q = normalize(search?.value);
            let visible = 0;
            for (const row of rows) {
                const show = (!q || normalize(row.dataset.search || row.textContent).includes(q)) && matches(row, filter);
                row.hidden = !show;
                if (show) visible += 1;
            }
            if (count) count.textContent = visible === rows.length ? `${rows.length} ${unit}` : `${visible} de ${rows.length} ${unit}`;
            if (empty) empty.hidden = visible > 0 || rows.length === 0;
            if (persist && key) store.set(key, { q: search?.value || '', filter });
        }

        function setFilter(value) {
            filter = pills.some(p => p.dataset.lvFilter === value) ? value : 'all';
            for (const p of pills) {
                const on = p.dataset.lvFilter === filter;
                p.classList.toggle('is-active', on);
                p.setAttribute('aria-pressed', on ? 'true' : 'false');
            }
        }

        if (!search && pills.length === 0) return;
        const saved = key ? store.get(key) : null;
        if (saved && search && !search.value) search.value = saved.q || '';
        setFilter(saved?.filter || pills.find(p => p.classList.contains('is-active'))?.dataset.lvFilter || 'all');
        search?.addEventListener('input', () => apply());
        for (const p of pills) p.addEventListener('click', () => { setFilter(p.dataset.lvFilter); apply(); });
        apply(false);
    }

    document.querySelectorAll('[data-lv]').forEach(initList);

    // Fila clicable: delega en la acción principal sin interferir con enlaces, botones o selección de texto.
    const interactive = 'a, button, input, select, textarea, label, summary, [role="button"], form';
    function openRow(row) {
        const target = row.querySelector('[data-lv-open]');
        if (target) target.click();
    }
    document.addEventListener('click', e => {
        const row = e.target.closest('[data-lv-row]');
        if (!row || e.target.closest(interactive)) return;
        if (String(window.getSelection?.() || '').trim()) return;
        openRow(row);
    });
    document.addEventListener('keydown', e => {
        if (e.key !== 'Enter' && e.key !== ' ') return;
        const row = e.target.closest?.('[data-lv-row]');
        if (!row || row !== e.target) return;
        e.preventDefault();
        openRow(row);
    });

    // Diálogo de edición: Cancelar, la X, Escape o un clic fuera descartan lo escrito.
    function discard(dialog) {
        dialog.querySelectorAll('form').forEach(f => f.reset());
        if (dialog.open) dialog.close();
        const opener = dialog._lvOpener;
        if (opener && document.contains(opener)) opener.focus();
    }
    function fill(dialog, data) {
        const form = dialog.querySelector('form');
        if (!form) return;
        // Restaura los valores originales del marcado antes de aplicar los del registro elegido.
        const fields = [...form.elements].filter(f => f.name && 'defaultValue' in f);
        if (!form._lvOriginal) form._lvOriginal = new Map(fields.map(f => [f, f.type === 'checkbox' ? f.defaultChecked : f.defaultValue]));
        for (const [f, original] of form._lvOriginal) { if (f.type === 'checkbox') f.defaultChecked = original; else f.defaultValue = original; }
        form.reset();
        for (const [name, value] of Object.entries(data || {})) {
            const field = form.elements.namedItem(name);
            if (!field) continue;
            if (field.type === 'checkbox') field.checked = Boolean(value);
            else field.value = value ?? '';
            // Conserva el valor como predeterminado para que Cancelar vuelva a él y no a vacío.
            if (field.type === 'checkbox') field.defaultChecked = field.checked; else if ('defaultValue' in field) field.defaultValue = field.value;
            else if (field.options) [...field.options].forEach(o => { o.defaultSelected = o.selected; });
        }
        for (const el of dialog.querySelectorAll('[data-lv-show-when]')) {
            const [name, value] = el.dataset.lvShowWhen.split(':');
            el.hidden = String((data || {})[name] ?? '') !== value;
        }
        for (const el of dialog.querySelectorAll('[data-lv-readonly-when]')) {
            const [name, value] = el.dataset.lvReadonlyWhen.split(':');
            el.readOnly = String((data || {})[name] ?? '') === value;
        }
        for (const el of dialog.querySelectorAll('[data-lv-text]')) {
            const value = (data || {})[el.dataset.lvText];
            if (value !== undefined) el.textContent = value;
        }
    }
    document.querySelectorAll('dialog[data-lv-dialog]').forEach(dialog => {
        dialog.addEventListener('click', e => {
            if (e.target === dialog || e.target.closest('[data-lv-cancel]')) { e.preventDefault(); discard(dialog); }
        });
        dialog.addEventListener('cancel', e => { e.preventDefault(); discard(dialog); });
        if (dialog.hasAttribute('data-lv-open-on-load')) dialog.showModal();
    });
    document.addEventListener('click', e => {
        const opener = e.target.closest('[data-lv-dialog-open]');
        if (!opener) return;
        const dialog = document.getElementById(opener.dataset.lvDialogOpen);
        if (!dialog) return;
        e.preventDefault();
        let data = {};
        try { data = JSON.parse(opener.dataset.lvFill || '{}'); } catch { data = {}; }
        fill(dialog, data);
        dialog._lvOpener = opener.closest('[data-lv-row]') || opener;
        dialog.showModal();
        dialog.querySelector('[autofocus], input:not([type="hidden"]):not([readonly]), select, textarea')?.focus();
    });
})();
