(() => {
  'use strict';

  const main = document.getElementById('main');
  const status = document.getElementById('nav-status');
  if (!main || !status) return;

  let pendingTimer;
  let safetyTimer;
  let root;
  let focusedElement;

  const reset = () => {
    clearTimeout(pendingTimer);
    clearTimeout(safetyTimer);
    if (root) root.remove();
    root = null;
    main.removeAttribute('aria-busy');
    main.classList.remove('is-loading');
    status.textContent = '';
    if (focusedElement && focusedElement.isConnected) focusedElement.focus({ preventScroll: true });
    focusedElement = null;
  };

  const templateFor = (path) => {
    if (/^\/Account\/Logout\/?$/i.test(path)) return 'sk-board';
    if (path === '/' || /^\/Board(?:\/|$)/i.test(path)) return 'sk-board';
    if (/^\/Window\/\d+(?:\/|$)/i.test(path)) return 'sk-details';
    if (/^\/Admin\/[^/]+(?:\/Index)?\/?$/i.test(path) || /^\/Rep\/?$/i.test(path)) return 'sk-table';
    return 'sk-form';
  };

  const schedule = (url, event, title = '') => {
    reset();
    pendingTimer = setTimeout(() => {
      if (event.defaultPrevented) return;
      const activeElement = document.activeElement;
      if (main.contains(activeElement)) focusedElement = activeElement;
      const template = document.getElementById(templateFor(url.pathname));
      root = document.createElement('div');
      root.className = 'skeleton-root';
      root.setAttribute('aria-hidden', 'true');
      root.appendChild(template.content.cloneNode(true));
      const heading = root.querySelector('[data-sk-title]');
      if (heading && title) {
        heading.textContent = title;
        heading.classList.add('sk-title-filled');
      }
      const progress = document.createElement('div');
      progress.className = 'sk-progress';
      root.insertBefore(progress, root.firstChild);
      main.insertBefore(root, main.firstChild);
      main.setAttribute('aria-busy', 'true');
      main.classList.add('is-loading');
      status.textContent = 'Loading…';
    }, 300);
    safetyTimer = setTimeout(reset, 15000);
  };

  const modified = (event) => event.ctrlKey || event.metaKey || event.shiftKey || event.altKey;
  const outsideTarget = (target) => target && target.toLowerCase() !== '_self';
  const baseTarget = () => {
    const base = document.querySelector('base[target]');
    return base ? base.getAttribute('target') : '';
  };
  const destination = (href) => {
    if (/^(?:#|mailto:|tel:|javascript:)/i.test(href.trim())) return null;
    const url = new URL(href, document.baseURI);
    return url.origin === location.origin ? url : null;
  };

  document.addEventListener('click', (event) => {
    if (event.defaultPrevented || event.button !== 0 || modified(event)) return;
    const link = event.target instanceof Element ? event.target.closest('a[href]') : null;
    if (!link || link.closest('[data-no-skeleton]') || link.hasAttribute('download')) return;
    const target = link.getAttribute('target') || baseTarget();
    if (outsideTarget(target)) return;
    const url = destination(link.getAttribute('href'));
    if (!url) return;
    if (url.pathname === location.pathname && url.search === location.search && (url.hash || link.getAttribute('href').trim().endsWith('#'))) return;
    const card = link.closest('.window-card');
    const label = link.closest('.side-nav, .dropdown-menu') ? (link.querySelector('.side-label') || link).textContent.trim() : '';
    const title = card ? ((card.querySelector('.title-name') || {}).textContent || '').trim() : label;
    schedule(url, event, title);
  });

  window.addEventListener('submit', (event) => {
    if (event.defaultPrevented || modified(event)) return;
    const form = event.target;
    const submitter = event.submitter;
    if (!(form instanceof HTMLFormElement) || form.closest('[data-no-skeleton]') ||
        (submitter && submitter.closest('[data-no-skeleton]'))) return;
    const override = (name) => submitter && submitter.hasAttribute('form' + name)
      ? submitter.getAttribute('form' + name) : form.getAttribute(name);
    const target = override('target') || baseTarget();
    if (outsideTarget(target) || (override('method') || '').toLowerCase() === 'dialog') return;
    const url = destination(override('action') || location.href);
    if (!url) return;
    queueMicrotask(() => {
      if (!event.defaultPrevented) schedule(url, event);
    });
  });

  window.addEventListener('pageshow', (event) => {
    if (event.persisted) reset();
  });
})();
