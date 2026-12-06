// Shared board/admin scheduling. Each page owns fetching and applying its fragment.
window.iskoStatusRefresh = function (update) {
  let debounceTimer = null;
  let inFlight = false;
  let pending = false;

  async function refresh() {
    if (inFlight) { pending = true; return; }
    inFlight = true;
    try {
      await update();
    } catch (error) {
      // Keep current markup on HTTP, authentication or network failure.
      console.warn('Status refresh failed', error);
    } finally {
      inFlight = false;
      if (pending) { pending = false; refresh(); }
    }
  }

  function scheduleRefresh() {
    clearTimeout(debounceTimer);
    debounceTimer = setTimeout(refresh, 1000);
  }

  setInterval(refresh, 60000);
  if (!window.signalR) {
    console.warn('SignalR client not loaded; status refreshes every 60 seconds only');
    return;
  }

  const conn = new signalR.HubConnectionBuilder()
    .withUrl('/hubs/status')
    .withAutomaticReconnect()
    .configureLogging(signalR.LogLevel.Warning)
    .build();
  conn.on('windowUpdated', scheduleRefresh);
  conn.on('suspensionChanged', scheduleRefresh);
  conn.onreconnected(() => refresh());

  // Automatic reconnect does not retry an initial start or an exhausted schedule.
  let connectedOnce = false;
  function start() {
    conn.start()
      .then(() => {
        if (connectedOnce) refresh();
        connectedOnce = true;
      })
      .catch(() => setTimeout(start, 10000));
  }
  conn.onclose(() => setTimeout(start, 10000));
  start();
};
