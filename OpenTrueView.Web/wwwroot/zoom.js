/// Wheel-to-zoom and drag-to-pan over a picture, shared by the live wall's expanded viewer and
/// the review page.
///
/// **Why this is a file rather than twenty lines in each page.** The two callers want the same
/// gesture and different consequences: on the wall, zooming means pull the main stream; on review,
/// it means offer the clip tier. If each page grew its own version, the gesture would drift - the
/// zoom step, the clamp, whether a drag at 1x pans or does nothing - and a person moving between
/// the two pages would find the same wheel doing subtly different things.
///
/// **The conflict this had to be careful about**, and CLAUDE.md warned about it before either
/// existed: `/review.html` already binds the wheel to zooming the *timeline* about the cursor.
/// That handler is on the canvas element, and this one is on the picture element, so the two are
/// told apart by where the pointer is and never by a guess. Both call `preventDefault`, so neither
/// scrolls the page.
///
/// **What zooming a substream is actually worth is the interesting part.** Five cameras on this
/// fleet have nothing better than 352x240, so magnifying that tile reveals nothing that was not
/// already on screen - it just makes the same pixels bigger. The detail lives in the main stream,
/// which is exactly the trade the two-tier design exists to make. So this reports its scale and
/// the caller decides what to pull; the gesture is not the feature, what it fetches is.
window.OpenTrueViewZoom = class {
  /// @param frame   the element the gesture is measured against - the picture's own box
  /// @param media   the elements to transform together (a video and a rendered-frame img)
  /// @param opts.onScale  called with the new scale whenever it changes
  /// @param opts.max      how far in it goes. Past 8x on a 352x240 substream there is nothing
  ///                      left but the encoder's own blocks.
  constructor(frame, media, opts = {}) {
    this.frame = frame;
    this.media = Array.isArray(media) ? media : [media];
    this.onScale = opts.onScale || (() => {});
    this.max = opts.max || 8;

    this.scale = 1;
    this.x = 0;
    this.y = 0;

    frame.style.overflow = 'hidden';
    frame.style.touchAction = 'none';

    frame.addEventListener('wheel', e => {
      e.preventDefault();

      // About the pointer, so the thing being looked at stays under it. Zooming about the centre
      // instead means chasing the detail back out of frame every step, which is the difference
      // between a usable magnifier and a novelty.
      const box = frame.getBoundingClientRect();
      this.zoomAbout(e.deltaY < 0 ? 1.25 : 1 / 1.25, e.clientX - box.left, e.clientY - box.top);
    }, { passive: false });

    frame.addEventListener('pointerdown', e => {
      // At 1x there is nothing to pan, and swallowing the gesture there would break a click on
      // whatever the caller has underneath.
      if (this.scale <= 1) return;

      e.preventDefault();

      // State first, capture second, and capture is best-effort. setPointerCapture throws if the
      // pointer is not active - which is rare in a browser and certain from a synthetic event -
      // and with the two the other way round that throw skipped the assignment below and killed
      // panning silently. Capture is an improvement to a drag that already works, not a
      // precondition for starting one.
      this._from = { x: e.clientX, y: e.clientY, ox: this.x, oy: this.y };
      frame.style.cursor = 'grabbing';

      try { frame.setPointerCapture(e.pointerId); } catch { /* drag still works, just uncaptured */ }
    });

    frame.addEventListener('pointermove', e => {
      if (!this._from) return;
      this.x = this._from.ox + (e.clientX - this._from.x);
      this.y = this._from.oy + (e.clientY - this._from.y);
      this._apply();
    });

    for (const end of ['pointerup', 'pointercancel'])
      frame.addEventListener(end, e => {
        if (!this._from) return;
        this._from = null;
        try { frame.releasePointerCapture(e.pointerId); } catch { /* already gone */ }
        frame.style.cursor = this.scale > 1 ? 'grab' : '';
      });

    // The way back. A magnifier with no way out is a trap, and the two obvious gestures for it
    // are a double-click and Escape - Escape belongs to whatever dialog contains this, so it is
    // the double-click.
    frame.addEventListener('dblclick', e => { e.preventDefault(); this.reset(); });

    // The picture can change size under it - the review page switches between a video and a
    // rendered frame, and the wall swaps substream for main stream at a different resolution.
    // Re-clamping keeps a zoomed view from ending up outside its own picture.
    new ResizeObserver(() => this._apply()).observe(frame);
  }

  zoomAbout(factor, px, py) {
    const before = this.scale;
    const next = Math.min(this.max, Math.max(1, before * factor));
    if (next === before) return;

    // Keep the point under the cursor fixed: solve for the translation that leaves the same
    // picture coordinate at the same screen coordinate at the new scale.
    this.x = px - (px - this.x) * (next / before);
    this.y = py - (py - this.y) * (next / before);
    this.scale = next;

    if (this.scale === 1) { this.x = 0; this.y = 0; }

    this._apply();
    this.frame.style.cursor = this.scale > 1 ? 'grab' : '';
    this.onScale(this.scale);
  }

  reset() {
    if (this.scale === 1 && this.x === 0 && this.y === 0) return;

    this.scale = 1; this.x = 0; this.y = 0;
    this._apply();
    this.frame.style.cursor = '';
    this.onScale(1);
  }

  _apply() {
    // Clamped so the picture cannot be dragged off its own frame: at 2x there is one frame's
    // width of slack in each direction, and no more.
    const box = this.frame.getBoundingClientRect();
    const slackX = box.width * (this.scale - 1);
    const slackY = box.height * (this.scale - 1);

    this.x = Math.min(0, Math.max(-slackX, this.x));
    this.y = Math.min(0, Math.max(-slackY, this.y));

    const t = `translate(${this.x}px, ${this.y}px) scale(${this.scale})`;

    for (const el of this.media) {
      el.style.transformOrigin = '0 0';
      el.style.transform = t;

      // Nearest-neighbour past 3x. Below that the browser's smoothing is doing something useful;
      // above it, smoothing an already-magnified 352x240 substream invents detail that was never
      // recorded, and inventing detail is the one thing an evidence viewer must not do.
      el.style.imageRendering = this.scale > 3 ? 'pixelated' : '';
    }
  }
};
