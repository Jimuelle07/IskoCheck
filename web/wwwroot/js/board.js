// Public board: search, office disclosures and return position.
// Controls and delegated events survive live card-fragment replacement.
(() => {
  const container = document.getElementById('board-cards');
  if (!container) return;

  const bar = document.getElementById('board-search-wrap');
  const search = document.getElementById('board-search');
  const sidebarSearch = document.getElementById('sidebar-board-search');
  const sidebarStatus = document.getElementById('sidebar-board-status');
  const radios = [...document.querySelectorAll('input[name="board-status"]')];
  const empty = document.getElementById('board-search-empty');
  const jump = document.getElementById('board-jump');
  const expand = document.getElementById('board-expand');
  const backToTop = document.querySelector('.back-to-top');
  const tools = document.querySelector('.board-tools');
  const desktop = matchMedia('(min-width: 992px)');
  const reducedMotion = matchMedia('(prefers-reduced-motion: reduce)');
  const wideControls = matchMedia('(min-width: 576px)');
  const synonyms = {};
  for (const [keys, terms] of [
    ['pay payment payments bayad', 'cashier payment assessment'],
    ['enrol enroll enrollment enrolment', 'enrollment'],
    ['tor', 'transcript'],
    ['id', 'id'],
    ['clinic doctor medical dental', 'clinic medical dental'],
    ['clearance', 'clearance'],
    ['refund', 'refund'],
    ['scholar scholarship', 'scholarship'],
    ['library lib', 'library'],
    ['grades', 'registrar']
  ]) {
    for (const key of keys.split(' ')) synonyms[key] = terms.split(' ');
  }

  const expansion = readSessionValue('ic-board-offices') || {};
  const state = readFiltersFromUrl();
  let filteredExpansion = {};
  let groups = [];
  let clickedWindow = null;

  function readSessionValue(key) {
    try {
      return JSON.parse(sessionStorage.getItem(key));
    } catch {
      return null;
    }
  }

  function storeSessionValue(key, value) {
    try {
      sessionStorage.setItem(key, JSON.stringify(value));
    } catch {
      // Browsing still works when storage is disabled.
    }
  }

  function readFiltersFromUrl() {
    const params = new URL(location.href).searchParams;
    const status = params.get('status');
    return {
      query: (params.get('q') || '').trim(),
      status: radios.some(radio => radio.value === status) ? status : ''
    };
  }

  function normalize(text) {
    return text.normalize('NFD')
      .replace(/[\u0300-\u036f]/g, '')
      .replace(/[-'’]/g, '')
      .toLowerCase()
      .replace(/\s+/g, ' ')
      .trim();
  }

  function searchWords(text) {
    return normalize(text).split(/[^a-z0-9]+/).filter(Boolean);
  }

  // Adjacent transpositions count as one typo, not two substitutions.
  function editDistance(first, second) {
    let previousRow = Array.from({ length: second.length + 1 }, (_, index) => index);
    let beforePreviousRow;
    for (let i = 1; i <= first.length; i++) {
      const currentRow = [i];
      for (let j = 1; j <= second.length; j++) {
        const substitutionCost = first[i - 1] === second[j - 1] ? 0 : 1;
        currentRow[j] = Math.min(
          previousRow[j] + 1,
          currentRow[j - 1] + 1,
          previousRow[j - 1] + substitutionCost
        );
        if (i > 1 && j > 1 && first[i - 1] === second[j - 2] &&
            first[i - 2] === second[j - 1]) {
          currentRow[j] = Math.min(currentRow[j], beforePreviousRow[j - 2] + 1);
        }
      }
      beforePreviousRow = previousRow;
      previousRow = currentRow;
    }
    return previousRow[second.length];
  }

  function matchesToken(token, words) {
    const terms = [token, ...(synonyms[token] || [])];
    const allowedTypos = token.length >= 8 ? 2 : 1;
    return words.some(word => {
      // Short words use prefixes; fuzzy matches would make abbreviations too broad.
      const matchesTerm = terms.some(term =>
        token.length < 4 ? word.startsWith(term) : word.includes(term));
      if (matchesTerm) return true;
      return token.length >= 4 && Math.abs(token.length - word.length) <= allowedTypos &&
        editDistance(token, word) <= allowedTypos;
    });
  }

  function matchesSearch(card, tokens) {
    if (state.status && !card.element.classList.contains(`state-${state.status}`)) return false;
    return tokens.every(token => matchesToken(token, card.words));
  }

  function placeJump() {
    if (wideControls.matches) bar.append(jump.parentElement);
    else tools.prepend(jump.parentElement);
  }

  function rebuildJumpList() {
    jump.replaceChildren(new Option('Jump to office…', ''));
    for (const group of groups) {
      jump.add(new Option(group.element.dataset.office, group.slug));
    }
  }

  function indexCards() {
    groups = [...container.querySelectorAll('.office-group')].map(element => ({
      element,
      slug: element.dataset.slug,
      toggle: element.querySelector('.office-toggle'),
      list: element.querySelector('.window-list'),
      words: searchWords(element.dataset.office),
      cards: [...element.querySelectorAll('.window-card')].map(cardElement => ({
        element: cardElement,
        words: searchWords(`${element.dataset.office} ${cardElement.dataset.search}`)
      }))
    }));
    for (const group of groups) {
      // The server renders a span so every office remains open without JavaScript.
      const toggle = document.createElement('button');
      toggle.type = 'button';
      toggle.className = 'office-toggle';
      toggle.setAttribute('aria-controls', group.list.id);
      toggle.append(...group.toggle.childNodes);
      group.toggle.replaceWith(toggle);
      group.toggle = toggle;
    }
    rebuildJumpList();
  }

  function setOfficeExpanded(group, open, remember = false) {
    group.toggle.setAttribute('aria-expanded', String(open));
    group.list.hidden = !open;
    if (!remember) return;
    expansion[group.slug] = open;
    filteredExpansion[group.slug] = open;
    storeSessionValue('ic-board-offices', expansion);
  }

  function syncControls() {
    if (search.value.trim() !== state.query) search.value = state.query;
    if (sidebarSearch) sidebarSearch.value = state.query;
    if (sidebarStatus) sidebarStatus.value = state.status;
    for (const radio of radios) radio.checked = radio.value === state.status;
  }

  function syncUrl() {
    const url = new URL(location.href);
    for (const [key, value] of [['q', state.query], ['status', state.status]]) {
      if (value) url.searchParams.set(key, value);
      else url.searchParams.delete(key);
    }
    if (url.href !== location.href) history.replaceState(history.state, '', url);
  }

  function closestOffice(query) {
    if (!query) return null;
    let closest = null;
    let bestDistance = Infinity;
    for (const group of groups) {
      const names = [
        group.element.dataset.office,
        ...group.cards.map(card => card.element.querySelector('.title-name').textContent)
      ];
      for (const name of names) {
        const distance = editDistance(query, searchWords(name).join(' '));
        if (distance >= bestDistance) continue;
        bestDistance = distance;
        closest = group;
      }
    }
    if (bestDistance > Math.max(2, Math.floor(query.length / 3))) return null;
    return closest;
  }

  function renderEmptyMessage(shown, tokens) {
    empty.replaceChildren();
    empty.hidden = shown > 0 || !groups.length;
    if (empty.hidden) return;
    const message = state.query
      ? `No office or window matching "${state.query}".`
      : 'No offices with this status.';
    empty.append(document.createTextNode(message));
    const closest = closestOffice(tokens.join(' '));
    if (!closest) return;
    const suggestion = document.createElement('button');
    suggestion.type = 'button';
    suggestion.className = 'btn btn-outline-brand';
    suggestion.textContent = `Did you mean ${closest.element.dataset.office}?`;
    suggestion.addEventListener('click', () => {
      updateFilters(closest.element.dataset.office, '');
      search.focus();
    });
    empty.append(' ', suggestion);
  }

  function syncAvailableControls() {
    const suspended = radios.find(radio => radio.value === 'suspended');
    const showSuspended = state.status === 'suspended' ||
      groups.some(group => group.cards.some(card =>
        card.element.classList.contains('state-suspended')));
    suspended.hidden = !showSuspended;
    suspended.nextElementSibling.hidden = !showSuspended;
    bar.querySelector('.board-filter-controls').hidden = !groups.length;
    document.querySelector('.board-secondary-controls').hidden = !groups.length;
    jump.parentElement.hidden = !groups.length;
    expand.hidden = !groups.length;
    const sidebarToggle = document.getElementById('sidebar-board-toggle');
    if (sidebarToggle) sidebarToggle.hidden = !groups.length;
  }

  function syncExpandLabel() {
    const anyCollapsed = groups.some(group => !group.element.hidden && group.list.hidden);
    expand.textContent = anyCollapsed ? 'Expand all' : 'Collapse all';
  }

  function filterOffice(group, tokens, active) {
    let count = 0;
    for (const card of group.cards) {
      const matches = matchesSearch(card, tokens);
      card.element.hidden = !matches;
      if (matches) count++;
    }
    const visible = count > 0 || (group.cards.length === 0 && !state.status &&
      tokens.every(token => matchesToken(token, group.words)));
    group.element.hidden = !visible;
    const countLabel = count === 1 ? 'window' : 'windows';
    group.element.querySelector('.office-count').textContent = `${count} ${countLabel}`;
    group.element.querySelector('.office-summary').hidden = active;
    let open = expansion[group.slug] ?? desktop.matches;
    if (active && visible) open = filteredExpansion[group.slug] ?? true;
    setOfficeExpanded(group, open);
    return visible ? 1 : 0;
  }

  function applyFilters() {
    const tokens = searchWords(state.query);
    const active = tokens.length > 0 || !!state.status;
    let shown = 0;
    for (const group of groups) shown += filterOffice(group, tokens, active);
    renderEmptyMessage(shown, tokens);
    syncAvailableControls();
    syncExpandLabel();
  }

  function updateFilters(query, status) {
    if (state.query !== query.trim() || state.status !== status) filteredExpansion = {};
    state.query = query.trim();
    state.status = status;
    syncControls();
    applyFilters();
    syncUrl();
  }

  function saveBoardPosition(windowId = clickedWindow) {
    clickedWindow = windowId;
    storeSessionValue('ic-board-return', {
      url: location.pathname + location.search,
      scrollY,
      expanded: groups.filter(group => !group.list.hidden).map(group => group.slug),
      windowId
    });
  }

  function settleLayout() {
    return new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
  }

  function restoreScroll(saved, clickedGroup) {
    const card = clickedGroup?.cards.find(item =>
      item.element.dataset.windowId === saved.windowId)?.element;
    let targetY = saved.scrollY;
    if (card && !card.closest('[hidden]')) {
      targetY = card.getBoundingClientRect().top + scrollY - bar.offsetHeight - 12;
    }
    if (!Number.isFinite(targetY)) return false;
    window.scrollTo({ top: Math.max(0, targetY), behavior: 'instant' });
    return targetY > document.documentElement.scrollHeight - innerHeight;
  }

  async function restoreBoardPosition() {
    const saved = readSessionValue('ic-board-return');
    if (!saved || saved.url !== location.pathname + location.search || saved.scrollY == null) return;
    if (Array.isArray(saved.expanded)) {
      for (const group of groups) {
        setOfficeExpanded(group, saved.expanded.includes(group.slug));
      }
    }
    const clickedGroup = groups.find(group =>
      group.cards.some(card => card.element.dataset.windowId === saved.windowId));
    if (clickedGroup) setOfficeExpanded(clickedGroup, true);
    syncExpandLabel();
    if (document.readyState !== 'complete') {
      await new Promise(resolve => window.addEventListener('load', resolve, { once: true }));
    }
    await document.fonts.ready;
    await settleLayout();
    // Browsers clamp scrolling before late layout changes make the saved position reachable.
    if (restoreScroll(saved, clickedGroup)) {
      await new Promise(resolve => setTimeout(resolve, 100));
      await settleLayout();
      restoreScroll(saved, clickedGroup);
    }
    storeSessionValue('ic-board-return', { ...saved, scrollY: null });
    clickedWindow = null;
    syncScrollControls();
  }

  function syncScrollControls() {
    backToTop.hidden = scrollY <= innerHeight * 1.5;
    bar.classList.toggle('is-stuck', bar.getBoundingClientRect().top <= 0);
  }

  function handleCardClick(event) {
    const toggle = event.target.closest('.office-toggle');
    if (toggle) {
      const group = groups.find(item => item.toggle === toggle);
      setOfficeExpanded(group, group.list.hidden, true);
      syncExpandLabel();
    }
    const link = event.target.closest('.window-card a');
    if (link) saveBoardPosition(link.closest('.window-card').dataset.windowId);
  }

  function toggleAllOffices() {
    const open = groups.some(group => !group.element.hidden && group.list.hidden);
    for (const group of groups) {
      if (!group.element.hidden) setOfficeExpanded(group, open, true);
    }
    syncExpandLabel();
  }

  function jumpToOffice() {
    const group = groups.find(item => item.slug === jump.value);
    if (!group) return;
    if (group.element.hidden) updateFilters('', '');
    setOfficeExpanded(group, true, true);
    group.element.scrollIntoView({
      block: 'start',
      behavior: reducedMotion.matches ? 'instant' : 'smooth'
    });
    group.toggle.focus({ preventScroll: true });
    syncExpandLabel();
    jump.value = '';
  }

  let cardsEtag = null;

  async function refreshCards() {
    const response = await fetch(container.dataset.cardsUrl, {
      cache: 'no-store',
      headers: cardsEtag ? { 'If-None-Match': cardsEtag } : {}
    });
    if (response.status === 304) return;
    if (!response.ok) throw new Error(`HTTP ${response.status}`);
    const etag = response.headers.get('ETag');
    container.innerHTML = await response.text();
    indexCards();
    applyFilters();
    cardsEtag = etag;
  }

  for (const input of [search, sidebarSearch].filter(Boolean)) {
    input.addEventListener('input', () => updateFilters(input.value, state.status));
  }
  for (const input of [...radios, sidebarStatus].filter(Boolean)) {
    input.addEventListener('change', () => updateFilters(state.query, input.value));
  }
  for (const button of document.querySelectorAll('.quick-tasks [data-task]')) {
    button.addEventListener('click', () => updateFilters(button.dataset.task, ''));
  }
  container.addEventListener('click', handleCardClick);
  expand.addEventListener('click', toggleAllOffices);
  jump.addEventListener('change', jumpToOffice);
  wideControls.addEventListener('change', placeJump);
  desktop.addEventListener('change', applyFilters);
  new ResizeObserver(() => {
    document.documentElement.style.setProperty('--board-bar-height', `${bar.offsetHeight + 12}px`);
  }).observe(bar);
  window.addEventListener('scroll', syncScrollControls, { passive: true });
  window.addEventListener('pagehide', () => saveBoardPosition());
  window.addEventListener('pageshow', event => {
    if (event.persisted) restoreBoardPosition();
  });
  window.addEventListener('popstate', () => {
    const filters = readFiltersFromUrl();
    updateFilters(filters.query, filters.status);
  });

  placeJump();
  indexCards();
  syncControls();
  applyFilters();
  syncUrl();
  restoreBoardPosition();
  syncScrollControls();
  window.iskoStatusRefresh(refreshCards, () => Math.random() * 5000);
})();
