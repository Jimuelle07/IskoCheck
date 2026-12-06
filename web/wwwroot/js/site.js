// Desktop sidebar: the logo button collapses it to icons only; the choice is remembered.
(() => {
  const shell = document.querySelector('.app-shell');
  const toggle = document.getElementById('sidebar-toggle');
  if (!shell || !toggle) return;
  const filterToggle = document.getElementById('sidebar-board-toggle');
  const filterForm = document.getElementById('sidebar-board-form');
  const search = document.getElementById('sidebar-board-search');
  const status = document.getElementById('sidebar-board-status');
  const onBoard = !!document.getElementById('board-cards');
  let filterOpen = false;
  let focusTimer;

  const syncDisclosure = () => {
    if (onBoard) {
      filterToggle.removeAttribute('aria-expanded');
      filterToggle.removeAttribute('aria-controls');
      filterForm.hidden = true;
      filterForm.inert = true;
      return;
    }
    const open = filterOpen && !filterToggle.hidden && !shell.classList.contains('sidebar-collapsed');
    filterForm.classList.toggle('is-open', open);
    filterForm.inert = !open;
    filterToggle.setAttribute('aria-expanded', String(open));
    filterToggle.classList.toggle('active', open);
  };

  const KEY = 'ic-sidebar-collapsed';
  const apply = (collapsed) => {
    shell.classList.toggle('sidebar-collapsed', collapsed);
    toggle.setAttribute('aria-expanded', String(!collapsed));
    toggle.title = collapsed ? 'Expand menu' : 'Collapse menu';
    syncDisclosure();
  };

  // Restore without animating, then re-enable transitions on the next frame.
  shell.classList.add('sidebar-preload');
  apply(localStorage.getItem(KEY) === '1');
  setTimeout(() => shell.classList.remove('sidebar-preload'), 50);

  toggle.addEventListener('click', () => {
    const collapsed = !shell.classList.contains('sidebar-collapsed');
    apply(collapsed);
    localStorage.setItem(KEY, collapsed ? '1' : '0');
  });

  const params = new URL(window.location.href).searchParams;
  search.value = params.get('q') || '';
  status.value = params.get('status') || '';
  filterOpen = !!(search.value.trim() || (params.get('status') || '').trim());
  filterForm.hidden = false;
  if (!document.getElementById('board-cards')) filterToggle.hidden = false;
  syncDisclosure();
  new MutationObserver(syncDisclosure).observe(filterToggle, { attributes: true, attributeFilter: ['hidden'] });
  filterToggle.addEventListener('click', () => {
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
      apply(false);
      localStorage.setItem(KEY, '0');
    }
    syncDisclosure();
    if (filterOpen) {
      const duration = window.matchMedia('(prefers-reduced-motion: reduce)').matches ? 0
        : parseFloat(getComputedStyle(shell).getPropertyValue('--ic-sidebar-dur')) + 100;
      focusTimer = setTimeout(() => {
        if (!filterForm.inert) search.focus({ preventScroll: true });
      }, duration);
    }
  });
})();


(() => {
  document.addEventListener('submit', (e) => {
    const form = e.target.closest('form[data-confirm]');
    if (!form) return;
    if (!confirm(form.dataset.confirm)) e.preventDefault();
  });
})();
