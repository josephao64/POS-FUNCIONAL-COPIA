(() => {
    const dialog = document.querySelector("[data-dashboard-dialog]");
    const form = dialog?.querySelector("[data-dashboard-preferences-form]");
    const checks = dialog?.querySelector("[data-dashboard-widget-checks]");
    const orderList = dialog?.querySelector("[data-dashboard-widget-order]");
    const limitSelects = [...document.querySelectorAll("[data-dashboard-visible-limit]")];
    const status = dialog?.querySelector("[data-dashboard-save-status]");
    const initialRoot = document.querySelector("[data-dashboard-personalizer]");
    if (!initialRoot || !dialog || !form || !checks || !orderList || !limitSelects.length || !status) return;

    let root = initialRoot;
    let widgets = [...root.querySelectorAll("[data-dashboard-widget]")];
    let defaultOrder = widgets.map(widget => widget.dataset.dashboardWidget);
    let widgetById = new Map(widgets.map(widget => [widget.dataset.dashboardWidget, widget]));

    const readArray = (el, name) => {
        try { const value = JSON.parse(el.dataset[name] || "[]"); return Array.isArray(value) ? value : []; }
        catch { return []; }
    };
    const validOrder = [...readArray(root, "widgetOrder").filter(id => widgetById.has(id))];
    defaultOrder.forEach(id => { if (!validOrder.includes(id)) validOrder.push(id); });
    const validVisible = new Set(readArray(root, "visibleWidgets").filter(id => widgetById.has(id)));
    let parsedSizes = {};
    try { parsedSizes = JSON.parse(root.dataset.widgetSizes || "{}"); } catch { parsedSizes = {}; }
    if (!validVisible.size) defaultOrder.forEach(id => validVisible.add(id));
    const state = {
        visibleLimit: [4, 8, 12, 16].includes(Number(root.dataset.visibleLimit)) ? Number(root.dataset.visibleLimit) : 16,
        visible: validVisible,
        order: validOrder,
        sizes: parsedSizes && typeof parsedSizes === "object" ? parsedSizes : {}
    };
    let saveTimer;
    let changeRevision = 0;
    let saveQueue = Promise.resolve();
    let dragId = null;

    const bindRoot = () => {
        const nextRoot = document.querySelector("[data-dashboard-personalizer]");
        if (!nextRoot) return;
        root = nextRoot;
        widgets = [...root.querySelectorAll("[data-dashboard-widget]")];
        defaultOrder = widgets.map(widget => widget.dataset.dashboardWidget);
        widgetById = new Map(widgets.map(widget => [widget.dataset.dashboardWidget, widget]));
        // Flatten dashboard groups so each card is an independent, reorderable grid item.
        widgets.forEach(widget => root.append(widget));
        root.querySelectorAll(".bc-kpi-grid, .bc-dash-grid").forEach(group => {
            if (!group.children.length) group.remove();
        });
    };

    const apply = () => {
        state.order.forEach((id, index) => {
            const widget = widgetById.get(id);
            if (widget) {
                root.append(widget);
                widget.hidden = !state.visible.has(id) || index >= state.visibleLimit;
                widget.dataset.widgetSize = state.sizes[id] === "wide" ? "wide" : "normal";
            }
        });
        limitSelects.forEach(select => { select.value = String(state.visibleLimit); });
    };

    bindRoot();

    const scheduleSave = () => {
        changeRevision++;
        status.textContent = "Guardando cambios…";
        window.clearTimeout(saveTimer);
        saveTimer = window.setTimeout(() => {
            const revision = changeRevision;
            saveQueue = saveQueue.then(() => save(revision)).catch(() => {
                if (revision === changeRevision) status.textContent = "No se guardó. Revisa tu conexión e inténtalo de nuevo.";
            });
        }, 450);
    };

    const save = async revision => {
        const token = form.querySelector('input[name="__RequestVerificationToken"]')?.value;
        if (!token) { status.textContent = "No se pudo validar la sesión. Recarga la página."; return; }
        try {
            const response = await fetch("/dashboard/preferencias", {
                method: "POST",
                credentials: "same-origin",
                headers: { "Content-Type": "application/json", "RequestVerificationToken": token },
                body: JSON.stringify({ dashboard: root.dataset.dashboard, visibleLimit: state.visibleLimit,
                    visibleWidgets: [...state.visible], widgetOrder: state.order, widgetSizes: state.sizes })
            });
            if (!response.ok) throw new Error(`HTTP ${response.status}`);
            const normalized = await response.json();
            if (revision !== changeRevision) return;
            state.visibleLimit = normalized.visibleLimit;
            state.visible = new Set(normalized.visibleWidgets);
            state.order = normalized.widgetOrder;
            state.sizes = normalized.widgetSizes || {};
            root.dataset.visibleLimit = String(state.visibleLimit);
            root.dataset.visibleWidgets = JSON.stringify([...state.visible]);
            root.dataset.widgetOrder = JSON.stringify(state.order);
            root.dataset.widgetSizes = JSON.stringify(state.sizes);
            apply();
            status.textContent = "Preferencias guardadas.";
        } catch {
            status.textContent = "No se guardó. Revisa tu conexión e inténtalo de nuevo.";
        }
    };

    const renderOrder = () => {
        checks.replaceChildren();
        orderList.replaceChildren();
        state.order.forEach((id, index) => {
            const widget = widgetById.get(id);
            if (!widget) return;
            const label = widget.dataset.dashboardLabel || id;
            const checkLabel = document.createElement("label");
            checkLabel.className = "dashboard-preferences-check";
            const check = document.createElement("input");
            check.type = "checkbox";
            check.checked = state.visible.has(id);
            check.dataset.widgetId = id;
            const text = document.createElement("span");
            text.textContent = label;
            checkLabel.append(check, text);
            checks.append(checkLabel);

            const item = document.createElement("li");
            item.draggable = true;
            item.dataset.widgetId = id;
            const name = document.createElement("span");
            name.textContent = label;
            const controls = document.createElement("div");
            controls.className = "dashboard-preferences-move";
            for (const [direction, glyph, textLabel, disabled] of [
                ["up", "↑", `Subir ${label}`, index === 0], ["down", "↓", `Bajar ${label}`, index === state.order.length - 1]
            ]) {
                const button = document.createElement("button");
                button.type = "button";
                button.dataset.move = direction;
                button.dataset.widgetId = id;
                button.setAttribute("aria-label", textLabel);
                button.disabled = disabled;
                button.textContent = glyph;
                controls.append(button);
            }
            item.append(name, controls);
            if (Object.prototype.hasOwnProperty.call(state.sizes, id)) {
                const size = document.createElement("select");
                size.className = "dashboard-preferences-size";
                size.dataset.sizeId = id;
                size.setAttribute("aria-label", `Tamaño de ${label}`);
                size.innerHTML = '<option value="normal">Estándar</option><option value="wide">Ampliada</option>';
                size.value = state.sizes[id] === "wide" ? "wide" : "normal";
                item.append(size);
            }
            orderList.append(item);
        });
        limitSelects.forEach(select => { select.value = String(state.visibleLimit); });
    };

    document.querySelectorAll("[data-open-dashboard-settings]").forEach(button => button.addEventListener("click", () => {
        renderOrder();
        dialog.showModal();
    }));
    dialog.querySelectorAll("[data-close-dashboard-settings]").forEach(button => button.addEventListener("click", () => dialog.close()));
    dialog.addEventListener("click", event => { if (event.target === dialog) dialog.close(); });
    form.addEventListener("submit", event => event.preventDefault());
    checks.addEventListener("change", event => {
        const input = event.target.closest("input[data-widget-id]");
        if (!input) return;
        if (input.checked) state.visible.add(input.dataset.widgetId);
        else {
            if (state.visible.size <= 1) { input.checked = true; return; }
            state.visible.delete(input.dataset.widgetId);
        }
        apply(); scheduleSave();
    });
    limitSelects.forEach(select => select.addEventListener("change", () => {
        state.visibleLimit = Number(select.value);
        limitSelects.forEach(other => { other.value = String(state.visibleLimit); });
        apply(); scheduleSave();
    }));
    orderList.addEventListener("change", event => {
        const select = event.target.closest("select[data-size-id]");
        if (!select) return;
        state.sizes[select.dataset.sizeId] = select.value === "wide" ? "wide" : "normal";
        apply(); scheduleSave();
    });
    orderList.addEventListener("click", event => {
        const button = event.target.closest("button[data-move]");
        if (!button) return;
        const index = state.order.indexOf(button.dataset.widgetId);
        const nextIndex = button.dataset.move === "up" ? index - 1 : index + 1;
        if (index < 0 || nextIndex < 0 || nextIndex >= state.order.length) return;
        [state.order[index], state.order[nextIndex]] = [state.order[nextIndex], state.order[index]];
        renderOrder(); apply(); scheduleSave();
        orderList.querySelector(`[data-widget-id="${CSS.escape(state.order[nextIndex])}"] button[data-move="${button.dataset.move === "up" ? "up" : "down"}"]`)?.focus();
    });
    orderList.addEventListener("dragstart", event => {
        const item = event.target.closest("li[data-widget-id]");
        if (!item) return;
        dragId = item.dataset.widgetId;
        event.dataTransfer?.setData("text/plain", dragId);
        if (event.dataTransfer) event.dataTransfer.effectAllowed = "move";
    });
    orderList.addEventListener("dragover", event => {
        if (event.target.closest("li[data-widget-id]")) event.preventDefault();
    });
    orderList.addEventListener("drop", event => {
        const target = event.target.closest("li[data-widget-id]");
        const sourceId = dragId || event.dataTransfer?.getData("text/plain");
        if (!target || !sourceId || sourceId === target.dataset.widgetId) return;
        event.preventDefault();
        const from = state.order.indexOf(sourceId);
        const to = state.order.indexOf(target.dataset.widgetId);
        if (from < 0 || to < 0) return;
        state.order.splice(to, 0, state.order.splice(from, 1)[0]);
        dragId = null; renderOrder(); apply(); scheduleSave();
    });
    dialog.querySelector("[data-restore-dashboard-defaults]")?.addEventListener("click", () => {
        state.visible = new Set(defaultOrder);
        state.order = [...defaultOrder];
        state.visibleLimit = 16;
        state.sizes = Object.fromEntries(Object.keys(state.sizes).map(id => [id, "normal"]));
        renderOrder(); apply(); scheduleSave();
    });

    apply();

    // Progressive enhancement: refresh dashboard and switch branches without full page reload.
    const page = document.querySelector("[data-dashboard-page]");
    const contentRegion = page?.querySelector("[data-dashboard-content]");
    const branchForm = page?.querySelector("[data-dashboard-branch-form]");
    const branchPicker = page?.querySelector("[data-dashboard-branch-picker]");
    const branchValue = page?.querySelector("[data-dashboard-branch-value]");
    const refreshLink = page?.querySelector("[data-dashboard-refresh]");
    const updatedTime = page?.querySelector("[data-dashboard-updated-at]");

    if (page && contentRegion) {
        let activeFetchController = null;

        const setLoading = isLoading => {
            page.classList.toggle("is-refreshing", isLoading);
            contentRegion.setAttribute("aria-busy", isLoading ? "true" : "false");
            if (refreshLink) {
                refreshLink.classList.toggle("is-loading", isLoading);
                refreshLink.setAttribute("aria-busy", isLoading ? "true" : "false");
            }
        };

        const syncBranchPicker = (branchId, nextDoc) => {
            if (!branchPicker) return;
            const nextValue = nextDoc?.querySelector("[data-dashboard-branch-value]")?.textContent?.trim();
            if (branchValue && nextValue) branchValue.textContent = nextValue;
            branchPicker.querySelectorAll("button[data-branch-id]").forEach(btn => {
                btn.setAttribute("aria-current", btn.dataset.branchId === branchId ? "true" : "false");
            });
            branchPicker.removeAttribute("open");
        };

        const loadDashboard = async (url, { pushUrl = false, branchId = null } = {}) => {
            if (activeFetchController) activeFetchController.abort();
            activeFetchController = new AbortController();
            setLoading(true);
            try {
                const response = await fetch(url, {
                    method: "GET",
                    credentials: "same-origin",
                    cache: "no-store",
                    headers: { "X-Requested-With": "XMLHttpRequest" },
                    signal: activeFetchController.signal
                });
                if (!response.ok) throw new Error(`HTTP ${response.status}`);
                const html = await response.text();
                const doc = new DOMParser().parseFromString(html, "text/html");
                const nextContent = doc.querySelector("[data-dashboard-content]");
                if (!nextContent) throw new Error("Missing dashboard content");

                contentRegion.replaceChildren(...nextContent.childNodes);

                const nextUpdated = doc.querySelector("[data-dashboard-updated-at]");
                if (updatedTime && nextUpdated) {
                    updatedTime.textContent = nextUpdated.textContent;
                    if (nextUpdated.hasAttribute("datetime")) {
                        updatedTime.setAttribute("datetime", nextUpdated.getAttribute("datetime"));
                    }
                }

                const nextRefresh = doc.querySelector("[data-dashboard-refresh]");
                if (refreshLink && nextRefresh) {
                    refreshLink.setAttribute("href", nextRefresh.getAttribute("href"));
                }

                if (branchId !== null) {
                    syncBranchPicker(branchId, doc);
                }

                if (pushUrl) {
                    const cleanUrl = new URL(url, window.location.origin);
                    if (branchId !== null) {
                        cleanUrl.searchParams.set("sucursalId", branchId);
                        cleanUrl.searchParams.delete("sucursalTrabajo");
                    }
                    window.history.replaceState({}, "", cleanUrl.pathname + cleanUrl.search);
                }

                bindRoot();
                apply();
            } catch (err) {
                if (err?.name === "AbortError") return;
                window.location.assign(url);
            } finally {
                setLoading(false);
                activeFetchController = null;
            }
        };

        if (refreshLink) {
            refreshLink.addEventListener("click", event => {
                if (event.metaKey || event.ctrlKey || event.shiftKey || event.button !== 0) return;
                event.preventDefault();
                loadDashboard(refreshLink.getAttribute("href") || window.location.href);
            });
        }

        if (branchForm && branchPicker) {
            branchForm.addEventListener("click", event => {
                const btn = event.target.closest("button[data-branch-id]");
                if (!btn) return;
                event.preventDefault();
                const branchId = btn.dataset.branchId || "all";
                const params = new URLSearchParams(new FormData(branchForm));
                params.set("sucursalTrabajo", branchId);
                params.set("sucursalId", branchId);
                const targetUrl = `/finanzas/dashboard?${params.toString()}`;
                loadDashboard(targetUrl, { pushUrl: true, branchId });
            });

            document.addEventListener("click", event => {
                if (branchPicker.open && !branchPicker.contains(event.target)) {
                    branchPicker.removeAttribute("open");
                }
            });

            document.addEventListener("keydown", event => {
                if (event.key === "Escape" && branchPicker.open) {
                    branchPicker.removeAttribute("open");
                    branchPicker.querySelector("summary")?.focus();
                }
            });
        }
    }
})();
