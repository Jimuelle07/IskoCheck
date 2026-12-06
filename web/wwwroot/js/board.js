// Board controls are outside the refreshed fragment; delegated events survive replacement.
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
  const top = document.querySelector('.back-to-top');
  const desktop = matchMedia('(min-width: 992px)');
  const reduced = matchMedia('(prefers-reduced-motion: reduce)');
  const wideControls = matchMedia('(min-width: 576px)');
  const tools = document.querySelector('.board-tools');
  function placeJump() {
    if (wideControls.matches) bar.append(jump.parentElement);
    else tools.prepend(jump.parentElement);
  }
  wideControls.addEventListener('change', placeJump);
  placeJump();
  const read = key => {
    try { return JSON.parse(sessionStorage.getItem(key)); } catch { return null; }
  };
  const store = (key, value) => {
    try { sessionStorage.setItem(key, JSON.stringify(value)); } catch { /* Storage may be disabled. */ }
  };
  const expansion = read('ic-board-offices') || {};
  let filteredExpansion = {};
  const params = new URL(location.href).searchParams;
  const state = {
    query: (params.get('q') || '').trim(),
    status: radios.some(radio => radio.value === params.get('status')) ? params.get('status') : ''
  };
  const normalize = text => text.normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/[-'’]/g, '').toLowerCase().replace(/\s+/g, ' ').trim();
  const synonyms = {};
  for (const [keys, terms] of [
    ['pay payment payments bayad', 'cashier payment assessment'],
    ['enrol enroll enrollment enrolment', 'enrollment'],
    ['tor', 'transcript'], ['id', 'id'],
    ['clinic doctor medical dental', 'clinic medical dental'],
    ['clearance', 'clearance'], ['refund', 'refund'],
    ['scholar scholarship', 'scholarship'], ['library lib', 'library'],
    ['grades', 'registrar']
  ]) for (const key of keys.split(' ')) synonyms[key] = terms.split(' ');

  // Optimal-string-alignment distance includes adjacent transpositions.
  function distance(a, b) {
    let previous = Array.from({ length: b.length + 1 }, (_, i) => i);
    let beforePrevious;
    for (let i = 1; i <= a.length; i++) {
      const row = [i];
      for (let j = 1; j <= b.length; j++) {
        row[j] = Math.min(previous[j] + 1, row[j - 1] + 1, previous[j - 1] + (a[i - 1] === b[j - 1] ? 0 : 1));
        if (i > 1 && j > 1 && a[i - 1] === b[j - 2] && a[i - 2] === b[j - 1])
          row[j] = Math.min(row[j], beforePrevious[j - 2] + 1);
      }
      beforePrevious = previous;
      previous = row;
    }
    return previous[b.length];
  }
  let groups = [];
  function indexCards() {
    groups = [...container.querySelectorAll('.office-group')].map(element => ({
      element, slug: element.dataset.slug, toggle: element.querySelector('.office-toggle'),
      list: element.querySelector('.window-list'),
      cards: [...element.querySelectorAll('.window-card')].map(elementCard => ({
        element: elementCard,
        words: normalize(`${element.dataset.office} ${elementCard.dataset.search}`).split(/[^a-z0-9]+/).filter(Boolean)
      }))
    }));
    jump.replaceChildren(new Option('Jump to office…', ''));
    for (const group of groups) {
      const toggle = document.createElement('button');
      toggle.type = 'button';
      toggle.className = 'office-toggle';
      toggle.setAttribute('aria-controls', group.list.id);
      toggle.append(...group.toggle.childNodes);
      group.toggle.replaceWith(toggle);
      group.toggle = toggle;
      jump.add(new Option(group.element.dataset.office, group.slug));
    }
  }
  function setExpanded(group, open, remember = false) {
    group.toggle.setAttribute('aria-expanded', String(open));
    group.list.hidden = !open;
    if (remember) {
      expansion[group.slug] = open;
      filteredExpansion[group.slug] = open;
      store('ic-board-offices', expansion);
    }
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
  function matches(token, words) {
    const terms = [token, ...(synonyms[token] || [])];
    return words.some(word => terms.some(term => token.length <= 2 ? word.startsWith(term) : word.includes(term)) ||
      (token.length >= 4 && Math.abs(token.length - word.length) <= (token.length >= 8 ? 2 : 1)
        && distance(token, word) <= (token.length >= 8 ? 2 : 1)));
  }
  function applyFilter() {
    const tokens = normalize(state.query).split(/[^a-z0-9]+/).filter(Boolean);
    const active = tokens.length > 0 || !!state.status;
    let shown = 0;
    for (const group of groups) {
      let count = 0;
      for (const card of group.cards) {
        const hit = (!state.status || card.element.classList.contains(`state-${state.status}`)) &&
          tokens.every(token => matches(token, card.words));
        card.element.hidden = !hit;
        if (hit) count++;
      }
      group.element.hidden = count === 0;
      group.element.querySelector('.office-count').textContent = `${count} ${count === 1 ? 'window' : 'windows'}`;
      group.element.querySelector('.office-summary').hidden = active;
      setExpanded(group, active && count > 0 ? (filteredExpansion[group.slug] ?? true) : (expansion[group.slug] ?? desktop.matches));
      shown += count;
    }
    empty.replaceChildren();
    empty.hidden = shown > 0 || !groups.length;
    if (!empty.hidden) {
      empty.append(document.createTextNode(state.query ? `No office or window matching "${state.query}".` : 'No offices with this status.'));
      const query = tokens.join(' ');
      let closest = null;
      let best = Infinity;
      if (query) for (const group of groups) {
        for (const name of [group.element.dataset.office, ...group.cards.map(card => card.element.querySelector('.title-name').textContent)]) {
          const score = distance(query, normalize(name).split(/[^a-z0-9]+/).filter(Boolean).join(' '));
          if (score < best) { best = score; closest = group; }
        }
      }
      if (closest && best <= Math.max(2, Math.floor(query.length / 3))) {
        const suggestion = document.createElement('button');
        suggestion.type = 'button';
        suggestion.className = 'btn btn-outline-brand';
        suggestion.textContent = `Did you mean ${closest.element.dataset.office}?`;
        suggestion.addEventListener('click', () => {
          update(closest.element.dataset.office, '');
          search.focus();
        });
        empty.append(' ', suggestion);
      }
    }
    const suspended = radios.find(radio => radio.value === 'suspended');
    const showSuspended = state.status === 'suspended' ||
      groups.some(group => group.cards.some(card => card.element.classList.contains('state-suspended')));
    suspended.hidden = !showSuspended;
    suspended.nextElementSibling.hidden = !showSuspended;
    bar.querySelector('.board-filter-controls').hidden = !groups.length;
    document.querySelector('.board-secondary-controls').hidden = !groups.length;
    jump.parentElement.hidden = !groups.length;
    expand.hidden = !groups.length;
    const sidebarToggle = document.getElementById('sidebar-board-toggle');
    if (sidebarToggle) sidebarToggle.hidden = !groups.length;
    syncExpandLabel();
  }
  function syncExpandLabel() {
    expand.textContent = groups.some(group => !group.element.hidden && group.list.hidden) ? 'Expand all' : 'Collapse all';
  }
  function update(query, status) {
    if (state.query !== query.trim() || state.status !== status) filteredExpansion = {};
    state.query = query.trim();
    state.status = status;
    syncControls();
    applyFilter();
    syncUrl();
  }
  for (const input of [search, sidebarSearch].filter(Boolean))
    input.addEventListener('input', () => update(input.value, state.status));
  for (const input of [...radios, sidebarStatus].filter(Boolean))
    input.addEventListener('change', () => update(state.query, input.value));
  document.querySelectorAll('.quick-tasks [data-task]').forEach(button =>
    button.addEventListener('click', () => update(button.dataset.task, '')));
  container.addEventListener('click', event => {
    const toggle = event.target.closest('.office-toggle');
    if (toggle) {
      const group = groups.find(group => group.toggle === toggle);
      setExpanded(group, group.list.hidden, true);
      syncExpandLabel();
    }
    const link = event.target.closest('.window-card a');
    if (link) savePlace(link.closest('.window-card').dataset.windowId);
  });
  expand.addEventListener('click', () => {
    const open = groups.some(group => !group.element.hidden && group.list.hidden);
    groups.filter(group => !group.element.hidden).forEach(group => setExpanded(group, open, true));
    syncExpandLabel();
  });
  jump.addEventListener('change', () => {
    const group = groups.find(group => group.slug === jump.value);
    if (!group) return;
    if (group.element.hidden) update('', '');
    setExpanded(group, true, true);
    group.element.scrollIntoView({ block: 'start', behavior: reduced.matches ? 'instant' : 'smooth' });
    group.toggle.focus({ preventScroll: true });
    syncExpandLabel();
    jump.value = '';
  });
  let clickedWindow = null;
  function savePlace(windowId = clickedWindow) {
    clickedWindow = windowId;
    store('ic-board-return', { url: location.pathname + location.search, scrollY, expanded: groups.filter(group => !group.list.hidden).map(group => group.slug), windowId });
  }
  async function restorePlace() {
    const saved = read('ic-board-return');
    if (!saved || saved.url !== location.pathname + location.search || saved.scrollY == null) return;
    if (Array.isArray(saved.expanded)) for (const group of groups) setExpanded(group, saved.expanded.includes(group.slug));
    const clickedGroup = groups.find(group => group.cards.some(card => card.element.dataset.windowId === saved.windowId));
    if (clickedGroup) setExpanded(clickedGroup, true);
    syncExpandLabel();
    if (document.readyState !== 'complete')
      await new Promise(resolve => window.addEventListener('load', resolve, { once: true }));
    await document.fonts.ready;
    const settle = () => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
    await settle();
    const restore = () => {
      const card = clickedGroup?.cards.find(card => card.element.dataset.windowId === saved.windowId)?.element;
      const targetY = card && !card.closest('[hidden]')
        ? card.getBoundingClientRect().top + scrollY - bar.offsetHeight - 12
        : saved.scrollY;
      if (!Number.isFinite(targetY)) return false;
      window.scrollTo({ top: Math.max(0, targetY), behavior: 'instant' });
      return targetY > document.documentElement.scrollHeight - innerHeight;
    };
    if (restore()) {
      await new Promise(resolve => setTimeout(resolve, 100));
      await settle();
      restore();
    }
    store('ic-board-return', { ...saved, scrollY: null });
    clickedWindow = null;
    scrollState();
  }
  function scrollState() {
    top.hidden = scrollY <= innerHeight * 1.5;
    bar.classList.toggle('is-stuck', bar.getBoundingClientRect().top <= 0);
  }
  new ResizeObserver(() => {
    document.documentElement.style.setProperty('--board-bar-height', `${bar.offsetHeight + 12}px`);
  }).observe(bar);
  window.addEventListener('scroll', scrollState, { passive: true });
  window.addEventListener('pagehide', () => savePlace());
  window.addEventListener('pageshow', event => { if (event.persisted) restorePlace(); });
  window.addEventListener('popstate', () => {
    const params = new URL(location.href).searchParams;
    update(params.get('q') || '', radios.some(radio => radio.value === params.get('status')) ? params.get('status') : '');
  });
  desktop.addEventListener('change', applyFilter);
  indexCards();
  syncControls();
  applyFilter();
  syncUrl();
  restorePlace();
  scrollState();
  window.iskoStatusRefresh(async () => {
    const response = await fetch(container.dataset.cardsUrl, { cache: 'no-store' });
    if (!response.ok) throw new Error(`HTTP ${response.status}`);
    container.innerHTML = await response.text();
    indexCards();
    applyFilter();
  });
})();
