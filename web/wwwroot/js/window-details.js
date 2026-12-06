// Window details: restores the same-origin board return link, retaining the server fallback.
(() => {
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
