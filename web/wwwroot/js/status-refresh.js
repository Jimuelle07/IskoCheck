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

  // The Vercel rewrite strips WebSocket upgrades, so skip the doomed attempt there; no SSE (buffered by proxies).
  const transport = location.hostname.endsWith('.vercel.app')
    ? signalR.HttpTransportType.LongPolling
    : signalR.HttpTransportType.WebSockets | signalR.HttpTransportType.LongPolling;
  const connection = new signalR.HubConnectionBuilder()
    .withUrl('/hubs/status', { transport })
    .withAutomaticReconnect()
    .configureLogging(signalR.LogLevel.Warning)
    .build();
  connection.on('windowUpdated', scheduleRefresh);
  connection.on('suspensionChanged', scheduleRefresh);
  connection.on('boardChanged', scheduleRefresh);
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
