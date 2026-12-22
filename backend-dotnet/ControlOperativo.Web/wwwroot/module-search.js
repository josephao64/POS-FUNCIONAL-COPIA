(() => {
    const dialog = document.getElementById('module-search-dialog');
    const trigger = document.getElementById('module-search-open');
    const closeButton = document.getElementById('module-search-close');
    const input = document.getElementById('module-search-input');
    const list = document.getElementById('module-search-results');
    const status = document.getElementById('module-search-status');
    const menu = document.querySelector('.menu-container');
    const sidebarInput = document.getElementById('sidebar-menu-search');
    const sidebarClear = document.getElementById('sidebar-menu-search-clear');
    const sidebarEmpty = document.getElementById('sidebar-menu-search-empty');
    if (!menu) return;

    const aliases = [
        ['/caja', 'turnos apertura cierre efectivo arqueo'],
        ['/pos', 'punto de venta ventas tickets pedidos'],
        ['/ventas', 'punto de venta tickets historial'],
        ['/compras', 'abastecimiento proveedores facturas gastos egresos'],
        ['/gastos', 'egresos compras pagos administrativos'],
        ['/proveedores', 'compras abastecimiento facturas cuentas por pagar'],
        ['/productos?inventario=true', 'kardex cardex inventario existencias stock historial movimientos'],
        ['/productos', 'productos catálogo articulos insumos categorias presentaciones'],
        ['/productos/presentaciones', 'presentaciones tamanos variantes unificar productos catalogo'],
        ['/productos/categorias', 'categorias catalogo clasificacion menu pos'],
        ['/inventario/movimientos', 'movimientos de inventario ajustes entradas salidas mermas existencias kardex stock'],
        ['/inventario/cargas', 'carga masiva inventario excel csv plantilla reposicion inicial existencias stock lote'],
        ['/inventario/abastecimiento', 'abastecimiento pedidos bodega recepciones traslados sucursal credito interno estado de cuenta'],
        ['/inventario/traslados', 'bodega central traslados pedidos lotes vencimientos fefo credito interno reportes abastecimiento'],
        ['/inventario/bodega/compras', 'compra bodega central factura proveedor lotes recepcion parcial'],
        ['/inventario/tomas', 'tomas fisicas conteo inventario diferencias arqueo stock'],
        ['/productos/recetas', 'recetas subrecetas cocina ingredientes insumos preparación'],
        ['/cocina-configuracion', 'cocina areas barra bebidas sonido audio impresora impresoras comandas preparacion'],
        ['/configuracion-comprobantes', 'comprobantes tickets fel impresora ventas'],
        ['/finanzas', 'bancos cuentas por pagar pagos depósitos liquidaciones reportes agenda resultados'],
        ['/usuarios', 'cuentas accesos personal seguridad'],
        ['/sucursales', 'locales sedes sucursales']
    ];
    const normalize = value => (value || '').normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLocaleLowerCase('es-GT').trim();
    const groupLabels = [...menu.querySelectorAll('.menu-group-label')];
    const modules = [...menu.querySelectorAll('a.menu-link')].map((link, index) => {
        const url = new URL(link.getAttribute('href'), window.location.origin);
        const path = url.pathname.toLowerCase();
        const fullPath = `${path}${url.search.toLowerCase()}`;
        const groupEl = groupLabels.filter(label => label.compareDocumentPosition(link) & Node.DOCUMENT_POSITION_FOLLOWING).at(-1) || null;
        const group = groupEl?.textContent?.trim() || 'MÓDULOS';
        const label = link.querySelector('span')?.textContent?.trim() || link.textContent.trim();
        const extra = aliases
            .filter(([prefix]) => prefix.includes('?') ? fullPath === prefix : (path.startsWith(prefix) && !(prefix === '/productos' && url.search.toLowerCase().includes('inventario=true'))))
            .map(([, words]) => words)
            .join(' ');
        return { label, group, groupEl, itemEl: link.closest('.menu-item'), href: `${url.pathname}${url.search}${url.hash}`, search: normalize(`${label} ${group} ${extra}`), index };
    });

    function filterSidebarMenu() {
        if (!sidebarInput) return;
        const terms = normalize(sidebarInput.value).split(/\s+/).filter(Boolean);
        const hasQuery = terms.length > 0;
        if (sidebarClear) sidebarClear.hidden = !hasQuery;

        const visibleGroups = new Set();
        let visibleCount = 0;
        modules.forEach(module => {
            const matched = !hasQuery || terms.every(term => module.search.includes(term));
            if (module.itemEl) module.itemEl.hidden = !matched;
            if (matched) {
                visibleCount++;
                if (module.groupEl) visibleGroups.add(module.groupEl);
            }
        });
        groupLabels.forEach(label => {
            label.hidden = hasQuery && !visibleGroups.has(label);
        });
        if (sidebarEmpty) sidebarEmpty.hidden = !hasQuery || visibleCount > 0;
    }

    if (sidebarInput) {
        let sidebarComposing = false;
        sidebarInput.addEventListener('compositionstart', () => { sidebarComposing = true; });
        sidebarInput.addEventListener('compositionend', () => { sidebarComposing = false; filterSidebarMenu(); });
        sidebarInput.addEventListener('input', () => { if (!sidebarComposing) filterSidebarMenu(); });
        sidebarInput.addEventListener('keydown', event => {
            if (sidebarComposing || event.isComposing || event.keyCode === 229) return;
            if (event.key === 'Escape' && sidebarInput.value) {
                event.preventDefault();
                event.stopPropagation();
                sidebarInput.value = '';
                filterSidebarMenu();
            } else if (event.key === 'Enter' && normalize(sidebarInput.value)) {
                const firstVisible = modules.find(m => m.itemEl && !m.itemEl.hidden);
                if (firstVisible) {
                    event.preventDefault();
                    window.location.assign(firstVisible.href);
                }
            }
        });
        sidebarClear?.addEventListener('click', () => {
            sidebarInput.value = '';
            filterSidebarMenu();
            sidebarInput.focus();
        });
    }

    if (!dialog || !trigger || !input || !list || !status) return;

    let matches = [];
    let activeIndex = -1;
    let composing = false;

    function setActive(index) {
        activeIndex = index >= 0 && index < matches.length ? index : -1;
        const options = list.querySelectorAll('[role="option"]');
        options.forEach((option, optionIndex) => option.setAttribute('aria-selected', String(optionIndex === activeIndex)));
        const active = activeIndex < 0 ? null : options[activeIndex];
        if (active) {
            input.setAttribute('aria-activedescendant', active.id);
            active.scrollIntoView({ block: 'nearest' });
        } else {
            input.removeAttribute('aria-activedescendant');
        }
    }

    function choose(index) {
        const selected = matches[index];
        if (!selected) return;
        window.location.assign(selected.href);
    }

    function render() {
        const terms = normalize(input.value).split(/\s+/).filter(Boolean);
        matches = modules.filter(module => terms.every(term => module.search.includes(term)));
        activeIndex = -1;
        list.replaceChildren();
        matches.forEach((module, index) => {
            const option = document.createElement('li');
            option.id = `module-search-option-${index}`;
            option.className = 'module-search-option';
            option.setAttribute('role', 'option');
            option.setAttribute('aria-selected', 'false');
            option.tabIndex = -1;

            const label = document.createElement('span');
            label.className = 'module-search-option-label';
            label.textContent = module.label;
            const group = document.createElement('span');
            group.className = 'module-search-option-group';
            group.textContent = module.group;
            const hint = document.createElement('kbd');
            hint.className = 'module-search-option-hint';
            hint.textContent = 'Enter';
            hint.setAttribute('aria-hidden', 'true');
            option.append(label, group, hint);
            option.addEventListener('pointerenter', () => setActive(index));
            option.addEventListener('click', () => choose(index));
            list.append(option);
        });

        const hasMatches = matches.length > 0;
        list.hidden = !hasMatches;
        input.setAttribute('aria-expanded', String(hasMatches));
        status.textContent = hasMatches
            ? terms.length ? `${matches.length} ${matches.length === 1 ? 'módulo encontrado' : 'módulos encontrados'}.` : `${matches.length} módulos disponibles. Escribe para filtrar.`
            : 'No encontramos módulos con ese nombre. Prueba con otra palabra.';
    }

    function openPalette() {
        if (!dialog.open) dialog.showModal();
        input.value = '';
        render();
        requestAnimationFrame(() => input.focus());
    }

    trigger.addEventListener('click', openPalette);
    closeButton?.addEventListener('click', () => dialog.close());
    dialog.addEventListener('click', event => {
        if (event.target === dialog) dialog.close();
    });
    dialog.addEventListener('close', () => {
        input.value = '';
        input.removeAttribute('aria-activedescendant');
        input.setAttribute('aria-expanded', 'false');
        if (trigger.isConnected) trigger.focus();
    });
    input.addEventListener('compositionstart', () => { composing = true; });
    input.addEventListener('compositionend', () => { composing = false; render(); });
    input.addEventListener('input', () => { if (!composing) render(); });
    input.addEventListener('keydown', event => {
        if (composing || event.isComposing || event.keyCode === 229) return;
        if (event.key === 'ArrowDown' && matches.length) {
            event.preventDefault();
            setActive(activeIndex < matches.length - 1 ? activeIndex + 1 : 0);
        } else if (event.key === 'ArrowUp' && matches.length) {
            event.preventDefault();
            setActive(activeIndex > 0 ? activeIndex - 1 : matches.length - 1);
        } else if (event.key === 'Enter' && activeIndex >= 0) {
            event.preventDefault();
            choose(activeIndex);
        }
    });
    window.addEventListener('keydown', event => {
        if (event.defaultPrevented || event.isComposing || event.altKey || event.shiftKey || !(event.ctrlKey || event.metaKey) || event.key.toLowerCase() !== 'k') return;
        event.preventDefault();
        if (dialog.open) {
            input.focus();
            input.select();
        } else {
            openPalette();
        }
    });
})();
