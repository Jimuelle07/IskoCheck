// Board, admin, and window-detail pages: coalesces live status events and periodic refreshes.
const refreshMessages = {
  en: { paused: 'Live updates paused — refreshing every minute' },
  fil: { paused: 'Live updates naka-pause — nagre-refresh kada minuto' }
};
function refreshText(key) {
  const language = document.documentElement.lang === 'fil' ? 'fil' : 'en';
  return refreshMessages[language][key];
}
window.iskoStatusRefresh = function (update, eventDelay = () => 1000, options = {}) {
  let debounceTimer = null;
  let inFlight = false;
  let pending = false;
  let backstopTimer = null;
  function setBackstop(connected) {
    clearInterval(backstopTimer);
    backstopTimer = setInterval(refresh, connected ? 300000 : 60000);
    if (connectionStatus) connectionStatus.hidden = connected;
  }

  const connectionStatus = document.createElement('p');
  connectionStatus.className = 'live-updates-status';
  connectionStatus.setAttribute('role', 'status');
  connectionStatus.textContent = refreshText('paused');
  // A strip under the phone header, outside its one-row flex layout; without that header, the top of main.
  const header = document.querySelector('.app-header');
  if (header) {
    connectionStatus.classList.add('live-updates-status-bar', 'd-lg-none');
    header.after(connectionStatus);
  } else {
    document.querySelector('.app-main')?.append(connectionStatus);
  }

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

  setBackstop(false);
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
  connection.on('windowUpdated', (windowId) => {
    if (options.windowId == null || Number(windowId) === options.windowId) scheduleRefresh();
  });
  connection.on('suspensionChanged', scheduleRefresh);
  connection.on('boardChanged', scheduleRefresh);
  connection.onreconnecting(() => setBackstop(false));
  connection.onreconnected(() => {
    setBackstop(true);
    refresh();
  });

  // Automatic reconnect does not retry an initial start or an exhausted schedule.
  let connectedOnce = false;
  let startFailed = false;
  function start() {
    connection.start()
      .then(() => {
        setBackstop(true);
        if (startFailed || connectedOnce || options.windowId != null) refresh();
        connectedOnce = true;
      })
      .catch(() => {
        startFailed = true;
        setTimeout(start, 10000);
      });
  }
  connection.onclose(() => {
    setBackstop(false);
    setTimeout(start, 10000);
  });
  start();
};
