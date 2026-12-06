(() => {
  const container = document.getElementById('admin-window-statuses');
  if (!container) return;

  window.iskoStatusRefresh(async () => {
    const response = await fetch(container.dataset.statusesUrl, {
      cache: 'no-store', redirect: 'error', credentials: 'same-origin'
    });
    if (!response.ok || response.headers.get('X-Admin-Window-Statuses') !== '1')
      throw new Error(`Admin status refresh rejected: HTTP ${response.status}`);

    const fragment = document.createElement('template');
    fragment.innerHTML = await response.text();
    const incoming = new Map(Array.from(fragment.content.querySelectorAll('[data-window-status-id]'))
      .map(region => [region.dataset.windowStatusId, region]));
    container.querySelectorAll('[data-window-status-id]').forEach(region => {
      const replacement = incoming.get(region.dataset.windowStatusId);
      if (replacement) region.replaceWith(replacement);
      else {
        // Deleted or no-longer-returned rows must not retain a public active status.
        region.replaceChildren();
        for (const [text, className] of [
          ['Office status', 'small fw-bold mb-1'],
          ['Not on public board', 'small text-muted mb-2'],
          ['Student queue', 'small fw-bold mb-1'],
          ['Not on public board', 'small text-muted mb-0']
        ]) {
          const message = document.createElement('p');
          message.className = className;
          message.textContent = text;
          region.append(message);
        }
      }
    });
  });
})();
