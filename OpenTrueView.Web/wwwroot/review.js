// Review transport: variable-speed playback in both directions, frame stepping, and a
// time-of-day scale. Shared by the clip player and the continuous timeline, because the thing
// someone does with footage is the same either way and two implementations of it would drift -
// the same reason CameraHealth is shared between the health page and `config check`.
//
// Three things here are less obvious than they look, and each one is why this file exists rather
// than the browser's own control bar:
//
// 1. THERE IS NO REVERSE PLAYBACK IN HTML VIDEO. A negative playbackRate is not implemented in
//    any shipping browser, so backwards is done by seeking: on every animation frame the current
//    time is moved back by however much wall clock has passed, scaled by the rate. That lands on
//    the nearest decodable point rather than on an exact frame, so reverse is smooth in proportion
//    to how short the GOP is. On this fleet eight cameras are at a 1s keyframe interval and the
//    rest at 1.7-4s, which is precisely the spread you see as smooth-versus-steppy - it is the
//    camera's encoder showing through, not a fault here.
//
// 2. THE FRAME INTERVAL IS MEASURED, NOT ASSUMED. Main streams on this fleet run 4-20 fps and the
//    substreams differ again, so a hard-coded 1/25s step would be wrong on every camera. Where
//    requestVideoFrameCallback exists the presented frames are timed and the median gap is used,
//    so a single frame step really is a single frame. The measured rate is shown, so a reviewer
//    can see what they are stepping through.
//
// 3. THE CLOCK IS WALL CLOCK. A position inside a file is not what anyone is looking for; a time
//    of day is. Everything here is driven by an epoch millisecond value and the file offset is
//    derived from it, which is also what lets the timeline carry two tiers at once.

const OTV = {};

// ---------------------------------------------------------------------------- formatting

OTV.pad = (n, w = 2) => String(Math.floor(n)).padStart(w, '0');

/// Wall clock to the tenth. Tenths matter: at 4 fps a frame is 250 ms, so whole seconds would
/// show the same number for four consecutive frames of stepping.
OTV.clock = (ms, tenths = true) => {
  const d = new Date(ms);
  const base = `${OTV.pad(d.getHours())}:${OTV.pad(d.getMinutes())}:${OTV.pad(d.getSeconds())}`;
  return tenths ? `${base}.${Math.floor(d.getMilliseconds() / 100)}` : base;
};

OTV.duration = s => {
  if (!isFinite(s) || s <= 0) return '0s';
  if (s < 60) return `${s.toFixed(1)}s`;
  if (s < 3600) return `${Math.floor(s / 60)}m${OTV.pad(Math.round(s % 60))}s`;
  return `${Math.floor(s / 3600)}h${OTV.pad(Math.floor((s % 3600) / 60))}m`;
};

// ---------------------------------------------------------------------------- transport

/// The speeds offered. Slow is the point of this - 1/8 is what turns a 4 fps camera into
/// something a person can actually read a movement out of - so the low end is deliberately
/// crowded and the high end is not.
OTV.RATES = [0.125, 0.25, 0.5, 1, 2, 4, 8];

// The rate buttons, built once for both pages that have a transport - the clip player and the
// review timeline carried this loop verbatim. The vulgar fractions are deliberate: the slow end
// is the useful end on a 4 fps camera, so it gets the compact spellings.
OTV.rateButtons = (container, getPlayer) => {
  for (const rate of OTV.RATES) {
    const b = document.createElement('button');
    b.type = 'button';
    b.className = 'rate';
    b.dataset.rate = rate;
    b.textContent = rate === 0.125 ? '⅛x' : rate === 0.25 ? '¼x' : rate === 0.5 ? '½x' : `${rate}x`;
    b.title = `${rate}x`;
    b.addEventListener('click', () => getPlayer().setRate(rate));
    container.append(b);
  }
};

OTV.Transport = class {
  /// @param video   the <video> element
  /// @param opts.onTick  called with (offsetSeconds) whenever the position may have moved
  /// @param opts.onState called when playing / rate / direction changed
  constructor(video, opts = {}) {
    this.v = video;
    this.opts = opts;
    this.rate = 1;
    this.direction = 1;
    this.frameInterval = 0;      // measured; 0 until enough frames have been seen
    this._gaps = [];
    this._reverseRaf = 0;
    this._lastReverseAt = 0;

    // Playing forwards is the browser's job; playing backwards is ours. Keep the two from
    // fighting by always routing through setRate/play/pause rather than touching the element.
    video.addEventListener('timeupdate', () => this._tick());
    video.addEventListener('seeked', () => this._tick());
    video.addEventListener('play', () => this._state());
    video.addEventListener('pause', () => this._state());
    video.addEventListener('loadedmetadata', () => { this._gaps = []; this.frameInterval = 0; });

    this._observeFrames();
  }

  /// Times the frames the browser actually presents, which is the only honest source for what
  /// one frame of this particular camera is worth in seconds.
  _observeFrames() {
    if (!this.v.requestVideoFrameCallback) return;

    let last = null;
    const seen = meta => {
      if (last !== null) {
        const gap = meta.mediaTime - last;
        // Between 1 ms and 1 s. Anything outside that is a seek or a stall, not a frame gap.
        if (gap > 0.001 && gap < 1) {
          this._gaps.push(gap);
          if (this._gaps.length > 40) this._gaps.shift();

          const sorted = [...this._gaps].sort((a, b) => a - b);
          this.frameInterval = sorted[Math.floor(sorted.length / 2)];
        }
      }
      last = meta.mediaTime;
      this.v.requestVideoFrameCallback(seen);
    };

    this.v.requestVideoFrameCallback(seen);
  }

  get fps() { return this.frameInterval > 0 ? 1 / this.frameInterval : 0; }

  get playing() { return this.direction < 0 ? this._reverseRaf !== 0 : !this.v.paused; }

  /// One frame, or the best guess at one before any frame has been timed. 100 ms is a deliberate
  /// under-estimate: stepping twice to move one frame is a nuisance, stepping over a frame is a
  /// missed one, and this is a tool for not missing things.
  get step() { return this.frameInterval > 0 ? this.frameInterval : 0.1; }

  setRate(rate) {
    this.rate = rate;
    // playbackRate below 0.0625 is not honoured by browsers, and the slow end is the useful end,
    // so anything slower than that is played by seeking instead - the same machinery as reverse.
    if (this.direction > 0) this.v.playbackRate = Math.max(0.0625, rate);
    this._state();
  }

  setDirection(direction) {
    if (direction === this.direction) return;
    const wasPlaying = this.playing;
    this.pause();
    this.direction = direction;
    if (wasPlaying) this.play();
    this._state();
  }

  play() {
    if (this.direction > 0) {
      this.v.playbackRate = Math.max(0.0625, this.rate);
      this.v.play().catch(() => {});
    } else {
      this.v.pause();
      this._lastReverseAt = performance.now();
      if (!this._reverseRaf) this._reverseRaf = requestAnimationFrame(() => this._reverseFrame());
    }
    this._state();
  }

  pause() {
    this.v.pause();
    if (this._reverseRaf) { cancelAnimationFrame(this._reverseRaf); this._reverseRaf = 0; }
    this._state();
  }

  toggle() { this.playing ? this.pause() : this.play(); }

  _reverseFrame() {
    this._reverseRaf = requestAnimationFrame(() => this._reverseFrame());

    const now = performance.now();
    const elapsed = (now - this._lastReverseAt) / 1000;

    // A seek that has not landed yet must not have another queued on top of it, or the decoder
    // spends the whole time seeking and never presents a frame. Waiting is what makes reverse
    // degrade into stepping rather than into a freeze.
    if (this.v.seeking) return;

    this._lastReverseAt = now;

    const next = this.v.currentTime - elapsed * this.rate;

    if (next <= 0) {
      this.v.currentTime = 0;
      if (this.opts.onStart) this.opts.onStart();
      else this.pause();
      return;
    }

    this.v.currentTime = next;
  }

  /// One frame in the given direction, pausing first: stepping while playing is a race with the
  /// decoder and lands somewhere arbitrary.
  stepBy(frames) {
    this.pause();
    const to = this.v.currentTime + frames * this.step;

    if (to < 0) { if (this.opts.onStart) this.opts.onStart(); else this.v.currentTime = 0; return; }
    if (to > this.v.duration) { if (this.opts.onEnd) this.opts.onEnd(); else this.v.currentTime = this.v.duration; return; }

    this.v.currentTime = to;
  }

  nudge(seconds) {
    const to = this.v.currentTime + seconds;
    this.v.currentTime = Math.max(0, Math.min(this.v.duration || 0, to));
  }

  faster() { this.setRate(OTV.RATES[Math.min(OTV.RATES.length - 1, OTV.RATES.indexOf(this.rate) + 1)]); }
  slower() { this.setRate(OTV.RATES[Math.max(0, OTV.RATES.indexOf(this.rate) - 1)]); }

  _tick() { if (this.opts.onTick) this.opts.onTick(this.v.currentTime); }
  _state() { if (this.opts.onState) this.opts.onState(this); }
};

// ---------------------------------------------------------------------------- rendered frames

/// Splits a run of JPEGs as the frame endpoint returns them. Safe to scan for the start marker
/// because inside entropy-coded data every 0xFF is followed by 0x00 - a bare FF D8 FF is always a
/// real start of image and never picture data.
OTV.splitJpegs = buffer => {
  const d = new Uint8Array(buffer);
  const starts = [];

  for (let i = 0; i + 2 < d.length; i++)
    if (d[i] === 0xFF && d[i + 1] === 0xD8 && d[i + 2] === 0xFF) starts.push(i);

  return starts.map((s, i) => new Blob([d.subarray(s, starts[i + 1] ?? d.length)], { type: 'image/jpeg' }));
};

/// The same transport, over frames rendered by the server instead of video decoded by the browser.
///
/// This is what makes the ten H.265 cameras reviewable on a machine with no HEVC decoder, and it
/// is also the better instrument for slow work on any camera: a frame shown on our own clock is
/// exact, where a seek-driven reverse lands wherever the nearest decodable point happens to be.
/// The cost is that it is not live - it buffers a couple of seconds ahead of the playhead, and
/// running out of buffer is a stall rather than a dropped frame.
OTV.FramePlayer = class {
  /// @param opts.supply(fromMs, direction) -> {frames:[{at, blob}], done}
  constructor(img, opts = {}) {
    this.img = img;
    this.opts = opts;
    this.rate = 1;
    this.direction = 1;
    this.at = 0;             // wall clock, ms
    this.fps = 6;            // the footage's own frame rate, as the config pinned it
    this.playing = false;
    this.stalled = false;

    this._frames = [];       // {at, url}, ascending
    this._shown = null;
    this._timer = 0;
    this._last = 0;
    this._fetching = false;
    this._dry = 0;
    this._quiet = 0;

    /// How far ahead of the playhead to keep frames. Two seconds is about one run, so a request
    /// is in flight roughly as often as a run is consumed at 1x.
    this.lead = 2500;
  }

  get step() { return 1 / this.fps; }

  start(at, fps) {
    if (fps > 0) this.fps = fps;
    this.at = at;
    this._clear();
    this._shown = null;
    this._last = performance.now();
    if (this.playing) this._arm();
    this._loop();
  }

  stop() { this.pause(); this._clear(); }

  // The 33 ms loop only runs while playing. It used to run from start() to stop() whatever the
  // state, so a paused review page burned thirty ticks a second - each one a full paint - to
  // advance a playhead that was not moving. Everything that moves the playhead while paused
  // (stepBy, nudge, a seek) calls _loop() itself, and a paused fetch shows its own frame.
  _arm() {
    if (this._timer) return;
    this._last = performance.now();
    this._timer = setInterval(() => this._loop(), 33);
  }

  _disarm() { clearInterval(this._timer); this._timer = 0; }

  _clear() {
    for (const f of this._frames) URL.revokeObjectURL(f.url);
    this._frames = [];
    this._dry = 0;
  }

  play() { this.playing = true; this.stalled = false; this._arm(); this._state(); this._loop(); }
  pause() { this.playing = false; this._disarm(); this._state(); }
  toggle() { this.playing ? this.pause() : this.play(); }

  setRate(rate) { this.rate = rate; this._state(); }

  setDirection(direction) {
    if (direction === this.direction) return;
    this.direction = direction;
    // The buffer runs the wrong way now, and the frames behind the playhead are exactly the ones
    // about to be wanted - but they are cheap to re-fetch and cached by the browser, and keeping
    // both directions buffered doubles the memory for a case nobody notices.
    this._clear();
    this._state();
  }

  faster() { this.setRate(OTV.RATES[Math.min(OTV.RATES.length - 1, OTV.RATES.indexOf(this.rate) + 1)]); }
  slower() { this.setRate(OTV.RATES[Math.max(0, OTV.RATES.indexOf(this.rate) - 1)]); }

  stepBy(frames) {
    this.pause();
    this.at += frames * this.step * 1000;
    this._loop();
  }

  nudge(seconds) { this.pause(); this.at += seconds * 1000; this._clear(); this._loop(); }

  _loop() {
    const now = performance.now();
    const dt = (now - this._last) / 1000;
    this._last = now;

    if (this.playing && !this.stalled) this.at += dt * this.rate * this.direction * 1000;

    this._show();
    this._fill();

    if (this.opts.onTick) this.opts.onTick(this.at);
  }

  /// The frame that was on screen at this moment: the newest one at or before the playhead going
  /// forwards, the oldest one at or after it going backwards.
  _show() {
    if (!this._frames.length) return;

    let pick = null;

    if (this.direction > 0) {
      for (const f of this._frames) if (f.at <= this.at + 1) pick = f;
      if (!pick) pick = this._frames[0];
    } else {
      for (let i = this._frames.length - 1; i >= 0; i--) if (this._frames[i].at >= this.at - 1) pick = this._frames[i];
      if (!pick) pick = this._frames[this._frames.length - 1];
    }

    // A stall is the playhead having run past everything buffered - and while it is stalled the
    // clock stops with it. A clock that carried on past the last frame would be claiming a time
    // for which nothing is on screen, which in an evidence tool is the one thing it must never
    // do: the picture and the time under it have to be the same moment or neither is worth
    // anything.
    const slack = 1.5 * 1000 / this.fps;
    this.stalled = this.direction > 0 ? this.at > pick.at + slack : this.at < pick.at - slack;

    if (pick !== this._shown) {
      this._shown = pick;
      this.img.src = pick.url;
    }
  }

  async _fill() {
    if (this._fetching) return;

    // A request that came back with nothing is nearly always the end of a file, and the answer
    // will not change in the next 33 ms. Without this the end of every segment would be a request
    // storm - thirty ffmpeg launches a second against footage that has run out.
    if (performance.now() < this._quiet) return;

    const ahead = this.direction > 0
      ? (this._frames.length ? this._frames[this._frames.length - 1].at - this.at : -1)
      : (this._frames.length ? this.at - this._frames[0].at : -1);

    if (ahead >= this.lead) { this._trim(); return; }

    this._fetching = true;

    try {
      const from = this._frames.length
        ? (this.direction > 0 ? this._frames[this._frames.length - 1].at + 1000 / this.fps : this._frames[0].at - 1)
        : this.at;

      const run = await this.opts.supply(from, this.direction);

      if (!run || !run.frames.length) {
        this._quiet = performance.now() + 400;

        // Two in a row, and only while playing. One empty answer can be a hiccup; two is the end
        // of this file, and what comes after it is the page's business - it is the only thing
        // that knows whether the next segment is a second away or seven minutes away. Standing
        // still at the end of a file is not the same event: someone who parked the playhead there
        // should stay there rather than be moved down the timeline for doing nothing.
        if (!this.playing) return;

        this._dry++;
        if (this._dry >= 2 && this.opts.onDry) this.opts.onDry(this.direction, this.at);
        return;
      }

      this._dry = 0;

      for (const f of run.frames) {
        if (this._frames.some(x => Math.abs(x.at - f.at) < 5)) continue;
        this._frames.push({ at: f.at, url: URL.createObjectURL(f.blob) });
      }

      this._frames.sort((a, b) => a.at - b.at);
      this._trim();

      // The loop only ticks while playing, so a paused step that had to fetch shows its frame
      // here rather than waiting for a tick that is not coming.
      this._show();
    } finally {
      this._fetching = false;
    }
  }

  /// Frames the playhead has left behind, in whichever direction it is going. Revoked rather than
  /// dropped: a review session left open for an hour would otherwise hold every frame it saw.
  _trim() {
    const keep = 3000;
    const before = this.direction > 0 ? keep : this.lead + keep;
    const after = this.direction > 0 ? this.lead + keep : keep;

    const kept = [];
    for (const f of this._frames) {
      if (f !== this._shown && (f.at < this.at - before || f.at > this.at + after)) URL.revokeObjectURL(f.url);
      else kept.push(f);
    }
    this._frames = kept;
  }

  _state() { if (this.opts.onState) this.opts.onState(this); }
};

// ---------------------------------------------------------------------------- the scale

/// Tick spacings, in seconds, coarsest last. A ruler is only readable if the labels land on
/// numbers a person recognises as times, so these are all divisors of a minute or an hour.
OTV.TICKS = [1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800, 3600, 7200, 10800, 21600, 43200, 86400];

/// A time-of-day ruler with coverage bars, markers and a playhead. Draws on a canvas because a
/// day at one-second resolution is 86,400 elements and the DOM is the wrong tool for that.
OTV.Scale = class {
  /// @param opts.onSeek  called with an epoch ms when the user clicks or drags
  /// @param opts.onZoom  called after a wheel zoom
  constructor(canvas, opts = {}) {
    this.c = canvas;
    this.opts = opts;
    this.start = 0; this.end = 0;           // the whole extent that exists
    this.viewStart = 0; this.viewEnd = 0;   // the window currently drawn
    this.spans = [];
    this.markers = [];
    this.position = null;
    this.hover = null;

    /// {from, to} in epoch ms when somebody has marked a piece of this to take out, or null.
    /// Drawn here rather than by each page, so the mark a person sets and the window that
    /// actually gets exported are the same number rendered once.
    this.selection = null;

    canvas.addEventListener('pointerdown', e => {
      canvas.setPointerCapture(e.pointerId);
      this._dragging = true;
      this._seekFrom(e);
    });
    canvas.addEventListener('pointermove', e => {
      this.hover = this._timeAt(e);
      if (this._dragging) this._seekFrom(e); else this.draw();
    });
    canvas.addEventListener('pointerup', e => { this._dragging = false; canvas.releasePointerCapture(e.pointerId); });
    canvas.addEventListener('pointerleave', () => { this.hover = null; this.draw(); });

    canvas.addEventListener('wheel', e => {
      e.preventDefault();
      this.zoom(e.deltaY < 0 ? 0.75 : 1 / 0.75, this._timeAt(e));
    }, { passive: false });

    new ResizeObserver(() => this.draw()).observe(canvas);

    // The resolved palette, read once rather than per draw: draw() runs on every tick while
    // playing, and getComputedStyle plus seven token reads thirty times a second is real work
    // for values that only move with the theme. Invalidated on the theme event and on the OS
    // preference flipping underneath a 'system' choice, which dispatches no event.
    this._palette = null;
    window.addEventListener('otv:theme', () => { this._palette = null; this.draw(); });
    if (window.matchMedia)
      window.matchMedia('(prefers-color-scheme: dark)')
        .addEventListener?.('change', () => { this._palette = null; this.draw(); });
  }

  _tokens() {
    if (this._palette) return this._palette;

    const css = getComputedStyle(this.c);
    return this._palette = {
      ink: css.getPropertyValue('--ink-2').trim() || '#333',
      muted: css.getPropertyValue('--muted').trim() || '#777',
      line: css.getPropertyValue('--line').trim() || '#ccc',
      have: css.getPropertyValue('--confirmed').trim() || '#0B6E78',
      clip: css.getPropertyValue('--signal').trim() || '#B4720C',
      focus: css.getPropertyValue('--focus').trim() || '#0B6E78',
      ground: css.getPropertyValue('--ground').trim() || '#EDF0F3'
    };
  }

  set(state) {
    const first = this.viewEnd === 0;
    Object.assign(this, state);
    if (first || this.viewEnd <= this.viewStart) { this.viewStart = this.start; this.viewEnd = this.end; }
    this.draw();
  }

  /// Zoom about a point, so the moment under the cursor stays under the cursor. Bounded below at
  /// ten seconds across - past that a frame step moves further than the ruler can show.
  zoom(factor, about) {
    const span = this.viewEnd - this.viewStart;
    const next = Math.max(10_000, Math.min(this.end - this.start, span * factor));
    const at = about ?? (this.viewStart + span / 2);
    const share = span > 0 ? (at - this.viewStart) / span : 0.5;

    let s = at - next * share;
    let e = s + next;

    if (s < this.start) { s = this.start; e = s + next; }
    if (e > this.end) { e = this.end; s = e - next; }

    this.viewStart = Math.max(this.start, s);
    this.viewEnd = Math.min(this.end, e);

    this.draw();
    if (this.opts.onZoom) this.opts.onZoom();
  }

  reset() { this.viewStart = this.start; this.viewEnd = this.end; this.draw(); if (this.opts.onZoom) this.opts.onZoom(); }

  /// Keeps the playhead in view while playing, without fighting a user who has just zoomed in:
  /// the window is only moved when the playhead has actually left it.
  follow(at) {
    if (at >= this.viewStart && at <= this.viewEnd) return;
    const span = this.viewEnd - this.viewStart;
    this.viewStart = Math.max(this.start, at - span / 2);
    this.viewEnd = Math.min(this.end, this.viewStart + span);
    this.draw();
  }

  _timeAt(e) {
    const box = this.c.getBoundingClientRect();
    const share = Math.max(0, Math.min(1, (e.clientX - box.left) / box.width));
    return this.viewStart + share * (this.viewEnd - this.viewStart);
  }

  _seekFrom(e) { if (this.opts.onSeek) this.opts.onSeek(this._timeAt(e)); }

  _x(t, w) { return (t - this.viewStart) / (this.viewEnd - this.viewStart) * w; }

  draw() {
    const dpr = window.devicePixelRatio || 1;
    const w = this.c.clientWidth, h = this.c.clientHeight;
    if (!w || !h || this.viewEnd <= this.viewStart) return;

    if (this.c.width !== Math.round(w * dpr) || this.c.height !== Math.round(h * dpr)) {
      this.c.width = Math.round(w * dpr);
      this.c.height = Math.round(h * dpr);
    }

    const g = this.c.getContext('2d');
    g.setTransform(dpr, 0, 0, dpr, 0, 0);
    g.clearRect(0, 0, w, h);

    const { ink, muted, line, have, clip, focus, ground } = this._tokens();

    const barTop = 6, barHeight = 22;
    const clipTop = barTop + barHeight + 3, clipHeight = 7;
    const rulerTop = clipTop + clipHeight + 4;

    // No-footage ground first, so a gap reads as an absence rather than as a background.
    g.fillStyle = line;
    g.globalAlpha = 0.35;
    g.fillRect(0, barTop, w, barHeight);
    g.globalAlpha = 1;

    for (const s of this.spans) {
      const x0 = this._x(s.from, w), x1 = this._x(s.to, w);
      if (x1 < 0 || x0 > w) continue;
      g.fillStyle = have;
      // A segment thinner than a pixel still has to be visible: a minute of footage on a 24-hour
      // ruler is 0.7 px, and rounding it away would say the camera recorded nothing.
      g.fillRect(x0, barTop, Math.max(1, x1 - x0), barHeight);
    }

    for (const m of this.markers) {
      const x0 = this._x(m.from, w), x1 = this._x(m.to ?? m.from, w);
      if (x1 < 0 || x0 > w) continue;
      g.fillStyle = clip;
      g.fillRect(x0, clipTop, Math.max(2, x1 - x0), clipHeight);
    }

    // A marked selection, drawn by dimming everything *outside* it rather than tinting what is
    // inside. A tint reads as a highlight, and a highlight says "here is the interesting part";
    // this has to say "here is the part that will be in the file, and the rest will not". The
    // difference matters because the second one is a claim somebody hands to an insurer.
    if (this.selection && this.selection.to > this.selection.from) {
      const x0 = this._x(this.selection.from, w);
      const x1 = this._x(this.selection.to, w);

      g.fillStyle = ground;
      g.globalAlpha = 0.6;
      g.fillRect(0, barTop, Math.max(0, Math.min(x0, w)), barHeight);
      g.fillRect(Math.min(w, Math.max(0, x1)), barTop, Math.max(0, w - Math.max(0, x1)), barHeight);
      g.globalAlpha = 1;

      g.strokeStyle = focus;
      g.lineWidth = 2;

      for (const edge of [x0, x1]) {
        if (edge < -2 || edge > w + 2) continue;
        const x = Math.round(edge) + 0.5;
        g.beginPath();
        g.moveTo(x, barTop);
        g.lineTo(x, barTop + barHeight);
        g.stroke();
      }

      g.lineWidth = 1;
    }

    // Ticks: the finest spacing that still leaves ~70 px between labels.
    const span = (this.viewEnd - this.viewStart) / 1000;
    const wanted = span / (w / 70);
    const stepSeconds = OTV.TICKS.find(t => t >= wanted) ?? OTV.TICKS[OTV.TICKS.length - 1];

    g.strokeStyle = line;
    g.fillStyle = muted;
    g.font = '11px "IBM Plex Mono", ui-monospace, monospace';
    g.textBaseline = 'top';

    // Ticks land on the clock, not on the left edge - a ruler starting at 14:23:07 is unreadable.
    const first = Math.ceil(this.viewStart / 1000 / stepSeconds) * stepSeconds * 1000;

    for (let t = first; t <= this.viewEnd; t += stepSeconds * 1000) {
      const x = Math.round(this._x(t, w)) + 0.5;
      g.beginPath();
      g.moveTo(x, rulerTop);
      g.lineTo(x, rulerTop + 5);
      g.stroke();
      g.fillText(OTV.clock(t, stepSeconds < 1), x + 3, rulerTop + 5);
    }

    if (this.hover !== null) {
      const x = Math.round(this._x(this.hover, w)) + 0.5;
      g.strokeStyle = muted;
      g.globalAlpha = 0.5;
      g.beginPath(); g.moveTo(x, 0); g.lineTo(x, rulerTop); g.stroke();
      g.globalAlpha = 1;
    }

    if (this.position !== null) {
      const x = Math.round(this._x(this.position, w)) + 0.5;
      g.strokeStyle = ink;
      g.lineWidth = 2;
      g.beginPath(); g.moveTo(x, 0); g.lineTo(x, rulerTop + 5); g.stroke();
      g.fillStyle = ink;
      g.beginPath();
      g.moveTo(x - 5, 0); g.lineTo(x + 5, 0); g.lineTo(x, 7); g.closePath(); g.fill();
      g.lineWidth = 1;
    }
  }
};

// ---------------------------------------------------------------------------- keys

/// The bindings an NLE would use, because anyone who has ever reviewed footage already knows
/// them: J back, K stop, L forward, repeated presses going faster; comma and full stop step one
/// frame; the arrows move a second at a time.
OTV.bindKeys = (transport, extra = {}) => {
  document.addEventListener('keydown', e => {
    if (e.target.matches('input, select, textarea')) return;

    const t = transport();
    if (!t) return;

    switch (e.key) {
      case ' ': t.toggle(); break;
      case 'k': case 'K': t.pause(); break;
      case 'l': case 'L':
        if (t.direction > 0 && t.playing) t.faster(); else { t.setDirection(1); t.play(); }
        break;
      case 'j': case 'J':
        if (t.direction < 0 && t.playing) t.faster(); else { t.setDirection(-1); t.play(); }
        break;
      case ',': case '<': t.stepBy(-1); break;
      case '.': case '>': t.stepBy(1); break;
      case 'ArrowLeft': t.pause(); t.nudge(e.shiftKey ? -10 : -1); break;
      case 'ArrowRight': t.pause(); t.nudge(e.shiftKey ? 10 : 1); break;
      case '-': case '_': t.slower(); break;
      case '=': case '+': t.faster(); break;
      default:
        if (extra[e.key]) extra[e.key](e); else return;
    }

    e.preventDefault();
  });
};

// ---------------------------------------------------------------- the camera's own clock

/// What the camera's own clock read at the moment being watched - the number burnt into the
/// picture, which on this fleet is not the number in the readout above it.
///
/// Three things about this are decisions rather than details:
///
/// 1. THE TIMELINE STAYS ON OUR CLOCK, ALWAYS. This is an annotation on a moment, never a second
///    coordinate system. The archive is filed by our clock - that is what the day folders mean and
///    what every clip and segment boundary is measured in - so re-basing the axis onto a camera
///    that was 7,748 days out would put the footage somewhere the footage is not. What a reviewer
///    actually needs is to reconcile one number they can see with another, and that is a line of
///    text next to the clock.
///
/// 2. IT IS ANSWERED FROM RECORDED READINGS, NOT BY ASKING THE CAMERA. A camera can only say what
///    its clock reads now, and the question is always about a moment that has passed. Three
///    cameras here were between 3,130 and 7,748 days out until they were fixed, so "now" is the
///    one answer that is certainly wrong for yesterday's footage.
///
/// 3. SILENCE IS NOT AN ANSWER. An absent line reads as agreement, so a camera with no readings
///    says so in the same place a camera with readings says what it read. That is the whole point
///    of putting it here rather than behind a button.
OTV.CameraTime = class {
  /// @param host  the .readout element to append the line to
  constructor(host) {
    this.el = document.createElement('span');
    this.el.className = 'sub camtime';
    this.el.hidden = true;
    host.appendChild(this.el);

    this.for = null;
    this.cache = new Map();   // `${camera}|${minute}` -> answer or null while in flight
    this.shown = null;
    this.timer = 0;
  }

  clear() { this.el.hidden = true; this.shown = null; }

  /// Call as often as the playhead moves; it does its own rationing.
  show(camera, at) {
    if (!camera || !isFinite(at)) return this.clear();

    // Changing camera clears first and asks second. Without this the previous camera's answer -
    // "on camera: 17:13:44 · -7200 days" - stays under the picture for the quarter second the
    // fetch is debounced by, next to footage from a camera whose clock is fine. A stale line here
    // is a claim about evidence, so it goes the moment it stops being about what is on screen.
    if (camera !== this.for) { this.clear(); this.for = camera; }

    // A minute, not ten. Drift is a step function - the nearest recorded reading, never an
    // interpolation - so within a minute the answer cannot change except across a correction,
    // and a correction is exactly the moment worth being right about.
    const key = `${camera}|${Math.floor(at / 60000)}`;
    const known = this.cache.get(key);

    if (known !== undefined) {
      if (known !== null) this.render(known, at);
      return;
    }

    // Scrubbing sweeps hours in a second. Debounced so a drag costs one request when it stops
    // rather than one per minute it crossed on the way.
    clearTimeout(this.timer);
    this.timer = setTimeout(() => this.fetch(key, camera, at), 250);
  }

  async fetch(key, camera, at) {
    this.cache.set(key, null);

    try {
      const r = await fetch(`/api/clock/${encodeURIComponent(camera)}?at=${Math.round(at)}`);
      if (!r.ok) { this.cache.set(key, { known: false, confidence: 'this camera is not configured' }); return; }

      const answer = await r.json();
      this.cache.set(key, answer);
      this.render(answer, at);
    } catch {
      // A readout that cannot be fetched must not leave the last camera's answer on screen next
      // to a different camera's picture.
      this.cache.delete(key);
      this.clear();
    }
  }

  render(answer, at) {
    this.el.hidden = false;
    this.el.title = answer.confidence || '';

    if (!answer.known) {
      this.el.textContent = 'camera clock: not recorded for this moment';
      this.el.classList.remove('off');
      return;
    }

    // The face, not the UTC drift. What is burnt into the picture is the camera's local wall
    // clock, and this fleet's overlays are an hour behind their own correct UTC because the ONVIF
    // daylight-saving flag double-counts against a zone string that already carries the rules.
    // A readout built on UTC would declare a camera in step and be an hour from the overlay next
    // to it, which is the one way this line could be worse than not existing.
    const off = answer.faceMs ?? answer.driftMs;
    const seconds = Math.abs(off) / 1000;

    if (seconds < 60) {
      this.el.textContent = `camera clock agrees (${OTV.driftText(off)})`;
      this.el.classList.remove('off');
      return;
    }

    this.el.textContent = `on camera: ${OTV.clock(at + off, false)} · ${OTV.driftText(off)}`;
    this.el.classList.add('off');
  }
};

/// Signed, and in the largest unit that still means something. Rendered here rather than on the
/// server so that one place on this page formats a time and the same place formats every offset
/// from it - the server hands over milliseconds.
OTV.driftText = ms => {
  const s = Math.abs(ms) / 1000, sign = ms < 0 ? '−' : '+';
  if (s < 1) return 'under 1s';
  if (s < 120) return `${sign}${s.toFixed(1)}s`;
  if (s < 7200) return `${sign}${(s / 60).toFixed(0)} min`;
  if (s < 172800) return `${sign}${(s / 3600).toFixed(1)} h`;
  return `${sign}${(s / 86400).toFixed(0)} days`;
};
