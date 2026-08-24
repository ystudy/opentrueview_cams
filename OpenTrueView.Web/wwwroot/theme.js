// Which theme this browser has been asked for, applied before the page paints.
//
// Small, and separate from session.js on purpose. Three reasons, in order of how much they matter:
//
//   1. **The sign-in page needs it and must not have session.js.** login.html deliberately loads
//      no session chrome - no navigation bar, no "who am I" fetch, no role-based hiding - but it
//      is still a page somebody looks at, and a browser that has been told to use the light theme
//      should not meet a dark sign-in page on the way in. This is the one piece both need.
//
//   2. **It has to run in <head>, and session.js runs at the end of <body>.** Applying a stored
//      theme after the body has painted is a visible flash of the other one on every single page
//      load - worst for exactly the person who set the preference because their machine disagrees
//      with it. This file is ~1 KB and sets one attribute, so it can block paint without anybody
//      noticing; session.js is twenty times that and does DOM work.
//
//   3. It keeps the storage key and the list of valid themes in one place rather than two.
//
// The palette itself is in theme.css. This file decides *which* of its blocks wins and never
// contains a colour - that separation is the whole point, and putting one here would recreate the
// duplication theme.css was extracted to end.

(() => {
  const KEY = 'otv:theme';

  // 'system' is the absence of the attribute, not a value of it: with no data-theme the page
  // follows prefers-color-scheme, which is what every page did before there was a control and is
  // still the right default. The other three are the three blocks theme.css defines.
  const CHOICES = ['system', 'light', 'dark', 'contrast'];

  const LABELS = {
    system: 'System',
    light: 'Light',
    dark: 'Dark',
    contrast: 'High contrast'
  };

  // Storage can throw rather than return null - a browser in a locked-down profile, or third-party
  // storage blocked in an iframe. A page must never fail to render over a preference, so every
  // access is guarded and the fallback is the behaviour there has always been.
  function read() {
    try {
      const stored = localStorage.getItem(KEY);
      return CHOICES.includes(stored) ? stored : 'system';
    } catch {
      return 'system';
    }
  }

  function apply(theme) {
    const root = document.documentElement;

    if (theme === 'system') root.removeAttribute('data-theme');
    else root.setAttribute('data-theme', theme);
  }

  // Immediately, at parse time in <head>, before anything has been painted.
  apply(read());

  window.OTVTheme = {
    choices: CHOICES.slice(),
    labels: Object.assign({}, LABELS),

    get: read,

    set(theme) {
      if (!CHOICES.includes(theme)) return read();

      apply(theme);

      try { localStorage.setItem(KEY, theme); } catch { /* the choice holds for this page anyway */ }

      // So a control elsewhere on the page can follow a change it did not make - and so a second
      // tab is not left showing a stale selection. The attribute is the truth; this is only the
      // notification.
      window.dispatchEvent(new CustomEvent('otv:theme', { detail: { theme } }));

      return theme;
    },

    /// What the page is actually rendering right now, which is not the same question as what was
    /// chosen: 'system' resolves to whichever the operating system asked for. Anything reporting
    /// the choice to a person wants get(); anything reasoning about the actual colours wants this.
    resolved() {
      const chosen = read();

      if (chosen !== 'system') return chosen;

      return window.matchMedia && window.matchMedia('(prefers-color-scheme: dark)').matches
        ? 'dark'
        : 'light';
    }
  };

  // The one HTML escaper, for every page. It lived in nine copies and one of them had already
  // drifted - machine.html's dropped the apostrophe - which for an escaper is not a style
  // difference, it is the character that ends an attribute value. It is defined here rather
  // than in session.js because the sign-in page deliberately loads no session chrome, and this
  // is the one script every page carries in <head>.
  window.OTVEsc = s => String(s ?? '').replace(/[&<>"']/g, c =>
    ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
})();
