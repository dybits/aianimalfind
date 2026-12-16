// Progressive enhancement for the static server-rendered forms. Every page works without this file; it only adds
// (1) the show/hide password button, (2) a guard against sending a form twice, (3) the countdown after a 429, (4) the limit on
// the listings chosen in the contact form, (5) moving the focus to the error summary after a refused form and (6) a visible "the service is
// waking up" line when a sent form takes longer than five seconds (FEAT-019).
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

// A form with files can take a while: the button of such a form (data-wait-label) says what is happening, shows a spinner and a status line for
// readers of a screen. The label and the spinner are made here, never from page text. A place search sent from the same form does not count.
function showWaiting(form) {
  for (const button of form.querySelectorAll('button[data-wait-label]')) {
    if (button.dataset.waitOriginal !== undefined) {
      continue;
    }

    const label = button.dataset.waitLabel;
    button.dataset.waitOriginal = button.textContent;
    button.textContent = label;
    const spinner = document.createElement('span');
    spinner.className = 'spinner';
    spinner.setAttribute('aria-hidden', 'true');
    button.prepend(spinner);
    const status = form.querySelector('[data-submit-status]');
    if (status) {
      status.textContent = label;
    }
  }
}

function restoreWaiting(form) {
  for (const button of form.querySelectorAll('button[data-wait-label]')) {
    if (button.dataset.waitOriginal !== undefined) {
      button.textContent = button.dataset.waitOriginal;
      delete button.dataset.waitOriginal;
    }
  }

  const status = form.querySelector('[data-submit-status]');
  if (status) {
    status.textContent = '';
  }
}

// After a sent form has waited data-wake-after seconds (default 5) a cold backend is the likely reason: the visible status line of the form
// (data-wake-notice) is filled from its own data-wake-text and shown. textContent only; the text comes from the page.
function startWakeNotice(form) {
  const notice = form.querySelector('[data-wake-notice]');
  if (!notice) {
    return 0;
  }

  const after = Number.parseInt(notice.dataset.wakeAfter ?? '', 10);
  const delay = (Number.isFinite(after) && after > 0 ? after : 5) * 1000;
  return window.setTimeout(() => {
    notice.textContent = notice.dataset.wakeText ?? '';
    notice.hidden = false;
  }, delay);
}

function clearWakeNotice(form, timer) {
  if (timer) {
    window.clearTimeout(timer);
  }

  const notice = form.querySelector('[data-wake-notice]');
  if (notice) {
    notice.hidden = true;
    notice.textContent = '';
  }
}

function initSubmitOnce() {
  for (const form of document.querySelectorAll('form[data-submit-once]')) {
    let submitted = false;
    let wakeTimer = 0;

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

      if (event.submitter?.name !== 'Input.PlaceAction') {
        showWaiting(form);
        wakeTimer = startWakeNotice(form);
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

        restoreWaiting(form);
        clearWakeNotice(form, wakeTimer);
        wakeTimer = 0;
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

// The contact form: at most data-max-select boxes can be ticked; the others are disabled and the hint is shown. The server checks the
// same limit, so a browser without this script still gets the message after sending.
function initMaxSelect() {
  for (const group of document.querySelectorAll('[data-max-select]')) {
    const max = Number.parseInt(group.dataset.maxSelect, 10);
    const message = group.querySelector('[data-max-select-message]');
    if (!Number.isFinite(max) || max <= 0) {
      continue;
    }

    const boxes = Array.from(group.querySelectorAll('input[type="checkbox"]'));
    const update = () => {
      const full = boxes.filter((box) => box.checked).length >= max;
      for (const box of boxes) {
        box.disabled = full && !box.checked;
      }

      if (message) {
        message.hidden = !full;
      }
    };

    for (const box of boxes) {
      box.addEventListener('change', update);
    }

    update();
  }
}

// A text field with a limit (FEAT-035): data-char-count names the counter element ("n / max", shown by this script because a counter that never moves would be wrong without it) and
// data-char-cut names a role="status" line. When a paste or a drop does not fit in the free space, the browser cuts it at maxlength; the status line then says so. The counter itself is
// not a live region. The length is the value's length, in which a line break is one character (the server normalises CRLF to LF the same way).
function initCharCounters() {
  for (const field of document.querySelectorAll('textarea[data-char-count]')) {
    const output = document.getElementById(field.dataset.charCount ?? '');
    const status = document.getElementById(field.dataset.charCut ?? '');
    const max = field.maxLength;
    if (!output || !(max > 0)) {
      continue;
    }

    const update = () => {
      const length = field.textLength;
      output.textContent = `${length} / ${max}`;
      output.classList.toggle('near', max - length <= 100);
      output.hidden = false;
    };

    const checkInsert = (text) => {
      if (!status) {
        return;
      }

      const inserted = (text ?? '').replace(/\r\n?/g, '\n').length;
      const selected = Math.max(0, (field.selectionEnd ?? 0) - (field.selectionStart ?? 0));
      const free = max - (field.textLength - selected);
      status.textContent = inserted > free ? (field.dataset.cutText ?? '') : '';
    };

    field.addEventListener('input', (event) => {
      update();
      if (status && event.inputType !== 'insertFromPaste' && event.inputType !== 'insertFromDrop') {
        status.textContent = '';
      }
    });
    field.addEventListener('paste', (event) => checkInsert(event.clipboardData?.getData('text')));
    field.addEventListener('drop', (event) => checkInsert(event.dataTransfer?.getData('text')));
    update();
  }
}

// A refused form renders its error summary inside an element marked data-focus-on-load: the keyboard and the screen reader start there.
function initFocusOnLoad() {
  document.querySelector('[data-focus-on-load]')?.focus();
}

initPasswordToggles();
initSubmitOnce();
initRetryCountdowns();
initMaxSelect();
initCharCounters();
initFocusOnLoad();
