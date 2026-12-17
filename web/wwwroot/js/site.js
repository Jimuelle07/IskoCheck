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

// Suspension notification: dismissing it, or letting its countdown run out, hides it for this
// browser session until a new suspension is posted.
(() => {
  const storageKey = 'ic-toast-dismissed';
  const hideAfterMs = 12000;
  const dismissed = () => {
    try { return sessionStorage.getItem(storageKey); } catch { return null; }
  };
  const remember = key => {
    try { sessionStorage.setItem(storageKey, key); } catch { /* storage blocked: hide for this page only */ }
  };

  let settleTimer;
  // One countdown per suspension: live refreshes re-render the notification, and the bar continues where it was.
  let countdownKey = null;
  let hideTimer = null;
  let hideDeadline = 0;
  let remainingMs = 0;
  let paused = false;

  const visibleToast = () => [...document.querySelectorAll('.ic-toast[data-toast-key]')]
    .find(node => node.dataset.toastKey === countdownKey && !node.hidden && !node.classList.contains('is-dismissed'));

  function dismiss(toast, { animate = true } = {}) {
    remember(toast.dataset.toastKey || '');
    if (toast.dataset.toastKey === countdownKey) clearTimeout(hideTimer);
    if (!animate || matchMedia('(prefers-reduced-motion: reduce)').matches) {
      toast.classList.add('is-dismissed');
      return;
    }
    toast.classList.add('is-leaving', 'is-paused');
    // The countdown bar's own animationend bubbles here too, so only the notification's own exit counts.
    const finish = () => { toast.classList.add('is-dismissed'); toast.classList.remove('is-leaving'); };
    toast.addEventListener('animationend', event => { if (event.target === toast) finish(); });
    setTimeout(finish, 400);
  }

  function scheduleHide(delay) {
    clearTimeout(hideTimer);
    paused = false;
    hideDeadline = Date.now() + delay;
    visibleToast()?.classList.remove('is-paused');
    hideTimer = setTimeout(() => {
      const toast = visibleToast();
      if (toast) dismiss(toast);
      else remember(countdownKey);
    }, delay);
  }

  function pauseHide() {
    if (paused) return;
    paused = true;
    clearTimeout(hideTimer);
    remainingMs = Math.max(0, hideDeadline - Date.now());
    visibleToast()?.classList.add('is-paused');
  }

  function resumeHide() {
    if (paused) scheduleHide(remainingMs);
  }

  // Adds the countdown bar to a freshly rendered notification, already as full as the time that has passed.
  function attachCountdown(toast) {
    const key = toast.dataset.toastKey;
    if (key !== countdownKey) {
      countdownKey = key;
      scheduleHide(hideAfterMs);
    }
    if (!toast.querySelector(':scope > .ic-toast-timer')) {
      const timer = document.createElement('div');
      timer.className = 'ic-toast-timer';
      timer.setAttribute('aria-hidden', 'true');
      timer.style.setProperty('--ic-toast-timer-ms', `${hideAfterMs}ms`);
      const fill = document.createElement('span');
      fill.className = 'ic-toast-timer-fill';
      const left = paused ? remainingMs : Math.max(0, hideDeadline - Date.now());
      fill.style.animationDelay = `${left - hideAfterMs}ms`;
      timer.append(fill);
      toast.append(timer);
    }
    if (!toast.dataset.toastCountdown) {
      toast.dataset.toastCountdown = '';
      toast.addEventListener('pointerenter', pauseHide);
      toast.addEventListener('pointerleave', resumeHide);
      toast.addEventListener('focusin', pauseHide);
      toast.addEventListener('focusout', event => { if (!toast.contains(event.relatedTarget)) resumeHide(); });
    }
    // A re-render may need to resume after hover/focus ends or pause if it remains active.
    if (paused && !toast.matches(':hover') && !toast.contains(document.activeElement)) resumeHide();
    else if (!paused && (toast.matches(':hover') || toast.contains(document.activeElement))) pauseHide();
    toast.classList.toggle('is-paused', paused);
  }

  function applyToasts() {
    const key = dismissed();
    let shown = false;
    for (const toast of document.querySelectorAll('.ic-toast[data-toast-key]')) {
      const hide = key !== null && toast.dataset.toastKey === key;
      toast.classList.toggle('is-dismissed', hide);
      const visible = !hide && !toast.hidden;
      if (visible) attachCountdown(toast);
      shown ||= visible;
    }
    // Live refreshes re-render the notification; only its first appearance slides in.
    if (shown) settleTimer ??= setTimeout(() => document.documentElement.classList.add('toast-settled'), 600);
  }

  document.addEventListener('click', event => {
    const button = event.target.closest('[data-toast-dismiss]');
    const toast = button?.closest('.ic-toast');
    if (!toast) return;
    dismiss(toast);
    document.getElementById('main')?.focus({ preventScroll: true });
  });

  window.iskoApplyToasts = applyToasts;
  applyToasts();
})();

// Office hours notification: shown once when a visitor opens an office, instead of on every window card.
(() => {
  const messages = {
    en: {
      eyebrow: 'Office hours', openToday: 'Open today', closedToday: 'Closed today',
      openNow: 'Open now', closedNow: 'Closed now', opensAt: 'Opens {time}', week: 'Days this office serves',
      open: 'open', closed: 'closed', today: 'today', dismiss: 'Dismiss',
      days: ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'],
      dayNames: ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday']
    },
    fil: {
      eyebrow: 'Oras ng opisina', openToday: 'Bukas ngayon', closedToday: 'Sarado ngayon',
      openNow: 'Bukas ngayon', closedNow: 'Sarado na', opensAt: 'Magbubukas {time}', week: 'Mga araw na bukas ang opisina',
      open: 'bukas', closed: 'sarado', today: 'ngayon', dismiss: 'Isara',
      days: ['Lin', 'Lun', 'Mar', 'Miy', 'Huw', 'Biy', 'Sab'],
      dayNames: ['Linggo', 'Lunes', 'Martes', 'Miyerkules', 'Huwebes', 'Biyernes', 'Sabado']
    }
  };
  const weekOrder = [1, 2, 3, 4, 5, 6, 0];
  const hideAfterMs = 6000;
  const svg = name => `<svg class="ic-icon" data-icon="${name}" viewBox="0 0 24 24" aria-hidden="true" focusable="false" fill="currentColor"><g class="ic-face"><use href="#ic-${name}" /></g></svg>`;
  let toast = null;
  let currentKey = null;
  let hideTimer = null;
  let hideDeadline = 0;
  let remainingMs = 0;
  let paused = false;
  let opener = null;
  let liveTimer = null;

  // Offices keep Manila time (UTC+8, no daylight saving) whatever the visitor's own time zone.
  const manilaNow = () => {
    const now = new Date(Date.now() + 8 * 3600000);
    return { day: now.getUTCDay(), minutes: now.getUTCHours() * 60 + now.getUTCMinutes() };
  };

  const parseTimeRange = time => {
    const match = time.match(/^(\d{1,2}):(\d{2})\s+([AP])M\s*[-–]\s*(\d{1,2}):(\d{2})\s+([AP])M$/i);
    if (!match) return null;
    const toMinutes = (hour, minute, meridiem) => ((Number(hour) % 12) + (meridiem.toUpperCase() === 'P' ? 12 : 0)) * 60 + Number(minute);
    const delimiter = time.search(/[-–]/);
    return {
      opens: toMinutes(match[1], match[2], match[3]),
      closes: toMinutes(match[4], match[5], match[6]),
      opensLabel: time.slice(0, delimiter).trim()
    };
  };

  function element(tag, className, text) {
    const node = document.createElement(tag);
    if (className) node.className = className;
    if (text != null) node.textContent = text;
    return node;
  }

  // animate: false swaps one office's notification for the next without the exit animation.
  function hide(key, { animate = true } = {}) {
    if (!toast || (key != null && key !== currentKey)) return;
    clearTimeout(hideTimer);
    clearInterval(liveTimer);
    liveTimer = null;
    const node = toast;
    toast = null;
    currentKey = null;
    paused = false;
    if (!animate || matchMedia('(prefers-reduced-motion: reduce)').matches) {
      node.remove();
      return;
    }
    node.classList.remove('is-entering');
    node.classList.add('is-leaving', 'is-paused');
    node.setAttribute('aria-hidden', 'true');
    node.addEventListener('animationend', event => { if (event.target === node) node.remove(); });
    setTimeout(() => node.remove(), 400);
  }

  function scheduleHide(delay = hideAfterMs) {
    clearTimeout(hideTimer);
    paused = false;
    hideDeadline = Date.now() + delay;
    hideTimer = setTimeout(() => hide(), delay);
    toast?.classList.remove('is-paused');
  }

  // The countdown bar freezes with the timer and resumes where it stopped.
  function pauseHide() {
    if (paused || !toast) return;
    paused = true;
    clearTimeout(hideTimer);
    remainingMs = Math.max(0, hideDeadline - Date.now());
    toast.classList.add('is-paused');
  }

  function resumeHide() {
    if (paused) scheduleHide(remainingMs);
  }

  // On wide screens a suspension notice also sits bottom-right: stack above it.
  function stackAboveSuspension() {
    if (!matchMedia('(min-width: 992px)').matches) return;
    const notice = [...document.querySelectorAll('.suspension-banner.ic-toast')]
      .find(node => !node.hidden && !node.classList.contains('is-dismissed') && node.getClientRects().length > 0);
    if (notice) toast.style.bottom = `calc(${notice.getBoundingClientRect().height}px + 2.25rem)`;
  }

  // key: identifies the office so closing it hides its notification; openDays: "0 1 2…" (Sunday = 0) or empty.
  function show({ key, office, hours, openDays }) {
    if (!hours) return;
    const text = messages[document.documentElement.lang === 'fil' ? 'fil' : 'en'];
    hide(null, { animate: false });
    const days = openDays ? new Set(openDays.split(' ').map(Number)) : null;
    const time = days && hours.includes(',') ? hours.slice(hours.indexOf(',') + 1).trim() : hours;
    const range = days ? parseTimeRange(time) : null;
    const dayItems = [];
    let todayLabel = null;

    toast = element('section', 'ic-toast hours-toast is-entering');
    toast.setAttribute('role', 'status');
    toast.setAttribute('aria-label', text.eyebrow);
    const icon = element('span', 'ic-toast-icon');
    icon.innerHTML = svg('clock');
    const body = element('div', 'ic-toast-body');
    const eyebrow = element('p', 'ic-toast-eyebrow', text.eyebrow);
    if (days) {
      todayLabel = element('span', 'hours-today');
      eyebrow.append(' · ', todayLabel);
    }
    // With a parsed day list the strip shows the days, so the line keeps only the time range.
    body.append(eyebrow, element('p', 'ic-toast-title', office), element('p', 'ic-toast-meta', time));
    const close = element('button', 'ic-toast-close');
    close.type = 'button';
    close.setAttribute('aria-label', text.dismiss);
    close.innerHTML = svg('close');
    // Return keyboard users to the office they opened, not the top of the page.
    close.addEventListener('click', () => {
      const target = opener?.isConnected ? opener : document.getElementById('main');
      hide();
      target?.focus({ preventScroll: true });
    });
    toast.append(icon, body, close);

    if (days) {
      const week = element('ol', 'hours-week');
      week.setAttribute('aria-label', text.week);
      for (const day of weekOrder) {
        const open = days.has(day);
        const item = element('li', `hours-day ${open ? 'is-open' : 'is-closed'}`);
        const label = element('span', null, text.days[day]);
        label.setAttribute('aria-hidden', 'true');
        const spoken = element('span', 'visually-hidden');
        item.append(label, spoken);
        dayItems.push({ day, item, spoken });
        week.append(item);
      }
      toast.append(week);
    }

    // Fills up as the notification counts down to closing itself.
    const timer = element('div', 'ic-toast-timer');
    timer.setAttribute('aria-hidden', 'true');
    timer.style.setProperty('--ic-toast-timer-ms', `${hideAfterMs}ms`);
    timer.append(element('span', 'ic-toast-timer-fill'));
    toast.append(timer);

    // Hovering or focusing the notification keeps it open until the pointer or focus leaves.
    toast.addEventListener('pointerenter', pauseHide);
    toast.addEventListener('pointerleave', resumeHide);
    toast.addEventListener('focusin', pauseHide);
    toast.addEventListener('focusout', event => { if (!toast?.contains(event.relatedTarget)) resumeHide(); });
    toast.addEventListener('animationend', () => toast?.classList.remove('is-entering'), { once: true });

    currentKey = key;
    opener = document.activeElement instanceof HTMLElement && document.activeElement !== document.body ? document.activeElement : null;
    document.body.append(toast);
    stackAboveSuspension();
    const renderNow = () => {
      const { day, minutes } = manilaNow();
      if (todayLabel) {
        const serving = days.has(day);
        let label = serving ? text.openToday : text.closedToday;
        let isOpen = serving;
        if (serving && range) {
          if (minutes < range.opens) {
            label = text.opensAt.replace('{time}', range.opensLabel);
            isOpen = false;
          } else if (minutes >= range.closes) {
            label = text.closedNow;
            isOpen = false;
          } else {
            label = text.openNow;
          }
        }
        todayLabel.className = `hours-today ${isOpen ? 'is-open' : 'is-closed'}`;
        todayLabel.textContent = label;
      }
      for (const { day: itemDay, item, spoken } of dayItems) {
        const isToday = itemDay === day;
        item.classList.toggle('is-today', isToday);
        if (isToday) item.setAttribute('aria-current', 'date');
        else item.removeAttribute('aria-current');
        const open = days.has(itemDay);
        spoken.textContent = `${text.dayNames[itemDay]}: ${open ? text.open : text.closed}${isToday ? ` (${text.today})` : ''}`;
      }
    };
    if (days) {
      renderNow();
      liveTimer = setInterval(renderNow, 15000);
    }
    scheduleHide();
  }

  window.iskoHoursToast = { show, hide };
})();

(() => {
  document.addEventListener('submit', event => {
    const form = event.target.closest('form[data-confirm]');
    if (!form) return;
    if (!confirm(form.dataset.confirm)) event.preventDefault();
  });
})();
