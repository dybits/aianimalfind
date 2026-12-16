// The read-only map of the listing page (FEAT-035, ADR-0019 amendment). Progressive enhancement: the server markup has the heading and the area text and a HIDDEN
// map element; this module shows the element only when it can draw the map. It reads four data- attributes that the server fills from the PUBLIC approximate point
// (the centre of the grid cell and a radius of at least 300 m) - never from the exact point, which is not in the page as data at all.
//
// It draws tiles, ONE non-interactive dashed circle and the attribution. No marker: a pin would look like an exact place. The map starts only when it comes near the
// viewport (IntersectionObserver), so a visitor who never scrolls to it sends nothing to the tile server. Same-origin module; no storage, no cookie, no other request
// than the tiles. Leaflet sets its styles through the CSSOM, which style-src 'self' allows.

const maxZoom = 16;
const circleStyle = {
  color: '#201c17',
  weight: 2,
  dashArray: '6 6',
  fillColor: '#f5b81f',
  fillOpacity: 0.32,
  interactive: false,
};

// A finite number inside +-limit, otherwise null (a bad or missing attribute leaves the map hidden).
function readNumber(value, limit) {
  if (typeof value !== 'string' || value.trim() === '') {
    return null;
  }

  const number = Number(value);
  return Number.isFinite(number) && Math.abs(number) <= limit ? number : null;
}

function readSettings(element) {
  const latitude = readNumber(element.dataset.latitude, 90);
  const longitude = readNumber(element.dataset.longitude, 180);
  const radius = readNumber(element.dataset.radiusMetres, 100000);
  const tileUrl = element.dataset.tileUrl ?? '';
  const tileOk = tileUrl.startsWith('https://') && ['{z}', '{x}', '{y}'].every((part) => tileUrl.includes(part));
  if (latitude === null || longitude === null || radius === null || radius <= 0 || !tileOk) {
    return null;
  }

  return { latitude, longitude, radius, tileUrl };
}

// The attribution link is already in the page (no HTML is built from text): it is cloned into a Leaflet control.
function addAttribution(map, leaflet, note) {
  const source = note.querySelector('[data-map-attribution]');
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
}

function draw(element, leaflet, settings, note) {
  const coarsePointer = window.matchMedia?.('(pointer: coarse)').matches === true;
  // The view comes first: Leaflet can only measure a circle (getBounds) on a map that already has a centre and a zoom.
  const centre = [settings.latitude, settings.longitude];
  const map = leaflet.map(element, {
    center: centre,
    zoom: 14,
    attributionControl: false,
    scrollWheelZoom: false,
    dragging: !coarsePointer,
    keyboard: false,
    maxZoom: 19,
  });
  leaflet.tileLayer(settings.tileUrl, { maxZoom: 19 }).addTo(map);
  addAttribution(map, leaflet, note);

  const circle = leaflet.circle(centre, { ...circleStyle, radius: settings.radius }).addTo(map);
  const fit = () => map.fitBounds(circle.getBounds(), { maxZoom, padding: [12, 12] });
  fit();

  // The height of the map follows the grid, so it is measured again whenever its box changes.
  if (typeof ResizeObserver === 'function') {
    new ResizeObserver(() => {
      map.invalidateSize();
      fit();
    }).observe(element);
  }
}

function init(element) {
  const settings = readSettings(element);
  const leaflet = window.L;
  if (!settings || !leaflet || typeof leaflet.map !== 'function') {
    return;
  }

  const note = element.closest('.note-map') ?? element.parentElement;
  let started = false;
  const start = () => {
    if (started) {
      return;
    }

    started = true;
    try {
      draw(element, leaflet, settings, note);
    } catch {
      // A map that cannot start leaves the text alone.
      element.hidden = true;
    }
  };

  // The element is shown first (a hidden element never intersects); the map itself starts when it comes near the viewport.
  element.hidden = false;
  if (typeof IntersectionObserver !== 'function') {
    start();
    return;
  }

  const observer = new IntersectionObserver((entries) => {
    if (entries.some((entry) => entry.isIntersecting)) {
      observer.disconnect();
      start();
    }
  }, { rootMargin: '200px' });
  observer.observe(element);
}

for (const element of document.querySelectorAll('[data-listing-map]')) {
  init(element);
}
