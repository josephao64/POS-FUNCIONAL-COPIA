(() => {
    const page = document.querySelector("[data-turnos-page]");
    if (!page) return;

    const dropdown = page.querySelector("[data-turnos-dropdown]");
    const trigger = dropdown?.querySelector("[data-turnos-trigger]");
    const panel = dropdown?.querySelector("[data-turnos-panel]");
    const valueLabel = dropdown?.querySelector("[data-turnos-value]");
    const triggerBadge = dropdown?.querySelector("[data-turnos-trigger-badge]");
    const searchInput = dropdown?.querySelector("[data-turnos-branch-search]");
    const listbox = dropdown?.querySelector("[data-turnos-listbox]");
    const emptyBranchMsg = dropdown?.querySelector("[data-turnos-branch-empty]");
    const hiddenInput = dropdown?.querySelector("[data-turnos-hidden-input]");
    const tableBody = page.querySelector("[data-turnos-tbody]");
    const summaryPill = page.querySelector("[data-turnos-summary]");
    const summaryText = page.querySelector("[data-turnos-summary-text]");
    const tableSearch = page.querySelector("[data-turnos-table-search]");
    const estadoLink = page.querySelector("[data-turnos-estado-link]");

    const options = listbox ? [...listbox.querySelectorAll('[role="option"]')] : [];
    let activeIndex = options.findIndex(o => o.getAttribute("aria-selected") === "true");
    let fetchController = null;

    const getVisibleOptions = () => options.filter(o => !o.hidden);

    const setSummary = count => {
        if (!summaryPill || !summaryText) return;
        const label = count === 1 ? "1 turno abierto" : `${count} turnos abiertos`;
        summaryText.textContent = label;
        summaryPill.classList.toggle("has-turns", count > 0);
    };

    const filterTableRows = () => {
        if (!tableBody) return;
        const query = (tableSearch?.value || "").trim().toLowerCase();
        const rows = [...tableBody.querySelectorAll("tr[data-turnos-row]")];
        const serverEmptyRow = tableBody.querySelector("tr[data-turnos-empty-server]");
        let clientEmptyRow = tableBody.querySelector("tr[data-turnos-empty-client]");

        if (!rows.length) {
            if (clientEmptyRow) clientEmptyRow.remove();
            setSummary(0);
            return;
        }

        let visibleCount = 0;
        rows.forEach(row => {
            const haystack = (row.dataset.search || row.textContent || "").toLowerCase();
            const match = !query || haystack.includes(query);
            row.hidden = !match;
            if (match) visibleCount++;
        });

        if (serverEmptyRow) serverEmptyRow.hidden = true;

        if (visibleCount === 0 && query) {
            if (!clientEmptyRow) {
                clientEmptyRow = document.createElement("tr");
                clientEmptyRow.setAttribute("data-turnos-empty-client", "");
                const td = document.createElement("td");
                td.colSpan = 8;
                td.className = "expense-empty";
                td.textContent = "No hay turnos que coincidan con la búsqueda.";
                clientEmptyRow.append(td);
                tableBody.append(clientEmptyRow);
            }
        } else if (clientEmptyRow) {
            clientEmptyRow.remove();
        }

        setSummary(visibleCount);
    };

    if (tableSearch) {
        tableSearch.addEventListener("input", filterTableRows);
    }

    if (!dropdown || !trigger || !panel || !listbox) return;

    const setActiveOption = option => {
        options.forEach(o => o.classList.remove("is-active"));
        if (!option) return;
        option.classList.add("is-active");
        option.scrollIntoView({ block: "nearest" });
        trigger.setAttribute("aria-activedescendant", option.id);
    };

    const filterBranches = () => {
        if (!searchInput) return;
        const q = searchInput.value.trim().toLowerCase();
        let shown = 0;
        options.forEach(opt => {
            const text = (opt.dataset.label || opt.textContent || "").toLowerCase();
            const match = !q || text.includes(q);
            opt.hidden = !match;
            if (match) shown++;
        });
        if (emptyBranchMsg) emptyBranchMsg.hidden = shown > 0;
        const visible = getVisibleOptions();
        if (visible.length) {
            activeIndex = 0;
            setActiveOption(visible[0]);
        } else {
            activeIndex = -1;
            trigger.removeAttribute("aria-activedescendant");
        }
    };

    const openDropdown = () => {
        if (!panel.hidden) return;
        panel.hidden = false;
        dropdown.classList.add("is-open");
        trigger.setAttribute("aria-expanded", "true");
        if (searchInput) {
            searchInput.value = "";
            filterBranches();
            window.requestAnimationFrame(() => searchInput.focus());
        }
        const selected = options.find(o => o.getAttribute("aria-selected") === "true" && !o.hidden) || getVisibleOptions()[0];
        if (selected) {
            activeIndex = getVisibleOptions().indexOf(selected);
            setActiveOption(selected);
        }
    };

    const closeDropdown = ({ restoreFocus = false } = {}) => {
        if (panel.hidden) return;
        panel.hidden = true;
        dropdown.classList.remove("is-open");
        trigger.setAttribute("aria-expanded", "false");
        trigger.removeAttribute("aria-activedescendant");
        options.forEach(o => o.classList.remove("is-active"));
        if (restoreFocus) trigger.focus();
    };

    const updateSelectedUI = option => {
        options.forEach(o => o.setAttribute("aria-selected", o === option ? "true" : "false"));
        if (valueLabel) valueLabel.textContent = option.dataset.label || "";
        if (hiddenInput) hiddenInput.value = option.dataset.value || "all";

        const badgeCount = option.dataset.count;
        if (triggerBadge) {
            if (badgeCount !== undefined && badgeCount !== "") {
                const n = Number(badgeCount);
                triggerBadge.textContent = badgeCount;
                triggerBadge.hidden = false;
                triggerBadge.classList.toggle("has-turns", n > 0);
            } else {
                triggerBadge.hidden = true;
            }
        }

        if (estadoLink) {
            const val = option.dataset.value || "all";
            estadoLink.setAttribute("href", val !== "all" ? `/caja?sucursalId=${encodeURIComponent(val)}` : "/caja");
        }
    };

    const loadBranch = async branchId => {
        if (fetchController) fetchController.abort();
        fetchController = new AbortController();
        page.classList.add("is-loading");
        const url = branchId && branchId !== "all"
            ? `/caja/turnos?sucursalId=${encodeURIComponent(branchId)}`
            : "/caja/turnos";

        try {
            const response = await fetch(url, {
                method: "GET",
                credentials: "same-origin",
                cache: "no-store",
                headers: { "X-Requested-With": "XMLHttpRequest" },
                signal: fetchController.signal
            });
            if (!response.ok) throw new Error(`HTTP ${response.status}`);
            const html = await response.text();
            const doc = new DOMParser().parseFromString(html, "text/html");
            const nextTbody = doc.querySelector("[data-turnos-tbody]");
            if (!nextTbody || !tableBody) throw new Error("Missing turnos table body");

            tableBody.replaceChildren(...nextTbody.childNodes);
            window.history.replaceState({}, "", url);

            // Sync branch count badge for the selected branch from the freshly returned rows
            const freshRows = [...tableBody.querySelectorAll("tr[data-turnos-row]")];
            const selectedOpt = options.find(o => o.dataset.value === branchId);
            if (selectedOpt) {
                const freshCount = freshRows.length;
                selectedOpt.dataset.count = String(freshCount);
                const optBadge = selectedOpt.querySelector(".turnos-count-badge");
                if (optBadge) {
                    optBadge.textContent = String(freshCount);
                    optBadge.classList.toggle("has-turns", freshCount > 0);
                }
                if (triggerBadge) {
                    triggerBadge.textContent = String(freshCount);
                    triggerBadge.hidden = false;
                    triggerBadge.classList.toggle("has-turns", freshCount > 0);
                }
            }

            filterTableRows();
        } catch (err) {
            if (err?.name === "AbortError") return;
            window.location.assign(url);
        } finally {
            page.classList.remove("is-loading");
            fetchController = null;
        }
    };

    const selectOption = option => {
        if (!option) return;
        const nextId = option.dataset.value || "all";
        const currentId = hiddenInput?.value || "all";
        updateSelectedUI(option);
        closeDropdown({ restoreFocus: true });
        if (nextId !== currentId) {
            loadBranch(nextId);
        }
    };

    trigger.addEventListener("click", () => {
        if (panel.hidden) openDropdown();
        else closeDropdown();
    });

    const handleKeydown = event => {
        const visible = getVisibleOptions();
        if (event.key === "Escape") {
            if (!panel.hidden) {
                event.preventDefault();
                closeDropdown({ restoreFocus: true });
            }
            return;
        }

        if (panel.hidden) {
            if (["ArrowDown", "ArrowUp", "Enter", " "].includes(event.key)) {
                event.preventDefault();
                openDropdown();
            }
            return;
        }

        if (event.key === "ArrowDown") {
            event.preventDefault();
            if (!visible.length) return;
            activeIndex = (activeIndex + 1) % visible.length;
            setActiveOption(visible[activeIndex]);
        } else if (event.key === "ArrowUp") {
            event.preventDefault();
            if (!visible.length) return;
            activeIndex = (activeIndex - 1 + visible.length) % visible.length;
            setActiveOption(visible[activeIndex]);
        } else if (event.key === "Home") {
            event.preventDefault();
            if (!visible.length) return;
            activeIndex = 0;
            setActiveOption(visible[0]);
        } else if (event.key === "End") {
            event.preventDefault();
            if (!visible.length) return;
            activeIndex = visible.length - 1;
            setActiveOption(visible[activeIndex]);
        } else if (event.key === "Enter") {
            event.preventDefault();
            if (activeIndex >= 0 && visible[activeIndex]) {
                selectOption(visible[activeIndex]);
            }
        }
    };

    trigger.addEventListener("keydown", handleKeydown);
    if (searchInput) {
        searchInput.addEventListener("input", filterBranches);
        searchInput.addEventListener("keydown", handleKeydown);
    }

    listbox.addEventListener("click", event => {
        const opt = event.target.closest('[role="option"]');
        if (opt && !opt.hidden) selectOption(opt);
    });

    listbox.addEventListener("mousemove", event => {
        const opt = event.target.closest('[role="option"]');
        if (!opt || opt.hidden) return;
        const visible = getVisibleOptions();
        const idx = visible.indexOf(opt);
        if (idx !== -1 && idx !== activeIndex) {
            activeIndex = idx;
            setActiveOption(opt);
        }
    });

    document.addEventListener("click", event => {
        if (!panel.hidden && !dropdown.contains(event.target)) {
            closeDropdown();
        }
    });
})();
