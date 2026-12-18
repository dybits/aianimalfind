// Progressive enhancement for the place pickers (ADR-0019): the map with a pin, the address search, and the "Use my current location" button.
// Every page works without this file: the latitude and longitude fields are always there and are the source of truth; the map, the pin,
// the search suggestions and the button only write into them. It is a same-origin module (the content security policy allows no inline
// script) and uses the vendored Leaflet (window.L) when it has loaded; if it has not, the text "The map needs JavaScript..." stays and
// nothing throws. It reads and writes no storage and no cookie, never asks for the position before a click, and sends the position
// nowhere: it stays in the two input fields until the person submits the form. The only request it makes is the address search to this
// site (POST /places/search), after an explicit click on "Search" or Enter in the search box.
// Text from the server or the geocoder is shown with textContent only, never as HTML.

const MIN_QUERY = 3;
const MAX_QUERY = 100;

function byId(id) {
  return id ? document.getElementById(id) : null;
}

function decimalsOf(element, fallback) {
  const parsed = Number.parseInt(element.dataset.decimals ?? String(fallback), 10);
  return Number.isInteger(parsed) && parsed >= 0 && parsed <= 6 ? parsed : 6;
}

function readNumber(input, limit) {
  const text = input?.value.trim();
  if (!text) {
    return null;
  }

  const number = Number(text);
  return Number.isFinite(number) && Math.abs(number) <= limit ? number : null;
}

function notifyChange(input) {
  input.dispatchEvent(new Event('change', { bubbles: true }));
}

// The form note (listing-form.js) cannot see a value that a script wrote, so a script that fills the place says so: one event that bubbles. It is not a "change" of the
// coordinates (that would move the map again at every click).
// A place chosen from the list also writes the area name, which the note needs to know (detail.area).
function signalPlace(element, withArea = false) {
  element.dispatchEvent(new CustomEvent('place-changed', { bubbles: true, detail: { area: withArea } }));
}

// "Use my current location": one click, one request for the position, 10 seconds at most, never watched.
function initLocationButtons() {
  if (!('geolocation' in navigator)) {
    return;
  }

  for (const button of document.querySelectorAll('[data-location-button]')) {
    const latitude = byId(button.dataset.latitudeInput);
    const longitude = byId(button.dataset.longitudeInput);
    const status = byId(button.dataset.status);
    if (!latitude || !longitude) {
      continue;
    }

    const say = (text) => {
      if (status) {
        status.textContent = text ?? '';
      }
    };

    // Five decimals (about 1 m) on the listing form; the search sets data-decimals="3" (about 100 m), so the position that lands
    // in the address bar of a GET form is no more precise than the 300 m grid of the search needs.
    const decimals = decimalsOf(button, 5);

    button.hidden = false;
    button.addEventListener('click', () => {
      say(button.dataset.waitText);
      button.setAttribute('aria-disabled', 'true');

      navigator.geolocation.getCurrentPosition(
        (position) => {
          latitude.value = position.coords.latitude.toFixed(decimals);
          longitude.value = position.coords.longitude.toFixed(decimals);
          notifyChange(latitude);
          notifyChange(longitude);
          signalPlace(button);
          const approximate = Number.isFinite(position.coords.accuracy) && position.coords.accuracy > 1000;
          say(approximate && button.dataset.approximateText ? button.dataset.approximateText : button.dataset.doneText);
          button.removeAttribute('aria-disabled');
        },
        () => {
          // Denied, unavailable or timed out: the map, the address search and the typed numbers still work.
          say(button.dataset.deniedText);
          button.removeAttribute('aria-disabled');
        },
        { enableHighAccuracy: true, timeout: 10000, maximumAge: 60000 });
    });
  }
}

// The address search of one picker: explicit button or Enter, suggestions as buttons, the chosen one moves the pin and the fields.
function initAddressSearch(root, controller, latitude) {
  const searchUrl = root.dataset.searchUrl;
  const query = root.querySelector('[data-place-query]');
  const button = root.querySelector('[data-place-search]');
  const results = root.querySelector('[data-place-results]');
  const status = root.querySelector('[data-place-status]');
  if (!searchUrl || !query || !button || !results) {
    return;
  }

  const say = (text) => {
    if (status) {
      status.textContent = text ?? '';
    }
  };

  const choose = (item) => {
    if (!Number.isFinite(item.latitude) || !Number.isFinite(item.longitude) || Math.abs(item.latitude) > 90 || Math.abs(item.longitude) > 180) {
      return;
    }

    controller.setPoint(item.latitude, item.longitude, true);
    const area = byId(root.dataset.areaInput);
    if (area && typeof item.shortName === 'string' && item.shortName.length > 0) {
      area.value = item.shortName;
    }

    results.replaceChildren();
    results.hidden = true;
    say(root.dataset.chosenText);
    signalPlace(root, true);

    // The focused suggestion is gone: keep the person's place in the form. While the map runs the coordinates are folded away and a hidden field cannot take the focus,
    // so the focus goes to the area name (the message asks to check it); with the coordinates open it goes to the latitude as before.
    const coords = root.querySelector('details[data-coords]');
    (coords && !coords.open && area ? area : latitude).focus();
  };

  const render = (body) => {
    results.replaceChildren();
    results.hidden = true;
    if (body.items.length === 0) {
      say(root.dataset.noResultsText);
      return;
    }

    for (const item of body.items) {
      if (typeof item.label !== 'string') {
        continue;
      }

      const entry = document.createElement('li');
      const choice = document.createElement('button');
      choice.type = 'button';
      choice.className = 'suggestion';
      choice.textContent = item.label;
      choice.addEventListener('click', () => choose(item));
      entry.append(choice);
      results.append(entry);
    }

    if (typeof body.attribution === 'string') {
      const note = document.createElement('li');
      note.className = 'hint';
      note.textContent = body.attribution;
      results.append(note);
    }

    results.hidden = false;
    say(root.dataset.chooseText);
  };

  let busy = false;
  const search = async () => {
    if (busy) {
      return;
    }

    const text = query.value.trim();
    if (text.length < MIN_QUERY) {
      say(root.dataset.tooShortText);
      return;
    }

    if (text.length > MAX_QUERY) {
      say(root.dataset.tooLongText);
      return;
    }

    busy = true;
    button.setAttribute('aria-disabled', 'true');
    say(root.dataset.waitText);
    try {
      const response = await fetch(searchUrl, {
        method: 'POST',
        credentials: 'same-origin',
        cache: 'no-store',
        redirect: 'error',
        headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
        body: JSON.stringify({ query: text }),
      });
      const body = await response.json().catch(() => null);
      if (response.ok && body && Array.isArray(body.items)) {
        render(body);
      } else {
        results.replaceChildren();
        results.hidden = true;
        say(typeof body?.message === 'string' ? body.message : root.dataset.unavailableText);
      }
    } catch {
      results.replaceChildren();
      results.hidden = true;
      say(root.dataset.unavailableText);
    } finally {
      busy = false;
      button.removeAttribute('aria-disabled');
    }
  };

  button.addEventListener('click', (event) => {
    event.preventDefault();
    search();
  });
  query.addEventListener('keydown', (event) => {
    if (event.key === 'Enter' && !event.isComposing) {
      event.preventDefault();
      search();
    }
  });
}

// The map of one picker. Returns controller functions that work with or without a map, so the search and the buttons never depend on it.
function initPicker(root) {
  const latitude = byId(root.dataset.latitudeInput);
  const longitude = byId(root.dataset.longitudeInput);
  const radius = byId(root.dataset.radiusInput);
  if (!latitude || !longitude) {
    return;
  }

  const decimals = decimalsOf(root, 5);
  const metresPerRadiusUnit = root.dataset.radiusUnit === 'km' ? 1000 : 1;

  // Without a map these only write the fields; createMap replaces `show` so the pin follows.
  const controller = {
    setPoint(lat, lon, recentre) {
      latitude.value = lat.toFixed(decimals);
      longitude.value = lon.toFixed(decimals);
      // The pin sits where the fields say (rounded), the same point the circle is drawn around.
      controller.show(Number(latitude.value), Number(longitude.value), recentre);
    },
    show() {
    },
  };

  const mapElement = root.querySelector('[data-map]');
  const leaflet = window.L;
  if (mapElement && root.dataset.mapEnabled === 'true' && leaflet && typeof leaflet.map === 'function' && root.dataset.tileUrl) {
    try {
      Object.assign(controller, createMap(root, mapElement, leaflet, { latitude, longitude, radius, decimals, metresPerRadiusUnit, signal: () => signalPlace(root) }));

      // The coordinate fields are open in the server markup so they work without a map; with a running map they fold away, unless one is wrong.
      for (const coords of root.querySelectorAll('details[data-coords]')) {
        if (!coords.querySelector('[aria-invalid="true"]')) {
          coords.open = false;
        }
      }
    } catch {
      // A map that cannot start leaves the text and the fields as they are.
      mapElement.hidden = true;
      root.querySelector('[data-map-fallback]')?.removeAttribute('hidden');
    }
  }

  initAddressSearch(root, controller, latitude);

  // The search page keeps the picker in a <details>: a map that was started while closed has no size, so it is measured again on open.
  root.closest('details')?.addEventListener('toggle', (event) => {
    if (event.target.open) {
      controller.invalidate?.();
    }
  });
}

function createMap(root, mapElement, leaflet, parts) {
  const { latitude, longitude, radius, metresPerRadiusUnit } = parts;
  const tip = root.querySelector('[data-map-tip]');
  const defaultCentre = [Number(root.dataset.centerLat), Number(root.dataset.centerLon)];
  const defaultZoom = Number.parseInt(root.dataset.zoom ?? '12', 10);
  const pointZoom = 16;

  if (root.dataset.iconPath) {
    leaflet.Icon.Default.imagePath = root.dataset.iconPath;
  }

  mapElement.hidden = false;
  root.querySelector('[data-map-fallback]')?.setAttribute('hidden', '');

  const start = readPoint();
  // "Click the map where it was last seen": shown while the map runs and no point is set.
  if (tip) {
    tip.hidden = start !== null;
  }

  const map = leaflet.map(mapElement, {
    center: start ?? defaultCentre,
    zoom: start ? pointZoom : defaultZoom,
    attributionControl: false,
    keyboard: true,
  });
  leaflet.tileLayer(root.dataset.tileUrl, { maxZoom: 19 }).addTo(map);
  addAttribution(map, leaflet, root);

  let marker = null;
  let circle = null;

  function readPoint() {
    const lat = readNumber(latitude, 90);
    const lon = readNumber(longitude, 180);
    return lat === null || lon === null ? null : [lat, lon];
  }

  function updateCircle() {
    const point = readPoint();
    const units = readNumber(radius, 1_000_000);
    if (!point || units === null || units <= 0) {
      circle?.remove();
      circle = null;
      return;
    }

    if (circle) {
      circle.setLatLng(point);
      circle.setRadius(units * metresPerRadiusUnit);
    } else {
      circle = leaflet.circle(point, { radius: units * metresPerRadiusUnit, weight: 2, fillOpacity: 0.1, interactive: false }).addTo(map);
    }
  }

  function show(lat, lon, recentre) {
    const point = [lat, lon];
    if (marker) {
      marker.setLatLng(point);
    } else {
      marker = leaflet.marker(point, {
        draggable: true,
        keyboard: true,
        alt: root.dataset.markerLabel ?? '',
        title: root.dataset.markerLabel ?? '',
      }).addTo(map);
      marker.on('dragend', () => {
        const position = marker.getLatLng().wrap();
        parts.setFromMap(position.lat, position.lng);
      });
    }

    if (tip) {
      tip.hidden = true;
    }

    updateCircle();
    if (recentre) {
      fit(point);
    }
  }

  // Shows the whole radius circle when there is one (never closer than the street level), otherwise the point.
  function fit(point) {
    if (!mapElement.clientWidth) {
      // Inside a closed <details> the map has no size yet; it is fitted when the details open.
      return;
    }

    if (circle) {
      map.fitBounds(circle.getBounds(), { maxZoom: pointZoom });
    } else {
      map.setView(point, Math.max(map.getZoom(), pointZoom));
    }
  }

  parts.setFromMap = (lat, lon) => {
    latitude.value = lat.toFixed(parts.decimals);
    longitude.value = lon.toFixed(parts.decimals);
    show(Number(latitude.value), Number(longitude.value), false);
    parts.signal();
  };

  map.on('click', (event) => {
    const position = event.latlng.wrap();
    parts.setFromMap(Math.max(-90, Math.min(90, position.lat)), position.lng);
  });

  const follow = () => {
    const point = readPoint();
    if (point) {
      show(point[0], point[1], true);
    }
  };
  latitude.addEventListener('change', follow);
  longitude.addEventListener('change', follow);
  radius?.addEventListener('change', updateCircle);
  radius?.addEventListener('input', updateCircle);

  if (start) {
    show(start[0], start[1], root.dataset.mode === 'search');
  }

  return {
    show,
    invalidate: () => {
      map.invalidateSize();
      const point = readPoint();
      if (point) {
        fit(point);
      }
    },
  };
}

// The attribution is the link that is already in the page (so no HTML is built from text): it is cloned into a Leaflet control.
function addAttribution(map, leaflet, root) {
  const source = root.querySelector('[data-map-attribution]');
  if (!source) {
    return;
  }

  const Attribution = leaflet.Control.extend({
    options: { position: 'bottomright' },
    onAdd() {
      const container = leaflet.DomUtil.create('div', 'leaflet-control-attribution');
      container.append(source.cloneNode(true));
      return container;
    },
  });
  map.addControl(new Attribution());
  source.closest('[data-map-attribution-line]')?.setAttribute('hidden', '');
}

function initPickers() {
  for (const root of document.querySelectorAll('[data-location-picker]')) {
    initPicker(root);
  }
}

initPickers();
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
