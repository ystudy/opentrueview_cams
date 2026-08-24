# Code review — 2026-08-24

Full-codebase review of both projects, run as fourteen agents: seven reviewers (streaming core,
recording/supervision, config+CLI, web backend, web frontend, and two claim-verification agents),
each followed by an adversarial verifier that re-opened every cited file and tried to refute every
finding. **65 findings: 63 confirmed, 2 adjusted (narrowed), 0 refuted.** The self-test was
actually run during the review — twice, independently — at **759 checks, 759 passing**.

**How to use this file:** each finding names the file and line, quotes the evidence the verifier
re-checked, and gives a fix that respects the documented constraints (zero NuGet, no transcode on
the recording path, FFmpeg as subprocess, one implementation per fact, fail-toward-recording).
The "Checked and cleared" section at the bottom lists things that *look* like findings and are
documented deliberate decisions — do not "fix" those. Line numbers are as of commit `822c6ae`.

Severity: **A** = code contradicts its own documented guarantee (fix first). **B** = real cost or
real drift, worth a commit. **C** = worth doing when touching the file anyway.

---

## A. Bugs — code contradicting its own stated guarantee

**All five fixed 2026-08-24, the session after this review.** Each fix was applied as prescribed
(A2 by a `Wait`-mode refusal at the door plus a keyframe resync gate, which achieves the
documented degrade-to-latency without the itemDropped overload), A2 and A4 are pinned by new
self-test checks that were **broken on purpose in both directions** — reintroducing DropOldest
fails exactly the two drop-count checks, refreezing the previous-frame pointer fails exactly the
two frozen-snapshot checks — and the self-test is **765 checks**, up from 759, all passing.

### A1. Slow live-wall viewer is silently corrupted instead of being cut loose — FIXED
- **File:** `OpenTrueView.Web/LiveStream.cs:474-475` and `:508-512`
- **Problem:** The subscriber queue is `Channel.CreateBounded(new BoundedChannelOptions(Backlog)
  { SingleReader = true, FullMode = BoundedChannelFullMode.DropWrite })`. Under `DropWrite`, a
  full channel's `TryWrite` returns **true** and silently discards the item; it returns false
  only after the writer is completed. So the guard `if (!_queue.Writer.TryWrite(chunk))` → set
  `_ending = "This viewer fell too far behind the camera."` → `TryComplete()` **can never fire on
  backlog**. Actual behaviour is exactly what the comment at 467-471 forbids: fragments dropped
  mid-GOP (smeared blocks until the next IDR), and the viewer is never disconnected, so the
  page's reconnect-at-next-keyframe recovery never triggers. Memory stays bounded and the camera
  session is never stalled — those two documented halves hold; the disconnect half does not.
- **Fix:** change `FullMode` to `BoundedChannelFullMode.Wait` — one word. With `Wait`, `TryWrite`
  returns false when full, activating the existing cut-loose branch exactly as the comment
  describes. No other change needed. (`TryComplete` is otherwise only called from `Finish`,
  line 519, so nothing else depends on the current semantics.)

### A2. FramesDropped can never increment, on both detectors — and the hidden drop corrupts decode — FIXED
- **Files:** `OpenTrueView.Probe/PixelMotionDetector.cs:204` (channel at 174-178) and
  `OpenTrueView.Probe/ObjectDetector.cs:644` (channel at 457-461)
- **Problem:** Both count drops with `if (!_inbound.Writer.TryWrite(frame.Data)) FramesDropped++;`
  against channels created with `FullMode = BoundedChannelFullMode.DropOldest`. In DropOldest
  mode `TryWrite` evicts the oldest item and returns **true**; it only returns false after
  `TryComplete` (called only in Dispose: PMD:428, OD:913). So `FramesDropped` is architecturally
  zero forever, and the `motion` command's stat line (`Program.cs:1521`, "decoder behind;
  detection only") can never report a stall. Worse: when eviction does fire (FFmpeg stalled
  ~30s), it discards arbitrary **encoded** frames mid-GOP — which this same file's own comment
  (PMD:258-261) explains corrupts everything until the next IDR. A stall therefore degrades to
  garbage frame-diffs (possible false triggers), not "detection latency" as the class doc claims.
- **Fix:** use the `Channel.CreateBounded<T>(options, itemDropped)` overload — the callback fires
  per eviction and can increment `FramesDropped` correctly. In the same callback set a resync
  flag so `Push` waits for the next keyframe before feeding again (mirroring the existing
  `_started` gate), so a stall degrades to latency as documented. Apply identically in both
  files — or better, fix once inside the shared extraction of finding R5.

### A3. Settings page writes the spaced human name into filesystem paths — FIXED
- **File:** `OpenTrueView.Web/wwwroot/settings.html:759`, `:316`, `:2430`
- **Problem:** Line 759: `$('#root').value = b.dataset.drive.replace(/\\$/,'\\') + 'Open True
  View';` — clicking a volume button fills the footage-root field with `V:\Open True View`
  (spaces), a *different directory* from the live `V:\OpenTrueView`. Click-then-Save silently
  splits the archive (`checkPath`/`StorageTarget` would validate the wrong directory as
  healthy). Line 316's placeholder repeats `V:\Open True View`; line 2430's AI placeholder shows
  `C:\Open True View-AI\...` twice, where CLAUDE.md pins the real directory as `C:\CamWatch-AI`
  and warns renaming it switches the object tier off silently. All three are rename-sweep
  casualties: the presentation spelling applied where the token spelling is required (CLAUDE.md's
  own spelling table draws exactly this line).
- **Fix:** line 759 append `OpenTrueView`; line 316 placeholder `V:\OpenTrueView`; line 2430
  placeholder `C:\CamWatch-AI\...` (or a neutral `<folder>` shape).

### A4. MotionMap: once the buffer fills, every frame is diffed against a frozen snapshot — FIXED
- **File:** `OpenTrueView.Probe/MotionMap.cs:46-52`
- **Problem:** Appends are gated by `_frames.Count < keepFrames`, so Count caps at `keepFrames` —
  making the guard `if (_frames.Count > keepFrames) return;` unreachable dead code. Once full
  (1200 frames ≈ 5 min at 4 fps), `previous = _frames[^2]` is frozen, and heat/`_cellFrames`
  accumulate "difference from a 5-minute-old snapshot" instead of frame-to-frame change — so
  anything that changed since (a parked car, moved shadows) reads as changing ~100% of the time,
  clears the `PersistentEnough = 0.20` bar, and can steer `Suggest()` at the wrong region: the
  exact car-park failure this class's own doc-comment (78-89) exists to prevent. Documented
  45-90s samples never hit it; `motion cam-25 600 --map` does.
- **Fix:** early-return before diffing when the frame was not appended (`if (!added) { Truncated
  = true; return; }` — matching the Truncated flag's stated purpose), or keep a dedicated
  one-frame `_previous` copy so diffing stays frame-to-frame after the replay buffer stops
  growing. While there: hoist the per-frame `new bool[SuggestRows, SuggestColumns]` (line 54) to
  a field cleared with `Array.Clear`.

### A5. SnapshotProxy holds camera credentials for the process lifetime; a password change never reaches it — FIXED
- **File:** `OpenTrueView.Web/SnapshotProxy.cs:216-227`
- **Problem:** `_clients.GetOrAdd($"{cam.Id}|{cam.Username}", ...)` captures
  `new NetworkCredential(cam.Username, pass)` in an `HttpClientHandler`; nothing ever evicts.
  Two consequences: (1) the plaintext lives in the handler for the process lifetime, while
  `LiveStream.cs:261-262` states the app-wide rule "Revealed per session and never held";
  (2) the cache key omits the password, so after `config passwd` the snapshot fetches keep the
  OLD credential (503s / "not answering") while ONVIF URI resolution in the same method uses the
  NEW one (`ResolveAsync` takes `pass` per call, line 213) — an invisible split until restart.
- **Fix:** include a fingerprint of the stored secret's *ciphertext* (never plaintext) in the
  client cache key, or evict the cached client when the password endpoint saves. If holding the
  credential is genuinely required for Digest re-auth, say so in the class comment so the
  "never held" rule is honestly scoped.

---

## B. Truth drifts — docs/comments that no longer match the code

**All eight resolved 2026-08-24, same session as section A's fixes.** T1 went the code-fix way
(the password check now throws the fatal-marked exception) and was **driven rather than read**: a
camera with a corrupted password blob on a scratch site produced exactly two log lines and one
session attempt over 40 seconds of the wall being open, where the old code retried forever. T5's
promised status-line clause was wired (the comment argued for it) and shows on the live wall as
"no recorder is running" — but T5's bonus claim about `<\b>`/`<\i>` escapes **did not reproduce**:
at commit `822c6ae` itself, lines 676-679 already read `</b>`/`</i>`, so that half is refuted, not
fixed. T2/T3/T4/T8 are prose corrections; T6/T7 are deletions plus the reworded no-substream
refusal. Both projects rebuild clean from scratch at zero warnings; 765/765.

- **T1. Unreadable camera password is not fatal on the wall** — `LiveStream.cs:234` marks only
  `LiveUnsupportedException` fatal; the password path (line 263) throws plain
  `InvalidOperationException`, so tiles retry a password that will never open, forever.
  CLAUDE.md and index.html:511-513 both claim the password case is fatal. The throw precedes
  `ConnectAsync`, so the waste is server-side (websocket accept + config load + DPAPI attempt
  per backoff), not camera load. Fix: throw a fatal-marked exception from the password check —
  one line — or correct both docs.
- **T2. "Cached for 900 ms" is stale** — `SnapshotProxy.cs` has no 900 anywhere; the cache TTL is
  `IntervalFor(key)` = 2× measured service time, clamped 200ms–5s, per variant. The code is
  *better* than the claim, and CLAUDE.md's own later paragraph ("How fast the wall can go,
  measured") describes it correctly. Fix CLAUDE.md's live-wall sentence only.
- **T3. theme.css:74-77 still says the data-theme block is "dormant — nothing writes data-theme
  yet"** — false since theme.js:52-53 and session.js's theme `<select>` shipped. Rewrite the
  comment.
- **T4. Config.cs:153-156** — `RecordingOverrides.Continuous`'s doc still says "On by default:
  motion-only recording always eventually loses the one incident that mattered", against
  `RecordingDefaults.Continuous = false` (line 265-266). Pre-2026-08-21 model surviving in
  prose, on the pivot setting. Also: Config.cs:470-484 has two stacked `<summary>` blocks above
  `AudioEnabledFor` (the first belongs on `ContinuousEnabledFor`, which has none), and
  StorageUsage.cs:328-336 has the same stacked-summary glitch above `Stat`.
- **T5. index.html:331-336** — `recorderStopped` is a write-only undeclared global; the comment
  above it promises a status-line clause `updateStatus()` (666-680) does not contain. Bonus
  found by the verifier: lines 677-678 close tags as `<\b>` / `<\i>` inside a template literal —
  `\b` is a backspace escape, so the bold clause never closes and the down clause emits an
  opening `<i>`. Either wire the promised clause (mirror health.html's `#recwarn`) or delete the
  assignment and fix the comment; fix the escapes either way.
- **T6. Dead leftovers of the deleted codec refusal** — `LiveStream.cs:380` `Says()` has zero
  callers (delete); `Program.cs:242-246` closes a camera with no substream with "*{codec}*
  cannot be decoded by the browser" `fatal:true` — the message asserts a reason the code no
  longer tests. Reword to "no substream configured; showing stills."
- **T7. RtspClient.cs:73** — `Source` answers only channel 0 under a pre-audio "the SSRC this
  session locked onto" comment; the class went per-channel. Zero callers anywhere. Delete it.
- **T8. CLAUDE.md nit** — "RunCommand.cs:224 is the only place Enabled gates anything" is exact
  for the recording path but literally loose codebase-wide (Enabled also filters display and
  autostart-judgement code: RecordingState.cs:132, Ffmpeg.cs:268, Autostart.cs:236,
  StorageTarget.cs:168). Amend to "…gates what is recorded" if precision matters.

---

## R. Reuse — logic written more than once

**All twelve addressed 2026-08-24, across three commits, with two taken at a narrower altitude
than sketched.** R1 (audit wording, the drifted one) moved into SiteEvents with an Actor
parameter, both surfaces calling it and the splice clause pinned. R2/R6/R7/R8/R10/R11/R12 are as
prescribed — the escaper's one implementation is `window.OTVEsc` in theme.js, machine.html's
apostrophe drift healed. R4's `FfmpegCapture` owns the run-and-capture once; the three
unprotected paths (snapshot, export, zone frame) gained the timeout and kill. R9 moved the
eleven byte-identical prelude rules into theme.css, chosen by measuring rather than eyeballing —
which found settings.html using `.mono` twelve times with no definition anywhere, the documented
unstyled-class fault live, healed by the move. **R5 and R3 were deliberately narrowed:** R5's own
justification is the duplicated *measured constants*, not the documented-deliberate subprocess
shape, so `FfmpegFrames`/`ArrivalDecimator` own the flags string and the 0.9/fps tolerance and
the full FfmpegFrameSource rewrite is not done; R3's traversals genuinely differ per walker, so
`FootageTree` owns the naming contract (DayOf, ParseStamp — eight day-parse sites and both stamp
parsers converted) and the full (camera, day, tier) enumerator is deferred to ride with P8/P10,
which restructure the same walks — one reorganization, not two. *(Settled with P8/P10 the next
session: the walks were streamlined in place and the shared enumerator deliberately declined —
the discovery rules genuinely differ, disk-driven for retention and config-driven for everything
else. See the P header.)*

- **R1. Audit wording written twice, already drifted (the worst one).**
  `retention-changed` is written by `ConfigCommands.RecordStorageChange`
  (ConfigCommands.cs:1199-1211, with the direction clauses) and independently by the web
  `/api/storage` endpoint (Web Program.cs:1315-1318, **without** them) — so a clock lowered from
  the settings page produces an entry missing exactly the warning CLAUDE.md says the entry
  exists for. The `exported` note is duplicated verbatim (Exports.cs:103-107 vs
  ExportCommand.cs:104-108). Root cause: `RecordStorageChange` hardcodes
  `Actor.AtTheConsole()` (1187). **Fix:** give it an Actor parameter (or move it into
  SiteEvents), have `/api/storage` call it, share the exported-note builder, and extend the
  existing "no caller writes these slugs any other way" self-test to `retention-changed`,
  `storage-root-moved`, `exported`.
- **R2. The HTML escaper exists 9 times and one copy has drifted.** Definitions at
  machine.html:197, settings.html:1755, login.html:132, session.js:195, index.html:1151,
  review.html:591, health.html:148, export.js:12, clips.html:231. Eight escape `[&<>"']`;
  machine.html's escapes only `[&<>"]` (drops the apostrophe). `const $ = s =>
  document.querySelector(s)` has 7 copies. **Fix:** export one escaper from session.js
  (`window.OpenTrueView.esc`) — login.html, which deliberately omits session.js, can take it
  from theme.js — and delete the other eight.
- **R3. The footage-tree walk is hand-rolled 8 times**, three copies carrying the identical
  double-count-trap comment (FootageCalendar.cs:61-62, StorageUsage.cs:212-214,
  Retention.cs:225-227). Walkers: Retention.Enumerate, StorageUsage.Measure +
  CamerasWithSegments, ClipIndex.Query + Poster, FootageCalendar.For, Holds.List,
  RetentionDrill.DayFolders. `ParseStamp` duplicated (ClipIndex.cs:378-393 vs
  ContinuousIndex.cs:148-159). **Fix:** one FootageTree enumerator yielding
  (camera, day, tier) with lazy listing/stat, owning the yyyy-MM-dd parse, the
  configured-cameras rule, and the non-recursive/continuous split; the rest become projections.
  Merge the ParseStamp copies.
- **R4. The ffmpeg run-and-capture block exists 5 times; only 2 have the timeout/kill.**
  FrameServer.cs:79-99 and ClipArchive.cs:110-131 carry `CancelAfter` +
  `Kill(entireProcessTree: true)`; SnapshotProxy.ScaleAsync (165-207), Export.RunAsync
  (641-665) and SubstreamFrame.DecodeAsync (111-131) have **no kill** — a wedged ffmpeg pins the
  hottest (snapshot) and slowest (export) paths, and the process is never killed. **Fix:** one
  `FfmpegCapture.RunAsync(args, timeout, ct, stdin?)` owning start/copy/drain/timeout/kill;
  all five become callers, and the two unprotected paths gain the safety for free.
- **R5. PixelMotionDetector and ObjectDetector duplicate the whole FFmpeg frame plumbing**,
  including load-bearing measured constants: the flags string
  `-flags low_delay -probesize 32 -analyzeduration 500000 -f {codec} -i pipe:0` (PMD:242-243 =
  OD:663-664), the `0.9 / fps` decimation tolerance in byte-identical `Decimate()` bodies
  (PMD:381-392 = OD:832-843), codec normalization, keyframe-gated Push, feed loop, stderr
  drain, fixed-size frame read. The subprocess *shape* is documented deliberate; duplicated
  constants are not. **Fix:** extract a shared `FfmpegFrameSource` parameterized by pixel
  format/size/fps/sink; both detectors become thin consumers. Fold in the A2 fix once.
- **R6. The 60-second staleness rule has three definitions** despite CLAUDE.md claiming reuse:
  RecorderHeartbeat.Stale (RecorderHeartbeat.cs:125), LiveNotice.Stale (LiveNotice.cs:68-69, a
  fresh constant whose comment *claims* sameness), and a raw `TimeSpan.FromSeconds(60)` in
  `/api/recorder` (Web Program.cs:396) — the literal that drives the menu-bar light. Also
  RecordingState.cs:141 bypasses `OpenTrueViewConfig.ContinuousFolder` with a bare
  `"continuous"`. **Fix:** alias everything to RecorderHeartbeat.Stale; optionally pin with a
  self-test the way the DPAPI entropy is pinned.
- **R7. The four-state recording badge is implemented twice, nearly line-for-line**
  (index.html:299-323 vs health.html:226-246; identical state ternary and toggles; the title
  prose has already diverged) — under health.html:195's own comment "The same answer as the
  wall, from the same endpoint, for the same reason". **Fix:** move (state, label, title) into a
  shared helper in session.js; pages keep only per-element application.
- **R8. Rate-button builder duplicated verbatim** (clips.html:467-476 vs review.html:330-339,
  same ⅛x/¼x/½x ternary). **Fix:** `OTV.rateButtons(container, getPlayer)` beside `OTV.RATES`.
- **R9. ~50-130 lines of byte-identical `<style>` prelude per page** (.eyebrow identical in 7
  files; header/.titles/.controls/.status/dialog::backdrop/footer/focus-visible identical
  across five; `button.ghost,button.save` byte-identical in machine.html:66 and health.html:28 —
  the compensating duplication after the documented unstyled-button fault). theme.css's own rule
  protects only what *genuinely differs* (body{} line-height does: settings 1.55 vs 1.5).
  **Fix:** move the genuinely-shared prelude into theme.css below the palette.
- **R10. Clip-close ClipResult construction duplicated** between normal close and the shutdown
  finally block (ClipRecorder.cs:835-843 vs 864-872, identical six-initializer expression).
  A sidecar field added to one path would silently differ exactly on shutdown-open clips.
  **Fix:** extract a local `CloseClip(length, logSuffix)`.
- **R11. H264/H265 `Split` duplicate the aggregation-packet loop line for line**
  (H264Depacketiser.cs:42-50 STAP-A = H265Depacketiser.cs:52-60 AP, differing only in `i = 1`
  vs `2`). The base class already hoists the FU helpers — same pattern. **Fix:** protected
  `SplitAggregation(payload, headerBytes, output)` in DepacketiserBase.
- **R12. ZoneFrame lacks the check-after-acquire SnapshotProxy demonstrates** (ZoneFrame.cs:33-43:
  cache checked only before the global SemaphoreSlim(2); no re-check after `WaitAsync`) — two
  concurrent same-camera requests each open an RTSP session, the exact cost the class's own
  comment says it exists to avoid. **Fix:** re-check the cache after acquiring (skip on
  `force`), mirroring SnapshotProxy.cs:94-105; optionally per-camera gate.

---

## P. Performance — repeated work worth streamlining

**All twelve resolved 2026-08-24, the thirteenth session, across five commits.** P1-P3 were
verified on the wire rather than by reading: 15s of cam-22 through the new packet loop (P1), and
150s of the real recorder on cam-22 + cam-25 against a scratch site, all eight files decoding
with frames-out equal to frames-written and zero errors on both codecs (P2/P3). P3 rides on
`EncodedFrame.NalLengths`, and the two conversion paths are pinned byte-identical by a check that
was broken on purpose. P4's cached eviction boundary keeps the lead-in-delta case as its own
branch, pinned by two new checks. P8 made `TierFolder`'s size lazy — materialised *before* a
delete, since afterwards there is nothing left to measure. P9 is `ConfigDirectory`, read paths
only, with every mutating endpoint keeping its own fresh Load and calling `Changed()`; driven
both ways (a page save reads back its own write immediately, an external `config set` lands
within a second). P10 folded `CamerasWithSegments` into the main walk and moved `estimate` onto
`/api/storage/estimate`, fetched only by settings.html. P11/P12 were driven in the browser: the
paused FramePlayer holds no timer, and one keypress renders once after three boot() re-runs
(was four). **The deferred R3 enumerator was examined here and deliberately declined**: retention
discovers cameras from the disk (so it can refuse to touch what is not configured) while every
other walker discovers them from the config, and unifying the two would quietly change one
side's rule on a case-sensitive filesystem. The self-test is **770 checks**.

**Recorder hot path** (measured whole-recorder cost ~22% of one core on this 24-core host, so
these matter most for a smaller future host — the case CLAUDE.md keeps notes for):

- **P1. RtspClient.ReadPacketsAsync (272-278):** four awaited single-byte socket reads per RTP
  packet, each allocating `new byte[1]` (line 584); payload `byte[length]` allocated *before*
  the drop tests (282), so RTCP/unrequested/foreign-SSRC packets all pay a full allocation, and
  foreign packets additionally pay ParseRtp's `buf[offset..]` slice (336) before the discard
  (304). At cam-32's measured 15.7M foreign packets per 12h session that was ~40 GB allocated
  purely to be dropped. The "unrecoverable over-read" comment (526-528) covers RTSP *header*
  parsing only, not the fixed 3-byte interleaved header. **Fix:** one `ReadExactly` into a
  reusable 3-byte scratch after `$`; scratch buffer for dropped channels; validate header+SSRC
  against raw buf before slicing.
- **P2. Every video byte is copied ~8-9 times socket→file** (RtspClient buf → ParseRtp slice →
  Split ToArray / EndFragment ToArray → Emit assembly → AnnexBToLengthPrefixed
  MemoryStream+ToArray → `Concat(samples...)` (Fmp4Writer.cs:532-534) → `Box("mdat", ...)`
  copy (Mp4Box.cs:15-25)). Per-fragment multi-MB mdat arrays hit the LOH once per GOP per
  camera; the live path pays the chain per frame (LiveStream.cs:351). Only moof-built-twice is
  documented deliberate. **Fix (format-preserving):** stream the mdat — emit the 8-byte header
  (size computable from held sample lengths), then write each sample straight to `_output`;
  separately let ParseRtp hand (buf, offset) so Push slices a span.
- **P3. AnnexBToLengthPrefixed re-scans every frame byte for start codes the depacketiser
  inserted at known offsets** (Fmp4Writer.cs:624-656 vs Depacketiser.cs:104-109 which wrote
  them). Full linear pass over every 4K keyframe, per frame, both paths. **Fix:** have
  EncodedFrame carry NAL lengths (an `int[]` built for free in Emit); the conversion becomes a
  fixed-offset rewrite — and with P2, zero scanning and zero per-sample copies.
- **P4. PreRollBuffer.Trim walks to the second keyframe on every Add** (PreRollBuffer.cs:50,
  69-71) — O(GOP) per frame inside the lock, plus a LinkedListNode allocation per frame.
  Correct behaviour, cheap here; cache the second-keyframe node or use an array deque + keyframe
  index queue for O(1) common case.
- **P5. AddParameterSet parses the id before the byte-identical fast path its own comment calls
  "the ordinary case, on every keyframe"** (Depacketiser.cs:157-164; Key → SpsReader unescape
  allocates + walks every byte). **Fix:** SequenceEqual across the 3-4 real entries first;
  parse only genuinely-new bytes.
- **P6. Audio pre-roll trim is O(n) per access unit** (ClipRecorder.cs:692-694 `RemoveAll` on a
  time-ordered list where only a prefix ever expires). **Fix:** RemoveRange to first index ≥
  cutoff, or a Queue.
- **P7. Keep=off cameras (the whole fleet) still run the 30s space check and can log
  "continuous: PAUSED"** about a tier that never writes (ContinuousRecorder.cs:235-255 precede
  the `!options.Keep` bail at 260) — fourteen misleading lines at exactly the moment somebody is
  diagnosing a full disk. **Fix:** move the Keep bail above the space check (detection/
  FrameReceived already happened at 231).
- **P8. Retention stats every file in the archive each sweep, candidates or not**
  (Retention.cs:219-229 eager `Measure` per folder; Sweep consumes Bytes/Files only for
  removals). **Fix:** lazy Bytes/Files, or measure only past-cutoff folders plus the space-pass
  ordering set.

**Web:**

- **P9. `opentrueview.json` re-read and re-JSON-parsed on every request — 33 call sites**
  (30 in Web Program.cs; Exports loads it twice per export), including the snapshot endpoint
  polled up to 5×/s per camera (Program.cs:200-202; Config.cs:688 is uncached
  ReadAllText+Deserialize). The identical mtime-memo pattern, with the identical written
  justification, already exists in `UserDirectory` (Auth.cs:333-356). **Fix:** a
  `ConfigDirectory` modelled on it (path + LastWriteTimeUtc, checked ≤1/s, corrupt file keeps
  last-known-good); `config set` from another process still lands within a second.
- **P10. Operators/admins opening the wall trigger a full 30-day archive stat-walk** —
  `/api/settings` (fetched by index.html:238 and health.html:161 on load) inlines
  `estimate = Estimate(config)` (Program.cs:904) → `StorageUsage.Measure`, which also calls
  `CamerasWithSegments` **twice per day** (StorageUsage.cs:274-282) over directories the main
  walk already visited (it computes per-(camera,day) segments at 225-231 and discards the
  association). **Fix:** record segment counts per (camera, day) in the main walk (deletes
  CamerasWithSegments, halves the walk), then cache Measure ~60s or move `estimate` to its own
  endpoint only settings.html fetches.

**Frontend:**

- **P11. Review FramePlayer runs a 33 ms loop while paused** (review.js:254-269: pause() never
  clears the timer; only stop() does), and each tick's paint() does
  `querySelectorAll('#rates button')`, per-`.event` classList toggles, `state.clips.find`, and
  an unconditional `scale.draw()` with getComputedStyle + seven getPropertyValue reads + full
  canvas repaint (review.html:596-635, under a comment claiming "it stays cheap"). **Fix:**
  clear the interval on pause / restart on play (stepBy/nudge already call _loop directly);
  cache the NodeLists and the resolved CSS tokens, invalidating on `otv:theme` + resize.
- **P12. settings.html boot() stacks listeners on the five defaults fields per re-run**
  (settings.html:690-692 fresh arrow closure; boot() re-entered at 896, 1397, 1429, 1507,
  2513). The retention-field registrations (669-670) pass named functions, which
  addEventListener dedupes — those do NOT stack; only the defaults-fields closure does.
  **Fix:** move static-field wiring out of boot() to top level, like `#saveStorage` (1817).

---

## M. Media-speed wins, ranked by payoff

**All seven resolved 2026-08-24, same session as P** (M2=P10, M3=P9; M4 and M7 were already
fixed with sections A and R). M1's newest-first walk keeps the prescribed **one day of slack**,
pinned by a check that fails on exactly the pre-rolled midnight clip when the slack is removed,
and the poster strip is memoised for ten seconds beside the endpoint. M5 renders an in-progress
thumbnail inside the per-clip gate and evicts a clip's semaphore once its thumbnail is on disk.
M6 patches the one card's badge in place — driven both directions with marked img nodes proving
the listing was never rebuilt.

1. **`/api/clips` default reads every sidecar in the archive to show 200 cards.**
   ClipIndex.Query (175-194) enumerates all days when no window is given, Reads every .mp4
   (sidecar ReadAllText+parse + Holds.IsHeld File.Exists each, 308-338), sorts, then truncates;
   `/api/clips` defaults from=to=null, limit=200 (Web Program.cs:583-605), and recomputes
   `Poster` for all cameras per request (619-621). **Fix:** walk day folders newest-first across
   cameras and stop once `limit` is collected and every remaining day is older — **with one day
   of slack**, because a clip filed just after midnight has `Started` up to a pre-roll inside
   the previous day. Only when fromTime/toTime are null. Cache Poster per camera briefly. No
   database; the tree stays the index.
2. **Take the storage estimate off the wall's payload** (P10) — the wall draws without a
   multi-thousand-file stat walk for privileged users.
3. **Config mtime cache** (P9) — the snapshot hot path drops a disk read + JSON parse per poll.
4. **A1's `DropWrite → Wait`** — lagging tiles get the designed clean reconnect instead of
   stalling with buffer holes.
5. **In-progress thumbnails bypass the per-clip single-flight** — ClipArchive.cs:48
   `if (clip.Recording) return await RenderAsync(clip, ct);` sits before the gate (56-57), so N
   open pages spawn N concurrent ffmpegs every 10 s (the max-age=10 header) seeking into the one
   file the recorder holds open. **Fix:** move the Recording check inside the gated region
   (still never cached). Also: `_renders` SemaphoreSlims are never evicted — grows per clip ever
   thumbnailed.
6. **clips.html hold toggle rebuilds the whole archive listing** (clips.html:769-773 →
   render() regenerates all of `#days`, fresh `<img>` per card) to change one badge. **Fix:**
   patch the one card's `.held` span in place.
7. **ZoneFrame double-check after acquire** (R12) — stops paying two RTSP sessions on one
   camera for one frame.

---

## Checked and cleared — do NOT "fix" these

Verified as matching their documentation; several were deliberately probed and correctly cleared:

- The Annex-B intermediate form, moof-built-twice, the footage-tree-as-index (no database),
  never-caching an open clip's thumbnail, FFmpeg-as-subprocess, zero NuGet — all documented and
  honored.
- **Claim audit, 22 of 24 TRUE** (the 2 drifts are T1/T2 above). Recorder: 759/759 self-test
  (run, not read); DpapiEntropy literal + SelfTest.cs:1830 pin; LiveTunable.Applied composed in
  LiveTunable and joined both directions (SelfTest.cs:1173-1191); ClipTimings has no PreRoll
  (reflection-pinned, SelfTest.cs:1266); Reorder prefix with the a,b,d→a,b,d,c pin
  (SelfTest.cs:4112); Retention sweeps configured-not-Enabled; drill creates no continuous
  folder for non-keepers (RetentionDrill.cs:238); Fmp4Writer.CreateOutput FileShare.Read used by
  all three writers (only File.Create left is the drill's temp fixtures); parameter sets keyed
  (type,id)/replaced/ceiling-32/unparseable-kept-apart; RtpClockRepair unsigned-wrap, carried
  offset, never switches back; gate fails open (dead/unready/absent detector suppresses
  nothing); StorageUsage weakest-clock reporting. Web: one palette in theme.css +
  `[hidden]{display:none !important}` at :141; Auth IsPublic covers theme.css/theme.js, both
  inverted start-up refusals real; plain-HTTP and missing-wwwroot refusals real (both paths
  named); wall reorder deals into enabled slots, one-in-flight-plus-one-queued, render()
  cleanup, the pending-guard fix; static files no-cache/must-revalidate on ALL files; LiveStream
  one-session fan-out, held-back frame, in-house RFC 6381 strings; snapshot per-variant
  single-flight + 250KB scale skip; FrameServer runs + quarter-of-cores cap; thumbnail
  render-once-cache-beside; session.js single nav + data-running split + no --live definition;
  CameraTime 250ms debounce + clear-first; unknown-user full hash + FixedTimeEquals + 8h
  sliding cookie.

---

*Line numbers date from commit `822c6ae` (2026-08-24). If files have moved, the quoted evidence
strings in each finding are grep-able. The unabridged per-finding verifier reasoning lived in the
session scratchpad (`review-digest.txt`) and is superseded by this file.*
