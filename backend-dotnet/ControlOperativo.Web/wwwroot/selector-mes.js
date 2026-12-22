(() => {
  const picker = document.getElementById('monthly-month-picker');
  if (!picker) return;
  const input = document.getElementById('monthly-month');
  const trigger = document.getElementById('monthly-month-trigger');
  const panel = document.getElementById('monthly-month-panel');
  const label = document.getElementById('monthly-month-label');
  const yearLabel = document.getElementById('monthly-year-label');
  const prev = document.getElementById('monthly-year-prev');
  const next = document.getElementById('monthly-year-next');
  const grid = document.getElementById('monthly-month-grid');
  const today = document.getElementById('monthly-month-today');
  const months = ['Ene', 'Feb', 'Mar', 'Abr', 'May', 'Jun', 'Jul', 'Ago', 'Sept', 'Oct', 'Nov', 'Dic'];
  const fullMonths = ['enero', 'febrero', 'marzo', 'abril', 'mayo', 'junio', 'julio', 'agosto', 'septiembre', 'octubre', 'noviembre', 'diciembre'];
  const pad = n => String(n).padStart(2, '0');
  const currentMonth = () => {
    const parts = new Intl.DateTimeFormat('en', { timeZone: 'America/Guatemala', year: 'numeric', month: '2-digit' }).formatToParts(new Date());
    return parts.find(p => p.type === 'year').value + '-' + parts.find(p => p.type === 'month').value;
  };
  const parse = value => {
    const match = /^(\d{4})-(\d{2})$/.exec(value);
    return match && +match[1] >= 1900 && +match[1] <= 9998 && +match[2] >= 1 && +match[2] <= 12
      ? { year: +match[1], month: +match[2] } : null;
  };
  let selected = parse(input.value) || parse(currentMonth());
  let year = selected.year;
  const updateLabel = () => {
    label.textContent = `${fullMonths[selected.month - 1]} de ${selected.year}`;
    trigger.setAttribute('aria-label', `Mes y año, ${label.textContent}`);
  };
  const render = () => {
    yearLabel.textContent = String(year);
    prev.disabled = year <= 1900;
    next.disabled = year >= 9998;
    const current = currentMonth();
    grid.replaceChildren();
    months.forEach((month, index) => {
      const button = document.createElement('button');
      button.type = 'button';
      button.textContent = month;
      button.dataset.month = String(index + 1);
      button.setAttribute('aria-label', `${fullMonths[index]} de ${year}`);
      button.setAttribute('aria-pressed', String(year === selected.year && index + 1 === selected.month));
      if (`${year}-${pad(index + 1)}` === current) button.classList.add('is-current');
      button.addEventListener('click', () => choose(year, index + 1));
      grid.append(button);
    });
  };
  const close = (restoreFocus = false) => {
    panel.hidden = true;
    trigger.setAttribute('aria-expanded', 'false');
    if (restoreFocus) trigger.focus();
  };
  function choose(y, m) {
    selected = { year: y, month: m };
    input.value = `${y}-${pad(m)}`;
    updateLabel();
    input.dispatchEvent(new Event('change', { bubbles: true }));
    close(true);
  }
  const open = () => {
    year = selected.year;
    render();
    panel.hidden = false;
    trigger.setAttribute('aria-expanded', 'true');
    const rect = picker.getBoundingClientRect();
    panel.classList.toggle('align-end', rect.left + panel.offsetWidth > window.innerWidth - 12);
    panel.classList.toggle('open-up', rect.bottom + panel.offsetHeight + 8 > window.innerHeight && rect.top > panel.offsetHeight + 8);
    grid.querySelector('[aria-pressed="true"]')?.focus();
  };
  trigger.addEventListener('click', () => panel.hidden ? open() : close());
  prev.addEventListener('click', () => { if (year > 1900) { year--; render(); } });
  next.addEventListener('click', () => { if (year < 9998) { year++; render(); } });
  today.addEventListener('click', () => { const now = parse(currentMonth()); choose(now.year, now.month); });
  panel.addEventListener('keydown', event => {
    if (event.key === 'Escape') { event.preventDefault(); close(true); return; }
    const button = event.target.closest('[data-month]');
    const step = { ArrowLeft: -1, ArrowRight: 1, ArrowUp: -4, ArrowDown: 4 }[event.key];
    if (!button || !step) return;
    event.preventDefault();
    const index = Math.max(0, Math.min(11, Number(button.dataset.month) - 1 + step));
    grid.children[index]?.focus();
  });
  document.addEventListener('pointerdown', event => { if (!picker.contains(event.target)) close(); });
  picker.addEventListener('focusout', event => { if (event.relatedTarget && !picker.contains(event.relatedTarget)) close(); });
  picker.querySelector('label').htmlFor = trigger.id;
  input.type = 'hidden';
  trigger.hidden = false;
  updateLabel();
})();
