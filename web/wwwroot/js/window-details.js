// Keep the server-side fallback and accept only same-origin board destinations.
(() => {
  const link = document.querySelector('.back-link');
  if (!link) return;
  try {
    const saved = JSON.parse(sessionStorage.getItem('ic-board-return'));
    if (!saved?.url) return;
    const url = new URL(saved.url, location.origin);
    if (url.origin === location.origin && (url.pathname === '/' || url.pathname === '/Board' || url.pathname === '/Board/Index'))
      link.href = url.pathname + url.search;
  } catch { /* The ordinary board link works when storage is unavailable. */ }
})();
