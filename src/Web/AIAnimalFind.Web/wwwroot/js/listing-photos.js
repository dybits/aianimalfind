// Progressive enhancement for the photo field of the listing form: it checks the chosen files before the upload (count, size, type),
// shows local previews and makes very large photos smaller. The server checks everything again; without this file the form still works.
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

function showPreviews(list, files, altText) {
  clearPreviews(list);
  for (const file of files) {
    const item = document.createElement('li');
    const image = document.createElement('img');
    image.src = URL.createObjectURL(file);
    image.alt = altText ?? '';
    image.width = 96;
    image.height = 96;
    item.append(image);
    list.append(item);
  }
}

// A photo wider or taller than the limit is redrawn smaller as a JPEG (quality 0.9). Where the browser cannot do that, or anything
// fails, the original is kept: the server shrinks it anyway.
async function shrink(file, maxSide) {
  try {
    const bitmap = await createImageBitmap(file);
    const longSide = Math.max(bitmap.width, bitmap.height);
    if (longSide <= maxSide) {
      bitmap.close();
      return file;
    }

    const scale = maxSide / longSide;
    const canvas = document.createElement('canvas');
    canvas.width = Math.round(bitmap.width * scale);
    canvas.height = Math.round(bitmap.height * scale);
    canvas.getContext('2d').drawImage(bitmap, 0, 0, canvas.width, canvas.height);
    bitmap.close();

    const blob = await new Promise((resolve) => canvas.toBlob(resolve, 'image/jpeg', 0.9));
    if (!blob || blob.size >= file.size) {
      return file;
    }

    const name = file.name.replace(/\.[^.]+$/, '') + '.jpg';
    return new File([blob], name, { type: 'image/jpeg' });
  } catch {
    return file;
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

    input.addEventListener('change', async () => {
      let files = [...input.files];
      say(output, '');
      if (list) {
        clearPreviews(list);
      }

      if (files.length === 0) {
        return;
      }

      if (files.length > maxCount) {
        say(output, input.dataset.messageTooMany);
        input.value = '';
        return;
      }

      if (files.some((file) => !allowedTypes.includes(file.type))) {
        say(output, input.dataset.messageType);
        input.value = '';
        return;
      }

      if (canReplaceFiles()) {
        files = await Promise.all(files.map((file) => shrink(file, maxSide)));
      }

      if (files.some((file) => file.size > maxBytes)) {
        say(output, input.dataset.messageTooLarge);
        input.value = '';
        return;
      }

      if (canReplaceFiles()) {
        setFiles(input, files);
      }

      if (list) {
        showPreviews(list, files, input.dataset.previewAlt);
      }
    });
  }
}

initPhotoInputs();
