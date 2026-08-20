// Who is signed in, on every page.
//
// Loaded first, before each page's own script, and it does three things:
//
//   1. Puts "signed in as <name> (<role>) · Sign out" into the page's eyebrow line.
//   2. Hides whatever this role cannot use, by CSS rather than by asking each page to remember.
//   3. Sends the browser back to the sign-in page when a session ends mid-visit.
//
// The third is the one that matters. A session can end while a page is open - the cookie expires,
// an administrator resets the password, the account is suspended - and every page here is a page
// somebody leaves open for hours. Without this the wall would simply stop updating and the archive
// would show an error nobody could act on, which is a bad way to be told to sign in again.
//
// **None of this is the security boundary.** Hiding a button is a courtesy to the person using the
// page; the server refuses the request regardless, which is where the actual rule lives. A page
// that hid the button and left the endpoint open would be exactly the wrong way round.

(() => {
  const state = { loaded: false, signedIn: false, name: null, role: 'viewer', can: {} };

  window.CamWatch = window.CamWatch || {};
  window.CamWatch.session = state;

  // Injected synchronously, before the body is parsed, so a viewer never sees a Settings button
  // appear and then vanish. Which of these survive is decided in paint(), once the role is known.
  const css = document.createElement('style');
  css.textContent = `
    [data-needs]{display:none !important}
    .cw-who{font-family:"IBM Plex Mono",monospace;font-size:.72rem;letter-spacing:.04em;
            text-transform:uppercase;opacity:.85;white-space:nowrap}
    .cw-who a{color:inherit}
    .cw-who .cw-role{opacity:.7}
  `;
  document.head.appendChild(css);

  // ---------------------------------------------------------------- 401 handling

  const realFetch = window.fetch.bind(window);

  // Patched once here rather than at every call site: there are five pages and dozens of calls,
  // and the one that gets forgotten is the one that fails silently at 3am.
  window.fetch = async (input, init) => {
    const response = await realFetch(input, init);

    if (response.status === 401 && !signingOut) {
      const url = new URL(typeof input === 'string' ? input : input.url, location.href);
      if (url.origin === location.origin && url.pathname.startsWith('/api')
          && !url.pathname.startsWith('/api/session')) {
        toLogin();
      }
    }

    return response;
  };

  let signingOut = false;

  function toLogin(extra = '') {
    const next = encodeURIComponent(location.pathname + location.search);
    location.replace(`/login.html?next=${next}${extra}`);
  }

  // ---------------------------------------------------------------- chrome

  function esc(s) {
    return String(s ?? '').replace(/[&<>"']/g, c =>
      ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  }

  function paint() {
    // Anything this role may use has its data-needs attribute *removed*, which stops the hiding
    // rule above matching and leaves the element styled by the page's own CSS.
    //
    // The tempting alternative - a second rule setting display:revert - is wrong here: `revert`
    // goes back to the browser's default, discarding the page's own `display:flex` on a control
    // label. Removing the attribute is what leaves the page's layout exactly as its author wrote it.
    const allowed = new Set(['viewer']);
    if (state.can.hold) allowed.add('operator');
    if (state.can.administer) { allowed.add('operator'); allowed.add('admin'); }

    for (const el of document.querySelectorAll('[data-needs]')) {
      if (allowed.has(el.dataset.needs)) el.removeAttribute('data-needs');
      else el.remove();
    }

    const eyebrow = document.querySelector('.eyebrow');
    if (!eyebrow || !state.signedIn) return;

    const who = document.createElement('span');
    who.className = 'cw-who';
    who.innerHTML =
      ` · ${esc(state.name)} <span class="cw-role">(${esc(state.role)})</span> · ` +
      `<a href="#" id="cw-signout">Sign out</a>`;
    eyebrow.appendChild(who);

    document.querySelector('#cw-signout').addEventListener('click', async e => {
      e.preventDefault();
      signingOut = true;
      await realFetch('/api/session/signout', { method: 'POST' });
      location.replace('/login.html');
    });
  }

  // ---------------------------------------------------------------- start

  window.CamWatch.ready = (async () => {
    try {
      const res = await realFetch('/api/session');
      Object.assign(state, await res.json(), { loaded: true });
    } catch {
      // Nothing to say here that the page will not say better when its own calls fail.
      state.loaded = true;
      return state;
    }

    if (!state.signedIn) { toLogin(); return state; }
    if (state.mustChangePassword) { toLogin('&change=1'); return state; }

    if (document.readyState === 'loading')
      document.addEventListener('DOMContentLoaded', paint, { once: true });
    else paint();

    return state;
  })();
})();
