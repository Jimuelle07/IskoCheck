// Public board live refresh (D3). The server owns all markup: this script only
// refetches GET /Board/Cards and swaps the fragment. A SignalR event triggers a
// debounced refetch; a 60-second timer refetches regardless of socket state.
(() => {
  const container = document.getElementById('board-cards');
  if (!container) return;

  const cardsUrl = container.dataset.cardsUrl;
  const DEBOUNCE_MS = 1000;
  const REFRESH_MS = 60000;
  const RESTART_MS = 10000;

  let debounceTimer = null;
  let inFlight = false;
  let pending = false;

  // One state drives both sets of controls and survives replacement of the cards.
  const searchWrap = document.getElementById('board-search-wrap');
  const searchInput = document.getElementById('board-search');
  const statusInput = document.getElementById('board-status');
  const searchEmpty = document.getElementById('board-search-empty');
  const sidebarForm = document.getElementById('sidebar-board-form');
  const searchInputs = [searchInput, document.getElementById('sidebar-board-search')].filter(Boolean);
  const statusInputs = [statusInput, document.getElementById('sidebar-board-status')].filter(Boolean);
  const validStatus = value => Array.from(statusInput.options).some(option => option.value === value) ? value : '';
  const params = new URL(window.location.href).searchParams;
  const state = { query: (params.get('q') || '').trim(), status: validStatus(params.get('status') || '') };

  function syncControls() {
    searchInputs.forEach(input => { input.value = state.query; });
    statusInputs.forEach(input => { input.value = state.status; });
  }

  function syncUrl() {
    const url = new URL(window.location.href);
    if (state.query) url.searchParams.set('q', state.query);
    else url.searchParams.delete('q');
    if (state.status) url.searchParams.set('status', state.status);
    else url.searchParams.delete('status');
    if (url.href !== window.location.href) window.history.replaceState(null, '', url);
  }

  function applyFilter() {
    const groups = container.querySelectorAll('.office-group');
    searchWrap.hidden = groups.length === 0;
    if (sidebarForm) sidebarForm.hidden = groups.length === 0;
    if (groups.length === 0) {
      searchEmpty.hidden = true;
      searchEmpty.textContent = '';
      return;
    }
    const q = state.query.toLowerCase();
    let shown = 0;
    groups.forEach(group => {
      const officeHit = !q || (group.dataset.office || '').toLowerCase().includes(q);
      let count = 0;
      group.querySelectorAll('.window-card').forEach(card => {
        const hit = (officeHit || (card.dataset.search || '').toLowerCase().includes(q))
          && (!state.status || card.classList.contains(`state-${state.status}`));
        card.hidden = !hit;
        if (hit) count++;
      });
      group.hidden = count === 0;
      group.querySelector('.office-head span').textContent = `${count} ${count === 1 ? 'window' : 'windows'}`;
      shown += count;
    });
    searchEmpty.hidden = (!q && !state.status) || shown > 0;
    const queryText = state.query ? ` matching "${state.query}"` : '';
    const statusText = state.status ? ` with office status "${statusInput.selectedOptions[0].textContent}"` : '';
    searchEmpty.textContent = searchEmpty.hidden ? '' : `No office or window${queryText}${statusText}.`;
  }

  searchInputs.forEach(input => input.addEventListener('input', () => {
    state.query = input.value.trim();
    // Keep the active field untouched so typing spaces and caret movement stay natural.
    searchInputs.forEach(other => { if (other !== input) other.value = input.value; });
    applyFilter();
    syncUrl();
  }));
  statusInputs.forEach(input => input.addEventListener('change', () => {
    state.status = validStatus(input.value);
    statusInputs.forEach(other => { other.value = state.status; });
    applyFilter();
    syncUrl();
  }));
  if (sidebarForm) {
    sidebarForm.addEventListener('submit', event => {
      event.preventDefault(); // In-place filtering must not trigger the navigation skeleton.
      applyFilter();
      syncUrl();
    });
  }
  syncControls();
  applyFilter();
  syncUrl();

  // One request at a time: a call made while a fetch is running marks that
  // another one is needed and it runs as soon as the current one finishes.
  async function refresh() {
    if (inFlight) { pending = true; return; }
    inFlight = true;
    try {
      const res = await fetch(cardsUrl, { cache: 'no-store' });
      if (res.ok) { container.innerHTML = await res.text(); applyFilter(); }
      else console.warn(`Board refresh failed: HTTP ${res.status}`);
    } catch {
      // Offline or server down: keep the current cards; the next tick or event retries.
      console.warn('Board refresh failed: no connection');
    } finally {
      inFlight = false;
      if (pending) { pending = false; refresh(); }
    }
  }

  // Only the last event of a burst inside the window triggers a fetch.
  function scheduleRefresh() {
    clearTimeout(debounceTimer);
    debounceTimer = setTimeout(refresh, DEBOUNCE_MS);
  }

  setInterval(refresh, REFRESH_MS);

  if (!window.signalR) {
    console.warn('SignalR client not loaded; the board refreshes every 60 seconds only');
    return;
  }

  const conn = new signalR.HubConnectionBuilder()
    .withUrl('/hubs/status')
    .withAutomaticReconnect()
    .configureLogging(signalR.LogLevel.Warning)
    .build();

  conn.on('windowUpdated', scheduleRefresh);
  conn.on('suspensionChanged', scheduleRefresh);
  conn.onreconnected(() => refresh()); // catch up on anything missed while offline

  // withAutomaticReconnect neither retries a failed first start nor keeps
  // trying after its schedule ends; this loop covers both. A successful
  // restart also refetches, because events may have been missed meanwhile.
  let connectedOnce = false;
  function start() {
    conn.start()
      .then(() => {
        if (connectedOnce) refresh();
        connectedOnce = true;
      })
      .catch(() => setTimeout(start, RESTART_MS));
  }
  conn.onclose(() => setTimeout(start, RESTART_MS));
  start();
})();
