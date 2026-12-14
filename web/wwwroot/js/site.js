// Shared layout: remembers the desktop sidebar and manages its board-search disclosure.
// Confirmation prompts also apply to forms on admin and rep pages.
(() => {
  const shell = document.querySelector('.app-shell');
  const toggle = document.getElementById('sidebar-toggle');
  if (!shell || !toggle) return;
  const filterToggle = document.getElementById('sidebar-board-toggle');
  const filterForm = document.getElementById('sidebar-board-form');
  const search = document.getElementById('sidebar-board-search');
  const status = document.getElementById('sidebar-board-status');
  const onBoard = !!document.getElementById('board-cards');
  const storageKey = 'ic-sidebar-collapsed';

  let filterOpen = false;
  let focusTimer;
  let expandTimer;

  function syncDisclosure() {
    if (onBoard) {
      filterToggle.removeAttribute('aria-expanded');
      filterToggle.removeAttribute('aria-controls');
      filterForm.hidden = true;
      filterForm.inert = true;
      return;
    }
    const open = filterOpen && !filterToggle.hidden &&
      !shell.classList.contains('sidebar-collapsed');
    filterForm.classList.toggle('is-open', open);
    filterForm.inert = !open;
    filterToggle.setAttribute('aria-expanded', String(open));
    filterToggle.classList.toggle('active', open);
  }

  function sidebarDuration() {
    return window.matchMedia('(prefers-reduced-motion: reduce)').matches ? 0
      : parseFloat(getComputedStyle(shell).getPropertyValue('--ic-sidebar-dur')) || 0;
  }

  function setSidebarCollapsed(collapsed, animate = true) {
    clearTimeout(expandTimer);
    // Keep the rail layout until the width has finished growing; labels then fade in.
    const expanding = animate && !collapsed && shell.classList.contains('sidebar-collapsed');
    shell.classList.toggle('sidebar-expanding', expanding);
    if (expanding) {
      expandTimer = setTimeout(() => shell.classList.remove('sidebar-expanding'), sidebarDuration() + 20);
    }
    shell.classList.toggle('sidebar-collapsed', collapsed);
    toggle.setAttribute('aria-expanded', String(!collapsed));
    toggle.title = collapsed ? 'Expand menu' : 'Collapse menu';
    syncDisclosure();
  }

  function focusSearchAfterExpansion() {
    const duration = sidebarDuration() + 200;
    // Wait until the disclosure is visible so focus does not land in clipped content.
    focusTimer = setTimeout(() => {
      if (!filterForm.inert) search.focus({ preventScroll: true });
    }, duration);
  }

  function toggleFilters() {
    if (onBoard) {
      const boardSearch = document.getElementById('board-search');
      boardSearch.scrollIntoView({ block: 'nearest', behavior: 'instant' });
      boardSearch.focus({ preventScroll: true });
      return;
    }
    clearTimeout(focusTimer);
    const collapsed = shell.classList.contains('sidebar-collapsed');
    filterOpen = collapsed || !filterOpen;
    if (collapsed) {
      setSidebarCollapsed(false);
      localStorage.setItem(storageKey, '0');
    }
    syncDisclosure();
    if (filterOpen) focusSearchAfterExpansion();
  }

  function initSidebarFilters() {
    const params = new URL(window.location.href).searchParams;
    search.value = params.get('q') || '';
    status.value = params.get('status') || '';
    filterOpen = !!(search.value.trim() || (params.get('status') || '').trim());
    filterForm.hidden = false;
    if (!onBoard) filterToggle.hidden = false;
    syncDisclosure();
  }

  toggle.addEventListener('click', () => {
    const collapsed = !shell.classList.contains('sidebar-collapsed');
    setSidebarCollapsed(collapsed);
    localStorage.setItem(storageKey, collapsed ? '1' : '0');
  });
  filterToggle.addEventListener('click', toggleFilters);

  // Suppress the initial transition so restoring the saved preference does not flash.
  shell.classList.add('sidebar-preload');
  setSidebarCollapsed(localStorage.getItem(storageKey) === '1', false);
  setTimeout(() => shell.classList.remove('sidebar-preload'), 50);
  initSidebarFilters();
  new MutationObserver(syncDisclosure).observe(filterToggle, {
    attributes: true,
    attributeFilter: ['hidden']
  });
})();

// Suspension notification: dismissing hides it for this browser session until a new suspension is posted.
(() => {
  const storageKey = 'ic-toast-dismissed';
  const dismissed = () => {
    try { return sessionStorage.getItem(storageKey); } catch { return null; }
  };

  let settleTimer;

  function applyToasts() {
    const key = dismissed();
    let shown = false;
    for (const toast of document.querySelectorAll('.ic-toast[data-toast-key]')) {
      const hide = key !== null && toast.dataset.toastKey === key;
      toast.classList.toggle('is-dismissed', hide);
      shown ||= !hide && !toast.hidden;
    }
    // Live refreshes re-render the notification; only its first appearance slides in.
    if (shown) settleTimer ??= setTimeout(() => document.documentElement.classList.add('toast-settled'), 600);
  }

  document.addEventListener('click', event => {
    const button = event.target.closest('[data-toast-dismiss]');
    const toast = button?.closest('.ic-toast');
    if (!toast) return;
    try { sessionStorage.setItem(storageKey, toast.dataset.toastKey || ''); } catch { /* storage blocked: hide for this page only */ }
    toast.classList.add('is-dismissed');
    document.getElementById('main')?.focus({ preventScroll: true });
  });

  window.iskoApplyToasts = applyToasts;
  applyToasts();
})();

(() => {
  document.addEventListener('submit', event => {
    const form = event.target.closest('form[data-confirm]');
    if (!form) return;
    if (!confirm(form.dataset.confirm)) event.preventDefault();
  });
})();
