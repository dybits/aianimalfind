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

  // The Back button restores the choices of the form without a new load of the page.
  window.addEventListener('pageshow', update);
}

initPoster();
