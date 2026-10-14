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

    button.hidden = false;
    button.addEventListener('click', () => {
      say(button.dataset.waitText);
      button.setAttribute('aria-disabled', 'true');

      navigator.geolocation.getCurrentPosition(
        (position) => {
          // Six decimals are about a tenth of a metre, which is what the server accepts.
          latitude.value = position.coords.latitude.toFixed(6);
          longitude.value = position.coords.longitude.toFixed(6);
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
