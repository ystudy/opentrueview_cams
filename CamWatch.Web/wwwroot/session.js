// The chrome every page shares: where you are, where else you can go, and who you are.
//
// Loaded first, before each page's own script, and it does four things:
//
//   1. Draws the navigation bar - the same links, in the same order, in the same place.
//   2. Puts "<name> (<role>) · Sign out" at the end of it.
//   3. Hides whatever this role cannot use, by CSS rather than by asking each page to remember.
//   4. Sends the browser back to the sign-in page when a session ends mid-visit.
//
// **The navigation lives here because it was written seven times and drifted seven ways.** Before
// this it was three different things: ghost buttons mixed in among the filter controls on the wall
// and the archive, plain unstyled buttons on review, and a row of text links up in the eyebrow on
// health, log, machine and settings - so it changed shape *and* moved to a different part of the
// page depending on where you had come from. Worse, each page listed every page except itself, so
// the remaining items slid along: Review was second on the archive and third on health. And review
// had simply lost its Settings link, which nobody had noticed because there was no single list to
// notice it was missing from.
//
// So there is one list, below, and every page gets all of it. The page you are on is rendered as a
// marked, unclickable item rather than left out - which is what actually stops things moving,
// because the alternative is every other link shifting one place along on every page.
//
// The bar is full width and outside each page's own .wrap on purpose: those wraps are 1600px on
// the wall, 1100px on health and 940px on settings, so a bar inside one would be a different
// width on every page - the same complaint in a different disguise.
//
// The fourth item is the one that matters most. A session can end while a page is open - the
// cookie expires, an administrator resets the password, the account is suspended - and every page
// here is a page somebody leaves open for hours. Without this the wall would simply stop updating
// and the archive would show an error nobody could act on, which is a bad way to be told to sign
// in again.
//
// **None of this is the security boundary.** Hiding a button is a courtesy to the person using the
// page; the server refuses the request regardless, which is where the actual rule lives. A page
// that hid the button and left the endpoint open would be exactly the wrong way round.

(() => {
  const state = { loaded: false, signedIn: false, name: null, role: 'viewer', can: {} };

  window.CamWatch = window.CamWatch || {};
  window.CamWatch.session = state;

  /// Every page, in one order, once. Adding a page here puts it in the bar everywhere; there is
  /// nowhere else to remember to add it, which is the whole point of the list existing.
  const PAGES = [
    { href: '/',              label: 'Live wall' },
    { href: '/clips.html',    label: 'Clips' },
    { href: '/review.html',   label: 'Review' },
    { href: '/health.html',   label: 'Health' },
    { href: '/log.html',      label: 'Log',      needs: 'admin' },
    { href: '/machine.html',  label: 'Machine',  needs: 'admin' },
    { href: '/settings.html', label: 'Settings', needs: 'admin' }
  ];

  // Injected synchronously, before the body is parsed, so a viewer never sees a Settings button
  // appear and then vanish. Which of these survive is decided in paint(), once the role is known.
  const css = document.createElement('style');
  css.textContent = `
    [data-needs]{display:none !important}

    .cw-bar{display:flex;align-items:center;gap:.2rem .8rem;flex-wrap:wrap;
            padding:.45rem 1.25rem;border-bottom:1px solid var(--line);
            background:var(--surface);
            font-family:"IBM Plex Mono",ui-monospace,monospace;font-size:.74rem}
    .cw-bar .cw-mark{letter-spacing:.14em;text-transform:uppercase;font-weight:600;
            color:var(--muted);margin-right:.3rem;white-space:nowrap}
    .cw-bar .cw-links{display:flex;flex-wrap:wrap;gap:.15rem}
    /* Scoped to .cw-links rather than to the bar, because the bar also contains the Sign out
       link - and styling that as a navigation tab gave it display:block, which put it on a line
       of its own and made the bar two rows tall on every page. */
    .cw-bar .cw-links a,.cw-bar .cw-links .cw-here{display:block;padding:.28rem .58rem;
            border-radius:5px;text-decoration:none;white-space:nowrap;color:var(--ink-2)}
    .cw-bar .cw-links a:hover{background:var(--surface-2);color:var(--ink)}
    .cw-bar .cw-links a:focus-visible,
    .cw-bar .cw-links .cw-here:focus-visible{outline:2px solid var(--focus);outline-offset:2px}
    .cw-bar .cw-links .cw-here{background:var(--confirmed);color:#fff;font-weight:600}
    .cw-bar .cw-gap{flex:1 1 auto}

    .cw-who{font-family:"IBM Plex Mono",ui-monospace,monospace;font-size:.72rem;letter-spacing:.04em;
            text-transform:uppercase;opacity:.85;white-space:nowrap;color:var(--muted)}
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

    const bar = document.querySelector('.cw-bar');
    if (!bar || !state.signedIn) return;

    const who = document.createElement('span');
    who.className = 'cw-who';
    who.innerHTML =
      `${esc(state.name)} <span class="cw-role">(${esc(state.role)})</span> · ` +
      `<a href="#" id="cw-signout">Sign out</a>`;
    bar.appendChild(who);

    document.querySelector('#cw-signout').addEventListener('click', async e => {
      e.preventDefault();
      signingOut = true;
      await realFetch('/api/session/signout', { method: 'POST' });
      location.replace('/login.html');
    });
  }

  /// The bar itself, built before the session call comes back so the page does not visibly jump
  /// when it does. The admin links carry data-needs and are therefore hidden by the rule above
  /// until paint() decides - the same mechanism the pages already used for their own controls,
  /// rather than a second one that would need keeping in step with it.
  function bar() {
    if (!document.body || document.querySelector('.cw-bar')) return;

    // '/' and '/index.html' are the same page, and treating them as different would leave the
    // wall the one page whose bar looks like every other page's.
    const here = location.pathname === '/index.html' ? '/' : location.pathname;

    const nav = document.createElement('div');
    nav.className = 'cw-bar';
    nav.innerHTML =
      `<span class="cw-mark">CamWatch</span>` +
      `<span class="cw-links">` +
      PAGES.map(p => {
        const needs = p.needs ? ` data-needs="${p.needs}"` : '';
        return p.href === here
          // Present but not a link. Leaving it out is what made every other item move.
          ? `<span class="cw-here" aria-current="page"${needs}>${esc(p.label)}</span>`
          : `<a href="${p.href}"${needs}>${esc(p.label)}</a>`;
      }).join('') +
      `</span><span class="cw-gap"></span>`;

    document.body.prepend(nav);
  }

  if (document.readyState === 'loading')
    document.addEventListener('DOMContentLoaded', bar, { once: true });
  else bar();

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
      document.addEventListener('DOMContentLoaded', () => { bar(); paint(); }, { once: true });
    else { bar(); paint(); }

    return state;
  })();
})();
