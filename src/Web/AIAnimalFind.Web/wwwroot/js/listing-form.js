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

// The note (FEAT-039): "what to fill in". The server writes only the plain names of the lines. This part gives each line its target, a drawn box and the hidden word "done" or "missing",
// and keeps the heading "n of m filled in". The rules are the simple ones of the server; a field that the server marked as wrong counts as missing until the person changes it, and
// "Ready to hang" is shown only when every required line is done and no server error is open, so the note never says more than the server checked. All texts are data- attributes.
const ANNOUNCE_DELAY_MS = 1000;

function byId(id) {
  return id ? document.getElementById(id) : null;
}

function fieldValue(id) {
  return byId(id)?.value ?? '';
}

function numberIn(id, limit) {
  const value = fieldValue(id).trim();
  const number = Number(value);
  return /^[+-]?\d+(\.\d+)?$/.test(value) && Number.isFinite(number) && Math.abs(number) <= limit;
}

function photoCount() {
  const input = byId('photos');
  const added = input?.files ? input.files.length : 0;
  // The edit page: the photos the listing has now, minus those ticked for removal, plus the new ones.
  const boxes = [...document.querySelectorAll('input[type="checkbox"][name="removePhotoIds"]')];
  return boxes.filter((box) => !box.checked).length + added;
}

// The rule of each line: true when the line is done.
const NOTE_RULES = {
  type: () => chosenType() !== '',
  photos: () => photoCount() > 0,
  species: () => document.querySelector('input[type="radio"][name="Input.Species"]:checked') !== null,
  date: () => {
    const input = byId('occurredOn');
    return Boolean(input) && input.value !== '' && input.validity.valid;
  },
  description: () => fieldValue('description').trim() !== '',
  place: () => numberIn('latitude', 90) && numberIn('longitude', 180),
  area: () => {
    const length = fieldValue('areaText').trim().length;
    return length >= 3 && length <= 100;
  },
  where: () => {
    const chosen = whereNowRadios().find((radio) => radio.checked);
    if (!chosen) {
      return false;
    }

    // A sighting is an answer too; a shelter or a clinic also needs its name.
    return !NAMED_PLACES.includes(chosen.value) || fieldValue('whereNowName').trim().length >= 2;
  },
};

// The fields of each line: where the server may have put an error, and what clears it when the person changes the field.
const NOTE_FIELDS = {
  type: ['type'],
  photos: ['photos'],
  species: ['species'],
  date: ['occurredOn'],
  description: ['description'],
  place: ['latitude', 'longitude'],
  area: ['areaText'],
  where: ['whereNow', 'whereNowName'],
};

function noteTarget(line) {
  const first = byId(line.dataset.target);
  const fallback = byId(line.dataset.targetFallback);
  let target = first && !first.hidden && first.offsetParent !== null ? first : fallback ?? first;
  if (line.dataset.noteLine === 'where' && NAMED_PLACES.includes(whereNowRadios().find((radio) => radio.checked)?.value) && fieldValue('whereNowName').trim().length < 2) {
    target = byId(line.dataset.targetName) ?? target;
  }

  return target;
}

function initNote() {
  const note = document.querySelector('[data-fill-note]');
  if (!note) {
    return;
  }

  const lines = [...note.querySelectorAll('[data-note-line]')].map((item) => ({
    item,
    key: item.dataset.noteLine,
    link: item.querySelector('[data-note-link]'),
    word: item.querySelector('[data-note-word]'),
    optional: item.hasAttribute('data-optional'),
  })).filter((line) => typeof NOTE_RULES[line.key] === 'function');
  const heading = note.querySelector('[data-note-heading]');
  const status = note.querySelector('[data-note-status]');
  const serverError = note.hasAttribute('data-has-errors');

  // A line whose field the server marked as wrong counts as missing until the person changes that field.
  const stale = new Set(lines.filter((line) => NOTE_FIELDS[line.key].some((id) => byId(id)?.matches('[aria-invalid="true"]'))).map((line) => line.key));

  const clearStale = (event) => {
    if (event.type === 'place-changed') {
      stale.delete('place');
      if (event.detail?.area) {
        stale.delete('area');
      }

      return;
    }

    for (const line of lines) {
      if (NOTE_FIELDS[line.key].some((id) => byId(id)?.contains(event.target))) {
        stale.delete(line.key);
      }
    }
  };

  let announced = null;
  let timer = 0;
  const refresh = () => {
    const where = lines.find((line) => line.key === 'where');
    if (where && typeRadios().length > 0) {
      where.item.hidden = chosenType() === 'Lost';
    }

    const shown = lines.filter((line) => !line.item.hidden);
    let done = 0;
    let required = true;
    for (const line of shown) {
      const ok = !stale.has(line.key) && NOTE_RULES[line.key]();
      line.item.toggleAttribute('data-done', ok);
      if (line.word) {
        line.word.textContent = ok ? note.dataset.wordDone : note.dataset.wordMissing;
      }

      if (ok) {
        done += 1;
      } else if (!line.optional) {
        required = false;
      }
    }

    const message = required && !serverError
      ? note.dataset.textReady
      : (note.dataset.textProgress ?? '').replace('{n}', String(done)).replace('{m}', String(shown.length));
    if (heading && message) {
      heading.textContent = message;
    }

    // One announcement, one second after the last change, only when the text really changed, never on loading.
    if (announced === null) {
      announced = heading?.textContent ?? '';
      return;
    }

    window.clearTimeout(timer);
    timer = window.setTimeout(() => {
      const current = heading?.textContent ?? '';
      if (status && current !== announced) {
        status.textContent = current;
        announced = current;
      }
    }, ANNOUNCE_DELAY_MS);
  };

  for (const line of lines) {
    const first = byId(line.item.dataset.target);
    if (line.link) {
      // An a without href cannot take the keyboard: the script gives it one. The click never changes the address.
      line.link.setAttribute('href', `#${first?.id ?? line.item.dataset.target}`);
      line.link.addEventListener('click', (event) => {
        event.preventDefault();
        const target = noteTarget(line.item);
        if (target) {
          target.scrollIntoView({ block: 'center' });
          target.focus({ preventScroll: true });
        }
      });
    }
  }

  note.setAttribute('data-note-ready', '');
  const form = note.closest('form') ?? document;
  for (const name of ['input', 'change', 'place-changed', 'photos-changed']) {
    form.addEventListener(name, (event) => {
      clearStale(event);
      refresh();
    });
  }

  refresh();
  window.addEventListener('pageshow', refresh);
}

function initPoster() {
  const paper = document.querySelector('.lp-paper[data-kind]');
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
  initNote();

  // The Back button restores the choices of the form without a new load of the page.
  window.addEventListener('pageshow', update);
}

initPoster();
