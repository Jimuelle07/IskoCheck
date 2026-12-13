// Window details: restores the same-origin board return link, retaining the server fallback.
(() => {
  const turnstileError = document.getElementById('turnstile-error');
  if (turnstileError) {
    window.iskoTurnstileError = () => {
      turnstileError.hidden = false;
    };
    document.getElementById('turnstile-retry')?.addEventListener('click', () => {
      turnstileError.hidden = true;
      if (window.turnstile) window.turnstile.reset();
    });
  }

  const confirmationForm = document.querySelector('[data-confirmation-form]');
  if (confirmationForm) {
    confirmationForm.addEventListener('submit', async event => {
      if (!event.submitter) return;
      event.preventDefault();
      const fieldset = confirmationForm.querySelector('fieldset');
      const saving = confirmationForm.querySelector('.confirmation-saving');
      const buttons = confirmationForm.querySelectorAll('button[type="submit"]');
      fieldset.setAttribute('aria-busy', 'true');
      saving.textContent = 'Saving your answer…';
      saving.hidden = false;
      buttons.forEach(button => {
        button.disabled = true;
      });

      try {
        const response = await fetch(confirmationForm.action, {
          method: 'POST',
          body: new FormData(confirmationForm, event.submitter),
          credentials: 'same-origin'
        });
        if (!response.ok) throw new Error('Confirmation could not be saved');
        location.assign(response.url);
      } catch {
        fieldset.removeAttribute('aria-busy');
        saving.textContent = 'Could not save your answer. Try again.';
        buttons.forEach(button => {
          button.disabled = false;
        });
      }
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
