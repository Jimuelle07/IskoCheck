// Admin windows page: refreshes only the public-status regions of existing rows.
(() => {
  const container = document.getElementById('admin-window-statuses');
  if (!container) return;

  function renderUnavailableStatus(region) {
    // Deleted or no-longer-returned rows must not retain a public active status.
    region.replaceChildren();
    const { textOfficeStatus, textStudentQueue, textNotOnBoard } = container.dataset;
    for (const [text, className] of [
      [textOfficeStatus, 'small fw-bold mb-1'],
      [textNotOnBoard, 'small text-muted mb-2'],
      [textStudentQueue, 'small fw-bold mb-1'],
      [textNotOnBoard, 'small text-muted mb-0']
    ]) {
      const message = document.createElement('p');
      message.className = className;
      message.textContent = text;
      region.append(message);
    }
  }

  function applyStatuses(statusFragment) {
    const incoming = new Map(
      Array.from(statusFragment.querySelectorAll('[data-window-status-id]'))
        .map(region => [region.dataset.windowStatusId, region])
    );
    for (const region of container.querySelectorAll('[data-window-status-id]')) {
      const replacement = incoming.get(region.dataset.windowStatusId);
      if (replacement) region.replaceWith(replacement);
      else renderUnavailableStatus(region);
    }
  }

  async function refreshStatuses() {
    const response = await fetch(container.dataset.statusesUrl, {
      cache: 'no-store',
      redirect: 'error',
      credentials: 'same-origin'
    });
    if (!response.ok || response.headers.get('X-Admin-Window-Statuses') !== '1') {
      throw new Error(`Admin status refresh rejected: HTTP ${response.status}`);
    }
    const template = document.createElement('template');
    template.innerHTML = await response.text();
    applyStatuses(template.content);
  }

  window.iskoStatusRefresh(refreshStatuses);
})();
