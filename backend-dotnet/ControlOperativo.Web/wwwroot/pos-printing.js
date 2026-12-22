(() => {
  let busy = false;

  function collectInlineCss() {
    if (!document.styleSheets) return '';
    const chunks = [];
    for (const sheet of Array.from(document.styleSheets)) {
      try {
        const rules = sheet.cssRules;
        if (!rules) continue;
        for (const rule of Array.from(rules)) {
          chunks.push(rule.cssText);
        }
      } catch {
        // Cross-origin stylesheet: handled via cloned <link>
      }
    }
    return chunks.join('\n');
  }

  function waitForAssets(doc) {
    if (!doc || typeof doc.querySelectorAll !== 'function') return null;
    const pending = [];
    const imgs = Array.from(doc.querySelectorAll('img'));
    for (const img of imgs) {
      if (img.complete) continue;
      pending.push(new Promise(resolve => {
        const done = () => {
          img.removeEventListener?.('load', done);
          img.removeEventListener?.('error', done);
          resolve();
        };
        img.addEventListener?.('load', done, { once: true });
        img.addEventListener?.('error', done, { once: true });
      }));
    }
    if (doc.fonts?.ready) {
      pending.push(doc.fonts.ready.catch(() => { }));
    }
    if (!pending.length) return null;
    let waitTimer = null;
    return Promise.race([
      Promise.all(pending),
      new Promise(resolve => { waitTimer = setTimeout(resolve, 2500); })
    ]).finally(() => {
      if (waitTimer !== null) clearTimeout(waitTimer);
    });
  }

  // Each job owns its browsing context. A stale Android print preview must not
  // be reused by the next sale or reprint.
  window.printPosTicket = async (modal) => {
    if (busy) throw new Error('Hay una impresión en curso. Cierra el diálogo para volver a imprimir.');
    const frame = document.createElement('iframe');
    frame.title = 'Impresión de comprobante';
    frame.style.cssText = 'position:fixed;left:-10000px;top:0;width:800px;height:600px;border:0';
    busy = true;
    let timeout;
    let finish;
    try {
      const snapshot = modal.cloneNode(true);
      snapshot.hidden = false;
      if (typeof snapshot.querySelectorAll === 'function') {
        snapshot.querySelectorAll('.ticket-actions, .pos-modal-close, #ticket-print-status, [data-no-print]')
          .forEach(el => el.remove());
      }
      const inlineCss = collectInlineCss();
      await new Promise((resolve, reject) => {
        timeout = setTimeout(() => reject(new Error('No se pudo preparar la impresión. Intenta de nuevo.')), 10000);
        frame.onload = resolve;
        frame.onerror = () => reject(new Error('No se pudo cargar el comprobante para imprimir.'));
        document.body.appendChild(frame);
        const doc = frame.contentDocument;
        doc.open();
        doc.write('<!doctype html><html><head></head><body></body></html>');
        const base = doc.createElement('base');
        base.href = document.baseURI;
        doc.head.appendChild(base);
        if (inlineCss) {
          const styleEl = doc.createElement('style');
          styleEl.textContent = inlineCss;
          doc.head.appendChild(styleEl);
        }
        document.querySelectorAll('link[rel="stylesheet"], style').forEach(style => doc.head.appendChild(style.cloneNode(true)));
        doc.body.appendChild(snapshot);
        doc.close();
      });
      clearTimeout(timeout);
      const assetsWait = waitForAssets(frame.contentDocument);
      if (assetsWait) await assetsWait;
      const printWindow = frame.contentWindow;
      await new Promise((resolve, reject) => {
        let started = false;
        let leftPage = false;
        const media = printWindow.matchMedia('print');
        const onMedia = event => { if (!event.matches) finish(); };
        const onBlur = () => { leftPage = true; };
        const onFocus = () => { if (started && leftPage && !media.matches) finish(); };
        const onVisibility = () => {
          if (document.hidden) leftPage = true;
          else onFocus();
        };
        finish = (error) => {
          clearTimeout(timeout);
          printWindow.removeEventListener('afterprint', onAfterPrint);
          media.removeEventListener('change', onMedia);
          window.removeEventListener('blur', onBlur);
          window.removeEventListener('focus', onFocus);
          document.removeEventListener('visibilitychange', onVisibility);
          if (error) reject(error);
          else resolve();
        };
        const onAfterPrint = () => finish();
        printWindow.addEventListener('afterprint', onAfterPrint);
        media.addEventListener('change', onMedia);
        window.addEventListener('blur', onBlur);
        window.addEventListener('focus', onFocus);
        document.addEventListener('visibilitychange', onVisibility);
        // Some WebViews omit afterprint, focus and media notifications entirely.
        timeout = setTimeout(() => finish(new Error('No se recibió confirmación del diálogo. Comprueba el ticket antes de reintentar.')), 120000);
        try {
          printWindow.focus();
          started = true;
          printWindow.print();
        } catch (error) { finish(error); }
      });
    } finally {
      clearTimeout(timeout);
      frame.onload = null;
      frame.onerror = null;
      frame.remove();
      busy = false;
    }
  };
})();
