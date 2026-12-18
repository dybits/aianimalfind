// Progressive enhancement for the photo field of the listing form: it checks the chosen files before the upload (count, size, type),
// shows local previews and makes photos over the size limit smaller (one at a time). The server checks everything again; without this file the form still works.
// It is a same-origin module. It reads and writes no storage and no cookie, and nothing leaves the page: previews use blob: addresses
// that are released as soon as the selection changes. The texts come from data- attributes written by the server.

const allowedTypes = ['image/jpeg', 'image/png', 'image/webp'];

function say(output, text) {
  if (output) {
    output.textContent = text ?? '';
  }
}

function clearPreviews(list) {
  for (const image of list.querySelectorAll('img')) {
    URL.revokeObjectURL(image.src);
  }

  list.replaceChildren();
}

function showPreviews(list, files, altText, captionText, optimised) {
  clearPreviews(list);
  for (const [index, file] of files.entries()) {
    const item = document.createElement('li');
    const image = document.createElement('img');
    image.src = URL.createObjectURL(file);
    image.alt = altText ?? '';
    image.width = 96;
    image.height = 96;
    item.append(image);
    if (optimised[index] && captionText) {
      const caption = document.createElement('span');
      caption.className = 'hint';
      caption.textContent = captionText;
      item.append(caption);
    }

    list.append(item);
  }
}

// A photo over the size limit is redrawn as a JPEG and tried down a short ladder of (longest side, quality) steps until it fits. The
// bitmap is decoded with the EXIF orientation applied, so the result is upright; the canvas drops all metadata (EXIF, GPS). Photos that
// already fit are left untouched. Where the browser cannot do this, or nothing fits, the caller shows the "too large" message.
const maxPixels = 50_000_000;
const lastStep = { side: 1600, quality: 0.6 };

function toJpegBlob(canvas, quality) {
  return new Promise((resolve) => canvas.toBlob(resolve, 'image/jpeg', quality));
}

async function compress(file, maxBytes, maxSide) {
  const ladder = [{ side: maxSide, quality: 0.85 }, { side: maxSide, quality: 0.7 }, lastStep];
  let bitmap;
  const canvas = document.createElement('canvas');
  try {
    bitmap = await createImageBitmap(file, { imageOrientation: 'from-image' });
    const longSide = Math.max(bitmap.width, bitmap.height);
    // The guard runs after the decode: it limits the canvas work, not the decode peak (the server caps decoding too).
    if (bitmap.width * bitmap.height > maxPixels) {
      return null;
    }

    for (const step of ladder) {
      const scale = Math.min(1, step.side / longSide);
      canvas.width = Math.max(1, Math.round(bitmap.width * scale));
      canvas.height = Math.max(1, Math.round(bitmap.height * scale));
      const context = canvas.getContext('2d');
      context.fillStyle = '#ffffff';
      context.fillRect(0, 0, canvas.width, canvas.height);
      context.drawImage(bitmap, 0, 0, canvas.width, canvas.height);

      const blob = await toJpegBlob(canvas, step.quality);
      if (blob && blob.size <= maxBytes) {
        const name = file.name.replace(/\.[^.]+$/, '') + '.jpg';
        return new File([blob], name, { type: 'image/jpeg' });
      }
    }

    return null;
  } catch {
    return null;
  } finally {
    if (bitmap) {
      bitmap.close();
    }

    canvas.width = 0;
    canvas.height = 0;
  }
}

function canReplaceFiles() {
  return typeof DataTransfer === 'function' && typeof createImageBitmap === 'function';
}

function setFiles(input, files) {
  const transfer = new DataTransfer();
  for (const file of files) {
    transfer.items.add(file);
  }

  input.files = transfer.files;
}

function initPhotoInputs() {
  for (const input of document.querySelectorAll('input[data-photos-input]')) {
    const container = input.closest('.field');
    const output = container?.querySelector('[data-photos-messages]');
    const list = container?.querySelector('[data-photos-preview]');
    const maxCount = Number.parseInt(input.dataset.maxCount, 10) || 5;
    const maxBytes = Number.parseInt(input.dataset.maxBytes, 10) || 5 * 1024 * 1024;
    const maxSide = Number.parseInt(input.dataset.maxSide, 10) || 2048;
    let busy = false;
    let run = 0;

    // The field is ready: from now on the style sheet lays the native input transparent over the big area, so dropping files works by itself. Without the script it stays visible.
    container?.setAttribute('data-photos-ready', '');

    // The note of the form cannot see a file list that a script changed, so every result (also a refusal, also a late "too large") sends one event that bubbles.
    const changed = () => input.dispatchEvent(new CustomEvent('photos-changed', { bubbles: true }));

    // While photos are being optimised the form cannot be sent (this listener runs before the guard of forms.js).
    input.form?.addEventListener(
      'submit',
      (event) => {
        if (busy) {
          event.preventDefault();
          event.stopImmediatePropagation();
        }
      },
      true,
    );

    input.addEventListener('change', async () => {
      const mine = ++run;
      busy = false;
      const files = [...input.files];
      const optimised = files.map(() => false);
      say(output, '');
      if (list) {
        clearPreviews(list);
      }

      if (files.length === 0) {
        busy = false;
        changed();
        return;
      }

      if (files.length > maxCount) {
        say(output, input.dataset.messageTooMany);
        input.value = '';
        busy = false;
        changed();
        return;
      }

      if (files.some((file) => !allowedTypes.includes(file.type))) {
        say(output, input.dataset.messageType);
        input.value = '';
        busy = false;
        changed();
        return;
      }

      const big = files.filter((file) => file.size > maxBytes);
      if (big.length > 0 && !canReplaceFiles()) {
        say(output, input.dataset.messageTooLarge);
        input.value = '';
        busy = false;
        changed();
        return;
      }

      if (big.length > 0) {
        busy = true;
        let position = 0;
        for (const [index, file] of files.entries()) {
          if (file.size <= maxBytes) {
            continue;
          }

          position += 1;
          say(
            output,
            (input.dataset.messageOptimising ?? '').replace('{n}', String(position)).replace('{m}', String(big.length)),
          );
          const smaller = await compress(file, maxBytes, maxSide);
          if (mine !== run) {
            return;
          }

          if (!smaller) {
            say(output, input.dataset.messageCompressFailed);
            input.value = '';
            busy = false;
            changed();
            return;
          }

          files[index] = smaller;
          optimised[index] = true;
        }

        say(output, '');
        setFiles(input, files);
        busy = false;
      }

      if (list) {
        showPreviews(list, files, input.dataset.previewAlt, input.dataset.messageOptimised, optimised);
      }

      changed();
    });
  }
}

initPhotoInputs();
