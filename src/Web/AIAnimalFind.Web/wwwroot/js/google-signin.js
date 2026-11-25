// Google sign-in for /login and /register (FEAT-004 US-3, ADR-0009). A same-origin module: the content security policy allows no
// inline script. It loads Google Identity Services (GIS) from the one allowed address, renders the official button (explicit click,
// no One Tap) and posts the result to this site's own endpoint. Rules of this file:
//  - The nonce verifier (32 random bytes, base64url) lives in the variable `verifier` of ONE attempt. It is not written to markup,
//    storage, a cookie, a URL or the console, and a new one is made for every attempt, also after an error.
//  - The Google ID token only exists inside the callback of the attempt and is dropped when the post is done.
//  - No storage, no cookie access, no HTML injection: texts come from data- attributes or from the server's fixed messages (textContent).
(() => {
  'use strict';

  const gisAddress = 'https://accounts.google.com/gsi/client';
  const root = document.querySelector('[data-google-signin]');
  if (!root) {
    return;
  }

  const holder = root.querySelector('[data-google-button]');
  const status = root.querySelector('[data-google-status]');
  const note = root.querySelector('[data-google-note]');
  const clientId = root.dataset.clientId;
  const endpoint = root.dataset.endpoint;
  const returnUrl = root.dataset.returnUrl ?? null;
  const csrfToken = root.dataset.csrfToken;
  const csrfHeader = root.dataset.csrfHeader || 'X-CSRF-TOKEN';
  const unavailableText = root.dataset.unavailableText ?? '';
  const errorText = root.dataset.errorText ?? '';
  const wakeText = root.dataset.wakeText ?? '';
  const wakeAfterMs = 5000;

  let verifier = null;
  let busy = false;

  const toBase64Url = (bytes) => {
    let text = '';
    for (const byte of bytes) {
      text += String.fromCharCode(byte);
    }

    return btoa(text).replaceAll('+', '-').replaceAll('/', '_').replace(/=+$/, '');
  };

  // The nonce that Google puts into the ID token is BASE64URL(SHA-256(ASCII text of the verifier)). Auth recomputes it.
  const newNonce = async () => {
    const raw = new Uint8Array(32);
    crypto.getRandomValues(raw);
    verifier = toBase64Url(raw);
    const digest = await crypto.subtle.digest('SHA-256', new TextEncoder().encode(verifier));
    return toBase64Url(new Uint8Array(digest));
  };

  const show = (message) => {
    status.textContent = message;
  };

  const showUnavailable = () => {
    verifier = null;
    holder.replaceChildren();
    if (note) {
      note.hidden = true;
    }

    show(unavailableText);
    root.hidden = false;
  };

  // Only a path inside this site is followed after the server answered.
  const isLocalPath = (value) =>
    typeof value === 'string' && value.startsWith('/') && !value.startsWith('//') && !value.includes('\\');

  const post = async (idToken, nonceVerifier) => {
    const reply = await fetch(endpoint, {
      method: 'POST',
      credentials: 'same-origin',
      cache: 'no-store',
      redirect: 'error',
      headers: { 'Content-Type': 'application/json', [csrfHeader]: csrfToken },
      body: JSON.stringify({ idToken, nonceVerifier, returnUrl }),
    });

    let data = null;
    try {
      data = await reply.json();
    } catch {
      data = null;
    }

    if (reply.ok && data && isLocalPath(data.redirectUrl)) {
      return { redirectUrl: data.redirectUrl };
    }

    return { message: data && typeof data.message === 'string' && data.message ? data.message : errorText };
  };

  const prepare = async () => {
    const nonce = await newNonce();
    google.accounts.id.initialize({
      client_id: clientId,
      nonce,
      auto_select: false,
      callback: onCredential,
    });

    holder.replaceChildren();
    google.accounts.id.renderButton(holder, { type: 'standard', theme: 'outline', size: 'large', text: 'signin_with', shape: 'rectangular', locale: 'en' });
  };

  async function onCredential(response) {
    if (busy) {
      return;
    }

    busy = true;
    const idToken = response.credential;
    const nonceVerifier = verifier;
    verifier = null; // single use: this attempt's proof is spent whatever the answer is
    show('');

    // After five seconds a cold backend is the likely reason: say so. The request itself is never cut short (a cold start can take up to 125 s).
    const wakeTimer = window.setTimeout(() => show(wakeText), wakeAfterMs);

    let followed = false;
    try {
      const result = await post(idToken, nonceVerifier);
      window.clearTimeout(wakeTimer);
      if (result.redirectUrl) {
        followed = true;
        window.location.assign(result.redirectUrl);
      } else {
        show(result.message);
      }
    } catch {
      window.clearTimeout(wakeTimer);
      show(errorText);
    }

    if (!followed) {
      // The next attempt, after any error, starts with a new verifier and a new nonce.
      busy = false;
      try {
        await prepare();
      } catch {
        showUnavailable();
      }
    }
  }

  if (!clientId || !endpoint || !csrfToken) {
    showUnavailable();
    return;
  }

  root.hidden = false;

  const script = document.createElement('script');
  script.src = gisAddress;
  script.async = true;
  script.defer = true;
  script.onload = () => {
    if (!window.google?.accounts?.id) {
      showUnavailable();
      return;
    }

    prepare().catch(showUnavailable);
  };
  script.onerror = showUnavailable;
  document.head.append(script);
})();
