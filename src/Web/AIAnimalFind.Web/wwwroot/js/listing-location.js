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
