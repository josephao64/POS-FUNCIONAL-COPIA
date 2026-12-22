(() => {
    const SEARCH_THRESHOLD = 6;
    const ENHANCED_ATTR = "data-sistemi-select-enhanced";
    let instanceCounter = 0;
    let openInstance = null;

    const createSvg = (pathD, { size = 15, strokeWidth = 1.8, cls = "" } = {}) => {
        const ns = "http://www.w3.org/2000/svg";
        const svg = document.createElementNS(ns, "svg");
        svg.setAttribute("viewBox", "0 0 16 16");
        svg.setAttribute("width", String(size));
        svg.setAttribute("height", String(size));
        svg.setAttribute("fill", "none");
        svg.setAttribute("stroke", "currentColor");
        svg.setAttribute("stroke-width", String(strokeWidth));
        svg.setAttribute("stroke-linecap", "round");
        svg.setAttribute("stroke-linejoin", "round");
        svg.setAttribute("aria-hidden", "true");
        if (cls) svg.setAttribute("class", cls);
        const path = document.createElementNS(ns, "path");
        path.setAttribute("d", pathD);
        svg.append(path);
        return svg;
    };

    const createSearchIcon = () => {
        const ns = "http://www.w3.org/2000/svg";
        const svg = document.createElementNS(ns, "svg");
        svg.setAttribute("viewBox", "0 0 20 20");
        svg.setAttribute("width", "14");
        svg.setAttribute("height", "14");
        svg.setAttribute("fill", "none");
        svg.setAttribute("stroke", "currentColor");
        svg.setAttribute("stroke-width", "1.8");
        svg.setAttribute("stroke-linecap", "round");
        svg.setAttribute("aria-hidden", "true");
        svg.setAttribute("class", "sistemi-select-search-icon");
        const circle = document.createElementNS(ns, "circle");
        circle.setAttribute("cx", "9");
        circle.setAttribute("cy", "9");
        circle.setAttribute("r", "5.5");
        const line = document.createElementNS(ns, "path");
        line.setAttribute("d", "m13.5 13.5 3.5 3.5");
        svg.append(circle, line);
        return svg;
    };

    const shouldEnhance = select => {
        if (!(select instanceof HTMLSelectElement)) return false;
        if (select.hasAttribute(ENHANCED_ATTR)) return false;
        if (select.hasAttribute("data-native-select")) return false;
        if (select.multiple || select.size > 1) return false;
        if (select.closest(".sistemi-select")) return false;
        return true;
    };

    const positionPanel = inst => {
        const rect = inst.trigger.getBoundingClientRect();
        const panel = inst.panel;
        const margin = 10;
        const gap = 6;
        const minWidth = Math.max(rect.width, 180);
        const maxWidth = Math.min(420, window.innerWidth - margin * 2);
        const width = Math.min(Math.max(rect.width, minWidth), maxWidth);

        panel.style.width = `${width}px`;

        let left = rect.left;
        if (left + width > window.innerWidth - margin) {
            left = window.innerWidth - margin - width;
        }
        if (left < margin) left = margin;
        panel.style.left = `${left}px`;

        const spaceBelow = window.innerHeight - rect.bottom - margin - gap;
        const spaceAbove = rect.top - margin - gap;
        const estimatedHeight = Math.min(panel.scrollHeight || 260, 340);

        if (spaceBelow < Math.min(estimatedHeight, 190) && spaceAbove > spaceBelow) {
            panel.dataset.placement = "top";
            panel.style.top = "auto";
            panel.style.bottom = `${window.innerHeight - rect.top + gap}px`;
            const list = panel.querySelector(".sistemi-select-list");
            if (list) list.style.maxHeight = `${Math.max(120, Math.min(290, spaceAbove - 56))}px`;
        } else {
            panel.dataset.placement = "bottom";
            panel.style.bottom = "auto";
            panel.style.top = `${rect.bottom + gap}px`;
            const list = panel.querySelector(".sistemi-select-list");
            if (list) list.style.maxHeight = `${Math.max(120, Math.min(290, spaceBelow - 56))}px`;
        }
    };

    const closeOpen = ({ restoreFocus = false } = {}) => {
        if (!openInstance) return;
        const inst = openInstance;
        openInstance = null;
        inst.wrapper.classList.remove("is-open");
        inst.trigger.setAttribute("aria-expanded", "false");
        inst.trigger.removeAttribute("aria-activedescendant");
        inst.panel.hidden = true;
        inst.panel.remove();
        inst.optionItems.forEach(item => item.classList.remove("is-active"));
        if (restoreFocus && inst.trigger.isConnected) inst.trigger.focus();
    };

    const enhanceSelect = select => {
        if (!shouldEnhance(select)) return;
        const id = ++instanceCounter;
        const listId = `sistemi-select-list-${id}`;

        select.setAttribute(ENHANCED_ATTR, "true");

        // Detectar tamaño/ancho original antes de ocultar el select
        const isCompact =
            select.matches(".dashboard-preferences-size, .dashboard-incident-filter select") ||
            select.getAttribute("data-select-size") === "compact";
        const parentEl = select.parentElement;
        const computedWidth = select.style.width || "";
        const isFullWidth =
            select.classList.contains("form-select") ||
            select.classList.contains("form-control") ||
            parentEl?.tagName === "LABEL" && !parentEl.classList.contains("dashboard-visible-limit-control") && !parentEl.classList.contains("warehouse-visible-limit-control");

        const wrapper = document.createElement("span");
        wrapper.className = "sistemi-select";
        if (isCompact) wrapper.classList.add("is-compact");
        if (isFullWidth) wrapper.classList.add("is-full");
        if (computedWidth) wrapper.style.width = computedWidth;

        const trigger = document.createElement("button");
        trigger.type = "button";
        trigger.className = "sistemi-select-trigger";
        trigger.setAttribute("role", "combobox");
        trigger.setAttribute("aria-haspopup", "listbox");
        trigger.setAttribute("aria-expanded", "false");
        trigger.setAttribute("aria-controls", listId);
        if (select.hasAttribute("aria-label")) {
            trigger.setAttribute("aria-label", select.getAttribute("aria-label"));
        } else if (select.id) {
            const label = document.querySelector(`label[for="${CSS.escape(select.id)}"]`);
            if (label) {
                const clone = label.cloneNode(true);
                clone.querySelectorAll("select, input, textarea").forEach(el => el.remove());
                const text = clone.textContent.trim();
                if (text) trigger.setAttribute("aria-label", text);
            }
        }

        const valueWrap = document.createElement("span");
        valueWrap.className = "sistemi-select-value-wrap";
        const valueEl = document.createElement("span");
        valueEl.className = "sistemi-select-value";
        const countBadge = document.createElement("span");
        countBadge.className = "sistemi-select-count";
        countBadge.setAttribute("aria-hidden", "true");
        valueWrap.append(valueEl, countBadge);
        const chevron = createSvg("m4 6 4 4 4-4", { size: 15, strokeWidth: 1.8, cls: "sistemi-select-chevron" });
        trigger.append(valueWrap, chevron);

        const panel = document.createElement("div");
        panel.className = "sistemi-select-panel";
        panel.hidden = true;

        const searchWrap = document.createElement("div");
        searchWrap.className = "sistemi-select-search-wrap";
        const searchInput = document.createElement("input");
        searchInput.type = "search";
        searchInput.className = "sistemi-select-search";
        searchInput.placeholder = "Buscar…";
        searchInput.autocomplete = "off";
        searchInput.spellcheck = false;
        searchInput.setAttribute("aria-label", "Filtrar opciones");
        searchWrap.append(createSearchIcon(), searchInput);

        const listbox = document.createElement("ul");
        listbox.className = "sistemi-select-list";
        listbox.id = listId;
        listbox.setAttribute("role", "listbox");

        const emptyMsg = document.createElement("p");
        emptyMsg.className = "sistemi-select-empty";
        emptyMsg.textContent = "Sin coincidencias.";
        emptyMsg.hidden = true;

        panel.append(searchWrap, listbox, emptyMsg);

        // Insertar wrapper en el lugar exacto del <select>
        select.parentNode.insertBefore(wrapper, select);
        wrapper.append(select, trigger);
        select.classList.add("sistemi-select-native");
        select.tabIndex = -1;

        const inst = {
            select,
            wrapper,
            trigger,
            valueEl,
            countBadge,
            panel,
            searchWrap,
            searchInput,
            listbox,
            emptyMsg,
            optionItems: [],
            activeIndex: -1
        };

        const syncTrigger = () => {
            const selected = select.options[select.selectedIndex] || null;
            const text = selected ? selected.textContent.trim() : "";
            valueEl.textContent = text || "Seleccionar…";
            valueEl.classList.toggle("is-placeholder", !selected || selected.value === "");
            const totalOptions = select.options.length;
            const forceCount = select.hasAttribute("data-show-count") && select.getAttribute("data-show-count") !== "false";
            const hideCount = select.getAttribute("data-show-count") === "false";
            const showCount = !hideCount && (forceCount || totalOptions >= SEARCH_THRESHOLD);
            countBadge.hidden = !showCount;
            if (showCount) {
                countBadge.textContent = String(totalOptions);
                countBadge.classList.toggle("is-empty", totalOptions === 0);
                countBadge.title = totalOptions === 1 ? "1 opción" : `${totalOptions} opciones`;
            }
            trigger.disabled = select.disabled;
        };

        const getVisibleEnabled = () =>
            inst.optionItems.filter(item => !item.hidden && item.getAttribute("aria-disabled") !== "true");

        const setActiveItem = item => {
            inst.optionItems.forEach(o => o.classList.remove("is-active"));
            if (!item) {
                inst.activeIndex = -1;
                trigger.removeAttribute("aria-activedescendant");
                return;
            }
            const visible = getVisibleEnabled();
            inst.activeIndex = visible.indexOf(item);
            item.classList.add("is-active");
            item.scrollIntoView({ block: "nearest" });
            trigger.setAttribute("aria-activedescendant", item.id);
        };

        const buildOptions = () => {
            listbox.replaceChildren();
            inst.optionItems = [];
            let optCount = 0;

            const addOptionEl = (opt, parentGroupLabel = null) => {
                const li = document.createElement("li");
                li.id = `${listId}-opt-${optCount++}`;
                li.className = "sistemi-select-option";
                li.setAttribute("role", "option");
                li.dataset.index = String(opt.index);
                li.dataset.label = opt.textContent.trim();
                if (parentGroupLabel) li.dataset.group = parentGroupLabel;
                const isSelected = opt.index === select.selectedIndex;
                li.setAttribute("aria-selected", isSelected ? "true" : "false");
                if (opt.disabled) li.setAttribute("aria-disabled", "true");

                const check = createSvg("m3.5 8.5 3 3 6-6.5", { size: 15, strokeWidth: 2.1, cls: "sistemi-select-check" });
                const labelSpan = document.createElement("span");
                labelSpan.className = "sistemi-select-option-label";
                labelSpan.textContent = opt.textContent.trim();
                li.append(check, labelSpan);

                listbox.append(li);
                inst.optionItems.push(li);
            };

            [...select.children].forEach(child => {
                if (child.tagName === "OPTGROUP") {
                    const gLabel = document.createElement("li");
                    gLabel.className = "sistemi-select-group-label";
                    gLabel.setAttribute("role", "presentation");
                    gLabel.textContent = child.label || "";
                    gLabel.dataset.groupLabel = child.label || "";
                    listbox.append(gLabel);
                    [...child.children].forEach(opt => {
                        if (opt.tagName === "OPTION") addOptionEl(opt, child.label || "");
                    });
                } else if (child.tagName === "OPTION") {
                    addOptionEl(child);
                }
            });

            const showSearch = select.options.length >= SEARCH_THRESHOLD;
            searchWrap.hidden = !showSearch;
            emptyMsg.hidden = true;
        };

        const filterOptions = () => {
            const q = searchInput.value.trim().toLowerCase();
            let shown = 0;
            const visibleGroups = new Set();

            inst.optionItems.forEach(item => {
                const match = !q || (item.dataset.label || "").toLowerCase().includes(q);
                item.hidden = !match;
                if (match) {
                    shown++;
                    if (item.dataset.group) visibleGroups.add(item.dataset.group);
                }
            });

            listbox.querySelectorAll(".sistemi-select-group-label").forEach(gl => {
                gl.hidden = q.length > 0 && !visibleGroups.has(gl.dataset.groupLabel || "");
            });

            emptyMsg.hidden = shown > 0;
            const first = getVisibleEnabled()[0] || null;
            setActiveItem(first);
        };

        const selectByOptionIndex = optIndex => {
            const opt = select.options[optIndex];
            if (!opt || opt.disabled) return;
            const changed = select.selectedIndex !== optIndex;
            select.selectedIndex = optIndex;
            syncTrigger();
            closeOpen({ restoreFocus: true });
            if (changed) {
                select.dispatchEvent(new Event("input", { bubbles: true }));
                select.dispatchEvent(new Event("change", { bubbles: true }));
            }
        };

        const open = () => {
            if (select.disabled) return;
            if (openInstance === inst) {
                closeOpen({ restoreFocus: false });
                return;
            }
            if (openInstance) closeOpen({ restoreFocus: false });

            buildOptions();
            // Montar dentro del <dialog> abierto si existe (evita quedar detrás del top-layer)
            const hostDialog = select.closest("dialog[open]");
            (hostDialog || document.body).append(panel);
            panel.hidden = false;
            wrapper.classList.add("is-open");
            trigger.setAttribute("aria-expanded", "true");
            openInstance = inst;

            searchInput.value = "";
            positionPanel(inst);

            const selectedItem = inst.optionItems.find(
                item => item.getAttribute("aria-selected") === "true" && !item.hidden && item.getAttribute("aria-disabled") !== "true"
            );
            setActiveItem(selectedItem || getVisibleEnabled()[0] || null);

            if (!searchWrap.hidden) {
                window.requestAnimationFrame(() => searchInput.focus());
            }
        };

        const handleKeydown = event => {
            if (event.key === "Escape") {
                if (openInstance === inst) {
                    event.preventDefault();
                    event.stopPropagation();
                    closeOpen({ restoreFocus: true });
                }
                return;
            }

            if (openInstance !== inst) {
                if (["ArrowDown", "ArrowUp", "Enter", " "].includes(event.key)) {
                    event.preventDefault();
                    open();
                }
                return;
            }

            const visible = getVisibleEnabled();
            if (event.key === "ArrowDown") {
                event.preventDefault();
                if (!visible.length) return;
                const next = (inst.activeIndex + 1) % visible.length;
                setActiveItem(visible[next]);
            } else if (event.key === "ArrowUp") {
                event.preventDefault();
                if (!visible.length) return;
                const prev = (inst.activeIndex - 1 + visible.length) % visible.length;
                setActiveItem(visible[prev]);
            } else if (event.key === "Home") {
                event.preventDefault();
                if (visible.length) setActiveItem(visible[0]);
            } else if (event.key === "End") {
                event.preventDefault();
                if (visible.length) setActiveItem(visible[visible.length - 1]);
            } else if (event.key === "Enter") {
                event.preventDefault();
                if (inst.activeIndex >= 0 && visible[inst.activeIndex]) {
                    selectByOptionIndex(Number(visible[inst.activeIndex].dataset.index));
                }
            } else if (event.key === "Tab") {
                closeOpen({ restoreFocus: false });
            }
        };

        trigger.addEventListener("click", open);
        trigger.addEventListener("keydown", handleKeydown);
        searchInput.addEventListener("input", () => {
            filterOptions();
            positionPanel(inst);
        });
        searchInput.addEventListener("keydown", handleKeydown);

        listbox.addEventListener("click", event => {
            const item = event.target.closest('[role="option"]');
            if (!item || item.hidden || item.getAttribute("aria-disabled") === "true") return;
            selectByOptionIndex(Number(item.dataset.index));
        });

        listbox.addEventListener("mousemove", event => {
            const item = event.target.closest('[role="option"]');
            if (!item || item.hidden || item.getAttribute("aria-disabled") === "true") return;
            if (!item.classList.contains("is-active")) setActiveItem(item);
        });

        // Si el label envuelve al select o apunta con for=, enfocar el trigger
        if (select.id) {
            const label = document.querySelector(`label[for="${CSS.escape(select.id)}"]`);
            if (label) {
                label.addEventListener("click", event => {
                    if (event.target === trigger || wrapper.contains(event.target)) return;
                    event.preventDefault();
                    trigger.focus();
                });
            }
        }

        // Sincronizar cuando otro script cambie el value, disabled o las opciones del <select>
        select.addEventListener("change", syncTrigger);
        const valueDesc = Object.getOwnPropertyDescriptor(HTMLSelectElement.prototype, "value");
        const indexDesc = Object.getOwnPropertyDescriptor(HTMLSelectElement.prototype, "selectedIndex");
        if (valueDesc?.get && valueDesc?.set) {
            Object.defineProperty(select, "value", {
                configurable: true,
                get() { return valueDesc.get.call(this); },
                set(v) { valueDesc.set.call(this, v); syncTrigger(); }
            });
        }
        if (indexDesc?.get && indexDesc?.set) {
            Object.defineProperty(select, "selectedIndex", {
                configurable: true,
                get() { return indexDesc.get.call(this); },
                set(v) { indexDesc.set.call(this, v); syncTrigger(); }
            });
        }
        const optObserver = new MutationObserver(() => {
            syncTrigger();
            if (openInstance === inst) {
                buildOptions();
                positionPanel(inst);
            }
        });
        optObserver.observe(select, { childList: true, subtree: true, attributes: true, attributeFilter: ["disabled", "selected", "label"] });

        syncTrigger();
    };

    const enhanceAll = (root = document) => {
        if (root instanceof HTMLSelectElement) {
            enhanceSelect(root);
            return;
        }
        root.querySelectorAll?.("select").forEach(enhanceSelect);
    };

    // Eventos globales para cerrar el panel abierto
    document.addEventListener("click", event => {
        if (!openInstance) return;
        const t = event.target;
        if (openInstance.wrapper.contains(t) || openInstance.panel.contains(t)) return;
        closeOpen({ restoreFocus: false });
    });

    window.addEventListener("resize", () => {
        if (openInstance) positionPanel(openInstance);
    });

    document.addEventListener("scroll", event => {
        if (!openInstance) return;
        if (openInstance.panel.contains(event.target)) return;
        positionPanel(openInstance);
    }, true);

    // Inicializar al cargar y observar <select> creados dinámicamente
    const start = () => {
        enhanceAll(document);
        const domObserver = new MutationObserver(mutations => {
            mutations.forEach(mutation => {
                mutation.addedNodes.forEach(node => {
                    if (node.nodeType === 1) enhanceAll(node);
                });
            });
        });
        domObserver.observe(document.body, { childList: true, subtree: true });
    };

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", start, { once: true });
    } else {
        start();
    }
})();
