(() => {
  const dateValue = (date) => {
    const parts = new Intl.DateTimeFormat('en-US', {
      timeZone: 'America/Guatemala', year: 'numeric', month: '2-digit', day: '2-digit'
    }).formatToParts(date);
    const values = Object.fromEntries(parts.map((part) => [part.type, part.value]));
    return `${values.year}-${values.month}-${values.day}`;
  };

  const today = dateValue(new Date());
  const todayDate = new Date(`${today}T12:00:00Z`);
  const monday = new Date(todayDate);
  monday.setUTCDate(monday.getUTCDate() - ((monday.getUTCDay() + 6) % 7));
  const monthStart = `${today.slice(0, 7)}-01`;
  const presets = [
    { key: 'dia', label: 'Día', start: today, end: today },
    { key: 'semana', label: 'Semana', start: dateValue(monday), end: today },
    { key: 'mes', label: 'Mes', start: monthStart, end: today }
  ];
  const requestedPreset = new URLSearchParams(window.location.search).get('periodoRapido');

  document.querySelectorAll('form[method="get" i]').forEach((form) => {
    if (form.id === 'result-filter') return;
    const from = form.querySelector('input[type="date"][name="desde" i], input[type="date"][name="Desde"]');
    const to = form.querySelector('input[type="date"][name="hasta" i], input[type="date"][name="Hasta"]');
    if (!from || !to) return;

    const existingGroup = form.querySelector('.date-range-presets');
    const group = existingGroup || document.createElement('div');
    group.className = 'date-range-presets';
    group.setAttribute('role', 'group');
    group.setAttribute('aria-label', 'Período rápido');

    const selection = document.createElement('input');
    selection.type = 'hidden';
    selection.name = 'periodoRapido';
    form.append(selection);

    const matchesRange = (preset) => preset.start === from.value && preset.end === to.value;
    const initialPreset = requestedPreset === 'personalizado' ? null
      : presets.find((preset) => preset.key === requestedPreset && matchesRange(preset))
        || presets.find(matchesRange);
    selection.value = initialPreset?.key ?? 'personalizado';

    const updatePressed = () => {
      const active = presets.find((preset) => preset.key === selection.value && matchesRange(preset));
      selection.value = active?.key ?? 'personalizado';
      group.querySelectorAll('button[data-date-preset]').forEach((button) => {
        button.setAttribute('aria-pressed', String(button.dataset.datePreset === active?.key));
      });
    };

    presets.forEach((preset) => {
      const button = document.createElement('button');
      button.type = 'button';
      button.textContent = preset.label;
      button.dataset.datePreset = preset.key;
      button.setAttribute('aria-pressed', 'false');
      button.addEventListener('click', () => {
        selection.value = preset.key;
        from.value = preset.start;
        to.value = preset.end;
        from.dispatchEvent(new Event('input', { bubbles: true }));
        to.dispatchEvent(new Event('input', { bubbles: true }));
        from.dispatchEvent(new Event('change', { bubbles: true }));
        to.dispatchEvent(new Event('change', { bubbles: true }));
        updatePressed();
        if (typeof form.requestSubmit === 'function') form.requestSubmit();
        else form.submit();
      });
      group.append(button);
    });

    const closureField = to.closest('.closure-filter-field');
    const anchor = closureField || to.closest('label, .report-field') || to.parentElement;
    if (!existingGroup) {
      if (closureField) form.append(group);
      else if (anchor) anchor.insertAdjacentElement('afterend', group);
      else form.append(group);
    }
    for (const field of [from, to]) {
      field.addEventListener('input', updatePressed);
      field.addEventListener('change', updatePressed);
    }
    updatePressed();
  });
})();
