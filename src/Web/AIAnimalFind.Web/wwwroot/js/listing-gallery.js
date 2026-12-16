// The enlarged photos of the listing page (FEAT-035, slice 9). Progressive enhancement: the links of the photos keep working without this file (the large photo opens the full file, a small
// one loads the page with ?photo=n). With it, a plain click on any photo opens a native <dialog> at that photo; the page does not reload and its address does not change.
// Same-origin module. The only requests it makes are the photo files the page already links to (an image element, never fetch or XHR); no storage, no cookie, no HTML built from text.

const dialogs = document.querySelectorAll('[data-gallery]');
for (const root of dialogs) {
  init(root);
}

function init(root) {
  const dialog = root.querySelector('[data-gallery-dialog]');
  if (!dialog || typeof dialog.showModal !== 'function') {
    return;
  }

  const items = [...root.querySelectorAll('[data-gallery-n]')]
    .map((link) => ({
      link,
      number: Number.parseInt(link.dataset.galleryN ?? '', 10),
      full: link.dataset.galleryFull ?? '',
      thumb: link.dataset.galleryThumb ?? '',
      alt: link.dataset.galleryAlt ?? '',
    }))
    .filter((item) => Number.isFinite(item.number) && item.full && item.thumb)
    .sort((a, b) => a.number - b.number);
  if (items.length === 0) {
    return;
  }

  const image = dialog.querySelector('[data-gallery-image]');
  const failed = dialog.querySelector('[data-gallery-failed]');
  const counter = dialog.querySelector('[data-gallery-count]');
  const thumbsList = dialog.querySelector('[data-gallery-thumbs]');
  const many = items.length > 1;
  const thumbButtons = [];
  let current = 0;
  let token = 0;
  let opener = null;

  if (many && thumbsList) {
    items.forEach((item, index) => {
      const entry = document.createElement('li');
      const button = document.createElement('button');
      const picture = document.createElement('img');
      button.type = 'button';
      button.className = 'lightbox-thumb';
      button.setAttribute('aria-label', item.alt);
      picture.src = item.thumb;
      picture.alt = '';
      picture.loading = 'lazy';
      button.append(picture);
      button.addEventListener('click', () => show(index));
      entry.append(button);
      thumbsList.append(entry);
      thumbButtons.push(button);
    });
  }

  const wrap = (index) => (index + items.length) % items.length;

  function preload(index) {
    const picture = new Image();
    picture.src = items[wrap(index)].full;
  }

  function show(index) {
    current = wrap(index);
    const item = items[current];
    const mine = ++token;
    failed.hidden = true;
    image.hidden = false;
    image.alt = item.alt;
    // The small photo stands in until the full file has loaded.
    image.src = item.thumb;
    image.classList.add('is-loading');
    const full = new Image();
    full.addEventListener('load', () => {
      if (mine === token) {
        image.src = item.full;
        image.classList.remove('is-loading');
      }
    });
    full.addEventListener('error', () => {
      if (mine === token) {
        image.hidden = true;
        failed.hidden = false;
        failed.textContent = dialog.dataset.failed ?? '';
      }
    });
    full.src = item.full;
    if (many) {
      preload(current + 1);
      preload(current - 1);
      if (counter) {
        counter.textContent = `${current + 1} / ${items.length}`;
      }

      thumbButtons.forEach((button, position) => {
        if (position === current) {
          button.setAttribute('aria-current', 'true');
          button.scrollIntoView?.({ block: 'nearest', inline: 'center' });
        } else {
          button.removeAttribute('aria-current');
        }
      });
    }
  }

  function open(index, link) {
    opener = link;
    show(index);
    document.documentElement.classList.add('lightbox-open');
    dialog.showModal();
    dialog.querySelector('[data-gallery-close]')?.focus();
  }

  for (const [index, item] of items.entries()) {
    item.link.addEventListener('click', (event) => {
      // A modified click or a middle button keeps its normal meaning (new tab, new window, download).
      if (event.defaultPrevented || event.button !== 0 || event.ctrlKey || event.shiftKey || event.metaKey || event.altKey) {
        return;
      }

      event.preventDefault();
      open(index, item.link);
    });
  }

  dialog.querySelector('[data-gallery-close]')?.addEventListener('click', () => dialog.close());
  dialog.querySelector('[data-gallery-prev]')?.addEventListener('click', () => show(current - 1));
  dialog.querySelector('[data-gallery-next]')?.addEventListener('click', () => show(current + 1));

  // A click on the dark area closes it (the dialog itself and the empty part of the stage, never the photo or a button).
  dialog.addEventListener('click', (event) => {
    if (event.target === dialog || event.target.hasAttribute?.('data-gallery-backdrop')) {
      dialog.close();
    }
  });

  dialog.addEventListener('keydown', (event) => {
    if (!many || event.ctrlKey || event.metaKey || event.altKey) {
      return;
    }

    if (event.key === 'ArrowRight') {
      event.preventDefault();
      show(current + 1);
    } else if (event.key === 'ArrowLeft') {
      event.preventDefault();
      show(current - 1);
    } else if (event.key === 'Home') {
      event.preventDefault();
      show(0);
    } else if (event.key === 'End') {
      event.preventDefault();
      show(items.length - 1);
    }
  });

  // Swipe on a touch screen.
  let startX = null;
  dialog.addEventListener('touchstart', (event) => {
    startX = event.touches.length === 1 ? event.touches[0].clientX : null;
  }, { passive: true });
  dialog.addEventListener('touchend', (event) => {
    if (many && startX !== null && event.changedTouches.length === 1) {
      const distance = event.changedTouches[0].clientX - startX;
      if (Math.abs(distance) > 50) {
        show(current + (distance < 0 ? 1 : -1));
      }
    }

    startX = null;
  }, { passive: true });

  // Escape, the close button and the dark area all end here: the scroll lock goes and the focus returns to the clicked photo.
  dialog.addEventListener('close', () => {
    document.documentElement.classList.remove('lightbox-open');
    token++;
    opener?.focus();
    opener = null;
  });
}
