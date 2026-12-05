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

  // One request at a time: a call made while a fetch is running marks that
  // another one is needed and it runs as soon as the current one finishes.
  async function refresh() {
    if (inFlight) { pending = true; return; }
    inFlight = true;
    try {
      const res = await fetch(cardsUrl, { cache: 'no-store' });
      if (res.ok) container.innerHTML = await res.text();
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
