(() => {
  const dialog = document.querySelector('[data-closure-action-dialog]');
  if (!dialog) return;

  const frames = [...dialog.querySelectorAll('[data-closure-action-frame]')];
  const content = dialog.querySelector('[data-closure-action-content]');
  const loading = dialog.querySelector('[data-closure-action-loading]');
  const skeleton = dialog.querySelector('[data-closure-action-skeleton]');
  const title = dialog.querySelector('#closure-action-title');
  const notice = document.querySelector('[data-closure-modal-notice]');
  if (frames.length !== 2 || !content || !loading || !skeleton || !title) return;

  let activeFrame = null;
  let pendingFrame = null;
  let opener = null;

  const savedMessage = sessionStorage.getItem('closure-modal-success');
  if (savedMessage && notice) {
    notice.textContent = savedMessage;
    notice.hidden = false;
    sessionStorage.removeItem('closure-modal-success');
  }

  const nextFrame = () => frames.find((frame) => frame !== activeFrame);

  const beginNavigation = (url) => {
    if (pendingFrame) return null;
    const target = new URL(url, window.location.href);
    if (target.origin !== window.location.origin) return null;

    const frame = nextFrame();
    if (!frame) return null;
    pendingFrame = frame;
    // El marco de carga nunca debe pintar contenido intermedio. El marco activo
    // permanece visible hasta que la nueva vista esté lista para mostrarse.
    frame.hidden = true;
    frame.setAttribute('aria-hidden', 'true');
    frame.tabIndex = -1;
    content.setAttribute('aria-busy', 'true');
    loading.hidden = false;
    loading.querySelector('span:last-child').textContent = activeFrame ? 'Actualizando…' : 'Cargando contenido…';
    content.classList.toggle('is-initial-loading', !activeFrame);
    skeleton.hidden = Boolean(activeFrame);
    frame.title = 'Cargando vista de caja';
    return frame;
  };

  const injectFrameStyle = (doc) => {
    if (doc.getElementById('closure-modal-frame-style')) return;
    const style = doc.createElement('style');
    style.id = 'closure-modal-frame-style';
    style.textContent = `
      html,body{width:100%!important;min-width:0!important;min-height:100%!important;margin:0!important;background:#fff!important}
      body{overflow:auto!important}
      .sidebar,.userbar,.mobile-trigger,.backdrop,#sidebar-backdrop,#open-sidebar{display:none!important}
      .admin-container{display:block!important;min-height:0!important;width:100%!important}
      .admin-content{display:block!important;width:100%!important;max-width:none!important;margin:0!important;padding:14px!important;overflow:visible!important}
      .branch-page,.admin-module{max-width:none!important;margin:0!important;padding:4px!important}
      .back-link{display:none!important}
      body:has(.closure-report-page){overflow:auto!important}
      .closure-report-page{max-width:none!important;width:100%!important;margin:0!important;padding:8px!important;box-sizing:border-box!important}
      .closure-report-page .report-heading{display:flex!important;align-items:center!important;justify-content:space-between!important;gap:18px!important;margin:0 0 14px!important;padding:0 0 12px!important}
      .closure-report-page .report-heading>div:first-child{min-width:220px}
      .closure-report-page .report-heading h1{font-size:clamp(21px,2.2vw,30px)!important;line-height:1.15!important;margin:0 0 4px!important}
      .closure-report-page .report-heading p{margin:0!important;font-size:12px!important}
      .closure-report-page .report-actions{display:flex!important;justify-content:flex-end!important;gap:8px!important;flex-wrap:wrap!important;flex:none!important}
      .closure-report-page .report-actions :is(a,button){min-height:40px!important;padding:9px 13px!important;white-space:nowrap!important;font-size:12px!important}
      .closure-report-page .branch-filter-form{display:grid!important;grid-template-columns:repeat(6,minmax(0,1fr))!important;align-items:end!important;gap:10px!important;padding:12px!important;margin:0 0 14px!important}
      .closure-report-page .branch-filter-form label{display:grid!important;grid-template-columns:minmax(0,1fr)!important;gap:5px!important;min-width:0!important;margin:0!important;font-size:11px!important;font-weight:650!important}
      .closure-report-page .branch-filter-form :is(input,select){width:100%!important;min-width:0!important;height:38px!important;box-sizing:border-box!important;padding:7px 9px!important;font-size:12px!important}
      .closure-report-page .branch-filter-form button{height:38px!important;white-space:nowrap!important}
      .closure-report-page .closure-count-card{margin:0 0 14px!important}
      @media(max-width:900px){.closure-report-page .branch-filter-form{grid-template-columns:repeat(3,minmax(0,1fr))!important}}
      @media(max-width:650px){.closure-report-page .report-heading{align-items:flex-start!important;flex-direction:column!important}.closure-report-page .report-actions{width:100%!important;justify-content:flex-start!important}.closure-report-page .report-actions>*{flex:1 1 160px!important}.closure-report-page .branch-filter-form{grid-template-columns:repeat(2,minmax(0,1fr))!important}}
    `;
    doc.head.append(style);
  };

  const finishNavigation = (frame) => {
    let doc;
    try {
      if (frame !== pendingFrame) return;
      doc = frame.contentDocument;
      if (!doc) throw new Error('No se pudo acceder a la vista cargada.');
      if (frame.contentWindow.location.href === 'about:blank') return;
      injectFrameStyle(doc);
      const heading = doc.querySelector('h1');
      if (heading?.textContent.trim()) {
        title.textContent = heading.textContent.trim();
        frame.title = heading.textContent.trim();
      }

      doc.addEventListener('click', (event) => {
        const link = event.target.closest('a[href]');
        if (!link || event.defaultPrevented || link.hasAttribute('download')) return;
        if (link.target && link.target.toLowerCase() !== '_self') return;
        const target = new URL(link.href, doc.location.href);
        if (!['http:', 'https:'].includes(target.protocol) || target.origin !== window.location.origin) return;
        if (target.pathname === doc.location.pathname && target.search === doc.location.search && target.hash) return;
        event.preventDefault();
        event.stopImmediatePropagation();
        const next = beginNavigation(target.href);
        if (next) next.src = target.href;
      }, true);

      doc.addEventListener('submit', (event) => {
        const form = event.target;
        if (!(form instanceof doc.defaultView.HTMLFormElement) || event.defaultPrevented) return;
        const submitter = event.submitter;
        const formTarget = submitter?.formTarget || form.target;
        if (formTarget && formTarget.toLowerCase() !== '_self') return;
        const submitUrl = submitter?.hasAttribute('formaction') ? submitter.formAction : form.action;
        const action = new URL(submitUrl || doc.location.href, doc.location.href);
        if (!['http:', 'https:'].includes(action.protocol) || action.origin !== window.location.origin) return;
        if (pendingFrame) {
          event.preventDefault();
          event.stopImmediatePropagation();
          return;
        }
        const next = beginNavigation(action.href);
        if (!next) return;
        event.stopImmediatePropagation();
        const previousTarget = form.getAttribute('target');
        form.setAttribute('target', next.name);
        window.setTimeout(() => {
          if (previousTarget === null) form.removeAttribute('target');
          else form.setAttribute('target', previousTarget);
        }, 0);
      }, true);

      const success = [...doc.querySelectorAll('.success-banner')]
        .find((banner) => !banner.hidden && banner.textContent.trim());

      const previous = activeFrame;
      // Revelar la nueva vista y retirar la anterior en el mismo turno del
      // navegador evita que haya un cuadro pintado sin contenido.
      frame.hidden = false;
      frame.removeAttribute('aria-hidden');
      frame.tabIndex = 0;
      if (previous) {
        previous.hidden = true;
        previous.setAttribute('aria-hidden', 'true');
        previous.tabIndex = -1;
      }
      dialog.dataset.liquidationReportModal = doc.location.pathname.toLowerCase().includes('/reportes/liquidaciones') ? 'true' : 'false';
      activeFrame = frame;
      pendingFrame = null;
      content.removeAttribute('aria-busy');
      content.classList.remove('is-initial-loading');
      loading.hidden = true;
      skeleton.hidden = true;

      if (success) window.postMessage({ type: 'closure-modal-saved', message: success.textContent.trim() }, window.location.origin);
    } catch {
      if (frame !== pendingFrame) return;
      pendingFrame = null;
      content.removeAttribute('aria-busy');
      loading.querySelector('span:last-child').textContent = activeFrame
        ? 'No se pudo actualizar esta vista. La pantalla anterior sigue disponible.'
        : 'No se pudo cargar esta vista. Cierra e inténtalo de nuevo.';
      if (activeFrame) window.setTimeout(() => { loading.hidden = true; }, 3500);
    }
  };

  frames.forEach((frame) => frame.addEventListener('load', () => finishNavigation(frame)));

  const close = () => {
    pendingFrame = null;
    if (dialog.open) dialog.close();
    activeFrame = null;
    content.classList.add('is-initial-loading');
    content.removeAttribute('aria-busy');
    loading.hidden = false;
    loading.querySelector('span:last-child').textContent = 'Cargando contenido…';
    skeleton.hidden = false;
    frames.forEach((frame) => {
      // Retener el documento evita dos navegaciones a about:blank por cada
      // cierre. Ambos marcos se ocultan; la próxima apertura carga el destino
      // en segundo plano detrás del esqueleto inicial.
      frame.hidden = true;
      frame.setAttribute('aria-hidden', 'true');
      frame.tabIndex = -1;
    });
    opener?.focus();
  };

  const refreshClosureList = async () => {
    const currentRoot = document.querySelector('.closures-supervision');
    if (!currentRoot) return;
    try {
      const response = await fetch(window.location.href, {
        cache: 'no-store',
        headers: { Accept: 'text/html', 'X-Requested-With': 'fetch' },
        credentials: 'same-origin'
      });
      if (!response.ok || response.redirected) return;
      const html = await response.text();
      const refreshedRoot = new DOMParser().parseFromString(html, 'text/html').querySelector('.closures-supervision');
      if (!refreshedRoot) return;

      const currentOverview = currentRoot.querySelector('.closure-overview');
      const refreshedOverview = refreshedRoot.querySelector('.closure-overview');
      if (currentOverview && refreshedOverview) currentOverview.replaceWith(refreshedOverview);
      else if (currentOverview) currentOverview.remove();
      else if (refreshedOverview) currentRoot.querySelector('.closure-heading')?.after(refreshedOverview);

      const currentTable = currentRoot.querySelector('.user-table-wrap[role="region"][aria-label="Cuadres de caja"]');
      const refreshedTable = refreshedRoot.querySelector('.user-table-wrap[role="region"][aria-label="Cuadres de caja"]');
      if (currentTable && refreshedTable) currentTable.replaceWith(refreshedTable);
    } catch {
      // El cambio quedó guardado; si no se pudo refrescar la lista, no se interrumpe la vista.
    }
  };

  document.addEventListener('click', (event) => {
    const link = event.target.closest('[data-closure-modal-open]');
    if (!link || event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
    event.preventDefault();
    opener = link;
    const url = new URL(link.href, window.location.href);
    title.textContent = link.dataset.modalTitle || 'Detalle del cierre';
    dialog.dataset.liquidationReportModal = url.pathname.toLowerCase().includes('/reportes/liquidaciones') ? 'true' : 'false';
    content.classList.add('is-initial-loading');
    skeleton.hidden = false;
    loading.hidden = false;
    dialog.showModal();
    const frame = beginNavigation(url.href);
    if (frame) frame.src = url.href;
  });

  dialog.addEventListener('click', (event) => {
    if (event.target === dialog || event.target.closest('[data-closure-action-close]')) close();
  });
  dialog.addEventListener('cancel', close);

  window.addEventListener('message', (event) => {
    if (event.origin !== window.location.origin || !activeFrame || event.source !== activeFrame.contentWindow) return;
    if (event.data?.type === 'closure-modal-close') {
      close();
      return;
    }
    if (event.data?.type !== 'closure-modal-saved') return;
    const message = event.data.message || 'Cambio guardado.';
    if (notice) {
      notice.textContent = message;
      notice.hidden = false;
    }
    void refreshClosureList();
  });

  dialog.querySelector('[data-closure-action-close]').addEventListener('click', close);
})();
