// Window details: restores the same-origin board return link, retaining the server fallback.
(() => {
  const messages = {
    en: {
      saving: 'Saving your answer…',
      turnstileError: 'Your report was not sent. Reload the page and try again.',
      retry: 'Try again'
    },
    fil: {
      saving: 'Sine-save ang sagot mo…',
      turnstileError: 'Hindi naipadala ang report mo. I-reload ang page at subukan ulit.',
      retry: 'Subukan ulit'
    }
  };
  function t(key) {
    const language = document.documentElement.lang === 'fil' ? 'fil' : 'en';
    return messages[language][key];
  }
  const turnstileError = document.getElementById('turnstile-error');
  if (turnstileError) {
    turnstileError.querySelector('#turnstile-retry').textContent = t('retry');
    window.iskoTurnstileError = () => {
      turnstileError.querySelector('[data-turnstile-message]').textContent = t('turnstileError');
      turnstileError.hidden = false;
    };
    document.getElementById('turnstile-retry')?.addEventListener('click', () => {
      turnstileError.hidden = true;
      if (window.turnstile) window.turnstile.reset();
    });
  }

  const confirmationForm = document.querySelector('[data-confirmation-form]');
  if (confirmationForm) {
    const fieldset = confirmationForm.querySelector('fieldset');
    const saving = confirmationForm.querySelector('.confirmation-saving');
    const buttons = confirmationForm.querySelectorAll('button[type="submit"]');

    confirmationForm.addEventListener('submit', event => {
      if (confirmationForm.dataset.submitting === 'true') {
        event.preventDefault();
        return;
      }

      confirmationForm.dataset.submitting = 'true';
      fieldset.setAttribute('aria-busy', 'true');
      saving.textContent = t('saving');
      saving.hidden = false;
      buttons.forEach(button => button.setAttribute('aria-disabled', 'true'));
    });

    window.addEventListener('pageshow', () => {
      delete confirmationForm.dataset.submitting;
      fieldset.removeAttribute('aria-busy');
      saving.hidden = true;
      buttons.forEach(button => button.removeAttribute('aria-disabled'));
    });
  }

  const report = document.getElementById('live-student-report');
  if (report) {
    const windowId = Number(report.dataset.windowId);
    const reportUrl = new URL(report.dataset.reportUrl, location.origin);
    const status = report.querySelector('[data-live-part="status"]');
    const announcer = report.querySelector('#live-student-announcer');
    let lastStatusHtml = status.innerHTML;
    let lastStudentHtml = announcer.innerHTML;

    window.iskoStatusRefresh(async () => {
      const response = await fetch(reportUrl, { cache: 'no-store' });
      if (!response.ok) return;
      const template = document.createElement('template');
      template.innerHTML = await response.text();
      const statusPart = template.content.querySelector('[data-live-part="status"]');
      const studentPart = template.content.querySelector('[data-live-part="student"]');
      const nextStatusHtml = statusPart.innerHTML;
      const nextStudentHtml = studentPart.querySelector('#live-student-announcer').innerHTML;

      if (nextStatusHtml !== lastStatusHtml) {
        status.innerHTML = nextStatusHtml;
        lastStatusHtml = nextStatusHtml;
      }
      if (nextStudentHtml !== lastStudentHtml) {
        announcer.innerHTML = nextStudentHtml;
        lastStudentHtml = nextStudentHtml;
      }
    }, undefined, { windowId });
  }

  const link = document.querySelector('.back-link');
  if (!link) return;
  try {
    const saved = JSON.parse(sessionStorage.getItem('ic-board-return'));
    if (!saved?.url) return;
    const url = new URL(saved.url, location.origin);
    const boardPaths = ['/', '/Board', '/Board/Index'];
    if (url.origin !== location.origin || !boardPaths.includes(url.pathname)) return;
    link.href = url.pathname + url.search;
  } catch {
    // The ordinary board link works when storage is unavailable.
  }
})();
