// Board and admin pages: coalesces live status events and periodic refreshes.
window.iskoStatusRefresh = function (update, eventDelay = () => 1000) {
  let debounceTimer = null;
  let inFlight = false;
  let pending = false;

  async function refresh() {
    if (inFlight) {
      pending = true;
      return;
    }
    inFlight = true;
    try {
      await update();
    } catch (error) {
      // Keep current markup on HTTP, authentication or network failure.
      console.warn('Status refresh failed', error);
    } finally {
      inFlight = false;
      if (pending) {
        pending = false;
        refresh();
      }
    }
  }

  function scheduleRefresh() {
    clearTimeout(debounceTimer);
    debounceTimer = setTimeout(refresh, eventDelay());
  }

  setInterval(refresh, 60000);
  if (!window.signalR) {
    console.warn('SignalR client not loaded; status refreshes every 60 seconds only');
    return;
  }

  const connection = new signalR.HubConnectionBuilder()
    // No SSE: the Vercel rewrite buffers it; WebSockets do not pass the rewrite, so long polling is the fallback.
    .withUrl('/hubs/status', { transport: signalR.HttpTransportType.WebSockets | signalR.HttpTransportType.LongPolling })
    .withAutomaticReconnect()
    .configureLogging(signalR.LogLevel.Warning)
    .build();
  connection.on('windowUpdated', scheduleRefresh);
  connection.on('suspensionChanged', scheduleRefresh);
  connection.onreconnected(() => refresh());

  // Automatic reconnect does not retry an initial start or an exhausted schedule.
  let connectedOnce = false;
  function start() {
    connection.start()
      .then(() => {
        if (connectedOnce) refresh();
        connectedOnce = true;
      })
      .catch(() => setTimeout(start, 10000));
  }
  connection.onclose(() => setTimeout(start, 10000));
  start();
};
