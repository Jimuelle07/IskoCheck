// Public board: one tooltip for pointer and keyboard users.
const tooltipMessages = {
  en: { studentQueue: 'Student queue:' },
  fil: { studentQueue: 'Queue ng mga estudyante:' }
};
function tooltipText(key) {
  const language = document.documentElement.lang === 'fil' ? 'fil' : 'en';
  return tooltipMessages[language][key];
}

// Delegation keeps it working when live refresh replaces the cards.
(() => {
  const board = document.getElementById('board-cards');
  const tooltip = document.getElementById('card-tooltip');
  if (!board || !tooltip) return;
  const finePointer = matchMedia('(hover: hover) and (pointer: fine)');
  const reducedMotion = matchMedia('(prefers-reduced-motion: reduce)');

  let activeCard = null;
  let mode = null;
  let pointerX = 0;
  let pointerY = 0;
  let frame = 0;
  let showTimer;
  let pointerInsideViewport = false;
  let pointerInsideBoard = false;
  let pendingTarget = null;
  let dismissedCard = null;

  function isVisible(target) {
    return target && target.isConnected && !target.closest('[hidden]');
  }

  function cardText(selector) {
    return activeCard.querySelector(selector)?.textContent.trim() || '';
  }

  function hideTooltip() {
    clearTimeout(showTimer);
    cancelAnimationFrame(frame);
    frame = 0;
    activeCard?.classList.remove('card-pointer-active');
    activeCard = null;
    mode = null;
    tooltip.classList.remove('is-visible');
  }

  function positionTooltip() {
    if (!isVisible(activeCard) || !finePointer.matches) {
      hideTooltip();
      return;
    }
    const bounds = activeCard.getBoundingClientRect();
    // Following the cursor is not animation, so reduced motion (often on by default in Windows) must not pin it to the card.
    const anchored = mode === 'keyboard';
    let left = anchored ? bounds.right + 16 : pointerX + 16;
    let top = anchored ? bounds.top : pointerY + 16;
    const width = tooltip.offsetWidth;
    const height = tooltip.offsetHeight;
    if (left + width > innerWidth - 12) {
      left = anchored ? bounds.right - width - 16 : pointerX - width - 16;
    }
    if (top + height > innerHeight - 12) {
      top = anchored ? bounds.bottom - height : pointerY - height - 16;
    }
    const clampedLeft = Math.max(12, Math.min(left, innerWidth - width - 12));
    const clampedTop = Math.max(12, Math.min(top, innerHeight - height - 12));
    tooltip.style.setProperty('--tooltip-x', `${clampedLeft}px`);
    tooltip.style.setProperty('--tooltip-y', `${clampedTop}px`);
    if (mode === 'pointer' && !reducedMotion.matches) {
      activeCard.classList.add('card-pointer-active');
    }
  }

  function renderTooltip() {
    if (!activeCard) return;
    tooltip.replaceChildren();
    const stateColor = getComputedStyle(activeCard).getPropertyValue('--state-fg');
    tooltip.style.setProperty('--tooltip-state', stateColor);
    const heading = document.createElement('div');
    heading.className = 'card-tooltip-heading';
    const swatch = document.createElement('span');
    swatch.className = 'card-tooltip-swatch';
    heading.append(swatch, document.createTextNode(cardText('.office-state')));
    tooltip.append(heading);
    const level = cardText('.student-level');
    const queue = level
      ? `${level} · ${cardText('.student-line')}`
      : cardText('.student-empty');
    const lines = [
      cardText('.card-explanation'),
      cardText('.window-meta'),
      queue && `${tooltipText('studentQueue')} ${queue}`,
      cardText('.student-conflict')
    ];
    for (const value of lines) {
      if (!value) continue;
      const paragraph = document.createElement('p');
      paragraph.textContent = value;
      tooltip.append(paragraph);
    }
  }

  function showTooltip() {
    if (!isVisible(activeCard) || !finePointer.matches) {
      hideTooltip();
      return;
    }
    renderTooltip();
    positionTooltip();
    if (!activeCard) return;
    tooltip.classList.add('is-visible');
  }

  function enterCard(target, nextMode) {
    hideTooltip();
    if (!finePointer.matches || !isVisible(target)) return;
    activeCard = target;
    mode = nextMode;
    positionTooltip();
    if (mode === 'keyboard') showTooltip();
    else showTimer = setTimeout(showTooltip, 150);
  }

  function resolvePointer(target) {
    const candidate = target?.closest('.window-card');
    pointerInsideBoard = !!target && board.contains(target);
    const nextCard = pointerInsideBoard && isVisible(candidate) ? candidate : null;
    // Escape dismissal survives replacement of the same window's card.
    if (dismissedCard && nextCard?.dataset.windowId !== dismissedCard.dataset.windowId) {
      dismissedCard = null;
    }
    if (!finePointer.matches || !nextCard || dismissedCard) {
      hideTooltip();
      return;
    }
    const sameWindow = nextCard.dataset.windowId === activeCard?.dataset.windowId;
    if (mode === 'pointer' && nextCard !== activeCard && sameWindow) {
      activeCard.classList.remove('card-pointer-active');
      activeCard = nextCard;
      if (tooltip.classList.contains('is-visible')) renderTooltip();
      positionTooltip();
      return;
    }
    if (nextCard !== activeCard || mode !== 'pointer') {
      enterCard(nextCard, 'pointer');
      return;
    }
    positionTooltip();
  }

  function schedulePointer(target = null) {
    pendingTarget = target;
    if (!pointerInsideViewport || !finePointer.matches || frame) return;
    frame = requestAnimationFrame(() => {
      frame = 0;
      resolvePointer(pendingTarget || document.elementFromPoint(pointerX, pointerY));
    });
  }

  function handlePointerMove(event) {
    if (event.pointerType === 'touch') return;
    pointerX = event.clientX;
    pointerY = event.clientY;
    pointerInsideViewport = true;
    pointerInsideBoard = board.contains(event.target);
    if (mode === 'keyboard' && !pointerInsideBoard) return;
    schedulePointer(event.target);
  }

  function updateTooltipPosition() {
    if (mode === 'keyboard') positionTooltip();
    else if (pointerInsideViewport) schedulePointer();
  }

  function handleBoardMutation() {
    if (mode !== 'keyboard') {
      if (pointerInsideViewport && (pointerInsideBoard || activeCard || dismissedCard)) {
        schedulePointer();
      }
      return;
    }
    if (!activeCard) return;
    const windowId = activeCard.dataset.windowId;
    const replacement = Array.from(board.querySelectorAll('.window-card'))
      .find(card => card.dataset.windowId === windowId);
    if (!isVisible(replacement) || !replacement.contains(document.activeElement)) {
      hideTooltip();
      return;
    }
    activeCard = replacement;
    if (tooltip.classList.contains('is-visible')) showTooltip();
    else positionTooltip();
  }

  document.addEventListener('pointermove', handlePointerMove, { passive: true });
  board.addEventListener('pointerleave', event => {
    if (event.pointerType === 'touch') return;
    pointerInsideBoard = false;
    dismissedCard = null;
    if (mode !== 'keyboard') hideTooltip();
  });
  document.addEventListener('mouseout', event => {
    if (event.relatedTarget !== null) return;
    pointerInsideViewport = false;
    pointerInsideBoard = false;
    dismissedCard = null;
    if (mode !== 'keyboard') hideTooltip();
  });
  board.addEventListener('focusin', event => {
    const link = event.target.closest('.stretched-link');
    if (link?.matches(':focus-visible')) enterCard(link.closest('.window-card'), 'keyboard');
  });
  board.addEventListener('focusout', () => {
    if (mode === 'keyboard') hideTooltip();
  });
  document.addEventListener('pointerdown', hideTooltip, { passive: true });
  document.addEventListener('scroll', updateTooltipPosition, { capture: true, passive: true });
  document.addEventListener('keydown', event => {
    if (event.key !== 'Escape') return;
    dismissedCard = activeCard || dismissedCard;
    hideTooltip();
  });
  window.addEventListener('resize', updateTooltipPosition);
  finePointer.addEventListener('change', () => {
    hideTooltip();
    if (finePointer.matches && pointerInsideViewport) schedulePointer();
  });
  reducedMotion.addEventListener('change', () => {
    activeCard?.classList.remove('card-pointer-active');
    if (activeCard) positionTooltip();
  });
  new MutationObserver(handleBoardMutation).observe(board, {
    childList: true,
    subtree: true,
    attributes: true,
    attributeFilter: ['hidden']
  });
})();
