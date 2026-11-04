// The decorative dog on the sign-in and registration pages. Both pages work fully without this file.
// State comes only from which element has focus and from the show-password button's aria-pressed. This file never touches what
// a person types in a password field and listens to no key or text event. It sends nothing, stores nothing and logs nothing.
// The content security policy allows no style attribute: eyes move through the SVG transform attribute, ears through CSS and data-dog-state.

const PASSWORD = '[data-password-input]';
const TOGGLE = '[data-password-toggle]';
// In SVG units. The eye has radius 11 and the dot radius 3.5, so the dot stays inside the eye at full reach.
const REACH = 6;
const GLINT_REACH = 6;
const AHEAD = 'translate(2 -2.5)';
// The point between the eyes, in SVG units, and the distance in screen pixels at which the eyes reach their limit.
const EYES_X = 200;
const EYES_Y = 170;
const FULL_AT = 160;

// The password field an element belongs to: the field itself or its show-password button.
function fieldOf(element) {
  if (!(element instanceof Element)) {
    return null;
  }

  if (element.matches(PASSWORD)) {
    return element;
  }

  return element.matches(TOGGLE) ? document.getElementById(element.getAttribute('aria-controls')) : null;
}

function isShown(field) {
  const toggle = document.querySelector(`${TOGGLE}[aria-controls="${CSS.escape(field.id)}"]`);
  return toggle?.getAttribute('aria-pressed') === 'true';
}

function look(dog, x, y) {
  for (const eye of dog.querySelectorAll('[data-dog-eye]')) {
    eye.setAttribute('transform', `translate(${(x * REACH).toFixed(1)} ${(y * REACH).toFixed(1)})`);
  }

  for (const glint of dog.querySelectorAll('[data-dog-glint]')) {
    glint.setAttribute('transform', `translate(${(x * GLINT_REACH).toFixed(1)} ${(y * GLINT_REACH).toFixed(1)})`);
  }
}

// Eyes at rest, matching the markup: nothing to follow, so the dot sits where a light above would put it.
function lookAhead(dog) {
  for (const eye of dog.querySelectorAll('[data-dog-eye]')) {
    eye.setAttribute('transform', 'translate(0 0)');
  }

  for (const glint of dog.querySelectorAll('[data-dog-glint]')) {
    glint.setAttribute('transform', AHEAD);
  }
}

// Turns the eyes along the true line from between the eyes to a point on the screen, full reach from FULL_AT pixels away. A hidden dog is left alone.
function lookAt(dog, pointX, pointY) {
  const matrix = dog.getScreenCTM();
  if (!matrix || dog.getBoundingClientRect().width === 0) {
    return;
  }

  const between = new DOMPoint(EYES_X, EYES_Y).matrixTransform(matrix);
  const x = pointX - between.x;
  const y = pointY - between.y;
  const distance = Math.hypot(x, y);
  const scale = distance === 0 ? 0 : Math.min(1, distance / FULL_AT) / distance;
  look(dog, x * scale, y * scale);
}

function start() {
  const dogs = Array.from(document.querySelectorAll('[data-dog]'));
  if (!dogs[0]) {
    return null;
  }

  const still = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
  const listeners = new AbortController();
  const signal = listeners.signal;
  let pointer = null;
  let frame = 0;
  let mode = 'rest';

  const followPointer = () => {
    frame = 0;
    if (mode !== 'covered' && pointer) {
      for (const dog of dogs) {
        lookAt(dog, pointer.x, pointer.y);
      }
    }
  };

  // Applied at once, not in a frame, so moving between two password fields never shows the eyes in between.
  const show = (field) => {
    mode = field ? (isShown(field) ? 'peek' : 'covered') : 'rest';
    for (const dog of dogs) {
      dog.dataset.dogState = mode;
      if (still) {
        lookAhead(dog);
      } else if (mode === 'peek') {
        const box = field.getBoundingClientRect();
        lookAt(dog, box.left + box.width / 2, box.top + box.height / 2);
      } else if (mode === 'covered' || !pointer) {
        lookAhead(dog);
      }
    }

    if (mode === 'rest' && !still && !frame) {
      frame = window.requestAnimationFrame(followPointer);
    }
  };

  document.addEventListener('focusin', (event) => show(fieldOf(event.target)), { signal });
  document.addEventListener('focusout', (event) => show(fieldOf(event.relatedTarget)), { signal });

  // Some browsers do not focus a button on click, so the button that changed also names the field.
  const pressed = new MutationObserver((changes) => {
    show(fieldOf(document.activeElement) ?? fieldOf(changes[0].target));
  });
  for (const toggle of document.querySelectorAll(TOGGLE)) {
    pressed.observe(toggle, { attributes: true, attributeFilter: ['aria-pressed'] });
  }

  // Only a mouse or pen moves the eyes: a touch has no pointer to follow.
  if (!still) {
    document.addEventListener('pointermove', (event) => {
      if (event.pointerType === 'touch') {
        return;
      }

      pointer = { x: event.clientX, y: event.clientY };
      if (!frame) {
        frame = window.requestAnimationFrame(followPointer);
      }
    }, { passive: true, signal });
  }

  // A form that came back with autofocus on a password field starts covered.
  show(fieldOf(document.activeElement));

  return () => {
    listeners.abort();
    pressed.disconnect();
    window.cancelAnimationFrame(frame);
  };
}

let stop = null;

function init() {
  stop?.();
  stop = start();
}

const motion = window.matchMedia('(prefers-reduced-motion: reduce)');
motion.addEventListener('change', init);

// Coming back with the Back button restores the page without running this file again, the way forms.js handles it.
window.addEventListener('pagehide', () => {
  stop?.();
  stop = null;
});
window.addEventListener('pageshow', (event) => {
  if (event.persisted) {
    init();
  }
});

// The site has no Blazor script today, so every navigation is a full page load. If enhanced navigation is ever added, this picks it up.
window.Blazor?.addEventListener?.('enhancedload', init);

init();
