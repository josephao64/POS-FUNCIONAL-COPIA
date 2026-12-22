(() => {
  const normalizePattern = value => {
    const tokens = String(value || '').split(',').map(x => x.trim()).filter(x => x === 'Ticket' || x === 'FEL');
    return tokens.length ? tokens : ['Ticket'];
  };
  document.querySelectorAll('[data-receipt-rule]').forEach(form => {
    const active = form.querySelector('input[name="activa"]');
    const activeLabel = form.querySelector('[data-active-label]');
    const sourceLabel = form.querySelector('[data-rule-source]');
    const body = form.querySelector('.receipt-rule-body');
    const updateActive = () => {
      const enabled = active.checked;
      form.classList.toggle('is-enabled', enabled);
      if (activeLabel) activeLabel.textContent = form.classList.contains('receipt-rule-card--general') ? (enabled ? 'Activa' : 'Desactivada') : (enabled ? 'Activa' : 'Usar general');
      if (sourceLabel) sourceLabel.textContent = enabled ? 'Configuración propia' : 'Usa la regla principal';
      if (body) body.setAttribute('aria-disabled', enabled ? 'false' : 'true');
    };
    active?.addEventListener('change', updateActive); updateActive();
    const patternPanel = form.querySelector('[data-pattern-panel]');
    const patternInput = form.querySelector('[data-pattern-value]');
    const steps = form.querySelector('[data-pattern-steps]');
    let pattern = normalizePattern(patternInput?.value);
    const renderPattern = () => {
      if (!steps || !patternInput) return;
      steps.replaceChildren();
      pattern.forEach((token, index) => {
        const chip = document.createElement('span');
        chip.className = `receipt-pattern-step ${token === 'FEL' ? 'is-fel' : ''}`;
        chip.dataset.index = String(index + 1); chip.append(document.createTextNode(token));
        const remove = document.createElement('button'); remove.type = 'button'; remove.setAttribute('aria-label', `Quitar ${token} del paso ${index + 1}`); remove.textContent = '×';
        remove.addEventListener('click', () => { if (pattern.length > 1) { pattern.splice(index, 1); renderPattern(); } });
        chip.append(remove); steps.append(chip);
      });
      patternInput.value = pattern.join(',');
    };
    form.querySelectorAll('[data-add-pattern]').forEach(button => button.addEventListener('click', () => { if (pattern.length < 100) { pattern.push(button.dataset.addPattern); renderPattern(); } }));
    const updateMode = () => { if (patternPanel) patternPanel.hidden = form.querySelector('input[name="modalidad"]:checked')?.value !== 'Mixto'; };
    form.querySelectorAll('input[name="modalidad"]').forEach(input => input.addEventListener('change', () => {
      if (active) { active.checked = true; updateActive(); }
      updateMode();
    })); renderPattern(); updateMode();
    const dayInput = form.querySelector('[data-days-value]');
    const dayButtons = [...form.querySelectorAll('[data-day]')];
    const syncDays = () => { if (dayInput) dayInput.value = dayButtons.filter(x => x.classList.contains('is-selected')).map(x => x.dataset.day).join(','); };
    dayButtons.forEach(button => button.addEventListener('click', () => { button.classList.toggle('is-selected'); button.setAttribute('aria-pressed', button.classList.contains('is-selected') ? 'true' : 'false'); syncDays(); }));
    form.querySelector('[data-all-days]')?.addEventListener('click', () => { dayButtons.forEach(button => { button.classList.remove('is-selected'); button.setAttribute('aria-pressed', 'false'); }); syncDays(); });
    const startInput = form.querySelector('[data-time-start]'); const endInput = form.querySelector('[data-time-end]'); const timeButtons = [...form.querySelectorAll('[data-start]')];
    const syncTime = () => timeButtons.forEach(button => button.classList.toggle('is-selected', button.dataset.start === startInput?.value && button.dataset.end === endInput?.value));
    timeButtons.forEach(button => button.addEventListener('click', () => { startInput.value = button.dataset.start; endInput.value = button.dataset.end; syncTime(); })); syncTime();
  });

  const salesSelect = document.getElementById('sales-printer-select');
  const salesInput = document.getElementById('sales-printer-input');
  const salesMode = document.getElementById('sales-printer-mode');
  salesSelect?.addEventListener('change', () => {
    if (salesSelect.value && salesInput) {
      salesInput.value = salesSelect.value;
      if (salesMode && salesMode.value === 'Navegador') salesMode.value = 'Windows';
    }
  });
})();
