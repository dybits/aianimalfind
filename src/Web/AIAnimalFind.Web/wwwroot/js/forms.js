// Progressive enhancement for the static server-rendered forms. Every page works without this file; it only adds
// (1) the show/hide password button, (2) a guard against sending a form twice and (3) the countdown after a 429.
// It is a same-origin module: the content security policy allows no inline script. It reads and writes no storage and
// no cookie, and it never reads the value of a password field.

function initPasswordToggles() {
  for (const toggle of document.querySelectorAll('[data-password-toggle]')) {
    const input = document.getElementById(toggle.getAttribute('aria-controls'));
    if (!input) {
      continue;
    }

    toggle.hidden = false;
    toggle.addEventListener('click', () => {
      const show = input.type === 'password';
      input.type = show ? 'text' : 'password';
      toggle.setAttribute('aria-pressed', show ? 'true' : 'false');
    });
  }
}

function initSubmitOnce() {
  for (const form of document.querySelectorAll('form[data-submit-once]')) {
    let submitted = false;

    form.addEventListener('submit', (event) => {
      if (submitted) {
        event.preventDefault();
        return;
      }

      submitted = true;
      for (const button of form.querySelectorAll('button[type="submit"]')) {
        button.setAttribute('aria-disabled', 'true');
        button.dataset.submitting = 'true';
      }
    });

    // Coming back with the Back button must give a usable form again.
    window.addEventListener('pageshow', (event) => {
      if (event.persisted) {
        submitted = false;
        for (const button of form.querySelectorAll('button[type="submit"]')) {
          button.removeAttribute('aria-disabled');
          delete button.dataset.submitting;
        }
      }
    });
  }
}

function initRetryCountdowns() {
  for (const button of document.querySelectorAll('[data-retry-after]')) {
    const seconds = Number.parseInt(button.dataset.retryAfter, 10);
    if (!Number.isFinite(seconds) || seconds <= 0) {
      continue;
    }

    const timer = document.querySelector('[data-retry-timer]');
    const status = document.querySelector('[data-retry-status]');
    const endsAt = Date.now() + seconds * 1000;

    if (status) {
      status.textContent = button.dataset.waitText ?? '';
    }

    const tick = () => {
      const left = Math.max(0, Math.ceil((endsAt - Date.now()) / 1000));
      if (timer) {
        timer.textContent = left > 0 ? `(${left})` : '';
      }

      if (left > 0) {
        return;
      }

      window.clearInterval(handle);
      button.disabled = false;
      if (status) {
        status.textContent = button.dataset.readyText ?? '';
      }
    };

    const handle = window.setInterval(tick, 1000);
    tick();
  }
}

initPasswordToggles();
initSubmitOnce();
initRetryCountdowns();
