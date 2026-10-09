// Development-only test page for POST /api/auth/google (FEAT-003, ADR-0009). No framework, no inline script, nothing is
// stored in the browser (no cookies, no local or session storage) and nothing is put into the URL.
(() => {
  'use strict';

  const app = document.getElementById('app');
  const clientId = app.dataset.clientId;
  const statusLine = document.getElementById('status');
  const output = document.getElementById('output');
  const repeatButton = document.getElementById('repeat');
  let lastBody = null;

  const toBase64Url = (bytes) => {
    let text = '';
    for (const byte of bytes) {
      text += String.fromCharCode(byte);
    }

    return btoa(text).replaceAll('+', '-').replaceAll('/', '_').replace(/=+$/, '');
  };

  // The nonce verifier is 32 random bytes (43 base64url characters). The nonce that Google puts into the ID token is
  // BASE64URL(SHA-256(verifier)), where the hash is taken over the ASCII text of the verifier. A new pair for every sign-in.
  const newNonce = async () => {
    const raw = new Uint8Array(32);
    crypto.getRandomValues(raw);
    const verifier = toBase64Url(raw);
    const digest = await crypto.subtle.digest('SHA-256', new TextEncoder().encode(verifier));
    return { verifier, nonce: toBase64Url(new Uint8Array(digest)) };
  };

  const show = async (response) => {
    statusLine.textContent = `HTTP ${response.status} ${response.statusText}`;
    const text = await response.text();
    try {
      output.textContent = JSON.stringify(JSON.parse(text), null, 2);
    } catch {
      output.textContent = text;
    }
  };

  const post = async (body) => {
    statusLine.textContent = 'Sending...';
    output.textContent = '';
    const response = await fetch('/api/auth/google', {
      method: 'POST',
      credentials: 'omit',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(body),
    });
    await show(response);
  };

  let verifier = null;

  const initialize = async () => {
    const pair = await newNonce();
    verifier = pair.verifier;
    google.accounts.id.initialize({
      client_id: clientId,
      nonce: pair.nonce,
      auto_select: false,
      callback: async (credential) => {
        lastBody = { idToken: credential.credential, nonceVerifier: verifier };
        repeatButton.disabled = false;
        try {
          await post(lastBody);
        } finally {
          // The proof is single use: the next sign-in needs a new nonce.
          await initialize();
          renderButton();
        }
      },
    });
  };

  const renderButton = () => {
    const holder = document.getElementById('button');
    holder.replaceChildren();
    google.accounts.id.renderButton(holder, { theme: 'outline', size: 'large', text: 'signin_with' });
  };

  repeatButton.addEventListener('click', async () => {
    if (lastBody !== null) {
      await post(lastBody);
    }
  });

  // Google Identity Services calls this when its library has loaded.
  window.onGoogleLibraryLoad = async () => {
    await initialize();
    renderButton();
  };
})();
