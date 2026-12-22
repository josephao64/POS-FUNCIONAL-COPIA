(() => {
  const sidebar = document.getElementById('main-sidebar');
  const input = document.getElementById('sidebar-menu-search');
  const clear = document.getElementById('sidebar-menu-search-clear');
  if (!sidebar || !input) return;

  const groups = [...sidebar.querySelectorAll('.menu-group-disclosure')];
  let wasSearching = false;
  let expandedBeforeSearch = [];

  const sync = () => {
    const searching = input.value.trim().length > 0;
    if (searching && !wasSearching) {
      expandedBeforeSearch = groups.map(group => group.open);
    }

    sidebar.classList.toggle('is-searching', searching);
    if (searching) {
      groups.forEach(group => {
        const summary = group.querySelector('.menu-group-label');
        group.open = Boolean(summary && !summary.hidden);
      });
    } else if (wasSearching) {
      groups.forEach((group, index) => { group.open = expandedBeforeSearch[index] ?? false; });
      expandedBeforeSearch = [];
    }

    groups.forEach(group => {
      group.querySelector('.menu-group-label')?.setAttribute('aria-expanded', String(group.open));
    });
    wasSearching = searching;
  };

  input.addEventListener('input', sync);
  input.addEventListener('keydown', event => {
    if (event.key === 'Escape') requestAnimationFrame(sync);
  });
  clear?.addEventListener('click', () => requestAnimationFrame(sync));
  groups.forEach(group => group.addEventListener('toggle', () => {
    if (!wasSearching) group.querySelector('.menu-group-label')?.setAttribute('aria-expanded', String(group.open));
  }));
})();
