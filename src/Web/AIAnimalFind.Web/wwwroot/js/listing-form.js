// Progressive enhancement for the poster of the listing form (FEAT-039, new and edit page). Every part of the form works without this file: the type is two
// radio buttons, the species four, the place and the photos have their own scripts. This module only keeps the poster in step with what the person chose.
// It is a same-origin module (the content security policy allows no inline script or style). It reads and writes no storage and no cookie, makes no request,
// builds no HTML and sets no style: every text it shows is written by the server in a data- attribute and is set with textContent only. It changes the
// fields it owns (nothing else) and starts only where there is a poster ([data-kind]).

const TYPE_FIELD = 'Input.Type';
const WHERE_NOW_FIELD = 'Input.WhereNow';

// The pills that ask for the name of a shelter or a clinic (the value of the radio, as the form posts it).
const NAMED_PLACES = ['Shelter', 'VetClinic'];

function typeRadios() {
  return [...document.querySelectorAll(`input[type="radio"][name="${TYPE_FIELD}"]`)];
}

// The chosen type as the form posts it ("Lost", "Found") or an empty text when nothing is chosen (or the page has no switch: the edit page).
function chosenType() {
  const checked = typeRadios().find((radio) => radio.checked);
  return checked ? checked.value : '';
}

function whereNowRadios() {
  return [...document.querySelectorAll(`input[type="radio"][name="${WHERE_NOW_FIELD}"]`)];
}

// The colour of the plate and every text that follows the type (the word on the plate, the heading, the date question, the place title, the photo hint).
function syncKind(paper) {
  if (typeRadios().length === 0) {
    return;
  }

  const kind = chosenType().toLowerCase() || 'none';
  paper.dataset.kind = kind;
  for (const element of document.querySelectorAll('[data-kind-text]')) {
    const text = element.dataset[kind];
    if (typeof text === 'string' && text.length > 0) {
      element.textContent = text;
    }
  }
}

// Found-only questions (US-4): "Where is the animal now" belongs to a Found listing, and its name field is for a shelter or a clinic only (a sighting, the finder
// and no pill ask for none). The server renders the field always, so without this file nothing is out of reach, and enforces the same rules; a field with an error stays.
function syncFoundBlocks() {
  const foundBlock = document.querySelector('[data-found-only]');
  if (!foundBlock) {
    return;
  }

  if (typeRadios().length > 0) {
    foundBlock.hidden = chosenType() === 'Lost';
  }

  const nameBlock = foundBlock.querySelector('[data-where-now-name]');
  if (nameBlock) {
    const chosen = whereNowRadios().find((radio) => radio.checked);
    nameBlock.hidden = !(chosen && NAMED_PLACES.includes(chosen.value)) && !nameBlock.querySelector('[aria-invalid="true"]');
  }
}

// The radius slider (FEAT-039): a helper for the number field, which stays the only radius that is posted (the slider has no name and is hidden until this runs). It has 28 steps:
// 50 to 500 by 50, to 1000 by 100, to 5000 by 500 and to 10000 by 1000. Moving it writes the number and sends an input event from the number field (the circle on the map listens to
// it). Typing a number moves the slider to the nearest step and never changes the number: a wrong number stays and gets the error of the server.
const RADIUS_STEPS = (() => {
  const steps = [];
  const ranges = [[50, 500, 50], [600, 1000, 100], [1500, 5000, 500], [6000, 10000, 1000]];
  for (const [from, to, by] of ranges) {
    for (let value = from; value <= to; value += by) {
      steps.push(value);
    }
  }

  return steps;
})();

function nearestStep(value) {
  let best = 0;
  for (let index = 1; index < RADIUS_STEPS.length; index += 1) {
    if (Math.abs(RADIUS_STEPS[index] - value) < Math.abs(RADIUS_STEPS[best] - value)) {
      best = index;
    }
  }

  return best;
}

function initRadiusSlider() {
  const slider = document.querySelector('input[data-radius-range]');
  const number = document.getElementById('radiusMetres');
  if (!slider || !number) {
    return;
  }

  const show = (index) => {
    slider.value = String(index);
    slider.setAttribute('aria-valuetext', `${RADIUS_STEPS[index]} m`);
  };

  slider.min = '0';
  slider.max = String(RADIUS_STEPS.length - 1);
  slider.step = '1';
  slider.hidden = false;

  const follow = () => {
    const typed = Number(number.value);
    if (number.value.trim() !== '' && Number.isFinite(typed)) {
      show(nearestStep(typed));
    }
  };

  slider.addEventListener('input', () => {
    const index = Number.parseInt(slider.value, 10);
    if (Number.isInteger(index) && index >= 0 && index < RADIUS_STEPS.length) {
      show(index);
      number.value = String(RADIUS_STEPS[index]);
      number.dispatchEvent(new Event('input', { bubbles: true }));
    }
  });
  number.addEventListener('input', follow);
  number.addEventListener('change', follow);
  follow();
  window.addEventListener('pageshow', follow);
}

function initPoster() {
  const paper = document.querySelector('[data-kind]');
  if (!paper) {
    return;
  }

  const update = () => {
    syncKind(paper);
    syncFoundBlocks();
  };

  for (const radio of typeRadios()) {
    radio.addEventListener('change', update);
  }

  for (const radio of whereNowRadios()) {
    radio.addEventListener('change', syncFoundBlocks);
  }

  update();
  initRadiusSlider();

  // The Back button restores the choices of the form without a new load of the page.
  window.addEventListener('pageshow', update);
}

initPoster();
