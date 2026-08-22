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

  window.OpenTrueView = window.OpenTrueView || {};
  window.OpenTrueView.session = state;

  /// Every page, in one order, once. Adding a page here puts it in the bar everywhere; there is
  /// nowhere else to remember to add it, which is the whole point of the list existing.
  const PAGES = [
    { href: '/',              label: 'Live wall' },
    { href: '/clips.html',    label: 'Clips' },
    { href: '/review.html',   label: 'Review' },
    { href: '/health.html',   label: 'Health' },
    // The log is not here. It is a card on the settings page that opens over it, because it is
    // read when somebody is already asking "what changed" - which is a settings question - and a
    // seventh tab for it made the bar longer for something opened once a month.
    { href: '/machine.html',  label: 'Machine',  needs: 'admin' },
    { href: '/settings.html', label: 'Settings', needs: 'admin' }
  ];

  // Injected synchronously, before the body is parsed, so a viewer never sees a Settings button
  // appear and then vanish. Which of these survive is decided in paint(), once the role is known.
  const css = document.createElement('style');
  css.textContent = `
    /* The one colour the palette did not have, added here rather than hardcoded at the point of
       use so it follows the theme like everything else.

       The palette is teal-based and has no green: --confirmed means "this check passed" and is on
       every page many times over. Recording is not a check result, it is a live state, and the
       convention for it is old enough and strong enough to be worth honouring - a green light
       means the thing is running. Reusing --confirmed would also have made the one element on the
       bar that changes by itself the same colour as everything that never does. */
    :root{--live:#1E7A45}
    @media (prefers-color-scheme: dark){:root:not([data-theme="light"]){--live:#45C077}}
    :root[data-theme="dark"]{--live:#45C077}

    [data-needs]{display:none !important}

    .otv-bar{display:flex;align-items:center;gap:.2rem .8rem;flex-wrap:wrap;
            padding:.45rem 1.25rem;border-bottom:1px solid var(--line);
            background:var(--surface);
            font-family:"IBM Plex Mono",ui-monospace,monospace;font-size:.74rem}
    .otv-bar .otv-mark{letter-spacing:.14em;text-transform:uppercase;font-weight:600;
            color:var(--muted);margin-right:.3rem;white-space:nowrap}
    .otv-bar .otv-links{display:flex;flex-wrap:wrap;gap:.15rem}
    /* Scoped to .otv-links rather than to the bar, because the bar also contains the Sign out
       link - and styling that as a navigation tab gave it display:block, which put it on a line
       of its own and made the bar two rows tall on every page. */
    .otv-bar .otv-links a,.otv-bar .otv-links .otv-here{display:block;padding:.28rem .58rem;
            border-radius:5px;text-decoration:none;white-space:nowrap;color:var(--ink-2)}
    .otv-bar .otv-links a:hover{background:var(--surface-2);color:var(--ink)}
    .otv-bar .otv-links a:focus-visible,
    .otv-bar .otv-links .otv-here:focus-visible{outline:2px solid var(--focus);outline-offset:2px}
    .otv-bar .otv-links .otv-here{background:var(--confirmed);color:#fff;font-weight:600}
    .otv-bar .otv-gap{flex:1 1 auto}

    .otv-who{font-family:"IBM Plex Mono",ui-monospace,monospace;font-size:.72rem;letter-spacing:.04em;
            text-transform:uppercase;opacity:.85;white-space:nowrap;color:var(--muted)}
    .otv-who a{color:inherit}
    .otv-who .otv-role{opacity:.7}

    /* The recorder light. Green for running, grey for stopped, amber for a heartbeat that has
       gone stale - which is the interesting one, because it means the recorder did not stop, it
       died. Deliberately not red anywhere: red on this bar should mean something is wrong, and a
       site that has chosen not to record is not wrong. */
    .otv-rec{display:inline-flex;align-items:center;gap:.4rem;padding:.26rem .6rem;
            border:1px solid var(--line);border-radius:999px;background:transparent;
            font:inherit;font-size:.72rem;letter-spacing:.04em;text-transform:uppercase;
            color:var(--muted);white-space:nowrap;cursor:default}
    .otv-rec[data-can="1"]{cursor:pointer}
    .otv-rec[data-can="1"]:hover{background:var(--surface-2);color:var(--ink)}
    .otv-rec:focus-visible{outline:2px solid var(--focus);outline-offset:2px}
    .otv-rec .otv-dot{width:.55rem;height:.55rem;border-radius:50%;background:var(--muted);
            flex:0 0 auto;box-shadow:0 0 0 0 transparent}
    .otv-rec[data-state="on"]{color:var(--live);border-color:var(--live)}
    .otv-rec[data-state="on"] .otv-dot{background:var(--live);
            animation:otv-pulse 2.4s ease-in-out infinite}
    .otv-rec[data-state="stale"]{color:var(--signal);border-color:var(--signal)}
    .otv-rec[data-state="stale"] .otv-dot{background:var(--signal)}
    .otv-rec[data-busy="1"]{opacity:.55}
    @keyframes otv-pulse{0%,100%{box-shadow:0 0 0 0 color-mix(in srgb,var(--live) 55%,transparent)}
                        70%{box-shadow:0 0 0 .32rem transparent}}
    @media (prefers-reduced-motion:reduce){.otv-rec[data-state="on"] .otv-dot{animation:none}}

    /* An explanation somebody can ask for, rather than a paragraph everybody has to read. Most
       of what this system does needs a sentence of why, and putting all of it on the page at
       once is how a settings page becomes an essay nobody finishes. */
    .otv-i{display:inline-flex;align-items:center;justify-content:center;
          width:1.02em;height:1.02em;min-width:1.02em;padding:0;margin-left:.3em;
          border:1px solid currentColor;border-radius:50%;background:transparent;
          color:inherit;opacity:.55;cursor:pointer;font:inherit;font-size:.78em;
          line-height:1;font-style:normal;font-weight:600;vertical-align:baseline}
    .otv-i:hover{opacity:1}
    .otv-i:focus-visible{outline:2px solid var(--focus);outline-offset:2px;opacity:1}

    #otv-info{border:1px solid var(--line);border-radius:10px;padding:0;max-width:34rem;
             width:calc(100vw - 2.5rem);background:var(--surface);color:var(--ink)}
    #otv-info::backdrop{background:rgba(0,0,0,.45)}
    #otv-info .otv-info-body{padding:1.1rem 1.3rem 1.2rem}
    #otv-info h3{margin:0 0 .5rem;font-size:.95rem}
    #otv-info p{margin:0 0 .6rem;font-size:.85rem;line-height:1.5;color:var(--ink-2)}
    #otv-info p:last-of-type{margin-bottom:0}
    #otv-info code{font-family:"IBM Plex Mono",ui-monospace,monospace;font-size:.8em;
                  background:var(--surface-2);padding:.05rem .3rem;border-radius:4px}
    #otv-info .otv-info-close{margin-top:1rem;font:inherit;font-size:.8rem;padding:.35rem .8rem;
                  border:1px solid var(--line);border-radius:6px;background:transparent;
                  color:var(--ink-2);cursor:pointer}
    #otv-info .otv-info-close:hover{background:var(--surface-2);color:var(--ink)}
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

    const bar = document.querySelector('.otv-bar');
    if (!bar || !state.signedIn) return;

    const who = document.createElement('span');
    who.className = 'otv-who';
    who.innerHTML =
      `${esc(state.name)} <span class="otv-role">(${esc(state.role)})</span> · ` +
      `<a href="#" id="otv-signout">Sign out</a>`;
    bar.appendChild(who);

    document.querySelector('#otv-signout').addEventListener('click', async e => {
      e.preventDefault();
      signingOut = true;
      await realFetch('/api/session/signout', { method: 'POST' });
      location.replace('/login.html');
    });
  }

  // ---------------------------------------------------------------- explanations

  /// Turns the text of a `data-info` into paragraphs, with `backticks` as code.
  ///
  /// Escaped first and then given exactly two pieces of markup, rather than being written as
  /// HTML in an attribute. These strings say what a setting does and half of them contain a
  /// command or a path; letting them carry arbitrary markup would mean every future explanation
  /// is a place to get quoting wrong, for no gain over a blank line and a backtick.
  function infoHtml(text) {
    return esc(text).split(/\n\s*\n/).map(part =>
      `<p>${part.trim().replace(/`([^`]+)`/g, '<code>$1</code>')}</p>`).join('');
  }

  let dialog = null;

  function showInfo(title, text) {
    if (!dialog) {
      dialog = document.createElement('dialog');
      dialog.id = 'otv-info';
      document.body.appendChild(dialog);

      // Clicking the backdrop closes it. The dialog's own rect is the test rather than the event
      // target, because the padding belongs to the dialog and clicking it should not close.
      dialog.addEventListener('click', e => {
        if (e.target !== dialog) return;
        const box = dialog.getBoundingClientRect();
        const inside = e.clientX >= box.left && e.clientX <= box.right
                    && e.clientY >= box.top && e.clientY <= box.bottom;
        if (!inside) dialog.close();
      });
    }

    dialog.innerHTML =
      `<div class="otv-info-body">` +
      (title ? `<h3>${esc(title)}</h3>` : '') +
      infoHtml(text) +
      `<button class="otv-info-close" type="button">Close</button></div>`;

    dialog.querySelector('.otv-info-close').addEventListener('click', () => dialog.close());
    dialog.showModal();
  }

  /// Any element carrying `data-info` gains a clickable icon after it. Declarative because there
  /// are eight pages and the alternative is remembering to wire one up each time - the same
  /// reason the navigation lives here rather than in each page.
  ///
  /// `data-info-title` is optional and defaults to the element's own text, which is usually the
  /// label the reader just clicked next to.
  function explanations(root = document) {
    for (const el of root.querySelectorAll('[data-info]:not([data-info-done])')) {
      el.setAttribute('data-info-done', '');

      const text = el.getAttribute('data-info');
      const title = el.getAttribute('data-info-title')
                 ?? el.textContent.trim().replace(/\s+/g, ' ').slice(0, 60);

      const icon = document.createElement('button');
      icon.type = 'button';
      icon.className = 'otv-i';
      icon.textContent = 'i';
      icon.setAttribute('aria-label', `What is "${title}"?`);
      icon.addEventListener('click', e => {
        // Labels wrap their control, so a click here would otherwise focus or toggle it.
        e.preventDefault();
        e.stopPropagation();
        showInfo(title, text);
      });

      el.appendChild(icon);
    }
  }

  window.OpenTrueView.explain = explanations;
  window.OpenTrueView.showInfo = showInfo;

  /// The bar itself, built before the session call comes back so the page does not visibly jump
  /// when it does. The admin links carry data-needs and are therefore hidden by the rule above
  /// until paint() decides - the same mechanism the pages already used for their own controls,
  /// rather than a second one that would need keeping in step with it.
  function bar() {
    if (!document.body || document.querySelector('.otv-bar')) return;

    // '/' and '/index.html' are the same page, and treating them as different would leave the
    // wall the one page whose bar looks like every other page's.
    const here = location.pathname === '/index.html' ? '/' : location.pathname;

    const nav = document.createElement('div');
    nav.className = 'otv-bar';
    nav.innerHTML =
      `<span class="otv-mark">Open True View</span>` +
      `<span class="otv-links">` +
      PAGES.map(p => {
        const needs = p.needs ? ` data-needs="${p.needs}"` : '';
        return p.href === here
          // Present but not a link. Leaving it out is what made every other item move.
          ? `<span class="otv-here" aria-current="page"${needs}>${esc(p.label)}</span>`
          : `<a href="${p.href}"${needs}>${esc(p.label)}</a>`;
      }).join('') +
      `</span><span class="otv-gap"></span>` +
      `<button class="otv-rec" type="button" data-state="off" data-can="0" hidden>` +
      `<span class="otv-dot"></span><span class="otv-rec-text">Recorder</span></button>`;

    document.body.prepend(nav);
    nav.querySelector('.otv-rec').addEventListener('click', toggleRecorder);
  }

  // ---------------------------------------------------------------- the recorder light

  /// Whether anything is recording the property, on every page, for everyone who can see a
  /// picture.
  ///
  /// It belongs in the bar rather than on the machine page because it answers the first question
  /// anybody has about a security system, and until now the only place to ask it was a page two
  /// of the three roles cannot open. A viewer looking at a wall of live cameras could not tell
  /// whether any of it was being kept.
  ///
  /// Three states, and the third is the point:
  ///
  ///   green   a recorder is running - cameras are armed, clips are cut when something moves
  ///   grey    nothing is watching. Not an error: a site may have chosen this
  ///   amber   there was a recorder and its heartbeat has gone stale, so it did not stop, it died
  ///   amber   or: a recorder is running and some of its cameras cannot notice anything
  ///
  /// No red. Red on a bar like this should mean something is wrong, and choosing not to record is
  /// not wrong - a colour that shouts at a deliberate state is a colour people learn to ignore.
  /// Amber is kept for the states nobody chose.
  ///
  /// The fourth line was added on 2026-08-22, because this light was green for six hours while
  /// six cameras recorded nothing. Every pixel detector on the fleet had failed to start, and
  /// "running" was perfectly true - the recorder was up, the cameras were armed, the substreams
  /// were being pulled. Armed is not detecting, and this was the thing reporting otherwise.
  let recTimer = null;

  async function recorderLight() {
    const chip = document.querySelector('.otv-rec');
    if (!chip) return;

    let info;
    try {
      const res = await realFetch('/api/recorder');
      if (!res.ok) { chip.hidden = true; return; }
      info = await res.json();
    } catch { chip.hidden = true; return; }

    chip.hidden = false;

    // A running recorder with cameras that cannot notice anything is amber rather than green.
    // It is a state nobody chose and nothing else on the page can show, which is exactly what
    // amber is for here - and it is strictly worse than a stopped recorder, because a stopped
    // one at least looks stopped.
    const blind = info.running && info.notDetecting > 0;

    const state = blind ? 'stale' : info.running ? 'on' : info.stale ? 'stale' : 'off';

    const label = blind
      ? `Not detecting (${info.notDetecting})`
      : info.running ? 'Recording' : info.stale ? 'Recorder lost' : 'Not recording';

    chip.dataset.state = state;

    // Whether a recorder is up is now a different question from what colour the light is: a
    // running-but-blind recorder is amber. The toggle has to ask the first one, or pressing it
    // would try to start a second recorder over a live one.
    chip.dataset.running = info.running ? '1' : '0';

    chip.querySelector('.otv-rec-text').textContent = label;

    const may = !!(window.OpenTrueView.session.can && window.OpenTrueView.session.can.administer);
    chip.dataset.can = may ? '1' : '0';

    chip.title = (blind
        ? `A recorder is running, and ${info.notDetecting} camera(s) it has armed cannot notice `
          + 'anything - no event service and no working motion detection. Those cameras will never '
          + 'cut a clip. The health page names them.'
        : info.running
          ? `A recorder has been running since ${new Date(info.since).toLocaleString()}.`
          : info.stale
            ? 'A recorder was running and stopped reporting. It did not shut down cleanly - '
              + 'check the machine page.'
            : 'Nothing is watching the cameras. No clips are being recorded.')
      + (may ? '' : ' Only an administrator can change this.');
  }

  async function toggleRecorder() {
    const chip = document.querySelector('.otv-rec');
    if (!chip || chip.dataset.can !== '1' || chip.dataset.busy === '1') return;

    const running = chip.dataset.running === '1';

    // Stopping is the consequential direction and gets the confirmation. Starting one is
    // recoverable in a click; stopping one means the property is not being recorded, and that
    // should not happen because somebody clicked the wrong thing on their way to the archive.
    if (running && !confirm(
        'Stop recording?\n\nThe cameras stop being watched and no clips will be cut until it is '
      + 'started again. Any clip open right now is closed properly first.')) return;

    chip.dataset.busy = '1';

    try {
      const res = await realFetch(running ? '/api/recorder/stop' : '/api/recorder/start',
                                  { method: 'POST' });
      const body = await res.json().catch(() => ({}));

      if (!res.ok) alert((body.errors || ['That did not work.']).join('\n'));
    } catch {
      alert('Could not reach the service.');
    } finally {
      delete chip.dataset.busy;

      // Neither start nor stop is instant - a recorder takes a moment to write its first
      // heartbeat, and a stop closes open clips before it goes - so the light is read again
      // rather than assumed from the button press.
      setTimeout(recorderLight, 1200);
      setTimeout(recorderLight, 4000);
    }
  }

  if (document.readyState === 'loading')
    document.addEventListener('DOMContentLoaded', bar, { once: true });
  else bar();

  // ---------------------------------------------------------------- start

  window.OpenTrueView.ready = (async () => {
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

    const start = () => {
      bar();
      paint();
      explanations();
      recorderLight();

      // Ten seconds, the same interval the heartbeat is written at, so the light is never more
      // than one beat behind what the recorder is actually doing.
      clearInterval(recTimer);
      recTimer = setInterval(recorderLight, 10000);
    };

    if (document.readyState === 'loading')
      document.addEventListener('DOMContentLoaded', start, { once: true });
    else start();

    return state;
  })();
})();
