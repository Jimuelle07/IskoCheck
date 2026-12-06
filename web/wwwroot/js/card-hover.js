// One tooltip and delegated events survive the live board fragment replacement.
(() => {
  const board = document.getElementById('board-cards');
  const tooltip = document.getElementById('card-tooltip');
  if (!board || !tooltip) return;
  const fine = matchMedia('(hover: hover) and (pointer: fine)');
  const reduced = matchMedia('(prefers-reduced-motion: reduce)');
  let card = null;
  let mode = null;
  let x = 0;
  let y = 0;
  let frame = 0;
  let timer;
  let pointerInsideViewport = false;
  let pointerInsideBoard = false;
  let pendingTarget = null;
  let dismissed = null;

  const visible = target => target && target.isConnected && !target.closest('[hidden]');
  const text = selector => card.querySelector(selector)?.textContent.trim() || '';
  function hide() {
    clearTimeout(timer);
    cancelAnimationFrame(frame);
    frame = 0;
    card?.classList.remove('card-pointer-active');
    card = null;
    mode = null;
    tooltip.classList.remove('is-visible');
  }

  function position() {
    if (!visible(card) || !fine.matches) { hide(); return; }
    const rect = card.getBoundingClientRect();
    const anchored = mode === 'keyboard' || reduced.matches;
    let left = anchored ? rect.right + 16 : x + 16;
    let top = anchored ? rect.top : y + 16;
    const width = tooltip.offsetWidth;
    const height = tooltip.offsetHeight;
    if (left + width > innerWidth - 12) left = anchored ? rect.right - width - 16 : x - width - 16;
    if (top + height > innerHeight - 12) top = anchored ? rect.bottom - height : y - height - 16;
    tooltip.style.setProperty('--tooltip-x', `${Math.max(12, Math.min(left, innerWidth - width - 12))}px`);
    tooltip.style.setProperty('--tooltip-y', `${Math.max(12, Math.min(top, innerHeight - height - 12))}px`);
    if (mode === 'pointer' && !reduced.matches) {
      card.style.setProperty('--mx', `${x - rect.left}px`);
      card.style.setProperty('--my', `${y - rect.top}px`);
      card.classList.add('card-pointer-active');
    }
  }

  function content() {
    if (!card) return;
    tooltip.replaceChildren();
    tooltip.style.setProperty('--tooltip-state', getComputedStyle(card).getPropertyValue('--state-fg'));
    const heading = document.createElement('div');
    heading.className = 'card-tooltip-heading';
    const swatch = document.createElement('span');
    swatch.className = 'card-tooltip-swatch';
    heading.append(swatch, document.createTextNode(text('.office-state')));
    tooltip.append(heading);
    const level = text('.student-level');
    const queue = level ? `${level} · ${text('.student-line')}` : text('.student-empty');
    for (const value of [text('.card-explanation'), text('.window-meta'), `Student queue: ${queue}`, text('.student-conflict')]) {
      if (!value) continue;
      const line = document.createElement('p');
      line.textContent = value;
      tooltip.append(line);
    }
  }

  function show() {
    if (!visible(card) || !fine.matches) { hide(); return; }
    content();
    position();
    if (!card) return;
    tooltip.classList.add('is-visible');
  }

  function enter(target, nextMode) {
    hide();
    if (!fine.matches || !visible(target)) return;
    card = target;
    mode = nextMode;
    position();
    if (mode === 'keyboard') show();
    else timer = setTimeout(show, 150);
  }

  function resolvePointer(target) {
    const candidate = target?.closest('.window-card');
    pointerInsideBoard = !!target && board.contains(target);
    const next = pointerInsideBoard && visible(candidate) ? candidate : null;
    // Keep Escape dismissal across fragment replacements of the same window.
    if (dismissed && next?.dataset.windowId !== dismissed.dataset.windowId) dismissed = null;
    if (!fine.matches || !next || dismissed) { hide(); return; }
    if (mode === 'pointer' && next !== card && next.dataset.windowId === card?.dataset.windowId) {
      card.classList.remove('card-pointer-active');
      card = next;
      if (tooltip.classList.contains('is-visible')) content();
      position();
    } else if (next !== card || mode !== 'pointer') enter(next, 'pointer');
    else position();
  }

  function schedulePointer(target = null) {
    pendingTarget = target;
    if (!pointerInsideViewport || !fine.matches) return;
    if (!frame) frame = requestAnimationFrame(() => {
      frame = 0;
      resolvePointer(pendingTarget || document.elementFromPoint(x, y));
    });
  }

  document.addEventListener('pointermove', event => {
    if (event.pointerType === 'touch') return;
    x = event.clientX;
    y = event.clientY;
    pointerInsideViewport = true;
    pointerInsideBoard = board.contains(event.target);
    if (mode === 'keyboard' && !pointerInsideBoard) return;
    schedulePointer(event.target);
  }, { passive: true });
  board.addEventListener('pointerleave', event => {
    if (event.pointerType === 'touch') return;
    pointerInsideBoard = false;
    dismissed = null;
    if (mode !== 'keyboard') hide();
  });
  document.addEventListener('mouseout', event => {
    if (event.relatedTarget !== null) return;
    pointerInsideViewport = false;
    pointerInsideBoard = false;
    dismissed = null;
    if (mode !== 'keyboard') hide();
  });
  board.addEventListener('focusin', event => {
    const link = event.target.closest('.stretched-link');
    if (link?.matches(':focus-visible')) enter(link.closest('.window-card'), 'keyboard');
  });
  board.addEventListener('focusout', () => { if (mode === 'keyboard') hide(); });
  document.addEventListener('pointerdown', hide, { passive: true });
  document.addEventListener('scroll', () => {
    if (mode === 'keyboard') position();
    else if (pointerInsideViewport) schedulePointer();
  }, { capture: true, passive: true });
  document.addEventListener('keydown', event => {
    if (event.key !== 'Escape') return;
    dismissed = card || dismissed;
    hide();
  });
  window.addEventListener('resize', () => {
    if (mode === 'keyboard') position();
    else if (pointerInsideViewport) schedulePointer();
  });
  fine.addEventListener('change', () => {
    hide();
    if (fine.matches && pointerInsideViewport) schedulePointer();
  });
  reduced.addEventListener('change', () => {
    card?.classList.remove('card-pointer-active');
    if (card) position();
  });

  new MutationObserver(() => {
    if (mode !== 'keyboard') {
      if (pointerInsideViewport && (pointerInsideBoard || card || dismissed)) schedulePointer();
      return;
    }
    if (!card) return;
    const id = card.dataset.windowId;
    const replacement = Array.from(board.querySelectorAll('.window-card')).find(item => item.dataset.windowId === id);
    if (!visible(replacement) || !replacement.contains(document.activeElement)) { hide(); return; }
    card = replacement;
    if (tooltip.classList.contains('is-visible')) show();
    else position();
  }).observe(board, { childList: true, subtree: true, attributes: true, attributeFilter: ['hidden'] });
})();
