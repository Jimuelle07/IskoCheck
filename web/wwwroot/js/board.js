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
  const filterToggle = document.getElementById('board-filter-toggle');
  const filterPanel = document.getElementById('board-filter-panel');
  const filterCount = document.getElementById('board-filter-count');
  const filterClear = document.getElementById('board-filter-clear');
  const jumpStatus = document.getElementById('board-jump-status');
  const backToTop = document.querySelector('.back-to-top');
  const messages = {
    en: {
      filters: 'Filters', clear: 'Clear', activeCount: count => `· ${count}`,
      jumpOption: 'Jump to office…', torHint: 'Shows the Registrar’s Frontline Services and Records Management Section for transcript help. If unsure, check the office details.',
      enrollmentHint: 'Shows the Registrar’s Admission and Registration Services Section. If unsure, check the office details.',
      clearanceHint: 'Shows windows named for clearance. If you are unsure which clearance you need, contact the listed office.',
      idHint: 'No office lists ID issuance on this board. Check the Registrar Frontline Services section or call a listed trunk line.',
      paymentsHint: 'Shows Fund Management Office’s Cash Receipt Section, where student payments are taken. If unsure, contact the office.',
      loading: 'Loading windows…', loadError: 'Could not load windows. ', retry: 'Try again',
      noSearchMatch: query => `No office or window matching "${query}".`,
      noStatusMatch: 'No offices with this status.',
      suggestion: office => `Did you mean ${office}?`,
      expandAll: 'Expand all', collapseAll: 'Collapse all',
      jumpAnnouncement: office => `Jumped to ${office}.`
    },
    fil: {
      filters: 'Mga filter', clear: 'I-clear', activeCount: count => `· ${count}`,
      jumpOption: 'Diretso sa opisina…',
      torHint: 'Ipinapakita ang Frontline Services and Records Management Section ng Registrar para sa transcript. Kung hindi sigurado, tingnan ang detalye ng opisina.',
      enrollmentHint: 'Ipinapakita ang Admission and Registration Services Section ng Registrar. Kung hindi sigurado, tingnan ang detalye ng opisina.',
      clearanceHint: 'Ipinapakita ang mga window na may pangalang clearance. Kung hindi sigurado kung aling clearance ang kailangan, kontakin ang opisina.',
      idHint: 'Walang opisina sa board na naglilista ng pag-isyu ng ID. Tingnan ang Frontline Services ng Registrar o tumawag sa trunk line na nakalista.',
      paymentsHint: 'Ipinapakita ang Cash Receipt Section ng Fund Management Office, kung saan tinatanggap ang bayad ng estudyante. Kung hindi sigurado, kontakin ang opisina.',
      loading: 'Naglo-load ng mga window…', loadError: 'Hindi ma-load ang mga window. ', retry: 'Subukan ulit',
      noSearchMatch: query => `Walang opisina o window na tumutugma sa "${query}".`,
      noStatusMatch: 'Walang opisina na may ganitong status.',
      suggestion: office => `Ito ba ang hinahanap mo: ${office}?`,
      expandAll: 'Palawakin lahat', collapseAll: 'Isara lahat',
      jumpAnnouncement: office => `Dumiretso sa ${office}.`
    }
  };
  function t(key, ...values) {
    const language = document.documentElement.lang === 'fil' ? 'fil' : 'en';
    const message = messages[language][key];
    return typeof message === 'function' ? message(...values) : message;
  }
  const officeFragments = new Map();
  const officeQueue = [];
  let officeRequests = 0;
  let officeGeneration = 0;
  const reducedMotion = matchMedia('(prefers-reduced-motion: reduce)');
  const synonyms = {};
  for (const [keys, terms] of [
    ['pay payment payments bayad', 'cash receipt'],
    ['enrol enroll enrollment enrolment', 'enrollment registrar admission registration'],
    ['tor', 'transcript registrar'],
    ['transcript', 'registrar'],
    ['clinic doctor medical dental', 'clinic medical dental'],
    ['clearance', 'clearance'],
    ['refund', 'refund'],
    ['scholar scholarship', 'scholarship'],
    ['library lib', 'library'],
    ['grades', 'registrar']
  ]) {
    for (const key of keys.split(' ')) synonyms[key] = terms.split(' ');
  }

  const taskHint = document.getElementById('board-task-hint');
  const curatedTasks = {
    tor: {
      offices: ['registrar'],
      windows: ['Frontline Services and Records Management Section'],
      hintKey: 'torHint'
    },
    enrollment: {
      offices: ['registrar'],
      windows: ['Admission and Registration Services Section'],
      hintKey: 'enrollmentHint'
    },
    clearance: {
      offices: ['registrar'],
      windows: ['clearance'],
      hintKey: 'clearanceHint'
    },
    id: {
      offices: ['registrar'],
      windows: ['Frontline Services and Records Management Section'],
      hintKey: 'idHint'
    },
    payments: {
      offices: ['fund management office', 'cashier'],
      windows: ['Cash Receipt Section'],
      hintKey: 'paymentsHint'
    }
  };
  let activeTask = null;
  let searchDebounce;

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
    if (bar && jump?.parentElement) bar.append(jump.parentElement);
  }

  function rebuildJumpList() {
    if (!jump) return;
    jump.replaceChildren(new Option(t('jumpOption'), ''));
    for (const group of groups) {
      jump.add(new Option(group.element.dataset.office, group.slug));
    }
  }

  function indexCards() {
    groups = [...container.querySelectorAll('.office-group')].map(element => ({
      element,
      slug: element.dataset.slug,
      url: element.dataset.officeUrl,
      toggle: element.querySelector('.office-toggle'),
      list: element.querySelector('.window-list'),
      words: searchWords(`${element.dataset.office} ${element.dataset.search}`),
      states: element.dataset.states.split(' '),
      cards: [],
      loaded: false
    }));
    for (const group of groups) {
      // Keep a real office-page link in the server markup for visitors without JavaScript.
      const toggle = document.createElement('button');
      toggle.type = 'button';
      toggle.className = 'office-toggle';
      toggle.setAttribute('aria-controls', group.list.id);
      toggle.setAttribute('aria-expanded', 'false');
      toggle.append(...group.toggle.childNodes);
      group.toggle.replaceWith(toggle);
      group.toggle = toggle;
    }
    rebuildJumpList();
  }

  function queueOfficeRequest(work) {
    return new Promise((resolve, reject) => {
      officeQueue.push({ work, resolve, reject });
      drainOfficeQueue();
    });
  }

  function drainOfficeQueue() {
    while (officeRequests < 4 && officeQueue.length) {
      const { work, resolve, reject } = officeQueue.shift();
      officeRequests++;
      Promise.resolve().then(work).then(resolve, reject).finally(() => {
        officeRequests--;
        drainOfficeQueue();
      });
    }
  }

  function taskMatchesCard(card) {
    if (!activeTask) return true;
    const title = normalize(card.element.querySelector('.title-name')?.textContent || '');
    return curatedTasks[activeTask].windows.some(windowName =>
      title.includes(normalize(windowName)));
  }

  function taskMatchesGroup(group) {
    if (!activeTask) return true;
    const target = curatedTasks[activeTask];
    const office = normalize(group.element.dataset.office);
    const kind = normalize(group.element.dataset.kind);
    const windows = normalize(group.element.dataset.windowNames);
    return target.offices.includes(office) || target.offices.includes(kind) ||
      target.windows.some(windowName => windows.includes(normalize(windowName)));
  }

  function filterLoadedCards(group, tokens = searchWords(state.query)) {
    for (const card of group.cards) {
      card.element.hidden = !taskMatchesCard(card) || !matchesSearch(card, tokens);
    }
  }

  function renderOffice(group, fragment) {
    group.list.innerHTML = fragment.html;
    group.list.setAttribute('aria-busy', 'false');
    group.cards = [...group.list.querySelectorAll('.window-card')].map(element => ({
      element,
      words: searchWords(`${group.element.dataset.office} ${element.dataset.search}`)
    }));
    group.loaded = true;
    group.renderedHtml = fragment.html;
    filterLoadedCards(group);
  }

  async function loadOffice(group, revalidate = false) {
    let fragment = officeFragments.get(group.url);
    if (!fragment) {
      fragment = { html: null, etag: null, pending: null, generation: -1 };
      officeFragments.set(group.url, fragment);
    }
    if (fragment.html !== null && !group.loaded) renderOffice(group, fragment);
    if (fragment.html !== null && !revalidate && fragment.generation === officeGeneration) return;
    if (!group.loaded) {
      group.list.setAttribute('aria-busy', 'true');
      const loading = document.createElement('p');
      loading.className = 'visually-hidden';
      loading.setAttribute('role', 'status');
      loading.textContent = t('loading');
      const cardTemplate = document.getElementById('sk-window-card');
      const placeholders = cardTemplate
        ? [0, 1].map(() => {
          const card = cardTemplate.content.firstElementChild.cloneNode(true);
          card.setAttribute('aria-hidden', 'true');
          return card;
        })
        : [];
      group.list.replaceChildren(loading, ...placeholders);
    }
    try {
      // A refresh must follow an earlier in-flight load, not reuse its pre-event result.
      if (revalidate && fragment.pending) await fragment.pending;
      if (!fragment.pending) {
        fragment.pending = queueOfficeRequest(async () => {
          const generation = officeGeneration;
          const response = await fetch(group.url, {
            cache: 'no-store',
            headers: fragment.etag ? { 'If-None-Match': fragment.etag } : {}
          });
          if (response.status !== 304) {
            if (!response.ok) throw new Error(`HTTP ${response.status}`);
            fragment.html = await response.text();
            fragment.etag = response.headers.get('ETag');
          }
          fragment.generation = generation;
        }).finally(() => { fragment.pending = null; });
      }
      await fragment.pending;
      if (group.element.isConnected && group.renderedHtml !== fragment.html) {
        renderOffice(group, fragment);
      }
    } catch (error) {
      if (!group.element.isConnected || group.loaded) return;
      const message = document.createElement('p');
      group.list.setAttribute('aria-busy', 'false');
      message.className = 'small text-muted';
      message.setAttribute('role', 'status');
      message.append(t('loadError'));
      const retry = document.createElement('button');
      retry.type = 'button';
      retry.className = 'toolbar-link';
      retry.textContent = t('retry');
      retry.addEventListener('click', () => loadOffice(group));
      message.append(retry);
      group.list.replaceChildren(message);
    }
  }

  function setOfficeExpanded(group, open, remember = false, load = true) {
    group.toggle.setAttribute('aria-expanded', String(open));
    group.list.hidden = !open;
    if (open && load && !group.element.hidden) void loadOffice(group);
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
      ? t('noSearchMatch', state.query)
      : t('noStatusMatch');
    empty.append(document.createTextNode(message));
    const closest = closestOffice(tokens.join(' '));
    if (!closest) return;
    const suggestion = document.createElement('button');
    suggestion.type = 'button';
    suggestion.className = 'btn btn-outline-brand';
    suggestion.textContent = t('suggestion', closest.element.dataset.office);
    suggestion.addEventListener('click', () => {
      updateFilters(closest.element.dataset.office, '');
      search.focus();
    });
    empty.append(' ', suggestion);
  }

  function syncAvailableControls() {
    const suspended = radios.find(radio => radio.value === 'suspended');
    const showSuspended = state.status === 'suspended' ||
      groups.some(group => group.states.includes('suspended'));
    if (suspended) {
      suspended.hidden = !showSuspended;
      suspended.nextElementSibling.hidden = !showSuspended;
    }
    const controls = bar?.querySelector('.board-filter-controls');
    if (controls) controls.hidden = !groups.length;
    if (jump?.parentElement) jump.parentElement.hidden = !groups.length;
    if (filterToggle) filterToggle.hidden = !groups.length;
    if (expand) expand.hidden = !groups.length;
    const sidebarToggle = document.getElementById('sidebar-board-toggle');
    if (sidebarToggle) sidebarToggle.hidden = !groups.length;
    if (filterClear) filterClear.hidden = !state.query && !state.status && !activeTask;
    if (filterCount) {
      const count = Number(!!activeTask) + Number(!!state.status);
      filterCount.hidden = count === 0;
      filterCount.textContent = count ? t('activeCount', count) : '';
    }
    const filterLabel = document.getElementById('board-filter-label');
    if (filterLabel) filterLabel.textContent = t('filters');
    if (filterClear) filterClear.textContent = t('clear');
  }

  function syncExpandLabel() {
    if (!expand) return;
    const anyCollapsed = groups.some(group => !group.element.hidden && group.list.hidden);
    expand.textContent = t(anyCollapsed ? 'expandAll' : 'collapseAll');
  }

  function applyFilters(load = true) {
    const tokens = activeTask ? [] : searchWords(state.query);
    const visible = groups.filter(group =>
      taskMatchesGroup(group) &&
      (!state.status || group.states.includes(state.status)) &&
      tokens.every(token => matchesToken(token, group.words)));
    const matches = new Set(visible);
    const autoExpand = (tokens.length > 0 || activeTask) && visible.length <= 10;
    for (const group of groups) {
      group.element.hidden = !matches.has(group);
      filterLoadedCards(group, tokens);
      const open = autoExpand && matches.has(group)
        ? filteredExpansion[group.slug] ?? true
        : expansion[group.slug] ?? false;
      setOfficeExpanded(group, open, false, load);
    }
    renderEmptyMessage(visible.length, tokens);
    if (taskHint) {
      taskHint.textContent = activeTask ? t(curatedTasks[activeTask].hintKey) : '';
      taskHint.hidden = !activeTask;
    }
    syncAvailableControls();
    syncExpandLabel();
  }

  function updateFilters(query, status) {
    activeTask = null;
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
      officeSlug: groups.find(group => group.cards.some(card =>
        card.element.dataset.windowId === windowId))?.slug,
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
    const loads = [];
    if (Array.isArray(saved.expanded)) {
      for (const group of groups) {
        const open = saved.expanded.includes(group.slug) || group.slug === saved.officeSlug;
        setOfficeExpanded(group, open);
        if (open) loads.push(loadOffice(group));
      }
    }
    await Promise.all(loads);
    const clickedGroup = groups.find(group => group.slug === saved.officeSlug ||
      group.cards.some(card => card.element.dataset.windowId === saved.windowId));
    if (clickedGroup) {
      setOfficeExpanded(clickedGroup, true);
      await loadOffice(clickedGroup);
    }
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

  function setFilterPanelOpen(open, focus = false) {
    if (!filterPanel || !filterToggle) return;
    filterPanel.hidden = !open;
    filterToggle.setAttribute('aria-expanded', String(open));
    if (open && focus) {
      filterPanel.querySelector('.quick-tasks [data-task], .chip-row input:not([hidden])')?.focus();
    }
  }

  function syncScrollControls() {
    if (backToTop) backToTop.hidden = scrollY <= innerHeight * 1.5;
    if (bar) bar.classList.toggle('is-stuck', bar.getBoundingClientRect().top <= 0);
  }

  function handleCardClick(event) {
    const toggle = event.target.closest('.office-toggle');
    if (toggle) {
      const group = groups.find(item => item.toggle === toggle);
      const open = group.list.hidden;
      setOfficeExpanded(group, open, true);
      if (open) showOfficeHours(group);
      else window.iskoHoursToast?.hide(group.slug);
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

  async function revealOffice(group, announce = false) {
    if (group.element.hidden) updateFilters('', '');
    setOfficeExpanded(group, true, true);
    await loadOffice(group);
    group.element.scrollIntoView({
      block: 'start',
      behavior: reducedMotion.matches ? 'instant' : 'smooth'
    });
    group.toggle.focus({ preventScroll: true });
    if (announce && jumpStatus) jumpStatus.textContent = t('jumpAnnouncement', group.element.dataset.office);
    syncExpandLabel();
  }

  function jumpToOffice() {
    const group = groups.find(item => item.slug === jump.value);
    if (!group) return;
    void revealOffice(group, true);
    showOfficeHours(group);
  }

  function showOfficeHours(group) {
    const data = group.element.dataset;
    window.iskoHoursToast?.show({ key: group.slug, office: data.office, hours: data.hours, openDays: data.openDays });
  }

  function revealHashOffice() {
    const group = groups.find(item => `#office-${item.slug}` === location.hash);
    if (group) void revealOffice(group);
    return !!group;
  }

  let cardsEtag = null;

  async function refreshCards() {
    const response = await fetch(container.dataset.cardsUrl, {
      cache: 'no-store',
      headers: cardsEtag ? { 'If-None-Match': cardsEtag } : {}
    });
    if (!response.ok && response.status !== 304) throw new Error(`HTTP ${response.status}`);
    officeGeneration++;
    if (response.status !== 304) {
      const html = await response.text();
      for (const group of groups) expansion[group.slug] = !group.list.hidden;
      container.innerHTML = html;
      window.iskoApplyToasts?.();
      indexCards();
      applyFilters(false);
      cardsEtag = response.headers.get('ETag');
    }
    await Promise.all(groups.filter(group => !group.element.hidden && !group.list.hidden)
      .map(group => loadOffice(group, true)));
  }

  for (const input of [search, sidebarSearch].filter(Boolean)) {
    input.addEventListener('input', () => {
      clearTimeout(searchDebounce);
      searchDebounce = setTimeout(() => updateFilters(input.value, state.status), 120);
    });
  }
  for (const input of [...radios, sidebarStatus].filter(Boolean)) {
    input.addEventListener('change', () => updateFilters(state.query, input.value));
  }
  for (const button of document.querySelectorAll('.quick-tasks [data-task]')) {
    button.addEventListener('click', () => {
      clearTimeout(searchDebounce);
      activeTask = button.dataset.task;
      filteredExpansion = {};
      state.query = '';
      state.status = '';
      syncControls();
      applyFilters();
      syncUrl();
      setFilterPanelOpen(false);
      filterToggle?.focus();
    });
  }
  filterToggle?.addEventListener('click', () => {
    const open = filterToggle.getAttribute('aria-expanded') !== 'true';
    setFilterPanelOpen(open, open);
  });
  filterClear?.addEventListener('click', () => {
    clearTimeout(searchDebounce);
    updateFilters('', '');
    search?.focus();
  });
  document.addEventListener('click', event => {
    if (filterPanel && !filterPanel.hidden &&
        !event.target.closest('#board-filter-panel, #board-filter-toggle')) {
      setFilterPanelOpen(false);
    }
  });
  document.addEventListener('keydown', event => {
    if (event.key !== 'Escape' || !filterPanel || filterPanel.hidden) return;
    setFilterPanelOpen(false);
    filterToggle?.focus();
  });
  container.addEventListener('click', handleCardClick);
  expand?.addEventListener('click', toggleAllOffices);
  jump?.addEventListener('change', jumpToOffice);
  if (bar && 'ResizeObserver' in window) {
    new ResizeObserver(() => {
      document.documentElement.style.setProperty('--board-bar-height', `${bar.offsetHeight + 12}px`);
    }).observe(bar);
  }
  window.addEventListener('scroll', syncScrollControls, { passive: true });
  window.addEventListener('pagehide', () => saveBoardPosition());
  window.addEventListener('pageshow', event => {
    if (event.persisted) restoreBoardPosition();
  });
  window.addEventListener('popstate', () => {
    const filters = readFiltersFromUrl();
    updateFilters(filters.query, filters.status);
  });
  window.addEventListener('hashchange', revealHashOffice);

  placeJump();
  indexCards();
  syncControls();
  applyFilters();
  syncUrl();
  if (!revealHashOffice()) void restoreBoardPosition();
  syncScrollControls();
  window.iskoStatusRefresh(refreshCards, () => Math.random() * 5000);
})();
