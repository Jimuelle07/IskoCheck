// Window details: restores the same-origin board return link, retaining the server fallback.
(() => {
  const report = document.getElementById('live-student-report');
  if (report) {
    const windowId = Number(report.dataset.windowId);
    const reportUrl = new URL(`/Window/${windowId}/StudentReport`, location.origin);
    let lastHtml = report.innerHTML;
    window.iskoStatusRefresh(async () => {
      const response = await fetch(reportUrl, { cache: 'no-store' });
      if (!response.ok) return;
      const html = await response.text();
      if (html === lastHtml) return;
      lastHtml = html;
      report.innerHTML = html;
    }, undefined, { windowId });
  }

  const link = document.querySelector('.back-link');
  if (!link) return;
  try {
    const saved = JSON.parse(sessionStorage.getItem('ic-board-return'));
    if (!saved?.url) return;
    const url = new URL(saved.url, location.origin);
    const boardPaths = ['/', '/Board', '/Board/Index'];
    if (url.origin !== location.origin || !boardPaths.includes(url.pathname)) return;
    link.href = url.pathname + url.search;
  } catch {
    // The ordinary board link works when storage is unavailable.
  }
})();
