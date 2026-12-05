// Desktop sidebar: the logo button collapses it to icons only; the choice is remembered.
(() => {
  const shell = document.querySelector('.app-shell');
  const toggle = document.getElementById('sidebar-toggle');
  if (!shell || !toggle) return;

  const KEY = 'ic-sidebar-collapsed';
  const apply = (collapsed) => {
    shell.classList.toggle('sidebar-collapsed', collapsed);
    toggle.setAttribute('aria-expanded', String(!collapsed));
    toggle.title = collapsed ? 'Expand menu' : 'Collapse menu';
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
})();

// Board filters require JavaScript; offboard they submit a normal GET navigation.
(() => {
  const form = document.getElementById('sidebar-board-form');
  if (form && !document.getElementById('board-cards')) form.hidden = false;
})();

(() => {
  document.addEventListener('submit', (e) => {
    const form = e.target.closest('form[data-confirm]');
    if (!form) return;
    if (!confirm(form.dataset.confirm)) e.preventDefault();
  });
})();
