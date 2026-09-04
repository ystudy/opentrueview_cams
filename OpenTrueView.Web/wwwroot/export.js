// Handing a piece of the archive to somebody outside.
//
// Shared by the clip player and the review timeline, for the reason everything else here is
// shared: the two would otherwise disagree about what an export contains, and the one people
// happened to use would be the one they believed.
//
// The panel's job is to show the plan *before* the file exists. What matters on it is the gap
// list: an exported file splices whatever it is given into one continuous-looking stream, so the
// only chance anybody gets to see that six minutes are missing is here.

(() => {
  const esc = window.OTVEsc;   // the implementation lives once, in theme.js

  let dialog = null, ask = null, plan = null;

  function build() {
    if (dialog) return dialog;

    const style = document.createElement('style');
    style.textContent = `
      dialog.otv-export{border:1px solid var(--line);border-radius:9px;background:var(--surface);
        color:var(--ink);padding:0;max-width:38rem;width:calc(100vw - 2rem)}
      dialog.otv-export::backdrop{background:rgba(0,0,0,.55)}
      .otv-export .body{padding:1.25rem;display:flex;flex-direction:column;gap:.9rem}
      .otv-export h3{font-family:Saira,sans-serif;font-size:1.15rem;font-weight:600;margin:0}
      .otv-export .sub{font-family:"IBM Plex Mono",monospace;font-size:.75rem;color:var(--muted)}
      .otv-export .hint{font-size:.82rem;color:var(--ink-2);line-height:1.5}
      .otv-export label{display:flex;flex-direction:column;gap:.3rem;font-size:.8rem;color:var(--ink-2)}
      .otv-export input[type=text]{font:inherit;font-size:.88rem;padding:.5rem .6rem;border-radius:5px;
        border:1px solid var(--line);background:var(--surface-2);color:var(--ink)}
      .otv-export .check{flex-direction:row;align-items:flex-start;gap:.5rem}
      .otv-export .check input{margin-top:.25rem;flex:0 0 auto}
      .otv-export .rows{display:flex;flex-direction:column;gap:.35rem;font-size:.78rem;
        font-family:"IBM Plex Mono",monospace;max-height:11rem;overflow:auto;
        border:1px solid var(--line);border-radius:6px;padding:.6rem .7rem;background:var(--surface-2)}
      .otv-export .warn{background:var(--signal-bg);color:var(--signal);border-radius:6px;
        padding:.7rem .8rem;font-size:.82rem;line-height:1.5}
      .otv-export .err{background:var(--refused-bg);color:var(--refused);border-radius:6px;
        padding:.7rem .8rem;font-size:.82rem}
      .otv-export .ok{background:var(--confirmed-bg);color:var(--confirmed);border-radius:6px;
        padding:.7rem .8rem;font-size:.82rem}
      .otv-export .actions{display:flex;gap:.6rem;align-items:center;flex-wrap:wrap;
        border-top:1px solid var(--line-soft);padding-top:.9rem}
      .otv-export .spacer{flex:1 1 auto}
      .otv-export button{font:inherit;font-size:.85rem;padding:.5rem .9rem;border-radius:5px;
        border:1px solid var(--line);background:transparent;color:var(--ink-2);cursor:pointer}
      .otv-export button.go{background:var(--confirmed);border-color:var(--confirmed);
        color:#fff;font-weight:600}
      .otv-export button:disabled{opacity:.45;cursor:not-allowed}
    `;
    document.head.appendChild(style);

    dialog = document.createElement('dialog');
    dialog.className = 'otv-export';
    dialog.innerHTML = `
      <div class="body">
        <div>
          <h3>Export for evidence</h3>
          <p class="sub" id="cwx-what"></p>
        </div>

        <p class="hint">
          This produces a single MP4 with a record of where it came from written into the file
          itself &mdash; the camera, the wall clock, who exported it and why. The pictures are the
          camera's own; nothing is re-encoded unless you ask below.
        </p>

        <div id="cwx-plan"></div>

        <p class="hint" id="cwx-trim" hidden>
          This is a piece of a longer recording. Copying can only begin on a keyframe, so the
          file starts at the keyframe <b>at or before</b> your mark &mdash; up to a few seconds
          early on this fleet, and never late. What it really contains is measured after the cut
          and written into the file, so the manifest is the answer rather than the request.
        </p>

        <label>Reason <span class="sub">a claim number, a case, a name &mdash; it is written into the file</span>
          <input type="text" id="cwx-reason" placeholder="claim 2026-114">
        </label>

        <label class="check" id="cwx-h264row">
          <input type="checkbox" id="cwx-h264">
          <span id="cwx-h264text"></span>
        </label>

        <label class="check" id="cwx-stamprow">
          <input type="checkbox" id="cwx-stamp">
          <span id="cwx-stamptext"></span>
        </label>

        <label class="check" id="cwx-gaprow" hidden>
          <input type="checkbox" id="cwx-gaps">
          <span>I understand this file splices footage across the gaps above, with nothing in it
                to mark where they were.</span>
        </label>

        <div id="cwx-msg"></div>

        <div class="actions">
          <span class="sub" id="cwx-state"></span>
          <span class="spacer"></span>
          <button type="button" id="cwx-cancel">Cancel</button>
          <button type="button" class="go" id="cwx-go">Export</button>
        </div>
      </div>`;

    document.body.appendChild(dialog);

    dialog.querySelector('#cwx-cancel').addEventListener('click', () => dialog.close());
    dialog.querySelector('#cwx-gaps').addEventListener('change', refreshButton);
    dialog.querySelector('#cwx-go').addEventListener('click', run);

    return dialog;
  }

  const $d = s => dialog.querySelector(s);

  function refreshButton() {
    const needs = plan?.needsGapAcknowledgement;
    $d('#cwx-go').disabled = !plan || (needs && !$d('#cwx-gaps').checked);
  }

  function renderPlan() {
    const mb = n => (n / 1024 / 1024).toFixed(1) + ' MB';

    const gaps = plan.gaps.length === 0
      ? `<div class="ok">No gaps &mdash; the window is covered continuously by
           ${plan.pieces.length} file(s), ${mb(plan.sourceBytes)}.</div>`
      : `<div class="warn">
           <b>${plan.gaps.length} gap(s) &mdash; time nothing was recorded.</b>
           ${Math.round(plan.coveredSeconds)}s of the ${Math.round(plan.requestedSeconds)}s
           requested is actually covered by footage. Each gap is time no footage exists for,
           not time in which nothing happened &mdash; and in the file the two sides will run
           together with nothing to mark the join.
         </div>
         <div class="rows">${plan.gaps.map(g => esc(g.text)).join('<br>')}</div>`;

    $d('#cwx-plan').innerHTML = gaps;
    $d('#cwx-gaprow').hidden = plan.gaps.length === 0;
    $d('#cwx-gaps').checked = false;

    // Only worth offering where it is the answer to something. Ten of these fourteen cameras
    // record H.265 and a 4K H.265 file is exactly what a recipient's machine will refuse.
    const hevc = /h265|hevc/i.test(plan.codec || '');
    $d('#cwx-h264text').innerHTML = hevc
      ? `Re-encode to H.264. This camera records H.265, which many players and most older
         machines cannot decode. <b>The pictures will no longer be the camera's own bytes</b>, and
         the file says so. Send the original as well if that could matter.`
      : `Re-encode to H.264. Not needed here &mdash; this camera already records H.264.`;

    // Only for a window. A whole clip already starts on a keyframe by construction, so saying
    // this there would be a warning about something that cannot happen - and a warning that
    // never applies is one nobody reads when it does.
    $d('#cwx-trim').hidden = !ask?.from;

    $d('#cwx-h264').checked = false;
    $d('#cwx-h264row').hidden = false;

    // The camera burns nothing onto the picture on this fleet, so an exported file carries no
    // visible time at all - the manifest has it, which is no use to somebody just watching. The
    // clock drawn here is the RECORDER'S, and that is the point rather than a detail: twelve of
    // these fourteen cameras burn their own clock an hour behind, so switching on the cameras'
    // OSD instead would put a confidently wrong time on the evidence.
    $d('#cwx-stamptext').innerHTML =
      `Draw the camera and a running clock onto the picture. <b>This re-encodes</b>, so the
       pictures will no longer be the camera's own bytes &mdash; the file says so, and the times
       and the camera are in the manifest either way. The clock drawn is this recorder's, not
       the camera's.`;

    $d('#cwx-stamp').checked = false;
    $d('#cwx-stamprow').hidden = false;

    refreshButton();
  }

  async function run() {
    $d('#cwx-go').disabled = true;
    $d('#cwx-msg').innerHTML = '';
    $d('#cwx-state').textContent =
      $d('#cwx-h264').checked || $d('#cwx-stamp').checked
        ? 'Re-encoding — this takes a moment…'
        : 'Cutting…';

    try {
      const res = await fetch('/api/export', {
        method: 'POST',
        headers: { 'content-type': 'application/json' },
        body: JSON.stringify({
          ...ask,
          h264: $d('#cwx-h264').checked,
          stamp: $d('#cwx-stamp').checked,
          allowGaps: $d('#cwx-gaps').checked,
          reason: $d('#cwx-reason').value.trim() || null
        })
      });

      if (!res.ok) {
        const data = await res.json().catch(() => ({}));
        $d('#cwx-msg').innerHTML =
          `<div class="err">${esc((data.errors || ['Could not export that.']).join(' '))}</div>`;
        $d('#cwx-state').textContent = '';
        refreshButton();
        return;
      }

      const name = (res.headers.get('content-disposition') || '')
        .match(/filename="?([^";]+)"?/)?.[1] || 'opentrueview-export.mp4';

      const blob = await res.blob();
      const url = URL.createObjectURL(blob);

      const a = document.createElement('a');
      a.href = url;
      a.download = name;
      document.body.appendChild(a);
      a.click();
      a.remove();

      // Revoked late: revoking immediately can cancel a download the browser has not started.
      setTimeout(() => URL.revokeObjectURL(url), 60000);

      const seconds = Number(res.headers.get('X-Export-Seconds') || 0);
      $d('#cwx-msg').innerHTML =
        `<div class="ok"><b>${esc(name)}</b> — ${(blob.size / 1024 / 1024).toFixed(1)} MB,
         ${seconds.toFixed(1)}s. Where it came from is written inside the file.
         Consider placing a legal hold on the source so the original does not expire.</div>`;
      $d('#cwx-state').textContent = '';
    } catch {
      $d('#cwx-msg').innerHTML = '<div class="err">The export did not finish.</div>';
      $d('#cwx-state').textContent = '';
    } finally {
      refreshButton();
    }
  }

  /// `request` is either { id } for a whole clip or { camera, from, to, continuous } for a window.
  /// `label` is what the person is looking at, so the dialog can say it back to them.
  async function open(request, label, codec) {
    build();

    ask = request;
    plan = null;

    $d('#cwx-what').textContent = label || '';
    $d('#cwx-plan').innerHTML = '<p class="sub">Working out what that would contain…</p>';
    $d('#cwx-msg').innerHTML = '';
    $d('#cwx-state').textContent = '';
    $d('#cwx-gaprow').hidden = true;
    $d('#cwx-h264row').hidden = true;
    $d('#cwx-stamprow').hidden = true;
    $d('#cwx-trim').hidden = true;
    $d('#cwx-go').disabled = true;

    dialog.showModal();

    const res = await fetch('/api/export/plan', {
      method: 'POST',
      headers: { 'content-type': 'application/json' },
      body: JSON.stringify(request)
    });

    if (!res.ok) {
      const data = await res.json().catch(() => ({}));
      $d('#cwx-plan').innerHTML =
        `<div class="err">${esc((data.errors || ['Nothing to export there.']).join(' '))}</div>`;
      return;
    }

    plan = await res.json();
    plan.codec = codec;
    renderPlan();
  }

  window.OpenTrueView = window.OpenTrueView || {};
  window.OpenTrueView.exportFootage = open;
})();
