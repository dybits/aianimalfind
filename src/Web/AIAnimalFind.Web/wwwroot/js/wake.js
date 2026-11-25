// The "waking up" page (FEAT-019, ADR-0031). A page that found the backend asleep shows a notice marked data-wake-status. This script asks the
// same-origin endpoint /wake/status every three seconds and reloads the page when the answer is "ready"; on "failed" (or when the time is over) it shows
// the failure text that is already in the page. Without this script the "Try again" link of the notice does the same by hand.
// A same-origin module: the content security policy allows no inline script. No storage, no cookie, no HTML injection (texts are in the page already).
(() => {
  'use strict';

  const region = document.querySelector('[data-wake-status]');
  if (!region) {
    return;
  }

  const failedText = region.querySelector('[data-wake-failed]');
  const seconds = Number.parseInt(region.dataset.maxWaitSeconds ?? '', 10);
  const limitMs = (Number.isFinite(seconds) && seconds > 0 ? seconds : 130) * 1000;
  const startedAt = Date.now();
  let busy = false;
  let handle = 0;

  const giveUp = () => {
    window.clearInterval(handle);
    if (failedText) {
      failedText.hidden = false;
    }
  };

  const poll = async () => {
    if (busy) {
      return;
    }

    if (Date.now() - startedAt > limitMs) {
      giveUp();
      return;
    }

    busy = true;
    try {
      const reply = await fetch('/wake/status', {
        method: 'GET',
        credentials: 'same-origin',
        cache: 'no-store',
        headers: { Accept: 'application/json' },
      });

      if (reply.ok) {
        const data = await reply.json();
        if (data.state === 'ready') {
          window.clearInterval(handle);
          window.location.reload();
        } else if (data.state === 'failed') {
          giveUp();
        }
      }
    } catch {
      // A network blip: the next poll asks again until the time is over.
    } finally {
      busy = false;
    }
  };

  handle = window.setInterval(poll, 3000);
})();
