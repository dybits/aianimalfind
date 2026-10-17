// Progressive enhancement for the new-listing form: the button "Use my current location" fills the latitude and longitude fields.
// Every page works without this file: the button is hidden until this script shows it, and the two numeric fields are always there.
// It is a same-origin module (the content security policy allows no inline script). It reads and writes no storage and no cookie,
// sends nothing anywhere and keeps the position only in the two input fields the person can see and correct.

function initLocationButtons() {
  if (!('geolocation' in navigator)) {
    return;
  }

  for (const button of document.querySelectorAll('[data-location-button]')) {
    const latitude = document.getElementById(button.dataset.latitudeInput);
    const longitude = document.getElementById(button.dataset.longitudeInput);
    const status = document.getElementById(button.dataset.status);
    if (!latitude || !longitude) {
      continue;
    }

    const say = (text) => {
      if (status) {
        status.textContent = text ?? '';
      }
    };

    // Six decimals (about 10 cm) by default, which is what the listing form accepts; the search sets data-decimals="3" (about 100 m),
    // so the position that lands in the address bar of a GET form is no more precise than the 300 m grid of the search needs.
    const parsed = Number.parseInt(button.dataset.decimals ?? '6', 10);
    const decimals = Number.isInteger(parsed) && parsed >= 0 && parsed <= 6 ? parsed : 6;

    button.hidden = false;
    button.addEventListener('click', () => {
      say(button.dataset.waitText);
      button.setAttribute('aria-disabled', 'true');

      navigator.geolocation.getCurrentPosition(
        (position) => {
          // Fewer decimals than the server accepts is fine; more is not.
          latitude.value = position.coords.latitude.toFixed(decimals);
          longitude.value = position.coords.longitude.toFixed(decimals);
          say(button.dataset.doneText);
          button.removeAttribute('aria-disabled');
        },
        () => {
          // Denied, unavailable or timed out: the person types the numbers instead.
          say(button.dataset.deniedText);
          button.removeAttribute('aria-disabled');
          latitude.focus();
        },
        { enableHighAccuracy: true, timeout: 15000, maximumAge: 60000 });
    });
  }
}

initLocationButtons();

// An empty date field starts as today's date on the person's own clock (the server only knows UTC, which can still be "yesterday"
// for someone east of it shortly after midnight). A value that is already there is never changed.
function fillTodayDates() {
  const pad = (number) => String(number).padStart(2, '0');
  for (const input of document.querySelectorAll('[data-default-today]')) {
    if (!input.value) {
      const now = new Date();
      input.value = `${now.getFullYear()}-${pad(now.getMonth() + 1)}-${pad(now.getDate())}`;
    }
  }
}

fillTodayDates();
