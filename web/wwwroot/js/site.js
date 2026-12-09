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

  function setSidebarCollapsed(collapsed) {
    shell.classList.toggle('sidebar-collapsed', collapsed);
    toggle.setAttribute('aria-expanded', String(!collapsed));
    toggle.title = collapsed ? 'Expand menu' : 'Collapse menu';
    syncDisclosure();
  }

  function focusSearchAfterExpansion() {
    const reducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)');
    const duration = reducedMotion.matches ? 0
      : parseFloat(getComputedStyle(shell).getPropertyValue('--ic-sidebar-dur')) + 100;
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
  setSidebarCollapsed(localStorage.getItem(storageKey) === '1');
  setTimeout(() => shell.classList.remove('sidebar-preload'), 50);
  initSidebarFilters();
  new MutationObserver(syncDisclosure).observe(filterToggle, {
    attributes: true,
    attributeFilter: ['hidden']
  });
})();

(() => {
  document.addEventListener('submit', event => {
    const form = event.target.closest('form[data-confirm]');
    if (!form) return;
    if (!confirm(form.dataset.confirm)) event.preventDefault();
  });
})();
