// Shared layout: shows delayed navigation placeholders for same-origin links and forms.
(() => {
  'use strict';

  const main = document.getElementById('main');
  const status = document.getElementById('nav-status');
  if (!main || !status) return;

  let pendingTimer;
  let safetyTimer;
  let skeletonRoot;
  let focusedElement;

  function isModified(event) {
    return event.ctrlKey || event.metaKey || event.shiftKey || event.altKey;
  }

  function hasOutsideTarget(target) {
    return target && target.toLowerCase() !== '_self';
  }

  function baseTarget() {
    const base = document.querySelector('base[target]');
    return base ? base.getAttribute('target') : '';
  }

  function destination(href) {
    if (/^(?:#|mailto:|tel:|javascript:)/i.test(href.trim())) return null;
    const url = new URL(href, document.baseURI);
    return url.origin === location.origin ? url : null;
  }

  function templateFor(path) {
    if (/^\/Account\/Logout\/?$/i.test(path)) return 'sk-board';
    if (path === '/' || /^\/Board(?:\/|$)/i.test(path)) return 'sk-board';
    if (/^\/Window\/\d+(?:\/|$)/i.test(path)) return 'sk-details';
    if (/^\/Map(?:\/|$)/i.test(path)) return 'sk-map';
    if (/^\/Admin\/[^/]+(?:\/Index)?\/?$/i.test(path) || /^\/Rep\/?$/i.test(path)) {
      return 'sk-table';
    }
    if (/^\/(?:Account|Admin|Rep)(?:\/|$)/i.test(path)) return 'sk-form';
    return 'sk-page';
  }

  function navigationTitle(link) {
    const card = link.closest('.window-card');
    if (card) return (card.querySelector('.title-name')?.textContent || '').trim();
    if (!link.closest('.side-nav, .dropdown-menu')) return '';
    return (link.querySelector('.side-label') || link).textContent.trim();
  }

  function isSamePageAnchor(url, href) {
    return url.pathname === location.pathname && url.search === location.search &&
      (url.hash || href.trim().endsWith('#'));
  }

  function reset() {
    clearTimeout(pendingTimer);
    clearTimeout(safetyTimer);
    if (skeletonRoot) skeletonRoot.remove();
    skeletonRoot = null;
    main.removeAttribute('aria-busy');
    main.classList.remove('is-loading');
    status.textContent = '';
    if (focusedElement && focusedElement.isConnected) {
      focusedElement.focus({ preventScroll: true });
    }
    focusedElement = null;
  }

  function showSkeleton(url, title) {
    const activeElement = document.activeElement;
    if (main.contains(activeElement)) focusedElement = activeElement;
    const template = document.getElementById(templateFor(url.pathname));
    skeletonRoot = document.createElement('div');
    skeletonRoot.className = 'skeleton-root';
    skeletonRoot.setAttribute('aria-hidden', 'true');
    skeletonRoot.appendChild(template.content.cloneNode(true));
    const heading = skeletonRoot.querySelector('[data-sk-title]');
    if (heading && title) {
      heading.textContent = title;
      heading.classList.add('sk-title-filled');
    }
    const progress = document.createElement('div');
    progress.className = 'sk-progress';
    skeletonRoot.insertBefore(progress, skeletonRoot.firstChild);
    main.insertBefore(skeletonRoot, main.firstChild);
    main.setAttribute('aria-busy', 'true');
    main.classList.add('is-loading');
    status.textContent = 'Loading…';
  }

  function schedule(url, event, title = '') {
    reset();
    // Fast navigations should not flash a placeholder; cancelled ones must keep their content.
    pendingTimer = setTimeout(() => {
      if (!event.defaultPrevented) showSkeleton(url, title);
    }, 300);
    safetyTimer = setTimeout(reset, 15000);
  }

  function handleLinkClick(event) {
    if (event.defaultPrevented || event.button !== 0 || isModified(event)) return;
    const link = event.target instanceof Element ? event.target.closest('a[href]') : null;
    if (!link || link.closest('[data-no-skeleton]') || link.hasAttribute('download')) return;
    const target = link.getAttribute('target') || baseTarget();
    if (hasOutsideTarget(target)) return;
    const href = link.getAttribute('href');
    const url = destination(href);
    if (!url || isSamePageAnchor(url, href)) return;
    schedule(url, event, navigationTitle(link));
  }

  function formAttribute(form, submitter, name) {
    if (submitter && submitter.hasAttribute('form' + name)) {
      return submitter.getAttribute('form' + name);
    }
    return form.getAttribute(name);
  }

  function handleSubmit(event) {
    if (event.defaultPrevented || isModified(event)) return;
    const form = event.target;
    const submitter = event.submitter;
    if (!(form instanceof HTMLFormElement) || form.closest('[data-no-skeleton]') ||
        (submitter && submitter.closest('[data-no-skeleton]'))) return;
    const target = formAttribute(form, submitter, 'target') || baseTarget();
    const method = formAttribute(form, submitter, 'method') || '';
    if (hasOutsideTarget(target) || method.toLowerCase() === 'dialog') return;
    const url = destination(formAttribute(form, submitter, 'action') || location.href);
    if (!url) return;
    // Let confirmation and validation handlers cancel submission first.
    queueMicrotask(() => {
      if (!event.defaultPrevented) schedule(url, event);
    });
  }

  document.addEventListener('click', handleLinkClick);
  window.addEventListener('submit', handleSubmit);
  window.addEventListener('pageshow', event => {
    if (event.persisted) reset();
  });
})();
