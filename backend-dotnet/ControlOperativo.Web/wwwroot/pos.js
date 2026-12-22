(() => {
  const contextElement = document.getElementById('pos-context-data');
  if (!contextElement) return;

  let context = JSON.parse(contextElement.textContent || '{}'),
    cart = [],
    activeCategory = null,
    method = 'Efectivo',
    automaticPedidosYa = false,
    resolveChargeSelection = null,
    saleInFlight = false,
    frozenPayload = null,
    appliedDiscount = null,
    orderNote = '',
    pendingOperation = null,
    lastTicket = null,
    toastTimer,
    toastHideTimer,
    toastSequence = 0,
    activeDialog = null,
    returnFocus = null;

  const $ = id => document.getElementById(id),
    esc = value => String(value ?? '').replace(/[&<>"']/g, x => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[x])),
    fmtQty = value => Number(value || 0).toLocaleString('es-GT', { maximumFractionDigits: 3 }),
    money = value => `Q ${Number(value || 0).toLocaleString('es-GT', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`;

  function modalidadBadge(label) {
    const clase = label === 'PedidosYa' ? 'pedidosya' : String(label).startsWith('Mesa ') ? 'mesa' : 'llevar';
    return `<span class="pedido-modalidad pedido-modalidad--${clase}">${esc(label)}</span>`;
  }

  let lastInventoryVersion = context.inventarioVersion || '';
  let lastAutoRefreshAt = Date.now();

  function shortageSummary(p) {
    const faltantes = Array.isArray(p?.faltantesDisponibilidad) ? p.faltantesDisponibilidad : [];
    const avail = Number(p?.existenciaVenta || 0);
    if (faltantes.length === 0) {
      return avail <= 0
        ? { hasShortage: true, text: 'Sin inventario disponible', title: 'Sin inventario disponible' }
        : { hasShortage: false, text: '', title: '' };
    }
    const top = faltantes[0];
    let text;
    if (top.origenSubreceta) {
      text = `Falta ${top.nombre} (${top.origenSubreceta}: ${fmtQty(top.disponible)}/${fmtQty(top.requerido)} ${top.unidad})`;
    } else if (top.requiereProduccion && top.productoId === p.id) {
      text = top.disponibleParaProducir > 0
        ? `Sin lotes producidos · insumos p/ ${fmtQty(top.disponibleParaProducir)}`
        : 'Sin lotes producidos (preparar en Producción)';
    } else if (top.requiereProduccion) {
      text = top.disponibleParaProducir > 0
        ? `Falta ${top.nombre} · preparar lote (ins. p/ ${fmtQty(top.disponibleParaProducir)})`
        : `Falta ${top.nombre} (preparar lote)`;
    } else if (top.motivo && (top.motivo.startsWith('Receta') || top.motivo.startsWith('La subreceta'))) {
      text = top.motivo.replace(/\.$/, '');
    } else {
      text = `Falta ${top.nombre} (${fmtQty(top.disponible)}/${fmtQty(top.requerido)}${top.unidad ? ' ' + top.unidad : ''})`;
    }
    if (faltantes.length > 1) text += ` +${faltantes.length - 1} más`;
    const title = faltantes.map(f => f.motivo || f.nombre).join(' · ');
    return { hasShortage: true, text, title };
  }

  function productStockLabel(p) {
    const prefix = p.tipo === 'Transformado' && p.modoConsumo === 'venta'
      ? 'Para receta'
      : (p.tipo === 'Transformado' && p.modoConsumo === 'produccion' ? 'Producido' : 'Disponible');
    return `${prefix}: ${fmtQty(p.existenciaVenta)} ${p.unidad}`;
  }

  const token = document.querySelector('#pos-antiforgery input[name="__RequestVerificationToken"]')?.value || '';
  const toast = (message, { duration = 3500 } = {}) => {
    const node = $('pos-toast');
    if (!node || !String(message || '').trim()) return;
    const sequence = ++toastSequence;
    node.hidden = false;
    node.textContent = message;
    requestAnimationFrame(() => node.classList.add('visible'));
    clearTimeout(toastTimer);
    clearTimeout(toastHideTimer);
    toastTimer = setTimeout(() => {
      node.classList.remove('visible');
      toastHideTimer = setTimeout(() => {
        if (sequence === toastSequence && !node.classList.contains('visible')) node.hidden = true;
      }, 220);
    }, Math.max(1000, duration));
  };

  const operationsToggle = $('pos-show-categories'), operationsMenu = $('pos-operations-menu');
  const profileMenu = $('pos-profile-menu');
  const operationsBackdrop = $('pos-operations-backdrop');
  function closeOperations() { operationsMenu.hidden = true; if (operationsBackdrop) operationsBackdrop.hidden = true; operationsToggle.setAttribute('aria-expanded', 'false'); }
  operationsToggle.addEventListener('click', () => { if (profileMenu) profileMenu.open = false; operationsMenu.hidden = !operationsMenu.hidden; if (operationsBackdrop) operationsBackdrop.hidden = operationsMenu.hidden; operationsToggle.setAttribute('aria-expanded', String(!operationsMenu.hidden)); if (!operationsMenu.hidden) operationsMenu.querySelector('[data-operation]')?.focus(); });
  // Ventana emergente: el fondo atrapa el clic para cerrar sin activar lo que está detrás.
  operationsBackdrop?.addEventListener('click', e => { e.stopPropagation(); closeOperations(); operationsToggle.focus(); });
  profileMenu?.addEventListener('toggle', () => { if (profileMenu.open) closeOperations(); });
  document.addEventListener('click', e => { if (!operationsMenu.contains(e.target) && !operationsToggle.contains(e.target)) closeOperations(); });
  document.addEventListener('click', e => { if (profileMenu?.open && !profileMenu.contains(e.target)) profileMenu.open = false; });
  document.addEventListener('keydown', e => { if (e.key === 'Escape' && profileMenu?.open) { profileMenu.open = false; profileMenu.querySelector('summary')?.focus(); } });
  operationsMenu.addEventListener('click', e => { if (e.target.closest('a,button')) closeOperations(); });
  document.addEventListener('keydown', e => { if (e.key === 'Escape' && !operationsMenu.hidden) { closeOperations(); operationsToggle.focus(); } });
  const currentProducts = () => context.productos || [];
  const isNoStockMode = () => Boolean(context?.permitirVentaSinExistencias);

  const demoPhotos = [
    '0ae20ad7-1e66-4ec0-96a2-c9114edae8fd',
    'b9df9b80-aa4d-4480-ab18-ec430d14e6f8',
    '8236c005-ec9c-45e4-938c-d45bbf2f6533',
    '33e28e14-2a53-4d7b-bb3a-22357226c58a',
    'd97054dc-8a0d-4148-85ec-4fc2889627ba'
  ];

  const localProductPhotos = {
    'demo-taco-asada': [0, 0],
    'demo-taco-pastor': [1, 0],
    'demo-horchata': [0, 1],
    'demo-nachos': [3, 1]
  };

  const categoryIcons = {
    'Tacos': '🌮',
    'Especialidades': '🌯',
    'Bebidas': '🥤',
    'Snacks & Dulces': '🍿',
    'Acompañamientos': '🥑',
    'Postres': '🍰',
    'General': '🍽️'
  };

  function productMedia(p, thumbnail = false) {
    if (p.fotoActualizadaAt) return `<img class="pos-product-media pos-uploaded-photo" src="/producto-fotos/${encodeURIComponent(p.id)}?v=${encodeURIComponent(p.fotoActualizadaAt)}" alt="${esc(p.nombre)}" loading="lazy">`;
    if (p.id === 'demo-harina-pollo') {
      return `<span class="pos-product-media pos-flour-photo" role="img" aria-label="Imagen ilustrativa de ${esc(p.nombre)}"></span>`;
    }
    const localPhoto = localProductPhotos[p.id];
    if (localPhoto) {
      return `<span class="pos-product-media pos-local-photo" role="img" aria-label="Imagen ilustrativa de ${esc(p.nombre)}" style="background-position:${localPhoto[0] * 100 / 3}% ${localPhoto[1] * 100}%"></span>`;
    }
    const index = p.datosPrueba ? demoPhotos.indexOf(p.id) : -1;
    if (index >= 0) {
      return `<span class="pos-product-media pos-demo-photo" role="img" aria-label="Imagen ilustrativa de ${esc(p.nombre)}" style="background-position:${index * 25}% center"></span>`;
    }
    const icon = categoryIcons[p.categoria] || '🍽️';
    return `<span class="pos-product-media pos-category-icon-media" aria-hidden="true"><span class="pos-food-emoji">${icon}</span>${thumbnail ? '' : '<small>Sin foto</small>'}</span>`;
  }

  function groupMedia(entry, thumbnail = false) {
    if (entry.fotoAt && entry.fotoId) {
      return `<img class="pos-product-media pos-uploaded-photo" src="/producto-fotos/${encodeURIComponent(entry.fotoId)}?v=${encodeURIComponent(entry.fotoAt)}" alt="${esc(entry.nombre)}" loading="lazy">`;
    }
    const fallbackProd = (entry.allProducts || entry.presentaciones || [])[0];
    if (fallbackProd) return productMedia(fallbackProd, thumbnail);
    const icon = categoryIcons[entry.categoria] || '🍽️';
    return `<span class="pos-product-media pos-category-icon-media" aria-hidden="true"><span class="pos-food-emoji">${icon}</span>${thumbnail ? '' : '<small>Sin foto</small>'}</span>`;
  }

  function presentationOptionMedia(p, entry, thumbnail = false) {
    if (p.fotoActualizadaAt) {
      return `<img class="pos-product-media pos-uploaded-photo" src="/producto-fotos/${encodeURIComponent(p.id)}?v=${encodeURIComponent(p.fotoActualizadaAt)}" alt="${esc(p.nombre)}" loading="lazy">`;
    }
    if (p.id === 'demo-harina-pollo' || localProductPhotos[p.id] || (p.datosPrueba && demoPhotos.includes(p.id))) {
      return productMedia(p, thumbnail);
    }
    if (entry?.fotoAt && entry?.fotoId) {
      return `<img class="pos-product-media pos-uploaded-photo" src="/producto-fotos/${encodeURIComponent(entry.fotoId)}?v=${encodeURIComponent(entry.fotoAt)}" alt="${esc(p.nombre)}" loading="lazy">`;
    }
    return productMedia(p, thumbnail);
  }

  function buildCatalogHierarchy(products) {
    const rawGroups = Array.isArray(context.grupos) ? context.grupos : [];
    const groups = new Map(rawGroups.filter(g => g?.id).map(g => [g.id, g]));
    const canonicalCats = new Map((context.categorias || []).map(c => [c.nombre.trim().toUpperCase(), c.nombre.trim()]));
    const groupMetaById = new Map();
    const directProductsByGroup = new Map();
    const standalone = [];
    // Una misma familia puede tener presentaciones en varios menús y categorías.
    for (const product of products) {
      const name = (product.categoria || '').trim() || 'General';
      const categoria = canonicalCats.get(name.toUpperCase()) || name;
      const p = product.categoria === categoria ? product : { ...product, categoria };
      if (!p.grupoId) {
        standalone.push({ isGroup: false, product: p, nombre: p.nombre });
        continue;
      }
      const key = id => JSON.stringify([categoria, id]);
      let id = p.grupoId;
      while (id && !groupMetaById.has(key(id))) {
        const g = groups.get(id);
        groupMetaById.set(key(id), {
          id: key(id), categoria,
          nombre: g?.nombre || p.grupoNombre || p.nombre,
          grupoPadreId: groups.has(g?.grupoPadreId) ? key(g.grupoPadreId) : null,
          orden: Number(g?.orden || 0),
          fotoProductoId: g ? g.fotoProductoId : p.grupoFotoProductoId,
          fotoActualizadaAt: g ? g.fotoActualizadaAt : p.grupoFotoActualizadaAt
        });
        id = g?.grupoPadreId;
        if (!groups.has(id)) break;
      }
      const gid = key(p.grupoId);
      if (!directProductsByGroup.has(gid)) directProductsByGroup.set(gid, []);
      directProductsByGroup.get(gid).push(p);
    }

    const childIdsByParent = new Map();
    for (const g of groupMetaById.values()) {
      const parentId = g.grupoPadreId && g.grupoPadreId !== g.id && groupMetaById.has(g.grupoPadreId)
        ? g.grupoPadreId
        : null;
      g.effectiveParentId = parentId;
      if (parentId) {
        if (!childIdsByParent.has(parentId)) childIdsByParent.set(parentId, []);
        childIdsByParent.get(parentId).push(g.id);
      }
    }

    const nodesById = new Map();

    const buildNode = (gid, visited = new Set()) => {
      if (visited.has(gid)) return null;
      if (nodesById.has(gid)) return nodesById.get(gid);
      const g = groupMetaById.get(gid);
      if (!g) return null;

      const nextVisited = new Set(visited);
      nextVisited.add(gid);

      const directProducts = [...(directProductsByGroup.get(gid) || [])].sort(
        (a, b) => (a.presentacionOrden || 0) - (b.presentacionOrden || 0) || a.precioVenta - b.precioVenta || a.nombre.localeCompare(b.nombre, 'es')
      );

      const childIds = childIdsByParent.get(gid) || [];
      const subgrupos = childIds
        .map(cid => buildNode(cid, nextVisited))
        .filter(Boolean)
        .sort((a, b) => (a.orden - b.orden) || a.nombre.localeCompare(b.nombre, 'es'));

      const seenProdIds = new Set();
      const allProducts = [];
      for (const p of directProducts) {
        if (!seenProdIds.has(p.id)) { seenProdIds.add(p.id); allProducts.push(p); }
      }
      for (const sub of subgrupos) {
        for (const p of sub.allProducts) {
          if (!seenProdIds.has(p.id)) { seenProdIds.add(p.id); allProducts.push(p); }
        }
      }
      if (allProducts.length === 0) return null;

      const prices = allProducts.map(x => Number(x.precioVenta || 0)).filter(x => x > 0);
      const minPrice = prices.length ? Math.min(...prices) : 0;
      const maxPrice = prices.length ? Math.max(...prices) : 0;
      const disponiblesCount = allProducts.filter(x => Number(x.existenciaVenta || 0) > 0 && !(x.faltantesDisponibilidad || []).length).length;
      const units = [...new Set(allProducts.map(x => x.unidad).filter(Boolean))];

      let fotoId = g.fotoActualizadaAt && g.fotoProductoId ? g.fotoProductoId : null;
      let fotoAt = g.fotoActualizadaAt && g.fotoProductoId ? g.fotoActualizadaAt : null;
      if (!fotoAt) {
        const directWithPhoto = directProducts.find(x => x.fotoActualizadaAt);
        if (directWithPhoto) { fotoId = directWithPhoto.id; fotoAt = directWithPhoto.fotoActualizadaAt; }
      }
      if (!fotoAt) {
        const subWithPhoto = subgrupos.find(s => s.fotoAt && s.fotoId);
        if (subWithPhoto) { fotoId = subWithPhoto.fotoId; fotoAt = subWithPhoto.fotoAt; }
      }
      if (!fotoAt) {
        const anyWithPhoto = allProducts.find(x => x.fotoActualizadaAt);
        if (anyWithPhoto) { fotoId = anyWithPhoto.id; fotoAt = anyWithPhoto.fotoActualizadaAt; }
      }

      const node = {
        isGroup: true,
        groupId: g.id,
        pickerId: g.id,
        nombre: g.nombre || allProducts[0].nombre,
        categoria: g.categoria,
        orden: g.orden,
        grupoPadreId: g.effectiveParentId,
        directProducts,
        subgrupos,
        presentaciones: allProducts,
        allProducts,
        totalProducts: allProducts.length,
        minPrice,
        maxPrice,
        disponiblesCount,
        unidadLabel: subgrupos.length > 0
          ? `${subgrupos.length} ${subgrupos.length === 1 ? 'agrupación' : 'agrupaciones'}`
          : (units.length === 1 ? units[0] : `${directProducts.length} ${directProducts.length === 1 ? 'producto' : 'productos'}`),
        fotoId,
        fotoAt,
        ordenMenu: Math.min(...allProducts.map(p => p.ordenMenu ?? 0))
      };
      nodesById.set(gid, node);
      return node;
    };

    for (const g of groupMetaById.values()) {
      buildNode(g.id, new Set());
    }

    const entries = [...standalone];
    for (const node of nodesById.values()) {
      if (node.grupoPadreId && nodesById.has(node.grupoPadreId)) continue;
      if (node.subgrupos.length === 0 && node.directProducts.length < 2) {
        entries.push({ isGroup: false, product: node.directProducts[0], nombre: node.directProducts[0].nombre });
        continue;
      }
      entries.push(node);
    }

    const menuOrder = entry => entry.isGroup
      ? entry.ordenMenu
      : (entry.product.ordenMenu ?? 0);
    entries.sort((a, b) => menuOrder(a) - menuOrder(b) || a.nombre.localeCompare(b.nombre, 'es'));
    return { entries, nodesById };
  }

  function buildCatalogEntries(products) {
    return buildCatalogHierarchy(products).entries;
  }

  function groupMatchesQuery(node, query) {
    if ([node.nombre, node.categoria].some(x => String(x || '').toLowerCase().includes(query))) return true;
    if ((node.subgrupos || []).some(sub => groupMatchesQuery(sub, query))) return true;
    return (node.allProducts || []).some(p =>
      [p.nombre, p.presentacionNombre, p.codigo, p.codigoBarras].some(x => String(x || '').toLowerCase().includes(query))
    );
  }

  function renderCategories() {
    const root = $('pos-categories');
    const allEntries = buildCatalogEntries(currentProducts());
    const names = [...new Set([...(context.categorias || []).map(c => c.nombre), ...allEntries.map(e => e.isGroup ? e.categoria : (e.product.categoria || 'General'))].filter(Boolean))];
    const counts = new Map(names.map(n => [n, 0]));
    for (const e of allEntries) {
      const cat = (e.isGroup ? e.categoria : e.product.categoria) || 'General';
      if (counts.has(cat)) counts.set(cat, counts.get(cat) + (e.isGroup ? e.totalProducts : 1));
    }
    if (!activeCategory || !names.includes(activeCategory)) {
      activeCategory = names.find(n => (counts.get(n) || 0) > 0) || names[0] || '';
    }
    root.innerHTML = '';
    names.forEach((name, idx) => {
      const count = counts.get(name) || 0;
      const isActive = activeCategory === name;
      const b = document.createElement('button');
      b.type = 'button';
      b.className = 'pos-category' + (isActive ? ' active' : '') + (count === 0 ? ' is-empty' : '');
      b.dataset.catTone = String(idx % 10);
      b.setAttribute('aria-pressed', String(isActive));
      b.title = `${name} (${count})`;
      b.innerHTML = `<span class="pos-cat-name">${esc(name)}</span><small aria-label="${count} ${count === 1 ? 'producto' : 'productos'}">${count}</small>`;
      b.addEventListener('click', () => {
        activeCategory = name;
        const searchInput = $('product-search');
        if (searchInput && searchInput.value) searchInput.value = '';
        renderCategories();
        renderProducts();
        [...root.children].find(x => x.getAttribute('aria-pressed') === 'true')?.focus();
      });
      root.appendChild(b);
    });
  }

  function renderProducts() {
    const root = $('pos-products'),
      query = $('product-search').value.trim().toLowerCase();
    $('clear-search').hidden = !query;
    const entries = buildCatalogEntries(currentProducts()).filter(entry => {
      const cat = (entry.isGroup ? entry.categoria : entry.product.categoria) || 'General';
      if (!query && activeCategory && cat !== activeCategory) return false;
      if (!query) return true;
      if (entry.isGroup) {
        return groupMatchesQuery(entry, query);
      }
      const p = entry.product;
      return [p.nombre, p.presentacionNombre, p.codigo, p.codigoBarras, p.categoria].some(x => String(x || '').toLowerCase().includes(query));
    });
    const productCount = entries.reduce((n, e) => n + (e.isGroup ? e.totalProducts : 1), 0);
    const countLabel = productCount + (productCount === 1 ? ' producto' : ' productos');
    $('product-count').textContent = query ? `${countLabel} · en todas las categorías` : countLabel;
    const noStockMode = isNoStockMode();
    root.innerHTML = entries.map(entry => {
      if (!entry.isGroup) {
        const p = entry.product;
        const displayName = p.nombre;
        const shortage = noStockMode ? { hasShortage: false, text: '', title: '' } : shortageSummary(p);
        return `<div class="pos-product-tile"><button type="button" class="pos-product-card" data-product="${esc(p.id)}" aria-label="Agregar ${esc(displayName)} · ${money(p.precioVenta)}">` +
          productMedia(p) +
          `<span class="pos-product-category">${esc(p.categoria || 'General')} · ${esc(p.unidad)}</span>` +
          `<strong>${esc(displayName)}</strong>` +
          (noStockMode ? '' : `<span class="pos-product-stock ${(shortage.hasShortage || (p.tipo !== 'Transformado' && p.existenciaVenta <= p.stockMinimo) ? 'low' : '')}">${esc(productStockLabel(p))}</span>`) +
          (shortage.hasShortage ? `<span class="pos-out-of-stock" role="status" title="${esc(shortage.title)}">⚠ ${esc(shortage.text)}</span>` : '') +
          (!noStockMode && p.recetaPendiente ? '<span class="pos-product-flag">Receta pendiente</span>' : '') +
          (p.complementos?.length ? '<span class="pos-product-flag">Elige un complemento</span>' : '') +
          (p.id === 'demo-harina-pollo' || localProductPhotos[p.id] || (p.datosPrueba && demoPhotos.includes(p.id)) ? '<span class="pos-demo-label">Imagen ilustrativa</span>' : '') +
          `<span class="pos-product-price">${Number(p.precioVenta) > 0 ? money(p.precioVenta) : '<em>Precio pendiente</em>'}</span>` +
          `</button><button type="button" class="pos-details-trigger" data-product-details="${esc(p.id)}" aria-label="Ver detalles de ${esc(displayName)}" title="Ver detalles">ⓘ<span>Detalles</span></button></div>`;
      }
      const hasSubgroups = (entry.subgrupos || []).length > 0;
      const priceLabel = entry.minPrice > 0
        ? (entry.minPrice === entry.maxPrice ? money(entry.minPrice) : `${money(entry.minPrice)} – ${money(entry.maxPrice)}`)
        : '<em>Precio individual</em>';
      const pendingAny = !noStockMode && entry.allProducts.some(x => x.recetaPendiente);
      const complementAny = entry.allProducts.some(x => x.complementos?.length);
      const groupShortage = !noStockMode && entry.disponiblesCount === 0 ? shortageSummary(entry.allProducts[0]) : { hasShortage: false, text: '', title: '' };
      const pillLabel = hasSubgroups
        ? `${entry.subgrupos.length} ${entry.subgrupos.length === 1 ? 'agrupación' : 'agrupaciones'} · ${entry.totalProducts} ${entry.totalProducts === 1 ? 'producto' : 'productos'}`
        : `${entry.totalProducts} ${entry.totalProducts === 1 ? 'opción' : 'opciones'}`;
      return `<div class="pos-product-tile"><button type="button" class="pos-product-card is-grouped${hasSubgroups ? ' is-hierarchy-group' : ''}" data-product-group="${esc(entry.pickerId)}" aria-label="Abrir ${esc(entry.nombre)}">` +
        groupMedia(entry) +
        `<span class="pos-presentations-pill">${esc(pillLabel)}</span>` +
        `<span class="pos-product-category">${esc(entry.categoria)} · ${hasSubgroups ? 'Ver agrupaciones →' : esc(entry.unidadLabel)}</span>` +
        `<strong>${esc(entry.nombre)}</strong>` +
        (noStockMode ? '' : `<span class="pos-product-stock ${entry.disponiblesCount === 0 ? 'low' : ''}">Disponible en ${entry.disponiblesCount} de ${entry.totalProducts} productos</span>`) +
        (!noStockMode && entry.disponiblesCount === 0 ? `<span class="pos-out-of-stock" role="status" title="${esc(groupShortage.title)}">⚠ ${esc(groupShortage.text || 'Sin inventario disponible')}</span>` : '') +
        (pendingAny ? '<span class="pos-product-flag">Receta pendiente</span>' : '') +
        (complementAny ? '<span class="pos-product-flag">Elige un complemento</span>' : '') +
        `<span class="pos-product-price">${priceLabel}</span>` +
        `</button></div>`;
    }).join('');
    $('products-empty').hidden = entries.length > 0;
    root.querySelectorAll('[data-product]').forEach(button => button.addEventListener('click', () => addProduct(button.dataset.product)));
    root.querySelectorAll('[data-product-group]').forEach(button => button.addEventListener('click', () => openPresentationPicker(button.dataset.productGroup)));
    root.querySelectorAll('[data-product-details]').forEach(button => button.addEventListener('click', () => showProductDetails(button.dataset.productDetails)));
  }

  function ensureOrderMode() {
    if (window.__posTableHook?.ensureOrderMode) {
      return window.__posTableHook.ensureOrderMode();
    }
    return true;
  }

  let groupNavStack = [];

  function openPresentationPicker(groupId) {
    if (!ensureOrderMode()) return;
    if (frozenPayload || window.__posTableHook?.hasPendingCharge?.() || window.__posTableHook?.hasPendingTakeoutOpening?.()) { toast('Reintenta la operación pendiente antes de modificar la orden.'); return; }
    const { nodesById } = buildCatalogHierarchy(currentProducts());
    if (!nodesById.has(groupId)) { toast('La agrupación ya no está disponible.'); return; }
    groupNavStack = [groupId];
    renderGroupBrowserModal(true);
  }

  function renderGroupBrowserModal(shouldOpen = false) {
    const { nodesById } = buildCatalogHierarchy(currentProducts());
    while (groupNavStack.length > 0 && !nodesById.has(groupNavStack[groupNavStack.length - 1])) {
      groupNavStack.pop();
    }
    const currentId = groupNavStack[groupNavStack.length - 1];
    const node = currentId ? nodesById.get(currentId) : null;
    if (!node) {
      if (activeDialog?.id === 'presentation-modal') closeDialog();
      return;
    }

    const dialog = $('presentation-modal')?.querySelector('.pos-presentation-dialog');
    const list = $('presentation-options-list');
    const subgrupos = node.subgrupos || [];
    const directProducts = node.directProducts || [];
    const totalCards = subgrupos.length + directProducts.length;
    const countBucket = totalCards <= 2 ? '2' : (totalCards === 3 ? '3' : 'many');
    if (dialog) dialog.dataset.presCount = countBucket;
    if (list) list.dataset.presCount = countBucket;

    const crumbHtml = groupNavStack.length > 1
      ? `<div class="pos-group-nav-bar">` +
          `<button type="button" class="pos-group-back-btn" data-group-back>← Volver</button>` +
          `<nav class="pos-group-crumbs" aria-label="Ruta de agrupaciones">` +
            groupNavStack.map((gid, idx) => {
              const gNode = nodesById.get(gid);
              const label = gNode ? gNode.nombre : '';
              const isLast = idx === groupNavStack.length - 1;
              return (idx > 0 ? '<span class="pos-group-crumb-sep" aria-hidden="true">›</span>' : '') +
                (isLast
                  ? `<span class="pos-group-crumb-current">${esc(label)}</span>`
                  : `<button type="button" class="pos-group-crumb-btn" data-group-crumb="${idx}">${esc(label)}</button>`);
            }).join('') +
          `</nav>` +
        `</div>`
      : '';

    const eyebrowParts = [node.categoria];
    if (subgrupos.length > 0) eyebrowParts.push(`${subgrupos.length} ${subgrupos.length === 1 ? 'agrupación' : 'agrupaciones'}`);
    eyebrowParts.push(`${node.totalProducts} ${node.totalProducts === 1 ? 'producto' : 'productos'}`);
    const subtitle = subgrupos.length > 0 && directProducts.length > 0
      ? 'Elige una agrupación para ver sus opciones o toca un producto para agregarlo al pedido.'
      : (subgrupos.length > 0
          ? 'Toca una agrupación para ver sus productos.'
          : 'Toca un producto para agregarlo al pedido.');

    $('presentation-modal-header').innerHTML =
      `<div class="pos-presentation-thumb">${groupMedia(node, true)}</div>` +
      `<div class="pos-presentation-head-copy">` +
        crumbHtml +
        `<span class="pos-presentation-eyebrow">${esc(eyebrowParts.join(' · '))}</span>` +
        `<h2 id="presentation-modal-title">${esc(node.nombre)}</h2>` +
        `<p>${esc(subtitle)}</p>` +
      `</div>`;

    const noStockMode = isNoStockMode();
    const subgroupCardsHtml = subgrupos.map(sub => {
      const subPriceLabel = sub.minPrice > 0
        ? (sub.minPrice === sub.maxPrice ? money(sub.minPrice) : `${money(sub.minPrice)} – ${money(sub.maxPrice)}`)
        : '<em>Precio individual</em>';
      const subBadge = (sub.subgrupos || []).length > 0
        ? `Agrupación · ${sub.subgrupos.length} subagrup. · ${sub.totalProducts} prod.`
        : `Agrupación · ${sub.totalProducts} ${sub.totalProducts === 1 ? 'producto' : 'productos'}`;
      return `<div class="pos-product-tile pos-pres-tile pos-subgroup-tile">` +
        `<button type="button" class="pos-product-card pos-pres-card pos-subgroup-card" data-open-subgroup="${esc(sub.groupId)}" aria-label="Abrir agrupación ${esc(sub.nombre)} (${sub.totalProducts} productos)">` +
        groupMedia(sub, false) +
        `<span class="pos-pres-badge pos-subgroup-badge">${esc(subBadge)}</span>` +
        `<span class="pos-product-category">${esc(sub.categoria)} · Ver opciones →</span>` +
        `<strong>${esc(sub.nombre)}</strong>` +
        (noStockMode ? '' : `<span class="pos-product-stock${sub.disponiblesCount === 0 ? ' low' : ''}">Disponible en ${sub.disponiblesCount} de ${sub.totalProducts}</span>`) +
        `<span class="pos-product-price">${subPriceLabel}</span>` +
        `</button>` +
        `</div>`;
    }).join('');

    const productCardsHtml = directProducts.map(p => {
      const fullName = p.nombre;
      const presLabel = (p.presentacionNombre || '').trim();
      const showPresBadge = Boolean(presLabel)
        && presLabel.toUpperCase() !== fullName.trim().toUpperCase()
        && !fullName.toUpperCase().includes(presLabel.toUpperCase());
      const shortage = noStockMode ? { hasShortage: false, text: '', title: '' } : shortageSummary(p);
      const lowStock = !noStockMode && (shortage.hasShortage || (p.tipo !== 'Transformado' && p.existenciaVenta <= p.stockMinimo));
      const isDemoPhoto = p.id === 'demo-harina-pollo' || localProductPhotos[p.id] || (p.datosPrueba && demoPhotos.includes(p.id));
      const priceText = Number(p.precioVenta) > 0 ? money(p.precioVenta) : '<em>Precio pendiente</em>';
      const ariaPrice = Number(p.precioVenta) > 0 ? money(p.precioVenta) : 'Precio pendiente';
      return `<div class="pos-product-tile pos-pres-tile">` +
        `<button type="button" class="pos-product-card pos-pres-card${shortage.hasShortage ? ' is-unavailable' : ''}" data-pick-presentation="${esc(p.id)}" aria-label="Agregar ${esc(fullName)} · ${ariaPrice}">` +
        presentationOptionMedia(p, node, false) +
        (showPresBadge ? `<span class="pos-pres-badge">${esc(presLabel)}</span>` : '') +
        `<span class="pos-product-category">${esc(p.unidad)}${p.codigo ? ` · ${esc(p.codigo)}` : ''}</span>` +
        `<strong>${esc(fullName)}</strong>` +
        (noStockMode ? '' : `<span class="pos-product-stock${lowStock ? ' low' : ''}">${esc(productStockLabel(p))}</span>`) +
        (shortage.hasShortage ? `<span class="pos-out-of-stock" role="status" title="${esc(shortage.title)}">⚠ ${esc(shortage.text)}</span>` : '') +
        (!noStockMode && p.recetaPendiente ? '<span class="pos-product-flag">Receta pendiente</span>' : '') +
        (p.complementos?.length ? '<span class="pos-product-flag">Elige un complemento</span>' : '') +
        (isDemoPhoto ? '<span class="pos-demo-label">Imagen ilustrativa</span>' : '') +
        `<span class="pos-product-price">${priceText}</span>` +
        `</button>` +
        `<button type="button" class="pos-details-trigger" data-pres-details="${esc(p.id)}" aria-label="Ver detalles de ${esc(fullName)}" title="Ver detalles de ${esc(fullName)}">ⓘ<span>Detalles</span></button>` +
        `</div>`;
    }).join('');

    list.innerHTML = subgroupCardsHtml + productCardsHtml;
    list.scrollTop = 0;

    $('presentation-modal-header').querySelector('[data-group-back]')?.addEventListener('click', () => {
      if (groupNavStack.length > 1) {
        groupNavStack.pop();
        renderGroupBrowserModal(false);
      }
    });
    $('presentation-modal-header').querySelectorAll('[data-group-crumb]').forEach(btn => {
      btn.addEventListener('click', () => {
        const idx = Number(btn.dataset.groupCrumb);
        if (Number.isInteger(idx) && idx >= 0 && idx < groupNavStack.length) {
          groupNavStack = groupNavStack.slice(0, idx + 1);
          renderGroupBrowserModal(false);
        }
      });
    });
    list.querySelectorAll('[data-open-subgroup]').forEach(btn => {
      btn.addEventListener('click', () => {
        const subId = btn.dataset.openSubgroup;
        if (subId && !groupNavStack.includes(subId)) {
          groupNavStack.push(subId);
          renderGroupBrowserModal(false);
        }
      });
    });
    list.querySelectorAll('[data-pick-presentation]').forEach(btn => {
      btn.addEventListener('click', () => {
        const chosenId = btn.dataset.pickPresentation;
        const chosen = currentProducts().find(x => x.id === chosenId);
        groupNavStack = [];
        closeDialog();
        addProduct(chosenId);
        if (chosen && !chosen.complementos?.length) toast(`Agregado: ${chosen.nombre}`);
      });
    });
    list.querySelectorAll('[data-pres-details]').forEach(btn => {
      btn.addEventListener('click', () => showProductDetails(btn.dataset.presDetails));
    });

    if (shouldOpen || activeDialog?.id !== 'presentation-modal') {
      openDialog('presentation-modal', 'close-presentation-modal');
    }
  }

  function renderProductDetailsBody(p) {
    const noStockMode = isNoStockMode();
    const ingredients = p.ingredientes || [];
    const faltantes = noStockMode ? [] : (p.faltantesDisponibilidad || []);
    const shortage = noStockMode ? { hasShortage: false, text: '', title: '' } : shortageSummary(p);
    const modeNote = p.tipo === 'Transformado' && p.modoConsumo
      ? `<span class="pos-details-mode">${p.modoConsumo === 'produccion' ? 'Preparación anticipada (por lote)' : 'Preparación al momento'}</span>`
      : '';
    const shortageBlock = faltantes.length > 0
      ? `<div class="pos-details-shortages" role="status"><strong>Detalle de disponibilidad insuficiente</strong><ul>${faltantes.map(f => `<li>${esc(f.motivo || f.nombre)}</li>`).join('')}</ul></div>`
      : '';
    const list = ingredients.length
      ? `<ul class="pos-details-ingredients">${ingredients.map(i => {
        const isSubMomento = i.modalidadConsumo === 'subreceta_momento';
        const effectiveAvail = isSubMomento ? Number(i.disponibleParaProducir ?? 0) : Number(i.existenciaSucursal ?? 0);
        const isShort = !noStockMode && p.modoConsumo !== 'produccion' && effectiveAvail < Number(i.cantidad || 0);
        const metaTag = isSubMomento
          ? 'Subreceta al momento'
          : (i.tieneRecetaPropia ? 'Insumo elaborado' : 'Insumo');
        const stockInfo = isSubMomento
          ? `Insumos p/ ${fmtQty(effectiveAvail)} ${esc(i.unidad)}`
          : (i.tieneRecetaPropia && effectiveAvail < Number(i.cantidad || 0) && Number(i.disponibleParaProducir || 0) > 0
            ? `Stock: ${fmtQty(effectiveAvail)} ${esc(i.unidad)} · preparar lote (ins. p/ ${fmtQty(i.disponibleParaProducir)})`
            : `Stock sucursal: ${fmtQty(effectiveAvail)} ${esc(i.unidad)}`);
        const metaLine = noStockMode ? esc(metaTag) : `${esc(metaTag)} · ${stockInfo}`;
        return `<li class="${isShort ? 'is-short' : ''}"><div><strong>${esc(i.nombre)}</strong>${i.esOpcional ? ' <small class="pos-ing-opt">Opcional</small>' : ''}<small class="pos-ing-meta">${metaLine}</small></div><span>${fmtQty(i.cantidad)} ${esc(i.unidad)} / u</span></li>`;
      }).join('')}</ul>`
      : `<p class="pos-details-empty">${!noStockMode && p.recetaPendiente ? 'La receta está pendiente de configurar.' : 'No hay ingredientes de receta registrados para este producto.'}</p>`;
    const detailsMedia = p.fotoActualizadaAt || p.id === 'demo-harina-pollo' || localProductPhotos[p.id] || (p.datosPrueba && demoPhotos.includes(p.id))
      ? productMedia(p)
      : (p.grupoFotoActualizadaAt && p.grupoFotoProductoId
        ? `<img class="pos-product-media pos-uploaded-photo" src="/producto-fotos/${encodeURIComponent(p.grupoFotoProductoId)}?v=${encodeURIComponent(p.grupoFotoActualizadaAt)}" alt="${esc(p.nombre)}" loading="lazy">`
        : productMedia(p));
    const stockFact = noStockMode
      ? ''
      : `<span>${shortage.hasShortage && Number(p.existenciaVenta || 0) <= 0 ? 'Sin inventario disponible' : esc(productStockLabel(p))}</span>`;
    $('product-details-content').innerHTML = `<div class="pos-details-media">${detailsMedia}</div><div class="pos-details-body"><h2 id="product-details-title">${esc(p.nombre)}</h2><div class="pos-details-facts"><strong>${Number(p.precioVenta) > 0 ? money(p.precioVenta) : 'Precio pendiente'}</strong>${stockFact}${modeNote}</div>${shortageBlock}<h3>Ingredientes</h3>${list}</div>`;
  }

  let detailedProductId = null;
  function showProductDetails(id) {
    const p = currentProducts().find(product => product.id === id);
    if (!p) { toast('El producto ya no está disponible.'); return; }
    detailedProductId = id;
    renderProductDetailsBody(p);
    openDialog('product-details-modal', 'close-product-details');
  }
  $('product-details-add').addEventListener('click', () => {
    const id = detailedProductId;
    closeDialog();
    if (id) addProduct(id);
  });

  function addProduct(id, complementId = null) {
    if (!ensureOrderMode()) return;
    if (frozenPayload || window.__posTableHook?.hasPendingCharge?.() || window.__posTableHook?.hasPendingTakeoutOpening?.()) { toast('Reintenta la operación pendiente antes de modificar la orden.'); return; }
    const p = currentProducts().find(x => x.id === id);
    if (!p) return;
    if (p.complementos?.length && !complementId) { chooseComplement(p); return; }
    const current = cart.find(x => x.productoId === id && (x.complementoId || null) === complementId
      && (!complementId || (!(x.insumosExcluidos || []).length && !x.guardarPrecioEnCatalogo)));
    if (current) {
      current.cantidad = Number((current.cantidad + 1).toFixed(3));
    } else {
      cart.push({ productoId: id, cantidad: 1, precioUnitario: Number(p.precioVenta || 0), guardarPrecioEnCatalogo: false, insumosExcluidos: [], complementoId: complementId });
    }
    renderCart();
  }

  function complementName(p, line) {
    return p?.complementos?.find(x => x.id === line.complementoId)?.nombre;
  }

  function availableComplement(option, exceptLine) {
    let used = 0;
    const catalog = currentProducts();
    for (const line of cart) {
      if (line !== exceptLine && line.complementoId === option.id) used += line.cantidad;
      const product = catalog.find(p => p.id === line.productoId);
      if (product?.tipo === 'Transformado' && product.modoConsumo === 'venta') {
        for (const ingredient of (product.ingredientes || [])) {
          if (ingredient.id === option.id && !(line.insumosExcluidos || []).includes(option.id))
            used += Math.round(ingredient.cantidad * line.cantidad * 1000) / 1000;
        }
      } else if (line.productoId === option.id) used += line.cantidad;
    }
    return Math.max(0, Math.round((option.existencia - used) * 1000) / 1000);
  }

  let complementSelection = null;
  function chooseComplement(product, line = null) {
    complementSelection = { product, line };
    const selection = $('complement-choice');
    const optionsRoot = $('complement-options');
    selection.value = '';
    const quantity = line?.cantidad || 1;
    $('complement-product').textContent = product.nombre + ' · ' + quantity + ' × complemento';
    optionsRoot.replaceChildren();
    const noStockMode = isNoStockMode();
    for (const item of product.complementos || []) {
      const stock = availableComplement(item, line);
      const canSelect = noStockMode ? Boolean(item.disponible) : (item.disponible && stock >= quantity);
      const catalogProduct = currentProducts().find(p => p.id === item.id);
      const availableLabel = noStockMode
        ? (canSelect ? 'Disponible' : 'No disponible')
        : (canSelect
          ? `${stock.toLocaleString('es-GT', { maximumFractionDigits: 3 })} ${esc(item.unidad)} disponibles`
          : 'Agotado');
      const card = document.createElement('button');
      card.type = 'button';
      card.className = `pos-complement-option${canSelect ? '' : ' is-unavailable'}`;
      card.dataset.complementId = item.id;
      card.disabled = !canSelect;
      card.setAttribute('aria-pressed', 'false');
      card.setAttribute('aria-label', `${item.nombre}, ${availableLabel}${canSelect ? '' : ', no disponible'}`);
      const media = catalogProduct ? productMedia(catalogProduct, true) : '<span class="pos-complement-placeholder" aria-hidden="true">🍽️</span>';
      card.innerHTML = `<span class="pos-complement-option-media">${media}</span><span class="pos-complement-option-copy"><strong>${esc(item.nombre)}</strong><small class="pos-complement-availability">${availableLabel}</small></span>${canSelect ? '<span class="pos-complement-check" aria-hidden="true">✓</span>' : '<span class="pos-complement-empty">Sin existencias</span>'}`;
      card.addEventListener('click', () => {
        if (card.disabled) return;
        optionsRoot.querySelectorAll('.pos-complement-option[aria-pressed="true"]').forEach(selected => selected.setAttribute('aria-pressed', 'false'));
        card.setAttribute('aria-pressed', 'true');
        selection.value = item.id;
        $('complement-confirm').disabled = false;
      });
      optionsRoot.append(card);
      if (canSelect && line?.complementoId === item.id) card.click();
    }
    const available = optionsRoot.querySelector('.pos-complement-option:not(:disabled)') !== null;
    $('complement-stock-message').textContent = noStockMode
      ? (available ? 'Selecciona el complemento para este producto.' : 'No hay complementos activos configurados.')
      : (available ? 'Existencias de esta sucursal, descontando lo que ya está en el pedido.' : 'No hay complementos disponibles para esta cantidad.');
    $('complement-confirm').disabled = !selection.value;
    openDialog('complement-modal', available ? '#complement-options button:not(:disabled)' : 'complement-cancel');
  }

  $('complement-confirm').addEventListener('click', () => {
    if (!complementSelection || frozenPayload) return;
    const { product, line } = complementSelection;
    const option = product.complementos.find(x => x.id === $('complement-choice').value);
    if (!option?.disponible || (!isNoStockMode() && availableComplement(option, line) < (line?.cantidad || 1))) return;
    complementSelection = null;
    closeDialog();
    if (line) { line.complementoId = option.id; line.cuentaItemId = null; line.claveBorrador = crypto.randomUUID(); renderCart(); }
    else addProduct(product.id, option.id);
  });

  function subtotalTotal() {
    return cart.reduce((sum, line) => sum + Math.round(Math.round(Number(line.cantidad) * 1000) * Math.round(Number(line.precioUnitario) * 100) / 1000), 0) / 100;
  }

  function activeOrderSubtotal() {
    if (window.__posTableHook?.isActive() && typeof window.__posTableHook.getSubtotal === 'function') {
      return window.__posTableHook.getSubtotal();
    }
    return subtotalTotal();
  }

  function computeDiscountFor(subtotal, discountObj = appliedDiscount) {
    const sub = Math.round(Math.max(0, Number(subtotal || 0)) * 100) / 100;
    if (!discountObj || sub <= 0) return { subtotal: sub, descuento: 0, total: sub, esCortesia: false, porcentaje: 0 };
    const pct = Number(discountObj.porcentaje || 0);
    if (discountObj.esCortesia || pct >= 100) {
      return { subtotal: sub, descuento: sub, total: 0, esCortesia: true, porcentaje: 100 };
    }
    const monto = Math.min(sub, Math.round(sub * pct + Number.EPSILON) / 100);
    const neto = Math.max(0, Math.round((sub - monto) * 100) / 100);
    return { subtotal: sub, descuento: monto, total: neto, esCortesia: neto <= 0, porcentaje: pct };
  }

  function getDiscountAmount(subtotal) {
    return computeDiscountFor(subtotal).descuento;
  }

  function isActiveCourtesy(subtotal) {
    const quote = window.__posTableHook?.getPaymentQuote?.();
    return quote ? quote.esCortesia : Boolean(appliedDiscount && computeDiscountFor(subtotal).esCortesia);
  }

  function renderDiscountBanner(subtotal) {
    const banner = $('pos-discount-banner');
    const btn = $('btn-discount');
    const btnLabel = btn?.querySelector('.pos-action-label');
    if (!appliedDiscount) {
      if (banner) banner.hidden = true;
      if (btn) btn.classList.remove('is-active', 'is-courtesy');
      if (btnLabel) btnLabel.textContent = 'Descuento';
      return;
    }
    const calc = window.__posTableHook?.getOutstandingQuote?.() || computeDiscountFor(subtotal);
    const pctText = `${Number(appliedDiscount.porcentaje).toLocaleString('es-GT', { maximumFractionDigits: 2 })}%`;
    if (banner) {
      banner.hidden = false;
      banner.classList.toggle('is-courtesy', calc.esCortesia);
      $('pos-discount-banner-badge').textContent = calc.esCortesia ? 'CORTESÍA 100%' : `DESC. ${pctText}`;
      $('pos-discount-banner-title').textContent = appliedDiscount.codigo
        ? `Código: ${appliedDiscount.codigo}`
        : `Autorizó: ${appliedDiscount.autorizadoPorNombre}`;
      $('pos-discount-banner-meta').textContent = appliedDiscount.codigo
        ? (appliedDiscount.nombre || '')
        : (calc.esCortesia ? 'Cortesía (100%)' : `Descuento ${pctText}`);
    }
    if (btn) {
      btn.classList.add('is-active');
      btn.classList.toggle('is-courtesy', calc.esCortesia);
    }
    if (btnLabel) btnLabel.textContent = calc.esCortesia ? 'Cortesía' : `Desc. ${pctText}`;
  }

  function cartTotal() {
    if (window.__posTableHook?.isActive()) return window.__posTableHook.getPayableTotal();
    return computeDiscountFor(subtotalTotal()).total;
  }

  const draftKey = 'pos-order:' + context.username + ':' + context.aperturaId;
  let pausedOrders = [];
  try {
    const d = JSON.parse(sessionStorage.getItem(draftKey) || 'null');
    if (d) {
      pausedOrders = Array.isArray(d.paused) ? d.paused : [];
      cart = d.cart || [];
      orderNote = d.note || '';
      appliedDiscount = d.discount || null;
      $('customer-name').value = d.cliente || '';
      $('customer-nit').value = d.nit || '';
    }
  } catch { }
  const pendingSaleKey = 'pos-pending-sale:' + context.username + ':' + context.aperturaId;
  try {
    const savedPending = JSON.parse(localStorage.getItem(pendingSaleKey) || 'null');
    const pending = savedPending?.payload || savedPending;
    if (pending?.operacionId && Array.isArray(pending.items) && pending.items.length) {
      frozenPayload = pending;
      appliedDiscount = savedPending?.discount || null;
      pendingOperation = pending.operacionId;
      method = pending.formaPago || method;
      if (!cart.length) cart = pending.items;
      orderNote = pending.nota || orderNote;
      if ($('customer-name')) $('customer-name').value = pending.cliente || '';
      if ($('customer-nit')) $('customer-nit').value = pending.nit === 'CF' ? '' : (pending.nit || '');
      if ($('received-amount')) $('received-amount').value = pending.recibido || '';
    }
  } catch { }
  function persistPendingSale() {
    try {
      if (frozenPayload) {
        const { autorizacion, ...retrySafePayload } = frozenPayload;
        localStorage.setItem(pendingSaleKey, JSON.stringify({ payload: retrySafePayload, discount: appliedDiscount }));
      }
      else localStorage.removeItem(pendingSaleKey);
    } catch { }
  }
  let suppressTableDraftNotify = false;
  function currentDraft() {
    return {
      cart, note: orderNote, discount: appliedDiscount,
      cliente: $('customer-name').value, nit: $('customer-nit').value,
      origenPedido: window.__posTableHook?.getDraftOrigin?.() || 'Restaurante'
    };
  }

  // Guardar la orden activa y las pausadas en una sola escritura antes de cambiar el carrito.
  function writeDraft(active, paused = pausedOrders) {
    try {
      sessionStorage.setItem(draftKey, JSON.stringify({ ...active, paused }));
      return true;
    } catch { return false; }
  }

  function switchDraft(index = -1) {
    if (frozenPayload || saleInFlight || window.__posTableHook?.isActive()) {
      toast('Resuelve el cobro o la mesa en curso antes de cambiar de pedido.');
      return false;
    }
    const next = pausedOrders.slice();
    const target = index === -1 ? { cart: [] } : next.splice(index, 1)[0];
    if (!target || (index === -1 && !cart.length)) return false;
    if (cart.length) next.push(currentDraft());
    if (!writeDraft(target, next)) {
      toast('No hay espacio para guardar el pedido. La orden sigue abierta.');
      return false;
    }
    pausedOrders = next;
    cart = target.cart;
    orderNote = target.note || '';
    appliedDiscount = target.discount || null;
    nitLookupVersion++;
    autoFilledName = '';
    $('customer-name').value = target.cliente || '';
    $('customer-nit').value = target.nit || '';
    $('nit-match').textContent = '';
    $('received-amount').value = '';
    $('auth-reason').value = '';
    $('pos-error').hidden = true;
    pendingOperation = null;
    method = 'Efectivo';
    automaticPedidosYa = false;
    window.__posTableHook?.restoreDraftOrigin?.(target.origenPedido || 'Restaurante');
    document.querySelectorAll('#payment-modal [data-method]').forEach(btn => {
      btn.classList.toggle('selected', btn.dataset.method === method);
      btn.setAttribute('aria-pressed', String(btn.dataset.method === method));
    });
    renderCart();
    toast(index === -1 ? 'Pedido en pausa. Ya puedes atender otra venta.' : 'Pedido retomado.');
    return true;
  }

  function initDraftControls() {
    const scroll = document.querySelector('#order-panel .pos-order-scroll');
    if (!scroll) return;
    if (!$('pos-drafts')) {
      scroll.insertAdjacentHTML('beforebegin', `
        <div class="pos-drafts" id="pos-drafts" hidden>
          <button type="button" class="pos-table-btn" id="pause-order">Pausar y vender</button>
          <select id="paused-orders" aria-label="Retomar pedido en pausa" hidden></select>
        </div>`);
    }
    $('pause-order')?.addEventListener('click', () => {
      if (switchDraft() && activeDialog?.id === 'mobile-order-modal') closeDialog();
    });
    $('paused-orders')?.addEventListener('change', event => {
      const value = event.target.value;
      event.target.value = '';
      if (value !== '') switchDraft(Number(value));
    });
  }

  function renderDrafts() {
    const hook = window.__posTableHook;
    const bar = $('pos-drafts');
    const pause = $('pause-order');
    const list = $('paused-orders');
    if (!bar || !pause || !list) return;
    bar.hidden = !context.aperturaId || Boolean(hook?.isActive());
    if (bar.hidden) return;
    pause.disabled = !cart.length;
    list.hidden = !pausedOrders.length;
    list.replaceChildren(new Option('En pausa (' + pausedOrders.length + ')', ''));
    pausedOrders.forEach((d, i) => {
      const units = d.cart.reduce((sum, line) => sum + Number(line.cantidad), 0);
      const name = d.cliente || d.cart[0]?.productoEnCarrito?.nombre || 'Pedido';
      const modality = d.origenPedido === 'PedidosYa' ? 'PedidosYa' : 'Para llevar';
      list.add(new Option((i + 1) + '. ' + modality + ' · ' + name + ' · ' + fmtQty(units) + ' uds.', String(i)));
    });
  }

  initDraftControls();

  // Mantener vivo el formulario al alternar entre abastecimiento y venta.
  $('pos-menu-supply')?.addEventListener('click', event => {
    event.preventDefault();
    closeOperations();
    $('pos-open-supply')?.click();
  });
  $('pos-open-supply')?.addEventListener('click', () => {
    if (saleInFlight || frozenPayload) return toast('Resuelve el cobro pendiente antes de abrir bodega.');
    const frame = $('pos-supply-frame');
    if (!frame.hasAttribute('src')) frame.src = '/pos/bodega';
    $('pos-supply').showModal();
  });
  $('pos-return-sale')?.addEventListener('click', () => $('pos-supply').close());

  function saveDraft() {
    if (window.__posTableHook?.isActive()) {
      if (!suppressTableDraftNotify) window.__posTableHook.onPendingChanged(cart, orderNote);
      return;
    }
    writeDraft(currentDraft());
  }
  window.addEventListener('pagehide', saveDraft);
  function renderCart() {
    const availableProducts = currentProducts();
    for (const line of cart) {
      if (!line.claveBorrador) line.claveBorrador = crypto.randomUUID();
      const product = availableProducts.find(p => p.id === line.productoId);
      if (product) line.productoEnCarrito = product;
    }
    for (const line of cart) {
      const prod = availableProducts.find(x => x.id === line.productoId) || line.productoEnCarrito;
      if (!prod || !Array.isArray(line.insumosExcluidos) || !line.insumosExcluidos.length) continue;
      if (prod.modoConsumo !== 'venta') { line.insumosExcluidos = []; continue; }
      const allowedIds = new Set((prod.ingredientes || []).filter(i => i.esOpcional === true).map(i => i.id));
      const clean = line.insumosExcluidos.filter(id => allowedIds.has(id));
      if (clean.length !== line.insumosExcluidos.length) line.insumosExcluidos = clean;
    }
    saveDraft();
    renderDrafts();
    const root = $('pos-cart');
    $('cart-empty').hidden = cart.length > 0;

    root.innerHTML = cart.map((line, index) => {
      const p = availableProducts.find(x => x.id === line.productoId) || line.productoEnCarrito;
      if (!p) return '';
      const lineTotal = line.cantidad * line.precioUnitario;
      const excluded = line.insumosExcluidos || [];
      const ingredients = p.ingredientes || [];
      const optionalIngredients = ingredients.filter(i => i.esOpcional === true);
      const fixedRecipe = p.modoConsumo === 'venta' && p.complementos?.length;
      const recipeOptions = fixedRecipe && ingredients.length
        ? `<details class="pos-recipe-options"><summary>Receta</summary><small>Se descuenta la receta completa.</small>${ingredients.map(i => `<small>${esc(i.nombre)}</small>`).join('')}</details>`
        : (p.modoConsumo === 'venta' && optionalIngredients.length > 0
          ? `<details class="pos-recipe-options" ${excluded.length ? 'open' : ''}><summary>Personalizar${excluded.length ? ` · ${excluded.length} excluido(s)` : ''}</summary><small>Marca los ingredientes opcionales que no llevará esta cantidad.</small>${optionalIngredients.map(i => `<label><input type="checkbox" data-exclude="${esc(i.id)}" ${excluded.includes(i.id) ? 'checked' : ''} ${frozenPayload ? 'disabled' : ''}/> Sin ${esc(i.nombre)}</label>`).join('')}</details>`
          : '');
      return `
        <article class="pos-cart-item" data-cart-item="${index}">
          <div class="pos-cart-thumb">
            ${productMedia(p, true)}
          </div>
          <div class="pos-cart-info">
            <strong class="pos-cart-name" title="${esc(p.nombre)}">${p.grupoNombre && p.presentacionNombre ? `${esc(p.grupoNombre)} <span class="pos-cart-pres-badge">${esc(p.presentacionNombre)}</span>` : esc(p.nombre)}</strong>
            ${p.complementos?.length ? `<div class="pos-cart-complement">
              <small>Complemento: <strong>${esc(complementName(p, line) || 'Pendiente de seleccionar')}</strong></small>
              <button type="button" class="pos-cart-complement-button" data-change-complement ${frozenPayload ? 'disabled' : ''}>${line.complementoId ? 'Cambiar complemento' : 'Elegir complemento'}</button>
            </div>` : ''}
            ${recipeOptions}
          </div>
          <div class="pos-cart-line-actions">
            <button type="button" data-remove="${esc(p.id)}" class="pos-cart-del-btn" aria-label="Quitar ${esc(p.nombre)}" title="Eliminar producto">
              <svg viewBox="0 0 24 24" width="17" height="17" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
                <polyline points="3 6 5 6 21 6"></polyline>
                <path d="M19 6v14a2 2 0 0 1-2 2H7a2 2 0 0 1-2-2V6m3 0V4a2 2 0 0 1 2-2h4a2 2 0 0 1 2 2v2"></path>
                <line x1="10" y1="11" x2="10" y2="17"></line>
                <line x1="14" y1="11" x2="14" y2="17"></line>
              </svg>
            </button>
            <div class="pos-cart-qty-pill">
              <button type="button" data-step="-1" class="pos-qty-btn" aria-label="Reducir">−</button>
              <span class="pos-qty-val">${line.cantidad}</span>
              <button type="button" data-step="1" class="pos-qty-btn" aria-label="Aumentar">+</button>
            </div>
            <strong class="pos-cart-price">${money(lineTotal)}</strong>
          </div>
        </article>
      `;
    }).join('');

    root.querySelectorAll('[data-cart-item]').forEach(row => {
      const line = cart[Number(row.dataset.cartItem)];
      const product = currentProducts().find(x => x.id === line.productoId) || line.productoEnCarrito;
      row.querySelector('[data-change-complement]')?.addEventListener('click', () => {
        if (!frozenPayload && !window.__posTableHook?.hasPendingCharge?.()) chooseComplement(product, line);
      });
      row.querySelectorAll('[data-step]').forEach(b => b.addEventListener('click', () => {
        if (frozenPayload || window.__posTableHook?.hasPendingCharge?.() || window.__posTableHook?.hasPendingTakeoutOpening?.()) return;
        if (Number(b.dataset.step) > 0 && product.complementos?.length) {
          const option = product.complementos.find(x => x.id === line.complementoId);
          if (!option?.disponible || (!isNoStockMode() && availableComplement(option, null) < 1)) {
            toast('No hay más existencias de este complemento. Elige otro para agregar otra unidad.');
            return;
          }
        }
        line.cantidad = Number((line.cantidad + Number(b.dataset.step)).toFixed(3));
        if (line.cantidad <= 0) cart = cart.filter(x => x !== line);
        renderCart();
      }));
      row.querySelector('[data-remove]')?.addEventListener('click', () => {
        if (frozenPayload || window.__posTableHook?.hasPendingCharge?.() || window.__posTableHook?.hasPendingTakeoutOpening?.()) return;
        cart = cart.filter(x => x !== line);
        renderCart();
      });
      row.querySelectorAll('[data-exclude]').forEach(input => input.addEventListener('change', () => {
        if (frozenPayload || window.__posTableHook?.hasPendingCharge?.() || window.__posTableHook?.hasPendingTakeoutOpening?.()) return;
        const selected = new Set(line.insumosExcluidos || []);
        if (input.checked) selected.add(input.dataset.exclude); else selected.delete(input.dataset.exclude);
        line.insumosExcluidos = [...selected];
        renderCart();
      }));
    });

    const count = cart.reduce((sum, line) => sum + Number(line.cantidad || 0), 0);
    $('mobile-order-count').textContent = count.toLocaleString('es-GT');

    const sub = subtotalTotal();
    const calc = computeDiscountFor(sub);
    const disc = calc.descuento;
    const total = calc.total;

    $('order-subtotal').textContent = money(sub);
    $('order-discount').textContent = disc > 0 ? '-' + money(disc) : money(0);
    $('order-total').textContent = money(total);
    $('mobile-order-total').textContent = money(total);
    renderDiscountBanner(sub);
    syncNoteButton();

    const seqNode = $('order-seq-num');
    if (window.__posTableHook?.isActive()) {
      window.__posTableHook.afterRenderCart(sub, count);
      updateModalChange();
      return;
    }
    if (seqNode) seqNode.textContent = window.__posTableHook?.isTakeoutMode?.()
      ? (window.__posTableHook?.getOrderOrigin?.() === 'PedidosYa' ? 'PedidosYa' : 'Para llevar') : 'nueva';
    window.__posTableHook?.syncOrderModeUi?.();
    $('order-total-label').textContent = calc.esCortesia ? 'Cortesía (Total):' : 'Total a pagar:';
    const payBtnSpan = $('open-pay-modal')?.querySelector('span');
    if (payBtnSpan) payBtnSpan.textContent = calc.esCortesia ? 'Registrar Cortesía' : 'Pagar Venta';

    $('open-pay-modal').disabled = saleInFlight || window.__posTableHook?.hasUnsentTakeoutPreparation?.() || cart.length === 0 || sub <= 0 || (!calc.esCortesia && total <= 0);
    updateModalChange();
  }

  function updateModalChange() {
    const grossSub = activeOrderSubtotal();
    const calc = window.__posTableHook?.getPaymentQuote?.() || computeDiscountFor(grossSub);
    const courtesy = calc.esCortesia;
    const cash = !courtesy && method === 'Efectivo';
    const total = courtesy ? 0 : cartTotal();
    const received = Number($('received-amount').value || 0);
    if ($('payment-methods-wrap')) $('payment-methods-wrap').hidden = courtesy;
    if ($('payment-courtesy-banner')) $('payment-courtesy-banner').hidden = !courtesy;
    $('modal-cash-section').hidden = !cash;
    $('change-row').hidden = !cash;
    const change = Math.max(0, received - total);
    $('change-amount').textContent = money(change);
    $('payment-pending').textContent = cash && received < total ? 'Faltan ' + money(total - received) + ' para completar el pago.' : '';
    const hasPayableItems = window.__posTableHook?.isActive() ? window.__posTableHook.canCharge() : cart.length > 0;
    const chargeBtn = $('charge-button');
    if (chargeBtn && !saleInFlight) {
      chargeBtn.textContent = courtesy ? 'Confirmar cortesía' : 'Confirmar pago';
    }
    chargeBtn.disabled = saleInFlight || !context.aperturaId || !hasPayableItems || grossSub <= 0 || (!courtesy && (total <= 0 || (cash && received < total)));
  }

  function applyPaymentDiscountUi(grossSub) {
    const calc = window.__posTableHook?.getPaymentQuote?.() || computeDiscountFor(grossSub);
    const summaryEl = $('payment-discount-summary');
    const courtesy = calc.esCortesia;
    if (appliedDiscount && grossSub > 0 && (calc.descuento > 0 || courtesy)) {
      const pctText = `${Number(calc.porcentaje).toLocaleString('es-GT', { maximumFractionDigits: 2 })}%`;
      const metaText = appliedDiscount.codigo
        ? `Código: <b>${esc(appliedDiscount.codigo)}</b>`
        : `Autorizó: <b>${esc(appliedDiscount.autorizadoPorNombre)}</b>`;
      if (summaryEl) {
        summaryEl.hidden = false;
        summaryEl.classList.toggle('is-courtesy', courtesy);
        summaryEl.innerHTML = `
          <div><span>Subtotal</span><strong>${money(calc.subtotal)}</strong></div>
          <div><span>${courtesy ? 'Cortesía (100%)' : `Descuento (${esc(pctText)})`}</span><strong class="text-success">-${money(calc.descuento)}</strong></div>
          <small>${metaText}</small>`;
      }
    } else if (summaryEl) {
      summaryEl.hidden = true;
      summaryEl.innerHTML = '';
    }
    if ($('pay-modal-title')) $('pay-modal-title').textContent = courtesy ? 'Confirmar cortesía' : 'Finalizar venta';
    if ($('pay-modal-subtitle')) $('pay-modal-subtitle').textContent = courtesy ? 'Esta orden tiene 100% de descuento y se registrará por cortesía.' : 'Revisa la orden y confirma el pago.';
    if ($('modal-pay-total-label')) $('modal-pay-total-label').textContent = courtesy ? 'Total cortesía' : 'Total a cobrar';
    if ($('payment-summary-note')) $('payment-summary-note').textContent = courtesy ? 'La cortesía se registra al confirmar con total Q 0.00.' : 'La venta se registra al confirmar el pago.';
    if (courtesy && appliedDiscount) {
      if ($('payment-courtesy-title')) $('payment-courtesy-title').textContent = appliedDiscount.codigo
        ? `Código ${appliedDiscount.codigo}`
        : `Autorizado por ${appliedDiscount.autorizadoPorNombre}`;
      if ($('payment-courtesy-meta')) $('payment-courtesy-meta').textContent = appliedDiscount.codigo
        ? (appliedDiscount.nombre || 'Cortesía por código')
        : 'Cortesía (100% de descuento)';
      if ($('manual-receipt-choice')) $('manual-receipt-choice').hidden = true;
      if ($('receipt-rule-status')) $('receipt-rule-status').textContent = 'Comprobante: Ticket interno por cortesía (sin FEL).';
    }
    return calc;
  }

  function syncPaymentMethodForOrder(pending) {
    const selection = window.sistemiResolvePosPayment({
      origin: window.__posTableHook?.getOrderOrigin?.(), lockedPayment: pending?.formaPago
    });
    method = selection.method;
    automaticPedidosYa = selection.automatic;
    $('received-amount').value = pending?.recibido ?? '';
    document.querySelectorAll('#payment-modal [data-method]').forEach(x => {
      x.classList.toggle('selected', x.dataset.method === method);
      x.setAttribute('aria-pressed', String(x.dataset.method === method));
      x.disabled = Boolean(pending) || (automaticPedidosYa && x.dataset.method !== 'PedidosYa');
    });
  }

  function resetAutomaticPayment() {
    if (!automaticPedidosYa) return;
    method = 'Efectivo';
    automaticPedidosYa = false;
  }

  function selectMesaCharge() {
    const items = window.__posTableHook.getPayableItems();
    if (!items.length) return Promise.resolve(null);
    $('charge-options').hidden = false;
    $('charge-item-selection').hidden = true;
    $('charge-item-list').innerHTML = items.map(i => `<div class="pos-charge-item" data-charge-item="${i.id}">
      <input type="checkbox" class="charge-item-check" aria-label="Seleccionar ${esc(i.productoNombre)}">
      <span><strong>${esc(i.productoNombre)}</strong><small>${money(i.precioUnitario)} por unidad · ${i.disponible} disponibles</small></span>
      <input type="number" class="charge-item-qty" aria-label="Cantidad de ${esc(i.productoNombre)}" min="0.001" step="0.001" max="${i.disponible}" value="${i.disponible}">
      <strong class="charge-item-amount">${money(0)}</strong></div>`).join('');
    $('charge-selection-next').disabled = true;
    $('charge-selection-total').textContent = '';
    openDialog('charge-selection-modal', 'charge-all');
    return new Promise(resolve => { resolveChargeSelection = resolve; });
  }

  function readMesaSelection() {
    const selection = [];
    let valid = true;
    document.querySelectorAll('#charge-item-list [data-charge-item]').forEach(row => {
      const checked = row.querySelector('.charge-item-check').checked;
      const input = row.querySelector('.charge-item-qty');
      const qty = Number(input.value);
      input.disabled = !checked;
      if (checked && (!input.checkValidity() || qty <= 0)) valid = false;
      if (checked && qty > 0) selection.push({ itemId: Number(row.dataset.chargeItem), cantidad: qty });
    });
    window.__posTableHook.setChargeSelection(selection);
    const quote = window.__posTableHook.getPaymentQuote();
    const amounts = new Map((quote?.lines || []).map(i => [i.id, i.subtotal]));
    document.querySelectorAll('#charge-item-list [data-charge-item]').forEach(row => {
      row.querySelector('.charge-item-amount').textContent = money(amounts.get(Number(row.dataset.chargeItem)) || 0);
    });
    $('charge-selection-total').textContent = `Subtotal ${money(quote?.subtotal)} · Descuento ${money(quote?.descuento)} · Total ${money(quote?.total)}`;
    $('charge-selection-next').disabled = !valid || !selection.length || !(quote?.subtotal > 0);
    return selection;
  }

  function finishMesaSelection(items) {
    if (!resolveChargeSelection) return;
    const resolve = resolveChargeSelection;
    resolveChargeSelection = null;
    window.__posTableHook.setChargeSelection(items);
    closeDialog();
    resolve({ items });
  }
  $('charge-all').addEventListener('click', () => finishMesaSelection(null));
  $('charge-by-items').addEventListener('click', () => {
    $('charge-options').hidden = true; $('charge-item-selection').hidden = false; readMesaSelection();
  });
  $('charge-item-list').addEventListener('input', readMesaSelection);
  $('charge-selection-back').addEventListener('click', () => {
    window.__posTableHook.clearChargeSelection();
    $('charge-options').hidden = false; $('charge-item-selection').hidden = true;
  });
  $('charge-selection-next').addEventListener('click', () => finishMesaSelection(readMesaSelection()));
  $('charge-selection-close').addEventListener('click', closeDialog);

  async function openPayModal() {
    if (window.__posTableHook?.validateBeforeConfirm && !window.__posTableHook.validateBeforeConfirm('venta')) return;
    if (window.__posTableHook?.isActive()) {
      try {
        await window.__posTableHook.ensureChargeReady?.();
        if (window.__posTableHook.isTableOrder?.()) {
          const pending = window.__posTableHook.getPendingCharge?.();
          if (pending) window.__posTableHook.setChargeSelection(pending.items ?? null);
          else if (!await selectMesaCharge()) return;
        }
      } catch (err) { toast(err.message || 'No se pudo preparar el cobro.'); return; }
      const prep = window.__posTableHook.preparePayModal();
      if (!prep) return;
      const pendingTableCharge = window.__posTableHook.getPendingCharge?.();
      if (pendingTableCharge) {
        $('received-amount').value = pendingTableCharge.recibido || '';
        $('customer-name').value = pendingTableCharge.cliente || prep.cliente || '';
        $('customer-nit').value = pendingTableCharge.nit && pendingTableCharge.nit !== 'CF' ? pendingTableCharge.nit : '';
        $('pos-error').textContent = 'Hay un cobro pendiente de confirmar. Reintenta con la misma forma de pago para verificarlo sin duplicarlo.';
        $('pos-error').hidden = false;
      }
      if (frozenPayload) {
        $('pos-error').textContent = 'Se recuperó un cobro pendiente. Reintenta con la misma forma de pago para confirmar el resultado sin duplicarlo.';
        $('pos-error').hidden = false;
      }
      syncPaymentMethodForOrder(frozenPayload || pendingTableCharge);
      const calc = applyPaymentDiscountUi(prep.subtotal ?? prep.total);
      $('modal-pay-total').textContent = money(calc.total);
      if ($('payment-item-count')) $('payment-item-count').textContent = prep.lines.length + ' artículo(s)';
      $('payment-lines').innerHTML = prep.lines.map(l =>
        '<div><span>' + esc(l.productoNombre) + '<small>Cantidad: ' + l.cantidad + '</small>' +
        (l.complementoNombre ? '<small>Complemento: ' + esc(l.complementoNombre) + '</small>' : '') +
        '</span><strong>' + money(l.subtotal) + '</strong></div>'
      ).join('');
      if ($('pos-error') && !pendingTableCharge && !frozenPayload) $('pos-error').hidden = true;
      if ($('nit-match')) $('nit-match').textContent = '';
      if (prep.cliente && !$('customer-name').value) $('customer-name').value = prep.cliente;
      if (prep.nit && prep.nit !== 'CF' && !$('customer-nit').value) $('customer-nit').value = prep.nit;
      if (!calc.esCortesia && method === 'Efectivo' && !pendingTableCharge) $('received-amount').value = '';
      updateModalChange();
      syncNoteButton();
      openDialog('payment-modal', calc.esCortesia ? 'charge-button' : (method === 'Efectivo' ? 'received-amount' : 'charge-button'));
      if (!calc.esCortesia) loadReceiptRule();
      return;
    }
    if ($('pos-error')) $('pos-error').hidden = true;
    if ($('nit-match')) $('nit-match').textContent = '';
    if (!cart.length) return;
    if (frozenPayload) {
      $('customer-name').value = frozenPayload.cliente || '';
      $('customer-nit').value = frozenPayload.nit === 'CF' ? '' : (frozenPayload.nit || '');
      $('received-amount').value = frozenPayload.recibido || '';
      $('pos-error').textContent = 'Se recuperó un cobro pendiente. Reintenta con la misma forma de pago para confirmar el resultado sin duplicarlo.';
      $('pos-error').hidden = false;
    }
    syncPaymentMethodForOrder(frozenPayload);
    const calc = applyPaymentDiscountUi(subtotalTotal());
    $('modal-pay-total').textContent = money(calc.total);
    if ($('payment-item-count')) $('payment-item-count').textContent = cart.length + ' productos';
    $('payment-lines').innerHTML = cart.map(l => {
      const product = currentProducts().find(p => p.id === l.productoId) || l.productoEnCarrito;
      const complement = complementName(product, l);
      const label = product?.grupoNombre && product?.presentacionNombre ? `${product.grupoNombre} (${product.presentacionNombre})` : product?.nombre;
      return '<div><span>' + esc(label) + '<small>Cantidad: ' + l.cantidad + '</small>' +
        (complement ? '<small>Complemento: ' + esc(complement) + '</small>' : '') + '</span><strong>' + money(l.cantidad * l.precioUnitario) + '</strong></div>';
    }).join('');
    if (!calc.esCortesia && method === 'Efectivo' && !frozenPayload) {
      $('received-amount').value = '';
    }
    updateModalChange();
    syncNoteButton();
    openDialog('payment-modal', calc.esCortesia ? 'charge-button' : (method === 'Efectivo' ? 'received-amount' : 'charge-button'));
    if (!calc.esCortesia) loadReceiptRule();
  }

  function updateHeader() {
    $('pos-header-status').textContent = context.aperturaId ? 'Caja abierta' : 'Caja cerrada';
    $('open-pay-modal').title = context.aperturaId ? 'Abrir el panel de cobro' : 'Abre caja para habilitar el cobro';
    $('pos-header-shift').textContent = 'Turno: ' + context.turno;
    document.querySelector('.pos-status-dot').style.background = context.aperturaId ? 'var(--ok)' : 'var(--warn)';
  }

  function renderAll() {
    renderCategories();
    renderProducts();
    renderCart();
    updateHeader();
  }

  // Payment methods in modal
  $('customer-nit').closest('.pos-customer-input-group').insertAdjacentHTML('beforebegin', '<div id="manual-receipt-choice" class="pos-customer-input-group" hidden><label for="manual-receipt-type">Comprobante de esta venta</label><select id="manual-receipt-type"><option value="Ticket">Ticket interno</option><option value="FEL">FEL pendiente de certificación</option></select></div><p id="receipt-rule-status" role="status" style="font-size:12px;color:#516d79;margin:8px 0"></p>');
  let receiptRule = { modalidad: 'Ticket', impresionAutomatica: false, regla: 'Predeterminado' };
  async function loadReceiptRule() {
    const requestedMethod = method;
    try {
      const response = await fetch('/pos/comprobantes/regla?metodo=' + encodeURIComponent(requestedMethod));
      if (!response.ok) throw Error();
      const data = await response.json();
      if (method !== requestedMethod) return;
      receiptRule = data;
      $('manual-receipt-choice').hidden = data.modalidad !== 'Manual';
      $('receipt-rule-status').textContent = 'Regla: ' + data.regla + ' · ' + (data.modalidad === 'FEL' ? 'FEL pendiente de certificación' : data.modalidad === 'Manual' ? 'selección manual' : data.modalidad === 'Mixto' ? 'secuencia automática' : 'ticket interno');
    } catch {
      $('receipt-rule-status').textContent = 'No se pudo consultar la configuración de comprobantes.';
      $('manual-receipt-choice').hidden = true;
    }
  }
  document.querySelectorAll('#payment-modal [data-method]').forEach(button => {
    button.addEventListener('click', () => {
      if (window.__posTableHook?.getOrderOrigin?.() === 'PedidosYa' && button.dataset.method !== 'PedidosYa') {
        toast('Esta orden utiliza el método de pago PedidosYa.');
        return;
      }
      if (saleInFlight || (frozenPayload && button.dataset.method !== frozenPayload.formaPago)
        || (window.__posTableHook?.hasPendingCharge?.() && button.dataset.method !== window.__posTableHook?.getPendingCharge?.()?.formaPago)) {
        toast('Hay un cobro pendiente de confirmar. Reintenta con la misma forma de pago para comprobar su resultado.');
        return;
      }
      method = button.dataset.method;
      document.querySelectorAll('#payment-modal [data-method]').forEach(x => { x.classList.toggle('selected', x === button); x.setAttribute('aria-pressed', String(x === button)); });
      if (method === 'Efectivo') {
        const total = cartTotal();
        $('received-amount').value = total > 0 ? total.toFixed(2) : '';
      }
      updateModalChange();
      loadReceiptRule();
    });
  });

  // Quick bills in payment modal
  document.querySelectorAll('#quick-bills [data-bill]').forEach(btn => {
    btn.addEventListener('click', () => {
      const total = cartTotal();
      let val = total;
      if (btn.dataset.bill !== 'exact') {
        val = Number(btn.dataset.bill);
      }
      $('received-amount').value = val.toFixed(2);
      updateModalChange();
    });
  });

  $('received-amount').addEventListener('input', updateModalChange);
  let nitLookupVersion = 0;
  let autoFilledName = '';
  $('customer-nit').addEventListener('input', async () => {
    const version = ++nitLookupVersion;
    const nit = $('customer-nit').value.trim().toUpperCase();
    if (autoFilledName && $('customer-name').value === autoFilledName) $('customer-name').value = '';
    autoFilledName = '';
    $('nit-match').textContent = '';
    if (nit.length < 2 || nit === 'CF') return;
    await new Promise(resolve => setTimeout(resolve, 250));
    if (version !== nitLookupVersion) return;
    try {
      const response = await fetch('/pos/clientes/por-nit?nit=' + encodeURIComponent(nit));
      if (!response.ok) return;
      const result = await response.json();
      if (version !== nitLookupVersion || !result.nombre) return;
      $('customer-name').value = result.nombre;
      autoFilledName = result.nombre;
      $('nit-match').textContent = 'Nombre encontrado en clientes.';
    } catch { /* El cajero puede ingresar el nombre manualmente. */ }
  });

  $('open-pay-modal').addEventListener('click', openPayModal);
  $('open-mobile-order').addEventListener('click', () => { if (!cart.length && !pausedOrders.length && !window.__posTableHook?.isActive()) toast('Agrega productos para ver la orden.'); });
  $('close-payment-modal').addEventListener('click', closeDialog);
  $('cancel-payment').addEventListener('click', closeDialog);

  $('clear-cart').addEventListener('click', () => { if (cart.length) openDialog('clear-modal', 'confirm-clear'); });
  $('confirm-clear').addEventListener('click', () => {
    if (frozenPayload || saleInFlight || window.__posTableHook?.hasPendingTakeoutOpening?.()) { toast('Resuelve la operación pendiente antes de limpiar.'); return; }
    closeDialog();
    nitLookupVersion++;
    autoFilledName = '';
    pendingOperation = null;
    cart = [];
    appliedDiscount = null;
    orderNote = '';
    $('customer-name').value = '';
    $('customer-nit').value = '';
    $('nit-match').textContent = '';
    $('received-amount').value = '';
    renderCart();
    window.__posTableHook?.onOrderCleared?.();
  });

  function syncNoteButton() {
    const btn = $('btn-note');
    if (!btn) return;
    const hasNote = Boolean((orderNote || '').trim());
    btn.classList.toggle('is-active', hasNote);
    const label = btn.querySelector('.pos-action-label');
    if (label) label.textContent = hasNote ? 'Nota ✓' : 'Nota';
  }

  function refreshOpenPaymentModal() {
    syncNoteButton();
    const payModal = $('payment-modal');
    if (!payModal || payModal.hidden) return;
    const grossSub = activeOrderSubtotal();
    const calc = applyPaymentDiscountUi(grossSub);
    $('modal-pay-total').textContent = money(calc.total);
    updateModalChange();
    if (!calc.esCortesia) loadReceiptRule();
  }

  $('pos-remove-discount-btn')?.addEventListener('click', async () => {
    if (frozenPayload || saleInFlight) { toast('Resuelve el cobro pendiente antes de quitar el descuento.'); return; }
    try { await window.__posTableHook?.applyMesaDiscount?.(null); }
    catch (err) { toast(err.message); return; }
    appliedDiscount = null;
    renderCart();
    refreshOpenPaymentModal();
    toast('Descuento quitado de la orden.');
  });

  // ── Modal simple de descuentos y cortesías (solo por código asignado al empleado) ──
  $('disc-code-input')?.addEventListener('input', () => {
    const el = $('disc-code-input');
    const pos = el.selectionStart;
    el.value = el.value.toUpperCase().replace(/[^A-Z0-9_-]/g, '');
    if (pos !== null) el.setSelectionRange(pos, pos);
    $('disc-modal-error').hidden = true;
  });

  $('disc-remove-btn')?.addEventListener('click', async () => {
    try { await window.__posTableHook?.applyMesaDiscount?.(null); }
    catch (err) { toast(err.message); return; }
    appliedDiscount = null;
    if ($('disc-code-input')) $('disc-code-input').value = '';
    closeDialog();
    renderCart();
    refreshOpenPaymentModal();
    toast('Descuento quitado de la orden.');
  });

  function openDiscountModal() {
    if (!context.aperturaId) { toast('Abre tu caja antes de aplicar un descuento.'); return; }
    if (frozenPayload || saleInFlight) { toast('Resuelve el cobro pendiente antes de modificar el descuento.'); return; }
    $('disc-modal-error').hidden = true;
    $('disc-code-input').value = appliedDiscount?.codigo || '';
    $('disc-remove-btn').hidden = !appliedDiscount;
    openDialog('discount-modal', 'disc-code-input');
  }

  $('btn-discount').addEventListener('click', openDiscountModal);

  async function submitDiscountAuth() {
    const errEl = $('disc-modal-error');
    const applyBtn = $('disc-apply-btn');
    errEl.hidden = true;

    const code = ($('disc-code-input').value || '').trim().toUpperCase();
    if (!code) {
      errEl.textContent = 'Ingresa el código de descuento.';
      errEl.hidden = false;
      $('disc-code-input').focus();
      return;
    }

    applyBtn.disabled = true;
    applyBtn.textContent = 'Validando…';
    try {
      const res = await fetch('/pos/descuentos/autorizar', {
        method: 'POST',
        headers: {
          'Content-Type': 'application/json',
          'RequestVerificationToken': token
        },
        body: JSON.stringify({ modo: 'codigo', codigo: code })
      });
      const json = await res.json().catch(() => ({}));
      if (!res.ok) {
        errEl.textContent = json.message || 'No se pudo aplicar el descuento.';
        errEl.hidden = false;
        $('disc-code-input').focus();
        return;
      }

      await window.__posTableHook?.applyMesaDiscount?.(json.data.token);
      appliedDiscount = window.__posTableHook?.isTableOrder?.() ? window.__posTableHook.getStoredDiscount() : json.data;
      $('disc-code-input').value = '';
      closeDialog();
      renderCart();
      refreshOpenPaymentModal();
      toast(appliedDiscount.esCortesia
        ? `Cortesía (100%) aplicada (${appliedDiscount.codigo}).`
        : `Descuento ${appliedDiscount.codigo} (${appliedDiscount.porcentaje}%) aplicado.`);
    } catch {
      errEl.textContent = 'Error de conexión al validar el descuento.';
      errEl.hidden = false;
    } finally {
      applyBtn.disabled = false;
      applyBtn.textContent = 'Aplicar descuento';
    }
  }

  $('discount-auth-form')?.addEventListener('submit', ev => {
    ev.preventDefault();
    submitDiscountAuth();
  });
  // Note modal logic
  $('btn-note').addEventListener('click', () => {
    $('modal-order-note').value = orderNote;
    openDialog('note-modal', 'modal-order-note');
  });

  $('save-note-btn').addEventListener('click', () => {
    orderNote = $('modal-order-note').value.trim();

    closeDialog();
    syncNoteButton();
    saveDraft();
    toast(orderNote ? 'Nota guardada en el pedido.' : 'Nota vacía.');
  });

  $('close-note-btn').addEventListener('click', closeDialog);
  $('close-note-modal').addEventListener('click', closeDialog);

  let parentDialog = null;
  let parentReturnFocus = null;

  function openDialog(id, focusId) {
    const canStackOverPayment = activeDialog?.id === 'payment-modal' && (id === 'discount-modal' || id === 'note-modal');
    if (canStackOverPayment) {
      parentDialog = activeDialog;
      parentDialog.inert = true;
      parentReturnFocus = document.activeElement;
    } else {
      if (parentDialog) {
        parentDialog.inert = false;
        parentDialog.hidden = true;
        parentDialog = null;
        parentReturnFocus = null;
      }
      if (activeDialog) closeDialog();
      returnFocus = document.activeElement;
    }
    activeDialog = $(id);
    $('pos-main').inert = true;
    activeDialog.hidden = false;
    requestAnimationFrame(() => $(focusId)?.focus());
  }

  function closeDialog() {
    if (!activeDialog) return;
    const closedId = activeDialog.id;
    if (closedId === 'charge-selection-modal' && resolveChargeSelection) {
      const resolve = resolveChargeSelection;
      resolveChargeSelection = null;
      window.__posTableHook?.clearChargeSelection?.();
      resolve(null);
    }
    if (closedId === 'payment-modal') window.__posTableHook?.clearChargeSelection?.();
    if (closedId === 'mobile-order-modal') {
      document.querySelector('.pos-layout').appendChild($('order-panel'));
    }
    activeDialog.hidden = true;
    activeDialog = null;
    if (closedId === 'presentation-modal') {
      groupNavStack = [];
    }
    if (closedId === 'ticket-modal') {
      if (devKitchenSimPending && devKitchenSimComandas.length > 0 && $('ticket-content')?.dataset.ticketMode === 'sale') {
        showDevKitchenSimulation();
        return;
      }
      devKitchenSimPending = false;
      holdKitchenPreviewComandas = [];
      holdKitchenPreviewNotice = null;
      resetPrintUi(true);
    }
    if (parentDialog) {
      activeDialog = parentDialog;
      parentDialog = null;
      activeDialog.inert = false;
      parentReturnFocus?.focus();
      parentReturnFocus = null;
      return;
    }
    $('pos-main').inert = false;
    returnFocus?.focus();
    returnFocus = null;
    if (closedId === 'presentation-modal') {
      groupNavStack = [];
    }
    if (closedId === 'ticket-modal') {
      window.__posTableHook?.onTicketClosed?.();
    }
  }

  function focusableInDialog() {
    return [...activeDialog.querySelectorAll('button:not(:disabled),input:not(:disabled),select:not(:disabled),textarea:not(:disabled),[href],[tabindex]:not([tabindex="-1"])')].filter(x => x.getClientRects().length > 0);
  }

  document.addEventListener('keydown', e => {
    if ($('pos-supply')?.open) return;
    if (activeDialog) {
      if (e.key === 'Escape') {
        e.preventDefault();
        closeDialog();
        return;
      }
      if (e.key === 'Tab') {
        const nodes = focusableInDialog();
        if (!nodes.length) return;
        const first = nodes[0], last = nodes[nodes.length - 1];
        if (e.shiftKey && document.activeElement === first) {
          e.preventDefault();
          last.focus();
        } else if (!e.shiftKey && document.activeElement === last) {
          e.preventDefault();
          first.focus();
        }
      }
      return;
    }
    if (e.key === '/' && !['INPUT', 'TEXTAREA'].includes(document.activeElement.tagName)) {
      e.preventDefault();
      $('product-search').focus();
    }
  });

  async function submitSale(authorization = null, confirmPhysical = false) {
    if (window.__posTableHook?.validateBeforeConfirm && !window.__posTableHook.validateBeforeConfirm('venta')) return;
    if (window.__posTableHook?.isActive()) {
      if (saleInFlight || !window.__posTableHook.canCharge()) return;
      saleInFlight = true;
      $('pos-error').hidden = true;
      const button = $('charge-button');
      button.disabled = true;
      button.textContent = 'Procesando…';
      try {
        const isCourtesy = isActiveCourtesy(activeOrderSubtotal());
        const receivedVal = !isCourtesy && method === 'Efectivo' ? Number($('received-amount').value || 0) : 0;
        const ok = await window.__posTableHook.submitCharge({
          formaPago: isCourtesy ? 'Cortesia' : method,
          tipoTarjeta: '',
          comprobanteSolicitado: isCourtesy ? 'Ticket' : (receiptRule.modalidad === 'Manual' ? $('manual-receipt-type').value : ''),
          recibido: receivedVal,
          cliente: $('customer-name').value.trim(),
          nit: $('customer-nit').value.trim().toUpperCase() || 'CF',
          nota: orderNote,
          descuentoToken: appliedDiscount?.token || null,
          motivoIncidencia: authorization?.motivo || ''
        });
        if (ok) {
          resetAutomaticPayment();
          appliedDiscount = window.__posTableHook?.getStoredDiscount?.() || null;
          $('received-amount').value = '';
          $('customer-name').value = '';
          $('customer-nit').value = '';
          $('nit-match').textContent = '';
          if (activeDialog?.id === 'payment-modal') closeDialog();
        }
      } catch (error) {
        if (error?.code === 'CONFIRMACION_FISICA_REQUERIDA' || error?.code === 'AUTORIZACION_RECHAZADA') {
          $('missing-list').innerHTML = (error.faltantes || []).map(x => x.excluido
            ? `<div><strong>${esc(x.producto)}</strong><span>Insumo excluido: ${esc(x.insumo)} · no se descuenta ${Number(x.requerido).toLocaleString('es-GT')} ${esc(x.unidad)}</span></div>`
            : `<div><strong>${esc(x.producto)}</strong><span>${esc(x.insumo)} · requerido ${Number(x.requerido).toLocaleString('es-GT')} · disponible ${Number(x.disponible).toLocaleString('es-GT')}</span></div>`
          ).join('');
          $('auth-description').textContent = error.message;
          document.querySelectorAll('#auth-modal .pos-reason-chip').forEach(c => c.classList.remove('is-picked'));
          openDialog('auth-modal', 'auth-reason');
          button.disabled = false;
          button.textContent = isActiveCourtesy(activeOrderSubtotal()) ? 'Confirmar cortesía' : 'Confirmar pago';
          return;
        }
        $('pos-error').textContent = error.message || 'No se pudo cobrar la cuenta.';
        $('pos-error').hidden = false;
        toast($('pos-error').textContent);
      } finally {
        saleInFlight = false;
        button.textContent = isActiveCourtesy(activeOrderSubtotal()) ? 'Confirmar cortesía' : 'Confirmar pago';
        updateModalChange();
      }
      return;
    }
    if (!cart.length || saleInFlight) return;
    saleInFlight = true;
    $('pos-error').hidden = true;
    const button = $('charge-button');
    button.disabled = true;
    button.textContent = 'Procesando…';

    const isCourtesy = isActiveCourtesy(subtotalTotal());
    const receivedVal = !isCourtesy && method === 'Efectivo' ? Number($('received-amount').value || 0) : 0;

    const payload = frozenPayload || {
      operacionId: pendingOperation || (pendingOperation = crypto.randomUUID()),
      formaPago: isCourtesy ? 'Cortesia' : method,
      tipoTarjeta: '',
      modalidadConsumo: window.__posTableHook?.getDirectSaleMode?.() || 'ParaLlevar',
      origenPedido: window.__posTableHook?.getOrderOrigin?.() || null,
      comprobanteSolicitado: isCourtesy ? 'Ticket' : (receiptRule.modalidad === 'Manual' ? $('manual-receipt-type').value : ''),
      recibido: receivedVal,
      cliente: $('customer-name').value.trim(),
      nit: $('customer-nit').value.trim().toUpperCase() || 'CF',
      nota: orderNote,
      items: cart.map(({ productoEnCarrito, ...line }) => line.complementoId ? { ...line, insumosExcluidos: [] } : line),
      confirmacionFisica: confirmPhysical,
      motivoIncidencia: authorization?.motivo || '',
      autorizacion: authorization ? { usuario: authorization.usuario, password: authorization.password, motivo: authorization.motivo } : null,
      descuentoToken: appliedDiscount?.token || null
    };

    frozenPayload = payload;
    persistPendingSale();
    let confirmedSale = null;
    try {
      const response = await fetch('/pos/ventas', {
        method: 'POST',
        headers: {
          'Content-Type': 'application/json',
          'RequestVerificationToken': token
        },
        body: JSON.stringify(payload),
        signal: AbortSignal.timeout(45_000)
      });
      const result = await response.json().catch(() => null);

      if (result?.code === 'CONFIRMACION_FISICA_REQUERIDA' || result?.code === 'AUTORIZACION_RECHAZADA') {
        frozenPayload = null;
        persistPendingSale();
        $('missing-list').innerHTML = (result.faltantes || []).map(x => x.excluido
          ? `<div><strong>${esc(x.producto)}</strong><span>Insumo excluido: ${esc(x.insumo)} · no se descuenta ${Number(x.requerido).toLocaleString('es-GT')} ${esc(x.unidad)}</span></div>`
          : `<div><strong>${esc(x.producto)}</strong><span>${esc(x.insumo)} · requerido ${Number(x.requerido).toLocaleString('es-GT')} · disponible ${Number(x.disponible).toLocaleString('es-GT')}</span></div>`
        ).join('');
        $('auth-description').textContent = result.message;
        document.querySelectorAll('#auth-modal .pos-reason-chip').forEach(c => c.classList.remove('is-picked'));
        openDialog('auth-modal', 'auth-reason');
        button.disabled = false;
        button.textContent = 'Confirmar pago';
        return;
      }

      if (!response.ok) {
        const retryable = result?.code === 'REINTENTAR_VENTA' || response.status === 408 || response.status >= 500;
        if (!retryable) { frozenPayload = null; pendingOperation = null; persistPendingSale(); }
        throw new Error(result?.message || `El servidor no pudo confirmar la venta (HTTP ${response.status}).`);
      }
      if (!result?.data || !Array.isArray(result.data.items)) {
        throw new Error('El servidor no devolvió la confirmación de la venta. Conservé el pedido para verificarlo de forma segura.');
      }

      confirmedSale = result.data;
      resetAutomaticPayment();
      $('pos-error').hidden = true;
      frozenPayload = null;
      persistPendingSale();
      cart = [];
      appliedDiscount = null;
      orderNote = '';
      $('received-amount').value = '';
      $('customer-name').value = '';
      $('customer-nit').value = '';
      $('nit-match').textContent = '';
      pendingOperation = null;
      closeDialog(); // close payment modal
      renderCart();
      window.__posTableHook?.onDirectSaleCompleted?.();
      // El reinicio de mesas limpia el ticket y las comandas de la orden anterior.
      lastTicket = {
        ...result.data,
        datosFel: result.datosFel,
        modalidadLabel: result.data.modalidadPedido || 'Pedido para llevar'
      };
      const automaticKitchenComandas = Array.isArray(result.comandaImpresion?.comandasNavegador) && result.comandaImpresion.comandasNavegador.length
        ? result.comandaImpresion.comandasNavegador
        : (result.comandaImpresion?.comanda ? [result.comandaImpresion.comanda] : []);
      lastKitchenComandas = Array.isArray(result.comandasReimpresion) && result.comandasReimpresion.length
        ? result.comandasReimpresion
        : automaticKitchenComandas;
      lastKitchenComanda = lastKitchenComandas[0] || null;
      devKitchenSimComandas = posSettings.esDesarrollo && Array.isArray(result.comandasSimulacion) && result.comandasSimulacion.length
        ? result.comandasSimulacion
        : [];
      devKitchenSimPending = devKitchenSimComandas.length > 0;
      showTicket(lastTicket);
      // The sale and ticket are confirmed. Refresh derived catalog data without
      // keeping the cashier in the payment flow if this secondary request stalls.
      void refreshContext().catch(() => toast('Venta guardada; no se pudo actualizar el catálogo.'));
      if (result.comandaImpresion?.impresa) toast(result.comandaImpresion.mensaje || `Comanda enviada a ${result.comandaImpresion.impresora}.`);
      else if (result.comandaImpresion && !result.comandaImpresion.usarNavegador && result.comandaImpresion.mensaje) toast(result.comandaImpresion.mensaje);
      toast(lastTicket.esCortesia
        ? 'Cortesía (100% descuento) registrada exitosamente.'
        : (lastTicket.estadoComprobante === 'PendienteFEL' ? 'Venta registrada; FEL pendiente de certificación.' : 'Venta registrada exitosamente.'));
      printConfirmedSale(lastTicket);
      if (!result.data.repetida && result.comandaImpresion?.usarNavegador && terminal.kitchen && automaticKitchenComandas.length) {
        try { window.sistemiSunmi.kitchen(terminal.kitchen, automaticKitchenComandas); }
        catch { toast('Venta guardada. Revisa la comanda de cocina antes de reimprimir.'); }
      }
    } catch (error) {
      if (confirmedSale) {
        console.error('Error al presentar el comprobante de la venta', confirmedSale.numero, error);
        toast('Venta #' + confirmedSale.numero + ' registrada. Reimprime el ticket desde Ventas sin volver a cobrar.');
        return;
      }
      $('pos-error').textContent = error.name === 'TimeoutError'
        ? 'El servidor tardó demasiado en confirmar. Conservé el mismo identificador de operación; reintenta este cobro para comprobar el resultado sin duplicarlo.'
        : (error instanceof TypeError
          ? 'Se perdió la conexión con el servidor. Conservé el pedido y el mismo identificador para que puedas reintentar sin duplicar la venta.'
          : (error.message || 'No se pudo procesar la venta. Revisa los datos e inténtalo de nuevo.'));
      $('pos-error').hidden = false;
      button.disabled = false;
      button.textContent = isActiveCourtesy(subtotalTotal()) ? 'Confirmar cortesía' : 'Confirmar pago';
      toast($('pos-error').textContent);
    } finally { saleInFlight = false; button.textContent = isActiveCourtesy(activeOrderSubtotal()) ? 'Confirmar cortesía' : 'Confirmar pago'; updateModalChange(); }
  }

  $('charge-button').addEventListener('click', () => submitSale());

  $('confirm-auth').addEventListener('click', () => {
    const motivo = $('auth-reason').value.trim();
    if (!motivo) { toast('Indica el motivo de la excepción.'); return; }
    closeDialog();
    submitSale({ motivo }, true);
  });

  document.querySelectorAll('[data-close-auth]').forEach(b => b.addEventListener('click', closeDialog));

  if (window.BroadcastChannel) {
    const menuChanges = new BroadcastChannel('sistemi-menu-pos');
    menuChanges.onmessage = event => {
      if (event.data === context.sucursalId) refreshContext().catch(() => toast('No se pudo actualizar el menú. Se reintentará automáticamente.'));
    };
  }

  async function refreshContext() {
    const response = await fetch('/pos/contexto', { cache: 'no-store' });
    if (!response.ok) throw Error('No se pudo actualizar el catálogo.');
    const data = await response.json();
    if (data.data) {
      context = data.data;
      posSettings.permitirVentaSinExistencias = Boolean(context.permitirVentaSinExistencias);
      window.dispatchEvent(new CustomEvent('pos:branch-settings-changed', { detail: { permitirVentaSinExistencias: posSettings.permitirVentaSinExistencias } }));
      lastInventoryVersion = context.inventarioVersion || lastInventoryVersion;
      lastAutoRefreshAt = Date.now();
      renderAll();
      if (detailedProductId && activeDialog?.id === 'product-details-modal') {
        const refreshed = currentProducts().find(x => x.id === detailedProductId);
        if (refreshed) renderProductDetailsBody(refreshed);
      }
      if (activeDialog?.id === 'presentation-modal' && groupNavStack.length > 0) {
        renderGroupBrowserModal(false);
      }
    }
  }

  const terminal = window.sistemiSunmi?.settings(context.sucursalId) || {};
  const posSettings = JSON.parse(document.getElementById('pos-settings-data')?.textContent || '{}');
  let lastKitchenComanda = null;
  let lastKitchenComandas = [];
  let devKitchenSimComandas = [];
  let devKitchenSimPending = false;
  let holdKitchenPreviewComandas = [];
  let holdKitchenPreviewNotice = null;
  let ticketHtmlBackup = '';
  const printState = {
    inFlight: false,
    seq: 0,
    cleanupTimer: null,
    copyCount: 0
  };

  function setTicketPrintStatus(message, tone = 'info') {
    const box = $('ticket-print-status');
    if (!box) return;
    if (!message) {
      box.hidden = true;
      box.textContent = '';
      box.classList.remove('is-error', 'is-ok', 'is-info');
      return;
    }
    box.classList.remove('is-error', 'is-ok', 'is-info');
    box.classList.add(tone === 'error' ? 'is-error' : tone === 'ok' ? 'is-ok' : 'is-info');
    box.textContent = message;
    box.hidden = false;
  }

  function resetPrintUi(clearStatus = false) {
    printState.seq++;
    // Cerrar el ticket invalida su interfaz, pero el envío a la impresora continúa.
    if (printState.cleanupTimer) {
      clearTimeout(printState.cleanupTimer);
      printState.cleanupTimer = null;
    }
    printState.inFlight = false;
    const printBtn = $('print-ticket');
    if (printBtn) {
      printBtn.disabled = false;
      printBtn.textContent = printBtn.dataset.baseLabel || (lastTicket?.tipoComprobante === 'FEL' ? 'Imprimir constancia FEL' : 'Imprimir comprobante');
    }
    const kitchenBtn = $('print-kitchen-comanda');
    if (kitchenBtn) {
      kitchenBtn.disabled = false;
      kitchenBtn.textContent = 'Imprimir comanda';
    }
    if (clearStatus) setTicketPrintStatus('');
  }

  function nextPaintFrames() {
    return new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
  }

  async function runBrowserPrintCycle(mySeq) {
    window.__posTouchUi?.hideKeypad?.();
    if (document.activeElement instanceof HTMLElement && ['INPUT', 'TEXTAREA', 'SELECT'].includes(document.activeElement.tagName)) {
      document.activeElement.blur();
    }
    await nextPaintFrames();
    if (mySeq !== printState.seq) return false;

    await window.printPosTicket($('ticket-modal'));
    return mySeq === printState.seq;
  }

  function kitchenComandaTicketHtml(list, noticeOption = false) {
    const notice = noticeOption === true
      ? {
        badge: 'SIMULACIÓN EN DESARROLLO · COMANDA DE COCINA',
        body: '<strong>Aclaración:</strong> Este ticket corresponde a la <strong>comanda que debe salir impresa en cocina, NO en el POS</strong>. Se muestra aquí únicamente en entorno de desarrollo después del comprobante/factura para validar el orden del flujo (1.º Cobro → 2.º Comanda a cocina).',
        subnote: '',
        footerNote: 'En producción esta comanda sale únicamente en cocina (impresora o pantalla), no en caja POS.'
      }
      : (noticeOption && typeof noticeOption === 'object' ? noticeOption : null);
    const noticeHtml = notice ? `
      <div class="ticket-dev-kitchen-notice">
        <span class="ticket-dev-kitchen-badge">${esc(notice.badge)}</span><br/>
        ${notice.body}
        ${notice.subnote ? `<div class="ticket-dev-kitchen-sub">${esc(notice.subnote)}</div>` : ''}
      </div>` : '';
    return noticeHtml + list.map(c => {
      const areaNombre = c.areaNombre || 'Cocina';
      const areaTitle = areaNombre.toLowerCase() !== 'cocina'
        ? `COMANDA · ${esc(areaNombre.toUpperCase())}`
        : `COMANDA DE COCINA #${esc(c.numero)}`;
      const originLabel = c.modalidadPedido || (c.mesaCodigo
        ? `Mesa ${c.mesaCodigo}${c.mesaNombre && c.mesaNombre.toUpperCase() !== c.mesaCodigo.toUpperCase() ? ` · ${c.mesaNombre}` : ''}`
        : (lastTicket?.mesaLabel ? `Mesa ${lastTicket.mesaLabel}` : 'Pedido para llevar'));
      const fechaFmt = c.creadoAt ? new Date(c.creadoAt).toLocaleString('es-GT', { timeZone: 'America/Guatemala' }) : new Date().toLocaleString('es-GT');
      return `<div class="ticket-kitchen-sheet">
        <header class="ticket-kitchen-head">
          <h2 id="ticket-title">${areaTitle}</h2>
          <p>${esc(c.sucursal || context.sucursal)} · Pedido #${esc(c.numero)}</p>
          <span class="ticket-kitchen-origin">${modalidadBadge(originLabel)}</span>
        </header>
        <div class="ticket-meta">
          <span>Fecha</span><strong>${esc(fechaFmt)}</strong>
          <span>Cajero</span><strong>${esc(c.cajero || context.username || '')}</strong>
          ${c.cliente ? `<span>Cliente</span><strong>${esc(c.cliente)}</strong>` : ''}
        </div>
        ${c.nota ? `<div class="ticket-kitchen-note"><strong>NOTA:</strong> ${esc(c.nota)}</div>` : ''}
        <div class="ticket-dash"></div>
        <div class="ticket-kitchen-items">${(c.items || []).map(i => `<div class="ticket-kitchen-item">
          <div class="ticket-kitchen-item-title">${esc(i.cantidad)}× ${esc(i.nombre)}</div>
          ${i.observaciones ? `<div class="ticket-kitchen-item-obs">Obs: ${esc(i.observaciones)}</div>` : ''}
          ${(i.ingredientes || []).filter(x => x.excluido).map(x => `<div class="ticket-kitchen-item-excl">** SIN ${esc(x.nombre)} **</div>`).join('')}
        </div>`).join('')}</div>
        <div class="ticket-dash"></div>
        <footer>${esc(areaNombre)}${notice?.footerNote ? `<br/>${esc(notice.footerNote)}` : ''}</footer>
      </div>`;
    }).join('');
  }

  function applyTicketActionButtons(mode) {
    const backBtn = $('back-to-sale-ticket');
    const secondaryBtn = $('close-ticket-secondary');
    const kitchenBtn = $('print-kitchen-comanda');
    const pdfBtn = $('download-ticket-pdf');
    const printBtn = $('print-ticket');
    const finalSecondaryLabel = window.__posTableHook?.resumePending?.() ? 'Retomar pedido' : 'Nueva venta';

    if (mode === 'kitchen-hold-preview') {
      if (backBtn) backBtn.hidden = true;
      if (secondaryBtn) secondaryBtn.textContent = 'Continuar';
      if (kitchenBtn) {
        kitchenBtn.hidden = false;
        kitchenBtn.disabled = false;
        kitchenBtn.textContent = 'Imprimir prueba de comanda';
      }
      if (pdfBtn) pdfBtn.hidden = true;
      if (printBtn) printBtn.hidden = true;
      return;
    }

    if (mode === 'kitchen-sim') {
      if (backBtn) backBtn.hidden = false;
      if (secondaryBtn) secondaryBtn.textContent = finalSecondaryLabel;
      if (kitchenBtn) {
        kitchenBtn.hidden = false;
        kitchenBtn.disabled = false;
        kitchenBtn.textContent = 'Simular impresión de comanda';
      }
      if (pdfBtn) pdfBtn.hidden = true;
      if (printBtn) printBtn.hidden = true;
      return;
    }

    if (backBtn) backBtn.hidden = true;
    if (pdfBtn) pdfBtn.hidden = false;
    if (printBtn) printBtn.hidden = false;
    if (devKitchenSimPending && devKitchenSimComandas.length > 0) {
      if (secondaryBtn) secondaryBtn.textContent = 'Continuar → Comanda de cocina';
      if (kitchenBtn) kitchenBtn.hidden = true;
    } else {
      if (secondaryBtn) secondaryBtn.textContent = finalSecondaryLabel;
      if (kitchenBtn) {
        const hasSimToRevisit = posSettings.esDesarrollo && devKitchenSimComandas.length > 0;
        kitchenBtn.hidden = !lastKitchenComanda && !hasSimToRevisit;
        kitchenBtn.disabled = false;
        kitchenBtn.textContent = hasSimToRevisit ? 'Ver comanda simulada (cocina)' : 'Imprimir comanda';
      }
    }
  }

  function showHoldKitchenPreview(list, opts = {}) {
    if (!Array.isArray(list) || !list.length) return;
    devKitchenSimPending = false;
    holdKitchenPreviewComandas = list;
    const subnote = opts.onlyDirect
      ? 'Nota: los productos de esta cuenta son de entrega directa; se muestran aquí solo como vista previa de prueba del ticket de cocina.'
      : (opts.directSkippedCount > 0
        ? `Se omitieron ${opts.directSkippedCount} producto(s) de entrega directa que no pasan a cocina.`
        : '');
    holdKitchenPreviewNotice = {
      badge: 'PRUEBA EN POS · TICKET DE COCINA',
      body: '<strong>Comentario de prueba:</strong> Como es para prueba, se muestra aquí en el POS el <strong>ticket que se tiene que mostrar en cocina</strong> (en operación normal sale en cocina, no en el POS). La cuenta quedó abierta.',
      subnote,
      footerNote: 'Comentario: como es para prueba se muestra en el POS · Este ticket es el que se tiene que mostrar en cocina.'
    };
    resetPrintUi(false);
    const content = $('ticket-content');
    content.dataset.ticketMode = 'kitchen-hold-preview';
    content.classList.remove('is-fel', 'is-unpaid');
    content.classList.add('is-kitchen-sim');
    content.innerHTML = kitchenComandaTicketHtml(holdKitchenPreviewComandas, holdKitchenPreviewNotice);
    applyTicketActionButtons('kitchen-hold-preview');
    setTicketPrintStatus('Modo prueba: este ticket es el que se tiene que mostrar en cocina. La cuenta quedó abierta sin cobrar.', 'info');
    if (activeDialog?.id !== 'ticket-modal') {
      openDialog('ticket-modal', 'close-ticket-secondary');
    } else {
      $('ticket-modal').querySelector('.ticket-modal')?.scrollTo?.(0, 0);
      $('close-ticket-secondary')?.focus();
    }
  }

  function showDevKitchenSimulation() {
    if (!devKitchenSimComandas.length) return;
    devKitchenSimPending = false;
    resetPrintUi(false);
    const content = $('ticket-content');
    content.dataset.ticketMode = 'kitchen-sim';
    content.classList.remove('is-fel', 'is-unpaid');
    content.classList.add('is-kitchen-sim');
    content.innerHTML = kitchenComandaTicketHtml(devKitchenSimComandas, true);
    applyTicketActionButtons('kitchen-sim');
    setTicketPrintStatus('Paso 2/2 (Desarrollo): simulación del ticket de comanda de cocina. En producción sale en cocina, no en el POS.', 'info');
    if (activeDialog?.id !== 'ticket-modal') {
      openDialog('ticket-modal', 'close-ticket-secondary');
    } else {
      $('ticket-modal').querySelector('.ticket-modal')?.scrollTo?.(0, 0);
      $('close-ticket-secondary')?.focus();
    }
  }

  function showTicket(sale) {
    resetPrintUi(true);
    printState.copyCount = 0;
    const logo = `<img class="ticket-logo" src="${esc(context.logoUrl || '/img/sistemi-restaurante-logo.png')}" alt="Logo de ${esc(context.sucursal)}" onerror="this.onerror=null;this.src='/img/sistemi-restaurante-logo.png'"/>`;
    const fel = sale.tipoComprobante === 'FEL';
    const isCourtesy = Boolean(sale.esCortesia);
    const hasDiscount = Number(sale.descuentoPorcentaje || 0) > 0;
    const subtotalAmount = Number(sale.subtotal || 0) > 0 ? Number(sale.subtotal) : (Number(sale.total || 0) + Number(sale.descuentoMonto || 0));
    const paymentDisplay = sale.formaPago === 'Cortesia' ? 'Cortesía' : sale.formaPago;
    const issuer = sale.datosFel || {};
    const issuerName = issuer.razonSocial || issuer.nombreComercial || context.sucursal;
    const content = $('ticket-content');
    content.dataset.ticketMode = 'sale';
    content.classList.remove('is-unpaid', 'is-kitchen-sim');
    content.classList.toggle('is-fel', fel);
    content.innerHTML = `
      <header>
        ${logo}
        <h2 id="ticket-title">${esc(fel ? issuerName : context.sucursal)}</h2>
        <p>${fel ? 'FEL pendiente · Pendiente integrar INFILE' : 'Comprobante de venta'}</p>
      </header>
      <div class="ticket-dash"></div>
      ${fel ? '<div class="ticket-section-label">Datos de la venta y facturación</div>' : ''}
      <div class="ticket-meta">
        <span>${fel ? 'Venta interna' : 'Ticket'}</span><strong>#${sale.numero}</strong>
        <span>Fecha</span><strong>${esc(sale.fechaComprobante)}</strong>
        ${sale.mesaLabel ? `<span>Mesa</span><strong>${modalidadBadge('Mesa ' + sale.mesaLabel)}</strong>` : sale.modalidadLabel || sale.modalidadPedido ? `<span>Modalidad</span><strong>${modalidadBadge(sale.modalidadLabel || sale.modalidadPedido)}</strong>` : ''}
        <span>Cajero</span><strong>${esc(context.username || '')}</strong>
        ${fel ? `<span>Emisor NIT</span><strong>${esc(issuer.nit || 'Pendiente de configurar')}</strong>
          <span>Nombre comercial</span><strong>${esc(issuer.nombreComercial || context.sucursal)}</strong>
          <span>Dirección emisor</span><strong>${esc(issuer.direccion || 'Pendiente de configurar')}</strong>
          <span>Establecimiento</span><strong>${esc(issuer.establecimiento || 'Pendiente de configurar')}</strong>
          <span>Régimen</span><strong>${esc(issuer.regimen || 'Pendiente de configurar')}</strong>
          <span>NIT receptor</span><strong>${esc(sale.nit || 'CF')}</strong>
          <span>Nombre receptor</span><strong>${esc(sale.cliente || 'Consumidor final')}</strong>`
        : sale.cliente ? `<span>Cliente</span><strong>${esc(sale.cliente)}</strong>` : ''}
      </div>
      ${fel ? '<div class="ticket-section-label">Detalle de productos</div>' : ''}
      <table>
        <thead>
          <tr><th>Producto</th><th>Cant.</th><th>Precio</th><th>Importe</th></tr>
        </thead>
        <tbody>
          ${sale.items.map(i => `<tr><td>${esc(i.producto)}${i.complementoNombre ? `<br><small>Complemento: ${esc(i.complementoNombre)}</small>` : ''}</td><td>${i.cantidad}</td><td>${money(i.precioUnitario)}</td><td>${money(i.subtotal)}</td></tr>`).join('')}
        </tbody>
      </table>
      ${hasDiscount ? `<div class="ticket-discount-summary">
        <div><span>Subtotal</span><strong>${money(subtotalAmount)}</strong></div>
        <div><span>${isCourtesy ? 'Cortesía (100%)' : `Descuento (${Number(sale.descuentoPorcentaje).toLocaleString('es-GT', { maximumFractionDigits: 2 })}%)`}</span><strong>-${money(sale.descuentoMonto)}</strong></div>
        ${sale.descuentoCodigo ? `<div><span>Código</span><strong>${esc(sale.descuentoCodigo)}</strong></div>` : ''}
        ${sale.descuentoAutorizadoPor ? `<div><span>Autorizó</span><strong>${esc(sale.descuentoAutorizadoPor)}</strong></div>` : ''}
      </div>` : ''}
      <div class="ticket-total"><span>Total</span><strong>${money(sale.total)}</strong></div>
      ${fel ? `<div class="ticket-section-label">Estado de certificación</div><div class="ticket-meta"><span>Moneda</span><strong>GTQ</strong><span>Serie y número FEL</span><strong>Pendiente de certificación</strong><span>Autorización FEL</span><strong>Pendiente de INFILE</strong></div>` : ''}
      <div class="ticket-payment">
        <span>Forma de pago</span><strong>${esc(paymentDisplay)}</strong>
        ${sale.formaPago === 'Efectivo' ? `<span>Recibido</span><strong>${money(sale.recibido)}</strong><span>Vuelto</span><strong>${money(sale.cambio)}</strong>` : ''}
      </div>
      <div class="ticket-dash"></div>
      <footer>Gracias por tu compra<br/>¡Vuelve pronto!</footer>
    `;
    const baseLabel = sale.esCortesia ? 'Imprimir comprobante' : (fel ? 'Reimprimir constancia FEL' : 'Reimprimir comprobante');
    $('print-ticket').dataset.baseLabel = baseLabel;
    $('print-ticket').textContent = baseLabel;
    ticketHtmlBackup = content.innerHTML;
    applyTicketActionButtons('sale');
    if (devKitchenSimPending && devKitchenSimComandas.length > 0) {
      setTicketPrintStatus('Paso 1/2: Comprobante de venta (POS). Al continuar o cerrar verás la simulación de comanda de cocina.', 'info');
    }
    openDialog('ticket-modal', 'close-ticket');
  }

  $('back-to-sale-ticket')?.addEventListener('click', () => {
    if (!lastTicket || !ticketHtmlBackup) return;
    const content = $('ticket-content');
    content.dataset.ticketMode = 'sale';
    content.classList.remove('is-kitchen-sim', 'is-unpaid');
    content.classList.toggle('is-fel', lastTicket.tipoComprobante === 'FEL');
    content.innerHTML = ticketHtmlBackup;
    applyTicketActionButtons('sale');
    setTicketPrintStatus('');
  });
  $('close-ticket').addEventListener('click', closeDialog);
  $('close-ticket-secondary').addEventListener('click', () => {
    if (devKitchenSimPending && devKitchenSimComandas.length > 0 && $('ticket-content')?.dataset.ticketMode === 'sale') {
      showDevKitchenSimulation();
      return;
    }
    window.__posTableHook?.onTicketNewOrderClick?.();
    closeDialog();
  });
  async function printKitchenTickets(list, noticeOption = false) {
    if (!list.length || printState.inFlight) return;
    const isSim = Boolean(noticeOption);
    if (!isSim && terminal.kitchen) {
      try { window.sistemiSunmi.kitchen(terminal.kitchen, list); }
      catch { toast('No se pudo enviar la comanda a la impresora de cocina.'); }
      return;
    }
    const modal = $('ticket-modal');
    const content = $('ticket-content');
    const previousHtml = content.innerHTML;
    const previousMode = content.dataset.ticketMode || 'sale';
    const wasHidden = modal.hidden;
    const wasFel = content.classList.contains('is-fel');
    const wasUnpaid = content.classList.contains('is-unpaid');
    const wasKitchenSim = content.classList.contains('is-kitchen-sim');
    const mySeq = ++printState.seq;
    printState.inFlight = true;
    const kitchenBtn = $('print-kitchen-comanda');
    const prevBtnText = kitchenBtn?.textContent || 'Imprimir comanda';
    if (kitchenBtn) { kitchenBtn.disabled = true; kitchenBtn.textContent = 'Imprimiendo…'; }
    content.dataset.ticketMode = isSim
      ? (previousMode === 'kitchen-hold-preview' ? 'kitchen-hold-preview' : 'kitchen-sim')
      : 'kitchen';
    content.classList.remove('is-fel', 'is-unpaid');
    content.classList.add('is-kitchen-sim');
    content.innerHTML = kitchenComandaTicketHtml(list, noticeOption);
    modal.hidden = false;
    try {
      await runBrowserPrintCycle(mySeq);
    } catch (error) {
      toast(error.message || 'No se pudo imprimir la comanda.');
    } finally {
      if (mySeq === printState.seq) {
        modal.hidden = wasHidden;
        content.innerHTML = previousHtml;
        content.dataset.ticketMode = previousMode;
        content.classList.toggle('is-fel', wasFel);
        content.classList.toggle('is-unpaid', wasUnpaid);
        content.classList.toggle('is-kitchen-sim', wasKitchenSim);
        printState.inFlight = false;
        if (kitchenBtn) { kitchenBtn.disabled = false; kitchenBtn.textContent = prevBtnText; }
      }
    }
  }
  $('print-kitchen-comanda')?.addEventListener('click', () => {
    const mode = $('ticket-content')?.dataset.ticketMode || 'sale';
    if (mode === 'kitchen-hold-preview' && holdKitchenPreviewComandas.length) {
      void printKitchenTickets(holdKitchenPreviewComandas, holdKitchenPreviewNotice || true);
      return;
    }
    if (mode === 'kitchen-sim' && devKitchenSimComandas.length) {
      void printKitchenTickets(devKitchenSimComandas, true);
      return;
    }
    if (posSettings.esDesarrollo && devKitchenSimComandas.length) {
      showDevKitchenSimulation();
      return;
    }
    void printKitchenTickets(lastKitchenComandas.length ? lastKitchenComandas : (lastKitchenComanda ? [lastKitchenComanda] : []), false);
  });
  // Cuenta abierta impresa como «NO PAGADO»: reutiliza el ticket y los canales de impresión de la venta,
  // pero no registra venta, no cierra la cuenta y no toca inventario.
  function unpaidTicketHtml(doc) {
    const logo = `<img class="ticket-logo" src="${esc(context.logoUrl || '/img/sistemi-restaurante-logo.png')}" alt="Logo de ${esc(context.sucursal)}" onerror="this.onerror=null;this.src='/img/sistemi-restaurante-logo.png'"/>`;
    const hasDiscount = Number(doc.descuentoMonto || 0) > 0;
    return `
      <header>
        ${logo}
        <h2 id="ticket-title">${esc(context.sucursal)}</h2>
        <p>Precuenta · Cuenta no pagada</p>
      </header>
      <div class="ticket-unpaid">*** NO PAGADO ***</div>
      <div class="ticket-dash"></div>
      <div class="ticket-section-label">Datos de la cuenta</div>
      <div class="ticket-meta">
        <span>Cuenta</span><strong>#${esc(doc.numero)}</strong>
        <span>Fecha</span><strong>${esc(doc.fechaComprobante)}</strong>
        ${doc.mesaLabel ? `<span>Mesa</span><strong>${modalidadBadge('Mesa ' + doc.mesaLabel)}</strong>` : doc.modalidadLabel ? `<span>Modalidad</span><strong>${modalidadBadge(doc.modalidadLabel)}</strong>` : ''}
        <span>Cajero</span><strong>${esc(context.username || '')}</strong>
        ${doc.cliente ? `<span>Cliente</span><strong>${esc(doc.cliente)}</strong>` : ''}
      </div>
      <div class="ticket-section-label">Detalle de consumo</div>
      <table>
        <thead><tr><th>Producto</th><th>Cant.</th><th>Precio</th><th>Importe</th></tr></thead>
        <tbody>${doc.items.map(i => `<tr><td>${esc(i.producto)}${i.complementoNombre ? `<br><small>Complemento: ${esc(i.complementoNombre)}</small>` : ''}</td><td>${i.cantidad}</td><td>${money(i.precioUnitario)}</td><td>${money(i.subtotal)}</td></tr>`).join('')}</tbody>
      </table>
      ${hasDiscount ? `<div class="ticket-discount-summary">
        <div><span>Subtotal</span><strong>${money(doc.subtotal)}</strong></div>
        <div><span>${doc.esCortesia ? 'Cortesía (100%)' : `Descuento (${Number(doc.descuentoPorcentaje).toLocaleString('es-GT', { maximumFractionDigits: 2 })}%)`}</span><strong>-${money(doc.descuentoMonto)}</strong></div>
      </div>` : ''}
      <div class="ticket-total"><span>Total pendiente</span><strong>${money(doc.total)}</strong></div>
      <div class="ticket-unpaid">*** NO PAGADO ***</div>
      <footer>Este documento es una precuenta informativa.<br/>No es un comprobante de pago.</footer>`;
  }

  async function printUnpaidTicket(doc) {
    if (printState.inFlight) throw new Error('Hay una impresión en curso. Espera a que termine.');
    if (terminal.sales) {
      try { window.sistemiSunmi.ticket(doc, context, terminal.sales); }
      catch { throw new Error('No se pudo enviar la cuenta a la impresora de caja. Revísala e inténtalo de nuevo.'); }
      toast('Cuenta enviada a la impresora de caja (NO PAGADO).');
      return;
    }
    const modo = posSettings.impresoraVentasModo || 'Navegador';
    const impresora = (posSettings.impresoraVentas || '').trim();
    if (modo !== 'Navegador' && impresora && doc.cuentaId) {
      const controller = new AbortController();
      const timeoutId = setTimeout(() => controller.abort(), 15000);
      try {
        const res = await fetch(`/pos/mesas/cuentas/${encodeURIComponent(doc.cuentaId)}/precuenta/imprimir`, {
          method: 'POST',
          headers: { 'Content-Type': 'application/json', 'RequestVerificationToken': token },
          body: JSON.stringify({ impresora, modo, descuentoPorcentaje: doc.descuentoPorcentaje || 0, descuentoCodigo: doc.descuentoCodigo || '' }),
          signal: controller.signal
        });
        const json = await res.json().catch(() => ({}));
        if (!res.ok) throw new Error(json.message || `No se pudo imprimir en la impresora configurada (${impresora}).`);
        if (!json.usarNavegador) { toast(json.message || `Cuenta enviada a ${impresora} (NO PAGADO).`); return; }
      } catch (err) {
        if (err?.name === 'AbortError') throw new Error(`Tiempo de espera agotado al comunicarse con la impresora (${impresora}).`);
        throw err;
      } finally { clearTimeout(timeoutId); }
    }
    const modal = $('ticket-modal');
    const content = $('ticket-content');
    const previousHtml = content.innerHTML;
    const previousMode = content.dataset.ticketMode || 'sale';
    const wasHidden = modal.hidden;
    const wasFel = content.classList.contains('is-fel');
    const wasUnpaid = content.classList.contains('is-unpaid');
    const wasKitchenSim = content.classList.contains('is-kitchen-sim');
    const mySeq = ++printState.seq;
    printState.inFlight = true;
    content.dataset.ticketMode = 'unpaid';
    content.classList.remove('is-fel', 'is-kitchen-sim');
    content.classList.add('is-unpaid');
    content.innerHTML = unpaidTicketHtml(doc);
    modal.hidden = false;
    try {
      await runBrowserPrintCycle(mySeq);
    } finally {
      if (mySeq === printState.seq) {
        modal.hidden = wasHidden;
        content.innerHTML = previousHtml;
        content.dataset.ticketMode = previousMode;
        content.classList.toggle('is-fel', wasFel);
        content.classList.toggle('is-unpaid', wasUnpaid);
        content.classList.toggle('is-kitchen-sim', wasKitchenSim);
        printState.inFlight = false;
      }
    }
  }
  // Solo los cobros nuevos confirmados por el servidor pasan por este punto.
  // Una respuesta recuperada por idempotencia conserva la reimpresión manual.
  const automaticReceipts = new Set();
  function printConfirmedSale(sale) {
    if (!sale?.id || sale !== lastTicket || sale.noPagado || sale.esCortesia ||
        !(Number(sale.total) > 0)) return;
    if (sale.repetida || automaticReceipts.has(sale.id)) {
      setTicketPrintStatus('Venta ya registrada. Si falta el comprobante, pulsa Reimprimir.', 'info');
      return;
    }
    automaticReceipts.add(sale.id);
    void printTicket().catch(error => {
      console.error('Error al imprimir la venta confirmada', sale.id, error);
      toast('Venta guardada. Puedes reimprimir desde Ventas sin volver a cobrar.');
    });
  }

  async function printTicket() {
    if (printState.inFlight || !lastTicket) return;
    const content = $('ticket-content');
    if (ticketHtmlBackup && content.dataset.ticketMode !== 'sale') {
      content.innerHTML = ticketHtmlBackup;
      content.classList.toggle('is-fel', lastTicket.tipoComprobante === 'FEL');
      content.dataset.ticketMode = 'sale';
    }
    const mySeq = ++printState.seq;
    const printBtn = $('print-ticket');
    printState.inFlight = true;
    if (printBtn) {
      printBtn.disabled = true;
      printBtn.textContent = 'Imprimiendo…';
    }
    setTicketPrintStatus('Enviando comprobante a impresión…', 'info');

    try {
      const salesPrinter = window.sistemiSunmi?.settings(context.sucursalId)?.sales;
      if (salesPrinter) {
        try {
          window.sistemiSunmi.ticket(lastTicket, context, salesPrinter);
          setTicketPrintStatus('Ticket enviado a la impresora de caja. Comprueba la salida del papel.', 'info');
        } catch {
          setTicketPrintStatus('Venta guardada. Revisa la impresora de caja y reimprime sin volver a cobrar.', 'error');
        }
        return;
      }
      const modo = posSettings.impresoraVentasModo || 'Navegador';
      const impresora = (posSettings.impresoraVentas || '').trim();
      if (modo !== 'Navegador' && impresora && lastTicket?.id) {
        const controller = new AbortController();
        const timeoutId = setTimeout(() => controller.abort('timeout'), 15000);
        try {
          const res = await fetch(`/pos/ventas/${encodeURIComponent(lastTicket.id)}/imprimir`, {
            method: 'POST',
            headers: { 'Content-Type': 'application/json', 'RequestVerificationToken': token },
            body: JSON.stringify({ impresora, modo }),
            signal: controller.signal
          });
          if (mySeq !== printState.seq) return;
          const json = await res.json().catch(() => ({}));
          if (mySeq !== printState.seq) return;
          if (!res.ok || json.ok !== true) {
            const errMsg = json.message || `No se pudo imprimir en la impresora configurada (${impresora}).`;
            setTicketPrintStatus(`${errMsg} La venta #${lastTicket.numero} ya está guardada; puedes reintentar sin duplicarla.`, 'error');
            toast(errMsg);
            return;
          }
          if (!json.usarNavegador) {
            printState.copyCount++;
            const okMsg = json.message || `Comprobante enviado a ${impresora}.`;
            const copySuffix = printState.copyCount > 1 ? ` (Copia #${printState.copyCount})` : '';
            setTicketPrintStatus(`${okMsg}${copySuffix} Puedes imprimir otra copia o iniciar una nueva venta.`, 'ok');
            toast(okMsg);
            return;
          }
        } catch (err) {
          if (mySeq !== printState.seq) return;
          const isTimeout = err?.name === 'AbortError';
          const errMsg = isTimeout
            ? `Tiempo de espera agotado al comunicarse con la impresora (${impresora}). Verifica que esté encendida y conectada, e inténtalo de nuevo.`
            : `Error de conexión con el servidor al enviar el comprobante a ${impresora}.`;
          setTicketPrintStatus(`${errMsg} La venta #${lastTicket.numero} ya está registrada; puedes reintentar sin duplicarla.`, 'error');
          toast(errMsg);
          return;
        } finally {
          clearTimeout(timeoutId);
        }
      }

      if (mySeq !== printState.seq) return;
      const completed = await runBrowserPrintCycle(mySeq);
      if (completed && mySeq === printState.seq) {
        printState.copyCount++;
        const copyText = printState.copyCount > 1
          ? `Copia #${printState.copyCount} enviada a impresión.`
          : `Impresión del ticket #${lastTicket.numero} completada.`;
        setTicketPrintStatus(`${copyText} Puedes imprimir otra copia o iniciar una nueva venta.`, 'ok');
      }
    } catch {
      if (mySeq === printState.seq) {
        const errMsg = 'No se pudo completar la ventana de impresión del navegador. Reintenta sin duplicar la venta.';
        setTicketPrintStatus(errMsg, 'error');
        toast(errMsg);
      }
    } finally {
      if (mySeq === printState.seq) {
        printState.inFlight = false;
        if (printBtn) {
          printBtn.disabled = false;
          printBtn.textContent = printBtn.dataset.baseLabel || (lastTicket?.tipoComprobante === 'FEL' ? 'Imprimir constancia FEL' : 'Imprimir comprobante');
        }
      }
    }
  }
  $('print-ticket').addEventListener('click', () => { void printTicket(); });
  $('download-ticket-pdf')?.addEventListener('click', async event => {
    const ticket = lastTicket;
    if (!ticket) return;
    const button = event.currentTarget;
    button.disabled = true;
    try {
      const response = await fetch(`/ventas/${encodeURIComponent(ticket.id)}/ticket.pdf`);
      if (response.status === 202) {
        toast('El PDF se está preparando. Intenta descargarlo en un momento.');
        return;
      }
      if (!response.ok || !response.headers.get('Content-Type')?.startsWith('application/pdf'))
        throw new Error('No se pudo descargar el PDF de esta venta.');
      const url = URL.createObjectURL(await response.blob());
      const link = document.createElement('a');
      link.href = url;
      link.download = `ticket-${ticket.numero}.pdf`;
      link.click();
      setTimeout(() => URL.revokeObjectURL(url), 1000);
    } catch (error) {
      toast(error.message || 'No se pudo descargar el PDF.');
    } finally {
      button.disabled = false;
    }
  });

  $('product-search').addEventListener('input', renderProducts);
  $('product-search').addEventListener('keydown', e => {
    if (e.key !== 'Enter') return;
    const raw = $('product-search').value.trim().toLowerCase();
    if (!raw) return;
    const exact = currentProducts().find(p =>
      (p.codigo && p.codigo.toLowerCase() === raw) ||
      (p.codigoBarras && p.codigoBarras.toLowerCase() === raw)
    );
    if (exact) {
      e.preventDefault();
      if (!ensureOrderMode()) return;
      addProduct(exact.id);
      $('product-search').value = '';
      renderProducts();
      toast(`Agregado: ${exact.nombre}`);
    }
  });
  $('clear-search').addEventListener('click', () => {
    $('product-search').value = '';
    renderProducts();
    $('product-search').focus();
  });

  function showMobileOrder() {
    if (activeDialog) closeDialog();
    $('mobile-order-modal').appendChild($('order-panel'));
    openDialog('mobile-order-modal', 'close-mobile-order');
  }

  $('open-mobile-order').addEventListener('click', showMobileOrder);
  $('close-mobile-order').addEventListener('click', closeDialog);
  $('mobile-order-modal').addEventListener('click', e => {
    if (e.target === $('mobile-order-modal')) closeDialog();
  });

  $('order-panel').querySelector('a[href="#recent-sales"]')?.addEventListener('click', () => {
    if (activeDialog?.id === 'mobile-order-modal') closeDialog();
  });

  matchMedia('(min-width:768px)').addEventListener('change', e => {
    if (e.matches && activeDialog?.id === 'mobile-order-modal') closeDialog();
  });

  const clockDate = new Intl.DateTimeFormat('es-GT', { timeZone: 'America/Guatemala', weekday: 'short', day: '2-digit', month: 'short', year: 'numeric' });
  const clockTime = new Intl.DateTimeFormat('es-GT', { timeZone: 'America/Guatemala', hour: '2-digit', minute: '2-digit', hour12: true });

  function updateClock() {
    const now = new Date();
    for (const [id, formatter] of [['pos-header-date', clockDate], ['pos-header-time', clockTime]]) {
      const node = $(id);
      if (node) {
        node.textContent = formatter.format(now);
        node.dateTime = now.toISOString();
      }
    }
  }

  document.querySelectorAll('[data-close-dialog]').forEach(b => b.addEventListener('click', closeDialog));

  let expectedCash = 0;
  async function cashApi(url, data) { const r = await fetch(url, { method: data ? 'POST' : 'GET', headers: { 'Content-Type': 'application/json', 'RequestVerificationToken': token }, ...(data ? { body: JSON.stringify(data) } : {}) }); if (r.redirected) throw Error('La sesión expiró. Vuelve a ingresar.'); const j = await r.json(); if (!r.ok) throw Error(j.message || 'No se pudo completar la operación.'); return j.data; }
  let readyRequest = 0, readyApplied = 0, knownReady = null;
  const delivering = new Set();
  async function refreshReadyOrders() {
    const request = ++readyRequest;
    try {
      const response = await fetch('/pos/comandas/listas', { cache: 'no-store' });
      if (response.redirected) throw Error('La sesión expiró. Vuelve a ingresar.');
      const result = await response.json(); if (!response.ok) throw Error(result.message || 'No se pudieron cargar las comandas.');
      if (request < readyApplied) return;
      readyApplied = request;
      const categoriesChanged = JSON.stringify(result.categoriasOcultas) !== JSON.stringify(context.categoriasOcultas);
      const inventoryChanged = Boolean(result.inventarioVersion) && result.inventarioVersion !== lastInventoryVersion;
      if ((categoriesChanged || inventoryChanged) && !saleInFlight) {
        await refreshContext().catch(() => { });
      }
      const orders = result.data, ids = new Set(orders.map(x => x.id));
      if (knownReady !== null && orders.some(x => !knownReady.has(x.id))) toast('Hay una comanda lista para entregar.');
      knownReady = ids;
      const counter = $('ready-orders-count'); counter.hidden = false; counter.textContent = String(orders.length); $('open-ready-orders').classList.toggle('has-ready', orders.length > 0);
      $('ready-orders-status').textContent = orders.length ? `${orders.length} comanda(s) listas para entregar` : 'No hay comandas listas para entregar.';
      $('ready-orders-list').innerHTML = orders.map(order => {
        const lines = order.items.map(item => {
          const excluded = (item.receta || []).filter(x => x.excluido).map(x => x.nombre);
          return `<li>${esc(item.cantidad)} × ${esc(item.nombre)}${item.estadoCombo ? ` <strong>· Combo: ${esc(item.estadoCombo)}</strong>` : ""}${excluded.length ? ` <span class="excluded">· Sin ${excluded.map(esc).join(', ')}</span>` : ''}</li>`;
        }).join('');
        const heading = order.mesaCodigo
          ? `Mesa ${esc(order.mesaCodigo)}${order.mesaNombre ? ` · ${esc(order.mesaNombre)}` : ''} (Envío #${esc(order.numeroEnvio || 1)})`
          : `Pedido #${esc(order.numero)}`;
        const areaBadge = order.areaNombre ? ` · ${esc(order.areaNombre)}` : '';
        const modality = order.modalidadPedido || (order.mesaCodigo ? `Mesa ${order.mesaCodigo}` : 'Pedido para llevar');
        const modalityClass = ['mesa', 'llevar', 'pedidosya'].includes(order.claseModalidad) ? order.claseModalidad : 'llevar';
        return `<article class="pos-ready-card pedido-tipo--${modalityClass}"><header><h3>${heading}</h3><small>Listo para entregar${areaBadge}</small></header>${modalidadBadge(modality)}<p>${new Date(order.creado).toLocaleString('es-GT')}${order.cuentaNumero ? ` · Cuenta #${esc(order.cuentaNumero)}` : ''}${order.cliente ? ` · Cliente: ${esc(order.cliente)}` : ''}</p>${order.nota ? `<p>Nota: ${esc(order.nota)}</p>` : ''}<ul>${lines}</ul><button type="button" class="primary-button" data-deliver-order="${esc(order.id)}" ${delivering.has(order.id) ? 'disabled' : ''}>Confirmar entrega</button></article>`;
      }).join('');
    } catch (error) {
      if (request < readyApplied) return;
      readyApplied = request;
      $('ready-orders-status').textContent = error.message || 'Sin conexión. Se volverá a intentar.';
      $('ready-orders-list').replaceChildren(); $('ready-orders-count').textContent = '?'; $('open-ready-orders').classList.remove('has-ready');
    }
  }
  $('ready-orders-list').addEventListener('click', async event => {
    const button = event.target.closest('[data-deliver-order]'); if (!button) return;
    const id = button.dataset.deliverOrder; if (delivering.has(id)) return;
    delivering.add(id); button.disabled = true; button.textContent = 'Registrando entrega…';
    try {
      const response = await fetch(`/pos/comandas/${encodeURIComponent(id)}/entregar`, { method: 'POST', headers: { 'RequestVerificationToken': token } });
      if (response.redirected) throw Error('La sesión expiró. Vuelve a ingresar.');
      const result = await response.json(); if (!response.ok) throw Error(result.message || 'No se pudo registrar la entrega.');
      toast('Entrega registrada.');
    } catch (error) { toast(error.message || 'No se pudo registrar la entrega.'); }
    finally { delivering.delete(id); await refreshReadyOrders(); }
  });
  if (context.aperturaId) {
    refreshReadyOrders();
    setInterval(refreshReadyOrders, 5000);
    const refreshOnReturn = () => {
      if (document.hidden || saleInFlight || printState.inFlight || Date.now() - lastAutoRefreshAt < 2500) return;
      refreshContext().catch(() => { });
    };
    document.addEventListener('visibilitychange', refreshOnReturn);
    window.addEventListener('focus', refreshOnReturn);
  }
  document.querySelectorAll('[data-operation]').forEach(b => b.addEventListener('click', async e => {
    e.preventDefault(); closeOperations(); const op = b.dataset.operation; try {
      if (op === 'abrir') { if (context.aperturaId) toast('Tu caja ya está abierta.'); else location.assign('/pos'); return; }
      if (op === 'resumen') {
        toast('Los montos de caja permanecen ocultos mientras la caja está abierta. Registra el arqueo en Cerrar turno.');
        return;
      }
      if (op === 'cerrar') { const r = { aperturaId: context.aperturaId }; if (!r.aperturaId) throw Error('No tienes una caja abierta.'); const openingCount=await cashApi(`/pos/caja/apertura/${encodeURIComponent(r.aperturaId)}/denominaciones`); cashDenominations=openingCount.map(({tipo,valor})=>({tipo,valor:Number(valor)})); $('closing-form').reset(); updateClosingPending(); $('closing-error').hidden = true; if ($('closing-result')) $('closing-result').hidden = true; $('closing-summary').innerHTML = ''; $('closing-summary').hidden = true; $('closing-form').hidden = false; $('closing-title').textContent = 'Arqueo y cierre de caja'; resetCashCount(); $('closing-opening-id').value = r.aperturaId; $('closing-person').textContent = context.sucursal + ' · ' + context.username + ' · ' + context.turno; openDialog('closing-modal'); return; }
      if (op === 'entrada') { $('entry-error').hidden = true; openDialog('entry-modal', 'entry-amount'); return; }
      if (op === 'comandas') { openDialog('ready-orders-modal'); await refreshReadyOrders(); return; }
      if (op === 'mesas') { if (window.__posTableHook?.openOverlay) { await window.__posTableHook.openOverlay('browse'); } else { toast('El módulo de mesas no está disponible.'); } return; }
      if (op === 'personalizar') {
        if (window.innerWidth >= 901 && window.__posTouchUi?.enterLayoutEditor) {
          window.__posTouchUi.enterLayoutEditor();
        } else {
          window.__posTouchUi?.openCustomize?.();
        }
        return;
      }
      if (op === 'compras-gastos') {
        $('operation-title').textContent = 'Registrar compra o gasto';
        $('operation-tabs').hidden = false;
        $('operation-history').hidden = false;
        $('operation-history-frame').src = '/caja/documentos';
        openOperationTab('compras');
        openDialog('operation-modal');
        return;
      }
      $('operation-tabs').hidden = true;
      $('operation-history').hidden = true;
      const routes = {};
      if (routes[op]) { $('operation-title').textContent = b.textContent; $('operation-loading').hidden = false; const frame = $('operation-frame'); frame.dataset.operation = op; frame.style.visibility = 'hidden'; frame.src = routes[op]; openDialog('operation-modal'); }
    } catch (e) { toast(e.message); }
  }));
  function openOperationTab(op) {
    document.querySelectorAll('[data-operation-tab]').forEach(b => b.setAttribute('aria-selected', String(b.dataset.operationTab === op)));
    const frame = $('operation-frame'); frame.dataset.operation = op; frame.style.visibility = 'hidden';
    $('operation-loading').hidden = false;
    frame.src = op === 'compras' ? '/caja/compras/nueva?posPanel=true' : '/caja?posPanel=true';
  }
  document.querySelectorAll('[data-operation-tab]').forEach(b => b.addEventListener('click', () => openOperationTab(b.dataset.operationTab)));
  $('operation-frame').addEventListener('load', () => { const f = $('operation-frame'), d = f.contentDocument; if (!d) return; const op = f.contentWindow.location.pathname.includes('/compras/') ? 'compras' : 'gastos'; f.dataset.operation = op; const success = d.querySelector('.success-banner'); if (success && ['compras', 'gastos'].includes(op)) { toast(success.textContent.trim()); $('operation-history-frame').src = '/caja/documentos'; openOperationTab(op); refreshContext().catch(() => toast('Movimiento guardado; actualiza el catálogo para ver el inventario.')); return; } const style = d.createElement('style'); style.textContent = '.sidebar,.userbar,.mobile-trigger,.backdrop,.cash-action-row,.cash-state-card,.cash-summary,.branch-heading,.cash-next-step{display:none!important}.admin-container{display:block!important}.admin-content{margin:0!important;width:100%!important;padding:0!important}.content-card{padding:16px!important}.cash-movement-grid{display:block!important}'; d.head.appendChild(style); if (op === 'gastos') { d.querySelectorAll('.cash-movement-card').forEach(c => { c.hidden = !c.querySelector('form[action^="/caja/gastos"]'); }); const history = d.querySelector('.cash-history'); if (history) history.hidden = true; } d.querySelectorAll('a[href="/pos"],a[href="/caja"]').forEach(a => a.hidden = true); $('operation-loading').hidden = true; f.style.visibility = 'visible'; });
  window.addEventListener('message', event => { if (event.origin === location.origin && event.data?.type === 'turn-document-saved') $('operation-history-frame').src = '/caja/documentos'; });
  $('operation-history-frame').addEventListener('load', () => { const d = $('operation-history-frame').contentDocument; if (!d) return; const style = d.createElement('style'); style.textContent = '.sidebar,.userbar,.mobile-trigger,.backdrop,.cash-action-row,.cash-state-card,.cash-summary,.cash-movement-grid,.branch-heading,.cash-next-step{display:none!important}.admin-container{display:block!important}.admin-content{margin:0!important;width:100%!important;padding:0!important}.content-card{padding:8px!important}'; d.head.appendChild(style); d.querySelectorAll('a[href="/pos"],a[href="/caja"]').forEach(a => a.hidden = true); });
  let cashDenominations = [
    ...[200, 100, 50, 20, 10, 5].map(valor => ({ tipo: 'Billete', valor })),
    ...[1, 0.50, 0.25, 0.10, 0.05].map(valor => ({ tipo: 'Moneda', valor }))
  ];
  function cashCount() { return cashDenominations.map((d, i) => ({ ...d, cantidad: Number($('closing-denominations').querySelector(`[data-count="${i}"]`).value) })); }
  function renderDenomRow(d, i) {
    return `<label class="closing-denomination"><span>${money(d.valor)}</span><input type="number" min="0" max="1000000" step="1" inputmode="numeric" value="0" data-count="${i}" aria-label="Cantidad de ${d.tipo.toLowerCase()} de ${money(d.valor)}" required/><output data-subtotal="${i}">${money(0)}</output></label>`;
  }
  function resetCashCount() {
    const billsHtml = cashDenominations.map((d, i) => d.tipo === 'Billete' ? renderDenomRow(d, i) : '').join('');
    const coinsHtml = cashDenominations.map((d, i) => d.tipo === 'Moneda' ? renderDenomRow(d, i) : '').join('');
    $('closing-denominations').innerHTML = `
      <div class="closing-denom-group" aria-label="Billetes de Guatemala">
        <div class="closing-denom-group-head">
          <strong>Billetes</strong>
          <output id="closing-bills-subtotal">${money(0)}</output>
        </div>
        <div class="closing-denom-list">${billsHtml}</div>
      </div>
      <div class="closing-denom-group" aria-label="Monedas de Guatemala">
        <div class="closing-denom-group-head">
          <strong>Monedas</strong>
          <output id="closing-coins-subtotal">${money(0)}</output>
        </div>
        <div class="closing-denom-list">${coinsHtml}</div>
      </div>`;
    $('closing-counted').value = '0.00';
    window.__posTouchUi?.syncInputs?.();
  }
  $('closing-denominations').addEventListener('input', () => {
    let cents = 0, billCents = 0, coinCents = 0;
    cashCount().forEach((d, i) => {
      const valid = Number.isInteger(d.cantidad) && d.cantidad >= 0 && d.cantidad <= 1000000;
      const amount = valid ? Math.round(d.valor * 100) * d.cantidad : 0;
      cents += amount;
      if (d.tipo === 'Billete') billCents += amount; else coinCents += amount;
      $('closing-denominations').querySelector(`[data-subtotal="${i}"]`).textContent = money(amount / 100);
    });
    if ($('closing-bills-subtotal')) $('closing-bills-subtotal').textContent = money(billCents / 100);
    if ($('closing-coins-subtotal')) $('closing-coins-subtotal').textContent = money(coinCents / 100);
    $('closing-counted').value = (cents / 100).toFixed(2); $('closing-count-confirm').checked = false;
  });
  function updateClosingPending() {
    $('closing-discard-order').hidden = !cart.length;
    $('closing-pending').hidden = !cart.length && !pausedOrders.length;
    $('closing-discard-confirm').hidden = true;
    $('closing-pending-description').textContent = pausedOrders.length
      ? 'Pedidos en pausa: ' + pausedOrders.length + '. Vuelve a Para llevar y cobra o descarta cada pedido antes de cerrar.'
      : cart.length + ' productos pendientes. Cobra o descarta esta orden para cerrar el turno.';
  }
  $('closing-return-order').addEventListener('click', () => { closeDialog(); $('open-pay-modal').focus(); });
  $('closing-discard-order').addEventListener('click', () => { if (frozenPayload || saleInFlight) { $('closing-error').hidden = false; $('closing-error').textContent = 'Hay un cobro pendiente de confirmar. Resuélvelo antes de descartar la orden.'; return; } $('closing-discard-confirm').hidden = false; });
  $('closing-keep-order').addEventListener('click', () => { $('closing-discard-confirm').hidden = true; });
  $('closing-confirm-discard').addEventListener('click', () => { if (frozenPayload || saleInFlight) return; cart = []; orderNote = ''; appliedDiscount = null; pendingOperation = null; nitLookupVersion++; $('customer-name').value = ''; $('customer-nit').value = ''; $('received-amount').value = ''; renderCart(); updateClosingPending(); $('closing-error').hidden = true; toast(pausedOrders.length ? 'Orden descartada. Quedan pedidos en pausa.' : 'Orden descartada. Ya puedes confirmar el cierre.'); });
  $('closing-result-continue')?.addEventListener('click', () => location.assign('/pos'));
  $('closing-form').addEventListener('submit', async e => {
    e.preventDefault(); const b = e.submitter; if (b.disabled) return; if (!['closing-count-confirm', 'closing-purchases', 'closing-expenses'].every(id => $(id).checked)) { $('closing-error').hidden = false; $('closing-error').textContent = 'Confirma el arqueo físico y la revisión de compras y gastos antes de cerrar.'; return; } if (cart.length || pausedOrders.length) { updateClosingPending(); $('closing-pending').scrollIntoView({ block: 'nearest' }); $('closing-error').hidden = false; $('closing-error').textContent = 'Finaliza o limpia la orden antes de cerrar el turno.'; return; } b.disabled = true; try {
      const res = await cashApi('/pos/caja/cerrar', { aperturaId: $('closing-opening-id').value, efectivoContado: Number($('closing-counted').value), denominaciones: cashCount(), confirmoArqueo: $('closing-count-confirm').checked, dejaEnCaja: Number($('closing-fund').value), totalFel: Number($('closing-fel').value), confirmoCompras: $('closing-purchases').checked, confirmoGastos: $('closing-expenses').checked }); sessionStorage.removeItem(draftKey); const box = $('closing-result'); if (box) {
        $('closing-form').hidden = true; $('closing-summary').hidden = true; $('closing-title').textContent = 'Reporte de cierre de caja'; const ok = Boolean(res?.cuadro); const report = res.reporte; const difference = Number(report.diferencia); const state = difference < 0 ? 'Faltante' : difference > 0 ? 'Sobrante' : 'Caja cuadrada';
        box.classList.toggle('has-difference', !ok);
        $('closing-result-title').textContent = state + (ok ? '' : ': ' + money(Math.abs(difference)));
        $('closing-result-text').textContent = 'El cierre y el arqueo quedaron registrados. ' + (ok ? 'El efectivo contado coincide con el esperado.' : 'La diferencia queda registrada para revisión administrativa.');
        $('closing-report-content').innerHTML = `<p class="closing-report-meta">${esc(report.fecha)} · ${esc(report.sucursal)} · ${esc(report.cajero)} · ${esc(report.turno)}</p>
<div class="closing-report-columns"><section class="closing-report-main" aria-label="Resumen de caja"><div class="closing-report-kpis"><article><span>Ventas totales</span><strong>${money(report.ventasTotales)}</strong></article><article><span>Efectivo esperado</span><strong>${money(report.efectivoEsperado)}</strong></article><article><span>Contado por el cajero</span><strong>${money(report.efectivoContado)}</strong></article><article class="closing-report-difference"><span>${state}</span><strong>${money(Math.abs(difference))}</strong></article></div>
<p class="closing-report-help">Diferencia = efectivo contado − efectivo esperado. Efectivo a liquidar = contado − fondo siguiente.</p>
<dl class="closing-report-lines"><div><dt>Ventas en efectivo</dt><dd>${money(report.ventasEfectivo)}</dd></div><div><dt>Ventas con tarjeta</dt><dd>${money(report.ventasTarjeta)}</dd></div><div><dt>Ventas PedidosYa</dt><dd>${money(report.ventasPedidosYa)}</dd></div><div><dt>Fondo inicial</dt><dd>${money(report.efectivoInicial)}</dd></div><div><dt>Fondo siguiente turno</dt><dd>${money(report.fondoSiguiente)}</dd></div><div><dt>Efectivo a liquidar</dt><dd>${money(report.efectivoLiquidar)}</dd></div><div><dt>Total FEL declarado</dt><dd>${money(report.totalFel)}</dd></div></dl></section>
<details class="closing-report-count" open><summary>Arqueo de billetes y monedas</summary><table><thead><tr><th>Denominación</th><th>Cantidad</th><th>Subtotal</th></tr></thead><tbody>${(report.denominaciones || []).map(d => `<tr><td>${esc(d.tipo)} ${money(d.valor)}</td><td>${d.cantidad}</td><td>${money(d.valor * d.cantidad)}</td></tr>`).join('')}</tbody></table></details></div>`;
        box.hidden = false; $('closing-result-title').tabIndex = -1; $('closing-result-title').focus();
      } else { location.assign('/pos'); }
    } catch (e) { $('closing-error').hidden = false; $('closing-error').textContent = e.message; } finally { b.disabled = false; }
  });
  $('entry-form').addEventListener('submit', async e => { e.preventDefault(); const b = e.submitter; if (!b || b.disabled) return; const usuario = $('entry-auth-user').value.trim(), password = $('entry-auth-password').value, motivo = $('entry-auth-reason').value.trim(); if (!usuario || !password || !motivo) { $('entry-error').hidden = false; $('entry-error').textContent = 'Indica el usuario, la contraseña y el motivo de la autorización.'; return; } b.disabled = true; const f = e.currentTarget; f.dataset.operation ||= crypto.randomUUID(); try { const r = await fetch('/pos/caja/entrada', { method: 'POST', headers: { 'Content-Type': 'application/json', 'RequestVerificationToken': token }, body: JSON.stringify({ operacionId: f.dataset.operation, monto: Number($('entry-amount').value), descripcion: $('entry-description').value, referencia: $('entry-reference').value, autorizacion: { usuario, password, motivo } }) }); const j = await r.json(); if (!r.ok) throw Error(j.message || 'No se pudo guardar.'); f.reset(); delete f.dataset.operation; closeDialog(); toast('Entrada registrada.'); } catch (err) { $('entry-error').hidden = false; $('entry-error').textContent = err.message; } finally { b.disabled = false; } });
  window.__posBridge = {
    getContext: () => ({ ...context, rol: posSettings.puedeOperar ? 'viewer' : 'superadmin', esAdministrador: Boolean(posSettings.esAdministrador) }),
    canViewMesasHistory: () => Boolean(posSettings.puedeVerHistorialMesas),
    getProducts: () => currentProducts(),
    isMesasEnabled: () => Boolean(posSettings.mesasHabilitado),
    hasFrozenPayload: () => Boolean(frozenPayload || saleInFlight || window.__posTableHook?.hasPendingCharge?.()),
    getToken: () => token,
    printKitchenTickets,
    showHoldKitchenPreview,
    getCart: () => cart.map(({ productoEnCarrito, ...line }) => ({ ...line, insumosExcluidos: [...(line.insumosExcluidos || [])] })),
    getOrderNote: () => orderNote,
    getDiscount: () => appliedDiscount,
    setDiscount: val => { appliedDiscount = val && typeof val === 'object' ? val : null; },
    computeDiscountFor,
    renderDiscountBanner,
    getCustomerMeta: () => ({
      cliente: $('customer-name')?.value.trim() || '',
      nit: $('customer-nit')?.value.trim().toUpperCase() || ''
    }),
    setCustomerMeta: meta => {
      if ($('customer-name')) $('customer-name').value = meta?.cliente || '';
      if ($('customer-nit')) $('customer-nit').value = meta?.nit && meta.nit !== 'CF' ? meta.nit : '';
      if ($('nit-match')) $('nit-match').textContent = '';
      autoFilledName = '';
    },
    clearDirectDraftStorage: () => writeDraft({ cart: [] }),
    saveDirectDraftNow: () => writeDraft(currentDraft()),
    pauseOrder: () => switchDraft(),
    pausedCount: () => pausedOrders.length,
    resumeLast: () => pausedOrders.length && !cart.length && switchDraft(pausedOrders.length - 1),
    resetOrderState: (opts = {}) => {
      nitLookupVersion++;
      autoFilledName = '';
      appliedDiscount = null;
      pendingOperation = null;
      frozenPayload = null;
      persistPendingSale();
      if ($('received-amount')) $('received-amount').value = '';
      if ($('nit-match')) $('nit-match').textContent = '';
      if ($('auth-reason')) $('auth-reason').value = '';
      if ($('pos-error')) $('pos-error').hidden = true;
      if (!opts.preserveCartAndNote) {
        suppressTableDraftNotify = true;
        cart = [];
        orderNote = '';
        lastTicket = null;
        lastKitchenComanda = null;
        lastKitchenComandas = [];
        devKitchenSimComandas = [];
        devKitchenSimPending = false;
        holdKitchenPreviewComandas = [];
        holdKitchenPreviewNotice = null;
        if ($('customer-name')) $('customer-name').value = '';
        if ($('customer-nit')) $('customer-nit').value = '';
        if ($('modal-order-note')) $('modal-order-note').value = '';
        renderCart();
        suppressTableDraftNotify = false;
      }
    },
    setCartSilent: (items, note) => {
      suppressTableDraftNotify = true;
      cart = (items || []).map(x => ({ ...x, insumosExcluidos: [...(x.insumosExcluidos || [])] }));
      orderNote = note || '';
      renderCart();
      suppressTableDraftNotify = false;
    },
    renderCart: () => {
      suppressTableDraftNotify = true;
      renderCart();
      suppressTableDraftNotify = false;
    },
    toast,
    refreshContext,
    setAllowNoStock: val => {
      context.permitirVentaSinExistencias = Boolean(val);
      posSettings.permitirVentaSinExistencias = Boolean(val);
      renderAll();
    },
    closeDialog,
    printUnpaidTicket,
    showTableTicket: async (sale, comandaImpresion = null, comandasSimulacion = []) => {
      lastTicket = sale;
      lastKitchenComandas = Array.isArray(comandaImpresion?.comandasNavegador) && comandaImpresion.comandasNavegador.length
        ? comandaImpresion.comandasNavegador
        : (comandaImpresion?.comanda ? [comandaImpresion.comanda] : []);
      lastKitchenComanda = lastKitchenComandas[0] || null;
      devKitchenSimComandas = posSettings.esDesarrollo && Array.isArray(comandasSimulacion) && comandasSimulacion.length
        ? comandasSimulacion
        : [];
      devKitchenSimPending = devKitchenSimComandas.length > 0;
      showTicket(sale);
      if (comandaImpresion?.impresa) toast(comandaImpresion.mensaje || `Comanda enviada a ${comandaImpresion.impresora}.`);
      else if (comandaImpresion && !comandaImpresion.usarNavegador && comandaImpresion.mensaje) toast(comandaImpresion.mensaje);
      printConfirmedSale(sale);
      if (terminal.kitchen && lastKitchenComandas.length) {
        try { window.sistemiSunmi.kitchen(terminal.kitchen, lastKitchenComandas); }
        catch { toast('Venta guardada. Revisa la comanda de cocina antes de reimprimir.'); }
      }
    }
  };

  updateClock();
  setInterval(updateClock, 15000);
  renderAll();
  const requestedOperation = new URLSearchParams(location.search).get('operation');
  const operationLink = [...operationsMenu.querySelectorAll('[data-operation]')].find(a => a.dataset.operation === requestedOperation);
  if (operationLink) { history.replaceState(null, '', location.pathname); operationLink.click(); }
})();
