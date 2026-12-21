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
    /* --live is in /theme.css with the rest of the palette, as of 2026-08-23. It was defined
       here, in all three theme states, which made it three more copies of the twenty-one this
       site already had - and it is a palette colour rather than a fact about the bar, even
       though the bar is the only thing that uses it today. */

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

    /* The theme control. Sized and coloured off the same tokens as everything else on the bar, so
       it follows whichever theme it just selected - including the one it is being used to leave.
       The label is hidden on a narrow bar rather than the control, because a bare select with no
       accessible name is the half nobody can use. */
    .otv-theme{display:inline-flex;align-items:center;gap:.35rem;white-space:nowrap}
    .otv-theme-label{font-family:"IBM Plex Mono",ui-monospace,monospace;font-size:.72rem;
            letter-spacing:.04em;text-transform:uppercase;color:var(--muted)}
    .otv-theme select{font:inherit;font-size:.72rem;letter-spacing:.04em;
            padding:.22rem 1.4rem .22rem .5rem;border:1px solid var(--line);border-radius:999px;
            background:transparent;color:var(--muted);cursor:pointer;
            -webkit-appearance:none;appearance:none;
            /* The arrow is drawn rather than left to the platform, because a native select arrow
               is painted in the operating system's colours and would be the one thing on the bar
               that ignores the theme. currentColor keeps it with the text. */
            background-image:linear-gradient(45deg,transparent 50%,currentColor 50%),
                             linear-gradient(135deg,currentColor 50%,transparent 50%);
            background-position:right .72rem center,right .5rem center;
            background-size:.28rem .28rem,.28rem .28rem;background-repeat:no-repeat}
    .otv-theme select:hover{color:var(--ink)}
    .otv-theme select:focus-visible{outline:2px solid var(--focus);outline-offset:2px}
    /* The list itself is drawn by the platform, and on a dark theme an unstyled popup renders
       dark-on-dark in some browsers. Setting both ends is the only part of it that is ours. */
    .otv-theme option{background:var(--surface);color:var(--ink)}
    @media (max-width:760px){.otv-theme-label{display:none}}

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

    /* The storage gauge: one bar for the footage disk - footage, everything else, free - with a
       tick at the free-space floor. Amber when the policy does not fit or free space nears the
       floor, red only below it, which is when retention starts deleting early. */
    .otv-disk{display:inline-flex;align-items:center;gap:.45rem;padding:.26rem .6rem;
            border:1px solid var(--line);border-radius:999px;background:transparent;
            font:inherit;font-size:.72rem;letter-spacing:.04em;text-transform:uppercase;
            color:var(--muted);white-space:nowrap;cursor:pointer}
    .otv-disk:hover{background:var(--surface-2);color:var(--ink)}
    .otv-disk:focus-visible{outline:2px solid var(--focus);outline-offset:2px}
    .otv-disk-bar{position:relative;display:flex;width:4.5rem;height:.5rem;border-radius:3px;
            overflow:hidden;background:var(--surface-2);box-shadow:inset 0 0 0 1px var(--line)}
    .otv-disk-bar i{display:block;height:100%}
    .otv-disk-bar .f{background:var(--confirmed)}
    .otv-disk-bar .o{background:var(--muted);opacity:.55}
    .otv-disk-bar .floor{position:absolute;top:-1px;bottom:-1px;width:2px;background:var(--ink);opacity:.7}
    .otv-disk[data-level="low"]{color:var(--signal);border-color:var(--signal)}
    .otv-disk[data-level="out"]{color:var(--live);border-color:var(--live)}
    @media (max-width:760px){.otv-disk-text{display:none}}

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

  // The implementation lives once, in theme.js, which every page loads first.
  function esc(s) { return window.OTVEsc(s); }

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
      `<a href="/account.html" title="Your password and authenticator">${esc(state.name)}</a> ` +
      `<span class="otv-role">(${esc(state.role)})</span> · ` +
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

  // ------------------------------------------------- the four-state recording badge
  //
  // One implementation for the wall and the health page, which carried it twice under a comment
  // claiming sameness - and the title prose had already begun to drift. The states are the
  // recording model's whole vocabulary: REC is a clip being written now; "watching" is armed
  // with nothing moving, which under motion-triggered recording is what a healthy quiet camera
  // looks like; "not detecting" is armed with nothing able to notice anything - added 2026-08-22
  // because for six hours it read as watching while six cameras recorded nothing behind it; and
  // "not recording" is nothing watching at all.
  /// "4m", "2h", "now" - short enough for a tile's corner.
  function ago(iso) {
    const s = (Date.now() - new Date(iso).getTime()) / 1000;
    if (!(s >= 0)) return null;
    if (s < 60) return 'now';
    if (s < 3600) return `${Math.floor(s / 60)}m`;
    return `${Math.floor(s / 3600)}h`;
  }

  function clock(iso) {
    return new Date(iso).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit', second: '2-digit' });
  }

  window.OpenTrueView.applyRecBadge = function (el, cam) {
    // A server too old to say motion apart from continuous answers only 'writing'; read that the
    // old way rather than calling everything continuous.
    const told = cam.motion !== undefined;

    const state = (told ? cam.motion : cam.writing) ? 'on'
      : cam.motionFailing ? 'fail'
      : told && cam.continuous ? 'cont'
      : cam.armedNotDetecting ? 'blind'
      : cam.watching ? 'armed' : 'off';

    for (const s of ['on', 'fail', 'cont', 'armed', 'blind', 'off']) el.classList.toggle(s, state === s);

    const last = cam.lastMotion ? ago(cam.lastMotion) : null;

    el.textContent = state === 'on' ? (told ? 'motion · rec' : 'rec')
      : state === 'fail' ? 'rec failing'
      : state === 'cont' ? (last && last !== 'now' ? `rec · motion ${last}` : 'rec')
      : state === 'blind' ? 'not detecting'
      : state === 'armed' ? (last ? `watching · ${last === 'now' ? 'motion now' : 'motion ' + last}` : 'watching')
      : 'not recording';

    const lastLine = cam.lastMotion
      ? ` Last motion recorded at ${clock(cam.lastMotion)}.`
      : (told ? ' No motion recorded today.' : '');

    el.title =
      state === 'on' ? (cam.motionSince
        ? `Recording motion now — a clip has been written since ${clock(cam.motionSince)}.`
        : 'Recording now — a clip is being written for this camera.') :
      state === 'fail' ? 'The recorder says it is recording, but the clip file has stopped growing. ' +
        'The disk may be full or refusing writes, or the camera stopped sending mid-clip. ' +
        'The health page says more.' :
      state === 'cont' ? 'The all-day recording is running. Nothing is moving right now — a motion ' +
        'clip starts by itself when something does.' + lastLine :
      state === 'blind' ? 'The recorder has this camera open and nothing can notice anything on '
        + 'it — no event service and no working motion detection. It will never cut a clip. '
        + 'The health page says why.' :
      state === 'armed' ? (cam.canTrigger
        ? 'Watching for motion. Nothing is being written because nothing has moved — recording ' +
          'starts by itself when it does.' + lastLine
        : 'The recorder has this camera open, but nothing can trigger a clip on it. ' +
          'Check its triggers in Settings.')
      : 'No recorder is running for this camera, so nothing would be recorded whatever happened.';

    return state;
  };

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
      themeControl() +
      `<button class="otv-disk" type="button" hidden><span class="otv-disk-bar">` +
      `<i class="f"></i><i class="o"></i><i class="floor"></i></span>` +
      `<span class="otv-disk-text"></span></button>` +
      `<button class="otv-rec" type="button" data-state="off" data-can="0" hidden>` +
      `<span class="otv-dot"></span><span class="otv-rec-text">Recorder</span></button>`;

    document.body.prepend(nav);
    nav.querySelector('.otv-rec').addEventListener('click', toggleRecorder);
    nav.querySelector('.otv-disk').addEventListener('click', explainDisk);
    wireTheme(nav);
  }

  // ---------------------------------------------------------------- the theme control

  /// A preference about looking, so it lives in this browser and never on the account: it needs no
  /// schema, it matches how the wall already remembers which codecs this machine cannot decode,
  /// and a person at a different screen wants a different answer. Per browser first, and not both.
  ///
  /// A <select> rather than a button that cycles, because four choices cycled is three wrong
  /// answers on the way to the one wanted, and because a select says what the options are without
  /// anybody having to try them.
  ///
  /// **It is left out entirely when theme.js has not loaded** rather than rendered inert. The
  /// sign-in page loads theme.js and not this file, so the two are independent by design, and a
  /// control that silently does nothing is how a page teaches somebody it is broken.
  function themeControl() {
    if (!window.OTVTheme) return '';

    const current = window.OTVTheme.get();

    const options = window.OTVTheme.choices.map(c =>
      `<option value="${esc(c)}"${c === current ? ' selected' : ''}>` +
      `${esc(window.OTVTheme.labels[c] || c)}</option>`).join('');

    return `<label class="otv-theme"><span class="otv-theme-label">Theme</span>` +
           `<select aria-label="Theme">${options}</select></label>`;
  }

  function wireTheme(nav) {
    const select = nav.querySelector('.otv-theme select');
    if (!select || !window.OTVTheme) return;

    select.addEventListener('change', () => window.OTVTheme.set(select.value));

    // Follow a change this control did not make - another tab, or anything else that calls set().
    // The attribute on <html> is the truth; this only keeps the selection honest about it.
    window.addEventListener('otv:theme', e => {
      if (e.detail && e.detail.theme && select.value !== e.detail.theme) select.value = e.detail.theme;
    });

    // A second tab is a different window with the same storage, so its select is stale the moment
    // this one changes. The storage event fires only in the *other* tabs, which is exactly right.
    window.addEventListener('storage', e => {
      if (e.key !== 'otv:theme') return;

      const now = window.OTVTheme.get();
      if (select.value !== now) select.value = now;

      // The other tab wrote the value; this tab still has to act on it.
      window.OTVTheme.set(now);
    });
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

  // ---------------------------------------------------------------- the storage gauge

  let diskTimer = null, disk = null;

  // Binary units, labelled GB and TB, the way the Settings and Machine pages count them - so the
  // same disk reads the same everywhere.
  function size(bytes) {
    const gb = bytes / 1073741824;
    if (gb >= 1000) return `${(gb / 1024).toFixed(2)} TB`;
    return `${gb.toFixed(gb >= 100 ? 0 : 1)} GB`;
  }

  async function diskGauge() {
    const chip = document.querySelector('.otv-disk');
    if (!chip) return;

    try {
      const res = await realFetch('/api/storage/gauge');
      if (res.status !== 200) { chip.hidden = true; return; }
      disk = await res.json();
    } catch {
      return;   // keep the last reading; the recorder light reports an outage better
    }

    const t = disk.totalBytes;
    const other = Math.max(0, t - disk.freeBytes - disk.footageBytes);
    chip.querySelector('.f').style.width = `${(disk.footageBytes / t * 100).toFixed(2)}%`;
    chip.querySelector('.o').style.width = `${(other / t * 100).toFixed(2)}%`;

    const floor = chip.querySelector('.floor');
    floor.hidden = !(disk.floorBytes > 0);
    floor.style.left = `calc(${((t - disk.floorBytes) / t * 100).toFixed(2)}% - 1px)`;

    const level = disk.freeBytes < disk.floorBytes ? 'out'
      : (disk.fits === false || disk.freeBytes < disk.floorBytes * 1.5) ? 'low' : 'ok';
    chip.dataset.level = level;

    chip.querySelector('.otv-disk-text').textContent = `${size(disk.freeBytes)} free`;
    chip.title = `Footage disk ${disk.volume}: ${size(disk.freeBytes)} free of ${size(t)}. ` +
                 `Footage uses ${size(disk.footageBytes)}. Click for more.`;
    chip.hidden = false;
  }

  function explainDisk() {
    if (!disk) return;

    const t = disk.totalBytes;
    const other = Math.max(0, t - disk.freeBytes - disk.footageBytes);
    const keep = disk.continuousRetentionDays && disk.continuousRetentionDays !== disk.retentionDays
      ? `motion clips for ${disk.retentionDays} days and the all-day recording for ${disk.continuousRetentionDays}`
      : `footage for ${disk.retentionDays} days`;

    const parts = [
      `${size(disk.freeBytes)} free of ${size(t)} on ${disk.volume}, the disk your footage is on (${disk.root}).`,
      `Footage uses ${size(disk.footageBytes)}. Everything else on this disk uses ${size(other)}.`
    ];

    parts.push(disk.gbPerDay != null
      ? `This site records about ${disk.gbPerDay} GB a day.`
      : 'There is not enough recording yet to measure how much a day takes. Check again after an hour or two of recording.');

    if (disk.fits === true)
      parts.push(`Your settings keep ${keep}. That fits: the oldest footage is deleted automatically ` +
                 `every day, so this disk will not fill up. A disk that looks nearly full is normal here.`);
    else if (disk.fits === false)
      parts.push(`Your settings keep ${keep}, and at this rate that does not fit.` +
                 (disk.daysUntilFull != null ? ` Free space reaches the ${size(disk.floorBytes)} floor in about ${Math.round(disk.daysUntilFull)} days.` : '') +
                 ` When it does, the oldest footage is deleted early to make room, so you keep fewer days than you asked for. ` +
                 `Keep fewer days in Settings, Storage, or record to a bigger disk.`);

    if (disk.freeBytes < disk.floorBytes)
      parts.push(`Free space is below the ${size(disk.floorBytes)} floor right now, so the oldest footage is being ` +
                 `deleted to make room and the all-day recording is paused. Motion clips carry on.`);

    parts.push(`The tick on the bar is the free-space floor. Teal is footage, grey is everything else, the empty part is free.`);

    showInfo('Storage', parts.join('\n\n'));
  }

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

    // A recorder that is up but has no cameras yet (a fresh install) is not recording, and the
    // green light must not say it is. Grey, like stopped, with the reason in the words.
    const state = blind ? 'stale' : info.waiting ? 'off' : info.running ? 'on' : info.stale ? 'stale' : 'off';

    const label = blind
      ? `Not detecting (${info.notDetecting})`
      : info.waiting ? 'Waiting for cameras'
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
      diskGauge();

      // Ten seconds, the same interval the heartbeat is written at, so the light is never more
      // than one beat behind what the recorder is actually doing.
      clearInterval(recTimer);
      recTimer = setInterval(recorderLight, 10000);

      // A minute for the disk: it fills by a few GB an hour, and the server keeps its footage
      // total for ten minutes anyway - so this is one cheap free-space read per page per minute.
      clearInterval(diskTimer);
      diskTimer = setInterval(diskGauge, 60000);
    };

    if (document.readyState === 'loading')
      document.addEventListener('DOMContentLoaded', start, { once: true });
    else start();

    return state;
  })();
})();
