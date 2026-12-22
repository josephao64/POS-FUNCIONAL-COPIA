(() => {
  let nextListId = 0;
  let activePicker = null;

  document.addEventListener('pointerdown', event => {
    if (activePicker && !activePicker.wrapper.contains(event.target)) activePicker.close();
  });
  document.addEventListener('scroll', event => {
    if (activePicker && !activePicker.listbox.contains(event.target)) activePicker.reposition();
  }, true);

  const normalize = value => (value || '')
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .toLocaleLowerCase();

  function initialize(root = document) {
    const selects = root.matches?.('select.product-choice')
      ? [root]
      : root.querySelectorAll?.('select.product-choice') || [];

    selects.forEach(select => {
      if (select.dataset.searchReady === 'true') return;
      select.dataset.searchReady = 'true';

      const wrapper = document.createElement('div');
      wrapper.className = 'purchase-product-picker';
      select.parentNode.insertBefore(wrapper, select);
      wrapper.append(select);
      select.classList.add('purchase-product-native-select');
      select.required = false;

      const input = document.createElement('input');
      const listId = `purchase-product-options-${++nextListId}`;
      input.type = 'search';
      input.className = 'purchase-product-search-input';
      input.placeholder = 'Buscar producto o unidad…';
      input.autocomplete = 'off';
      input.spellcheck = false;
      input.required = true;
      input.setAttribute('role', 'combobox');
      input.setAttribute('aria-autocomplete', 'list');
      input.setAttribute('aria-haspopup', 'listbox');
      input.setAttribute('aria-expanded', 'false');
      input.setAttribute('aria-controls', listId);
      input.setAttribute('aria-label', 'Buscar producto o insumo');

      const listbox = document.createElement('div');
      listbox.id = listId;
      listbox.className = 'purchase-product-options';
      listbox.setAttribute('role', 'listbox');
      listbox.hidden = true;

      wrapper.append(input, listbox);

      const options = [...select.options].filter(option => option.value);
      const selectedLabel = () => select.value
        ? select.selectedOptions[0]?.textContent?.trim() || ''
        : '';
      let visibleOptions = [];
      let activeIndex = -1;

      const close = () => {
        listbox.hidden = true;
        input.setAttribute('aria-expanded', 'false');
        input.removeAttribute('aria-activedescendant');
        activeIndex = -1;
        if (activePicker?.wrapper === wrapper) activePicker = null;
      };

      const positionListbox = () => {
        const rect = input.getBoundingClientRect();
        if (rect.bottom < 0 || rect.top > window.innerHeight) {
          close();
          return;
        }
        const sidePadding = 8;
        const width = Math.min(rect.width, window.innerWidth - sidePadding * 2);
        const left = Math.max(sidePadding, Math.min(rect.left, window.innerWidth - width - sidePadding));
        const viewportHeight = window.visualViewport?.height || window.innerHeight;
        const viewportTop = window.visualViewport?.offsetTop || 0;
        const availableBelow = viewportTop + viewportHeight - rect.bottom - 16;
        const maxHeight = Math.max(96, Math.min(320, viewportHeight * 0.5, Math.max(96, availableBelow)));
        const top = availableBelow < 160
          ? Math.max(viewportTop + 8, rect.top - maxHeight - 5)
          : rect.bottom + 5;
        listbox.style.left = `${left}px`;
        listbox.style.top = `${top}px`;
        listbox.style.width = `${width}px`;
        listbox.style.maxHeight = `${maxHeight}px`;
      };

      const setActive = index => {
        if (!visibleOptions.length) return;
        activeIndex = (index + visibleOptions.length) % visibleOptions.length;
        const active = listbox.querySelector(`[data-option-index="${activeIndex}"]`);
        listbox.querySelectorAll('[role="option"]').forEach(item => item.classList.remove('is-active'));
        active?.classList.add('is-active');
        if (active) {
          input.setAttribute('aria-activedescendant', active.id);
          active.scrollIntoView({ block: 'nearest' });
        }
      };

      const choose = option => {
        select.value = option.value;
        input.value = option.textContent.trim();
        input.setCustomValidity('');
        close();
        select.dispatchEvent(new Event('change', { bubbles: true }));
      };

      const render = () => {
        if (activePicker && activePicker.wrapper !== wrapper) activePicker.close();
        const query = normalize(input.value.trim());
        visibleOptions = options
          .filter(option => normalize(option.textContent).includes(query))
          .slice(0, 100);
        activeIndex = -1;
        listbox.replaceChildren();

        if (!visibleOptions.length) {
          const empty = document.createElement('p');
          empty.className = 'purchase-product-no-results';
          empty.textContent = query ? 'No se encontraron productos.' : 'No hay productos disponibles.';
          listbox.append(empty);
        } else {
          visibleOptions.forEach((option, index) => {
            const item = document.createElement('button');
            item.type = 'button';
            item.className = 'purchase-product-option';
            item.id = `${listId}-option-${index}`;
            item.setAttribute('role', 'option');
            item.setAttribute('aria-selected', String(option.value === select.value));
            item.dataset.optionIndex = String(index);
            item.textContent = option.textContent.trim();
            item.addEventListener('pointerdown', event => event.preventDefault());
            item.addEventListener('click', () => choose(option));
            listbox.append(item);
          });
          if (options.length > visibleOptions.length && !query) {
            const hint = document.createElement('p');
            hint.className = 'purchase-product-results-hint';
            hint.textContent = `Mostrando 100 de ${options.length}. Escribe para filtrar.`;
            listbox.append(hint);
          }
        }

        listbox.hidden = false;
        input.setAttribute('aria-expanded', 'true');
        input.setCustomValidity(select.value ? '' : 'Selecciona un producto de la lista.');
        positionListbox();
        activePicker = { wrapper, listbox, close, reposition: positionListbox };
      };

      input.value = selectedLabel();
      select.addEventListener('change', () => {
        if (select.value) input.value = selectedLabel();
        input.setCustomValidity(select.value ? '' : 'Selecciona un producto de la lista.');
        if (!listbox.hidden) render();
      });
      input.addEventListener('focus', render);
      input.addEventListener('input', () => {
        if (select.value) {
          select.value = '';
          select.dispatchEvent(new Event('change', { bubbles: true }));
        }
        render();
      });
      input.addEventListener('keydown', event => {
        if (event.key === 'ArrowDown') {
          event.preventDefault();
          if (listbox.hidden) render();
          setActive(activeIndex + 1);
        } else if (event.key === 'ArrowUp') {
          event.preventDefault();
          setActive(activeIndex < 0 ? visibleOptions.length - 1 : activeIndex - 1);
        } else if (event.key === 'Enter' && !listbox.hidden && activeIndex >= 0) {
          event.preventDefault();
          choose(visibleOptions[activeIndex]);
        } else if (event.key === 'Enter' && !listbox.hidden) {
          event.preventDefault();
        } else if (event.key === 'Escape') {
          close();
        }
      });
      input.addEventListener('blur', () => window.setTimeout(close, 120));
    });
  }

  window.initializePurchaseProductSearch = initialize;
  window.visualViewport?.addEventListener('resize', () => activePicker?.reposition());
  document.addEventListener('DOMContentLoaded', () => initialize(document), { once: true });
})();
