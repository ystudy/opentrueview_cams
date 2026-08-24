# Open True View

## The first real sound went through a camera on 2026-08-26, and the phone app sent it

**Found in the event log on 2026-08-27, and nobody here did it.** Nine `talked` entries, all
through OFFICE 1, between 15:40 and 16:44 on 2026-08-26:

```
  15:40:23  admin (token phone)  cam-17  1.8s of PCMA 8000 Hz through its speaker
  15:40:29  admin (token phone)  cam-17  1.0s
  15:40:32  admin (token phone)  cam-17  1.2s
  15:41:09  admin (token phone)  cam-17  1.7s
  15:41:13  admin (token phone)  cam-17  1.0s
  15:42:30  admin (token phone)  cam-17  1.2s
  15:45:59  admin (token phone)  cam-17  2.8s
  16:43:55  admin (token phone)  cam-17  3.4s
  16:44:08  admin (token phone)  cam-17  2.6s
```

**Three things this settles, all of which this file had open:**

- **The audible test happened.** Bursts of 1.0 to 3.4 seconds are somebody speaking, not a tone
  and not silence. "Every packet so far has been silence" was true for a day and is now history.
- **The phone app is real and it connected.** `admin (token phone)` is the **Bearer token**
  issued on 2026-08-25 at 13:54 - a cookie session logs as plain `admin`. So this did not come
  from the wall; it came from a client presenting the token, which is what the app does and what
  a browser cannot do on a WebSocket at all.
- **Talkback works against real hardware, end to end, with a real voice in it.** The whole path -
  pairing, token, WebSocket upgrade, PCM in, G.711 out, the camera's backchannel - carried actual
  speech into an occupied office and back out of a speaker.

**PCMA, not PCMU**, which is `Backchannel.Choose` doing its job: cam-17 offers both laws and the
chooser took A-law. The survey predicted exactly that.

**And the log is the only record that any of it happened**, which is the whole argument for the
`talked` entry. Talkback deliberately records no audio, so without those nine lines the afternoon
would be unreconstructable - and each one says so in its own note.

**And listening works too - confirmed by the site on 2026-08-27**, which is the only way it could
be: listening keeps nothing and is deliberately not logged, so the log cannot say and neither can
any check here. *"yes i listened to it on the phone and it worked."* So **both directions are now
proved on real hardware, from the real client**, and the sound feature has nothing unverified left
in it.

## The archive was slow, and the reason was not what anybody assumed

**Asked on 2026-08-27 to default the clips filter to the current day, because the page takes a
long time to load and a smaller set would load faster.** Measured first, and the proposal could
not have worked - for a reason worth writing down, because it is a good instinct defeated by an
arithmetic detail.

### The filter was already narrow, and narrowing it further changes nothing

`/clips.html` has defaulted to **the last seven days** since it was written, not to everything.
And the listing is capped at **200 clips**. This site records **1,203 clips a day**:

```
  clips today       1,203        the cap        200
  clips altogether  20,237       day folders    124
```

So the 200 the page shows are **already all from today** - proved by asking for the seven-day
default and reading the day headings back: **one heading, "Thu 27 Aug 2026"**, spanning 07:26 to
08:28. Setting the filter to today returns the identical two hundred cards. On a quiet site it
would help; on this one it cannot.

### Where the time actually goes: two hundred pictures that do not exist yet

```
  the index          0.34s for 200 clips          not the problem
  thumbnails cached  0 of the newest 200          this is the problem
  one thumbnail      230-280 ms, 4K H.264 clip    measured on five real clips
  whole archive      2,340 of 20,237 have one
```

**Every clip on the first screen needs an ffmpeg seek into a 4K file**, six at a time over
HTTP/1.1. The thumbnails were rendered on first view and cached beside the clip - which sounds
sufficient and is exactly backwards in practice: **the clips anybody opens the archive to look at
are the ones just recorded**, so the cache only ever helps somebody who comes back to an old day.
The busier the site, the slower the page, permanently.

### So the recorder draws it at close, and that reverses a documented decision

`ClipArchive`'s own note says rendering at record time *"would put an FFmpeg launch on the
recording path for every clip, and most clips are never looked at"*. **That was true when the only
place to do it was the frame loop.** `ClipRemux` now exists - a single background worker that
already runs one ffmpeg per closed clip, off the loop, precisely so post-close work cannot stall
the camera it just recorded. A thumbnail is one more short run on a worker already doing a longer
one.

**The premise changed, so the decision changed.** What it costs is ~250 ms per clip against a
recorder writing one every few seconds; what it buys is an archive whose first screen is always
warm.

**`ClipThumbnail` is the one implementation**, in the recorder, used by both the close path and
the archive's on-demand render - the same rule that makes `CameraHealth` and `CameraTuner` one
each. Two copies of *which frame* would drift silently, because **a thumbnail of the wrong moment
still looks like a thumbnail**.

### Verified by recording, and the moment proved rather than assumed

A real 150-second run on `cam-25` against a scratch footage root:

```
  08:37:23  clip: closed 192_168_20_25-20260827-083609.mp4 - 345 frames, 86.0s
  08:37:23  clip: indexed ... for playback (0.3s)
  08:37:23  clip: drew the thumbnail for ...
```

The file is a 320x180 mjpeg of 7,555 bytes - and **byte for byte identical to a frame rendered at
the trigger, and different from one rendered at frame zero**:

```
  what the recorder drew    e87f77c015f592d6
  rendered at the trigger   e87f77c015f592d6   <- match
  rendered at frame zero    595bd7ea36bfafbd
```

That distinction is the whole of it. Frame zero of every clip is a scene where nothing has
happened yet - that is what pre-roll is - so a fallback that quietly won would make every card in
the archive look identical, and nobody would read that as a fault. **987 checks**, up from 978,
including a trigger past the end of a short clip, a locale that would write `-ss 10,345`, and
`-ss` staying *before* `-i`.

**The backlog is deliberately not swept.** 17,897 existing clips have no thumbnail and will never
get one, because they age out on the 14-day clock and the archive only ever shows the newest 200 -
which, an hour after this is deployed, are all clips that drew their own.

### Deployed 2026-08-27 at 08:50, and the close path was watched doing it

`4fb7d01` -> `ed32c96`, ~6 seconds of not recording, at the site's instruction. The prediction in
the paragraph above stopped being arithmetic and was measured:

```
  clips closed since the restart      22
  of those, with a thumbnail          22     <- the close path, in production
  drawn                               0.5s after the clip closed
  the picture                         320x180 mjpeg, 9,217 bytes
  newest 200 clips span               08:01 to 08:53 - 52 minutes
```

**The last line is what makes "an hour" the right number** rather than a guess: this site cuts
about 230 clips an hour through a weekday morning, so the 200 the archive shows are all recorded
inside the previous hour - and an hour after the deploy every card on the first screen is a clip
that drew its own.

**One honest note about how it was checked.** The commit's own verification hashed the recorder's
thumbnail against a frame rendered at the trigger and got a byte-for-byte match, because both went
through the one `ClipThumbnail`. Reproducing that from a console with a hand-written `ffmpeg` does
**not** work and proves nothing - a different scaler and a different quality setting give
different bytes for the identical frame, so the mismatch is about the instrument rather than about
the picture. Comparing the drawn thumbnail against renders at the trigger and at frame zero put it
**39.6 dB from the first and 37.9 dB from the second**, which leans the right way and is **too
weak to rest on**: cam-27 is an office, and its pre-roll and its trigger look nearly alike. The
trigger-frame property is what the **987 checks** pin, and those passed against the staged build
before anything was stopped.

## Sound has controls now, and building them found the page asserting the opposite

**Built 2026-08-26, and it is the last item the previous session left: "No UI."** Both switches
were CLI and API only. They are on the settings page now - three rows per camera, Record it /
Listen live / Talk through it - and on the wall, as a listen toggle and a hold-to-talk button in
the expanded view, with the half-duplex rule the note asked for.

**Two commits, `982d905` and `b2dcbc4`, and undeployed.** Nothing is switched on either way on the
live site, so a deploy changes no behaviour until somebody ticks a box.

### The settings page had been telling this site the opposite of the truth

The camera card renders from the stored `audio` string, which is written by `config add` and
`config rescan` **and by nothing else** - so it is **null for every camera configured before that
field existed, which is thirteen of the fourteen here**. Null was rendered as a confident negative:

```
  This camera offers no audio track, so this would record silence.
```

**The survey found eleven of fourteen have a microphone.** So the page asserted the opposite about
ten cameras, on the one surface somebody would use to decide which cameras to switch listening on.
Absence is not an answer, and it now reads *"nobody has asked this camera - the stored answer is
absent, which is not the same as none."*

**Which is why the fix is a button and not a better sentence.** `/api/cameras/{id}/audio` runs the
same `CameraAudio.InspectAsync` the `audio` verb runs, so the console and the page cannot drift -
the rule that already makes `CameraHealth`, `CameraTuner` and `CameraProvision` one implementation
each. **On a click and never on load**: it is an ONVIF connection and a DESCRIBE per tier, and
doing that for fourteen cards as the page renders would be forty-odd calls against a fleet that is
also recording the property, to answer a question nobody had asked. The machine page's "Ask"
button follows the same restraint.

Driven against the real fleet, and it reproduces the survey exactly:

| | |
|---|---|
| `cam-22` | microphone **main only** - PCMU 8000 Hz, recvonly - speaker 1, backchannel yes, *"it can do both at once, which is what a doorbell is"* |
| `cam-21` | **no microphone on either tier**, speaker 1, backchannel yes, talkable - and deliberately **not** called a doorbell |

`cam-21` is the case the conjunction exists for: it can announce into a car park for ever and can
never answer anybody. Reporting it as talkable is true; reporting it as a doorbell would not be.

### And a bug that was already deployed, reachable for the first time

Switching listening off reported:

```
  Saved, but not yet in force: (something else) needs the recorder restarted.
```

Two faults in one line: **a restart advised for a key the recorder never reads**, and a
**placeholder leaking into the UI**. `SettingChanges.Between` compares each field explicitly and
then compares the whole record again to catch a field nobody named - and `ListenAudio` and
`TalkAudio` had been added to the first list and **not to the second**, so they were reported
twice, once correctly and once as `Unclassified`, which resolves to `NeedsRestart`. That is the
crying-wolf direction the whole table exists to avoid. It shipped in `c715784` and was
**unreachable until this commit**, because no surface could move those fields.

**The existing check could not have caught it**: it moves every field at once and looks for keys
that are *missing*, so a spurious extra is invisible to it. The new one moves **one** field and
asserts exactly one key comes back, swept over all twelve - so the next field added half-way fails
immediately. Deleting the normalisation again fails **exactly the two** and prints the junk.

**978 checks**, up from 966.

## The wall can listen and talk, and four faults came out of driving it

### The finding that inverts the plan: a browser can listen to the garage and not to the door

Listening in a browser works on **four** of this fleet's eleven microphones and **cannot work on
the other seven**. The four Reolinks send AAC, which MediaSource decodes; the rest send G.711,
which no browser decodes at all - `ulaw` and `alaw` are named honestly in the codec string, so
`addSourceBuffer` throws. Measured both ways against the real cameras:

| | |
|---|---|
| `cam-20` AAC | **listening - 72,704 bytes of audio actually decoded over 8s**, timeline 8.01s against 8.01s of wall clock, zero dropped frames |
| `cam-17` PCMU | **refused, and the picture is untouched** - 34s and still advancing - with the reason on screen and remembered for a day under `cam-17|audio` |

**The four that work are the four nobody wants to listen to** - GARAGE DOOR 1, SIDE PARKING and
the two garage bays - while OFFICE 1, FRONT ENTRY, DRIVE ENTRY and GARAGE 2 are all G.711. That is
not a fault to fix here; it is *why this lands in the native app first*, which this file already
said. It is written down so nobody reads the listen toggle as finished.

### Four things driving it found, and not one is visible in the diff

**1. The controls appeared for an operator and vanished for an administrator.** `/api/settings`
answers with a reduced payload for a viewer and a full one above that, and the two spelled this
fact differently - `listen` in one, `listenAudio` in the other. The wall reads whichever it is
given. `listen` is the name [`PHONE-APP-BRIEF.md`](PHONE-APP-BRIEF.md) pins for an app built
outside this repository, so it is the spelling that cannot move; the full payload carries it too
now. **Only driving both roles shows it.**

**2. A viewer could not expand any camera.** `session.js` **removes** a control the role may not
use rather than hiding it, so `$('#zoomTalk')` is null for a viewer and `openZoom` threw on it
before it reached `showModal`. Every tile, dead, for the one role that only looks. This file
already records the identical fault on the clip player's hold button - *"anything touching one of
those controls has to tolerate its absence"* - and it happened again in the same shape on a
different page.

**3. Listening costs a whole extra session, and `cam-17` has none to give.** A stream carrying
audio produces a different init segment and cannot share the tile's fan-out, so asking to listen
opens a **second** RTSP session. On `cam-17` - two from Blue Iris, one from the recorder - the
socket opened, PLAY succeeded, and **no frame ever arrived: no error, no close, nothing, for
ever.** Proved it was the camera and not the code by pulling the same substream with audio from
the CLI (498 PCMU packets, clean) and then again from the web app with the wall closed (ready in
**546 ms**).

So **the tile gives its session up while the dialog is listening** - it is behind a modal and
nobody is looking at it - which keeps the wall at one session per camera exactly as it was before
listening existed. And a camera that answers by saying nothing is no longer left saying nothing:
nine seconds without a ready frame reports that the camera may have no session left.

**4. An audio refusal cost the picture.** Tearing the refused session down ends in `video.load()`
on an element with no `src`, which **queues an error event**; re-attaching in the next task
installed a fresh `video.onerror` in time to catch it, so the new session reported *"the browser
could not decode this stream"* about the old one's teardown and the view fell all the way back to
the still. A quarter of a second lets that event land on the null handler teardown left behind.
**The delay is load-bearing and the comment says so**, because it is exactly the kind of line
somebody later "optimises" to zero.

Plus one of my own: the follow-up session's ready frame **wiped the very sentence explaining why
the sound had gone**. A ready frame for a stream nobody asked to listen to has nothing to say about
sound, and must not clear what does.

### What is verified, and the one thing that is not

Listening is driven end to end on both outcomes, against the real fleet, **as admin, operator and
viewer**: the tile yields and is given back, stopping re-mutes, a refusal is remembered and
short-circuits the next press, and **14 tiles still draw with 14 on video**.

Talking is verified as far as this host allows - the button is drawn only where the switch is on,
**removed entirely for a viewer**, and a camera that is not switched on comes back with the
server's own wording naming the exact command, `fatal`, **before any camera is contacted**.

**It is NOT verified with a real microphone: this host has no audio input at all.** So
`getUserMedia`'s refusal path is real (*"no microphone available"*, no socket opened) and the
capture path - the AudioContext at the camera's rate, the float-to-short conversion, the packets
themselves - **has never carried a sample**. The server side of that path was driven against
`cam-17` when talkback was built, at 300 packets over exactly 6.0s. Same honest gap as the pairing
QR that jsQR decodes and no phone has scanned.

**The granted interleaved channels are logged for a listening session now**, because chasing fault
3 meant guessing at them and one line would have settled it in a second.

### Two smaller things worth knowing

**A published app serves `wwwroot` from its static-asset manifest**, so replacing a page in the
install by hand does **nothing at all** - the old bytes keep being served. Publish. Found by
swapping a file into a running scratch app and watching it serve the previous version.

**`closeZoom(); openZoom(...)` in one task still races the dialog's queued `close` event**, exactly
as this file records. It cost a confusing test result until the gap was put back.

## Deployed twice on 2026-08-26, and everything here is live

**The deploy that had been cancelled twice went in at ~12:26**, installing the four audio commits
(`726cc5e` -> `c715784`). **The controls went in at 14:21 the same day at the site's instruction**
(`c715784` -> `3edb980`, four commits), for **about six seconds of not recording**. So nothing is
undeployed. Verified by looking rather than by the script's summary:

```
  install     C:\Program Files\OpenTrueView, both DLLs stamped 3edb980, not dirty
  recorder    pid 7744, started 14:21:49, reporting 3edb980 in its own heartbeat,
              14/14 armed and detecting, LiveTunables true
  web app     serving 127.0.0.1:5087 and the API-only 0.0.0.0:5444, both from the boot
              entries - so the exposure survived the deploy, and the `web-started` entry
              at 14:21:49 records both bindings
  the pages   the three audio rows and the wall's listen toggle are in the INSTALLED wwwroot,
              which is worth checking rather than assuming: a published app serves its pages
              from a static-asset manifest
  exposed     5444 still answers /api/clips, /settings.html and /login.html with 401 and
              zero bytes - unchanged by the deploy
  certificate 6F:9C:96:77:...:59:2E - unchanged
  rollback    C:\Program Files\OpenTrueView.previous holds c715784
  footage     a clip opened 7s after the restart and was still growing a minute later
  switched on NOTHING - no listenAudio or talkAudio key exists in the live config,
              and the live event log holds no `talked` entry
```

**So the controls are on the live site and every one of them is inert until somebody ticks a
box.** That is the whole point of the per-camera default: a deploy of a feature that emits should
change no behaviour by arriving.

### What is left

- ~~**Deploy `81cfda6`** - the thumbnail-at-close commit.~~ **Done 2026-08-27 at 08:50 at the
  site's instruction**, `4fb7d01` -> `ed32c96`, ~6 seconds of not recording. **Every one of the
  first 22 clips to close after it drew its own picture**, 0.5s after closing. **Nothing is
  undeployed.** See "Deployed 2026-08-27 at 08:50" above.
- **A decision offered and not taken: the clips filter's default.** The site asked for it to open
  on the current day. It was **deliberately not done**, because measuring showed it would narrow
  what is shown for no speed gain at all - the seven-day default already returns nothing but
  today, on a site recording 1,203 clips a day against a 200 cap. If it is wanted as a
  *behaviour* rather than as a performance fix - start narrow, widen by hand - it is two lines in
  `clips.html`, where `#from` and `#to` are seeded. Ask; do not assume either way.
- ~~**The audible test.**~~ **Done, by the site, on 2026-08-26 - and not from here.** See "The
  first real sound" below: nine talkback sessions through OFFICE 1, 1.0s to 3.4s each, every one
  of them authenticated by the phone token rather than a browser cookie. So the app is real, it
  connected, and sound has come out of a camera on this property.
- **A real microphone through the WALL's talk button.** The phone app's capture path is proved -
  nine sessions of real speech - but the browser one in `index.html` is not, because this host has
  no audio input at all. Any machine with a microphone settles it in one press. Note it also needs
  HTTPS or localhost: `getUserMedia` is refused outright off a secure context.
- **[`PHONE-APP-BRIEF.md`](PHONE-APP-BRIEF.md) §8a** carries the whole wire contract for both
  directions and is the thing to hand whoever builds the app. It pins `listen` as the per-camera
  capability field; §8a is worth a line saying `talk` is there too now.

## Sound goes both ways, and five of these cameras have a speaker

**Built 2026-08-25, from the site asking whether the phone app can get sound from the server
and send voice to it.** The answer was no on both counts and is now yes on both, in four code
commits - `fd1f198` the survey, `37e0f2c` listening, `b726a60` talking, `c715784` the intercom
reporting. **Deployed 2026-08-26** - see above.

**Half of it was a fact nobody had, so that was measured before a line was written.** This project
could record a camera's microphone from the day audio was built, and the fleet's inbound tracks
were surveyed on the wire in August - but *the other direction had never been put to a camera at
all*, and "these cameras probably have no speaker" is the shape of assumption this fleet has
punished four times over. A talkback feature written against it would have been a week of work
aimed at hardware that may not exist.

```
  audio [camera] [--sdp]     what each camera will send us, and what it will accept from us
```

```
  camera    name              microphone                          speaker   talk back
  cam-17    OFFICE 1          PCMU 8000 Hz [substream+main]       1         YES
  cam-21    PARKING 1         none                                1         YES
  cam-22    GARAGE 2          PCMU 8000 Hz, recvonly [main]       1         YES
  cam-23    PARKING 2         PCMU 16000 Hz [substream+main]      ?         maybe
  cam-24    DRIVE ENTRY       PCMA 8000 Hz [substream+main]       1         YES
  cam-26    FRONT ENTRY       PCMA 8000 Hz [sub], PCMU 8000 [main] 1        YES
  cam-27 cam-45 cam-29 cam-30 cam-20 cam-25 cam-31 cam-32          -        no
```

**Eleven of fourteen have a microphone**, all in formats this can already record - seven G.711,
four AAC. **Five can be talked through.** `cam-23` is the interesting one: it offers a backchannel
over RTSP and its ONVIF *denies having an audio output*, so it reads **maybe** rather than no.

### Four of them are a doorbell, which is a third answer and not either half

The site's observation - *doorbell cameras use this listen and talk back* - is the pattern that
needed proving, because it is the two halves **at once on one camera** and they had only ever been
driven separately. `CanIntercom` is the conjunction, and this fleet is why it has to be one:
**`cam-21` PARKING 1 has a speaker, a backchannel and no microphone at all**, so it can announce
into a car park for ever and can never answer anybody. Reporting it as talkback-capable is true;
reporting it as a doorbell would not be.

```
  can listen    11 of 14 offer a microphone
  can talk      5 - 5 have a speaker AND 6 offer a backchannel, and it takes both
  can do both   4 could be an intercom:
                cam-17 OFFICE 1, cam-22 GARAGE 2, cam-24 DRIVE ENTRY, cam-26 FRONT ENTRY
```

**Four of the five talkable cameras are arrival points**, which is not a coincidence - whoever
specified this fleet put the speaker-capable units where people turn up.

**Driven on FRONT ENTRY, both directions at once**: 704x480 HEVC + `pcm_alaw` in one stream, zero
decode errors, **mean -23.4 dB** of real entrance sound, while 400 talk packets went the other way
for 8.0s. It costs that camera **two session slots** - measured 3 -> 4 listening -> 5 with both -
held only while somebody is at the door.

**And the doorbell case is the argument FOR three separate switches rather than against.** A
doorbell wants listening and talking together and wants recording **not at all**: the point is
answering the door, not keeping a fortnight of audio of everyone who knocked. That arrangement is
the commonest of the three, and one combined switch would make it impossible to express.

**What is missing to make it a doorbell rather than an intercom is the ring.** An intercom is
something somebody opens; a doorbell is something that *calls* them. The detection exists - cam-26
fires its own detector and the object tier can say "person" - and **nothing pushes a notification
anywhere**. That is the phone app plus a push path, and it is the real gap between what is built
and a doorbell.

### Two questions, asked separately, and both have to be yes

An ONVIF audio output says the camera has something to play sound through; an RTSP backchannel says
it will accept sound over the protocol we already speak. **A camera can have either without the
other** - cam-23 is exactly that today - and reporting the conjunction from one half is how a
feature gets built against hardware that cannot run it.

**Nothing is inferred from an absence.** The backchannel is asked for with a `Require` header
precisely because RFC 2326 obliges a server that does not understand one to answer **551** rather
than ignoring it - so "no backchannel" arrives as a status code instead of a silence somebody has
to interpret. And the plain DESCRIBE is taken first and diffed against the second, so *"the
backchannel is the section that appeared"* needs no opinion about which SDP direction attribute
ONVIF chose. **Every camera here marks it `sendonly`**, which reads like the opposite of what it
means, because SDP directions are written from the point of view of whoever composed the SDP.

A camera that refuses the ONVIF question is reported as refusing it, **in its own words**, rather
than as having no speaker.

### And it found a real parser bug: a backchannel offers a menu, not a format

**cam-24 lists thirty-one payload types** - L16, PCMA, PCMU, G.726 and AAC at five rates each - and
expects the client to pick one. `Sdp` kept only the last rtpmap it saw, and **the last five entries
on that camera are `a=rtpmap:122 /0`** padding with no encoding name and no rate. So the survey
reported cam-24 as offering `""` at **0 Hz**, which reads exactly like a camera with a broken
backchannel rather than like a reader that stopped one line too late - and would have sent somebody
to look at the camera.

`SdpMedia.Formats` is the fix: every payload type the `m=` line offers, in the order it offers them,
which RFC 4566 makes the camera's preference order. `Codec`/`ClockRate`/`PayloadType` are now the
**first usable** entry rather than the last one seen - the same answer as before for every section
offering one format, and a correct one instead of junk for a menu.

**A payload type declared with no rtpmap now falls back to the RFC 3551 static table.** That does
*not* weaken the rule four lines above it, which says a camera's own rtpmap beats the table when
the two disagree - cam-23 declares PT 0 at 16000 where the standard says 8000, and it still wins.
The table is consulted only for a type the camera declared and then said nothing else about.

## Listening: `?audio=true`, and it is not the same switch as recording

`LiveStream` took the video media section out of the SDP and dropped the rest, so a phone watching
a camera got silence whatever the config said. It carries the microphone as a **second track in the
same fragmented MP4** now, on request.

Everything the muxing needed already existed and had only ever been used by the recorder:
`Fmp4Writer` has written two tracks since audio was built, `RtspClient.SetupAsync` already takes a
channel and locks SSRC per channel, and `AudioDepacketiser` already handles all three formats. The
audio track is set up **after** video on channel 2, in the same order and with the same
construction as `ClipRecorder` - a second way of doing this is a second thing to get subtly wrong
on a track whose failure sounds like noise rather than looking like a broken picture.

### `listenAudio` is its own key, and that is the decision

Per camera, off by default, no site default - the same rules as `recordAudio` and **deliberately
not the same key**. They are different exposures and the difference runs the way that matters:
recording **keeps** what the microphone heard, on a fourteen-day clock, in a file somebody can be
made to hand over; listening plays it once and keeps nothing. In a two-party-consent state those
are not the same act, and **a site may be permitted the second and not the first** - so gating
listening on recording would force a site that wants to listen into the *worse* legal position in
order to do it. One switch would have been simpler in the wrong direction.

The recorder never reads it, so it is `NotTheRecorder` and no restart applies it - deliberately
apart from `recordAudio`, which does need one.

**Its own session, keyed like `main` is.** A stream with audio and one without produce different
init segments and cannot share a fan-out. Affordable because listening is inherently the
one-camera case: it costs one more RTSP session *while somebody is actually listening*, and the
five-second linger takes it away.

**Three answers, not two.** `Listening` is an enum because *"did not ask"* and *"asked and this
camera is not switched on"* are different answers and a caller can act on only one of them. The
ready frame reports what the stream **actually contains** and says why when it contains no sound -
naming the tier, because "no microphone" and "ask the other stream" are different problems and
cam-22 is exactly that camera.

**G.711 is named honestly in the codec string.** `ulaw` and `alaw` are the real MP4 sample entry
types and no browser MSE decodes either, so a page appending one will have `addSourceBuffer` throw.
That is correct: the alternative is naming something the file is not, which turns a clean refusal
at the door into a decoder failure halfway through. It is why this lands for the native app first.

### Verified by decoding, against the real fleet

| | |
|---|---|
| cam-17 substream | `avc1.64001E,ulaw` - h264 768x360 + pcm_mulaw 8000 mono, **zero decode errors**, and **real sound: mean -29.7 dB, peak -1.0 dB** |
| sync | audio 19.759s against video 19.700s over 20s, and the audio track starts at **0.079s** rather than at zero - `StartAudioAt` refusing to pretend they began together |
| cam-22 main | `hvc1.1.6.L153,ulaw` - **4K HEVC + G.711 in one stream**, zero errors, mean -27.2 dB |
| not opted in | *"listening is not switched on for this camera"* |
| no mic on that tier | *"this camera offers no audio on its substream"* |
| not asking | byte-identical to the old behaviour |

## Talking: the first thing in this product that emits

```
  /api/cameras/{id}/talk      operator, WebSocket, 16-bit PCM in
```

**Everything else here reads.** This writes into a room, and every decision follows from that:
**operator** not viewer, because the line is between observing a place and acting on it; **off per
camera** (`talkAudio`), because a site default is a way to arm a voice on fourteen cameras with one
edit; **one talker per camera, refused not queued**, because two RTP streams into one decoder is
noise; and **written to the event log**.

**The log entry is the only evidence it ever happened.** A hold leaves a marker, an export leaves a
file, a config change leaves the config - talkback deliberately records nothing, so without
`talked` the act is unreconstructable *by construction*. Written when the talking **ends** and only
when a packet actually reached the camera, and it reports how much **audio** went in rather than
how long the socket was held. That was wrong first time and the log said 8.0s for 6.0s of speech.

**PCM in, not G.711.** Which law a camera takes varies - cam-17 offers both, cam-23 wants µ-law at
**16 kHz** - so a client that encoded would have to know each camera's menu and would be wrong the
first time a camera was replaced. The rate is **named** in the ready frame for the same reason.

**G.711 is chosen, never the camera's first preference.** cam-24 leads with **L16 at 8 kHz** -
uncompressed, 128 kbit/s up from a phone - and cam-26 leads with **AAC**, which would need an
encoder this path has never had and would put a patent-encumbered codec on the sending side.

### The bug the fixture caught, which is the one worth reading

The G.711 encoder was written in `short`, and **`-(-32768)` does not fit in a short**: it is
-32768 again. The magnitude stays negative, every field after is read out of a still-signed
number, and the sample decodes to **full scale of the wrong sign** - a 65535-count error and an
audible click that reads as a bad microphone rather than as a bad encoder. **It survives any
fixture that never happens to contain the rail.**

Found by putting the rails in the fixture on purpose and comparing against FFmpeg: **SNR 34.87 dB
before, 38.49 dB after, against FFmpeg's own 38.52 dB** with an identical worst-case sample error.

**Conformance settled against an independent encoder**, the same move as settling the QR encoder
with jsQR: ours and FFmpeg's differ on 1.4% of µ-law bytes and **never by more than one code** -
the known symmetric-versus-asymmetric rounding split, inaudible - and agree exactly on ten of
eleven spot values including both rails. The spot values are pinned; the byte-for-byte comparison
is recorded here rather than in the self-test, which must run where there is no FFmpeg.

### Driven against a real camera, and it worked first time

| | |
|---|---|
| cam-17 | negotiated **PCMA 8000 Hz on channel 6** - the camera granted a different pair than was asked for, which the granted-channel handling caught. Writing to the requested pair is talking into a channel nothing listens on |
| pacing | 300 packets over exactly **6.0s** - 50/sec, 20 ms each, and the camera held the session open throughout |
| a second talker | *"Somebody else is already talking through this camera."* |
| switched off | refused, naming the exact command to switch it on |
| no backchannel | refused, `fatal`, so a client does not retry a camera that never can |
| a viewer token | **403** at the upgrade |

### The honest gap that closed: the first real sound went through on 2026-08-26

**Superseded - see "The first real sound" near the top of this file.** The site talked through
OFFICE 1 nine times on the afternoon of 2026-08-26, from the phone app. What follows is the state
before that, and it is why the gap was worth naming.

**No audible sound had been sent through a camera on this site.** The software path is proved end
to end - negotiation, encoding, pacing, the camera accepting it - but sending a tone puts a real
noise into a real occupied office, and that is the site's call rather than a build's. It is the
same shape as the pairing QR that jsQR decodes and no phone camera has ever scanned.

**cam-17 has a microphone in the same room as its speaker**, so talking a tone into it while
listening on it is a complete end-to-end proof, available in one command whenever the site wants
it.

**963 self-test checks**, up from 943. Broken on purpose to prove they hold: reintroducing the
`short` fails **exactly** the rail check and the clip-point check beside it and prints the
wrong-sign value; making the SDP padding filter accept everything fails **exactly** the menu check
and names the junk entry.

**Nothing on the live installation was touched.** Scratch site throughout, the live recorder
(pid 18612) at 14/14 armed and detecting, `opentrueview.json` unchanged and holding neither new
key, and the live event log holding no `talked` entry. The scratch web app was killed by matching
its executable path, so the SYSTEM-owned live one was never a candidate.

## The product

Self-hosted NVR and web viewer for the property-management cameras. Started 2026-08-18 as
**CamWatch**, renamed 2026-08-22. Information site: **opentrueview.com** (not stood up yet).

Two deliverables:

1. **Recorder** — watches each camera's substream for motion and records **motion-triggered
   main-stream clips, with audio where a site opts in**, as fragmented MP4. The substream is
   watched and thrown away; keeping it is a per-camera switch that is off by default.
2. **Web viewer** — ASP.NET Core. Live wall of all cameras on substreams, click-to-expand
   to main stream, plus a browsable clip archive.

## The rename to Open True View, done on both halves 2026-08-22

**CamWatch became Open True View, and this site was migrated onto it the same evening. Nothing
here is outstanding.** Kept at the top because the *one string that must never be renamed* is
below, and because a fresh session will otherwise wonder why several paths still say CamWatch.

The migration ran at **17:07** and cost about **90 seconds of not recording**. Verified afterwards
by looking rather than by reading the script's own summary:

```
  recorder            pid 16908, 14/14 armed, 14/14 DETECTING
  web app             serving, setupAvailable false - it read the accounts, not an empty store
  certificate         6F:9C:96:77:...:59:2E - unchanged, so nobody re-trusts anything
  footage             14 camera folders, 4,589 clips, 2,032 continuous segments
  sidecars lost       ZERO - the clean stop closed and indexed every open clip
  fleet               14/14 reachable and consistent
  old paths           C:\Program Files\CamWatch, C:\ProgramData\CamWatch, V:\CamWatch all gone
```

**`Detecting` is the line worth reading.** The build that was running until 17:07 predated the
FFmpeg fix and could not report that field at all, which is why this file said the live heartbeat
did not carry it. It does now, and all fourteen cameras - including the six pixel-only ones that
went blind for six hours earlier the same day - report `detecting: true`. That is the first time
this site has been able to *say* the thing the outage below cost it.

**The clean stop is worth believing rather than assuming.** Three clips had no sidecar immediately
afterwards and none of them was a loss: they were opened by the *new* recorder at 17:07-17:08 and
were still being written. An in-progress clip has no sidecar by design. The eleven historical ones
this file already records are still eleven.

### Where things are now

```
  C:\Program Files\OpenTrueView    the install, both processes, SYSTEM
  C:\ProgramData\OpenTrueView      opentrueview.json and its five backups, users.json,
                                   web-cert.pfx, events.jsonl, clocks.jsonl, decode.json
  V:\OpenTrueView                  the footage
  "OpenTrueView recorder"          scheduled task, SYSTEM, start-up trigger
  "OpenTrueView web"               scheduled task, SYSTEM, start-up trigger
```

**The boot triggers have not fired yet.** `schtasks /run` proved both entries exist and start
working processes, and the event log carries both `autostart-changed` entries - but *at boot,
as SYSTEM, with nobody logged in* is only ever settled by rebooting, exactly as it was the first
time. Everything else about them is measured.

**`autostart` will say `CANNOT TELL` from an ordinary console**, for both entries, because they
were created elevated and a standard token cannot query them. That is correct and is not a fault.
**Do not read "access denied" as "not installed."**

### Four things deliberately kept the old name

Renaming any of them would either falsify history or break something outside this product. This
table exists so nobody "finishes the rename" later.

| | |
|---|---|
| **`Secret.DpapiEntropy`** | **key material, not a name - see the next section. Self-test check 567 pins it** |
| `C:\CamWatch-AI` | the site's own Python, ONNX runtime and model. Outside the product, chosen by the site, and **named by absolute path in the live config's detector command** - renaming the directory without editing that command switches the object tier off silently. Verified still working after the migration |
| `C:\CamWatch` | an intermediate install directory from 2026-08-22, deleted the same day. It is in git history under that name and was never called anything else |
| the repo folder | `C:\Users\Camera\Desktop\CODE\CamWatch`. Renaming it changes the key this project's Claude Code memory and session history are filed under - a real cost for a cosmetic gain |

**The WSL install was not migrated either** - it is still `/opt/camwatch`, `/etc/camwatch` and the
`camwatch` service user, while `deploy/systemd/` and the Linux paths in this file describe
`/opt/opentrueview`. Nothing depends on it, and it is a `mv` and four unit files whenever somebody
wants it. Read the Linux paths here as the target rather than as the state.

### The script, if this is ever done again

[`deploy/migrate-to-opentrueview.ps1`](deploy/migrate-to-opentrueview.ps1) is kept rather than
deleted, because any other CamWatch install faces the same move and because it documents the
ordering. **PowerShell's execution policy blocks it by default on a client SKU** - `LocalMachine`
is `Undefined`, which means `Restricted` - so it needs a per-process bypass rather than a change
to the machine's policy:

```
    (elevated)
    powershell.exe -NoProfile -ExecutionPolicy Bypass ^
      -File "...\deploy\migrate-to-opentrueview.ps1" ^
      -Staging "...\OpenTrueView-staging" [-Apply]
```

Five things in it are deliberate and are the reasons it worked first time:

- **Everything checkable is checked before the recorder stops**, so a site that cannot be migrated
  never stops recording in order to find that out.
- **The recorder is stopped with a stop file, never killed.** It took 2 seconds.
- **It copies a staged build that has already been self-tested** rather than publishing inside the
  elevated step - so the one hard-to-undo step introduces no build nobody has looked at.
- **The footage move is a same-volume rename**, so ~99 GB and every sidecar, thumbnail and
  legal-hold marker moved instantly and no clip id changed.
- **It verifies with `Detecting`, not `Watching`**, and only removes the old install once every
  check has passed - so a failure leaves the way back in place.

### The one string in this codebase that must never be renamed

**`Secret.DpapiEntropy` says `CamWatch/camera-credential/v1` and must keep saying it. It is not a
name, it is key material.**

DPAPI's optional entropy is mixed into the encryption key, so every camera password ever stored by
any installed site was sealed with that exact string. The rename sweep rewrote it, and the
consequence would have been permanent: ten credentials that no longer open, with no way back short
of somebody retyping every one.

What it would have looked like is the reason it is at the top of this file. The recorder starts,
skips all fourteen cameras for *"password unreadable"*, prints *"Nothing left to record"* into a
scheduled task's standard error, exits 1, and writes no heartbeat. Task Scheduler calls the entry
healthy. The light in the menu bar is grey, which is what a site that chose not to record looks
like. **An install indistinguishable from no install** — the third time this project has met that
exact shape, after the boot entry and the six blind cameras.

It was caught by running `config check` against a *copy of the live config* rather than against a
fixture, which is the only thing that could have caught it:

```
  before    password  FAIL  could not decrypt (The data is invalid.)   x10
  after     password  ok    (DPAPI, this machine)                      x10
            password  ok    (empty, stored in the clear)               x4
```

**The round-trip test could not see it, and that is the lesson worth carrying.** It encrypts and
decrypts with whatever the current value is, so it passes just as happily with the wrong one. *A
property that is only true against data written by an earlier build is invisible to any test that
writes its own fixture.* So check 567 is a **literal pin** rather than a behaviour — a tripwire
against a class of edit, not a test of logic — and re-running the sweep makes it fail.

Four lines below it in `Secret.cs`, the description passed to `CryptProtectData` is the exact
opposite: stored beside the blob, never mixed into the key, free to move with the name. **Two
literals, four lines apart, and only one of them may ever change.** Both now say so.

### What else was audited for the same shape, and what it found

One instance means the sweep was capable of it, so everything a rename could have quietly turned
into key material or a persisted identifier was checked rather than assumed:

| | |
|---|---|
| `Secret` DPAPI entropy | **key material** — reverted, and pinned by the self-test |
| the `CryptProtectData` description | informational only — renamed, harmless |
| the certificate subject (`O=`) | **safe**: `Ensure` remakes on expiry, renewal or a missing SAN and **never compares the subject**, so the live fingerprint survives the migration. It is `6F:9C:96:77:…:59:2E` before and must be after |
| the auth cookie name | `camwatch` → `opentrueview`, so the one account signs out once. Correct for a rename, and recoverable in a click |
| PBKDF2 | per-user random salt, no literal involved |
| clip ids, holds, sidecars | relative to the footage root, so a root rename moves them intact |

### How the name is spelled, and why it is two ways

| | | |
|---|---|---|
| **Open True View** | the name, presented to a person | page titles, the nav mark, the sign-in eyebrow, the CLI banner, UI prose |
| **OpenTrueView** | the name as a token | namespaces, `OpenTrueView.Probe.exe`, `opentrueview.json`, `OPENTRUEVIEW_CONFIG`, the `otv-` CSS prefix |

That line is why *"OpenTrueView.Web refuses to start"* still reads correctly: it names a program,
and sits beside a filename spelled the same way.

**The rename was verified by conservation rather than by eye**, which is the only honest way to
check something this wide — every token counted before and after, old count to zero and new count
identical. It found the one spelling that matched none of the obvious patterns:
**`camWatchShareOfHost`**, mixed case, the wire name of a field `Program.cs` writes and
`machine.html` reads. A case-sensitive sweep left it untouched on *both* sides, which is why it
kept working and why nothing would have complained. Both ends moved together; had one moved alone
the machine panel would have read `undefined%` and still rendered.

## A phone pairs by one scan: the QR pairing surface

**Built 2026-08-25, and it is the first of the three things this repository owes the phone app**
- the pairing surface, ahead of per-address rate limiting and the API-only exposed mode. A ninth
settings tab, **Pairing**, puts the whole handshake into one QR code: the address
(`mpms.aptcams.com` by preference - the DDNS name exists precisely so a pairing survives the ISP
moving the address), the port the router forwards, an API token, and **the certificate
fingerprint, which is the half that makes the pairing safe** - nothing vouches for a self-signed
certificate, so the app must refuse any connection whose certificate does not hash to exactly
what it scanned.

**The payload is a wire contract, version 1, pinned byte for byte** - the app is built outside
this repository, so `Pairing.PayloadFor` is what the two ends agree on:

```
  {"otv":1,"host":"mpms.aptcams.com","port":5443,"fp":"<64 hex, no colons>","token":"otv_..."}
```

The fingerprint travels without its colons - 64 characters instead of 95, which is a whole QR
version - and every other surface still shows the colon form beside it.

### The QR encoder is written here, and how it was verified is the honest part

`QrCode.cs`: byte mode, error-correction level M, versions 1-40, mask selection by the standard's
own penalty rules, rendered as SVG - **zero NuGet, the same line SOAP, RTSP, SNTP, STUN and DPAPI
held**. It rests on two hand-typed tables (total codewords per version, and the level-M block
structure), and a mistyped entry in either produces a symbol no scanner reads, silently. So:

- **The tables are pinned against each other**: every version's blocks must sum to its total
  codewords, and the placement routine must find exactly the module count those codewords need -
  geometry checking arithmetic, on all forty versions, since both are hand-typed.
- **Every symbol is decoded back** through `ReadBack`, which refuses any block whose Reed-Solomon
  syndromes are not zero. Honestly stated in the code: ReadBack shares the encoder's traversal,
  so it proves self-consistency, not conformance.
- **Conformance was settled with an independent decoder** - jsQR in a browser, the house rule
  about codec questions applied to a barcode: version 1, the version-9 pairing shape and a
  version-23 multi-block symbol all decoded **byte for byte**, and then so did the QR the running
  scratch server actually produced, 177 characters exact.

**900 self-test checks, up from 882.**

### The rules in the endpoints, each of which fails silently if got wrong

- **One implementation of issuing a token.** `/api/pair` goes through the same
  `Sessions.IssueToken` as `/api/tokens` - same refusals, same `token-issued` log entry - because
  two spellings of one act is the drift this file records a dozen times. Extracted, not copied.
- **The address and the certificate are checked *before* the token is spent**, so a refused
  pairing leaves nothing behind to revoke. Driven: a host with a scheme, a duplicate label and a
  ghost account all refused with the right status, and the token list afterwards held only the
  real pairings.
- **The QR exists only after the button.** The GET is passive prefills; a code minted on page
  load would put a fresh credential into the account every time somebody looked at the tab.
- **The certificate is read off the store and never made or renewed here.** A pairing panel that
  changed the fingerprint underneath a phone that had already pinned it would be the
  fingerprint-instability fault arriving through the newest surface. No certificate at all is a
  refusal with the remedy, not a QR missing its fingerprint.
- **The panel prices renewal**: replacing or renewing the certificate changes the fingerprint,
  and **every paired phone must then be paired again** - said next to the fingerprint, with the
  expiry date, and louder when renewal is within thirty days.
- **The QR is black on white whatever the theme**, deliberately: it is the one picture on the
  site that exists to be read by a camera, and the quiet zone and contrast are the standard's,
  not a styling choice.

### Verified end to end against a scratch site

| | |
|---|---|
| the token inside the QR | **live**: `/api/session` over Bearer reports **operator** - the cap, not the account's admin, which is the principal-role rule doing its job - 403 above the cap, 200 within it, 401 for garbage |
| the pinned fingerprint | **equals the one on the wire**: the scratch app served HTTPS and the SHA-256 read off the live socket is character-for-character the one the QR pins |
| the served QR itself | decoded by jsQR to the exact payload, token included |
| `#pairing` | opens exactly that panel; **14 camera cards** still render - the documented tripwire |
| prefills | account, label `phone`, cap `operator` (what the planned app needs; the hint says viewer is enough for watching), `mpms.aptcams.com`, and the HTTPS binding's own port when there is one (5599 measured), 5443 otherwise |
| no certificate | GET omits it and the panel warns; POST refuses naming `cert --new` |
| plain-HTTP loopback | pairing still works and the panel says why a phone cannot connect yet |
| both pairings | in the event log as `token-issued`, attributed to the signed-in admin |
| console | no errors beyond the refusals deliberately provoked |

**What driving it found**: the 95-character fingerprint in a `<code>` forced the page to scroll
sideways - the one thing this page's own rules forbid - fixed with `word-break` on the long
values; and the "scan it now" sentence appeared twice, once from the page and once from the
server, so the server's line stopped saying it. **One thing found and deliberately not chased**:
at the 375px check the page scrolls sideways by 19px - measured identical on **all nine tabs**,
including ones this session never touched, so it is pre-existing page chrome rather than this
panel, and it is recorded here rather than half-fixed in passing.

**The honest gap: no physical phone has scanned it yet.** jsQR is a real, independent decoder
and it decodes the served QR exactly - but the site's first scan with an actual phone camera is
the last inch, and it happens when the site opens the tab.

**Nothing on the live installation was touched.** Every verification ran against a scratch site
through `OPENTRUEVIEW_CONFIG` with its own account store, certificate and footage root; the live
recorder (pid 4816) ran at **14/14 armed and detecting** throughout, and the live
`users.json` and `opentrueview.json` are unchanged. The `-o` build's missing-wwwroot refusal
fired once more and named both paths, exactly as documented.

## A boot entry can carry its binding, so an exposed port survives a reboot

**Built 2026-08-25, from the site asking what port to open for phone-app testing** - and the
honest answer was that the port was the easy half. The web app was `127.0.0.1:5087` only, the
boot entry runs with **empty arguments** (so it always takes that default), and there was no way
to pass a binding through `autostart` at all. An exposed API port therefore lived in whatever
console somebody left open, and died with it.

```
  autostart --web --install [--urls <url[;url]>] [--api-urls <url[;url]>]
```

**The refusals are the point of the feature, not the arguments.** A boot entry is created once
and runs unattended for ever, so a binding the app would refuse at start-up is a task that fails
at **every** boot, on a site that looks exactly like one where nothing was installed - the shape
this file has now recorded five times. So the same code that will decide at start-up decides at
install: `WebExposure.Refusals` for accounts and plain HTTP off loopback, and
`ApiBinding.Refusals` for a port claimed by both lists. Running them rather than describing them
is what stops the two drifting.

Driven through the real command, all four refusing before anything is written:

| | |
|---|---|
| `--api-urls http://0.0.0.0:5444` | refused - plain HTTP off loopback, in the clear |
| the same port in `--urls` and `--api-urls` | refused - one socket cannot be both |
| `--urls` on the **recorder** entry | refused, naming `--web` - a recorder listens nowhere, and quietly ignoring the flag would arm an entry that is not what was typed |
| `--api-urls "not a url"` | refused before anything else looks at it |

**The value is quoted per argument**, because a listen URL is somebody's typing and a bare
`--urls` value with a space in it would silently arm a different binding - the same class of
fault as every quoting trap here. The quotes survive into the real command line because
`Arguments` is XML **element content**, where only `&`, `<` and `>` are escaped; that is pinned,
and it is what the check got wrong first time round rather than the code.

**A role carrying a binding is a record copy**, so the constants still arm the default and an
entry installed with no flags is byte-identical to every entry installed before this existed.
The install now **always states the binding it armed**, including the default in words - a
reinstall that silently dropped somebody's binding would not be read again until a reboot - and
`autostart`'s report already prints the arguments, so the entry can be asked afterwards.

**943 self-test checks, up from 932.** The XML is read rather than registered: installing needs
elevation and rewrites this host's own boot entry, which a test run has no business doing.

**Deliberately not armed on this site.** Arming an exposed binding at boot *is* the exposure
decision, and the site has not made it - there is no router forward yet. The capability is
installed and the command is one line when they want it.

### And the pairing panel's port hint was ambiguous, which matters at exactly this moment

It read *"the port is the one the router forwards to this machine"*, which is the **inside** port
- and what the QR must carry is the **outside** one the phone dials. They are the same number
only when a forward passes the port straight through. Now labelled *"Port the phone dials"* and
explained, with the suggestion described as what it is: this app's own binding, right only for a
straight-through forward. Driven with an external port deliberately unlike the binding: the
payload carries **45444**, the readout says `mpms.aptcams.com:45444`, and the 14-card tripwire
held.

## The report was naming a port that can never be forwarded, and it was mine

**Found and fixed 2026-08-25, immediately after the API-only binding, by doing the follow-up this
file had just recorded** - render `apiOnly` on the machine page, and teach the exposure report to
price an API-only forward. Doing the second found a **live regression introduced by the commit
before it**, and it is this project's cardinal sin in a new place: *a check wrong in the alarming
direction.*

### What it was

`b06e935` appended the API bindings to the one `listenOn` list - which is right, and is what
makes every existing exposure rule cover them for free. But both surfaces still took the port
from **`listenOn[0]`**, which had been the same thing as "the exposed port" right up until a
site could bind two kinds of port at once. Measured on a scratch site running
`--urls https://127.0.0.1:5599 --api-urls https://192.168.20.19:5710`:

```
  exposed      True                                    <- because of the API binding
  testUrl      https://76.80.33.243:5599/              <- the LOOPBACK port
  firewall     ...port=5599...                         <- likewise
```

**Port 5599 is bound to loopback and can never be forwarded.** So the report's honest test - the
one thing that settles whether a forward works, because a router's forward is invisible from
inside - told somebody to try a port that cannot answer. They get nothing, conclude no forward
exists, and go and re-do a router that was working perfectly. That is precisely the failure the
whole internet-exposure feature was built to avoid, and it is written into that section in those
words: *"a check wrong in the alarming direction, sending somebody to re-do a router that was
fine."*

`WebServerFacts.ForwardPort` is the fix - the port of the first **exposed** binding, null when
nothing is exposed - and it is pinned in the mixed order that gets it wrong. **Broken on purpose
to prove it**: restoring `PortOf(ListeningOn[0])` fails **exactly three checks** and nothing else.

**The general shape, worth carrying: a derived value stops being right the moment the thing it
was derived from gains a second kind.** "The first binding" and "the exposed binding" were the
same value for months, so nothing in the code recorded that they were different questions - and
the commit that made them different did not think to ask.

### And an API-only forward is a different exposure, so the report says so

Pricing a raw full-site forward on a binding that serves no site would overstate it - and this
report's whole value is that its readiness answer never rounds up **or** down. What changes:

- **The honest test changes, and this is the sharpest part.** A browser opening an API-only port
  gets an **empty 401** - which is what *working* looks like there and reads exactly like broken.
  Somebody told to look for a page would condemn a good forward. The report now says a 401 is
  success on that binding, and that the paired app pins the fingerprint the QR gave it rather
  than asking anybody to compare one.
- **Two things move into `standing`**: no sign-in form, no pages, no first-run flow and no cookie
  - a scanner meets an empty 401 and learns nothing; and the credential is a 256-bit token per
  request rather than a chosen password.
- **The second-factor gap is not priced**, because on that binding there is no password sign-in
  to be the whole of anything. What replaces it is the honest residue: *a token is the whole of a
  request*.
- **The certificate stays a gap, worded for who is trusting.** A browser visit rests on a human
  comparing a fingerprint, which nobody does on a phone; a paired app rests on the fingerprint it
  was handed and checks it every time. Same certificate, genuinely different exposure.
- **The advice keeps naming a VPN as stronger** while not calling a deliberately narrow forward
  "raw". A VPN opens no port at all; this is the trade that buys a phone which works without one.

`machine --internet --api` prices it at the console, since a console cannot know the binding.

### The panel, and one honest gap

The machine page marks the API-only binding **where it is listed** rather than on a row of its
own - a separate row reads as a separate socket - and adds a *"what is served there"* row
spelling it out. Verified by driving it: the marker and the row appear on a mixed binding, and
on an ordinary site binding **neither appears** and the table is exactly as it was.

**932 self-test checks, up from 921**, and the full-site report is pinned unchanged by all of it.

**The browser pane would not composite**, so the panel is verified structurally and numerically
rather than by eye - the same honest gap this file records for the settings-page split and the
sortable wall. The one new colour is `--signal`, computed at **8.43:1 on dark and 11.46:1 on
contrast**, and **3.43:1 on light** - which is this file's own pre-existing finding about that
token (recorded at 3.92 in August, not changed then either, because it changes how the running
site looks everywhere and that is the site's call). It is not load-bearing here: the marker says
*"— API only"* **in words**, and the row underneath spells it out, so the colour is a hint on top
of text rather than the carrier of the meaning - the same rule the Rearrange mode follows.

**Nothing on the live installation was touched** - scratch site throughout, live recorder
(pid 4816, `b03a54f`) at 14/14 armed and detecting.

### And the PowerShell quoting trap has now bitten four times, which is the real finding

Twice in one session in August, once earlier today on a loop of JSON handed to `curl.exe`, and
once on this section's own commit message - where the embedded double quotes were stripped and
the remainder became **pathspecs**, exactly as this file already describes. The remedy is
written down (*"feed both from files"*) and it keeps not being reached for first, because the
inline version works right up until the text contains a quote.

**So the rule is worth stating as a default rather than as a remedy: any multi-line text going
to a native executable - a commit message, a JSON body - goes via a file, first time, without
waiting to find out whether it contains a quote.** `git commit -F <file>` and `curl -d @<file>`.
A rule only applied after the failure is a rule that costs the failure every time.

## An exposed port can serve only the token-checked API now

**Built 2026-08-25, the third of the three things the phone-app plan asked of this repository -
so that groundwork is complete.** `--api-urls <url[;url]>` names bindings that serve **nothing
but the token-checked API**: the full site keeps its own `--urls` binding, and what an internet
scanner meets on the forwarded port is not a sign-in form, a first-run flow and a page tree to
fingerprint, but **a uniform empty 401 for everything it has no token for** - not even which
rule it tripped.

```
  OpenTrueView.Web.exe --urls https://127.0.0.1:5443 --api-urls https://0.0.0.0:5444
```

**The rule is three clauses, and it lives in the recorder** (`ApiBinding`, beside `WebExposure`,
for the usual reason - it is a judgement, the self-test drives every case, the web app is a
caller): the path must be `/api` and below, the request must carry a **Bearer credential that
actually authenticated**, and the four endpoints whose job is the cookie itself - sign-in,
sign-out, the password form, first-run setup - are shut **even to a valid token**. A cookie
never opens the door and is never minted behind it, or the whole cookie-authenticated surface
would quietly be on the exposed port after all. Every endpoint the phone needs was already
under `/api` - live video's WebSocket, clips, thumbnails, holds, export - which is what makes
the rule this clean.

- **The API bindings join the one listen list**, so every exposure rule covers them without
  knowing they are special: no accounts off loopback refuses, plain HTTP off loopback refuses
  (driven - an `http://` API binding on the LAN address was refused at start), and asking for
  HTTPS anywhere makes the certificate.
- **A port in both lists is a refusal at start** - one socket cannot be both the full site and
  the locked-down one - and an API url whose port cannot be read is refused rather than
  silently unenforced.
- **Case tricks fail closed both ways**: routing matches paths case-insensitively, so the door
  does too - `/API/clips` with a token passes, `/Api/Session/SignIn` stays shut.

**921 self-test checks, up from 911**, and driven live against a scratch site with the full
site on loopback HTTPS and the API binding on `https://192.168.20.19:5710`:

| on the API binding | |
|---|---|
| `/login.html`, anonymous | **401, zero bytes** - no page exists there |
| `/api/clips`, anonymous or garbage token | 401, zero bytes |
| `/api/clips`, the paired token | **200** |
| `/api/session`, the paired token | the who-am-I, at the **capped** role |
| `/api/users`, operator-capped token | **403** - past the door, refused by authorization, which is the right layering |
| `/api/session/signin`, valid token *and* correct password | **401** - no cookie is ever minted here |
| **a valid session cookie** | 200 on the site binding, **401 on the API binding** - the same credential, and the door does not accept it |
| the site binding | untouched - login page 200, cookie flow as before |

`/api/webserver` reports `apiOnly` beside `listeningOn`, and start-up says in words what the
binding is. ~~**Two things deliberately not done here**: the machine page's reachability panel
does not yet *render* the `apiOnly` field it now receives, and the internet-exposure report
still prices a raw full-site forward.~~ **Both done straight afterwards - and doing the second
found that this commit had left the report naming a port that can never be forwarded. See "The
report was naming a port that can never be forwarded" above; it is the sharper section of the
two.**

**Nothing on the live installation was touched** - scratch site throughout, live recorder at
14/14 detecting.

## An address that keeps failing to sign in is refused now

**Built 2026-08-25, straight after the pairing surface, and it closes a gap the product had been
naming about itself**: the internet-exposure report's list of what a raw forward would expose
read *"the sign-in throttle counts failures per account, deliberately ... and nothing here
limits an address"*. `AddressThrottle` is the other axis: **20 failed sign-ins per rolling ten
minutes per address, however many account names they are spread across** - which is exactly the
attack the per-account throttle is blind to, a scanner spraying one password across many names
and staying under every account's grace for ever.

**Every design choice is a deliberate difference from the account throttle**, and each is
pinned:

- **A rolling window, not a ratchet.** An address is shared - a household NAT, a carrier's NAT
  above it - and a count that only grew would ratchet a shared address towards lockout over
  weeks of ordinary typos. Failures age out; the wait is until the oldest one does.
- **A success clears nothing**, the mirror of the account throttle's rule: an attacker who knows
  one valid credential must not be able to refill their allowance between sprays. (The account
  rule stays - a correct password still clears that counter, or someone else's guessing locks
  the owner out.)
- **IPv6 is limited by /64**, because every v6 caller gets a subnet's worth of addresses for
  free, so a per-address limit on v6 limits nothing at all. v4-mapped spellings land in the v4
  bucket, or one caller gets two allowances depending on how the socket spelt it.
- **Loopback is never limited** - standing at this machine is already more power than any
  account grants, and anything terminating TLS in front makes every caller loopback, at which
  point limiting is the proxy's job rather than a reason to lock the whole site out.
- **Token presentations are deliberately outside it.** A token is 256 bits out of the CSPRNG -
  guessing does not finish - and the documented failure there is a machine with a revoked token
  retrying for ever from the same address as every healthy phone behind the property NAT. An
  address limit fed by that loop turns one stale config into a site-wide lockout.
- **A refused address is refused at the door, unlogged.** No hash is spent on it, and no log
  entry either: the failures that filled its window were each logged already, and a scanner
  hammering a shut door must not roll the bounded event log with one line per knock - the same
  protection the token 401s already have. The wording of the refusal is the account throttle's,
  so the response never says which limit was met. The dictionary is capped at 4,096 addresses,
  quietest evicted, so cycling source addresses cannot grow memory without bound.

**And the report now says so itself**: the gap moved into the standing list with the numbers in
it (read from the class's own constants, not retyped), and the honest residue stays a gap -
*"the throttles slow guessing rather than stop it: a botnet brings as many addresses as it
needs"*, beside the missing second factor.

**911 self-test checks, up from 900**, and driven live rather than only in the harness: a
scratch site bound to `https://192.168.20.19` (so callers are genuinely not loopback) took 19
failures under **19 different account names** at 401 each - the per-account throttle never fired,
which is the blindness this exists for - then refused the next at the door with 429 and *"try
again in 583 seconds"*, which is the oldest failure aging out of the window. **A correct password
from the blocked address is refused too**, by design: that is what refusing at the door means,
and the window's ten minutes bounds the collateral for anybody sharing the address. The scratch
event log held exactly the twenty counted failures and nothing for the door-knocks.

**The PowerShell native-quoting trap bit a third time while driving it** - JSON built in a loop
and handed to `curl.exe` arrived with its quotes stripped, twenty 400s that looked like twenty
refusals - and was caught by the status codes being wrong for the question. Fed from files, per
the standing rule. The one real failure the botched run did land explains an apparent off-by-one
in the clean run: the address entered it with one failure already counted, so the twentieth
attempt met the limit. The arithmetic checks out exactly; recorded so nobody re-derives it.

**Nothing on the live installation was touched** - scratch site throughout, and the live
recorder (pid 4816) at 14/14 armed and detecting.

## A name that follows the address: dynamic DNS, kept current by the recorder

**Built 2026-08-25 as `b489e2e`, from the site asking whether Dynu's dynamic-DNS updating could be
built in.** It could, and the reason it is worth having is the pairing story the remote-access
plan rests on: a phone paired with a bare IP stops finding home the day the ISP moves the address,
and a hostname survives. **The protocol Dynu speaks is dyndns2** - one authenticated GET, one word
back - which No-IP and most others speak too, so OpenTrueView implements the standard rather than
the brand.

```
  config ddns                            is the record right, right now - resolves the name and
                                         asks STUN, side by side
  config ddns --host <name> --user <u>   set up (password masked or --password-env; --url for
                                         any other dyndns2 provider, Dynu's is the default)
  config ddns --try                      one real update now, to prove the credential
  config ddns --off                      stop keeping it current
```

**The recorder keeps the record current while it runs**, on a 10-minute check built from two
answers nobody has to remember: what DNS says the name points at, and what a STUN server says this
site is - the discovery from `8fc7d26`, reused. Equal means nothing to do; different means one
update. Self-healing with no stored state, and it is also what keeps the provider happy, since
hammering no-op updates is how the protocol's own `abuse` answer gets earned. A push the loop just
made is trusted over a disagreeing DNS answer for an hour, because that disagreement is only the
record's TTL still serving the old address.

- **A refused credential stops the loop for good** - `badauth` every ten minutes forever is a
  blocked provider account, the retry-forever client the token work already declined to log. Said
  loudly once; comes back when the recorder does. Pinned: no refusal, and no word this build does
  not know, is ever read as success.
- **The credential travels in the Authorization header, never in the URL** - URLs land in logs on
  both ends. Pinned.
- **The password is stored machine-scoped by default**, because the presenter is the recorder,
  which starts at boot as SYSTEM - the camera-password lesson, applied before it bit this time.
- **`ddns-changed` is in the event log, both directions**, hostname and never the credential -
  a standing arrangement with something outside the site is squarely the log's criterion, and
  `ai-changed` was once the slug that did not exist.
- **`machine --internet` prints the hostname beside the public address it should equal**, marked
  right or STALE, because the name is what anything should pair with.

**878 self-test checks, up from 852.** Driven against a scratch site end to end: set up, the
status view ("the name does not resolve / this site is X / they disagree"), **one real update sent
to api.dynu.com with a throwaway credential and the real `badauth` answer parsed and explained**,
switched off, both audit entries present, plaintext in neither the config nor the log, and the
live installation untouched (no ddns block in the live config; recorder pid 3300 at 14/14).

**~~What is deliberately not done: no settings-page panel~~ - built the next day as `ffedc7c`,
because the site's first move was to go looking for a Dynu tab on the settings page.** The
eighth tab, by construction (a section carrying `data-tab` is a tab). The password follows the
camera cards' one-way convention - never sent to the browser, blank means unchanged, typed means
re-protected machine-scope - and the save reports what the recorder was told through
`SettingChanges.BetweenDdns`, the same diff-then-ask shape as `BetweenAi`. Both surfaces write
`ddns-changed` through the one writer in `SiteEvents`. Two buttons do the honest work: **"Is the
record right?"** (resolve + STUN, side by side, on a click and never on load) and **"Send one
update now"** (the install check - a real attempt with the stored credential, the provider's
one-word answer on screen). Driven in a browser against a scratch site: the 14-card tripwire
held, `#ddns` opens the right panel, a real `badauth` from api.dynu.com rendered as the refusal
it is, a hostname-only save kept the stored password, and the three audit entries carry the
signed-in account. Driving it also found the shared `badauth` sentence giving console advice in a
browser ("re-enter it with 'config ddns'") - surface-neutral now, the remedies-differ lesson one
more time. **882 checks, up from 878. Committed `ffedc7c`, undeployed** - the live settings page
gains the tab at the next deploy.

It still does not open any port: the forward at the router is the one thing only the router can do.

### And it is live on this site: mpms.aptcams.com, since 2026-08-25 ~10:25

The site set it up the same morning - Dynu account, hostname **`mpms.aptcams.com`**, username
`ystudy`, the credential stored `dpapi-machine`. **Getting the credential right took three
goes and the sequence is worth keeping**: the email address as username -> `badauth`; the Dynu
username with the account password -> `badauth`; the username with the **IP Update Password** ->
`good 76.80.33.243`. Dynu refuses the account password for updates once an IP Update Password
exists, so on an account that already runs another updater (this one runs bpl.aptcams.com from
another machine), **the IP Update Password is the only credential the update API accepts**.
Verified end-state: the name resolves to the site's public address, `config ddns` reads "They
agree", and the recorder (pid 25136, `383d0b8`, 14/14) is running the ten-minute loop.

**The restart that started the loop cost ~2 minutes of not recording, not the usual ~6 seconds,
and the cause was mine**: an elevated stop-and-start passed through `Start-Process -ArgumentList
'-Command', $inner` had its embedded double quotes stripped by command-line reconstruction, so
the stop half ran and the `schtasks /run` half died - a recorder down with nothing to restart it
until a second UAC prompt. **Pass elevated one-liners as `-EncodedCommand`** (base64 of the
script), which nothing can re-quote; the deploy script never hits this because it is a `-File`
invocation. Recorded rather than glossed, per the standing rule.

## Can the internet reach this site, and should it - both answerable now

**Built 2026-08-25 as `8fc7d26`, from the site asking exactly those two questions.** Before it, the
webserver panel could say this host's own addresses are all private - classified by arithmetic,
never by asking - and nothing anywhere could say what the internet sees this site as, or price
what a port forward would expose. **`machine --internet [listen-url]` on the console and an "Ask"
button on the machine page's reachability panel**, one judgement in `InternetExposure` so the two
surfaces cannot drift.

- **The public address is learned by asking a STUN server** - RFC 5389, one empty UDP question,
  ~80 lines, no dependency, the same route SOAP and SNTP took. stun.cloudflare.com first,
  stun.l.google.com as the fallback, and nothing about the site is in the packet. It is the one
  check on that panel that sends anything anywhere, so it runs **on a click and never on page
  load** - the passive panel's "by arithmetic, not by asking" stays true of the passive panel.
- **Whether a forward actually reaches this app is deliberately not answered from inside, because
  it cannot be.** A router's forward is only visible from outside the router, and testing from
  inside gives a false "no" on most routers, which do not hairpin - a check wrong in the alarming
  direction, sending somebody to re-do a router that was fine. So the report prints the one test
  that settles it: **a phone with Wi-Fi off opening `https://<public address>:<port>/`**, with the
  fingerprint compared against `cert` before signing in. If it does not load: no forward at the
  router, or carrier-grade NAT above it, which no router setting can open.
- **The readiness answer never rounds up to a blessing, and the self-test pins that on every shape
  of the report.** What stands: HTTPS, the 50 ms hash and the growing lockout, revocable tokens,
  the audit log. What a raw forward would expose regardless: nothing vouches for the certificate
  and the fingerprint step is exactly what nobody performs on a phone; the sign-in throttle is
  **per account by design**, for a network where every caller looks the same, and nothing limits
  an address; a password is the whole of a sign-in, with no second factor; and the framework
  becomes internet-facing software, where every security update turns urgent. **The advice is a
  VPN into the property network - WireGuard, or Tailscale - so the phone joins the network and no
  port is opened to anybody.** A raw forward is the site's call; the report prices it, not makes it.
- **A console cannot know where the web app is listening** - that is `--urls` on the process - so
  the CLI takes the binding as an argument or says whose question that is, while the endpoint
  (admin-only) answers from inside the process that knows.

**And driving it found the report claiming what it had just said it could not know**: with no
binding passed, `encrypted` defaulted to false and the gaps asserted *"it is serving plain HTTP"*
- a confident claim about the wrong question, this file's oldest shape, caught on the first run.
`encrypted` is nullable now for the same reason `exposed` is; unknown claims neither direction,
and the checks pin both ways.

**852 self-test checks, up from 831.** The STUN parsing is pinned from synthetic wire bytes - the
XOR unmasking (a parser that skips it reads a different, equally plausible address; the XOR form
exists because NATs rewrite bytes that look like their own address), the pre-RFC attribute number,
somebody else's transaction, a missing magic cookie, an error response, truncation - and `PortOf`
learned to read the wildcard forms `Uri` cannot, since `https://+:5443` is exactly what somebody
hands this check. Verified live: the console learned this site's real public address from
Cloudflare in one question, and the endpoint (401 without a session) and page were driven against
a scratch site through `OPENTRUEVIEW_CONFIG` on its own port and account store - full report
rendered, no console errors, the live recorder (pid 3300, `b836ecf`) at 14/14 armed and detecting
throughout and the live web app untouched on 5087.

**So the question that prompted it has the product's own answer: this site is not ready for a raw
port forward, and it now says so itself, with the reasons attached.** It is ready for the property
network and for a VPN - which is what the phone app should ride on, and remains the exposure
decision of next-step 6, the site's call. Two related facts from the same conversation: **the
phone app will be built on the site's own dev machine, not on this host**, so what this system
owes it is the API and the exposure decision, not the app; and **retiring Blue Iris is the site's
own task** - do not do it for them.

## A caller that is not a browser can authenticate now

**Built 2026-08-25 as `427a35d`, and it is the one piece both off-browser backlog items were
blocked on.** The phone app and Home Assistant each need a credential a machine can present at
three in the morning with nobody signed in; everything until now was a sliding eight-hour cookie
behind a sign-in form. **API tokens exist**: issued at the console or on the accounts tab, sent as
`Authorization: Bearer otv_...` on every request, revocable from either surface, and recorded in
the event log both coming and going.

```
  users token add <name> <label> [viewer|operator|admin]    issue - shown once, never stored
  users token revoke <name> <label>                         refuse it from now on
  users tokens                                              every token, and what each acts as
```

The decisions, each of which fails silently if got wrong:

- **A token belongs to an account and its role is a cap, never a grant.** The effective role is
  the lesser of the cap and the account's *current* role, read from the store on every request
  exactly as the cookie's role is - so demoting the account demotes every token it issued,
  suspending it suspends them, removing it removes them, all on the next request, with nothing
  separate to remember. A token cannot outrank its owner, and there is no such thing as a token
  without one.
- **A single SHA-256, not PBKDF2, and that is correctness rather than a shortcut.** The 600,000
  iterations exist because a password is low-entropy and checked once per session; a token is 256
  bits out of the CSPRNG - which guessing never reaches - and is presented on **every request**,
  so password-cost hashing would spend 50 ms of CPU per API call, a self-inflicted denial of
  service dressed as rigour. Comparison is `FixedTimeEquals`; only the hash is stored, so the
  token is shown exactly once.
- **Deliberately outside the stamp.** The stamp means *sessions granted by a password that is no
  longer the password*; a token is its own credential, so a password change does not kill Home
  Assistant. Revocation is deletion - or the account's suspension, which carries its tokens.
- **A failed presentation is a plain 401 and no log entry**, where the sign-in form logs every
  refusal. A human typing wrong passwords is a signal; a machine presenting a revoked token
  retries forever, and a bounded audit log full of one client's retry loop is how the entry that
  matters gets rolled away.
- **An action taken with a token is logged as `name (token label)`** - "admin did it" and "the
  credential admin issued for Home Assistant did it" are different answers to the question the
  log exists for. And the revocation entry records what it undid - who issued it, when - before
  the revoking destroys that answer, the same rule as a hold release.
- **`/api/session` reports the principal's role now, not the account's.** They are the same thing
  for a cookie and differ exactly for a capped token; a client shown "admin" while every admin
  call answers 403 has been lied to in the reassuring direction.

**The cookie flow is untouched by construction**: the default scheme became a selector that sends
only Bearer-carrying requests to the token handler, and the policies still name roles rather than
schemes. Verified in both directions against a scratch site - page redirect to sign-in, form
sign-in, cookie-authenticated admin call and bad-password 401 all unchanged; and the token loop
driven end to end through the real CLI, the real endpoints and the real settings page: issue, use
at the cap (403 above it), refuse garbage, revoke from either surface, dead on its next request
through the one-second store memo. The settings page still renders **14 camera cards** - the
documented tripwire - with no console errors.

**831 self-test checks, up from 815.** One of the sixteen new ones flaked on its second run and
taught the ordinary lesson in miniature: the stored hash is base64, whose `+` the JSON writer
escapes, so asserting its presence with a substring test fails on exactly the hashes that contain
one. It asserts through a reload now, which was the property that mattered anyway. **And the
PowerShell 5.1 native-quoting trap bit twice in one session** - JSON handed to `curl.exe` arrived
with its quotes stripped (a 400 with an empty body, exactly as documented), and a commit message
with embedded quotes split into pathspecs. Feed both from files.

**What this unblocks, and what it does not.** The phone app and Home Assistant now start from a
credential that exists, and `users token add camera home-assistant viewer` is a working first
step for either. What is still open for both is the **exposure decision** - the app is loopback
plus HTTPS-off-loopback, and a phone off the property or an HA container still needs a route in
(VPN, or a binding on the property network), which is next-step 6 and is the site's call.

**Nothing on the live installation was touched while building it**: every verification ran
against a scratch site through `OPENTRUEVIEW_CONFIG` with its own account store, the live
`users.json` unchanged throughout, and the recorder (pid 7908) at 14/14 detecting. The one
honesty note repeats an earlier session's: signing into the scratch app redirects to the wall,
which briefly opened viewing sessions against the real fleet before the tab was navigated to the
settings page - transient, ordinary viewing, recorded here rather than glossed.

### Deployed 2026-08-25 at 08:18, at the site's instruction

Together with the camera-rescanned audit entry: `fa02493` -> `b836ecf`, ~6 seconds of not
recording, verified by looking rather than by the script's summary - both installed DLLs
stamped, the recorder (pid 3300) reporting `b836ecf` in its own heartbeat at 14/14 armed and
detecting, the tokens panel present in the installed page, the certificate unchanged, and open
clips growing within a minute of the restart (their directory listing reads 0 bytes while held
open - NTFS metadata lags; a shared-read handle shows the real length). **The bearer scheme is
live**, so `users token add` credentials work against the running site from now on. No token has
been issued on the live site; that happens when an integration actually wants one.

## The first weekday, measured - and the gate evidence arrived saying no

**2026-08-24, late evening, a session of measurement rather than building.** The archive has been
accumulating since 2026-08-21 under the zones, the corrected 4 fps sampling, the 10s post-roll and
- since this evening - cam-17's H.264 encoder, so the questions the overnight-run item has been
holding were answered from disk, read-only. Three answers and one small build. Every number below
was measured off the footage tree and the sidecars, with the live recorder (pid 7908, `fa02493`)
at 14/14 detecting throughout and nothing on the live installation touched except one new commit's
worth of source.

### 2026-08-24 is the first full weekday this archive has ever held, and weekdays cost half again

The two "complete days under the new model" that sized every storage decision - 77.0 GB on 08-22
and 94.4 GB on 08-23 - were **Saturday and Sunday**. Monday, counted at 21:14 with three hours
still to run: **~131 GB and 3,225 clips**, on course for ~140 GB. The drivers are exactly what a
weekday is:

```
  cam-27  OFFICE 2      1.4 GB Sunday ->  20.2 GB Monday   ~40 clips/hr through business hours
  cam-17  OFFICE 1      7.6 GB        ->  20.5 GB          daytime clips 150-270 MB mean - people
  cam-25  SIDE PARKING  19.5          ->  22.9             still the heaviest, and still climbing
  cam-23  PARKING 2     17.2          ->  18.3             heavy every day, weekend included
```

**Not a fault anywhere in it** - the office cameras are watching occupied offices, and the big
daytime clips are people moving until the ten-minute cap. What it changes is the arithmetic item 1
rests on: at ~5 weekdays of ~140 and two weekend days of ~95, the mean is **~127 GB/day**, so the
14-day policy wants **~1.8 TB at steady state against 1,436 GB now free**. The space pass will
start firing when the archive matures in early September and the site will effectively hold 11-12
days, not the 14 written down. Nothing needs doing - the sweep handles it, and evidence-first -
but the written policy is again slightly optimistic, and **retiring Blue Iris (~2.0 TB on `V:`)
remains the whole answer**, now with less slack behind the "or don't" option than the weekend
numbers suggested.

### The H.264 switch costs nothing, measured on the same hours

The site deferred the storage hurdle until the archive could say the real number. First evening's
answer, same camera, same hours of the day, either side of the switch:

```
  cam-17  17:00-21:30  2026-08-23  H265   135 clips  2.77 Mbps
                       2026-08-24  H264    62 clips  2.70 Mbps
```

Across both full days the H.265 mean was 3.05 Mbps. **The codec arithmetic's 1.5-2x never showed
up at all** - this camera's H.264 at these scenes is, if anything, marginally cheaper. A full
weekday of H.264 will settle it completely, but the direction is already unambiguous, and the
20.5 GB cam-17 wrote today is occupancy (see above), not the codec: the daytime monsters were
still H.265.

### The observe sidecars answered the gate question, and the answer is: do not gate this camera

`observe` on cam-17 exists to produce the evidence a `gate` decision needs. Two days of it read:
**13 of 671 clips carry a subject** - about 2% - on an office that was visibly occupied for the
whole working day. Before believing that says "no people", the instrument was measured against the
site's own footage: 60 frames from one 272 MB midday clip, through the site's own detector
(`yolox_nano`, the live command line), at the exact geometry the live pipeline sends.

| | person seen at all | over the 0.40 floor |
|---|---|---|
| stretched 640x360, as the live config sends | **10 of 60** | 4 |
| native aspect 640x300 | 6 of 60 | 3 |

**And the frames it scored 0.00 have two people plainly visible in them** - one at the reception
desk, one at the far desk, confirmed by eye against the extracted frames. So:

- **The frame stretch is exonerated.** Native aspect scores no better, which fits: the current
  768x360 substream into 640x360 is only a 1.2x distortion, not the 2.8x-class squash the letterbox
  fix was about.
- **The model is the limit.** Seated, desk-occluded, overhead-angle people are the hard case for a
  nano-class detector, and this office is nothing else. When a person walks through open floor the
  scores jump (0.56-0.80); at a desk they sit at 0.00-0.38.
- **Lowering the 0.40 floor is not the answer.** The seated-person scores hover at 0.35-0.40 while
  the furniture (bottle, chair, tv) scores 0.25-0.34 - there is no threshold between them.

**Conclusion: a `gate` on cam-17 with this model would suppress footage of visibly present
people**, which is the one failure the observe-first rule exists to catch, caught. If a gate is
ever wanted here, the honest routes are a stronger model from the same permitted family
(yolox_tiny or yolox_s, Apache-2.0, same protocol - a model swap is one `config ai --model` path,
no code) re-measured the same way, or accepting that office interiors stay observe-only. The
measurement is repeatable in one command chain: ffmpeg frames from a busy clip piped into
`detect.py` at the live geometry.

### And the evening's rescan turned out to be the sixth silent console verb

`config rescan cam-17` carried the first encoder change this site has ever made into the live
config - codec and a new substream - and **left no trace in the event log**, because no
`camera-rescanned` slug existed. The 2026-08-23 slug sweep could not have found it: no slug, so
nothing to count, the same symmetric-silence shape as `camera-disabled`. Built as `d69be9d`, the
wording once in `SiteEvents`: **a rescan that moved nothing writes nothing** (fourteen no-ops a
run is a log nobody reads), **the view profile counts** - the console's own "changed" tally used
to ignore a substream-only change, which is exactly half of what this evening's rescan carried,
and it prints the substream transition now too. **815 self-test checks**, up from 812; driven
against the live camera through a scratch site in both directions, and this evening's missing
entry is deliberately not back-filled, per the standing rule on invented timestamps.

## OFFICE 1 encodes H.264 now, and the zoom plays the main stream as real video

**2026-08-24, evening, two halves.** The site said *"I'm not worried about storage right now -
that is a hurdle to work over after we get a good picture"*, switched OFFICE 1's encoder to H.264
in the camera's own web UI, and asked how to make Open True View see it. The answer is
**`config rescan cam-17`**, which was run (live config backed up first) - and then the feature
that makes the switch worth having was built the same evening.

### The camera-side switch, verified on the wire before the config was told

```
  the wire (stream cam-17 --main)   H264, 18.7 fps, 5.19 Mbps, GOP 1.08s
  config rescan cam-17              4096x1944 H265 -> 4096x1944 H264 @ 20 fps, GOP 1.0s
                                    substream: 1024x480 H265 -> 768x360 H264
```

**The resolution survived the switch** - this camera encodes full 4K in H.264 - and the measured
bitrate (5.2 Mbps against an 8 Mbps cap) means the storage cost is not the 1.5-2x the codec
arithmetic predicted; a day of archive will say what it really is. **The recorder needed no
restart**: both its depacketiser *and* its `Fmp4Writer` codec come from each session's own SDP
(`ClipRecorder.cs:770`), so it rode the encoder change through an ordinary reconnect and its next
cam-17 clip is H.264 by construction. The heartbeat read 14/14 armed and detecting throughout.

### And the expanded view now plays the main stream, where this machine can decode it

The zoom's 2x swap used to have one destination - the once-a-second still. It now goes to
**main-stream live video first**, and the still is the fallback:

- **`/api/cameras/{id}/live?main=true`** - the hub's streams are keyed per camera *and tier*, and
  `CameraStream` takes the profile, so the expanded view's main session and the tiles' substream
  session are separate fan-outs. The main session is its own RTSP session while somebody is
  watching it, torn down 5s after they stop - which is what a full-motion zoomed view genuinely
  costs the camera, and is why it only exists while the dialog wants it.
- **Attempted, never inferred from the codec name** - the standing rule. The page tries the main
  stream; `video.onerror` answering no falls back to the still with the reason on the picture,
  and the failure is remembered for a day under its own key (`cam-22|main`), separate from the
  substream's, because they are different decode questions. The second zoom on a refused camera
  goes straight to the still and opens **no** doomed session - verified in the server log.
- **Three shapes, one button**: substream video -> main stream -> main stream still -> back. The
  button always names the next one along, and the tag names what is on screen.

### Verified by driving it against the live fleet

| | |
|---|---|
| cam-17 zoomed past 2x | **4096x1944 H.264 main-stream video, playing** - `avc1.640033`, timeline advancing exactly 7s per 7s of wall clock over 14s, real picture (mean luma ~121, sampled off the element) |
| cam-22 (4K HEVC main) | attempt -> browser refuses -> **falls to the 3840x2160 still**, says why, remembered |
| cam-22 second zoom | straight to the still, **no new main session in the server log** |
| session hygiene | every main session logs "no viewers, stopping" ~5s after the dialog closes |
| the live recorder | pid 8488, 14/14 detecting throughout |
| build | zero warnings |

**Two testing traps found while driving it, neither a product fault, both worth knowing.** A
`closeZoom(); openZoom(...)` in the same task races the dialog's **queued** `close` event - the
reopen lands first and the close handler then nulls the state under the open dialog. Give the
close a task's gap. And **the browser pane backgrounds the wall tab whenever an Edit hook fronts
a file view** - a backgrounded tab throttles timers and renders video black, which cost half an
hour of chasing a "dead" stream that was playing fine. Front the tab before believing a video
screenshot.

### Deployed the same evening

At the site's instruction: `fa02493`, ~6 seconds of not recording, verified by looking - both
installed DLLs stamped, the recorder (pid 7908) reporting the same commit in its own heartbeat,
14/14 armed and detecting, `main=true` present in the installed page, certificate unchanged.
`OpenTrueView.previous` holds `a7bbe20`.

### What this leaves

- **The other nine HEVC cameras zoom to the still**, exactly as before, until somebody switches
  their encoders too. That is the site's call per camera - same trade OFFICE 1 just made - and
  the feature picks each camera up automatically the day its main stream decodes, because the
  answer is attempted per machine per day, never pinned.
- **cam-17's stored still-grab path is now redundant in practice** (the zoom prefers video), and
  deliberately kept: it is what a machine that cannot decode H.264 4K would fall back to, and
  the still mode is still reachable from the button.
- **Storage is the deferred hurdle, on the site's own instruction.** The first day of H.264
  archive on cam-17 says the real number; `config check`'s per-camera split is where to read it.

## OFFICE 1's "main stream" still was a quarter of the camera, and Blue Iris was right to look better

**Found 2026-08-24 from the site narrowing its own report** - *"the others zoom ok but the
office 1 camera is not so good. but it still seems better on blue iris"* - **and fixed the same
day.** Both halves of that sentence were correct, and measuring them is the whole diagnosis.

### The measurement, which is the whole diagnosis

The expanded view's "main stream" picture is the camera's own JPEG snapshot, and the snapshot
path and the video path are independent encoders that need not agree. Asked for `main=true`:

```
  cam-17  OFFICE 1    1024 x  480     records 4096 x 1944   <- a quarter of the linear detail
  cam-22              3840 x 2160     records 3840 x 2160
  cam-25              2560 x 1440     records 2560 x 1440
```

**The irony is worth keeping: cam-17 is the one camera on this fleet that honours the profile on
a snapshot request** - the well-behaved one for the tile path, where everything else ignores the
profile and returns a 4K picture nobody asked for. That same "ignore the profile" fault is what
made every *other* camera's expanded still good, and cam-17's JPEG encoder tops out at 1024x480
however it is asked. So its "main stream" still was a small picture wearing a big label, zooming
it had nothing to magnify - and **Blue Iris looked better because it decodes the camera's real
4096x1944 H.265 stream**, which is simply the correct thing to do.

### The fix: when the snapshot undersells the stream, pull a frame off the stream

`SnapshotProxy` now parses the dimensions out of the JPEG the camera actually returned
(`JpegImage.Dimensions`, a marker walk that never touches the entropy data) and, on a full-size
main request where the snapshot is **at or under half the recorded width**
(`JpegImage.Undersells` - half the linear resolution is a quarter of the pixels, where the label
has stopped being true), grabs a keyframe off the **record** stream over RTSP and decodes it at
its own size (`SubstreamFrame.GrabRecordAsync` / `RenderNativeAsync` - the zone-frame machinery
pointed at the other profile, one grab implementation for both). The decisions in it:

- **Decided by measuring the picture that came back, never by camera model** - the standing rule.
  A firmware update that fixes cam-17's snapshot ends the grabs by itself, and the next camera
  with this fault gets the fix without anybody knowing it has it.
- **A failed grab serves the camera's own JPEG** - small beats none, the same direction as every
  fallback in the proxy.
- **The session cost is bounded by the pacing that already existed.** The grab is timed as the
  camera's own work, so the proxy's 2x-service-time interval paces the expensive path: measured
  668 ms cold, so an expanded OFFICE 1 costs one short RTSP session every ~1.3s at most, however
  fast the page polls - and the per-variant gate means two viewers share one grab. The session is
  opened and torn down per grab, on the camera already carrying the most sessions on the fleet;
  said here so nobody discovers it in a session count.
- **A snapshot merely a little under is left alone** - a 3840 snapshot of a 4096 stream is not
  worth an RTSP session against a camera that is also recording.

### Verified by driving it, and pinned

**812 self-test checks**, up from 800 - the JPEG parser in both directions (baseline, progressive,
APP0 stepped over, truncation, PNG magic, scan-before-frame) and the undersells judgement with
cam-17's own numbers, including exactly-half and just-over-half.

| | |
|---|---|
| cam-17 `main=true` | **4096x1944**, 1.3 MB, 668 ms cold, **15 ms cached**, poll-after 1294 ms |
| cam-22 `main=true` | 3840x2160 unchanged - its snapshot never undersold, no grab |
| cam-17 substream | 1024x480 unchanged - the tile path never grabs |
| the expanded view, driven | opens on video, swaps at 2.4x to a **4096x1944** still, smoothed at 4.8x (source magnification 0.77 - the screen still has fewer pixels than the source) |
| the live recorder | pid 6976, **14/14 detecting throughout** the grabs against its own camera |

### Nothing on the live installation was touched

Scratch site through `OPENTRUEVIEW_CONFIG` as always; the grabs were read-only sessions against
cam-17's record stream, torn down each time. **Deployed the same day at the site's instruction**
- recorder stopped cleanly in ~2s, heartbeat back in ~6s, and verified by looking: both installed
DLLs and the recorder's own heartbeat stamped `a7bbe20` (pid 8488), **14/14 armed and detecting**,
certificate unchanged. `OpenTrueView.previous` holds `bc82fc7` again - the deploy recreates it.

## Zooming the expanded view pixelated the one picture that had the detail

**Found 2026-08-24 from the site asking one question** - *"zooming in ... just gets pixelated a
lot more"* than other software - **and fixed the same day, in `zoom.js` alone.** The design was
never the fault: past 2x the wall really does pull the 4K main-stream still, and the still really
does arrive at full resolution. What was wrong was the nearest-neighbour switch, which was
measuring the wrong thing.

### The cause is one denominator

`zoom.js` went `image-rendering: pixelated` past **3x of the CSS scale**, and the rule it
implements - past 3x, smoothing invents detail - is about **screen pixels per recorded pixel**.
The two differ by however far layout already shrank the picture:

- the substream video lays out at its **natural size** (640x360 in a dialog whose CSS only caps),
  so for it CSS scale *is* source magnification and the 3x threshold was calibrated correctly;
- the 4K main-stream still lays out at ~1024-1536 px - already a **2.5-3.75x downscale** - so at
  CSS 3x the screen still holds *fewer* pixels than the source, and the switch flipped to
  nearest-neighbour **downsampling of a 4K JPEG**: aliased, jagged, shimmering, beginning at
  exactly 3.0x, on precisely the picture the 2x swap had just pulled for its detail.

Other software looks clearer because it keeps interpolating; ours was deliberately refusing to
interpolate at a magnification where the detail it refused to smooth was really recorded. The fix
computes magnification per element - the object-fit:contain layout scale, times the CSS scale,
times `devicePixelRatio`, against `naturalWidth`/`videoWidth` - and pixelates past 3x of *that*.
**The evidence rule stands exactly as written**: once a recorded pixel is drawn three screen
pixels wide, smoothing invents detail that was never recorded. What changed is that a 4K still in
this dialog never reaches that inside the 8x cap, and now never pretends to.

### And driving it found the pan being destroyed at the swap

A second fault, invisible in the diff and measured on the first run: the 2x swap empties the
video before the main still has arrived, so the frame transiently collapses to **zero height**,
and both the clamp and the new proportional pan rescale ran against that zero box. The vertical
offset went to 0 on **every** swap - zooming into a corner handed somebody the main stream of a
different corner. The pan is now kept in *proportion* across frame resizes (the offsets were in
old-frame pixels, and the swap changes the frame from 650 to 1024 px), and nothing rescales or
clamps against a box with no size.

### Verified by driving the real handlers against the live fleet

Real wheel events through the real handlers on cam-22 (3840x2160 H.265), on a scratch site:

| | |
|---|---|
| video at 1.95x | smoothed, tagged substream |
| crossing 2x | auto-swap to the main still, saying why - unchanged |
| still at 3.8x | **smoothed** (source magnification 1.02) - the old code went pixelated here |
| still at 7.45x, the cap | **smoothed** (magnification 1.99) - a 4K still never earns pixelated in this dialog |
| back to video at 7.45x | **pixelated** (magnification 7.45) - the substream behaviour is unchanged |
| the point under the cursor | **(0.800, 0.799) before the swap, after it, and at every step** - across a frame going 650 to 0 to 1024 px |
| console | no errors |

The screenshot at 7.5x resolves pavement cracks and individual stains where the old rendering
showed blocks.

### What it changes on the review page, stated rather than discovered

Same class, same fix, and review's media is `width:100%`, so its layout scale differs per source:
a **4K clip** stops falsely aliasing past 3x (the same fault was live there); a **352x240
substream** stretched to ~1000px is already ~2.8 screen pixels per recorded pixel at 1x, so it
now goes honestly blocky about one wheel step in rather than at 3x - which is the readout's own
line, *"substream - the clip has the detail"*, made visible. Driven on the wall; reasoned on
review, because the scratch site held no footage.

### Nothing on the live installation was touched

Every check ran against a scratch site through `OPENTRUEVIEW_CONFIG` with its own footage root and
account store; the scratch wall's pulls from the real fleet were ordinary read-only viewing.
**Deployed the same day at the site's instruction** - `deploy-build.ps1`, dry run then elevated
`-Apply`, recorder stopped cleanly in ~2s and the heartbeat back in ~6s, which is how long the
property was not recorded. Verified by looking rather than by the script's summary: both
installed DLLs stamped `bc82fc7`, the recorder (pid 6976) reporting the same commit in its own
heartbeat, **14/14 armed and detecting**, the magnification code present in the installed
`wwwroot\zoom.js`, and the certificate fingerprint `6F:9C:96:77:…:59:2E` unchanged.
`OpenTrueView.previous` briefly held the 14:00 build (`300436d`) and was **deleted the same
evening at the site's instruction** - verified gone, with the live install untouched and the
recorder at 14/14 detecting throughout. There is no rollback copy on disk now; the way back to
any earlier build is a fresh publish of its commit through `deploy-build.ps1`.

## Opening a clip took half a minute, and the shape of the file was the whole reason

**Found 2026-08-24 from the site asking one question** - *"why does it take so long to open a
clip and display it?"* - **and fixed the same day.** The player was doing nothing wrong and the
server was doing nothing wrong; the file was the wrong shape to serve, and it had been since the
first clip was ever recorded.

### The measurement, which is the whole diagnosis

Reproduced against a scratch site with a copy of the exact clip in the site's screenshot -
cam-17, 10m00s, 4096x1944 H.265, 259 MB:

```
  the clip as recorded (fragmented MP4)    32,750 ms to loadedmetadata
                                           ~495 HTTP range requests, every one aborted
  a cam-25 H.264 clip, 4 min, 124 MB       10,248 ms - structural, not the codec
  the same cam-17 bytes, remuxed -c copy        19 ms
```

Over **loopback, from a local SSD** - so no network and no disk is in that half minute. A clip is
recorded as fragmented MP4 so a power cut costs one fragment and never the file, which stays
right. But an fMP4 has no sample table and no `sidx`: it is ~600 `moof`+`mdat` pairs, one per
GOP, and a browser's demuxer has to visit every one of them to build its picture of the file -
and over HTTP each visit is its own aborted range request. The player deliberately paints nothing
until `loadedmetadata` (that is when it seeks to the trigger), so the whole cost lands in front
of the first pixel. The black picture reading *"measuring…"* is the walk in progress.

**The cheap fix is measured dead, which is worth keeping so nobody retries it.** Patching the
real duration into `mvhd`, `tkhd` and `mdhd` at close - the fields written as 0 because the
length is unknowable while recording - changes nothing: 50.5s and 59.1s on the two patched
variants. The walk is not duration-driven; the fragmented layout itself is what the demuxer
refuses to trust unseen.

### The fix: a closed clip is rewritten into an indexed MP4, in the background

`ClipRemux`, called from the one `CloseClip` both close paths share. A stream copy - the encoded
bytes are the camera's own before and after, the same handling the export path established - into
a plain MP4 whose index lets the browser open it without reading it all.

The decisions in it, each measured or paid for:

- **Off the frame loop, one at a time.** A close happens on the loop feeding the pre-roll
  buffer, and a multi-second ffmpeg there stalls the camera it just recorded. Closes enqueue; one
  worker drains; a dusk that closes six clips at once still runs one ffmpeg.
- **moov at the end, not `faststart`.** Faststart rewrites the whole file a second time to move
  the index to the front, and buys 13 ms (19 against 6, measured in the browser). Not worth
  doubling the disk writes; a range-serving endpoint makes a trailing moov two extra requests.
- **Temp beside the clip, swapped in one `File.Replace`.** The temp name can never end in
  `.mp4`, so the archive can never list a half-written remux. The swap retries briefly for a
  viewer holding the file open, then gives up cleanly - **every failure leaves the fragmented
  original exactly as it was**, slow to open and never lost.
- **The read-back compares the rewrite against the original file's own duration, never the
  recorder's wall clock** - and the first version got this wrong in a way the fleet caught
  within three clips. A file's duration is the sum of its RTP-derived sample durations; the
  recorder's length is arrival time; and on cam-25 the two disagree by **63.3s against 60.0s on
  one sixty-second clip** - the Reolink bursty-clock fact seen from yet another angle. File
  against file is the same instrument twice and can be tight; the first version compared clocks
  that genuinely differ and refused three perfectly good rewrites in a row.
- **G.711 audio needs the mov muxer.** FFmpeg's mp4 muxer refuses to stream-copy pcm_mulaw
  ("codec not currently supported in container") even though ISO-BMFF has the sample entry and
  `Fmp4Writer` writes it. The mov muxer - the same box family - accepts it, so mp4 is tried
  first and mov is the fallback. Measured both. On this fleet audio is off everywhere, so the
  fallback waits for the first camera a site opts in.
- **A held clip is never rewritten.** A hold is a promise the footage is preserved as it stands;
  rewriting its container afterwards is not this worker's call, however identical the bytes.
- **Shutdown drains, bounded.** The clips closed at shutdown are the ones somebody is most
  likely to open next, so `run` waits up to 15s for their indexing before the summary - bounded,
  because a stop that hangs on a remux is worse than a clip that opens slowly.

### Verified by recording, and by the check catching a real refusal first

**789 self-test checks**, up from 770. The new ones pin the parts whose failure would be silent -
the temp name, the stream-copy-only command (a tripwire against somebody "improving" it into a
transcode), the held-clip refusal, the read-back in both directions including the measured 63.3/60.0
case, and the whole failure path driven through the real queue with an ffmpeg that cannot start:
original byte-for-byte untouched, no temp left, and a log line rather than silence.

Then the real recorder, against cam-25 on a scratch site: three clips cut, **every close followed
by `clip: indexed … for playback (0.2s)`** - including the one closed at shutdown, which is the
drain working. The rewritten clip decodes at **241 frames written, 241 decoded, zero errors**, and
the browser opens it in **21 ms** where the same camera's fragmented clip took ten seconds.

### And then the site asked the right next question: what about a forced reboot?

The queue only ever hears about a close it witnessed, so a power cut, a hard kill or a crash
mid-rewrite leaves clips that never get their index - and nothing about them announces itself.
**Built the same day, in two pieces sharing one implementation:**

- **The fragmented state is read off the file, never remembered.** `ClipRemux.IsFragmented`
  walks a file's top-level boxes for a `moof` - a few reads and seeks, no ffmpeg - so the
  question is answerable for any clip however it came to be, including one truncated mid-write
  by the power cut itself. Anything unreadable answers false: unsure means leave it alone.
- **A starting recorder catches up by itself.** `run` surveys yesterday's and today's folders
  and queues whatever a previous run left fragmented onto the same worker as ordinary closes -
  so after a reboot the orphans are fixed within seconds of the recorder coming back, with
  every rule (holds, read-back, failure-keeps-original) unchanged because it is the same code.
- **`reindex [camera] [--days n] [--apply]` is the tool for everything older** - the deep
  archive, and anything stranded further back than the catch-up looks. Dry run until `--apply`,
  the same shape as retention: rewriting an archive of evidence happens at somebody's
  instruction, never as a side effect. It refuses `--apply` outright when this account cannot
  start ffmpeg, rather than discovering that on the first file.

**Verified by killing it, not by reading it.** A scratch recorder on cam-25 was `taskkill /F`'d
25 seconds into an open clip. The orphan: 18 MB, no sidecar, fragmented. `reindex`'s dry run
found exactly it and nothing else; a restarted recorder then healed it **by itself, one second
after starting** - *"1 clip(s) from an earlier run are still fragmented - indexing them in the
background"* - and the repaired file decodes at **128 frames, 33.8s, zero errors**: everything
up to the last complete fragment, now behind an index. The truncation cost the fragment in
flight, exactly as fMP4 promises, and the rewrite kept the promise's proceeds. `--apply` was
driven separately against a deliberately re-fragmented clip: found, rewritten, 241 of 241
frames, zero errors. A clip written to in the last minute is always left to its own close, so
the sweep and a running recorder cannot race over the same file.

**The catch-up's first real outing quietly proved itself twice over**: at startup it found and
indexed the clips the *first, too-strict* version of the read-back had refused hours earlier -
recovery recovering from the recoverer's own earlier bug, unplanned and exactly the job.

### Deployed the same afternoon, and the whole archive was converted at the site's instruction

**Deployed 2026-08-24 at 14:00** - recorder stopped cleanly in ~2s, heartbeat back in ~6s of not
recording, the verify step reading *"the running recorder is the build just installed (300436d)"*,
14/14 armed and detecting, certificate unchanged. Then the archive, in the two halves the design
splits it into, and the numbers are worth keeping:

```
  before        9,974 of 10,054 clips fragmented - 371.94 GB, the entire archive
  the catch-up  ~4,500 clips / ~165 GB rewritten BY THE RECORDER ITSELF in its first hour,
                unprompted - the startup catch-up covering yesterday and today
  reindex       5,328 more rewritten by 'reindex --apply', ~35 minutes
  after         107 fragmented clips remain, and every one is deliberate
```

**The 107 refusals are the read-back earning its keep on its first big outing.** All of them are
cam-17, 2026-08-19 and -20 - **the soak-era parameter-set-bloat clips** this file already records
as files FFmpeg's concat demuxer cannot join. Their rewrite comes out unreadable (*"No start code
is found"*, verified by hand on one), the read-back catches it, and the playable original is kept:
a 1,205-frame original decodes perfectly while its rewrite decodes nothing. They stay fragmented,
slow to open, and intact - and their own 14-day clock retires them around 2026-09-02.

Spot-verified across the converted archive: random rewritten clips on three cameras decode at
exactly their sidecar's frame count with zero errors (the one stderr line found was the documented
null-muxer dts rounding on clock-repair-era Reolink footage, present on the original too). The
recorder ran at 14/14 armed and detecting throughout the whole conversion.

**One operational note from the orchestration**: the wait-for-the-catch-up poll was written to
wait for *zero* fragmented clips in yesterday+today, and that condition can never be met right
after a deploy - the handful of clips closed in the final minute before the restart are skipped
as "open" by the catch-up's scan and stay fragmented until the next restart or a sweep. A stable
count over several polls is what "catch-up finished" actually looks like.

### What is deliberately not done
- **A clip still being written stays fMP4 and still opens slowly.** That is the truncation
  safety doing its job; it is indexed the moment it closes.
- **Continuous segments are not remuxed.** Short files, few fragments, tolerable to open - and
  this fleet keeps none.
- **What it costs**: each clip is written twice - once by the recorder, once by the remux -
  which at this site's ~96 GB/day of clips roughly doubles the clip tier's write volume on `V:`.
  Sequential I/O on a surveillance drive rated for exactly this, and the trade for an archive
  that opens instantly; said here so nobody discovers it in a disk-activity graph.

### Nothing on the live installation was touched

Every measurement and the recording run went through a scratch site via `OPENTRUEVIEW_CONFIG`
with its own footage root and account store; `opentrueview.json` is unchanged since the site's
own 20:28 edit, and the recorder (pid 15796, build `00efc7f`) ran at **14/14 armed and
detecting** throughout. One honesty note: the scratch site's sign-in page auto-redirects to the
wall, which twice briefly opened viewing sessions against the real fleet before being navigated
away or stopped - transient, closed, and recorded here rather than glossed.
## Two writers of the config could lose an update, and only the loud half was ever visible

**Built 2026-08-24, and it is the thing the section below deliberately left open.** Every surface
that changes a setting does `Load()`, modifies, then `Save()` - the settings page, the wall's new
reorder control, `config set`, the object detector panel. Two of those at once break it **two
ways, and only one of them says so.**

The visible one was measured the day before by holding an arrow key on the wall: two POSTs to
`/api/cameras/order` landed together and the second answered **500**, *"the process cannot access
the file 'opentrueview.json' because it is being used by another process"* - two `File.Replace`
calls on one target.

**The invisible one is worse and is the whole reason this was worth building.** Two
load-modify-saves that interleave **both succeed**, the second write wins whole, and the first
change is simply gone while its response cheerfully reports the order it computed.

### Why the obvious repair is exactly backwards

Retry the replace on the sharing violation, the way `EventLog` already retries an append. It looks
right and it is the wrong answer: **a retry converts the loud failure into the silent one.** Both
writes succeed, one of them means nothing, and nothing anywhere says which. A 500 at least tells
somebody.

An append has no such problem - two appends both belong in the file - which is why the same
technique is correct in that class and wrong in this one. Worth keeping as a rule: *a retry is
safe where the two writers do not overwrite each other, and is a lost update everywhere else.*

### Two mechanisms, because they answer different questions

| | |
|---|---|
| **a lock file beside the config** | makes the whole load-modify-save atomic, so the interleave cannot happen at all and neither can the collision |
| **a stamp taken at `Load`, checked at `Save`** | catches the paths that genuinely cannot hold a lock for their whole span, and refuses them |

**The lock prevents; the stamp detects.** Anything going through `ConfigWriter.Update` never sees a
conflict, because its read is inside the lock. Anything that does not is at worst **refused**, and
never silently discarded.

**It has to be cross-process, and that is the half an in-process lock cannot do.** `config set`
writes this file from another process entirely, so a `lock` statement would close the case between
two browser tabs and leave the case between a browser and a console wide open - which is the case
this site is most likely to meet, because that is how it is mostly administered.

### Four things in it that are decisions rather than detail

- **The stamp is content, not mtime.** The whole class of failure is two writes inside a few
  milliseconds, and filesystem timestamp granularity is coarser than that on several of the
  filesystems this runs on - so an mtime stamp would agree with itself in **exactly the case it is
  being asked about**. It is hashed from the very bytes that are then parsed rather than by
  re-reading the file, or a save landing between the two would leave the instance carrying a stamp
  for content it does not hold.

- **The lock is its own file and is never read, written or deleted.** Locking the config would be
  wrong twice over: `File.Replace` needs the target free, and a file held exclusively while it is
  written is a file nothing else can read - the lesson the soak taught about the recorder holding
  its own footage open. **Deleting it would be wrong quietly**: on Unix the lock belongs to the
  inode, so a process that removed it and made another would hold a lock nobody is contending for.

- **Nothing is ever left stale.** It is an ordinary exclusive file handle, so the OS releases it
  when the handle closes, **including when the process holding it dies.** No owner recorded, no
  expiry to get wrong, nothing to clean up after a crash. And it is bounded at ten seconds rather
  than waited on for ever, because a settings page that hangs is worse than one that says the file
  is busy.

- **`Load` now shares for read and delete**, so reading the config can never be the reason
  somebody else's `File.Replace` fails. That was the only remaining way a *reader* could produce
  the sharing violation, and it is fixed by not holding the file rather than by retrying.

**It is per config rather than per machine**, so two sites under different `OPENTRUEVIEW_CONFIG`
paths do not queue behind each other and two processes on one site do. Same invariant every other
file here follows by resolving beside the config.

### The slow paths do their slow work outside the lock and splice the result in

Two things on this page cannot be wrapped: **adding a camera probes it over the network first**,
and **an encoder write takes about twenty seconds** against the camera with `--verify`. Holding a
cross-process lock across either would stall every other writer on the site, including a console
somebody is typing at.

So they probe outside the lock and then splice **their one result** into a config re-read inside
it. That is strictly better than refusing them: it never throws away the operator's slow work, and
**it never clobbers whatever else was edited during those twenty seconds** - a rename, a detection
zone - which writing the whole stale config back would have done while reporting success.

`config passwd` gets the same treatment for a different reason: its prompt is **a person typing**,
and the lock is taken after it rather than around it.

### What each surface does now

| | |
|---|---|
| the nine web endpoints that write | `ConfigWriter.Update` - read, change and write inside one lock |
| `config set`, `order`, `disable`, `reset`, `remove`, `passwd --rescope`, `config ai` | `ConfigWriter.Hold()` at the top - one line, because these print as they go and folding them into a lambda would be a large restructure of code that works |
| `config add`, `add-subnet`, `rescan`, `tune` | the stamp only, because each is minutes of network work. Refused rather than lost, with one clear line and exit 1 |

**`config tune` is deliberately not lock-held**, and that is the same judgement the encoder
endpoint makes: twenty seconds of measuring a camera is not twenty seconds to stall the site for.

### Verified by driving it, not by reading the diff

**782 checks**, up from 759.

| | |
|---|---|
| **8 concurrent `config set` processes, before** | **1 landed, 7 refused** - safe, and not the same as right |
| **the same 8, after** | **8 of 8 landed, zero refusals, exit 0 throughout** |
| **16 concurrent web requests** across `/api/cameras/order` **and** `/api/cameras/{id}` | all 200, and **every one of the 8 renames survived the 8 reorders** |
| the 500 that started this | gone - eight simultaneous reorders, no collision |
| **another process holding the lock** | `/api/cameras/order` waits **10.1s** and answers **503**, with the file untouched and the body in the same `{errors:[...]}` shape every page already renders |
| the lock file | zero bytes, beside the config, and no `.tmp` left behind |

**Pinned apart, and both halves broken on purpose** - which is the point of having two mechanisms
rather than one:

```
  stamp check deleted    fails EXACTLY the two interleave checks - and the detail reads
                         "21 days", the lost update actually happening - while all 21
                         others pass, including the 16-writer concurrency one

  the read in Update     fails EXACTLY the two concurrency checks: 16 writers all
  moved outside the      "succeed", 31 of 46 increments land and 1 of 16 name changes,
  lock                   with no exception anywhere. The silent failure, reproduced
```

### One thing written down because it is currently unreachable

**The 409 mapping in the web app cannot fire today**, and saying so is better than leaving somebody
to wonder why it never appears. It is for a config saved *outside* `Update`, and no endpoint does
that any more - both slow paths splice instead. It stays because `Save()` is still the obvious
thing for the next endpoint to reach for, and it should fail as a clean 409 rather than a 500. The
console keeps four genuine users of it.

### Nothing on the live installation was touched

`opentrueview.json` unchanged since the site's own 20:28 edit, `users.json` since 10:27, and **no
lock file beside the live config** - every check ran against a scratch site through
`OPENTRUEVIEW_CONFIG`, with its own footage root and its own account store. A `taskkill` aimed at
the scratch web app took only that one; the live recorder and web app were left alone, and report
no start time from an ordinary console, which is the SYSTEM-ownership fact this file already
records.

**And the documented build fault caught me once**: the scratch web app held
`OpenTrueView.Probe.dll` open in the web project's output, so a clean rebuild failed with MSB3021
- a deployment problem wearing a compiler's clothes, exactly as recorded. Stop the scratch app
before rebuilding.

## The wall can be rearranged, and posting what it draws would have moved what it does not

**Built 2026-08-24, and it is backlog item 4** - the one that was in the position item 3 was in
yesterday morning: pure code with the design already decided. Drag a tile and the fleet is
reordered, for everybody, on every page.

**There is one order and this writes to it.** `config order`, the arrows on the settings page and
this all POST the same list to `/api/cameras/order`, and the wall, the archive, the review picker,
the health page and `config list` all render that list without sorting it. The backlog named the
other honest answer - an arrangement remembered in this browser - and it is the second source of
truth this project already paid to remove once, when `config list` ordered by id and disagreed
with five surfaces invisibly. A wall that disagreed with the archive about which camera is second
is that fault with a nicer excuse.

### The finding: the wall draws part of the fleet, and the endpoint takes a prefix

`OpenTrueViewConfig.Reorder` puts the ids it is given **at the front** and keeps everything else in
the order it already had. That is deliberate, documented and load-bearing - `config order cam-32 1`
sends one id - and the settings page never met it, because that page renders every camera and
posts every id.

**The wall renders `cameras.filter(c => c.enabled)`.** So posting the whole of what it draws is a
*partial* list to that method, and every disabled camera goes to the end of the fleet as a side
effect of dragging one tile. Nothing on screen would say so, and **on this site nothing ever
would**, because all fourteen cameras are enabled.

Measured rather than argued, on a scratch copy of the live config with `cam-24` disabled at
position 5, by posting the drawn list exactly as the naive implementation would have:

```
  before   cam-32 cam-17 cam-21 cam-22 [cam-24] cam-23 cam-26 ... cam-25 cam-31
  after    cam-32 cam-17 cam-21 cam-22  cam-23  cam-26 ...       cam-31 [cam-24]
```

**Slot 5 to slot 14, from a drag that meant to move one tile.** So `arrange.order()` deals the
drawn ids back into the *enabled slots* of the whole fleet and leaves the disabled ones exactly
where they are - a camera somebody switched off stays where they left it in the settings page's
list. Driven through the real drag afterwards: `cam-24` is still slot 5 in the config, and the
`cameras-reordered` entry names all fourteen.

**The self-test pins the behaviour rather than the compensation**, because the compensation is
JavaScript and the trap is not: `Reorder(["a","b","d"])` on a fleet of four must read `a,b,d,c`.
Anybody who later "fixes" the prefix into a stable sort breaks `config order` and the check says
so. **759 checks**, up from 758.

### A mode, not a drag threshold - and the conflict the backlog warned about was not there

The backlog entry said the wall already binds a drag through `zoom.js`, so a drag would mean two
things depending on where it started, and that this had to be settled before writing the reorder.
**It was worth going and looking rather than reasoning about**: `zoom.js` is bound to `#zoomPic`
inside the expanded dialog and has never been bound to a tile. Wheel-over-tile and drag-over-tile
were already nobody's gesture. That is the same resolution the wheel and the review timeline
reached - by which element the pointer is over, never by a guess.

**The real conflict is one element along**: a tile is a `<button>` and clicking it expands. Telling
a drag from a click by how far the pointer travelled means an admin who twitches while clicking
silently reorders the property and signs the audit entry for it. So it is a mode: with **Rearrange**
on, a tile moves and does not expand; with it off, it expands and does not move. Both directions
driven.

**It is also what makes the control honest about what it is.** The order is written to
`opentrueview.json` and recorded in the log; that is not the sort of thing a page should let
somebody do by accident on the way to looking at a camera.

### Nothing is re-rendered to move a tile, and that is the whole cost argument

Rebuilding the wall - which is what the settings page does after every save, by re-reading - would
drop and reopen **fourteen RTSP sessions and fourteen snapshot pollers** in order to change the
order of some divs, against cameras that are also recording the property. This file's whole
account of the live wall is that a session per camera is the budget worth defending.

So the tiles are **moved**, not rebuilt. That rests on a property worth measuring rather than
believing: a media element's removal steps are queued to a stable state and then check whether it
is *still* out of the document, so an `insertBefore` that lands in the same task never reaches
them. Driven on the live fleet, one drag:

| | |
|---|---|
| DOM moves during the drag | **8** |
| tiles on video before / after | **13 / 13** |
| `error`, `emptied`, `pause`, `stalled` on any tile | **none** |
| every tile's `currentTime` advanced | **yes** - ten of thirteen by 3.42s over 3.42s of wall clock |

The other three advanced by less, and that is the three Reolinks rather than the drag: a control
window with no drag at all shows the same tiles advancing in bursts, which is the stopped-RTP-clock
fleet fact this file already records, seen from the browser end.

`render()` is callable twice now, because the save path can reach it - it clears the old tiles'
timers and stops their sockets first, or their pollers go on firing at elements that are no longer
in the document. `boot()` guards its own interval for the same reason.

### What driving it found, which reading it would not have

**Two saves a keypress apart, and the second one 500s.** Three arrow presses fired three POSTs;
two of them landed together, and the second answered
*"The process cannot access the file 'opentrueview.json' because it is being used by another
process"*. Each request does `Load()` then `Save()`, and `Save` writes a temp file and calls
`File.Replace`; two of those at once collide on the target.

**Fixed where this feature caused it**, which is the page: one request at a time, and one more
queued at most. Every post carries the whole order, so a second one started while the first is in
the air says the same thing twice - the queued one carries no order of its own and reads the DOM
when it runs. Three presses now produce **two** posts and no error, and the last one carries the
final order.

**And the fix immediately produced a second bug, which driving it also found.** `post()` ended
with a line marked *"should never fire"*: if the stored order is not the one on screen, re-render.
With a queued save the wall is legitimately **ahead** of the config - that is what the queue is
for - so the first save came back, found the screen two moves further on, and rebuilt the wall in
the stored order, undoing them. Measured: three presses moved a tile three places and it came back
one. It now asks whether anything is still owed rather than whether the screen matches.

### ~~What is deliberately not fixed here~~ - fixed 2026-08-24, and why a retry would have been the wrong answer

**Built the next day - see "Two writers of the config could lose an update" at the top of this
file.** It went the way this entry said it had to: a lock file beside the config so the whole
load-modify-save is atomic and cross-process, plus a content stamp for the two paths that cannot
hold a lock for their whole span. **8 concurrent `config set` processes go from 1 landing to 8.**
The reasoning below is kept because it is why the obvious repair was not taken.

**Two concurrent writers of `opentrueview.json` could collide**, and worse than colliding they
could lose an update: two requests that each `Load()`, modify and `Save()` interleave, the second
write wins whole, and the first change is gone while its response cheerfully reports the order it
computed. That is reachable from every endpoint that saves the config, not only this one, and it
is older than this feature.

**The obvious remedy - retry the replace on a sharing violation, the way `EventLog` already
retries an append - is the wrong one here, and that is the interesting part.** A retry converts a
loud refusal into a silent lost update: both writes succeed, one of them means nothing, and
nothing anywhere says which. A 500 at least tells somebody. The real fix is serialising
load-modify-save, and it is not an in-process lock either, because `config set` writes the same
file from another process. Written down rather than half-done - **and then done, the next day.**

**What this feature contributes is that it can no longer cause it.** An arrow key held down is one
request at a time; it was the only new way in.

### Verified by driving it against the live fleet, not by reading the diff

Against a scratch copy of the live config, its own footage root and its own account store, with
`cam-24` disabled at position 5 so the slot logic was exercised rather than assumed:

| | |
|---|---|
| a real drag, through the real pointer handlers | `cam-32` from last to first, the config agrees, and the entry names all fourteen |
| **the disabled camera** | **still slot 5** in the config after every one of them |
| **the naive implementation, run on purpose** | slot 5 to slot 14 - the trap, measured |
| three arrow presses | **two** posts, no 500, the tile three places along and the config agreeing |
| a refused save (403) | the wall is put back to **what the config holds**, not to what the gesture started from, and says which |
| Escape mid-drag | the tile goes back, the release that follows does nothing, **no post at all**, and the mode stays on |
| Escape with no drag | the mode goes off |
| a click while arranging | does not expand |
| a click with the mode off | expands, on the right camera |
| a drag with the mode off | changes nothing and marks no tile |
| arrows with the mode off, or with the button focused, or at either end | nothing |
| **as an operator** | no button, no wrapper, 13 tiles still drawn, the endpoint **403**, and a drag changes nothing |
| `render()` twice | 13 tiles not 26, old elements detached, old sockets stopped |
| the explanation dialog | three paragraphs, `config list` as code, and **fourteen cards' worth of tiles still drawn** - the backtick tripwire, counted rather than assumed |
| contrast, computed in all three themes | ring on tile **4.10-11.46**, the ok line **5.22-13.24**, the refusal **5.81-8.19**, the hint **8.90-17.94** |
| at 375px | the controls wrap to three rows, nothing off the right edge, and the page does not scroll sideways |
| console | no errors across any of it |

**The mode is stated in words as well as in colour**, which matters more than the ring: turning it
on writes *"Drag a tile to move it, or focus one and use the arrow keys. This is the order every
page shows, not an arrangement for this browser."* under the controls. The inset ring is a hint,
and it is drawn at 45% over live video, so the ratio above is the token against the tile ground
rather than the composited edge - honest to say, and the reason the sentence exists.

### Two honest gaps

- **Nobody has looked at it.** The browser pane still would not composite, so every check above is
  structural or numerical, exactly as the settings-page split was two commits ago. What is
  unverified is the aesthetic, and it is one glance to settle.
- **The drags were dispatched as `PointerEvent`s from the page** rather than by a mouse, because
  the same non-compositing pane makes coordinate clicks unavailable. They go through the real
  handlers and `elementFromPoint` does a real hit test, so the logic is driven rather than
  simulated - and it exercises the uncaptured path for free, since `setPointerCapture` throws on a
  synthetic pointer id, which is the case `zoom.js` already had a comment about.

### Nothing on the live installation was touched

`opentrueview.json` and `events.jsonl` are unchanged since the site's own 20:28 edit, `users.json`
since 10:27, and the recorder (pid 18036) ran at **14/14 armed and detecting** throughout. Every
verification ran against a scratch site through `OPENTRUEVIEW_CONFIG`, with its own footage root
and its own account store, and the live wall is still serving the old page because the live web
app was never restarted. A `taskkill` aimed at the scratch web app killed only that one and left
the SYSTEM-owned live process alone, again.

## The settings page is seven tabs, and splitting it found a link that had never worked

**Built 2026-08-24, and it is backlog item 3** - the one the site asked for that was pure code with
no decision outstanding. The page was one slab: storage, recording defaults, **fourteen camera
cards**, accounts, start-up, the object detector and the log, in that order.

**Measured before touching it, because "it is long" is not a number:**

```
  cameras     62,430 characters   87 %       312 inputs, 213 buttons
  detector     3,292               5 %
  storage      2,058               3 %
  autostart    1,452               2 %
  accounts     1,111               2 %   <- reaching this meant scrolling past all of the above
  recording      783               1 %
  history        227               0 %
```

**Accounts is 1.6% of the page and sat behind 87% of it.** That is the whole item, and it is why
"cameras" is the tab that has to be good - it is not one panel of seven, it is six sevenths of the
page.

### The mechanism is the DOM, so the two halves cannot drift

Nothing anywhere holds a list of the seven names. A `<section>` is a tab because it carries
`data-tab`, and a button opens it because it carries the same one - so a panel added next year is
a tab by having the attribute, and **cannot be added to one half and forgotten in the other**.
That is the same argument as `LiveTunable.Keys` being the vocabulary both `config set` switches
dispatch through, and as `Auth.UndecidedEndpoints` checking for an absence rather than trusting a
list.

**The hash is the selector**, so the deep link works by construction rather than by a special
case: `#cameras`, `#accounts`, `#storage`. An unknown hash **falls back to the first tab rather
than showing nothing** - a settings page that renders empty because somebody kept a stale bookmark
is indistinguishable from one that failed to load.

**`#log` is deliberately not a tab name.** It is what `/log.html` has redirected to since the log
moved onto this page, it is in this file and in commit messages, and it means *open the log*
rather than *show the History panel*. So it selects History **and** opens the dialog, which is
exactly what it did when the page was one slab. Driven both ways: `/log.html` still lands on an
open log, and so does `/settings.html#log`.

**`replaceState`, not `location.hash`.** A tab is which panel is on screen, not somewhere the
browser went. Assigning the hash would stack seven entries behind the Back button and stop it
doing the one thing anybody expects, which is leave. Measured: `history.length` is **unchanged
across all seven clicks**, and the URL still names the panel, so it is still a link somebody can
send.

### The trap this page has twice been killed by was already disarmed

`section{display:flex}` is in this page's own `<style>`, and **a rule that sets its own `display`
beats the browser's `[hidden]{display:none}`** - which is exactly the fault that left the wall
captioning fourteen good pictures *"no picture"* on 2026-08-21. Hiding six of seven sections would
have hidden nothing at all.

It works because that session's fix was `[hidden]{display:none !important}` in `theme.css`, and
`!important` beats a plain rule whatever the specificity. **Verified rather than assumed**: a
hidden section computes `display:none` and measures 0px tall while the shown one computes `flex`.
A guard written for one page paying off on another, three days later.

**The other two documented traps were checked before rendering**: no backticks in any `data-info`
(that has emptied this page of all fourteen cameras twice), and every class used is defined -
`.tabs` here, `.hint`, `.row` and `.panel` already.

### And the cross-page link had never worked

`machine.html` has linked to `/settings.html#autostart` since that panel was built, and **there
has never been an element with `id="autostart"` in this page** - checked against the commit before
this one as well as after. So the link landed at the top of the settings page and scrolled
nowhere, and it *looked* like it worked because the panel was visible further down the slab.

**Tabs would have made it worse rather than exposing it**: a merely imprecise link becomes one
that lands on Storage with the start-up panel hidden entirely. So the tab takes the name the link
already uses - **the token is `autostart` and the label is "Starting up"** - which is the split
this file already draws between the name a person reads and the name a machine matches on, and it
is what `config autostart`, `/api/autostart` and the `autostart-changed` slug all spell it.

Verified by clicking the real link on the real machine page: it now lands on the start-up panel,
which it has never done.

### A number written where nobody could read it

Found while moving the log card. `#logsummary` - *"12 entries of 40"* - was updated by `renderLog`,
which only ever runs **while the dialog is open**, and the element sat on the page **behind the
modal backdrop**. So it was only written when it could not be seen, and once the dialog closed it
kept a stale count of the last filter.

Harmless, latent, and the smallest possible instance of this file's oldest shape. It is in the
dialog head now, beside the search box that changes it - measured on screen at *"2 entries of 4"*
while filtering.

### The tab labels are the page's own eyebrows

**Storage, Recording, Cameras, Accounts, Starting up, Recognising things, History** - taken
verbatim from the `class="eyebrow"` already above each panel rather than shortened for the bar. A
tab that says something the panel it opens does not is a second vocabulary for one thing, which is
the same reason a refusal quotes the label rather than describing the control.

**The bar wraps rather than scrolling sideways.** A horizontally scrolling tab strip hides tabs off
the right edge with nothing to say they are there, and a settings page that conceals where the
accounts live is the footage-that-cannot-be-found fault in another costume. Measured at 375px: it
wraps to **three rows, no tab off the right edge, and neither the bar nor the page scrolls
sideways**.

### Verified by driving it, and the tripwire held

| | |
|---|---|
| **the documented tripwire** | **14 cards, 336 inputs** - the count this page has twice rendered as zero |
| all seven tabs, clicked | exactly one panel visible each time, hash correct each time |
| `history.length` across those seven | **unchanged** |
| `[hidden]` against `section{display:flex}` | `display:none`, 0px, while the shown panel is `flex` |
| `#log` and `/log.html` | dialog open, History underneath, count readable **inside** it |
| `#accounts` cold | that panel, with the real account in it |
| `#somethingstale` | falls back to Storage rather than a blank page |
| `hashchange` while open | follows, so Back and Forward work |
| **machine.html's real link** | lands on the start-up panel, which it never did |
| **a camera card saved through the tabs** | writes the config *and* the `camera-disabled` entry from the commit before |
| contrast, computed in all three themes | selected **13.31-19.68**, unselected **4.88-11.42**, all clear of 4.5 |
| console | no errors across any of it |

### One honest gap

**Nobody has looked at it.** The browser pane would not composite, so every check above is
structural or numerical rather than a screenshot - which is the stronger kind of evidence for
"exactly one panel is visible" and the weaker kind for "it looks right". The contrast ratios are
computed from what the browser actually rendered, so the palette is measured rather than eyeballed;
what is unverified is the aesthetic, and it is one glance to settle.

## Disabling a camera was silent on both surfaces, and it is the entry that outlives its evidence

**Built 2026-08-24, and it is the gap the session before this one found and deliberately left
open** - the only item on the handover list that was unambiguously code. `config disable` and the
tick-box on the camera card both take a camera out of service, and **neither wrote anything at
all**.

### Why the sweep the day before could not have found it

The five entries above were found by **counting every slug against the files that write it**, and
that count works by spotting asymmetry: the settings page wrote `camera-added` and the console did
not. This one has no asymmetry to spot. **Both surfaces were silent, so the slug did not exist,
so there was nothing to count.**

That is worth stating as its own rule rather than as a footnote, because the previous session's
own closing line - *sweep the class rather than repairing the instance, and the cheap way to sweep
is to count* - is exactly what does not work here. **A count finds drift. Only asking what else
meets the criterion finds symmetric silence**, and the criterion was written down in `EventLog`
years of sessions ago: the handful of things that are *hard to reconstruct afterwards*.

### It meets that criterion harder than the removal beside it does

This is the part that turned "worth deciding on" into "worth building", and it is a consequence of
the two decisions the last session wrote up rather than a new one:

| | what happens to the footage |
|---|---|
| **removed** | retention only sweeps a directory whose camera is **configured**, so the tree stops being expired and sits there for ever |
| **disabled** | still configured, so retention **goes on expiring it** while nothing ever refills it |

So a removed camera leaves its own evidence behind - the tree is a record that the camera existed.
**A disabled one does not.** On this site's 14-day clip policy, a fortnight after somebody unticks
that box there is no footage, no folder worth opening, and nothing anywhere on the site to say the
camera was ever recording. **The log line is the only thing left**, which is as cleanly inside that
criterion as anything this log carries.

Both halves are read off the code rather than assumed: `Retention.cs:208` checks `config.Cameras`
and never `Enabled`, and `RunCommand.cs:224` is the only place `Enabled` gates what is recorded
(display and autostart-judgement code filter on it too, which changes no recording decision).

### And the console had a second fault four lines away

`config disable cam-32` and `config set cam-32 enabled false` are **the same edit in the same
file**, and they behaved differently: the second ends in `NoteIfRecording` and the first ended in
nothing. So one spelling warned that a running recorder had not been told and the other did not -
the same one-fact-two-surfaces shape found three times this week, this time **between two verbs on
one surface**, which is the shortest distance it has yet drifted.

**It is the worse of the two to be silent on**, because `disable` reads as an instruction that took
effect. It has not: `ApplyLiveSettings` builds its plans once, so a running recorder goes on
recording a camera that has just been disabled, exactly as it goes on recording one that has just
been removed. `enabled` is correctly `NeedsRestart` in `LiveTunable`, so the judgement existed all
along and one of the two call sites never asked for it.

```
  cam-32 is now disabled.
  Its footage stays on disk and retention goes on expiring it on the ordinary clock,
  so in 14 day(s) there will be none of it left.

    ! A recorder is running (pid 18036) and is still using the settings it
      started with. Restart it for this to take effect.
```

**The footage sentence is new and is on neither surface anywhere else.** It is the clause that
distinguishes this from `config remove`, whose own note says the opposite - *"stops being
expired"* - and the retention figure is read from the config rather than written down, so it says
14 here and whatever is true elsewhere.

### What the entry deliberately does not say

**That recording stopped.** It did not, and the settings page asserting exactly that in a
confirmation dialog is the fault found the day before this one. The restart belongs to the
surfaces, which say it while somebody is deciding; what belongs in the log is the standing change,
timestamped when the decision was made rather than when a recorder next happened to be restarted.
The self-test pins the negative, the same way the `camera-tuned` check pins *not*
`System.Collections`.

**Two slugs rather than one with a direction in the note**, unlike `ai-changed`: the slug is the
thing filtered on, and *"when did this camera stop being recorded"* is the question somebody
actually arrives with. Same split the accounts already make between `account-disabled` and
`account-enabled`. Driven: `log --did camera-disabled` returns exactly those.

### Verified by driving all three call sites, not by reading the diff

**758 checks**, up from 751.

| | |
|---|---|
| `config disable`, no recorder | the footage sentence, and nothing about a restart |
| `config disable`, live heartbeat | names pid 18036 and says to restart it - **which it never did before** |
| the repeat | *"cam-32 is already disabled."* and **no second entry** |
| `config set cam-32 enabled true` | the other spelling, same warning, `camera-enabled` |
| **the page, through the real tick-box and Save button** | `camera-disabled`, attributed to `admin` |
| the same card saved again, tick-box untouched | **no entry** - a card posts fifteen fields and only one of them is a decision |
| all three entries, `sort -u` on the note | **one distinct line**, which is the whole argument for one writer |

**Pinned apart, and both halves broken on purpose.** Deleting the one call in `config disable`
fails **exactly the two driven checks** while all four writer checks pass; re-introducing the
removal's wording on a disable fails **exactly the two writer checks** while every driven check
passes. That is the fourth time this pairing has earned its keep.

### Two things about the verification itself

- **A copied heartbeat goes stale in sixty seconds**, and this file has now recorded it catching
  two sessions. It did not catch a third: every call that needed a recorder had the copy refreshed
  in the same command. Worth reading as the trap working rather than as it having gone away.
- **The `-o` build of the web app does not bring `wwwroot`**, so the scratch app refused to start
  and named both paths. That is `Program.cs`'s start-up refusal from 2026-08-21 doing its job on a
  case nobody had pointed it at - and it is a much better failure than the 404-everything it
  replaced, because the message said what to copy.

### Nothing on the live installation was touched

`opentrueview.json` and `events.jsonl` are unchanged since the site's own 20:28 edit, `users.json`
since 10:27, and the recorder (pid 18036) ran at **14/14 armed and detecting** throughout. Every
verification ran against a scratch site through `OPENTRUEVIEW_CONFIG`, with its own footage root
and its own account store. A `taskkill` aimed at the scratch web app reported **access denied** for
the live one and killed only the scratch, again.

## Five audit entries the console never wrote, and the removal that does not stop recording

**Found 2026-08-23 by following the previous section's own closing line** - *"when one surface
gains a judgement, the other one is where to go and look next"* - and this time by **sweeping
rather than fixing one instance**, which is what the two findings before it should have done.

Every slug in `EventLog` was counted against the files that write it. **Five are written by the
settings page and were written by nothing on the console:**

```
  camera-added        the page wrote it; config add and config add-subnet did not
  camera-removed      the page wrote it; config remove did not
  camera-tuned        the page wrote it; config tune --apply did not
  cameras-reordered   the page wrote it; config order did not
  ai-changed          the page wrote it; config ai did not
```

**So a site administered from the console left no trace of any of it.** Add a camera, retune its
encoder, reorder the fleet, configure an object detector and remove a camera again, and `log`
answers *"nothing"*. That is not a hypothetical administration style on this property - it is how
this site is mostly administered, and it is the **only** way a site can be administered before an
account exists, because the first-run form is the thing an account is created with.

It is the same fault found the day before, when `config set` recorded no retention change while
the settings page did. That was fixed **for the storage keys**, and nobody asked what else was in
the same state. The lesson is not "check the other surface" - this file already said that. It is
**sweep the class rather than repair the instance**, and the cheap way to sweep is to count.

### The wording lives once, which is the actual fix rather than five more calls

`SiteEvents` is one method per entry, called by both surfaces. Five pairs of duplicated sentences
would be five chances to drift, on a project whose oldest and most expensive lesson is that a fact
written down twice eventually disagrees with itself because each copy is right where it is read -
the post-roll default, the palette, the live-settings table.

**It found one of those before it had a second caller.** The page interpolated `TuneReport.Plan` -
a `List<string>` - straight into the note, so every `camera-tuned` entry it would ever write read
the *name of a collection type* where the change should be:

```
  System.Collections.Generic.List`1[System.String] - ignored; on the wire 1.70s keyframe spacing
```

**Latent rather than live**, because this site has never used the encoder panel, and permanent in
the audit trail if it had. Nothing would have complained. The self-test pins the negative - that
the note contains what was asked for and *not* `System.Collections` - and re-introducing the
interpolation on purpose fails exactly that check.

### And the removal is the sharp one, because two correct decisions compound

`config remove` and the page's Remove button both leave the footage alone, deliberately, and the
page has always said the first consequence: **retention stops sweeping that tree**, because it
only deletes a directory whose camera is *configured*. Neither said the second.

**A running recorder goes on recording a camera that has been removed.** `ApplyLiveSettings`
skips a plan whose camera has gone - *"adding and removing cameras needs a restart, and
half-applying that here would be the worst of both"* - which is right on its own. Put the two
together and the tree **keeps growing while nothing will ever expire it**, on a volume the drill
says fills on day 15 and where everything the space pass then takes is a motion clip.

**The settings page said the opposite in as many words.** Its confirmation dialog read:

```
  Remove cam-32 from Open True View?

  Recording stops. Its footage stays on disk and retention will no longer expire it ...
```

Recording does not stop. That is not an omission like the four above it - it is the one place in
this product that stated the reverse of what happens, in the dialog somebody reads *while
deciding*.

**And it made the remedy wrong in a way nobody would predict.** Both surfaces said *"delete the
folder by hand when you mean to"*, and while a recorder is up that cannot fully succeed: it holds
the clip it is writing open, so the delete fails on exactly the newest file. The advice is right
only *after* a restart, and both surfaces now say so in that order - and the page's note drops its
own "delete by hand" clause when a recorder still holds the camera, because two instructions in
tension is how somebody follows the wrong one.

### `RemovalNotice` is its own type, and the direction is why

Everything `LiveNotice` answers is a question about **keys** - which the recorder has been asked to
adopt, which wait for a restart. A removal has no keys. And every message on that side says a
change is **not yet** in force, while this one says the camera **still is**. That is a different
sentence rather than a case of the same one, so it is a different type - and it obeys the same
staleness rule, because unsure still counts as not running.

```
  (console)
    Removed 'cam-32' (192.168.20.32).
    Its footage stays on disk at V:\OpenTrueView\cam-32, and retention will no longer
    expire it - the camera it belongs to is no longer configured.

    ! The recorder that is running (pid 31337)
      is still writing motion clips and substream segments there, and will until it is restarted.
      Adding and removing cameras is not something a running recorder can
      be told about, so everything it writes from now on lands in a folder
      nothing will ever sweep.

      Restart the recorder first, then delete that folder by hand if that
      is what you meant.
```

**Which tier is named rather than "recording it"**, because on this fleet the answer differs per
camera and "still recording" is two very different amounts of disk.

### Verified by driving both surfaces, not by reading the diff

**751 checks**, up from 733.

| | |
|---|---|
| the console, recorder up | names the pid and both tiers; **and the log now carries `camera-removed`, which it never has** |
| the console, no recorder | the plain "delete that folder by hand when you mean to" |
| `DELETE /api/cameras/cam-32` | `recorder: { pid, writing: ["motion clips"] }` |
| the same on a camera keeping its substream | `writing: ["motion clips","substream segments"]` |
| **the page, through the real Remove button** | the confirmation no longer claims recording stops, and the result names the recorder and says to restart before deleting |
| the page, heartbeat gone | falls back to the plain note, with no recorder sentence |
| both surfaces' entries, side by side | **byte-identical wording**, because there is one writer |

**Pinned apart, and both halves broken on purpose to prove it.** Deleting the one call in
`config remove` fails **exactly one** check - the one driven through the real command - while all
fourteen writer checks pass, which is the whole argument for separating what a method says from
whether anything reaches it. That is the third time this pairing has earned its keep.

### Two things this cost me, both found by running it

- **"still is still writing"** - the sentence prepended a word the variable already carried.
  Invisible in the diff and obvious the moment it was printed.
- **A copied heartbeat went stale**, again, and the first page test correctly showed no recorder
  sentence - which looked exactly like the feature not working. It is written down in the previous
  section as a trap and it caught me anyway. **Refresh the copy immediately before the call.**

### What the sweep found that is silent on *both* surfaces ~~and is not fixed here~~ - fixed 2026-08-24

**Disabling a camera is recorded nowhere.** `config disable` and the tick-box on the camera card
both stop a camera being recorded at the next restart, and neither writes an entry. It is
symmetric silence rather than drift, so it is out of scope for a sweep aimed at drift - but *"a
camera stopped being recorded"* is squarely inside the log's own stated criterion, which is the
handful of things that are hard to reconstruct afterwards. Worth deciding on rather than
rediscovering.

**Decided and built the next day - see "Disabling a camera was silent on both surfaces" at the top
of this file.** It turned out to be the entry that *outlives its own evidence*, which none of the
five above are, and the console had a second fault sitting next to it.

### Nothing on the live installation was touched

`opentrueview.json`, `events.jsonl` and `users.json` are unchanged since the site's own 20:28 and
10:27 edits, and the recorder (pid 18036) ran at **14/14 armed and detecting** throughout. Every
verification ran against scratch sites through `OPENTRUEVIEW_CONFIG`, with their own footage roots
and their own account stores. A `taskkill` aimed at the scratch web apps reported **access denied**
for the live one and killed only the scratch - the SYSTEM-ownership fact this file already records,
useful in this direction too.

## The object detector panel never said a save needed a restart, and the site met it

**Found 2026-08-23 at about 20:40, ten minutes after the deploy, by reading the event log to see
what the site had been doing.** It had been using the settings page:

```
  20:28:18  ai-changed  admin  from 127.0.0.1  console false
            was C:\CamWatch-AI\venv\Scripts\python.exe;
            looking for person, car, truck, bicycle, motorcycle
  20:28:48  ai-changed  ... the same
```

**`bus` had been dropped from the object detector's class list**, twice, through the panel. The
page said *"Saved."* and nothing else, and **the change is not in force.** It will not be until the
recorder is restarted.

### Every key in that block needs a restart, and the one beside it does not

`SubjectWindow` is built **once**, when the run makes its plans, from the config loaded at
start-up - so the detector command, its arguments, the class list, the confidence floor, the frame
size, the rate and the window are all captured then. `RunCommand.cs:377` is the whole of it.

**What makes this worse than an ordinary omission is the key sitting next to it.** `aiMode` on each
camera card *is* live - that was built earlier the same day, and it is the one setting in this table
whose answer is per camera. So the two halves of one feature behaved oppositely:

| | |
|---|---|
| switching a camera to `observe` | *"In force now: the running recorder has been asked to pick up **aiMode**, without a restart."* |
| changing what it looks for | *"Saved."* |

Somebody reasonably concludes the second landed too. **That is the most misleading arrangement the
two halves could have had**, and it is the exact failure the live-settings table exists to prevent,
arriving through the one panel nobody had wired to it.

### The console had been saying it correctly the whole time

This is the sharp half. `config ai` ends in `ConfigCommands.NoteIfRecording()`, whose unclassified
key falls through `LiveTunable.EffectOf` to `NeedsRestart` - so the CLI has always warned. Measured
against a scratch copy of the live config, with a live heartbeat beside it:

```
  ! A recorder is running (pid 18036) and is still using the settings it
    started with. Restart it for this to take effect.
```

**One fact, two surfaces, and only one of them telling anybody** - which is precisely the shape
found the day before, when `config set` recorded no retention change while the settings page did.
Same fault, opposite surface. Twice in two days is a pattern rather than an accident: **when one
surface gains a judgement, the other one is where to go and look next.**

### What was changed

`SettingChanges.BetweenAi` is the diff, in the same file as the camera and storage diffs and ending
in the same catch-all, so a field added to `AiOptions` next year is reported under a name nothing
knows - which resolves to needing a restart. Both surfaces read it, so the console and the browser
cannot come to describe one save two ways.

**These keys are deliberately NOT in `LiveTunable.Keys`, and that is a decision rather than an
oversight.** That table's own self-test drives every key it holds through the real `config set`,
and this block is set by `config ai` and the panel instead - so putting them in would mean
inventing `config set` keys nobody uses. They rely on `EffectOf` falling through to `NeedsRestart`
for a key it does not know, which is the safe direction that fallback exists for. **It is
load-bearing here, so it is pinned**: if it ever falls through to `Live`, this panel goes straight
back to telling a site a change is in force when the recorder has never heard of it.

**And switching the tier off gets the same treatment**, which it did not before. `config ai --off`
printed *"The object tier is off. Nothing on this site is affected by it now."* - and the running
recorder still has its detectors up and its `SubjectWindow` built, and goes on classifying until it
is restarted. That was the most confident available version of exactly the wrong answer.

**One thing improved on the console as a side effect:** `NoteIfRecording` now takes the list, and
**an empty list is silence**. Saving a panel without changing anything used to warn about a restart
for a save that moved nothing.

### Verified by driving it, not by reading the diff

**733 checks**, up from 724.

| | |
|---|---|
| the console, a real change | names `aiClasses`; **and a second identical save says nothing at all** |
| `POST /api/ai`, dropping `bus` | `needRestart: ["aiClasses"]` - the one key that moved, and no others |
| the same POST repeated | no `recorder` field at all |
| **the page, through the real Save button** | *"Saved, but not yet in force: **aiClasses** needs the recorder restarted. It is running (pid 18036) and still using the settings it started with."* |

**The page needed its own fix beyond the endpoint**, and the ordering is the trap: `saveAi` calls
`loadAi()`, which replaces the panel's `innerHTML`. A message inserted before that call is thrown
away in silence - which would look exactly like this bug again while the server answered perfectly.
It is inserted afterwards, and the comment says why.

### Two things the testing itself got wrong, both mine

- **A `printf`/heredoc ate the doubled backslashes** in a JSON payload, so `"C:\CamWatch-AI\..."`
  reached the endpoint as invalid JSON and it answered **400 with an empty body** - a genuine
  binding failure that looks exactly like a broken endpoint. Chased it as far as testing the
  *pre-change* build, which failed identically and proved it was not the change. Use forward
  slashes in a Windows path in test JSON; Windows accepts them and there is nothing to escape.
- **A copied heartbeat goes stale in sixty seconds.** The first page save correctly showed no
  notice, because `LiveNotice` had by then decided the recorder was gone - which is the staleness
  rule working, and looked like the fix not working. Refresh the copy immediately before the save.

**Nothing on the live installation was touched**: `opentrueview.json` is unchanged since the site's
own 20:28 edit, its class list still reads `person, car, truck, bicycle, motorcycle`, and the
recorder (pid 18036) ran at 14/14 throughout. A `taskkill` aimed at the scratch web apps reported
killing two and left the live one alone - SYSTEM-owned processes refuse it from a standard token,
which is the same fact that made the machine panel blind and is worth knowing in the other
direction too.

### What the site should know

**The 20:28 change is saved and not in force.** Restarting the recorder applies it and costs the
same few seconds any restart does; leaving it means `cam-17`'s `observe` sidecars go on being
labelled against the old list, `bus` included, until the next restart for any reason. Neither is
urgent - `observe` changes no recording decision - but the week of sidecars that the gate decision
rests on is the thing being labelled, so it is worth doing deliberately rather than discovering
later.

## The install has always known which build it is, and nothing ever asked

**Found 2026-08-23 while starting the update path**, which is backlog item 2 and the remaining
member of the installer family. The first thing an updater has to answer is *what is installed*,
and this file's own account of that is the sharpest possible argument for why it needed building:

> The install is the **15:45 publish**, staged from **`1d5acb6`** - so `git log --oneline
> 1d5acb6..HEAD` is the honest count of what is not running, rather than a number in this file,
> **which was wrong three times and went stale once in the act of being written down**.

**That hash was already on disk, in the binaries, and had been since the first publish.** The .NET
SDK bundles Source Link and writes the source commit into `AssemblyInformationalVersion` on every
build. Read off the installed files rather than off this file:

```
  OpenTrueView.Probe.dll   1.0.0+1d5acb62901961a7da51e28d00356f4a9320e56b
  OpenTrueView.Web.dll     1.0.0+1d5acb62901961a7da51e28d00356f4a9320e56b
```

Both agree, and they agree with what CLAUDE.md says the install is - so the prose was right this
time. It was right by somebody re-deriving it correctly, which is exactly the thing that failed
three times. **A fact re-derived by a person on every reading is a fact that drifts**, which is the
same argument that put every built-in default in `RecordingDefaults` and every live-setting verdict
in `LiveTunable`, applied to the one fact the product knows about itself and had never been asked.

### The stamp is not new. The half that had to be built is the half that stops it lying

Source Link stamps whatever `HEAD` points at and says **nothing whatever about the working tree**,
so a build made over uncommitted edits reports a clean commit it does not contain. That is a number
correct about what it measured and silent about the question it is read for - this file's oldest
shape, and it would land in the one place it does most damage: a deploy comparing *installed
1d5acb6* against *staged 1d5acb6* would report nothing to do while holding edits nobody committed.

`Directory.Build.props` asks git and appends `.dirty`. Proved by building against this session's
own uncommitted work rather than by reading:

```
  ProductVersion : 1.0.0+0c5ad54fec03e37fff512fe668618fcb8f4985b5.dirty
  HEAD           : 0c5ad54fec03e37fff512fe668618fcb8f4985b5
  git status     : 2 line(s) dirty
```

**It degrades to the stamp rather than to a false negative.** Where git is absent or this is not a
repository - a source copy, a container - the `Exec` fails, nothing is appended, and the answer is
the plain commit exactly as before. What must never happen is the reverse, so the suffix is only
added on a git that ran, exited 0 and printed something.

**Untracked files count as dirty.** They are gitignore-filtered already, so what is left is a real
`.cs` that will be compiled in and is in no commit. Counting them errs towards *cannot prove what
this contains*, which is the safe direction for a field whose whole job is refusing to claim two
builds are the same code.

**And `IncludeSourceRevisionInInformationalVersion` is pinned in that file although it is already
the default**, which changes nothing about this build and is the entire reason to write it down. An
SDK upgrade that flipped it would take the stamp away silently, every surface would start reporting
*not stamped*, and it would read as a product regression rather than a toolchain one. Same
reasoning as the line pinning `Secret.DpapiEntropy`: a value that must not move gets a line saying
so.

### The heartbeat carries it, because on this site nothing else can

The obvious way to ask what build a running recorder is would be to find its process and read the
version off its executable. **On this installation that returns nothing**, and this file already
recorded why on 2026-08-22: both live processes run as SYSTEM, and `Get-Process().Path` is refused
for them from an ordinary token. So the question would be unanswerable on the only kind of
installation it matters for.

So the recorder states its own build, the way it already states `Detecting` and `CanClassify`: the
process that knows is the one that says, and no reader needs a privilege to hear it.

**What that makes visible is a state nothing could see before.** A deploy is two steps - replace the
files, restart the recorder. If the second silently fails, or somebody copies a build in meaning to
restart it later, the install holds the new code and the property goes on being recorded by the old
one. **Every surface reports a healthy site, because it is one.** It is simply not the site anybody
believes they are looking at, and that is the same shape as the six blind cameras and the boot entry
armed over nothing - invisible rather than hard to see. `machine` now says it:

```
  == OpenTrueView ==

    this build    0c5ad54 plus uncommitted changes

    !  The recorder that is running was built before it could say which build
    !  it is, so it is certainly not this one. Restart it to pick this build up.
```

### A missing stamp is evidence here, and that reverses this file's usual rule

Everywhere else - `Detecting`, `CanClassify`, `LiveTunables` - **what an older recorder did not say
is not evidence of anything**, because there silence meant *possibly doing the right thing and
unable to mention it*, and crying wolf at a working site is the worse fault.

This field is different and the difference is worth stating rather than discovering. It is written
**unconditionally** by every recorder that has it, so its absence is not silence: it is proof the
running process predates it, and therefore proof the code differs. The one thing it cannot say is
*which* build, hence `OlderUnnamed` rather than a guess.

That is not a hypothetical distinction - **it is the state this site is in right now**, and will be
until the next deploy. A rule of "absence says nothing" would have hidden the exact thing this
exists to catch, on every site that has not yet deployed it, which is every site.

**And uncertain is reported rather than rounded to agreement.** A dirty or unstamped build on either
side gives `Unprovable` and is still worth saying, because *these might be the same* is precisely
the answer somebody needs to go and settle before trusting a deploy. Rounding it to "same" would be
the reassuring direction on the one question this exists to answer. So `SameCodeAs` refuses to match
a dirty build against **an identical copy of itself** - which looks pedantic written down and is the
point: two dirty builds of one commit are two different sets of uncommitted edits as far as anything
here can tell.

### Verified, and pinned as a parser rather than as an assertion about this build

**718 checks**, up from 701.

The obvious check - *this build is stamped* - is deliberately **not** written. It would fail on any
source copy with no git history, which is every developer machine that got the code without a
repository, and a check that fails where nothing is wrong is one people learn to skip. The parsing
is pinned instead, including the shape that must never be misread: the plain `1.0.0` a build with no
git history produces, which has to read as *does not know* and never as a version that agrees with
something. The product reports unstamped where somebody is looking, the same way
`FfmpegProbe.ForAService` reports null off Windows rather than failing.

### And the deploy says what is changing, which is the first half of the update path

`deploy-build.ps1` could say a great deal about whether a deploy would *work* and nothing whatever
about what was *in* it. It reads both stamps now - off the files, never off `git rev-parse`, because
the working tree is not necessarily what was published into staging an hour ago and it is the
staged bits that are about to become the property's recorder:

```
  [2] Reading what is being installed
        installed   1d5acb6
        staged      68f5154 plus uncommitted changes
    !   the staged build was made over uncommitted changes, so its commit names what it
        was closest to rather than what it contains.

        7 commit(s) going in:
          68f5154 The install has always known which build it is, and nothing ever asked
          0c5ad54 Hand over: two backlog items built, and one wrong line left in the audit trail
          f07f2d1 An installer and an uninstaller, and running them found two bugs a reading would not
          4d0c66a A boot entry armed over no cameras is a guard that has nothing to guard
          8b0604c Hand over: the site is running what this file describes, and retention is honest
          d8d1604 Retention is 14 days, and setting it found that the console never logged one
          53f779f Deployed: sixteen commits, six seconds of not recording
```

**That list is the thing CLAUDE.md has been keeping by hand**, now read out of the binaries at the
moment somebody is deciding whether the deploy is worth the seconds. The `git log` half is
**best-effort and never load-bearing** - the script has to work on a machine holding the staged bits
and no source at all, which is what a real deployment looks like - so where there is no repository,
or it does not hold both commits, it says so and carries on.

Four judgements in it, and the interesting ones are about which way to fail:

| | |
|---|---|
| the two apphosts disagree | **refused.** A staging folder assembled from two different builds is a partial deploy waiting to happen |
| the staged build is **dirty** | **warned, not refused** - see below |
| the staged commit **equals the installed one** | warned: this would stop the recorder, and the property would not be recorded for those seconds, to install identical code |
| neither can be identified | warned, because nothing afterwards will be able to say what is running |

**A dirty build is warned about rather than refused, and the line between those is whether the
thing being prevented can be undone.** Plain HTTP off loopback is refused because a password that
has crossed a network cannot be un-crossed; splicing an export across a gap is refused because the
file goes to somebody outside. This is neither: the cost is that nothing afterwards can say what is
running, and the remedy is to commit and deploy again. Refusing would also block the one case where
it is most likely to be deliberate - somebody fixing a property that is not recording.

### The check that asks whether the deploy happened at all

Everything the verify step did already says the recorder is *healthy*, and **a recorder that came
back on the old build is perfectly healthy.** Same camera counts, same green light, same
`LiveTunables`. It is simply not the thing that was just installed, and until the recorder could
state its own commit there was no way to tell from outside.

```
  the running recorder is the build just installed (68f5154 plus uncommitted changes)
```

**It is compared against the staged stamp rather than the installed one, deliberately.** Both
should be identical by then - and if the copy silently did not land, comparing the recorder against
the install would compare two copies of the old build and cheerfully agree.

### What is exercised here, and what is not

**The `-Apply` path is not run**, because it stops the recorder and needs elevation, which stays the
site's call. So the verify step's new branch was driven against **real heartbeats** instead, all
three of them:

| | |
|---|---|
| both scripts | parse clean under PowerShell's own parser |
| the dry run | driven against this machine, end to end, exit 0, nothing changed |
| the recorder writes the field | **measured** - a staged recorder run against a scratch config wrote `"Build": { "Commit": "68f5154…", "Dirty": true }` |
| **match** | that heartbeat against the staged build it came from |
| **mismatch** | the same heartbeat against a different staged commit - the restart that did not take |
| **predates the field** | **this site's own live recorder**, which is exactly that state today |

Nothing on the live installation was touched: `opentrueview.json` unchanged since 16:54, the
recorder still pid 19220, and the scratch run wrote its footage to a temp tree rather than to `V:`.

## And putting a line on the machine panel found that it could not see the recorder

**Found 2026-08-23, immediately after the section above**, and it is a live defect on this site
rather than a design note. The build stamp goes on `machine`, so `machine` was run - and it listed
**one** OpenTrueView process: the throwaway CLI that had just asked. The recorder and the web app
were not in it.

```
  process         pid     cpu   working   private  handles  threads  up
  --------------  ------  ----  --------  -------  -------  -------  --
  OpenTrueView.Probe   10184  0.1%     34 MB    10 MB      305       12  0m   <- this command

  whole machine   13.6%   of which OpenTrueView is 1%
```

**"OpenTrueView is 1% of this host", measured over nothing but the process asking the question**,
while the recorder it was not counting held 376 MB, 598 handles and 37 threads. It is this file's
oldest shape once more - a figure correct about what it measured and silent about the question
anybody reads it for - and this time the missing half was the entire product.

**It is pre-existing and it is not mine.** The installed build at `C:\Program Files\OpenTrueView`
does exactly the same thing, which is how it was confirmed rather than assumed.

### The cause is one unguarded line, with three guarded ones around it

`MachineSampler.Measure` reads a process. `TotalProcessorTime` needs `PROCESS_QUERY_INFORMATION`
and is **refused for a process owned by another account** - and both live processes have run as
SYSTEM since 2026-08-22. It was the **first statement in the method**, so it threw before anything
else could be read, and the caller's catch filed the whole process under *it exited*:

```
    // A process that exits while it is being read throws on every property. It is
    // gone; that is the answer, not an error.
```

**That diagnosis is what hid it.** The comment is true of one cause and was applied to two, and the
other one is permanent rather than transient. Measured rather than guessed, by reflection so that
PowerShell could not swallow it into a null:

```
  TotalProcessorTime   -> THROWS Win32Exception: Access is denied
  StartTime            -> THROWS Win32Exception: Access is denied
  WorkingSet64, PrivateMemorySize64, HandleCount, Threads.Count, ProcessorAffinity  -> all fine
```

**The sharpest part is that the fix already existed three times over, one line away.** `StartTime`
directly below it is wrapped in `try/catch` with the comment *"a process we may not query that
far"*; `SafeHandles` is guarded; `AffinityCores` is guarded and even carries a paragraph about
answering null rather than guessing. Somebody knew this whole class of failure. The one property
that was not guarded was the one that ran first, so it took the other three down with it.

### So it is the fourth thing the move to SYSTEM cost

The move to a boot entry on 2026-08-22 has now cost four things, every one of them silent, and this
file already listed three: the camera passwords, `users.json`, and FFmpeg not being resolvable.
**The machine panel is the fourth**, and it is the mildest - nothing stopped recording - but it is
the one that made the other three harder to see, because "what is OpenTrueView doing on this host"
was answering about a CLI.

### What it now says, and the part that had to be added rather than fixed

Guarding the read makes the processes appear. It does **not** make the total right, and stopping
there would have replaced a missing row with a worse number: a sum over the processes this account
happened to be allowed to price, under a name claiming all of them.

```
  OpenTrueView.Probe   19220     -    376 MB   406 MB      598       37  ?
  OpenTrueView.Probe   10796  0.2%     34 MB     9 MB      305       12  0m   <- this command
  OpenTrueView.Web    9896     -     23 MB    56 MB      612       38  ?

  whole machine   12.3%   of which OpenTrueView is at least 2%

  ! The cpu column is blank for 2 processes above, and they are not in that
    total. They run as another account - SYSTEM, for anything started by the
    boot entry - so this console can read their memory and is refused their
    processor time. Try an elevated console, or read the machine page, which
    runs as SYSTEM itself.
```

**A dash in a row is honest on its own; a total is not, because a total does not look like it has
anything missing.** `MachineSample.UnpricedProcesses` is the count, both surfaces read it, and both
say **"at least"** rather than quietly understating.

**And "not measured" still never collapses to "idle"**, which is the rule `CpuPercent` already
stated and which now has a second case to obey: a sample that could price nothing at all reports no
total rather than zero.

### Verified on both surfaces, against the live fleet, without touching it

**724 checks**, up from 718.

| | |
|---|---|
| the console, before | the installed build lists **1** process - the comparison that proved it pre-existing |
| the console, after | **3** processes, 2 unpriced, the note printed, `at least 2%` |
| `/api/machine` | `unpricedProcesses: 2`, and all three processes present |
| the page | *"everything on this host — Open True View is **at least** 2% of it"*, with `—` in the cpu column for both SYSTEM-owned rows |

Driven against a scratch config with a throwaway administrator, so the live site was untouched
throughout - `opentrueview.json` unchanged since 16:54, `users.json` since 10:27, and the site's own
recorder (pid 19220) at 14/14 the whole time.

**Pinned on the record rather than by measuring a real process**, because the fault was never in
the reading: `CpuSeconds` was not nullable, so the only thing `Measure` could do with a refused
answer was throw. What stops it recurring is that the type can now hold *seen but not priced* at
all, and that the total says when it is holding one.

### Two things deliberately left unverified, and they are honest gaps

- **That an elevated console can price them.** UAC was declined when this was tried, so the remedy
  the message offers is reasoned and not measured. It is worded as *try* rather than as a promise
  for exactly that reason - this file already records what a message that explains an error it has
  not read costs.
- **That the live web app is unaffected.** It runs as SYSTEM, so it should price everything and
  report zero unpriced, which would mean `/machine.html` was right all along and only the console
  was blind - and would explain why nobody noticed. **That was not confirmed**: the scratch
  instance used to drive the page runs as an ordinary user, so what it demonstrated is the fix, not
  the live page's innocence. Reading `/machine.html` on the live site settles it in one look.

## The storage rate was measured against a clock that had stopped

**Found 2026-08-23 by the site asking a one-line question**: *"469 GB/day? are you saying that
True View is putting that much on the drive? or are you including what Blue Iris is putting on the
drive too?"*

The answer to what was asked is **Open True View alone** - `StorageUsage.Measure` walks
`storage.root` and nothing else, so Blue Iris's 2,003 GB on `V:\VideoStor` and 1,152 GB on
`W:\Video` are not in it, and never were. But answering it properly meant measuring the tree, and
the tree does not hold anything like 469 GB/day.

### What was wrong

`StorageDay.RecordedHours` derived recording time from the **continuous tier**, and the reasoning
for that is still correct: the substream tier writes fixed-length segments whenever the recorder is
up and stops when it is not, so it measures *uptime* rather than activity. Dividing by the calendar
instead was already known to be wrong - the first soak started at 16:11, and a midnight-based
denominator reported 66 GB/day for a fleet writing 194.

**Then, on 2026-08-21, this site stopped keeping the substream.** Not a bug: the recording model
changed at the site's own instruction, and the substream has been watched-and-thrown-away ever
since. But from that day every day folder held clips and **no segments**, so:

| | |
|---|---|
| numerator | every day's clip bytes, growing daily |
| denominator | hours from the only days that ever wrote segments - **the soak, 12.1h, frozen in August** |

```
  2026-08-19    62.3 GB clips   1332 segments      <- the soak: 12.1h of recording
  2026-08-20    23.7 GB clips    700 segments
  2026-08-21    43.2 GB clips      0 segments      <- the substream stopped being kept
  2026-08-22    77.0 GB clips      0 segments
  2026-08-23    41.6 GB clips      0 segments
```

So the reported rate was `total archive / 12.1h * 24`, and it matches the three recorded figures to
the decimal: 99/12.09*24 = 196.5, 193.9/12.09*24 = 385, 236.5/12.09*24 = 469. **The "it is not
levelling off" trend was the archive growing.**

### It is this file's oldest shape, and this time it survived being written down three times

*A number that is correct about what it measures and silent about the question it is being read
for.* Frames written that never decoded; decoders timed without counting their output; a clock
check about the wrong clock; a detector's score that says magnitude and not place; a CPU percentage
with an unstated denominator. This one is worse than most because **it was recorded as a trend**:
three measurements on three days, each written into this file as evidence that the situation was
deteriorating, and each of them the same arithmetic with a bigger numerator.

**What would have caught it** is the one thing none of the three did: dividing the day folders by
the calendar and noticing that 77 GB and 469 GB are not the same number. It took a question from
somebody who was not looking at the code.

### The fix, and what it costs

Where a day has no segments, the clips are the clock: **first write to last write**, extended to
now for today, clamped to 24 hours. The walk already stats every file for its length, so the write
times are free.

**It is a weaker measurement and it says so.** A camera that sees nothing between midnight and six
has those hours counted as not recording, so a quiet site reads high - `config check` and the
settings page both print which clock was used, because a rate quoted to two significant figures
with no note of how its denominator was got is exactly how this happened. `RecordedFrom` is the
enum, and `StorageUse.MeasuredFrom` reports the **weakest** clock any day in the window used, not
the commonest: a window that is partly spans is only as good as the spans in it.

```
  measured     98.6 GB/day over 62.7h of recording (95.1 clips + 3.5 continuous)
               recording time is measured from the clips themselves, because the substream
               is not kept. Hours no camera saw anything count as not recording, so this
               reads high on a site that is quiet overnight.
               257.7 GB on disk now -> ~2.90 TB held at the current policy
  !            at this rate the policy does not fit: the disk fills in about 16 days
```

Cross-checked two other ways, both independent of the code: file mtimes over 48 hours give
**79.0 GB/day** of wall clock, and the two full day folders since the model changed hold 77.0 and
41.5 GB. The three answers differ because they answer different questions - per 24h of recording,
per 24h of wall clock including downtime, and per calendar day - and they are within a factor of
1.25 of each other rather than a factor of six.

### The self-test could not have caught it, and that is the lesson

The storage fixture wrote **segments alongside its clips**, so it only ever exercised the tier this
site no longer has. *A fixture that always supplies the thing being divided by cannot find a
division by zero.* The new check writes a day of clips and **no continuous folder at all**, which
is what a motion-first site actually produces - plus a stray file stamped three days late, because
a clock that went backwards must not be able to manufacture a 40-hour day and halve the rate.

**664 checks**, up from 659.

### What is NOT invalidated by this, which matters as much as what is

**Every storage figure measured on or before 2026-08-20 stands** - the soak's 189-210 GB/day, the
per-camera split that found `cam-25` was a quarter of the archive, the post-roll arithmetic. The
substream was being kept then, so the segment clock was measuring exactly what it claimed to, and
the numbers were right. Only the three figures after the recording model changed were wrong, and
only because the tier they divided by had gone.

That also explains a drop that would otherwise look suspicious: **161 GB/day of clips during the
soak against ~95 now.** Real, and accounted for - the post-roll went from 30s to 10s on 2026-08-20,
and `cam-25` and `cam-45` gained detection zones on 2026-08-21. Both were predicted to help and
neither had a clean before-and-after until now.

### One thing that is not a bug: 257 GB and 239 GB are the same number

Found in passing and worth writing down, because it looks like a 7% discrepancy and is not.
OpenTrueView prints **decimal** GB (`/1e9`) and Windows, PowerShell and File Explorer print
**binary** GiB (`/2^30`) while calling them GB. 256,934,293,117 bytes is 256.9 of the first and
239.3 of the second. The free-space floor `storage.minFreeGb` is decimal too, so a 20 GB floor is
18.6 GiB as Explorer would show it.

## An installer and an uninstaller, and the guard the installer found a hole in

Built 2026-08-23, and it is backlog items 7 and 8 - which are one family, as that entry said.
[`deploy/install.ps1`](deploy/install.ps1) and [`deploy/uninstall.ps1`](deploy/uninstall.ps1),
beside `deploy-build.ps1`, which was already two thirds of both.

**Before this there was no installer and no uninstaller.** What existed was pieces:
`deploy-build.ps1` *replaces* an install and refuses outright if there is not one already,
`autostart --install` does the two boot entries, `autostart --grant-system` does two ACLs,
`config init` does the file. **A first install was somebody following prose**, and every step of
that prose has cost this site something at least once - which is the whole argument for the item
and is why the ordering rather than the copying is the difficult part.

### The hole it found before a line of it was written

**`Autostart.Blockers` refuses to arm a start-up entry over cameras SYSTEM cannot open, and it
asks that of the fleet that exists at the moment somebody installs. A first install is the one
state in which that question has no answer.** No cameras, so nothing to refuse over, so the entry
is created - honestly and correctly. Every camera added afterwards then takes a `dpapi-user`
password by **default**, which is exactly the scope the check would have refused, and nothing
anywhere says so.

```
  install (0 cameras)   autostart --install       ok, armed
  then                  config add 192.168.20.28  password dpapi-user, silence
  then, at boot         recorder starts as SYSTEM, skips cam-28, arms the rest
```

On a fresh site that is fourteen skips, *"Nothing left to record"*, exit 1, **no heartbeat and a
grey light** - the fourth time this file has met *an install indistinguishable from no install*.
On this site today it would be one camera that silently never records, among thirteen that do.

**Two fixes, and they are pinned apart because they fail differently.**

**The install refuses over an empty fleet.** Adding the cameras first is not an inconvenience; it
is what lets the existing refusal do its job at all. At log on there is nothing to be wrong about
- the account that will read those secrets is the account that will write them - so that variant
is untouched, and neither is the web entry, which reads no camera passwords.

**And the question is asked again at the only other moment its answer can change: when a password
is written.** `config add`, `config add-subnet` and `config passwd` all consult it. Same inversion
as `Auth.UnreachableLoginAssets` and `UndecidedEndpoints`: *when correctness depends on somebody
remembering to re-run a check, run it at the point of change instead.*

### "Cannot tell" is neither silence nor the full warning

**A task created from an elevated console cannot be queried by an ordinary one**, which is the
state this host is in - so the console where somebody types `config add` usually cannot see the
entry it is about to undermine. Warning anyway, on every add, for ever, is the crying-wolf
direction this file already rejects for the retention warning.

What settles it without Task Scheduler is **the rest of the fleet**: a site holding its other
camera passwords at machine scope made that choice deliberately, and the only reason to make it is
an entry that runs as SYSTEM. Measured against a scratch copy of the live config, that inference
is what fires here:

```
  Updated cam-25: password (DPAPI, this user)

  !  This site holds its other camera passwords at machine scope, which is
     only ever done for a recorder that starts at boot as SYSTEM, and this
     console cannot read the entry to be certain either way. These were just
     stored so that only the account that saved them can open them, and SYSTEM
     is not that account:

         cam-25

     After the next restart the recorder would skip this one camera and go on
     reporting the others as armed - a site that looks like it is working,
     with a camera that never records.

     Move them without retyping anything:

         config passwd cam-25 --rescope machine --apply
```

**A list rather than a camera, so `add-subnet` says it once.** Fourteen copies of that is the
crying-wolf shape again, and the remedy for fourteen cameras is `--rescope all` rather than
fourteen commands. **`plain` and `env` never warn**, because an empty password in the clear and a
vault variable both open for SYSTEM - which is also why a fleet of Reolinks carries no signal
either way and the inference is a fallback rather than the answer.

**The report gained `AtBoot`** rather than having the judgement read `Trigger`, which is prose
meant for a person and says *"when MPMS-CAM\Camera logs on"*. A judgement matched on that string
is a judgement that changes when somebody improves the wording.

**701 checks**, up from 678, and the two halves are pinned apart deliberately. Verified by breaking
both on purpose: **deleting the call site fails exactly one check** - the one driven through the
real command - **while all twenty-two judgement checks pass**, which is the whole argument for
separating them. `Autostart.PretendBootEntry` exists for that one check, because a check that reads
this host's own Task Scheduler passes or fails for reasons that have nothing to do with the code.

### The installer, and the three things it will not do

```
    (elevated)
    powershell.exe -NoProfile -ExecutionPolicy Bypass ^
      -File "...\deploy\install.ps1" ^
      -Staging "...\otv-stage" -Footage V:\OpenTrueView [-Autostart logon|boot] [-Apply]
```

Everything checkable is checked before anything is created, the same shape as the two scripts
beside it. What it refuses to decide is the point of it:

| | |
|---|---|
| **the password scope and the boot variant** | `-Autostart` is `none` unless somebody says otherwise, and anything else runs `autostart --install` **from the install directory** and lets it refuse. A refusal there is this working |
| **the first administrator** | that account is the site's, and the first-run form is loopback-only by construction |
| **"it worked"** | it verifies with `config check` from the *installed* build and prints what it found. The copy succeeding is not evidence that anything records |

**`-Footage` is required on a first install and has no default**, because `config init` seeds
`C:\OpenTrueView\clips` and footage does not belong on the system drive. It is validated by
`config set`, which writes a file to it - inspecting permissions proves nothing.

**Elevation is two specific requirements rather than one blanket rule**: `C:\Program Files` is not
writable otherwise, and a scheduled task cannot be created from a standard token. Whether the
first applies is decided **by attempting to write there**, which is the rule `StorageTarget`
already follows - and it is what makes the script something somebody can exercise before trusting
it with a property.

### The FFmpeg check had to change to be worth having

The obvious implementation is `deploy-build.ps1`'s, which reads the verdict out of `config check`.
**`config check` needs a config**, and a machine being installed for the first time is a machine
without one - so on the only case that matters it would have printed *"could not read an FFmpeg
verdict"* and carried on. That is the check that would have prevented the six-camera outage,
silently absent from the first install.

It runs against the **scratch config the script already creates for the self-test**, because what
`Ffmpeg.Probe` reports is a fact about the machine and the account rather than about the fleet, so
a config with no cameras in it gives the same answer instantly and touches nothing.

### The uninstaller, and the one hard decision in it

Same ordering backwards, and the ordering was never the difficulty: **remove the boot entries
first** so nothing restarts onto paths about to vanish, **stop the recorder with a stop file and
never a kill**, then remove.

**Keeping the footage is the default and deleting it is a separate flag** - removing software must
not remove evidence as a side effect, which is the rule `config remove` already follows. That flag
**refuses while anything is on legal hold**, and names it. **The event log is copied out before
the directory holding it goes**, because an uninstaller that erases the record of who did what is
a convenience for exactly the wrong person. The FFmpeg PATH entry is left alone - this cannot know
whether it put it there - and so is `C:\CamWatch-AI`, which is outside the product by design.

### Running them found two bugs, and the second is the one to keep

**The first was small and mine.** PowerShell variable names are case-insensitive, so `$probe`
holding the config-check output clobbered `$Probe` holding the path to the installed executable,
and the next step tried to run a page of text as a command.

**The second is structural. `-Data` was a parameter for something the product does not let you
choose.** Config resolution is three ordered rules and the third is compiled in - which is exactly
what a scheduled task depends on, because it cannot set an environment variable. So `-Data` only
changed where the script *looked* while every command it ran resolved the real path.

Pointed at a scratch directory on this machine it concluded there was no config, ran `config init`
and `config set`, and **pointed the live site's footage root at a temp directory** - reporting the
scratch path throughout. It also **sailed past its own "a recorder is running here" refusal**,
because that check was looking for a heartbeat at the scratch path too. *One structural error, two
symptoms*, and it is the same fault the script's own precondition warns about arriving through the
script rather than through the product.

**A parameter for something that cannot actually be chosen is a parameter that silently does
something else.** `$Data` is derived in both scripts now, so the class is gone by construction
rather than by a guard. What remains guarded is the two resolution rules that genuinely can be
wrong: `OPENTRUEVIEW_CONFIG` set, and a stray `opentrueview.json` in the **working directory** -
which applies to a script exactly as it applies to a task.

**On the uninstaller those two are sharper still**, and this was demonstrated rather than argued.
The footage root is read from the config; the legal holds are read by running the installed build,
which resolves the config the ordinary way. Exercising the hold refusal with `OPENTRUEVIEW_CONFIG`
pointed at a scratch site did exactly what that implies - reported **283.8 GB at `V:\OpenTrueView`
and asked the scratch site whether anything was held.** It refused, because the scratch site had a
hold. It would equally have proceeded on a scratch site that had none, and deleted the other one.

### What is exercised here, and what is not

| | |
|---|---|
| both scripts | parse clean under PowerShell's own parser |
| the installer's preconditions | driven against this machine, **including the two refusals that matter most**: over a running recorder, and over a `C:\Program Files` this account cannot write |
| its self-test of the staged build | **701 checks**, from a real `dotnet publish` of both projects |
| its FFmpeg check | run, and it names both copies on this host |
| **its create-a-config branch** | **dry run only**, because this host has a site and the script correctly refuses to install over one. The two commands in it were driven separately against scratch sites |
| the uninstaller's dry run | driven against this machine, unchanged afterwards |
| **its legal-hold refusal** | driven against a scratch site with a **real hold** on it - the branch most worth having and the one nothing else would ever run |

### And it cost this site one wrong line in its audit trail

**Written up rather than tidied away, because that is what this file does with a gap.** The
`-Data` bug moved the live footage root at **16:52:53** and it was moved back at **16:54:07**,
about seventy seconds later. Nothing was lost and nothing went astray: `storage.root` is
**restart-only** by design, the recorder (pid 19220) was never restarted, `LiveRetention` merges
rather than swaps and deliberately never adopts a root, and the scratch directory was never
written to. The recorder was at 14/14 detecting throughout and writing to `V:\OpenTrueView` two
minutes later.

**But the log now carries one true entry and no correction:**

```
  16:52:53  storage-root-moved  ...\scratchpad\fakefootage
                                was V:\OpenTrueView; footage already there is not moved
                                and stops being expired
```

The move *back* is not there, and the reason is `d8d1604` - **the commit that makes `config set`
record a storage change is committed and not deployed.** The scratch build that did the damage has
it; the installed build that repaired it does not. So the log's last word on the storage root is
wrong until something moves it again.

**It is not being back-filled.** An invented entry with a timestamp is a worse fault than a gap -
this file already records the self-test putting 120 fabricated `certificate-replaced` lines into
this site's log - and this is the honest place for it. **`opentrueview.json` is the authority:
`V:\OpenTrueView`, and it has been since 16:54.**

## Clip retention is 14 days, and setting it found the log's own blind spot

**Set 2026-08-23 at 16:10 at the site's instruction**, immediately after the deploy, and it is the
decision item 1 had been waiting on since the drill was corrected. `config set
storage.retentionDays 14`, backed up first as `opentrueview.json.backup-20260823-161010`.

**The diff is one line and nothing else moved:**

```
  5c5
  <     "retentionDays": 30,
  ---
  >     "retentionDays": 14,
```

**It deletes nothing today, which is worth stating plainly** rather than leaving somebody to worry
about it: the oldest footage on this site is 2026-08-19, four days old, so `retention` reports
**"nothing to remove"**. What changed is that the written policy now matches what actually happens
- the drill says this volume fills on day 15 and takes clips from then on, so a 30-day policy was
a claim the disk could not honour. The first real expiry is around 2026-09-03.

**And it cost no restart**, which is the live-tunables work paying off on the setting it was most
wanted for:

```
  storage.retentionDays = 14

    The running recorder (pid 19220) has been asked to pick this up.
    No restart needed; it takes effect at the next retention sweep, within half an hour.
```

Confirmed reaching the running process by the `recorder.reload` file being **gone** - the recorder
consumed it - rather than by the message saying so.

**The other half of the decision is still open**: retiring Blue Iris (~2.0 TB on `V:\VideoStor`)
makes the original 30-day policy fit outright, with 439 GB spare and the space pass never firing.
14 days is the honest number for the volume as it stands, and it goes back up the moment the space
is there.

### The gap it found: the console did not record it

**`log` showed nothing.** The settings page writes `retention-changed`; **`config set` wrote
nothing at all**, so lowering this site's clip retention left no trace in the audit trail. Two
surfaces, one fact, and only one of them recording it - the same shape as a default written down
twice, except it is a behaviour written down once and missing from the other path.

**It is the sharpest entry this log carries.** The log deliberately records very little - retention
sweeps and reconnects are the job, not events - and what it keeps is the handful of things that are
*hard to reconstruct afterwards*. A retention clock is the worst of them: the change is invisible
until a sweep acts on it, what it then deletes does not come back, and **the footage that would
have answered "when was this shortened" is the footage it deleted.**

`ConfigCommands.RecordStorageChange` is the fix, shared by both storage keys so a fourth setting is
covered by existing rather than by somebody remembering. It says which direction, because a reader
a year later should not have to subtract two numbers to find out whether this is the entry that
explains missing footage:

```
  clips 30 -> 14 days, continuous 14 -> 14 days, free floor 20 -> 20 GB
    - a clock was lowered, so the next sweep expires footage that has not expired until now
```

**And writing that warning found a second gap of my own.** The first version warned only on a
lowered clock. **Raising `storage.minFreeGb` deletes unexpired footage too** - by the space pass
rather than by age, taking the oldest regardless - and got nothing. Different halves of
`Retention.Sweep`, same consequence, so both are warned about and lowering the floor stays quiet
because that is the safe direction.

**678 checks**, up from 669, and they pin both halves separately - which matters, because the two
fail differently:

| | |
|---|---|
| what the method does | an unchanged storage block records nothing; a lowered clock says so; a raised floor says so; a lowered floor does not; a moved root is its own entry |
| **that `config set` still calls it** | driven through the real entry point against a scratch site, because **a method that does the right thing and is no longer reached is exactly the bug this exists for, and it would pass every check above** |

Verified by re-introducing the original bug on purpose - deleting the one call - and watching the
second pair fail while the first pair passed, which is the whole argument for pinning them apart.

**The change made at 16:10 is not in the log, and it is not being back-filled.** It predates the
fix by twenty minutes. Writing an entry with a timestamp for something that was not recorded at the
time would be a fabricated audit entry, which this file already records as a worse fault than the
gap - the self-test put 120 invented `certificate-replaced` lines into this site's log once. It is
written down here instead, which is the honest place for it.

## The deploy of 2026-08-23 at 15:47

**Sixteen commits went onto this site at the site's instruction, and cost six seconds of not
recording.** [`deploy/deploy-build.ps1`](deploy/deploy-build.ps1) did it, dry run first, and the
recorder stopped **cleanly in two seconds** of those six - a stop file, never a kill, so any open
clip closed and was indexed.

```
  before   pid 3448,  started 08:39, install 08:12, 14/14 armed and detecting
  after    pid 19220, started 15:47, install 15:45, 14/14 armed and detecting
  cert     6F:9C:96:77:...:59:2E   unchanged, so nobody re-trusts anything
```

**Verified by looking rather than by reading the script's summary**, which is the rule this file
has followed for every deploy:

| | |
|---|---|
| the new build | `OpenTrueView.Probe.dll` and `.Web.dll` both stamped **15:45** |
| the recorder | pid 19220, **14 armed, 14 detecting** |
| **`CanClassify`** | **present on all fourteen** - the field the old heartbeat did not have, and the whole reason `aiMode` had to answer "restart it" on this site until now |
| recording | **6 clips across 4 cameras** in the first 80 seconds |
| the two clips with no sidecar | **both written to within the last 2 seconds** - open, not lost, which is what an in-progress clip is |
| the web app | serving, and it **read the account store** rather than offering to create a first administrator |
| `/theme.css`, `/theme.js` | **200 and public** on the live app, while `/settings.html` still 302s |
| the drill, from the installed build | *"no camera keeps its substream, so there is no expendable tier"* - the fix is in force |

**One thing the deploy confirmed by starting at all.** `Auth.UnreachableLoginAssets` - the
start-up refusal written earlier the same day - ran against the real install and passed. A web app
that came up is a web app whose sign-in page can fetch everything it links.

### And the failure before it was the good kind

The first attempt was pasted with a stray backslash on the end, so PowerShell read `-Apply\` as a
parameter that does not exist and the script **refused at parameter binding**. Nothing stopped,
nothing copied, recorder still pid 3448.

That is the shape the whole script is built around and it is worth recording as a success rather
than as a typo: **everything checkable is checked before the recorder stops**, so a bad
invocation, a staged build that fails its own self-test, an unreadable boot entry or FFmpeg not
resolving for SYSTEM all abort with the property still being recorded. The command was re-issued
with `-Apply` **before** `-Staging`, so a stray trailing character lands on the end of a quoted
path - where `...otv-stage\` is still a valid directory - instead of corrupting a switch.

**And the FFmpeg check answered differently when run elevated, correctly.** Unelevated it named
the user-profile copy and added *"a service would run a different copy"*; from the elevated console
it resolved `C:\Program Files\FFmpeg\bin\ffmpeg.exe` directly and that line is absent. Two true
answers about two different accounts, which is exactly what `FfmpegProbe` exists to tell apart.

## One palette, in one file - and the sign-in page nearly shipped unstyled

Built 2026-08-23. `wwwroot/theme.css`, which is **the first stylesheet this site has ever had** -
until now it was twelve files and not one of them was a `.css`.

**Twenty-four copies became one.** Seven pages each carried the same dozen tokens three times over
(light, the `prefers-color-scheme` media query, the forced `data-theme="dark"` attribute), and
`session.js` carried three more of `--live`. Every page's `*{box-sizing}` and `[hidden]` rule went
with them.

**They had not drifted, and that is the whole reason to do it now rather than later.** Measured
before touching anything: every light palette byte-identical except `--tile`, which the five pages
with video tiles carry and `login` and `settings` do not - a real difference. The only other
variation was the *comment* above `[hidden]`, which said the same thing three ways. This file's
oldest lesson is that a value written down twice eventually disagrees with itself invisibly,
because each copy is right where it is read; twenty-one copies is that risk times seven, and
themes would have multiplied it again.

```
  eight files      -11,397 bytes
  theme.css         +5,590   (most of it the comment explaining why it exists)
  net                -5,807
```

### The trap, which would have been invisible

**`login.html` is public and `theme.css` was not.** The static-file gate answers an unauthenticated
request with a **302 to the sign-in page**, so the sign-in page would have linked a stylesheet,
been handed HTML, and **discarded it in silence** - no console error, no failed request, just the
first page anybody sees of this system rendering with no palette, no layout and the browser's
default fonts. Indistinguishable from a page nobody had styled yet.

Caught before it shipped by asking what the gate would do with the new file rather than by loading
a page while already signed in - which is the only way it *could* have been caught, since a signed-in
browser gets the CSS perfectly well.

### So the guarantee is inverted, the way the endpoint check already was

`Auth.IsPublic` gained `/theme.css` with its reason, and that would have been enough for today and
nothing for the next asset. So `Auth.UnreachableLoginAssets` scans `login.html` for the same-origin
`.css` and `.js` it pulls and **refuses to start** if the gate would not serve one:

```
  OpenTrueView.Web refuses to start: login.html needs these and the gate would not serve
  them to a caller who has not signed in.

    /theme.css

  A gated stylesheet is a 302 to the sign-in page, which the browser throws away in silence -
  the result is a sign-in page with no palette and nothing in the console.
```

Same reasoning as `UndecidedEndpoints`, which was written after an allowlist pass missed
`/api/volumes`: **when correctness depends on remembering to add something to a list, check for
the absence instead.** Verified by removing `/theme.css` from the allowlist on purpose and watching
the app refuse to start, then putting it back.

### Verified by driving all seven pages, not by reading the diff

Against a scratch config with a throwaway administrator, so the live site was untouched:

| | |
|---|---|
| all seven pages | link `theme.css`, and carry **no** leftover `:root`, dark block or `[hidden]` |
| `/theme.css` unauthenticated | **200, `text/css`** - while `/settings.html`, `/index.html` and `/session.js` still 302 |
| the sign-in page | every token resolving, in dark, from the media query |
| the settings page | **14 camera cards, all fourteen ids, the real names, 335 inputs** - its documented tripwire |
| the wall | 14 tiles, tile background `#0A0E12` = `--tile` |
| machine.html | Start recording filled `#45C077` = **`--live`**, Stop outlined in `--refused` - the token that moved out of `session.js`, still driving the button that depends on it |
| `[hidden]` | an element with its own `display:flex` marked hidden computes to `display:none` |
| the three theme states | forcing `light` on a dark-preferring machine flips every token *including* `--live`; forcing `dark` holds; removing the attribute returns to the OS |

**And a warning of my own, found the way this file already warns about.** `WebRootPath` is
nullable and I passed it straight in - CS8604, on a project whose bar is zero. **The incremental
build reported `0 Warning(s)`**; only a clean rebuild surfaced it, which is the same shape as the
session that checked a build with a grep for `error` and hid five. Delete `obj/` before believing
a warning count.

### And then the switch, which the palette work was the prerequisite for

Built straight after, and it is the rest of backlog item 6. A `<select>` in the menu bar -
**System, Light, Dark, High contrast** - with the choice in `localStorage`, per browser and never
on the account: a preference about looking needs no schema, matches how the wall already remembers
which codecs this machine cannot decode, and a person at a different screen wants a different
answer. Per browser first, and not both.

**`theme.js` is a separate file from `session.js`, and the reason is the sign-in page.** It has to
run in `<head>` or the stored theme is applied *after* the body paints - a visible flash of the
other theme on every page load, worst for exactly the person who set the preference. And
`login.html` deliberately loads no session chrome but still has to honour the choice, so the
bootstrap is the one piece both need. It is about a kilobyte, sets one attribute, and **contains no
colour at all** - putting one there would recreate the duplication `theme.css` was extracted to end.

**The sign-in page therefore honours the theme and does not offer the control**, which is correct
rather than an omission: it has no bar to put one in, and giving it session chrome to hold a
`<select>` would undo the thing that makes it the sign-in page.

**`system` is the absence of the attribute rather than a value of it**, so it is the behaviour
every page had before there was a control. `OTVTheme.resolved()` answers the different question -
what is actually on screen - because `system` is a choice and `dark` is a fact, and anything
reasoning about the colours needs the second.

### The guard written one commit earlier caught this one

`theme.js` was added to seven pages and **not** to `Auth.IsPublic`, deliberately, to see what would
happen. The app refused to start and named it:

```
  OpenTrueView.Web refuses to start: login.html needs these and the gate would not serve
  them to a caller who has not signed in.

    /theme.js
```

That is the whole argument for inverting a guarantee rather than writing it down, and it happened
on the guard's first real outing - the very next asset the sign-in page acquired. The message was
widened from "a gated stylesheet" to "a gated asset", since it now catches both.

### Contrast is measured, not asserted

The ratios were computed in the page from the resolved tokens - not estimated, and not read off a
design tool - by walking each theme and applying the WCAG relative-luminance formula to what the
browser actually rendered:

```
                    light    dark   contrast     wanted
  ink on surface    17.73   13.31     19.68      4.5 body text
  muted              5.58    5.71     10.70      4.5
  line               1.41    1.40      4.33      3.0 interface edges
  live               5.35    7.04     11.79
  signal             3.92    7.49     10.74
  confirmed          5.97    6.67     12.41
  refused            6.76    5.15      7.68
```

**The high-contrast theme clears both bars everywhere.** Its four state colours all clear 7:1 and
are kept far apart in hue, which is deliberate and is the thing most at risk in this palette:
pushing everything towards maximum contrast is exactly what flattens amber and green into each
other, and "not detecting" cost this site six cameras for six hours before it could be said at all.

**And the measurement found two things about the palette this site has always had**, which is the
half worth keeping: **`--line` is 1.41:1 on light and 1.40:1 on dark**, against the 3:1 asked of an
interface edge, and **`--signal` is 3.92:1 on light**, which passes for large text and not for body.
Both are recorded rather than quietly fixed - changing them changes how the running site looks on
every page, which is the site's call and not a side effect of adding a theme. It is also the
sharpest possible argument for why the contrast theme is a requirement rather than a fourth mood.

### Verified by driving it

| | |
|---|---|
| the control | four options, on all six chrome pages, absent from the sign-in page |
| choosing High contrast | `data-theme="contrast"`, ground `#000000`, Save button `#31E0FF` |
| **across a full page load** | the attribute is already set when the page arrives - applied in `<head>`, so no flash - and the select still reads `contrast` |
| the sign-in page, signed out | honours it: black ground, white text, button `#31E0FF`, and **no bar and no control** |
| junk in storage | falls back to `system` rather than leaving the page themeless |
| `set()` with an unknown theme | refused, and the attribute is left exactly as it was |
| `system` | removes the attribute and resolves to the OS preference |
| storage unavailable | every access is guarded; the page renders on the behaviour it always had |

## And the same trap was in the retention drill, one layer along

**Found 2026-08-23 while doing the obvious next thing** - the handover said to re-run
`retention --drill` because its inputs were the broken rate. They were, and the rate was the
smaller half of what was wrong with it.

### The drill was modelling a fleet that stopped existing on 2026-08-21

It wrote a `continuous` folder for **every camera, every day**, whatever the config said, at the
soak's 19.3 GB/day. This site keeps no substream on any of the fourteen and has written no segment
since 2026-08-21. So the drill was answering with a tier that is not there - and that tier is not
incidental to the answer, it is the whole of it:

**The space pass sheds continuous footage first, regardless of age, because it is the expendable
one by design.** Give the sweep a substream tier and the squeeze costs a safety net. Take it away
and the oldest thing the sweep can reach for is a day folder of motion clips, which is the
evidence. Same tree, same sweep, opposite conclusion about what running out of disk costs.

```
  before   14 cameras writing 180.3 GB/day, as measured by the soak
           volume ran out on day 9, settled at 9 days of clips and 1 of continuous
           "7 days of clips alongside the 14 of continuous would fit"

  after    14 cameras writing 96.6 GB/day, measured over 63.8h of recording
           no camera keeps its substream, so there is no expendable tier
           volume ran out on day 15, settled at 15 days of clips
           "14 days of clips would fit this volume with nothing deleted early"
```

**Day 15 rather than day 9, and 14 days of clips would fit rather than 7** - the second number is
twice as good and the reason is arithmetic nobody would have questioned: the old `fits` line
deducted `contRate x 14` from the volume, holding back about **270 GB for footage nothing writes**.
It understated what fits on top of overstating the rate.

**The running recorder had been saying so the whole time**, which is the uncomfortable part. Its
heartbeat carries `KeepingSubstream` per camera and reads **false on all fourteen**; `config list`
prints `off` in the SUB column fourteen times; and `cam-26`'s tree has a `continuous` folder on
2026-08-19 and 2026-08-20 and on no day since. Three independent statements of the fact, and the
drill contradicted all three because it never asked - it wrote the tier from a constant.

### It is the storage rate's own bug, and that is worth stating as a rule

The section above records the fixture trap in those words: *a fixture that always supplies the
thing being divided by cannot find a division by zero.* This is the same sentence with one word
changed - **or sacrificed**. The drill always supplied the tier the space pass sacrifices first, so
it could never find out what a squeeze costs a site that has none.

Both were invisible for the same reason: they were written when this site kept its substream, they
were correct then, and the recording model changed underneath them without either being re-read.
**When a tier stops being written, grep for everything that divides by it, sheds it, or reserves
room for it** - not just the thing that reports it. That is the same widening `storage.minFreeGb`
needed when it turned out to have two readers and only one of them live.

### What was changed

- **`RetentionDrill` reads `ContinuousEnabledFor` per camera**, off the *real* config entries
  before they are replaced by the bare stand-ins the sweep runs against - that is a per-camera
  override, and reading it off the drill config would silently answer with the site default for
  all fourteen. A camera that does not keep the substream gets **no continuous folder at all**.
- **Not an empty one, and that distinction has teeth.** The sweep enumerates any `continuous`
  directory that exists and yields it as a tier folder, so an empty one is still sorted to the
  front of the space pass, deleted, and frees nothing - fourteen a day of a fleet shedding a tier
  it does not have. The recorder does not create that directory when `ContinuousOptions.Keep` is
  false, and now neither does the drill.
- **The rate is measured, not quoted.** `retention --drill` asks `StorageUsage` what this tree
  actually cost and falls back to the soak constants only for a site with nothing on disk yet -
  saying which it used either way, and repeating the clip-span caveat, for the same reason the
  storage panel does.
- **The substream rate is zero when nobody keeps it, whatever is measured.** This is the subtle
  one: `StorageUsage` currently reports **3.5 GB/day of continuous** on this site, and it is
  history rather than a rate - soak-era segments still inside the 30-day measurement window,
  expiring on their own 14-day clock around 2026-09-02. Carrying it forward would model a tier
  that will never be written again, so the drill says so and models zero.
- **The closing prose branches**, because "the substream tier goes first and goes almost entirely"
  is advice about a tier this site does not write. On a motion-first fleet it now says the harder
  thing: every day of the difference is deleted early, and all of it is a clip.

### And `config check`'s predicted panel had the milder version

Already correct in its arithmetic - it filters on `ContinuousEnabledFor`, so it reads `0.0 Mbps` -
and wrong in two bits of prose beside the zero: *"(written whatever happens)"*, which is the whole
point of a floor and is nonsense next to nothing, and *"the continuous tier fits"*, which credits a
tier that is not written with fitting. Both are tier-aware now, and the second says what matters
instead: with no substream tier to shed first, everything retention deletes early is a clip.

**One residue deliberately left.** The `measured` line still projects that 3.5 GB/day through
`HeldAtPolicyGb`, so the 30-day projection reads ~2.95 TB where ~2.90 is right - **49 GB in 2,950**,
which changes no decision and self-corrects when the soak days expire. Fixing it means changing
what a shared method means to the settings page as well, for 1.7%, and the panel already tells the
reader the substream is not kept. Worth knowing it is there rather than rediscovering it.

### The verification

**669 checks**, up from 664, and the new one is written as a tripwire rather than a description:
re-introducing the old fixture behaviour on purpose - always create the folder - **fails two of
them**, which was checked by doing it rather than by assuming it. It pins that a fleet keeping no
substream is modelled as writing none, that there is no empty folder either, that the fleet is
charged for the clip tier alone, that the space pass still fires, and that **what it took was
motion clips, because there was nothing else to take**.

The existing fortnight check now says `Defaults = new RecordingOverrides { Continuous = true }`
out loud. It is a check about the two clocks running separately, and there is no second clock to
watch unless something writes the second tier - it had been passing on a fleet that keeps no
substream, which is every fleet by default since the recording model was settled.

**Both branches were driven, not just the one this site is on.** A scratch copy of the live config
with `defaults.continuous true` reports *"14 of them keep the substream"*, holds `1` continuous day
against 14, and prints the safety-net paragraph - so the two-tier account this file has carried
since 2026-08-20 is still reachable and still correct where it applies. The live config was
untouched throughout; the edit went to the copy, through `OPENTRUEVIEW_CONFIG`.

**And there is one answer to "how many keep it", not two.** The command has to size its per-camera
rates before it can call `Run`, so it was counting the keepers itself - which disagrees with the
drill on a config with no cameras at all, where the drill substitutes a synthetic fourteen and the
command would have counted none. `RetentionDrill.FleetShape` is the single answer both read.

**Nothing on the live installation was touched.** The drill writes to a temp tree and deletes it;
`opentrueview.json` is unchanged since 10:31, `users.json` and `events.jsonl` since 10:27, no
footage was written into `V:`, and the site's own recorder (pid 3448, started 08:39) ran throughout
at 14/14 armed and detecting. The one file that did move is `clocks.jsonl`, because `config check`
reads every camera's clock and records it - which is ordinary use of that command and the way that
history is meant to fill up.

## Changing a setting without restarting the recorder

**Built over three sessions, 2026-08-22 to 2026-08-23, and now finished. Live: the motion
threshold, the detection zone, all three retention clocks, all three clip timings, the substream
segment length, a camera's trigger topics and object classes, and - conditionally, per camera -
the object tier's mode. Everything else needs a restart and says so.** The site asked for it after
being told that saving a detection zone does
nothing until the recorder is restarted: *"having to restart when a config is changed is a hassle.
is it possible to be a live adjustment?"*

~~**None of it is in force on this site's own recorder yet**~~ - **it was deployed on 2026-08-23
at 08:39 and is in force now.** The heartbeat carries `LiveTunables: true`, which is the field
that decides what both surfaces say: until this morning the installed build had no such field and
they correctly answered a live key with *"it is an older build that cannot be told about this
one"*. That is the whole reason it exists - saying a change had been picked up on the strength of
the build doing the telling rather than the build doing the recording would be a confident lie
about a running NVR.

**The deploy cost six seconds of not recording**, measured by the script that did it - stop file
down, heartbeat gone in about 2s, mirror the staged build in, `schtasks /run`, heartbeat back six
seconds after it went. Against the rename migration's 90 seconds, and for the same reason it is
that much cheaper: nothing moved, and the checking had all been done before anything stopped. See
"How to run it" for the script.

Verified by looking rather than by reading the script's own summary: **pid 3448, 14/14 armed,
14/14 detecting**, the web app reading the accounts rather than offering to create a first
administrator, and the certificate fingerprint `6F:9C:96:77:…:59:2E` **unchanged**, so nobody
re-trusts anything. Of 172 clips written in the hour after it, exactly two had no sidecar and both
were open at the moment of counting - which is what an in-progress clip is, and not a loss.

### What is live now, measured on the real recorder

```
  cam-25  live   motionThreshold 0.25 % -> 2.00 %
  cam-20  live   motionIgnore (none) -> 1 region(s)
  reload: applied to 2 camera(s) without restarting anything
```

Verified against two live cameras, not a fixture. cam-25 produced **zero** motion events in 90
seconds at 0.25% and again at 2.00%, and fired within seconds of the threshold being dropped to
0.001% - **55 events and a clip**, opened with **11.5s of pre-roll**, so the pre-roll buffer was
untouched by the change. The detector's `analysing 160x90 grey at 4 fps` start-up line appears
**exactly twice in the whole run**, which is the proof that nothing was restarted: a rebuilt
detector prints it again. Clean shutdown, 270 frames written and 270 decoded, sidecar written.

### And the clip timings, built 2026-08-23, proved by when a clip closed

**The post-roll, the merge window and the max clip length are live now**, on both spellings -
`config set cam-25 postroll 60` and `config set defaults.postroll 60` alike. That was item 1 of
what was left, and it was the awkward one: `ClipRecorder` captured a `ClipOptions` record at
construction, and the record it captures is assembled *per recorder* with the directory and the
classifier bolted on, so there was nothing durable for a holder to merge into.

**The answer is a record carrying the three live fields and nothing else** - `ClipTimings`, handed
out by `ClipOptions.Timings` and held on `LiveSettings` beside the detection knobs. "Nothing but
live settings is applied" stops being a merge somebody has to keep correct and becomes true by
construction: there is nothing else in it to apply. **`PreRoll` is deliberately not a member**, and
the self-test asserts that - it is the tripwire against somebody completing the set, for the reason
in "the sixth trap" below.

**The rule they had to obey is that a clip must not end under different rules than it began.**
Post-roll and merge decide when an open file stops being written, so reading them per frame would
move the end of a clip already being recorded. They are **latched when a clip opens** and used for
the whole of it, which is what "live" means here and what every message says.

Measured on `cam-25` against a scratch config and a scratch footage root, with motion made and
stopped on demand by moving the threshold - which is itself the earlier live key doing the work:

```
  10:47:11   clip 1 opened            post-roll 10 + merge 20 = a 30s tail
  10:47:35   postRoll 10s -> 60s      "from the next clip; one already open closes under the
                                       timings it opened with"
  10:47:48   motion stopped
  10:48:18   clip 1 closed            30s after the last motion - the OLD timings. Not 80s
```

Then the same thing from the other side, with the new value arriving as a **camera override**
rather than a site default, so the whole `camera -> site -> built-in` resolution was exercised:

```
  10:49:03   clip 2 opened            with the 60s post-roll now in force
  10:49:24   motion stopped
  10:50:43   clip 2 closed            79s after the last motion - post 60 + merge 20
```

And the third timing, which is the one a person would most likely believe the log about:

```
  10:55:52   maxClipMinutes 10m -> 1m
  10:55:58   clip opened
  10:56:46   clip closed - 242 frames, 60.0s (hit max length)
```

**Nothing was restarted for any of it**, and the proof is the same one the threshold work used:
`analysing 160x90 grey at 4 fps` appears **exactly once** in the whole run, where a rebuilt
detector prints it again. Pre-roll came out at 11.7s and 10.6s across the reloads, so the buffer
was untouched. Both clips decode with zero errors and both carry a sidecar. Nothing on the live
installation was touched - `opentrueview.json` unchanged, and the site's own recorder (pid 3448)
ran throughout.

### And the segment length, which came with a hole in a setting that was already live

Item 2, built the same day and much the easier of the two - one number read at the continuous
recorder's rotation test, latched when a segment opens for exactly the reason the clip timings
are: a file rotates on the length it began with, or its length is neither the old setting nor the
new one. `ContinuousTimings` is `ClipTimings` again on the other tier.

Measured on `cam-25` with the substream kept, halving the length halfway through a segment:

```
  11:10:33   segment 1 opened     2m
  11:11:16   segmentMinutes 2m -> 1m   "from the next segment; one already open rotates on
                                        the length it began with"
  11:12:37   segment 1 wrote      2.1m   <- the length it began with
  11:13:41   segment 2 wrote      1.1m
  11:14:45   segment 3 wrote      1.1m
  11:15:49   segment 4 wrote      1.1m
```

The tenth of a minute over is the ordinary keyframe rounding - a segment can only rotate on a
keyframe and this camera's substream GOP is 2.5s. Five segments, all decoding with no errors, and
one `analysing 160x90 grey at 4 fps` line in the run.

**`ContinuousOptions.Keep` is deliberately still restart-only**, and it is the one that looks live
in kind and is not: it is read per frame, but whether the substream is *written* decides, together
with the motion mode, whether the substream is opened at all. A pipeline rather than a decision
made against one.

### And the trigger topics and object classes, which are the one live pair that is not latched

Item 3, and the only one of the five that breaks the pattern rather than repeating it - in two
ways, both worth knowing before item 4.

**They are read per event and not latched**, unlike everything else that is live. The clip
timings and the segment length decide when a *file* stops being written, so they are fixed when it
opens; these decide whether a notification is a trigger at all, and a notification is over the
instant it is judged. There is nothing whose rules could change underneath it, so latching would
be ceremony rather than safety - and would make a topic override take effect at a moment nobody
could predict.

**And they are the first live setting read off the event task rather than the frame loop**, so
*"all clip state is mutated only on the frame loop"* stops being the whole story. It is safe for a
narrower reason than that rule: `TriggerFilter` is one immutable record read in a single
assignment and never written there, so an event sees the old set or the new one and never a
mixture - and nothing about a clip is touched, because the event task still does nothing but
record that motion happened. **Read once per event rather than twice**, so one notification is
judged against one set of rules however it arrives.

**Per camera only**, with no site-wide spelling, which is the other break from the pattern: a
topic set and a class list are what a camera says about itself, discovered rather than chosen. An
inherited default would be a claim about a camera nobody had asked. The self-test pins that
`defaults.triggerTopics` does not exist.

### Proved by pointing a camera's override at something it sends on a timer

Waiting for real motion on a camera that fires twelve times an hour is not a test anybody can run,
so the check used what this fleet already publishes constantly: **`Monitoring/ProcessorUsage`**,
which Hikvision sends down the same pipe as motion and which `EventTopics` correctly ignores. It
is the notification that made the whole allowlist necessary in the first place.

```
  11:23:29   run starts on cam-22       ProcessorUsage arriving and correctly ignored
  11:24:37   triggerTopics (the built-in classification) -> Monitoring/ProcessorUsage
                                        "matched against the next event"
  11:24:58   motion: Monitoring/ProcessorUsage
             clip: opened with 64 pre-roll frames (10.4s before trigger)
  11:25:29   clip: closed - 245 frames, 40.5s
  11:25:51   triggerTopics Monitoring/ProcessorUsage -> (the built-in classification)
             ... and nothing was triggered for the rest of the run
```

**Twenty-one seconds from the override landing to a notification it had been ignoring cutting a
clip**, and silence again once it was cleared. 19 events over the run, exactly 1 trigger, one 4K
H.265 clip that decodes with no errors and carries `"trigger":"Monitoring/ProcessorUsage"` in its
sidecar. One `analysing 160x90 grey at 4 fps` line, so nothing was restarted.

**One thing in that run looks like a fault and is not**, and it is worth writing down before
somebody repeats the test: the trigger audit then reported *"its own detector fired 1x -
working"*. That is correct. `OnvifTriggered` is raised for anything that passes the topic filter,
and the site had just declared ProcessorUsage a trigger - the audit counts what the site says
counts, and it demonstrates that the override reaches everything downstream of the filter rather
than only the clip decision.

**Clearing an override is not "nothing triggers"**, and the log line has to read that way or
somebody will conclude the camera has been switched off: it hands the decision back to the
built-in classification, which is what almost every camera here uses. `(the built-in
classification)` rather than `(none)`.

**One trap in the comparison, and it would have been invisible.** `TriggerFilter` carries arrays,
and a record's generated equality compares those **by reference** - so two freshly parsed configs
differ every time, and every reload would have reported a change nobody made, on every camera,
for ever. Compared by contents, and the self-test re-parses the same topics and asserts silence.

### The hole it found: a live setting with two consumers, one of them stale

**`storage.minFreeGb` has been advertised as live since the retention clocks were, and it has two
readers.** The sweep reads it through `LiveRetention` - that is the half that deletes. The other is
the free-space floor that **pauses the substream tier**, and that was reading the value this run
started with, because `ContinuousOptions` is built once per recorder from the config the run
loaded.

So the setting was live for the half that deletes and stale for the half that stops - and that is
the worse half to be wrong about on a volume that fills in days. The continuous recorder reads the
floor through the holder now.

**It is a different shape of hole from the one `LiveTunable.Applied` guards**, which is worth
saying because that guard passed throughout: `Applied` asks whether *something* applies a key, and
the answer was yes. It cannot ask whether **everything that reads the key** applies it. The rule to
carry: when a key moves into the live bucket, grep for every reader of the value, not for one.

### Live and instant are not the same claim, and both surfaces were making the second one

Found while doing the above, and it was already wrong before it: the settings page said **"In
force now"** for any live key, and a retention clock is live and **will not be swept against for
half an hour**. A clip timing waits for the open clip to close. Saying "in force now" about either
invites somebody to watch for a change that is correctly not going to happen yet - which is the
exact failure this whole feature exists to prevent, one step further in.

So *when* a key lands is in the one table too, beside what it does:

```
  motionThreshold   No restart needed. It says what it applied in its own log.
  postRoll          No restart needed; it takes effect from the next clip. ...
  retentionDays     No restart needed; it takes effect at the next retention sweep, within
                    half an hour. ...
```

The page reads the same answer off the server rather than deciding for itself, so "In force now"
is now said **only when it is true of every key in the save**, and otherwise the headline is
"Picked up" with the wait spelled out. Keys of one save that share a wait say it once. An older
recorder is promised no delayed change either - it was told nothing, so there is nothing pending.

### And the retention clocks, proved by what the sweep deleted rather than by the log line

The log line is the thing most likely to be right while the behaviour is wrong, and on a
half-hour timer it is also the thing somebody would believe. So the check was a **forty-minute run
against a scratch config and a scratch footage root**, with two backdated day folders put there
first - one 20 days old, one 38 - and cam-26 recording throughout:

```
  19:27:13   sweep 1    1 day-folder(s) past the 30-day clip retention      <- the 38-day one
  19:39      set to 12 days, from the settings page and from config set
  19:57:13   sweep 2    1 day-folder(s) past the 12-day clip retention      <- the 20-day one
```

**Nothing was restarted between those two lines**, and the second sweep expired a folder the first
had deliberately kept. That is the behaviour, not the report of it. cam-26 recorded two clips
across the run - one opened at 19:45 with **10.4s of pre-roll**, which is the same evidence the
threshold work relied on: the reloads did not disturb the pre-roll buffer.

The reload says what it did, when, and when it will be acted on - because a clock that is in force
and will not be swept against for half an hour is a change somebody would reasonably conclude had
not landed:

```
  [19:39:44] retention  live   clips retention 30 -> 10 days - the next sweep deletes clips
                               footage between 10 and 30 days old
  [19:39:44] retention  live   substream retention 14 -> 5 days - the next sweep deletes
                               substream footage between 5 and 14 days old
  [19:39:44] retention  live   in force; the next sweep is due in about 29 minute(s)
  [19:39:44] reload: applied to the retention policy without restarting anything
```

**Lowering a clock says what the next sweep will delete and raising one does not**, because a
warning that fires on the safe direction too is a warning nobody reads - the same rule the
retention reset button on the settings page already follows.

**Waking the sweep on a save was considered and rejected.** Lowering a clock does not take effect
from now on; it deletes everything already past the new cutoff, and on this site the space pass is
fighting over that footage daily. A settings form that deleted evidence seconds after a click,
with no dry run in front of it, is not the same thing as `retention` at a console showing the whole
plan first. The sweep keeps its own timer and the reload says how long the wait is.

### And the settings page reads the table now, which was the loose end

It had one boolean, `staleRecorder`, true whenever any recorder was running - so it told somebody
to restart for a detection zone that had already taken effect. The verdict is per key now, from
the same table, and a save can honestly report both halves at once:

```
  a zone            In force now: the running recorder (pid 14452) has been asked to pick up
                    motionIgnore, without a restart.
  audio             Saved, but not yet in force: recordAudio needs the recorder restarted.
  a threshold and
  audio together    both messages, which the old boolean could not say
  a rename          nothing at all
```

**A card posts fifteen fields at once, so the table alone was not enough.** What to say is decided
by diffing the stored record against the one replacing it - `SettingChanges` - and then asking the
table about each key that really moved. Warning about the other fourteen is how the page got here.

Two panels that had never said anything at all now do: **the retention panel**, whose clocks are
live, and **the password field**, whose value is read once when the run builds its plans and is
therefore not in force until a restart. So is **adding a camera**, which until now looked
configured and was watched by nothing until somebody restarted the recorder.

**Deliberately still silent: removing a camera and reordering the fleet.** A removal leaves the
running recorder recording a camera that is no longer configured, which is worth saying and is a
different sentence from the four above - it is not "not yet in force", it is "still in force".

**How the pieces fit.** `LiveTunable` is the one table of what each setting does; `LiveSettings`
is the per-camera holder, on the `Plan` rather than on a recorder because recorders are replaced
on every reconnect and a camera that dropped would otherwise revert to the settings it started the
day with; `LiveRetention` is the site-wide one, because there is one sweep loop for the whole
fleet; `LiveNotice` is the judgement both surfaces share, and since `aiMode` it takes the camera as
well as the keys, because one key's answer is not the same on every camera.
`FrameDifferencer` *pulls* from its holder once per frame rather than being pushed to,
which gets reconnects right for free, and the sweep pulls from its holder once per pass. The
trigger is `recorder.reload` beside the config - the shape `recorder.stop` already has - and
`config set`, the camera cards, the retention panel and the password field all drop it and say so.

**One reload, however many edits.** Two `config set` calls a second apart produced a single
reload carrying both changes, because the file is a request to re-read rather than a queue of
edits. That is the right shape and worth knowing before somebody reads the log and counts.

### `aiMode` is the last one, and it is not one setting - it is three transitions with three answers

**Analysed 2026-08-23, and then built the same day - option 2 below, the honest one.** The
analysis is kept above the outcome because the four transitions are still why the code looks as it
does, and because the decision it framed is the only interesting thing about this key.

The design has called this one "a lifecycle change wearing a setting's clothes" since it was
written, which is right and is not specific enough. Read per transition it comes apart:

| | what it needs | live? |
|---|---|---|
| `observe` -> `gate` | flip `GateOnSubject`, a bool read at trigger time | **yes, trivially** |
| `gate` -> `observe` | the same | **yes** - and this is the one that matters most, because a gate is the only setting in OpenTrueView that can stop a clip being recorded, and needing a restart to back one out is the wrong way round |
| `observe`/`gate` -> `off` | stop the subprocess, stop consulting the window | **yes** - the detector is running, so it can be stopped |
| `off` -> `observe`/`gate` | start the subprocess, and it needs frames | **only if that camera's substream is already open** |

**The last row is the whole difficulty and it is narrower than it looks.** The object tier reads
the substream, and `run` opens the substream when *anything* wants it -
`pixelMotion || keepSubstream || aiMode != off`. `MotionSourcesFor` gives `pixelMotion` for
`auto`, `pixel` and `both`, so **on this fleet every camera's substream is already open** and all
four transitions would be live on all fourteen. The exception is a camera on `motionMode onvif` or
`off` that also keeps nothing: for that one, switching the tier on means standing a substream
recorder up, which is a restart.

**So the answer is per camera, and `LiveTunable` answers per key.** That is the decision, and it
has to be made deliberately:

1. **Leave it restart-only.** Always honest, never a lie, and costs a site one restart the day it
   decides to gate a camera.
2. **Give the table a conditional answer**, and thread the camera through `LiveNotice`. The fact
   it needs was nearly published already: the heartbeat's `Watching` per camera is exactly
   `plan.Substream`. What was missing is that `LiveNotice.For` took keys and not the camera they
   belong to, and both call sites have it - `SetCamera` has `cam`, the settings POST has the
   camera. **This is the one that was taken**, and it was a real change: a fourth shape of answer,
   two surfaces, and a new class of self-test.
3. **Open the substream whenever the site has a detector configured**, which makes the condition
   go away by making it always true. Costs an RTSP session per camera on a site that is not using
   the tier, on a fleet where every camera already carries up to five. Rejected: spending a
   camera's session budget to make a setting instant is the wrong trade, and it changes the
   recording plan to serve a message.

**What must not happen is marking it `Live` and applying it where possible.** A site switching an
`onvif`-only camera from off to observe would be told no restart was needed, and the tier would
silently never start - which is the failure the whole table exists to make impossible, arriving
through the one key whose answer is not the same for every camera.

`LiveTunable.Applied` would not catch it, for the same reason it did not catch the stale
free-space floor: it asks whether *something* applies a key, not whether it applies for the camera
being asked about.

### So the table answers per camera now, and the fact it turns on is not the one the design named

`SettingEffect.PerCamera` is the fourth answer, and `EffectOf(key, CameraFacts?)` resolves it -
never back out as `PerCamera`, because a caller that has asked about a camera has been given an
answer and not another question. **With no camera to ask it resolves to `NeedsRestart`**, which is
the safe direction and the only one available; so does a camera the running recorder has no plan
for, and so does a recorder too old to say.

**The fact is `CanClassify`, not `Watching`**, and that correction is the one thing in this section
worth carrying. The design proposed reading the heartbeat's existing `Watching` field, which is
`plan.Substream` - and it is *nearly* right, which is the dangerous kind of nearly. It misses the
case where the site configures a detector while the recorder is running: the substream is open, so
`Watching` says yes, and the tier still cannot start, because `SubjectWindow` is built when the run
makes its plans and there was no detector to build one for. The surfaces would have said "in force
now" and nothing would have happened - **the exact failure this whole key was being careful
about, reintroduced by the shortcut of reusing a field that was already there.**

So the heartbeat carries a new field that means what the question needs: *a detector could be
started here without restarting anything.* Deliberately not "one is running" - a camera sitting on
`off` with its substream open answers **true**, which is precisely what a conditional live answer
has to know.

**And a fourth shape of answer needs a fourth sentence**, because "it needs a restart" is true and
misleading on a fleet where the same edit is instant on the camera beside it. `LiveNotice.RestartWhy`
carries the reason, from `LiveTunable.WhyNotLive`, so both surfaces say the same thing - and only
for the conditional key, because a "because" beside `recordAudio` would send somebody looking for
a camera to fix.

```
  (console)   ! A recorder is running (pid 20956) and is still using the settings it
                started with. Restart it for this to take effect.
                On this camera, because nothing is reading its substream, so there is
                no picture for a detector to classify.
```

### The refusal that matters is the recorder's, not the surface's

A surface reads a heartbeat up to ten seconds old, on a recorder that may have no plan for the
camera at all. So the holder refuses too, and says so: `LiveSettings` takes `canClassify` as a
**constructor argument** rather than trusting its callers, `Apply` declines an `aiMode` it cannot
honour, and `LiveSettings.Declined` is printed by the reload. That makes "a camera is never told
about a tier it cannot run" a property of the class instead of a guard every caller has to
remember - the same reasoning that made the detection settings a merge rather than a swap.

Measured on `cam-26` with `motionMode onvif` and the substream kept nowhere, so nothing was
pulling it:

```
  12:23:46   cam-26  wait   aiMode off -> observe needs a restart on this camera: nothing is
                            reading its substream, so there is no picture for a detector
  12:23:46   cam-26  live   motionThreshold 0.25 % -> 1.00 %
```

**The threshold in that pair is not decoration.** `config set cam-26 aiMode observe` alone asks for
no reload at all - the console had already judged the key not live here - so the recorder would
never have heard of it. The threshold is what forced a reload, and it is the only way to see the
holder make the judgement independently of the surface that had already made it.

### Proved by what the gate stopped and started doing, not by the log line

Seven minutes on `cam-25` against a scratch config and a scratch footage root, with the **stub
detector** standing in for a model - it answers every frame with "nothing", so `gate` means
*record nothing* and `observe` means *record everything*, which is as sharp a behavioural signal as
this fleet can produce:

```
  12:14:48   clip opened               aiMode off
  12:15:01   aiMode off -> gate        "the detector is starting; until it answers, nothing
                                        is suppressed"
  12:15:02   detector ready            one second later, nothing restarted
  12:15:07   ai: not recording         and every trigger after it, for 67 seconds
  12:15:36   clip closed               the one that was already open, under its own rules

  12:16:14   aiMode gate -> observe    "matched against the next trigger"
  12:16:14   clip opened               the SAME SECOND, with 11.0s of pre-roll

  12:16:49   aiMode observe -> off     detector subprocess count 1 -> 0
  12:17:10   aiMode off -> observe     detector subprocess count 0 -> 1
```

**All four transitions, on a live camera, and `analysing 160x90 grey at 4 fps` appears exactly
once in the whole run** - which is the same proof every other live setting here rests on, because
a rebuilt detector prints it again. Three clips, all decoding with zero errors; pre-roll 11.0s and
11.2s across the reloads, so the buffer was untouched.

**The second line is the one to read.** A clip opened in the same second the gate was backed out.
That is the transition the analysis above called the one that matters most - a gate is the only
setting in OpenTrueView that can stop a clip being recorded, and needing a restart to back one out
is the wrong way round - and it is now instant.

**Both surfaces were then driven against a real fleet**, on one page, with a recorder running on
both cameras:

```
  cam-25   In force now: the running recorder (pid 11664) has been asked to pick up aiMode,
           without a restart.
  cam-26   Saved, but not yet in force: aiMode needs the recorder restarted. ... On this
           camera, because nothing is reading its substream ...
```

Two cameras of one fleet, two honest answers, and the recorder started `cam-25`'s detector one
second after the page's save. **659 self-test checks**, up from 638.

**Nothing on the live installation was touched**: `opentrueview.json` unchanged since 10:31, the
event log and the account store since 10:27, and the site's own recorder (pid 3448, started 08:39)
ran throughout. Its heartbeat has no `CanClassify` field, so on this site `aiMode` correctly reports
as needing a restart until the build is deployed - which is the older-recorder rule doing its job
on the very key it was hardest to get right.

### The sixth trap, which the design missed

**Pre-roll cannot be live, and it looked like the easiest of the clip timings.** `PreRollBuffer`
is constructed once with a window taken from the pre-roll and evicts anything older. Raising the
pre-roll under a running recorder would therefore ask for frames the buffer had already thrown
away, and hand back a **shorter clip than the setting says** - quietly, in the reassuring
direction, which is the one that must never happen to evidence. It needs the buffer resized, not
a value swapped, so it is restart-only and the table says why.

### Nothing is NOT-YET-LIVE any more, and that is worth saying rather than quietly deleting

**The list is empty as of 2026-08-23**, and for two days it was most of the table. A key that is
live in *kind* - a number consulted per frame, per clip or per sweep - stayed `NeedsRestart` until
something actually applied it, because saying otherwise would tell a site no restart was needed and
leave a setting silently never in force. Every candidate has since been wired up, and the last of
them turned out not to have one answer at all. The pre-roll was never on the list and never will
be; the discipline is what matters, not the emptiness.

**`LiveTunable.Applied` is what stopped that being a promise.** It is composed from the holders
that do the applying - `LiveSettings.Applies` and `LiveRetention.Applies` - and the self-test
asserts it is exactly the set the table calls `Live` **or `PerCamera`**. So moving a key into the
live buckets without wiring it fails, and wiring one without moving it fails too. A conditional key
belongs in `Applied` because something does apply it; what varies is the camera, not whether
anything is wired up.

**Restore that discipline before adding a key, not after.** An empty list is easy to lose.

**The composition is in `LiveTunable` rather than in the self-test, and that placement is the
point.** A union assembled in a test is a place to forget the third holder; the one edit that marks
a key live is made in that file, three lines from the list of who applies it.

### The rest of this section is the design as written before any of it was built

It is kept because the five traps below are still the reasons the code looks as it does. **Every
item of "what to build" is now done**, and the design was right about all of them except the one
place it named a fact - see the correction under `aiMode` above, which is the only paragraph in
this whole section that reverses something the design decided.

**Read the last subsection first if you are short of time.** The hard part is not applying a
change; it is being certain which settings may be applied and which may not, and never letting
those two lists disagree.

### Why load-once was right, and what actually changes

`RunCommand` reads the config once (`RunCommand.cs:93`) and never again. That is correct and stays
correct: re-reading the whole file mid-run would mean **re-deriving a camera's record and view
profile while a clip is open**, which is the failure this project has spent two sessions avoiding
in other forms. Nothing here proposes a config reload.

What changes is narrower: a small, named set of *decision inputs* becomes readable-through rather
than captured-by-value. They are already plain records consulted per frame and per trigger, and
none of them is baked into an RTSP session.

### The two buckets, and one correction

**Live-adjustable** - all of these are numbers or small structures the detection and clip logic
consults every frame or every trigger:

| | where it is read |
|---|---|
| `motionThreshold` | `FrameDifferencer` compares it per frame (`options.AreaThreshold`) |
| `motionIgnore` (detection zones) | one `Mask`, rebuilt from the region list |
| `aiMode` off / observe / gate | starts or stops a subprocess; the gate consults `SubjectWindow`. **The one whose answer is the camera's** - live where its substream is already open |
| pre-roll, post-roll, merge window, max clip | read when a clip opens, so they apply to the *next* one |
| object classes, trigger topics | matched per event |

**Restart-required**, because each defines the shape of a stream or a process tree rather than a
decision made against it:

| | why |
|---|---|
| record / view profile | a different stream: DESCRIBE, SETUP, PLAY |
| `recordAudio` | a second RTP track, so likewise |
| keeping the substream, `motionMode` | changes which pipelines exist at all |
| `storage.root` | open file handles into a tree |
| adding or removing a camera, passwords | a whole recorder to stand up or tear down |

~~**Correction to what was said out loud while answering: retention is NOT live today.**~~ **It is
now** - built 2026-08-22 as `LiveRetention`, and the paragraph below was right about why it was
the easiest member of the live bucket. What it was correcting was the assumption that a thing
which *could* be live already was: the sweep loop closed over the config captured at start-up, so
until the holder existed a retention change needed a restart exactly like the rest, however
obviously live in kind it looked. That is the same assumption `LiveTunable.Applied` now makes
impossible to write down.

### The seam

One mutable holder per camera, carried by `Plan`, read through by everything that currently
captures a value:

- ~~`ClipRecorder` takes the holder (or a `Func<ClipOptions>`) instead of the `ClipOptions` record
  it captures today.~~ **Done 2026-08-23, and neither of those two.** It takes the holder
  *alongside* the record, and reads a `ClipTimings` out of it at the one moment a clip opens - a
  `Func<ClipOptions>` read per frame would have moved the end of a clip already being written.
- `FrameDifferencer` reads `options` through the holder, and `_mask` stops being `readonly`.
- The retention loop asks the holder each pass instead of closing over `config`.

**Applying happens on the frame loop**, between access units - the same place all clip state is
already mutated, and for the same reason that rule exists. A change applied from a watcher thread
could land midway through assembling a frame or extracting pre-roll.

**The trigger is an explicit signal, not a `FileSystemWatcher` on the config.** A file watcher
says "something in this file changed", which invites re-reading everything and re-deriving
profiles - the one thing that must not happen. A control file beside the config, the same shape as
`recorder.stop`, says "re-read and apply the live-adjustable subset". `config set` and the
settings page both drop it. The recorder loads the config, extracts **only** the allowlisted
subset, diffs it against what it is using, applies the difference, and **logs each field that
changed** - because a live change with no evidence it landed is worse than a restart somebody can
see.

### Five ways this goes quietly wrong

1. **Rebuilding `FrameDifferencer` to change a threshold blinds the camera.** It carries
   `_previous`, `_warmup`, `_held` and `_before` between frames (`FrameDifferencer.cs:61-64`). A
   new instance restarts the warm-up, discards the reference frame, and drops any half-made
   lighting decision. **Mutate in place and rebuild only the `Mask`** - and only when the region
   list actually differs, or every save costs a mask rebuild.
2. **A clip must not end under different rules than it began.** Pre-roll, post-roll and merge are
   read when a clip opens; applying them to an open clip would change its closing time mid-flight.
   Apply to the next clip and say so.
3. **The two lists will drift.** The recorder's allowlist, `config set`'s restart warning and the
   settings page's warning are three statements of the same fact, and this file already records
   what happens when a default is written down twice: they disagree, invisibly, because each is
   right where it is read. **One table, `LiveTunable.Keys`, consulted by all three**, and the
   self-test asserts every key `config set` accepts appears in exactly one bucket. A key silently
   in neither is the real failure - it would warn about a restart that is not needed, or worse,
   not warn about one that is.
4. **Failing towards "applied" is the dangerous direction.** An unparseable or unknown key must
   leave the running value alone and say so, never fall back to a default - a zone that quietly
   became empty is a camera that stopped ignoring a palm tree, and nothing about the picture would
   look wrong.
5. **The heartbeat should say what the recorder is actually using.** Today the settings page
   warns "a recorder is running and is still using the settings it started with" by comparing
   nothing - it fires on any recording setting. Once some settings are live, that warning has to
   become specific or it will cry wolf on the very changes this feature makes instant.

### What to build, in order

1. ~~`LiveTunable.Keys` - the one table, plus the self-test that every `config set` key is in
   exactly one bucket.~~ **Done.**
2. ~~The holder, and `ClipRecorder` / `FrameDifferencer` / the retention loop reading through
   it.~~ **Done except `ClipRecorder`**, which is the whole of what is left: it captures a
   `ClipOptions` record at construction and wants the holder or a `Func<ClipOptions>` in its
   place. There are two holders rather than one, split per camera and per site.
3. ~~The control file, the diff, and a log line per changed field.~~ **Done**, and the log line is
   stamped like everything else the recorder writes.
4. ~~`config set` and the settings page consult the table.~~ **Done on both**, and the page needed
   more than the table: a save posts a whole card, so what to say is decided by diffing the stored
   record against the one replacing it - `SettingChanges` - and then asking the table per key.
5. ~~Retention moved into the live bucket, since it is the cheapest and is currently
   mis-described.~~ **Done**, and it was.

### How to know it works

Not by reading the log line, which is the thing most likely to be right while the behaviour is
wrong. **Run the real recorder against a scratch config and a scratch footage root**, then:

- change `motionThreshold` mid-run and watch the trigger rate change **without** the
  `analysing 160x90 grey at N fps` line reappearing, which is what a restarted detector looks
  like;
- assert `FrameDifferencer.Seen` keeps climbing across the change rather than resetting - that is
  the warm-up trap, and it is invisible from the outside;
- apply a zone to `cam-25` mid-run and confirm its motion events fall the way the three-minute
  test already recorded (181 to 35) with no restart;
- confirm a **restart-required** key still warns, and still needs one.

### What must never become live

The record and view profiles, and anything that reopens a stream. The whole two-tier design rests
on a camera's chosen profile being **pinned at config time and not recomputed**, and the standing
rule this file has paid for four times is that a camera silently changing which stream it records
is the class of failure that only surfaces when somebody needs the footage.

## The six-camera outage of 2026-08-22, fixed the same day — and what it cost to make it sayable

**Found at about 14:30, fixed at 15:02, and the durable half built after it. Nothing here is
outstanding.** Kept at the top rather than filed below because it is the sharpest example in this
document of the shape everything else in it keeps taking, and because the *check* it produced is
the thing a fresh session most needs to know exists.

### What was wrong

**FFmpeg was not resolvable by the account both live processes run as**, so pixel motion detection
had not run since this host booted at 09:15, and the six cameras that depend on it recorded nothing
for six hours. Nothing anywhere said so.

```
  not recording          cam-17   cam-20   cam-25   cam-31   cam-32   cam-45
  recording normally     cam-21   cam-22   cam-23   cam-24   cam-26   cam-27   cam-29   cam-30
```

Those six are **exactly** the six pinned to `motionMode pixel` with no other trigger: the four
Reolinks publish no ONVIF events at all, `cam-45`'s own detector was found decorative by the
trigger audit, and `cam-17`'s event service has been refusing every subscription for weeks.

**Why.** `ffmpeg` is launched **by name**, so it resolves off `PATH`. It had been installed by
winget into a **user profile**, and that directory was on the **user** `PATH` for `Camera` and not
on the machine `PATH` at all. Since the start-up tasks went in on 2026-08-21 both processes run as
**SYSTEM**, which gets no user's `PATH`. So `Process.Start("ffmpeg", ...)` threw, every pixel
detector died on start-up, and the recorder's complaint went to a scheduled task's standard error,
which is nowhere.

**It came from the boot task, and the verification that missed it is the lesson.** That entry was
signed off with *"measured, not assumed: the recorder starts as SYSTEM and arms all fourteen
cameras"*. **Arming is not detecting.** Fourteen cameras really were armed; eight could trigger
without FFmpeg and six could not, and the check could not tell the difference. It was the *third*
time the move to SYSTEM cost something nobody predicted, after the camera passwords and
`users.json`.

### What was done, and one deviation from the fix as written

Verified before touching anything: no FFmpeg entry on the machine `PATH`, zero `ffmpeg` processes,
all six cameras' newest clips predating the 09:15 boot while `cam-21` and `cam-26` had clips from
minutes earlier, and a heartbeat claiming `Watching: true` for all fourteen.

FFmpeg was copied to `C:\Program Files\FFmpeg\bin` from an elevated console, the recorder was
stopped **cleanly** with a `recorder.stop` file, and both tasks were restarted. **The recorder
stopped in 3 seconds and no clip lost its sidecar.**

**The `setx /M PATH "%PATH%;..."` this section used to recommend was not used, and should not be.**
The machine `PATH` here is `REG_EXPAND_SZ` and five of its seven entries are `%SystemRoot%` forms.
`setx /M` would have done two kinds of silent damage: `%PATH%` in an elevated `cmd` expands to the
**merged machine+user** value, so the user's entries would have been copied permanently into the
machine `PATH` — the exact coupling the fix exists to remove — and the result is written expanded,
flattening every `%SystemRoot%` to a literal path. It also truncates at 1024 characters. Write the
registry value directly instead, preserving the type:

```
    (elevated)
    robocopy "<winget>\ffmpeg-9.0-full_build\bin" "C:\Program Files\FFmpeg\bin" /E

    $k = 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\Environment'
    $raw = (Get-Item $k).GetValue('Path', $null, 'DoNotExpandEnvironmentNames')
    Set-ItemProperty $k Path "$raw;C:\Program Files\FFmpeg\bin" -Type ExpandString
```

then read it back and check nothing was lost, duplicated, or expanded.

**Verified by the thing that was missed, not by the thing that passed.** Fourteen `ffmpeg`
processes came up — the documented start-up burst before the audit stands the observers down —
and **`cam-25` cut a clip 55 seconds after the restart**, its first since 08:16.

### Then the real defect, which was that OpenTrueView depended silently on something it cannot run without

`Ffmpeg.cs` is the answer, and **the subtlety in it is the whole point rather than a detail.**

**A check that simply started FFmpeg would have passed on this host, every time, all morning.**
Whoever runs a check runs it at a console, as the account whose `PATH` has FFmpeg on it. *"Can I
start it"* and *"can the account that actually records the property start it"* are different
questions with different answers, and only the second one matters. So `FfmpegProbe` reports both,
and `OnlyForMe` is the state that reads as healthy and is not.

`Resolvable` is decided **by attempting**, never by searching `PATH` — the same rule
`StorageTarget` follows by writing a file and `config ai --check` by starting the detector. A
hand-rolled `PATH` search would be a second implementation of the operating system's own search
order, which also takes in the application directory and every extension in `PATHEXT`, and the day
the two disagreed the wrong one would be printing the reassuring answer. The search that *is* there
only ever says **where**.

`ForAService` is `null` off Windows rather than guessed: a systemd unit is handed whatever `PATH`
its unit gives it, and answering that from inside a process the unit did not start would be
confident nonsense. **Null is never treated as a fault by any caller** — unsure is not a reason to
refuse, the same rule the stop-warning follows about an unreadable heartbeat.

Four surfaces, and each asks the question that is actually about **it**:

| | asks | because |
|---|---|---|
| `run` | can **I** start it | it *is* the process that starts the detectors, so there is no inference in it at all |
| `config check` | both, and escalates only if an entry runs as another account | a developer on `dotnet run` is not broken, and a check that failed on every dev box is one people learn to skip |
| `autostart --install` | can a **service** start it | the entry will be SYSTEM, and this is the check that would have prevented the whole thing |
| the heartbeat | is it **actually detecting** | see below |

**`config check` also names both copies when they differ**, which they do on this host now: this
console resolves the user-profile FFmpeg and a service resolves the `Program Files` one. Two
binaries, two true answers, and printing only the first next to a verdict about the recorder would
be the wrong number in the right place — which is most of this document.

### Armed is not detecting, and now the heartbeat says which

`HeartbeatCamera.Detecting` is the new field, and `Watching` is deliberately **unchanged**: it
always meant "a recorder has this camera open", it was true all morning, and making it lie the
other way would just be a second wrong answer. What was missing was the ability to say the
difference at all.

```
  cam-25   Clips: true   Watching: true   Detecting: false     <- pixel only, FFmpeg dead
  cam-26   Clips: true   Watching: true   Detecting: true      <- its own detector works
```

Measured, by running the real recorder with FFmpeg off the `PATH` against a scratch config. It
carries through to `RecordingState.ArmedNotDetecting`, to `/api/recording` and `/api/recorder`, to
a fourth **"not detecting"** state on the wall and the health page, and to the menu-bar light,
which now goes **amber** for a running recorder with blind cameras. Amber rather than green because
that light was green for six hours this morning; amber rather than red because red on that bar
still means something nobody chose, and this is worse than a stopped recorder precisely because a
stopped one at least looks stopped.

**`Detecting` is `bool?` and null means a recorder that did not report it.** Not saying is not the
same as saying no, and raising an alarm at an older recorder on a site that is recording perfectly
well is the crying-wolf direction.

### Two faults of my own, both caught by looking rather than by reading

- **Making the light amber broke the start/stop toggle.** It decided which action to send with
  `chip.dataset.state === 'on'`, so a running-but-blind recorder would have read as stopped and
  offered to start a **second recorder over a live one** — two RTSP sessions per camera per tier,
  two sets of clips in one directory, two heartbeats overwriting each other. What colour the light
  is and whether a recorder is up became different questions the moment there were four states, so
  `data-running` is now its own attribute. Found by asking what else read that value.
- **The first `config check` output named the wrong FFmpeg** — the user-profile copy, beside a
  verdict about what a service would do. Correct, and about the other binary. Hence `ServicePath`.

### The verification

**566 self-test checks, up from 540**, and the sharpest of them is deliberately not "the probe
finds ffmpeg": it is that resolvable-here-and-not-for-a-service is its own state, that a fleet with
no pixel-only camera is *not* refused an install over it, and that a machine `PATH` which cannot be
read settles nothing. A test that only asserted the happy path would have re-created the blind spot.

**Nothing on the live installation was changed except the machine `PATH` and the two restarts.**
`opentrueview.json` is untouched, every verification ran against a scratch config with its own footage
root, and the only footage this session wrote is one `cam-26` clip in the scratchpad.

~~**What is not yet done: the running processes are still the old build.**~~ **Closed 2026-08-22 at
17:07**, as a side effect of the rename migration rather than as a deployment of its own — that
script stops both processes and installs a fresh publish, which is exactly what this wanted. The
live heartbeat now carries `Detecting`, and it reads **14 of 14** — including all six of the
cameras this section is about. The wall's fourth state and the amber menu-bar light are live for
the first time. See the rename section at the top.

## The review's P and M sections, worked through end to end

**Done 2026-08-24, the thirteenth session, in six code commits - and with them every section of
[`CODE-REVIEW-2026-08-24.md`](CODE-REVIEW-2026-08-24.md) is resolved.** The review file carries
the per-item account; what belongs here is what was proven, and the two decisions.

### The media path was verified by recording, because that is the only proof that counts

The two big recorder changes rewrite how every video byte reaches disk, so reading the diff was
never going to be the evidence:

- **The RTP loop stops paying for what it drops.** It awaited four single-byte reads per packet -
  each allocating its own `byte[1]` - and allocated every payload before any drop test ran, so
  RTCP, unrequested channels and foreign-SSRC floods all paid full buffers to be discarded. On
  cam-32's measured 15.7 million foreign packets per twelve-hour session that was ~40 GB
  allocated purely to be dropped. Now the framing header lands in a reused scratch, the RTP
  header is parsed in place, and the SSRC is checked before the one copy that remains - the
  payload of a packet actually being kept. **Verified on the wire**: 15s of cam-22 through the
  new loop, 90 frames at exactly its 6 fps, the documented 2.67s GOP, the RTP clock within 10%.
- **Two copies of every video byte remain of eight.** The depacketiser already lays every frame
  out as four-byte start codes at offsets it chooses, so `EncodedFrame` now carries the NAL
  lengths - free in `Emit` - and the writer converts to MP4's length-prefixed form by writing
  each start code out as the length it precedes, straight from the frame's own buffer, never
  mutating it (the same array is still in the pre-roll buffer as Annex-B). The byte-scan over
  every 4K keyframe to rediscover boundaries the depacketiser had just written is gone from the
  live path and kept as the fallback for frames built anywhere else - **and the two paths are
  pinned byte-identical**, broken on purpose: corrupting a rewritten length by one fails exactly
  that check, at identical file sizes. The mdat is streamed behind a computed 8-byte header
  instead of being concatenated and then boxed - a multi-MB allocation per GOP per camera,
  straight onto the large-object heap, gone.
- **The proof**: 150 seconds of the real recorder on cam-22 (H.265) and cam-25 (H.264) against a
  scratch site - two motion clips with 11.3s and 10.3s of pre-roll, six substream segments on
  exact 1-minute rotation, and **all eight files decode with frames-out exactly equal to
  frames-written, zero errors, both codecs**.

The smaller per-frame costs went in the same pass: the pre-roll buffer's trim caches its
eviction boundary instead of walking to the second keyframe on every Add (the lead-in-delta case
is its own branch and its own checks), `AddParameterSet` answers the byte-identical repeat - its
own comment's "ordinary case, on every keyframe" - before parsing the id, the audio pre-roll trim
takes its expired prefix in one `RemoveRange`, and **a Keep=off camera - this whole fleet - bails
before the 30-second space check**, so a tier that never writes stops polling the disk and can no
longer log "continuous: PAUSED" about footage it does not keep at exactly the moment somebody is
diagnosing a full volume.

### The walks stop doing work nobody asked for

- **Retention's enumeration stat-ed every file in the archive on every sweep** while consuming
  the sizes only for folders it deleted. `TierFolder`'s size is lazy now - materialised *before*
  a delete, because afterwards there is nothing left to measure - so the ordinary sweep that
  finds nothing to do is a directory listing and no stats.
- **`StorageUsage` was walking every continuous folder three times**: its `CamerasWithSegments`
  helper re-enumerated per day, twice, over directories the main walk had already visited. The
  walk records writers-per-day as it counts each camera's segments, and the helper is gone.
- **`/api/clips` read every sidecar in the archive to show 200 cards.** The unwindowed listing
  walks day folders newest-first and stops once the limit is met - always reading **one more
  day** past the folder that met it, because a clip is filed by the day its trigger fired while
  its Started reaches a pre-roll earlier, so the next-older folder can hold an entry newer than
  one already collected. Pinned and broken on purpose: removing the slack fails exactly that
  check, on exactly the pre-rolled midnight clip. A time-of-day window disables the early stop,
  since it drops entries after they are read and a count reached says nothing then.
- **The wall stopped paying for the settings page.** `estimate` - a stat-walk over the measured
  archive - came off `/api/settings`, which the wall and the health page fetch on every load,
  onto `/api/storage/estimate`, which only the settings page reads.

### The config is read through a memo, and the line that keeps it honest

`ConfigDirectory` is `UserDirectory`'s mtime memo applied to `opentrueview.json`, which thirty-odd
call sites were re-reading and re-parsing per request - including the snapshot endpoint, polled
several times a second per camera. Same shape, same rules: path re-resolved every check so a
scratch site still aims it, a corrupt file keeps the last-known-good rather than reading as "no
config" (the state that 404s the whole site), a failure to read never cached as an answer.

**The line that matters: read paths only.** Every mutating endpoint keeps loading its own fresh
copy - it edits the instance in place before saving, and an edit to a shared cached instance
would leak to concurrent readers whether or not the save happened - and calls `Changed()` after
saving. Driven in both directions: a page save read back its own write immediately, and an
external `config set` landed within a second.

### And the pages stop re-answering questions whose answer had not changed

The review FramePlayer's 33ms loop ran from open to close whatever the state - thirty full
paints a second to advance a playhead that was not moving. It runs only while playing now;
everything that moves the playhead while paused calls the loop itself, and **a paused step that
had to fetch shows its own frame**, because the tick that used to show it is no longer coming -
the one behaviour the change could have broken, and the reason it is stated here. The timeline's
seven palette tokens are read once and re-resolved on the theme event (and on the OS preference
flipping under a 'system' choice, which dispatches none). settings.html wires its defaults-field
listeners once at top level instead of inside `boot()`, which re-runs after every save and
stacked one more closure each time - driven: one render per keypress after three re-boots, where
it was four. clips.html's hold toggle patches the one card's badge in place instead of
re-rendering every day section to change one word - driven both ways, with marked `<img>` nodes
proving nothing was rebuilt. And an in-progress clip's thumbnail renders **inside** the per-clip
gate, so N open archive pages queue instead of spawning N concurrent ffmpegs seeking into the one
file the recorder holds open - and the gate dictionary drops an entry once its thumbnail is on
disk instead of growing for ever.

### The two decisions, both about not unifying things that differ

- **R3's deferred (camera, day, tier) enumerator is declined rather than still deferred.**
  Retention discovers cameras from the *disk*, so it can decline to touch what is not configured;
  every other walker discovers them from the *config*. One enumerator would have to pick a side
  and quietly change the other's rule on a case-sensitive filesystem. The walks were streamlined
  in place instead, and the review file says so.
- **In-progress thumbnails serialise rather than share one render** - the simpler fix the review
  prescribed, taken as prescribed: still never cached, still fresh every ten seconds, just no
  longer concurrent.

### Verified without touching the live installation

**770 self-test checks**, up from 766, with three of the new ones broken on purpose to prove they
hold. Every endpoint change was driven against a scratch site through `OPENTRUEVIEW_CONFIG` with its
own footage root and account store; the recording runs wrote to the scratchpad; both projects
rebuild clean from scratch at zero warnings; and `opentrueview.json` (20:28), `users.json` (10:27)
and the live recorder - **14/14 armed and detecting throughout** - are exactly as this session
found them.

## Where things stand — read this first

**Newest first: the sound feature is finished, used, and proved in both directions.** The three
switches are on the settings page as rows on each camera card, with a button that asks the camera
what it can do; the wall's expanded view has a listen toggle and a hold-to-talk button,
half-duplex. **The site switched OFFICE 1 fully on, talked through it nine times from the phone
app, and confirmed it has listened on the phone.** Nothing about sound is unverified any more.

**The install is `ed32c96` (2026-08-27 08:50) and NOTHING IS UNDEPLOYED.** That deploy carried
`81cfda6`, which makes the recorder draw a clip's thumbnail when it closes - so **the archive's
first screen is warm from about an hour after 08:50 onward**, and the ~250 ms ffmpeg seek per card
is gone for every clip recorded from then on. The 17,897 older clips deliberately stay cold and
age out on the 14-day clock.

**Four deploys happened across 08-26 and 08-27**, and one of them had been recorded in this file
as *cancelled* for a day when it had in fact gone in. **Ask the binaries, never this file** -
`machine` prints the installed commit, and it has been wrong here more than once.

**Three things a fresh session should know before touching any of it:**

- **A browser can listen to four of the eleven microphones and never to the other seven.** The
  Reolinks send AAC and decode; everything else sends G.711, which no browser decodes. The four
  that work are the garage and the car park; every camera anybody would actually want to listen to
  is G.711. That is why the native app is where listening lands, and it is measured rather than
  argued - see the wall section at the top.
- **The WALL's talk button has never carried a real sample**, because this host has no microphone
  at all - and it needs HTTPS or localhost, since `getUserMedia` is refused off a secure context.
  The phone app's capture path *is* proved, by nine sessions of real speech.
- ~~**Every talkback packet so far is still silence.**~~ **Not any more, and listening works
  too.** The site talked through OFFICE 1 nine times on 2026-08-26 from the phone token, and
  confirmed on 2026-08-27 that it has heard a camera on the phone. **Both directions are proved
  on real hardware from the real client**; the sound feature has nothing unverified left in it.

Last updated **2026-08-25, after the phone-app groundwork** — the remote-access day answered
"can the internet reach this site" and built dynamic DNS end to end (`mpms.aptcams.com` follows
this site's address, kept current by the recorder); the session after it built **all three
things the phone-app plan asked of this repository**: the QR pairing surface, the per-address
sign-in limiter, and the API-only exposed binding - **and all of it was deployed at ~12:05 at
the site's instruction, so the install is `d276b76` and nothing is undeployed.** The state block
below is current, and the sections at the very top of this file carry the detail. Everything
below this section is the accumulated history; this is the state of play.

**This site is now exposed on one port, and that is new** - at the site's instruction, for
phone-app testing, on 2026-08-25 at about 12:45. The web boot entry runs
`--urls "http://127.0.0.1:5087" --api-urls "https://0.0.0.0:5444"`, so **5444 serves the
token-checked API and nothing else** - measured, `/api/clips`, `/settings.html` and
`/login.html` all answer an empty 401 there - and a firewall rule allows inbound TCP 5444 on
every profile. **Whether anything from the internet actually arrives is the router's forward,
which is the site's own and was not done from here.** The state block says how to undo it, and
the site asked to be told when to close it again.

**One decision is now worth making before the first phone is paired**, and it came out of the
phone-app brief rather than from this side: **the certificate does not name `mpms.aptcams.com`.**
Its names are `localhost, MPMS-CAM, 192.168.20.19, ::1, 127.0.0.1`, so ordinary hostname
verification fails against the DDNS name before the fingerprint pin is ever consulted. Either
the app replaces hostname verification with the pin - the stronger claim anyway, and what the
brief tells it to do - or the certificate is reissued naming the hostname, **which changes the
fingerprint and re-pairs every phone**. Cheap to decide now, expensive after phones are paired.
See [`PHONE-APP-BRIEF.md`](PHONE-APP-BRIEF.md).

**One thing to read first if you touch the exposure report**: the API-only work left it naming
a **loopback port** as the one to test a forward against, because "the first binding" and "the
exposed binding" stopped being the same value. Found and fixed the same day, pinned three ways
- see "The report was naming a port that can never be forwarded" at the top.

**What the site is waiting on, and it is the only live thread**: the **router forward** for
port 5444. Everything on this side is armed and measured; nothing from the internet arrives until
that forward exists, and whether it works is only testable from outside the router. **No phone has
scanned a pairing QR yet** - jsQR decodes the served code exactly, but the first real camera scan
is the last inch. Two documents are ready to hand to whoever builds the app:
[`PHONE-APP-BRIEF.md`](PHONE-APP-BRIEF.md) (the authority - wire contract, every endpoint, live
video) and [`PHONE-APP-CONNECT.md`](PHONE-APP-CONNECT.md) (only the live facts the brief predates:
build, port, base URL, the fingerprint in both forms, and the first-request recipe). **No token is
in either, deliberately.**

**And one decision is cheaper now than it will ever be again**: reissuing the certificate to name
`mpms.aptcams.com`. It changes the fingerprint, so it has to happen **before** any phone is paired.
See the paragraph above and §18.1 of the brief.

**Where a fresh session starts now**: the phone-app groundwork is **done on this side** - the
plan is **option 3** in the 2026-08-25 conversation: the app (built on the site's own dev
machine, never in this repository) pairs by the **QR code on the settings page's Pairing tab**
(address, API token, certificate fingerprint), then connects through one router port forward
with the certificate pinned, to a port served with `--api-urls` so scanners meet an empty 401.
~~What this repository owes it: the QR pairing surface, per-address rate limiting, the API-only
mode~~ - **all three built 2026-08-25, see the three sections at the top**. What remains is the
site's own: the router forward, the phone app itself, retiring Blue Iris. The natural next
moves here are **deploying the three commits** (the site's call), rendering the `apiOnly` field
on the machine page's reachability panel, and teaching the internet-exposure report to price an
API-only forward when the site actually makes one. *(The paragraphs below this line date from 2026-08-24 and earlier - read them as
history; the review is finished and deployed.)*

**A full-codebase review ran on 2026-08-24 and its findings live in
[`CODE-REVIEW-2026-08-24.md`](CODE-REVIEW-2026-08-24.md)** — every finding adversarially
verified against the code, with file:line and quoted evidence. **Every section is now resolved
and marked so in that file**: A, B and R by the twelfth session (`c35d8c6` through `21de6b9`),
and **P and M by the thirteenth** — see "The review's P and M sections, worked through end to
end" above. Nothing of the review remains open. The review file says which of its suggestions
were deliberately narrowed or declined and why, and lists what was checked and cleared as
deliberate, so nobody "fixes" a documented decision.

Worth knowing from that session before trusting the review blindly: **one of its claims did not
reproduce** — the `<\b>`/`<\i>` escapes it reported in index.html do not exist at its own pinned
commit, and the annotation in the review file says so. The rest held. The fixes that can be seen:
the settings page's volume buttons now fill `V:\OpenTrueView` rather than a spaced directory name
that would have silently split the archive; a slow wall viewer is cut loose and reconnects
cleanly instead of getting mid-GOP smear; a camera whose password will not decrypt is tried once
and never retried; the wall's status line says *"no recorder is running"* when that is why every
corner is amber; and `.mono` on the settings page — used twelve times, defined nowhere — renders
in tabular Plex Mono at last. **The self-test is 766 checks**, up from 759, and the new ones were
proven the house way: re-breaking each fix fails exactly the intended checks.

**The site is running `00efc7f`, deployed 2026-08-24 at 12:07 at the site's instruction, and
nothing is undeployed.** The seventeen code commits that had accumulated - the five from before
the review, the six review-fix commits, and the thirteenth session's six P/M commits - all went
in at once. The recorder stopped cleanly in ~2s and the heartbeat was back in ~6s, which is how
long the property was not recorded; verified by looking rather than by the script's summary
(both installed DLLs stamped `00efc7f`, the recorder reporting the same commit in its own
heartbeat, 14/14 armed and detecting, certificate fingerprint `6F:9C:96:77:…:59:2E` unchanged,
the web app reading the real account store, and of 223 clips written in the surrounding hour the
only four without sidecars were one second old - open clips, not losses). **The deploy also
applied the site's 20:28 `bus` change**, which had been saved-but-not-in-force since 2026-08-23:
a restart is what applies that block, and this was one.

**What the eighth session did.** It took the remaining member of the installer family, backlog item
2, and started at the only place an updater can start: *what is installed*. That question turned
out to have been answered on disk since the first publish — the SDK stamps the source commit into
every build, and nothing had ever read it, while every session re-derived that hash by hand into
prose where this file records it **wrong three times**. So the stamp is surfaced, the half that
stops it lying is added (a build made over uncommitted edits reports a clean commit it does not
contain), the recorder states its own build in the heartbeat because both live processes run as
SYSTEM and cannot be asked from outside, and the deploy now says what is changing and checks that
the recorder which came back is the build just installed.

**And putting that line on `machine` found that `machine` could not see the recorder.** A live
fault, pre-existing, confirmed against the installed build: one unguarded property, three guarded
ones around it, and a catch reading "access denied" as "it exited". See the two sections at the top
of this file. **724 checks**, up from 701.

**The site is running what this file describes, and the storage decision is half made.** That is
new: for most of this week `master` ran ahead of the install and the storage numbers were wrong.
Both are now settled.

**What the seventh session did.** It picked the backlog's installer/uninstaller family, which the
previous handover flagged as the one with the most design already written down. **Asking what an
installer would have to arm found a hole in a guard first**: `autostart --install` refuses a
start-up entry over camera passwords SYSTEM cannot open, and it asks that of the fleet that exists
when somebody installs — so on a **first** install there is nothing to refuse and the entry is
armed over nothing. Every camera added afterwards then takes exactly the scope it would have
refused, silently. Fixed at both ends, pinned apart, **701 checks**. Then the two scripts, and
running them found two more things — one of which briefly moved this site's own footage root. See
"An installer and an uninstaller" near the top; the incident and its one wrong line in the audit
trail are written up at the end of it.

**What the sixth session did, in order.** It began with the handover's own instruction - re-run
`retention --drill` at the corrected rate - and **the rate turned out to be the smaller half of
what was wrong with it**: the drill wrote a substream tier for every camera every day whatever the
config said, and that is the tier the space pass sheds first. Same trap as the storage rate, one
layer along. Then, with the drill honest, **item 1 became two priced options** rather than an open
question. Then the CSS was made one thing before it drifted, and a **theme switch** built on it.
Then the site said *deploy*, and then *set retention to 14 days* - and setting it found that
**`config set` had never recorded a retention change at all.**

~~**The thing a fresh session most needs to know: `master` is a dozen-odd commits ahead of what is
running, and none of them is.**~~ **Deployed 2026-08-23 at 15:47, at the site's instruction, and
everything below is now in force.** Sixteen commits went in - the clip timings, the segment
length, the trigger filter, the stale free-space floor, `aiMode` per camera, the storage-rate fix,
the drill fix and the theme work. **Six seconds of not recording**, measured by the script that did
it, and the recorder stopped cleanly in two of those.

The install is the **15:45 publish**, staged from **`1d5acb6`** - so **`git log --oneline
1d5acb6..HEAD` is the honest count** of what is not running, rather than a number in this file,
which was wrong three times and went stale once in the act of being written down. Deploying is
[`deploy/deploy-build.ps1`](deploy/deploy-build.ps1) from an elevated console, dry run first. It
stops the recorder, so it stays the site's call.

~~**Five code commits are now undeployed.**~~ **Deployed 2026-08-23 at 20:18, and it is the first
deploy this project has been able to verify rather than assume.** Eleven commits, `1d5acb6` ->
`98ded49`, and the new check at the end of it read:

```
  the running recorder is the build just installed (98ded49)
```

That sentence had never been available before. Verified independently of the script afterwards:
both installed DLLs stamped `98ded49`, the recorder (pid 18036) reporting the same commit in its
own heartbeat, **14/14 armed and detecting**, the certificate fingerprint `6F:9C:96:77:…:59:2E`
**unchanged**, the web app reading the real account store, and 29 clips written in the first
quarter of an hour - of which the only ones without a sidecar had been written to within the
second, which is an open clip and not a loss.

**And the fault that deploy carried is gone**: `machine` sees all three processes again.

**One code commit is undeployed as of the end of the session**, from the object-detector panel work
that followed. It is not urgent and not worth a restart on its own - but see "What the site should
know" in that section, because **one setting the site changed at 20:28 is saved and not in force**,
and that is true regardless of the commit.

*(The list below is what was undeployed before 20:18, kept because it explains what went in.)*

- **`7962b5b`** fixes `machine` being unable to see the recorder or the web app at all. It is the
  one to read first, because **the installed build has this fault right now**: run `machine` at a
  console today and it reports one process — the CLI that asked — and *"OpenTrueView is 1% of this
  host"*, while the recorder it is not counting holds 376 MB and 37 threads. `TotalProcessorTime`
  is refused for another account's process, and both live processes have run as SYSTEM since
  2026-08-22. **`/machine.html` is probably unaffected** because the web app runs as SYSTEM itself,
  which would explain why nobody noticed — that is reasoned and **not measured**, and reading the
  live page settles it in one look.
- **`68f5154`** makes every build say which commit it came from, and **`dadaf93`** makes the deploy
  say what is changing and verify that the recorder which came back is the build just installed.
  Until they are deployed this site's recorder cannot state its build, so `machine` correctly
  answers *"it predates that field"* — the older-recorder rule doing its job on the newest field.

**And the two the previous session left, unchanged.**

- **`d8d1604`** makes `config set` record a storage or retention change in the event log. The
  **running** build does not — and that stopped being merely untidy this session: the `-Data` bug
  moved this site's footage root at 16:52:53 using a build that *has* the fix, and it was moved
  back at 16:54:07 using the installed build that does *not*. So **the log records the move out
  and not the move back**, and its last word on the storage root is wrong until something moves it
  again. `opentrueview.json` is the authority: `V:\OpenTrueView`, and it has been since 16:54.
  Nothing was lost — `storage.root` is restart-only, the recorder never restarted, and it was at
  14/14 detecting throughout.
- **`4d0c66a`** makes `config add` and `config passwd` say so when a password is stored in a scope
  the boot entry cannot read. Until it is deployed, adding a fifteenth camera to this site from the
  console stores a `dpapi-user` password in silence, and that camera would never record after a
  reboot.

None of the five is worth six seconds of not recording on its own; fold them into the next deploy.
**The first one it is worth doing is the deploy that installs `68f5154`**, because after it every
later deploy can prove its own restart took — and `dadaf93` will print the commits going in rather
than leaving them to be counted by hand.

**The third thing: distrust any storage figure in this file dated 2026-08-21 or 2026-08-22.**
Soak-era figures (2026-08-19/20) are sound. See "The storage rate was measured against a clock that
had stopped" for which is which and why — **and note that "soak-era figures are sound" is a
statement about what they measured, not about what they can be re-used for.** The drill was quoting
them as this fleet's rate two days after the fleet changed, which is how the same mistake happened
twice.

### If you read nothing else: this volume fills in about two weeks, and the three figures below were wrong

**Corrected 2026-08-23 at 13:00, and the correction is larger than anything it corrects.** This
site writes about **80-99 GB/day**, not 469. The escalating series this section used to open with
was an artefact, and it was read three times as a worsening trend:

```
  what it said              what it was                            what is true
  2026-08-21  196.4 GB/day   99 GB of archive / 12.1h of soak       ~80 GB/day, and it has
  2026-08-22  384.7 GB/day   193.9 GB of archive / 12.1h of soak    not moved much across
  2026-08-23  469.2 GB/day   236.5 GB of archive / 12.1h of soak    the three days
```

**Every one of those is the whole archive divided by the twelve hours of the August soak.** The
numerator grew each day and the denominator was frozen, so the "trend" was the archive getting
bigger. `StorageUsage` derives recording time from the **continuous tier** - segments divided by
the cameras writing them - because that measures recorder *uptime* rather than activity, which is
the right idea and was the right implementation until **2026-08-21, when this site stopped keeping
the substream**. From that day on every day answered *zero hours* while its clip bytes stayed in
the numerator, and the last hours anybody had written were the soak's.

Fixed the same day: where there are no segments the clips are the clock, first write to last
write, and both surfaces now say which clock was used because the two are not equally good. A
day nothing moved between midnight and six counts those hours as not recording, so the span-derived
rate **reads high** - bounded and wrong by tens of per cent, where the thing it replaces was wrong
by six times. See "The storage rate was measured against a clock that had stopped".

Measured three ways, which is why the range above is a range:

```
  config check      98.6 GB/day over 62.7h of recording    per 24h the recorder was up
  file mtimes, 48h  79.0 GB/day                            per 24h of wall clock, downtime included
  day folders       77.0 GB (08-22), 41.5 GB (08-23 part)  the two days since the model changed
```

**At ~80 GB/day the volume fills in about 20 days, not 3.4**, and the 30-day clip policy wants
~2.9 TB against 1.58 TB free. It still does not fit - but by about a factor of two, and retiring
Blue Iris (2.0 TB on `V:`) would make it fit comfortably. That is a materially different decision
from the one this section described this morning.

**And the drill was then run against that rate, which is how the day count gets pinned rather than
divided out.** It fills on **day 15** and **14 days of clips fit** - fifteen rather than twenty
because it uses the per-recording-day rate, which is the conservative of the two and the one that
reads high on a site quiet overnight. Take 15 as the planning number and 20 as the optimistic one;
they differ by their denominator and not by their arithmetic.

**What the drill also found is worse than a day count, and is the reason to act on this rather than
watch it.** It had been writing a substream tier for every camera every day whatever the config
said - the tier the space pass sheds first - so it reported the squeeze costing a safety net. This
fleet keeps no substream. **There is nothing expendable to lose: from day 15 the sweep deletes a
day folder of motion clips, every day, and that is the evidence.** See "And the same trap was in
the retention drill, one layer along".

**And the decision now has two priced options rather than an open question.** Measured the same
day: on this volume as it stands the written 30-day policy is fiction from day 15, and 14 days is
the honest number. **Retire Blue Iris (~2.0 TB on `V:\VideoStor`) and the 30-day policy fits
outright** - 3,011 GB at steady state, **439 GB still free, and the space pass never fires at all**.
That is a stronger result than "close to fitting", and it is item 1.

**The per-camera split is unchanged in shape and is still where the answer is**: `cam-25` 19.6%,
`cam-26` 15.8%, `cam-23` 14.7%, `cam-21` 11.1%. The detectors are firing hard, and that half was
never in doubt - `triggers --days 1`:

```
  cam-24  13.5/hr  its own      cam-23  12.7/hr  its own      cam-26  10.9/hr  its own
  cam-25  13.1/hr  pixel        cam-20  11.5/hr  pixel        cam-21   8.2/hr  pixel
  cam-17  12.8/hr  pixel
```

Against the historical write-ups further down, three of those are new facts rather than known
ones: **`cam-24` is now the busiest camera on the fleet** and is triggered by its own detector, so
it is a camera-side sensitivity question and not ours; **`cam-17` fires 12.8 an hour on a 0.06%
threshold**, which is four times more sensitive than the fleet default and is entirely our
differencer; and `cam-20` is still at 11.5 an hour, which is consistent with this file's standing
hypothesis that it lost its detection zone and is watching the public road again.

**Two things make this more actionable than it was.** A retention clock can now be lowered without
restarting the recorder - it applies at the next sweep, within half an hour - so the policy can be
tightened, watched for a day, and put back, without the property stopping being recorded for any
of it. And `cam-17` is the one camera already running the object tier in `observe`, which is
exactly the evidence a `gate` decision needs: it is cutting 128 clips a day that its own
classifier finds no person in.

**And it is far less urgent than it looked**, which is the practical effect of the correction: a
fortnight of headroom rather than a long weekend. Nothing about the decision changed except how
much time there is to make it.

**None of it is applied here**, for the reason this file gives every time: raising a threshold or
drawing a zone on a live security camera trades storage for the chance of missing something, and
that is the site's call rather than a build's.

### What happened on 2026-08-23

- **Live tunables finished and deployed.** The retention clocks joined the threshold and the
  detection zone, the settings page stopped guessing and reads the one table per key, and the
  build went onto this site at 08:39 - **six seconds of not recording**. The live heartbeat carries
  `LiveTunables: true`. See "Changing a setting without restarting the recorder".
- **And then the clip timings and the segment length joined them**, which was items 1 and 2 of
  what was left: post-roll, merge window, max clip length and the substream segment length are
  live on both spellings, each latched when its file opens so one already being written closes
  under the rules it began with. Proved by *when a clip closed* and *how long a segment ran*
  rather than by the log line. **Not yet deployed to this site** - the build is in the repository
  and the running install is the 08:39 one.
- **And the trigger topics and object classes after them**, which was item 3 and the one that
  breaks the pattern: matched per event rather than latched, read off the event task rather than
  the frame loop, and per camera with no site-wide spelling. Proved by pointing cam-22's override
  at `Monitoring/ProcessorUsage` - a notification it sends on a timer and had been ignoring all
  run - and watching it cut a clip 21 seconds later.
- **And then `aiMode`, which was the last of the five and the one that broke the table's
  vocabulary.** Analysed first and built after: three of its four transitions are trivially live
  and the fourth is live only when that camera's substream is already open, so `LiveTunable` grew
  a fourth answer - `PerCamera` - and `LiveNotice` now takes the camera as well as the keys.
  Proved on `cam-25` with a stub detector, where `gate` means record nothing: **the gate started
  suppressing five seconds after the reload, and a clip opened in the same second it was backed
  out.** The list of live settings is now finished.
- **And the fact the design named for it was the wrong one**, which is the finding worth keeping:
  it proposed the heartbeat's existing `Watching`, and that misses a site which configures a
  detector while the recorder is running - substream open, tier still unstartable, both surfaces
  cheerfully saying "in force now". The heartbeat carries `CanClassify` instead.
- **And that found a real hole**: `storage.minFreeGb` was live for the retention sweep and stale
  for the substream tier's pause floor - two readers of one setting, and only one of them through
  the holder. `LiveTunable.Applied` cannot catch that shape, because it asks whether *something*
  applies a key rather than whether everything that reads it does.
- **And then the biggest correction in this file: the storage rate was six times too big**, and
  had been since the recording model changed on 2026-08-21. It divided by a clock derived from the
  substream tier, which this site stopped keeping that day, so every figure after it was the whole
  archive over the twelve hours of the August soak - growing daily, and written down three times
  as a worsening trend. **The site writes about 80 GB/day and has ~20 days of headroom, not 3.4.**
  Found by the site asking whether the number included Blue Iris. See "The storage rate was
  measured against a clock that had stopped".
- **And then the same fault a second time, in the retention drill** - found by doing the obvious
  next thing, which was re-running it at the corrected rate. The rate was the smaller half: the
  drill wrote a **substream tier for every camera every day whatever the config said**, and that is
  the tier the space pass sheds first, so it was modelling a squeeze that costs a safety net on a
  fleet with no safety net to lose. Now **day 15 and 15 days of clips held, with 14 days fitting**,
  against day 9 and 7. The old `fits` line was also reserving ~270 GB for a tier nothing writes.
  **669 checks**, and re-introducing the old fixture behaviour on purpose fails two of them. See
  "And the same trap was in the retention drill, one layer along".
- **And that made item 1 answerable rather than only better informed**: measured both ways, the
  written 30-day policy is fiction on this volume from day 15, and **retiring Blue Iris makes it
  fit outright** - 3,011 GB at steady state, 439 GB spare, and the space pass never firing.
- **The first stylesheet this site has ever had.** `wwwroot/theme.css`: the palette was written
  down **twenty-one times** across seven pages, plus three more copies of `--live` in
  `session.js`, and they had not drifted - which is exactly when to make it one thing. It is the
  prerequisite both the themes item and the settings-page breakup were waiting on. It also nearly
  shipped with the sign-in page unstyled, because a gated stylesheet is a 302 the browser discards
  in silence; `Auth.UnreachableLoginAssets` now refuses to start rather than leaving that to be
  remembered. See "One palette, in one file".
- **And then the theme switch on top of it**, which is most of backlog item 6: **System / Light /
  Dark / High contrast** in the menu bar, per browser in `localStorage`, applied in `<head>` by
  `theme.js` so there is no flash and the sign-in page honours it too. **The contrast theme is
  measured** - 19.68:1 body text, 4.33:1 edges - and measuring it found that the ordinary light
  and dark palettes sit at **1.4:1 on `--line`**, against the 3:1 asked of an interface edge.
  Recorded rather than changed, because that is how the running site looks and it is the site's
  call. The guard from the commit before caught `theme.js` missing from the allowlist on its
  first real outing.
- **And then all sixteen commits were deployed, at 15:47, for six seconds of not recording.** The
  site is running what this file describes for the first time since 08:39, and the heartbeat
  carries `CanClassify` on all fourteen cameras - so `aiMode` is answerable per camera here rather
  than always needing a restart. Verified from the new heartbeat, the footage tree and the live
  pages rather than from the script's own summary. See "The deploy of 2026-08-23 at 15:47".
- **And then the storage decision was made: clip retention is 14 days**, set at 16:10 with no
  restart. It deletes nothing today - the oldest footage here is four days old - and it makes the
  written policy match what the disk can honour. **Setting it found that `config set` never
  recorded a retention change at all** while the settings page did, so this site's own clock
  change left no trace in the audit trail. Fixed, pinned two ways, and the 16:10 change is
  written up here rather than back-filled into the log.
- **Both surfaces stopped saying "in force now" about changes that are not.** A retention clock is
  live and waits up to half an hour for the next sweep; a clip timing waits for the open clip to
  close. When a live key lands is in the same table as what it does, and both surfaces read it.
- **`cam-17`'s object tier went into force with that restart** and is measured at ~15% of one core.
  The week of sidecars `observe` exists to produce has started.
- **[`deploy/deploy-build.ps1`](deploy/deploy-build.ps1) exists and has been run**, so deploying is
  one elevated command with a dry run in front of it rather than six typed while nothing records.
- **Eight new backlog items** arrived and are at the top of the backlog, unprioritised: a phone
  app, an update path, tabs on the settings page, a sortable wall, Home Assistant, themes, an
  installer and an uninstaller. ~~**There is no installer and no uninstaller today**~~ - **two of
  the eight are now built**; the other six are untouched.
- **A real fault fixed**: the Record audio box on the camera card was never sent, so ticking it did
  nothing and every unrelated save of that card silently switched audio off.
- **The day ended with the site running all of it.** Deployed at 15:47 for six seconds of not
  recording; clip retention set to 14 days at 16:10, which deletes nothing today; and one code
  commit (`d8d1604`, the retention-logging fix) left committed and undeployed on purpose, because
  it is not worth stopping the recorder for on its own.
- **And then a seventh session built the installer and the uninstaller**, backlog items 7 and 8 -
  and asking what an installer would have to arm found that **a start-up entry armed on a site
  with no cameras yet is armed over nothing**, because the guard that refuses one has nothing to
  refuse. Two fixes, **701 checks**, both halves verified by breaking them on purpose. Running the
  scripts rather than reading them found two more, one of which moved this site's own footage root
  for seventy seconds and left the audit trail with one wrong line. See "An installer and an
  uninstaller" near the top.
- **And then an eighth session started the update path and found the answer already on disk.** The
  first thing an updater must know is what is installed, and **the SDK has been stamping the source
  commit into every publish since the first one** - the installed binaries carry `1d5acb6`, exactly
  what this file says, while every session re-derived that hash by hand into prose where it was
  **wrong three times**. Surfaced, plus the half that stops it lying: a build made over uncommitted
  edits now says so, because Source Link records `HEAD` and nothing about the working tree. The
  recorder states its build in the heartbeat - the only way to ask on a site whose processes run as
  SYSTEM - and the deploy lists the commits going in and checks that the recorder which came back
  is the build just installed.
- **And putting that line on the machine panel found the panel could not see the recorder.** A live
  fault on this install, pre-existing and confirmed against the installed build: `TotalProcessorTime`
  is refused for another account's process and was the unguarded first line of `Measure`, with three
  guarded neighbours around it, so both SYSTEM-owned processes were swallowed by a catch that reads
  "access denied" as "it exited". `machine` reported **OpenTrueView at 1% of this host** while
  measuring only the CLI that asked. **724 checks**, up from 701.
- **And then all eleven commits were deployed, at 20:18, and it is the first deploy this project
  could verify rather than assume.** `1d5acb6` -> `98ded49`, and the new check at the end read *"the
  running recorder is the build just installed (98ded49)"* - a sentence that had never been
  available. Confirmed independently of the script: both DLLs stamped, the recorder reporting the
  same commit in its own heartbeat, 14/14 detecting, the certificate unchanged, and the machine
  panel seeing all three processes again.
- **And then reading the event log to see what the site had been doing found a third silent
  panel.** It had dropped `bus` from the object detector's class list at 20:28 through the settings
  page, twice, and been told *"Saved."* - **every key in that block needs a restart**, because
  `SubjectWindow` is built once when the run makes its plans. The console had been warning about it
  correctly the whole time, so this is the same one-fact-two-surfaces shape as the retention-logging
  gap found the day before, with the surfaces swapped. **733 checks.**
- **And then a ninth session swept the class instead of repairing another instance.** The finding
  above ends *"when one surface gains a judgement, the other one is where to go and look next"*, so
  every event slug was counted against the files that write it - and **five** turned out to be
  written by the settings page and by nothing on the console: camera added, removed, tuned,
  reordered, and the object detector configured. A site administered from a console, which is the
  only way one can be administered before an account exists, left no trace of any of it. The
  wording now lives once in `SiteEvents`, which found the page interpolating a `List<string>` into
  every `camera-tuned` note it would ever have written.
- **And asking what a removed camera's folder does next found two correct decisions that
  compound.** The recorder goes on recording a camera that has been removed - the reload
  deliberately will not half-apply that - while retention has just stopped sweeping its tree,
  because it only expires a directory whose camera is configured. So the folder grows and nothing
  will ever delete it. **The settings page said the reverse in as many words**: its confirmation
  read *"Recording stops."* Both surfaces say it now, and the "delete it by hand" advice - which
  cannot succeed while the recorder holds the open clip - waits for the restart. **751 checks.**

### The recording model changed on 2026-08-21, and everything below predates it

**Read this before anything else in this file.** The site instructed a different shape and it
reverses one of the founding design decisions, so a fair amount of the accumulated detail further
down argues for the old one. Where they disagree, this is right and that is history.

| | Was | Is |
|---|---|---|
| Substream | recorded around the clock as a safety net | **watched for motion and thrown away** |
| Clips | motion-triggered main stream, on top of that | motion-triggered main stream, and **the whole archive** |
| Audio | never recorded | **recorded where a camera is opted in**, off by default |
| Keeping the substream | on by default | **off by default**, a per-camera switch |

The reasoning the site gave is sound and worth carrying: substream footage is 352x240 on six of
these cameras, which is not something anybody identifies a person from, so it is insurance rather
than evidence. **What it costs is real and is not hypothetical on this fleet**: the clips are only
ever what a detector decided was worth keeping, and `cam-26` fires 35 clips an hour on changes
OpenTrueView's own detector scores **0.00%** on - the two instruments genuinely see different things,
and the net is what used to cover the gap. That is why it is a switch rather than a deletion.

**Watching and keeping used to be one flag**, which meant a site that did not want the footage
could not have pixel detection either - and pixel detection is what covers the eight cameras of
fourteen that cannot be relied on to report their own motion. `ContinuousOptions.Keep` splits them:
the stream is still pulled, depacketised, clock-repaired and handed to the detector, and only the
writing is in question. Same one RTSP session either way.

**And it broke the liveness signal, which is the part worth understanding.** While the substream
was kept, "is anything being written for this camera" was a fine proxy for "is the recorder alive" -
something was written every second of every day. Under motion-triggered recording silence is what a
quiet corridor looks like, so a warning built on it fires on every well-behaved site and stays
silent on the one where the recorder died at four in the morning. So the recorder says so itself:
`RecorderHeartbeat`, a file beside the config touched every ten seconds, stale after sixty, removed
on a clean stop. That gives three states where there were two, and the middle one is the point:

| | |
|---|---|
| **REC** | a clip is being written right now |
| **watching** | a recorder has this camera armed and nothing has moved |
| **not recording** | nothing is watching it at all |

The first two look identical on disk and could not be more different.

### Where this site actually is, right now

- **The config is on the real installation** at `C:\ProgramData\OpenTrueView\opentrueview.json`, moved
  there 2026-08-21 from the scratch copy everything had been verified against. Backed up first as
  `opentrueview.json.backup-20260821-110325`. It carries `cam-17` renamed to **OFFICE 1**, the
  substream not kept anywhere, and `cam-17` pinned to `motionMode pixel`.
- **The substream setting is now inherited on every camera**, cleared 2026-08-21 at the site's
  instruction and backed up first as `opentrueview.json.backup-20260821-203609`. Ten cameras had it
  *pinned* to false by a tick-box that could not express "inherit"; nothing about what is recorded
  changed - both values were `off` - but a future site-wide change to the safety net now reaches
  all fourteen instead of four. `motionMode pixel`, the two detection zones, `cam-32`'s pre-roll
  and every `recordAudio false` were left exactly as they were. See "Somewhere to get back to".
  **And it is in force rather than merely saved**: the site restarted the recorder itself at
  20:48, twelve minutes after the edit, so the running process has read it. *(That recorder was
  pid 4680; it has been replaced several times since, and as of 2026-08-22 the running one is
  started by a scheduled task at boot rather than by anybody.)*
  **It has since held under the site's own use, which is the real verification**: naming the
  remaining nine cameras saved nine cards through the settings page, and not one of them re-pinned
  `continuous`. The old tick-box would have pinned every one. Their browser had picked up the new
  three-state select, which is what `no-cache, must-revalidate` on the static files is for.
  **Thirteen of fourteen now carry an explicit `recordAudio: false`** from those same saves - that
  is correct rather than a repeat of the same fault: audio inherits from nothing by design, so an
  explicit false is the only thing it can mean, and it is the one setting where "somebody decided"
  is worth recording in the file.
- **Two detection zones are live, and as of 2026-08-22 they are on `cam-25` and `cam-45`** - read
  off the live config rather than from this file, which had said `cam-25` and `cam-20` since they
  were applied on 2026-08-21:

  ```
  cam-25   0.563,0.556,0.313,0.444   the bottom-right, 14 % - the palm.  watching 86 %
  cam-45   0.672,0.089,0.076,0.861   a strip down the right, 7 %.        watching 94 %
  ```

  `cam-25`'s is unchanged and is the one measured on 2026-08-21 (backed up then as
  `opentrueview.json.backup-20260821-151356`) - see "Detection zones". **The other two moved without
  being written down**: `cam-20`'s band across the public road is **gone**, and `cam-45` has one
  that no session recorded. Neither was touched by this session; they are the site's own edits
  through the settings page, which is exactly what that page is for.

  **`cam-45`'s is almost certainly why it stopped recording its main stream continuously** - this
  file records it at 7.5 clips an hour of near-threshold nothing, and next-step 2 lists it as
  wanting work. Measured 2026-08-22 at 15:31, its detector alive and FFmpeg working: **93 frames,
  0.00 % throughout**. That item is closed by the zone rather than by a threshold. **`cam-20`
  losing its zone means its background traffic is back**, and next-step 2 is live again for it.

  The lesson is the ordinary one for this file: *a fleet fact written down once is a fleet fact
  that drifts.* `config show <cam>` is the authority, not this paragraph.
- **The recorder is RUNNING**, armed on all fourteen cameras, **and both it and the web app now
  run from `C:\Program Files\OpenTrueView` rather than out of the repository's `bin\Debug`** - moved
  2026-08-22 at the site's instruction, because a recorder running out of build output blocks
  `dotnet build` on the solution. **The install is read-only to the account OpenTrueView runs as**,
  which is the point of it being there; deploying to it needs an elevated console. See "Where it
  is installed".
  **The build installed there since 2026-08-23 08:39 is the one with live tunables in it**, so the
  threshold, the detection zone and the retention clocks are adjustable on this site's own
  recorder without stopping it - and `cam-17`'s object tier went into force with the same restart.
  The previous install is kept beside it at `C:\Program Files\OpenTrueView.previous`, which is the
  way back and is safe to delete once nobody wants one.
  **It is not the newest build, and six commits now separate them.** Later the same day came the
  clip timings, the segment length, the trigger filter, a fix to a free-space floor that was
  reading a stale value, `aiMode` becoming live per camera, and the storage-rate correction - all
  committed, none of it running. `git log` against the install is the honest check; the heartbeat
  cannot tell the first four apart from the installed one, because `LiveTunables` is true of both.
  **`aiMode` is the exception and it is a useful one**: the installed heartbeat has no
  `CanClassify` field, so both surfaces correctly answer that key with "restart it" on this site
  until a deploy - the older-recorder rule doing its job on the newest key.
- **It comes back after a reboot, with nobody logged in - and this host was rebooted on
  2026-08-22 to prove it.** The **boot** entry is installed at the site's instruction: a scheduled
  task with a start-up trigger, principal `SYSTEM`, running
  `C:\Program Files\OpenTrueView\OpenTrueView.Probe.exe run`. Next-step 8 is closed, on measurement rather
  than on argument - see "The reboot".
  **The camera passwords were re-scoped to `dpapi-machine` to make it possible**, which is a real
  widening - they now open for anything running on this host - and it is the trade the site chose
  knowingly. `config passwd all --rescope user --apply` reverses it, and would silently break the
  boot entry, which `autostart` would then say.
- **The web app comes back too**, as of 2026-08-22 - a second start-up task, also SYSTEM. It
  needed `users.json` and `web-cert.pfx` re-hardened to include SYSTEM first, because they were
  owner-plus-Administrators and **SYSTEM is neither**; without that the app starts, finds no
  accounts it can read, and offers to create a first administrator on a site that already has
  one. `autostart --grant-system` is that, and it is a separate command rather than a step inside
  the install.
- **`autostart` cannot read the web entry from an ordinary console**, and says so rather than
  guessing. A task created from an elevated prompt gets a descriptor a standard token cannot
  query, so `schtasks /query` answers *Access is denied* - which is **not** the same as absent.
  Run `autostart` elevated to see both. See "Denied is not absent".
- **Start it detached or it dies with whatever started it.** Re-confirmed the hard way on
  2026-08-22: a recorder spawned by PowerShell's `Start-Process` shut itself down cleanly when
  that console went. The three ways that survive are the green light in the menu bar,
  `/machine.html`, and `schtasks /run "OpenTrueView recorder"` - the last being how the running one
  was started, which is also the honest end-to-end test of the autostart entry.
- **The site has an administrator now**, created 2026-08-21 at 16:02 through the first-run form.
  This file said for weeks that no accounts existed and that the first one was the site's to
  choose; it was chosen. `users` lists it.
- **The fleet is named. All fourteen**, finished by the site on the evening of 2026-08-21 through
  the settings page - this file has said since the survey that it is unavoidable human work that
  nothing can import, and it is now done:

  ```
  cam-17 OFFICE 1      cam-24 DRIVE ENTRY   cam-30 BACK OFFICE    cam-25 SIDE PARKING
  cam-21 PARKING 1     cam-26 FRONT ENTRY   cam-45 DATA ROOM      cam-31 GARAGE BAY 2
  cam-22 GARAGE 2      cam-27 OFFICE 2      cam-20 GARAGE DOOR 1  cam-32 GARAGE BAY 1
  cam-23 PARKING 2     cam-29 BACK ENTRY
  ```

  **Use these names when talking to the site about a camera**, not `cam-29` and certainly not the
  ONVIF model string - four cameras shared one of those, which is the whole reason this mattered.
  The ids are still what the CLI and the footage tree use.
- **The running order was changed by the site too**, on the settings page: the four Reolinks are
  now last, positions 11-14. The wall, the archive, the review picker, the health page and
  `config list` all follow it, because they all read the one list.
- **Audio is off on all fourteen cameras**, which is where it stays until somebody decides
  otherwise per camera.
- **`V:\OpenTrueView` held 99 GB at 1,619 clips** when counted mid-session, and **1,966 clips by the
  end** - 347 of them recorded by the site's own evening run, which is the first footage this
  archive has taken with detection zones in force. That count corrected a "93 GB across 3,651
  clips" which was already stale when written, because it counted every file as a clip.
  **Eleven clips have no sidecar**: the seven from the 11:03 migration kill this file already
  recorded, plus four from 2026-08-19 that the earlier count missed. They play, and have lost
  their trigger position.
- **Nothing this session's *testing* wrote into `V:`.** Every verification ran against a scratch
  config with its own footage root; the 347 new clips are the site's own recorder, started from
  its own interface. The
  same rule as the two sessions before it, and worth keeping: that archive is real footage of a
  real property.

**Twenty-eight commits that session. The backlog is empty of code.** Audio was the last item on
it; **detection zones came after it, from a question rather than the list**, and they are the
first thing here that acts on *where* something changed rather than how much. The last four
commits are chrome rather than recorder - the site started using the pages in earnest and said
what was wrong with them. What remains below is a decision the site owns, a job for somebody at
the property, one long measurement, and the object tier - which was built on 2026-08-22 and now
wants a model rather than code.

### And the session after that built the last item on the list: OpenTrueView can use AI, and ships none

**Five commits, 2026-08-22, and the next-step list now holds nothing that is code.** Item 5 - the
ONNX tier, outstanding since the fleet survey - is built. Read "The object tier: OpenTrueView ships no
AI, and can use one" for the whole of it; the four things a fresh session most needs are:

- **Neither the model nor the inference runtime ships**, and that is the site's own instruction
  rather than an omission: *separate from OpenTrueView, optional, not bundled*. The detector is a
  **subprocess with a line protocol**, exactly the arrangement FFmpeg has, which is also what keeps
  the zero-NuGet line - `Microsoft.ML.OnnxRuntime` would have been the first dependency and a
  hundred megabytes of inference binaries in every install that never uses one.
- **Three modes per camera, off by default.** `observe` runs the detector and changes no decision,
  writing what it saw into every clip's sidecar; `gate` lets motion cut a clip only when it
  recognised something wanted. Observe-before-gate is `TriggerAudit`'s rule one layer up, and
  nothing is ever promoted automatically - the audit promotes because the failure it corrects is
  *recording nothing*, and a gate fails the other way.
- **The gate opens when in doubt, and this is measured rather than argued.** A detector that has
  crashed, has not answered yet, or was never set up suppresses nothing. Verified by pointing a
  gated camera at a detector that could not start: it recorded, said why at the moment, and said
  it again in the summary.
- **A real model is installed and has been run** — Python 3.12.10, onnxruntime 1.19.2 and
  `yolox_nano.onnx` at `C:\CamWatch-AI`, configured on the **live** config with **no camera
  switched on**, so nothing about what this property records has changed. It cost **15% of one
  core and 78 MB per camera**, about 19x the pixel differencer, and it found that OpenTrueView was
  sending frames in the wrong shape — the stretch to a square model input was worth up to **2.8x**
  of a detection on the marginal scenes. Read "And then a real model was installed and run".

**540 self-test checks**, up from 508, including the one property a parser test cannot reach:
**N frames in is N answers out over a real pipe**, driven against `config ai --stub`, a detector
that detects nothing. There is no Python here and deliberately never has to be, so the honest way
to test the protocol end to end is to be the other end.

**Nothing on the live installation was touched.** `opentrueview.json` is untouched since 08:12, no
clip in `V:` carries a subject field, and the site's own recorder ran all fourteen cameras
throughout - the same rule as the four sessions before it.

Three faults of my own, each written up where it bit: a failure path that snapshotted the
detector's stderr **before** draining it, throwing away the one line that says why it died; a
select on the camera card that rendered, styled and wired itself and was **silently never sent**,
because that POST body is an explicit list rather than a sweep; and a handshake reading
"1 classes". The second is the shape this file keeps recording, and it was found the same way as
all of them - by saving a card and reading the config back, rather than by watching a page that
reported success either way.

### And the session after that closed item 8 for real: this site now survives a power cut

**Five commits, and the last of them is a reboot rather than a feature.** The recorder and the web
app both start at boot as SYSTEM, and that was verified by restarting the machine and watching
them come back 80 seconds before anybody logged in. Read "Coming back after a reboot" for the
whole arc; the four things a fresh session most needs are:

- **The install is `C:\Program Files\OpenTrueView`**, not the repository's `bin\Debug`. That move was
  forced by a build failure that was never a compile error - the running recorder held
  `OpenTrueView.Probe.dll` open in the output directory MSBuild was writing to. **Deploying now needs
  an elevated console and both processes stopped**, and the second of those is not a bug: you
  cannot overwrite a running program.
- **The camera passwords are `dpapi-machine` now** - ten of them; the four Reolinks came out
  `plain` because their password is genuinely empty and had been wrapped in a DPAPI blob around
  nothing. That is the trade the boot entry cost, and `config passwd all --rescope user --apply`
  reverses it without anybody retyping a password.
- **`autostart` reports `CANNOT TELL` for the web entry from an ordinary console.** That is
  correct, not broken: a task created elevated has a descriptor a standard token cannot query.
  Run it elevated. **Do not read a refused query as an absent task** - doing so once reported a
  working boot entry as *"after a reboot: NO"*.
- **Start a recorder detached or it dies with the console.** PowerShell's `Start-Process` gives
  one that shuts down *cleanly* when that window goes, so it reads as a deliberate stop.

Three of my own instruments were wrong this session and each is written up where it bit: a build
checked with a grep for `error` hid five warnings on a project whose bar is zero;
`Get-Process().Path` is not an ownership test; and a message that explained an error it had not
read explained the wrong one.

### And the session after that took item 8 off the list, and found why it could not just be done

**One feature, `autostart`, and it is the last item on the next-step list that was code.** The
recorder can now be made to come back after a restart - and on this fleet the tool **refuses to do
it the obvious way**, for a reason nobody had written down anywhere:

*(Written before the site chose. It has since taken the boot entry and the passwords have moved
to machine scope — see "Ten moved, not fourteen". The reasoning below is why that was a decision
rather than a default, and it is still the reason the refusal exists for the next site.)*

**A start-up scheduled task runs as SYSTEM, and all fourteen of this site's camera passwords were
`dpapi-user`.** SYSTEM does not have that key. So the task would be created, would run at every
boot, and the recorder would skip all fourteen cameras and exit into a scheduled task's standard
error - **writing no heartbeat, leaving the light in the menu bar exactly as grey as it is
now.** Measured against a scratch config: fourteen skips, *"Nothing left to record"*, exit 1.

That is the quietest failure this project has met, because there is no wrong-looking state at
all - the site looks identical whether the install worked or was never done. Hence a refusal, and
hence two ways forward that are **the site's to choose**, not a build's: move fourteen secrets to
a scope any process on this host can read, or settle for an entry that fires at log on. Neither is
installed. See "Coming back after a reboot", and next-step 8, which is now a decision rather than
a build.

Four smaller things came out of it, and three are about not believing what you are told: Task
Scheduler **stops a task after three days by default** and **stops it when a UPS takes over**;
a task read back reports its principal as a SID while the trigger beside it keeps the name; and
`CryptUnprotectData` **ignores the scope flag**, which invalidated the first attempt at measuring
any of this. The fourth is mine - the settings page's backtick trap caught me in the same file one
session after it was written up.

### The session after that: five questions, and every one of them found something

**Six commits, all of them from the site asking about the running system rather than from the
backlog.** Nothing here was a feature somebody planned. Read it as evidence for a habit: the
questions a person asks after *looking* at a page find faults that reading the code does not.

| The question | What it found |
|---|---|
| "why are there two *What has been done to this site* cards?" | the log dialog **was never hidden** - `#logdlg` set `display` on the element itself, which beats the browser's `dialog:not([open])`, so the whole card sat at the foot of the page |
| "if this is installed on a different computer does the CPU text change?" | the numbers always did; **two sentences beside them did not**, one quoting this host's affinity mask as a hex literal |
| the same sweep, widened | this property's **camera counts, subnet and Blue Iris** written into pages that ship - all of it a confident falsehood on the next install |
| the same sweep again, counting bytes | **nine characters of the perl encoding bug still live on the wall page**, two days after this file recorded the repair as finished |
| "should settings like this have a return back to default?" | **the built-in settings were written down four times and two of them disagreed** |
| "does the Record button change colour?" | `machine.html` uses `class="save"` and `class="ghost"` and **defines neither** - three buttons had been rendering as raw browser defaults |

**The defaults one is the one to read.** A new config was seeded with a 30 second post-roll while
the fallback for an absent field said 10 - the same setting with two answers, differing by 20
seconds of 4K on the end of every clip, on the lever the soak measured at about a seventh of the
clip tier. Neither copy was wrong *where it was read*, which is why nothing caught it for months
and why reading the code would not have either. It surfaced only because a "back to defaults"
button is a question with exactly one answer. `RecordingDefaults` is now the only place those
numbers exist, and **the self-test asks both tables at once** - re-introducing the drift on
purpose makes it fail. The rule worth carrying: *a default written down twice is a default that
will eventually disagree with itself, invisibly, because each copy is right where it is read.*

**What was built from it:** `config reset <camera|defaults|storage>` and three buttons - *Back to
built-in* on the site defaults and the retention policy, *Back to site defaults (N overrides)* on
every camera card. They fill the form and leave Save to write it, so the cost is on screen first;
a camera's reset **empties** its overrides rather than typing the site's numbers in, because those
are different futures; and retention says what it would delete in days of footage, since lowering
a clock is not a policy that starts today - the next sweep deletes what is already older. Four
things deliberately have no reset at all, each for a different reason: audio, detection zones,
trigger topics and the footage root. See "Somewhere to get back to".

**And it changed the live config, once.** The tri-state select built for it revealed that **ten of
fourteen cameras had the substream setting *pinned*** by a tick-box that could not say "inherit" -
identical in effect to the site default, and a silent block on ever changing it fleet-wide. Cleared
at the site's instruction with ten targeted `config set <cam> continuous -`, **not** `config reset`,
which would have taken `motionMode pixel` off the five cameras that depend on it. Ten removed lines
in the diff and nothing added; `config list` byte-identical either side; the recorder left running,
because the effective value did not move and restarting an NVR for a no-op is the more expensive
mistake.

**Nothing else on the live installation was touched**, and no footage was written into `V:` by any
of it - every page was driven against a scratch config with a throwaway administrator, the same
rule as the three sessions before.

### And the second half of the day was the site using it

Worth reading as its own thing, because it is the first session where the feedback came from
somebody looking at the running system rather than from the backlog:

- **The recorder is a light in the menu bar now** - green running, grey stopped, amber for a
  heartbeat that went stale, which means it died rather than stopped. Readable by a viewer,
  clickable by an admin. No red anywhere in it, deliberately.
- **The log moved off the navigation** onto a settings card that opens it over the page.
- **`data-info` icons** put an explanation one click away instead of a paragraph on the page,
  and the long prose moved behind them.
- **Filesystem paths came off the pages**, in particular the account store off the sign-in page,
  which was being shown to anyone who could load it.
- **The CPU figure took four goes** and the last one was the site's own wording. See "The CPU
  number was right and did not mean what it looked like" - it is a short read and it is the
  clearest example in this file of a number being correct and useless.

### The four commits before those, which a fresh session should read as one thing

They started with "why do `cam-20` and `cam-25` trigger every few seconds", and every one of them
came from measuring rather than reasoning:

1. **The cause is spatial, and no threshold could have fixed it.** `cam-25` is a palm a few metres
   from the lens; `cam-20` is a public road beyond the fence. The palm outscores a person by
   several times, so the two cannot be separated by how much changed - only by where.
2. **So detection zones exist**, with `motion --map` to aim them and an editor on the settings
   page to draw them. Both cameras now have one on the live config.
3. **Pixel detection had been running at 0.64 fps while saying 4** - for its whole life, worst on
   the four cameras that depend on it most. Found by counting the frames a new report was built
   on. This is the one to read first if you touch detection.
4. **The map itself will point at the wrong thing** if you ask it while a car is crossing and the
   tree is still. Fixed by measuring how much of the *time* each part of the picture changes, not
   just how many pixels it contributes.

**The thread running through all four is the same one this file keeps recording: a number that is
correct and does not mean what it is being used to mean.** Frames written that never decoded,
decoders timed without counting their output, a clock check about the wrong clock, and now a
detector's own score - right about magnitude, silent about place, and silent about duration.

### Read this if you touch pixel detection: it was running at a sixth of its stated rate

Found 2026-08-21 while building the zone map, and it is a fleet-wide defect that had been there
since the detector was written. The detector feeds FFmpeg a raw elementary stream, which carries
no timestamps, so FFmpeg stamped it at its own default of **25 fps** while the cameras send 4 to
20 - and the `fps=4` filter then kept 4 frames of every 25. Measured on `cam-25`'s substream fed
exactly as the detector feeds it: **119 frames in, 19 out.**

So live detection ran at **0.64 fps**, sampling a subject once every 1.6 seconds, while every log
line said `4 fps`. **`motion --file` was always correct** - a file has real timestamps - which is
why nothing looked wrong: the instrument everybody tuned with was the one that worked.

**It was worst exactly where it mattered most.** The severity tracks the camera's own frame rate,
so a 20 fps camera came out near 3.2 fps by accident and looked fine, while the 4 fps cameras got
a sixth of the intended rate - and the 4 fps cameras are the four Reolinks, pinned to
`motionMode pixel` precisely because they report no motion of their own.

Fixed by using the `fps` filter for file input only and decimating live frames on arrival time
after decoding, which is the only place it can be done - dropping encoded frames corrupts
everything after them until the next IDR. Now 3.2 fps on a 4 fps camera and 3.9 on a 20 fps one.
**Whether the 0.25% threshold still wants what it wanted at a sixth of the sample rate is an open
question for the overnight run.** See "Detection zones".

### Linux is done, and it is the thing a fresh session most needs to know

**Asked for on 2026-08-21, built the same day, and it now runs and records there.** WSL was
installed at the site's request, this host was rebooted for it, and **Ubuntu 26.04 came up mirrored
onto the camera VLAN** — the VM's `eth0` is `192.168.20.19/24` rather than a NAT address, which is
the difference between answering the question and answering something next to it. OpenTrueView lives at
`/opt/opentrueview` inside it, on ext4.

| | |
|---|---|
| Self-test | **759 of 759** (465 of 465 on both platforms as of the Linux run) |
| `config check` | passes against the four Reolinks from the VM — ONVIF on port 8000, SDP codec on the wire |
| Recording | 7 minutes as the `opentrueview` service user: rotation exact, pre-roll 10.7s, every file decoding |
| `OpenTrueView.Web` | serves from an arbitrary working directory, and refuses correctly off loopback |

**The first self-test run there failed nine checks, from three real defects.** The sharpest by a
distance: `WebCertificate` read its own subject alternative names off `X509Extension.Format()`,
which the two platforms format completely differently — so on Linux every name matched nothing and
the certificate, **and its fingerprint**, was remade on every start-up. That is the failure this
file already records being found and fixed once on Windows from an entirely different cause, and
the one it says must never happen. The other two would have written every camera's clock wrong: one
sends `STD8DST` instead of `PST8PDT`, the other drops the DST rule outright so the fleet holds
standard time all year. All three are in **"What running it found"**.

**Two things about Linux remain and neither is a question about the code.** The **systemd units
have never been loaded by systemd** — WSL does not run them, so they are reviewed rather than
tested, and the `EnvironmentFile` path for camera passwords is unexercised with them. And the
recording run covered the four cameras whose password is *empty*; the other ten hold DPAPI blobs
this VM cannot read by design, so exercising them means the `env` encoding end to end. Both belong
with next-step 3's overnight run rather than being done twice.

**The other code items were recording audio and the ONNX tier, and both are now built** - audio on
2026-08-21, the object tier on 2026-08-22. Everything else on the list belongs to the site or is a
measurement.

**2026-08-21 found three fleet facts nothing had reported before**, all from `triggers` and
`config check` rather than from new hardware:

- **Twelve of fourteen cameras have a burnt-in clock an hour behind** their own correct UTC. Only
  `cam-17` and `cam-31` read right. The review page and the clip player now say so against the
  footage itself.
- **More than half this archive was cut by OpenTrueView's own detector, not by the cameras** — 859
  clips of 1,523. That is the trigger audit's promotion, measured for the first time.
- **`cam-45` is recording its main stream continuously** — 7.5 clips an hour at a mean of eight
  minutes each, which is sixty minutes of footage per hour. It never showed in the storage split
  because its clips are only 18 MB. Same mechanism as `cam-25`, and the same decision.

**Hardware decoding is closed by being disproved, which is the third item to go that way** after
the WebRTC relay and the MariaDB clip index. On this host **software decoding beats all four
hardware methods that work**, and **five of the nine FFmpeg reports win a naive benchmark by
producing no picture at all** — including `vaapi`, which is the Linux API and cannot connect to
anything on Windows, and `amf`, a runtime for a graphics card this host does not have. What was
built is the measurement — `machine --decode` — so a different site can get a different answer
honestly. See "Decoding for review, measured".

**Read the next-step list before anything else — it is short now, and most of what is on it
belongs to the site rather than to a build.** The rest were findings, and two of them are faults
the soak set up and the day that followed walked into:

- **`cam-17`'s parameter sets were growing without bound** — 6,600 copies of the same SPS by the
  end of the soak, and files FFmpeg could not join. Found by exporting from it. Fixed.
- **Three of the four Reolinks had stopped their own RTP clocks** — producing footage that held
  every frame and no timing at all, which the recorder wrote and reported as success. Found while
  verifying the first fix. Handled, and the recorder now says so loudly.

**Read those two before writing any recorder code.** Both are the same shape and it is the shape
this project keeps meeting: *a number nothing checked*. The frame counts were right, the byte
counts were right, the logs said the run was healthy, and the footage was unusable.

**Three things need a person rather than a build**, and none of them is code:

- `.20`, `.31` and `.32` want **power-cycling** — their RTP clocks have stopped. The repair makes
  their footage playable, not their clocks correct. `stream cam-20 20` says in twenty seconds
  whether a power cycle took.
- **The storage policy is a decision**, and it now has measured numbers on both sides.
- **`cam-25` is a quarter of this site's storage** and one `config set` away from not being.

**The git log is the other half of this document.** Each commit message explains why a change was
made and what it cost to find out, at the same length as the sections below — `git log` is worth
reading before starting. The night of 2026-08-19/20 is thirteen commits and most of them are
findings rather than features: read them in order and the soak tells its own story. The
twenty-six after it are the day that followed.

**Two projects, under git on `master`, local only with no remote.** `OpenTrueView.Probe` is the
recorder and its CLI (**80 files, ~35,450 lines** — counted 2026-08-24; the "72 files, ~29,500"
that stood here was a day stale, and the "60 files, ~21,900" before it two sessions stale, which
is what this line always is). `OpenTrueView.Web` is **11 files, eight pages, five shared
scripts and one stylesheet, ~13,210 lines** - `theme.css` being the first `.css` this site has
ever had, extracted 2026-08-23, and `theme.js` the bootstrap that applies a chosen theme before
the page paints. Plus [`deploy/systemd/`](deploy/systemd/README.md), four unit files and
an install guide, and [`deploy/onnx/`](deploy/onnx/README.md), a reference detector and its guide —
**neither of which has ever been executed here**, for the same reason in both cases. And
[`deploy/migrate-to-opentrueview.ps1`](deploy/migrate-to-opentrueview.ps1), which moves an
installed CamWatch site onto the new name — **run against this host on 2026-08-22 and kept**, both
because another install would face the same move and because it documents the ordering. Unlike the
other two directories under `deploy/`, this one has actually been executed. And
[`deploy/deploy-build.ps1`](deploy/deploy-build.ps1), written 2026-08-23, which is the ordinary
version of the same thing: replace the installed build with a staged one, keeping the old install
beside it. **Run against this host the same day and it cost six seconds of not recording.**

And [`deploy/install.ps1`](deploy/install.ps1) and
[`deploy/uninstall.ps1`](deploy/uninstall.ps1), written 2026-08-23, which are the other two
members of that family - a first install, and taking one off again. **Both have been run against
this machine and both correctly refuse to do anything to it**, which is the honest state: the
installer refuses over a running recorder and points at `deploy-build.ps1`, and the uninstaller is
a dry run unless asked. What is exercised and what is not is set out under "An installer and an
uninstaller" - the short version is that the create-a-config branch is dry run only here, because
this host has a site.

So **all four PowerShell scripts under `deploy/` have now been executed here, and neither of the
two directories has.**
**Zero NuGet dependencies**, and worth keeping that way — the
authentication, export, HTTPS, the whole Linux port and now the object tier all held that line,
using `Rfc2898DeriveBytes`, ASP.NET's own cookie scheme, `CertificateRequest`,
`X509SubjectAlternativeNameExtension`, `File.SetUnixFileMode`, DPAPI by P/Invoke and FFmpeg as a
subprocess.

**`.gitattributes` pins the deploy files to LF**, in the working copy as well as the repository:
this machine has `core.autocrlf` on, and systemd does not tolerate a unit file with carriage
returns — `ExecStart=` gets a path ending in `\r` and the failure names a binary that reads
correctly on screen.

**Working and verified against the live fleet:**

| | State |
|---|---|
| 14 cameras configured | `C:\ProgramData\OpenTrueView\opentrueview.json` — **the real installation, as of 2026-08-21** |
| Motion clips off the main stream | pre-roll / post-roll / merge, verified reaching ~11s before the trigger |
| Substream | **watched for motion and not kept** — segments still work, and are off by default |
| **Audio on the clips** | **pcm_mulaw, pcm_alaw and aac all verified against real cameras — off on every camera until opted in** |
| **Is it recording** | **REC / watching / NOT DETECTING / not recording, on the wall and health, from the footage tree and a heartbeat** |
| **and on every page** | **a green light in the menu bar, amber if the recorder died or has cameras that cannot detect - and the on/off switch for an admin** |
| **Starting and stopping it** | **the light in the menu bar, or a panel on `/machine.html`; the stop closes open clips before it goes** |
| **Bringing it back after a reboot** | **done and in force, both processes - start-up tasks running as SYSTEM, measured arming all fourteen cameras and serving the pages with nobody logged in** |
| Pixel motion detection | verified producing real clips on `.20` and `.25` |
| **Detection zones** | **parts of a picture left alone, drawn on the settings page - `motion --map` says where to put one** |
| **Recognising what moved** | **an object detector as a subprocess, per camera, off by default - OpenTrueView ships no model and no runtime. `detect <camera>` watches it live with the scores it is filtering out, and every clip records what it saw** |
| **How fast it looks** | **4 fps, as it always said. It had been 0.64 - see "Detection zones"** |
| Trigger audit | `auto` measures whether a camera's own detector works instead of assuming it |
| Two-clock retention | clips 30 days, continuous 14 days, verified |
| Live wall | `dotnet run --project OpenTrueView.Web` → http://127.0.0.1:5087 |
| **Live video on the wall** | **14 of 14 cameras, H.264 and H.265 alike, MSE over WebSocket - 9.1% of one core for the lot** |
| **Hearing a camera** | **a listen toggle on the expanded view - and in a browser that means the four AAC cameras only, because no browser decodes G.711. Off per camera. The tile yields its session so the wall still costs one per camera** |
| **Talking through one** | **hold-to-talk on the expanded view, operator only, off per camera, half-duplex. Its microphone capture has never been driven - this host has none** |
| Clip archive | `/clips.html` and `clips` on the CLI; index beside the footage, thumbnails at the trigger |
| **Finding a clip** | **time-of-day filter that wraps midnight, a picture per camera to filter by, and in/out marks to export a piece rather than the whole thing** |
| **Reviewing footage** | **`/review.html`: a day timeline over both tiers, slow motion and slow reverse, frame stepping, a time-of-day clock — and it works on all 14 cameras** |
| Health | `/health.html` and `config check --wire`; **14 of 14 healthy** |
| **Clocks** | **14 of 14 within six seconds**, from three cameras 3,130-7,748 days out - `config time` |
| **Legal hold** | **`hold <clip>` - retention will not delete it, by age or under space pressure** |
| **Export** | **`export` and an Export button: one MP4 with its provenance written into it, and it refuses to close a gap up quietly** |
| Settings | **seven tabs** - storage, recording, cameras, accounts, starting up, the detector, history - carrying retention, per-camera recording, motion mode, passwords, add/remove, encoder controls, trigger topics, **the three sound switches with a button that asks the camera what it can do**, and the **measured** GB/day beside the predicted one. The hash names the tab, so `/settings.html#accounts` is a link |
| **Getting back to the defaults** | **`config reset` and a button on each panel - one table of built-in settings, and retention says what putting it back would delete** |
| **Soaked** | **12 hours, whole fleet, 2026-08-19/20: clean shutdown, nothing leaked, 1,523 clips and 2,004 segments, 88.6 GB** |
| **Retention proven** | **`retention --drill`: 45 days of backdated folders swept day by day - both clocks and the space pass, at this fleet's own measured rate and with only the tiers it actually writes** |
| **Who can sign in** | **viewer / operator / admin — cookie authentication, no new dependency, `users` on the CLI and an accounts panel on the settings page** |
| **HTTPS** | **`--urls https://...` and the certificate makes itself — fingerprint verified against the live socket, and plain HTTP off loopback is now refused** |
| **What was done, and by whom** | **`log` and `/log.html` — sign-ins, holds, exports, and every change to the site; a run of refused sign-ins is called out rather than left to be spotted** |
| **What the host is doing** | **`machine` and `/machine.html` — CPU, memory, handles, threads, ffmpeg and RTSP sessions per camera, sampled every 10s and kept for an hour** |
| **The running order** | **`config order`, arrows on the settings page, and drag-to-reorder on the wall itself — one list, and the wall, archive, review picker, health page and CLI all follow it** |
| **Where the storage goes** | **per camera on `config check` and the settings page — which found that `cam-25` alone is 24.6% of it** |
| **Zooming a picture** | **wheel over the wall's expanded view or the review picture — and past 2x it pulls the main stream, because magnifying a 352x240 substream reveals nothing** |
| **Which camera is which** | **14 of 14 MAC addresses read and stored — the four Reolinks share an OUI, and `.29`/`.30` differ in one byte** |
| **The clock on the picture** | **`config time --history` and a line under the review clock — 12 of 14 cameras have an overlay an hour behind their own correct UTC, and the page now says so against the footage** |
| **Tuning without a restart** | **the motion threshold, the detection zone, all three retention clocks, all three clip timings, the substream segment length, a camera's trigger topics and object classes, and — per camera, where its substream is already open — the object detector's mode all change under a running recorder. From `config set` *and* from the settings page, which say which keys were picked up, which still want a restart, *when* a picked-up one lands, and *why* a key that is live elsewhere is not live on this camera — all of it off the one table. Everything else needs a restart and says so honestly; see item 0** |
| Self-test | **978 checks, all passing** — `dotnet run -- selftest` |

Everything the CLI can do about a camera, the pages now do through the **same code** —
`CameraProvision`, `CameraHealth`, `CameraTuner`. That is deliberate: a second implementation
would drift, and the one in the UI would be the one people believed.

**Fleet state right now:**

- **Updated 2026-08-21: `V:\OpenTrueView` now holds 93 GB across 3,651 clips**, after two short
  recorder runs on the new motion-first model added a day folder and the substream stopped being
  written at all. **Seven clips have no sidecar**, from a hard kill during the config migration -
  they play and have lost their trigger position. The paragraph below is the soak-era description
  and its ratios no longer hold, because the continuous tier is no longer part of the bill.
- Footage root is `V:\OpenTrueView`. It held **95.2 GB across 5,134 files** spanning two day folders,
  almost all of it from the twelve-hour soak — real recordings of a real property, and the raw
  material for tuning anything about detection. Clip sidecars (`*.mp4.json`) and thumbnails
  (`*.mp4.jpg`) sit beside their clips, so deleting a day folder takes all three. The file count
  is up ~1,570 on the soak's own 3,563 purely because thumbnails are rendered on first view and
  kept — a day of browsing the archive is what that looks like. Nothing has expired yet: the
  oldest is one day old against a 30-day policy.
- **`cam-25` is 24.6% of that**, on half the clips of the cameras below it — see next-step 2. It
  is the largest single lever on this site's storage and it is our own detector, not the camera's.
- ~~**No accounts exist yet.**~~ **One does, created by the site 2026-08-21 at 16:02** through the
  first-run form: `admin`, an administrator, in `C:\ProgramData\OpenTrueView\users.json`. The two
  bullets that stood here for weeks - that the account store did not exist, and that this was the
  one thing standing between the site and its own interface - are both closed. The web app will
  now start off loopback if somebody asks it to.
- **That account has been in real use all day, and `users` says it has never been used.** The
  event log is the truth: `admin` started and stopped the recorder six times between 16:06 and
  20:48. `users` prints *never used* because **`LastSignIn` is only written by the sign-in path**,
  and the first-run setup form signs its new administrator in directly - so an account created
  that way and kept alive by a sliding eight-hour cookie never touches the code that records it.
  A one-line fix in `Sessions.cs`, and worth doing: it is the same shape as everything else in
  this file, a column that is correct about what it measures ("last used the sign-in form") and
  wrong about the question anybody reads it for ("has this account ever been used"). **Read the
  event log, not that column**, until it is fixed.
- **`C:\ProgramData\OpenTrueView\web-cert.pfx` exists** — made 2026-08-20 while verifying HTTPS, and
  the right artefact to have. `cert` prints its fingerprint. **`events.jsonl` holds a handful of
  entries** — the `web-started` from that verification, and the account creation.
- **`clocks.jsonl` and `decode.json` were both created 2026-08-21**, and both are measurements of
  this host rather than settings anybody chose. The first holds one reading per camera and grows
  as the health page is used; the second says `software` and is what review decodes with. Neither
  changes any behaviour that was not already the default — see "Camera time on the footage" and
  "Decoding for review, measured".
- **`opentrueview.json` was rewritten once on 2026-08-20**, by `config rescan all`, and the only
  change is that every camera gained a `mac`. No profile, tuning or password moved — `rescan`
  reported *0 cameras changed* — and that is the one deliberate edit made to the live config all
  day. Everything else this day verified ran against a scratch copy. **Nothing on 2026-08-21
  touched it either**: every Linux verification ran against a scratch copy inside WSL, and the
  Windows comparison recording wrote to a scratch root. `V:\OpenTrueView` is untouched by all of it.
- **This host has been rebooted twice**: 2026-08-21 to bring up `VirtualMachinePlatform` for WSL,
  and **2026-08-22 to prove the start-up entries fire** - see "The reboot". **Blue Iris restarts
  itself** both times, its service being `Automatic`, and it is down for the boot window along
  with everything else. Nothing of OpenTrueView's was running for the first one; for the second, both
  processes came back by themselves 80 seconds before anybody logged in.
- **Post-roll is 10s as of 2026-08-20**, down from 30, which puts the shortest possible clip at
  40s (pre 10 + post 10 + merge 20). That is the first of several levers against the measured
  189 GB/day; the next run's `measured` panel will say what it bought.
- **8 of 14 cameras are at a 1.0s keyframe interval.** Six refused: the four Reolinks and
  `.45` silently ignored the write, `.27` clamped to ~1.3s. Those six need their own web UI.
- **Five cameras are pinned to `motionMode pixel`: the four Reolinks and `.45`.** The other nine
  are `auto`, which audits each camera's own detector against pixel detection rather than
  trusting it. `.45` was added on 2026-08-19 because the audit caught it during the soak — see
  "The soak test"; it advertises a motion topic and has never been observed to fire one, which
  is the same fault as the Reolinks and the same shape as its encoder accepting settings it
  never applies.
- **Three of the four Reolinks have stopped their own RTP clocks** — `.20`, `.31`, `.32`, measured
  0 ticks over 21.79s while frames arrive at a perfect 4 fps. `.25` is the one still running.
  The recorder supplies a clock for them and warns, so the footage is usable and slightly jittery;
  they want power-cycling. This is a fleet fact, not a code state — check it with
  `stream <camera> 20` before assuming either way.
- **All fourteen cameras now carry a MAC address** in `opentrueview.json`, read 2026-08-20. The four
  Reolinks share the `EC:71:DB` OUI and `.29`/`.30` differ in one byte, which is the first
  machine-readable confirmation of a vendor grouping this file had only ever asserted from model
  strings - four of which are the same string.
- **Blue Iris is still running, deliberately** — it is a development asset, not a conflict.

**Everything on the old next-step list is done**, as of the soak: live video on all fourteen
cameras, the trigger audit, the clip index and archive, the review page, trigger topics on the
settings page, and the soak itself. Three items have now been closed by being disproved rather than
built — the WebRTC relay (browsers here decode HEVC substreams directly), the MariaDB clip index
(the footage tree already is the index), and hardware accelerated decoding (software is the fastest
of nine on this host, and five of the others win a naive benchmark by producing nothing).
The detail for each is in its own section below.

**And there is no longer a technical reason the wall cannot go on the property network.** Both
High backlog items are done, the top Medium one is done, and HTTPS — which was never on the
backlog and turned out to be the last gate — is done. What remains on the list below is a decision
the site owns, a camera setting the site owns, a job for somebody at the property, one long
measurement, **a port to Linux the site has now asked for**, one large feature, and a wish-list.

**The list did not move for two sessions and then item 8 came off it entirely.** Both of the
sessions before that were driven by the site looking at the running pages, and everything they
produced came from a question rather than from this list - which was worth saying plainly rather
than leaving a fresh session to notice. **Item 8 is now closed on both halves**: the code, and the
decision behind it. The recorder starts at boot as SYSTEM and the property is recorded after a
power cut with nobody logged in, which is what that item existed to achieve.

**Item 5, the ONNX tier, was the only large feature outstanding and it was built on
2026-08-22 - so for one day the backlog and the next-step list held nothing at all that was
code.** What is left of it is a model, which is the site's to fetch, and a measurement.

**That lasted until 2026-08-23**, when the site asked for eight more - a phone app, an update path,
tabs on the settings page, a sortable wall, Home Assistant, themes, an installer and an
uninstaller. Seven of the eight are code and one is a decision about how much of it to write; they
are at the top of the backlog, unprioritised. Item 3 is still a night's measurement and is still
the most valuable *measurement* on the list.

**What is actually next, in the order that makes sense. Item 0 is now a decision rather than a
build; items 1, 2 and 6 belong to the site; item 3 is a measurement. Items 4, 7, 8 and 9 are done
and kept struck through so a fresh session does not re-raise them.**

**If you read only three things:**

1. **The site runs `00efc7f`, deployed 2026-08-24 at 12:07, and nothing is undeployed.** Do not
   trust this line either way - count from the binaries, which know:
   `git log --oneline 00efc7f..HEAD`, where `00efc7f` is what `machine` reads off the installed
   `ProductVersion`. **This paragraph's ancestors were wrong three times**, which is the whole
   reason the stamp exists.

   The deploy carried seventeen code commits - the five pre-review features (the object-detector
   panel's restart notice, the audit sweep, the camera-disabled entry, the settings page as seven
   tabs, the sortable wall), the twelfth session's six review fixes, and the thirteenth's six P/M
   commits. **Two of them a person will notice**: the settings page is now seven tabs, and the
   wall has a Rearrange control that writes the fleet order every other page reads. The rest are
   invisible in ordinary use.
2. **This site writes about 96 GB/day per 24h of recording, and 14 days of clips fit the volume
   against a 30-day policy** - item 1. The 469.2 GB/day this file carried until 2026-08-23 was
   wrong by six times: the rate divided by a clock derived from the substream tier, which this site
   stopped keeping on 2026-08-21. Read "The storage rate was measured against a clock that had
   stopped" before acting on any storage number written here before that date.
3. **When this volume fills there is nothing expendable to shed, and that is new information.**
   The drill had been modelling a substream tier for every camera every day whatever the config
   said - the tier the space pass sacrifices first - so it reported a squeeze costing a safety net.
   This fleet keeps none, so the sweep deletes a day folder of motion clips instead. **Clip
   retention was therefore set to 14 days at 16:10**, which deletes nothing today and makes the
   written policy one the disk can honour. **Retiring Blue Iris is the open half** and would make
   the original 30 days fit outright.

The state of the site in one block, as of the end of 2026-08-24 - **deployed at 12:07 at the
site's instruction, so the site runs everything this repository holds**:

```
  install     C:\Program Files\OpenTrueView, deployed 2026-08-27 08:50, commit ed32c96
              READ OFF THE BINARIES, never off this file - the SDK stamps it into
              ProductVersion and `machine` prints it. THIS LINE HAS BEEN WRONG BEFORE,
              and it was wrong again the same week: this file spent a day saying a deploy
              had been cancelled when it had gone in. Ask the binaries
  recorder    pid 7944, started 2026-08-27 08:50:50, LiveTunables true
              14 armed, 14 detecting, and it reports its own build as ed32c96, not dirty
  SWITCHED ON cam-17 OFFICE 1 - record, listen AND talk, by the site on 2026-08-26.
              cam-27 OFFICE 2 - record and listen. Everything else off.
              AND TALKBACK HAS BEEN USED: nine sessions through OFFICE 1 on
              2026-08-26, from the phone token. Sound has come out of a camera
              on this property
  EXPOSED     YES, since 2026-08-25 ~12:45, at the site's instruction, for phone-app
              testing. The web boot entry now runs
                --urls "http://127.0.0.1:5087" --api-urls "https://0.0.0.0:5444"
              so 0.0.0.0:5444 serves the TOKEN-CHECKED API ONLY - no page, no sign-in
              form, no cookie, an empty 401 for anything without a valid token
              (measured: /api/clips, /settings.html and /login.html all 401, 0 bytes).
              A Windows firewall rule "OpenTrueView API 5444 (phone app test)" allows
              inbound TCP 5444 on every profile, deliberately NOT scoped to the camera
              subnet, because a forwarded packet arrives with the phone's public
              source address. WHETHER ANYTHING FROM THE INTERNET ACTUALLY ARRIVES is
              the router's forward, which is the site's own and was not done from here
  to undo it  autostart --web --install  (no --urls, which restores the loopback
              default), restart the web task, and remove that firewall rule
  ddns        mpms.aptcams.com -> this site, kept current by the recorder's
              10-minute loop; the credential is Dynu's IP Update Password
              (the account password is refused for updates), stored dpapi-machine
  web app     serving on 127.0.0.1:5087, reading the real account store - and the
              bearer token scheme is live, so `users token add` credentials work now
  policy      clips 14 days, substream 14, free floor 20 GB
  footage     V:\OpenTrueView, oldest 2026-08-19, ~96 GB/day per 24h of recording on the
              weekend and ~140 on a weekday - see "The first weekday, measured"
  rollback    C:\Program Files\OpenTrueView.previous - 4fb7d01, recreated by this deploy
              (the script sets the outgoing install aside every time)
  certificate 6F:9C:96:77:...:59:2E, unchanged by the deploy
  object tier cam-17 on observe; classes person, car, truck, bicycle, motorcycle
              the 'bus' drop of 2026-08-23 20:28 IS IN FORCE NOW - the deploy's restart
              applied it, which is what that panel's notice said a restart would do
  undeployed  NOTHING. Deployed 2026-08-27 at 08:50 at the site's instruction:
              4fb7d01 -> ed32c96, three commits, of which ONE is code - 81cfda6,
              the recorder drawing a clip's thumbnail when it closes, on the
              worker that already indexes it. ~6 seconds of not recording.
              Verified by looking rather than by the script's summary: both
              installed DLLs stamped ed32c96 and not dirty, the recorder
              (pid 7944) reporting the same commit in its own heartbeat at 14/14
              armed and detecting with LiveTunables true, the certificate
              unchanged, 5444 still answering /api/clips, /settings.html and
              /login.html with 401 and zero bytes, 5087 serving login.html at 200
              and 302ing settings.html, and footage growing three minutes after
              the restart. AND THE THING IT WAS FOR, MEASURED: 22 of the 22
              clips that closed in the first seven minutes after the restart
              each drew their own thumbnail, 0.5s after closing, 320x180 mjpeg.
              The 17,897 older clips stay cold on purpose, by design.
              OpenTrueView.previous holds 4fb7d01.
              Before it, deployed 2026-08-27 at 08:17: 3edb980 -> 4fb7d01, the
              listen refusal naming its reason and remedy. ~6s of not recording,
              recorder pid 25560, 978 checks from the installed build.
              Before that, deployed 2026-08-26 at 14:21 at the site's instruction:
              c715784 -> 3edb980, four commits - the controls for sound, which was
              the last thing listed as missing:
                982d905  three audio rows on each camera card, and a button that
                         asks the camera what it can do. Also FIXED a live
                         falsehood: the card rendered an unasked camera as
                         "offers no audio track", which was wrong about ten of
                         the fourteen. And a latent bug shipped in c715784 -
                         listenAudio/talkAudio were reported twice by
                         SettingChanges, so saving one advised a restart for a
                         key the recorder never reads
                b2dcbc4  a listen toggle and a hold-to-talk button on the wall,
                         half-duplex. Also FIXED two live faults it uncovered:
                         a viewer could not expand ANY camera (openZoom threw on
                         the role-removed talk button), and the sound controls
                         appeared for an operator and vanished for an admin
                         (the two /api/settings payloads spelled the field
                         differently)
              ~6 seconds of not recording. Verified by looking: both installed
              DLLs stamped 3edb980 not dirty, the recorder (pid 7744) reporting
              the same commit in its own heartbeat at 14/14 armed and detecting,
              the audio rows and the wall's listen toggle present in the INSTALLED
              wwwroot, 5444 still answering 401 with zero bytes, the certificate
              unchanged, and a clip opened 7s after the restart still growing a
              minute later. OpenTrueView.previous holds c715784.
              NOTHING IS SWITCHED ON - listenAudio and talkAudio are per camera,
              off by default, absent from the live config - so the deploy changed
              no behaviour by arriving.
              KNOWN, MEASURED, AND NOT A FAULT: a browser can listen to the four
              AAC cameras (the Reolinks) and never to the seven G.711 ones, which
              are every camera anybody would want to listen to. The refusal is
              clean and keeps the picture. The native app has no such limit.
              NOT VERIFIED: the talk button's microphone capture - this host has
              no audio input at all.
              Before it, deployed 2026-08-26 at ~12:26
              at the site's instruction, the deploy that had been cancelled twice:
              726cc5e -> c715784, four commits (the `audio` survey fd1f198,
              listening 37e0f2c, talking b726a60, the intercom reporting c715784).
              Verified by looking: both installed DLLs stamped c715784 not dirty,
              the recorder (pid 24836) reporting the same commit in its own
              heartbeat at 14/14 armed and detecting, the certificate unchanged,
              both boot entries back on their own bindings, and no listenAudio or
              talkAudio key in the live config. OpenTrueView.previous holds 726cc5e.
              Before it, NOTHING was undeployed - deployed 2026-08-25 at
              ~12:40 at the site's instruction:
              d276b76 -> 726cc5e, two commits (the boot entry carrying its binding,
              and the pairing panel's port hint). ~6 seconds of not recording,
              recorder pid 18612 reporting 726cc5e in its own heartbeat at 14/14,
              certificate unchanged. OpenTrueView.previous holds d276b76.
              Before it, NOTHING was undeployed - deployed 2026-08-25 at ~12:05 at the
              site's instruction:
              b03a54f -> d276b76, eight commits (the phone-app groundwork: the QR
              pairing surface 419bf6f, the per-address sign-in limiter 4be734a, the
              API-only binding b06e935, and the forward-port fix 6d6a39c; the other
              four are documentation, including the phone-app brief). Recorder stopped
              cleanly in ~2s, heartbeat back in ~6s of not recording. Verified by
              looking rather than by the script's summary: both installed DLLs stamped
              d276b76 (not dirty), the recorder (pid 8916) reporting the same commit in
              its own heartbeat at 14/14 armed and detecting with LiveTunables true,
              data-tab="pairing" present in the installed settings page and the
              API-only row in the installed machine page, the INSTALLED build passing
              its own 932 checks including every new one, the certificate unchanged
              (6F:9C:96:77:...:59:2E), the web app reading the real account store,
              mpms.aptcams.com still resolving to this site, and 24 clips across 7
              cameras written within six minutes of the restart - every sidecar-less
              one of them written 0-1s ago, which is an open clip and not a loss.
              OpenTrueView.previous holds b03a54f. Before this deploy there were
              FOUR code commits, all built 2026-08-25 after the ~10:40 deploy - the
              phone-app groundwork, complete: the QR pairing surface (the Pairing tab,
              /api/pair, the QR encoder), the per-address sign-in limiter
              (AddressThrottle, and the exposure report's gap line moved to standing),
              the API-only binding (--api-urls, ApiBinding), and the exposure report
              knowing which port a forward targets and how to price an API-only one
              (that fourth commit also FIXES a regression the third introduced - the
              report named a loopback port as the one to test). The live site gains
              all four at the next deploy; none is worth a restart on its own.
              Before them, NOTHING was undeployed -
              deployed 2026-08-25 at ~10:40 at the site's instruction:
              383d0b8 -> b03a54f, four commits (the Dynamic DNS settings tab
              ffedc7c; the rest documentation), ~6 seconds of not recording,
              verified by looking - both installed DLLs stamped b03a54f, the
              recorder (pid 4816) reporting the same commit in its own heartbeat
              at 14/14 armed and detecting, data-tab="ddns" present in the
              installed settings page, footage growing 18s after the restart,
              mpms.aptcams.com still resolving to this site, certificate
              unchanged. OpenTrueView.previous holds 383d0b8. Before this,
              NOTHING was undeployed either - deployed 2026-08-25 at ~09:56 at
              the site's instruction:
              b836ecf -> 383d0b8, five commits (the internet-exposure check 8fc7d26
              and dynamic DNS b489e2e; the other three are documentation), recorder
              stopped cleanly in ~2s, heartbeat back in ~6s of not recording,
              verified by looking - both installed DLLs stamped 383d0b8, the
              recorder (pid 2848) reporting the same commit in its own heartbeat at
              14/14 armed and detecting, the Ask button in the installed machine
              page, the installed CLI answering `config ddns`, footage growing 25s
              after the restart, certificate unchanged. So `machine --internet`,
              the Ask button and `config ddns` are all live now; the ddns loop
              waits only for a real provider account (`config ddns --host ...`,
              then `--try`, then restart the recorder to start the loop).
              OpenTrueView.previous holds b836ecf, recreated by this deploy.
              Before this, NOTHING was undeployed either - deployed 2026-08-25 at
              08:18 at the site's instruction:
              fa02493 -> b836ecf, five commits (the camera-rescanned audit entry and
              API tokens; the other three are documentation), recorder stopped cleanly
              in ~2s, heartbeat back in ~6s, verified by looking - both installed DLLs
              stamped b836ecf, the recorder (pid 3300) reporting the same commit in its
              own heartbeat, 14/14 armed and detecting, the tokens panel in the
              installed settings page, certificate unchanged, and open clips growing
              within a minute of the restart. Before this deploy, NOTHING was
              undeployed either:
              main-stream video in the zoom (fa02493) went in at the site's
              instruction the same evening, ~6 seconds of not recording, verified by
              looking (DLL stamps, the recorder reporting fa02493 in its own heartbeat,
              pid 7908, 14/14 armed and detecting, certificate unchanged). cam-17's
              encoder is H.264 as of the same evening - the site's own switch, rescanned
              into the live config. Before it, the OFFICE 1
              main-still fix (a7bbe20) went in at the site's
              instruction the same evening, ~6 seconds of not recording, verified by
              looking (DLL stamps, the recorder reporting a7bbe20 in its own heartbeat,
              14/14 armed and detecting, certificate unchanged). Before it, the zoom fix
              (bc82fc7) went in at the site's instruction later on
              2026-08-24 for ~6 more seconds of not recording, verified the same way: both
              installed DLLs and the recorder's own heartbeat stamped bc82fc7, pid 6976,
              14/14 armed and detecting, certificate unchanged, the previous install
              (300436d) kept beside it. Before that, the remux-at-close
              pair went in at 14:00 for ~6 seconds of not
              recording, the verify step read "the running recorder is the build just
              installed (300436d)", and the archive was then converted (see "Opening a
              clip took half a minute" near the top: 107 soak-era clips deliberately
              remain fragmented). The classify-before-counting one-liner still applies
              to any future gap:
                for c in $(git log --format=%h <installed>..HEAD); do \
                  git show --stat --format= --name-only $c \
                    | grep -qv '^\(CLAUDE.md\|CODE-REVIEW-2026-08-24.md\)$' \
                    && echo "$c CODE" || echo "$c doc"; done
  selftest    978 checks, all passing, and the INSTALLED build passes them too
```

**What the thirteenth session did** is the "review's P and M sections" section above: every
remaining item of the code review, in six commits, with the media path proven by recording both
codecs against the real fleet and decoding every file back at zero errors. The review is now
fully worked through, and the recorder's whole-fleet cost - the ~22% of one core the review's P
header quotes - should read lower on the next measurement, most of it from the RTP loop and the
mdat chain.

**What the twelfth session did.** It worked through the review file's sections A, B and R, in
order, with the site reviewing between chunks - the scratch-site setup from the memory notes was
used throughout, so the live installation was untouched and every page change was driven in a
browser before it was committed. Six code commits, and three findings of its own along the way:

- **One review claim refuted by rechecking**: the `<\b>` escapes it reported in index.html do not
  exist at the review's own pinned commit. The tags read `</b>` at `822c6ae`. Annotated in the
  review file rather than "fixed" - working code was not changed to satisfy a report.
- **A live unstyled-class fault found while measuring the CSS move**: settings.html used `.mono`
  twelve times and defined it nowhere, so twelve numbers had rendered in the body face since they
  were written. The documented fault shape, caught by checking class *usage* against class
  *definition* for every page before moving any rule - the check that decides whether a global
  rule changes a page.
- **Two review suggestions deliberately narrowed**, with the reasoning in the review file: R5's
  danger was the duplicated measured constants (now in `FfmpegFrames`/`ArrivalDecimator`), not
  the documented-deliberate subprocess shape; R3's traversals genuinely differ per walker, so
  `FootageTree` owns only the naming contract they must agree on, and the full enumerator waits
  for the P8/P10 performance work so the tree is restructured once.

The behavioural fixes were proven the house way. A1's cut-loose and A2's drop-counting were
pinned by new self-test checks and then **broken on purpose in both directions** - reintroducing
`DropOldest` fails exactly the two drop checks, refreezing MotionMap's previous-frame pointer
fails exactly the two frozen-snapshot checks (30,750 changed pixels for one parked object, and a
zone offered over it). T1 was driven live: a camera with a corrupted password blob produced one
session attempt and two log lines over forty seconds of the wall being open, where the old code
retried forever. **766 checks**, up from 759.

**What the eleventh session did.** It took the one backlog item with no decision outstanding -
**item 4, the sortable live wall** - and the first thing it did was go and read which element
`zoom.js` is bound to. The backlog had warned for a day that a drag would mean two things on the
wall; `zoom.js` is bound to `#zoomPic` inside the expanded dialog and never to a tile, so it
already meant one. **A minute of looking retired a design constraint.**

**What it found instead is sharper.** `/api/cameras/order` takes a partial list as a **prefix**,
which is deliberate and is what lets `config order cam-32 1` send one id - and **the wall draws
enabled cameras only.** So posting the whole of what the wall draws is a partial list, and every
disabled camera goes to the end of the fleet as a side effect of dragging one tile. Measured on a
scratch fleet with one camera disabled at slot 5: **slot 5 to slot 14, silently.** On this site,
where all fourteen are enabled, nothing would ever have shown it. The wall deals its ids back into
the enabled slots instead, and the self-test pins the behaviour that makes it have to. **759
checks.**

**And driving it found two more.** Three arrow presses fired three POSTs, two landed together, and
the second **500'd on `opentrueview.json` being in use** - two requests doing load-modify-save at
once. Fixed where this feature caused it (one request in the air, one queued), *not* in the config
writer: a blind retry there would turn a loud refusal into a silent lost update, which is worse.
Then the fix produced a bug of its own - a line marked *"should never fire"* fired, and rebuilt the
wall in the stored order, undoing the moves made while the first save was out. Both are written up.

**Moving a tile does not restart its video**, which is the whole reason the wall is not re-rendered
to reorder it: 8 DOM moves in one drag, **13 tiles on video before and after, no decode errors, and
every one of the thirteen still advancing**.

**What the tenth session did, second half.** With the backlog's only decision-free code item
outstanding, it took **item 3 and broke the settings page into seven tabs.** Measured first,
because "it is long" is not a number: the camera cards are **87% of the page** and the accounts
panel is **1.6%**, sitting behind all of it. The tabs are derived from `data-tab` on the sections
themselves rather than from a list, so a panel cannot be added to one half and forgotten in the
other, and the hash is the selector so the `#log` deep link keeps working by construction.

**Two things fell out of it.** `machine.html` has linked to `/settings.html#autostart` since that
panel was built and **there has never been an element with that id** - a dead anchor that looked
fine because the panel was visible further down the slab, and which tabs would have turned into a
link showing the wrong panel. And the log's *"12 entries of 40"* count was being written to an
element **behind the modal backdrop**, so it was only ever updated while it could not be read.
Both fixed. The `[hidden]` trap that would have made this refactor a no-op was already disarmed by
the `!important` written for the wall three days earlier.

**What the tenth session did, first half.** It closed the one gap the ninth found and deliberately
left open:
**disabling a camera was recorded on neither surface.** Building it turned "worth deciding on" into
something sharper - it is the entry that **outlives its own evidence**, because a removed camera
keeps its footage for ever while a disabled one is still configured and so goes on being expired
by a retention sweep that nothing will ever refill. A fortnight after somebody unticks that box on
this site's 14-day policy, the log line is the only thing left that says the camera ever recorded.

**And the count that found the five could not have found this one.** A slug count spots asymmetry;
this was silence on both surfaces, so there was no slug to count. *A count finds drift; only asking
what else meets the criterion finds symmetric silence.* The console also had a second fault four
lines from the first - `config disable` said nothing about a running recorder while
`config set <cam> enabled false` warned, two spellings of one edit in one file, which is the
shortest distance this project's recurring drift has yet travelled. **758 checks**, up from 751,
with both halves broken on purpose in both directions.

**What the ninth session did.** It followed the eighth's own closing line - *"when one surface
gains a judgement, the other one is where to go and look next"* - and **swept the class rather
than repairing another instance**, by counting every event slug against the files that write it.
**Five entries the settings page writes and the console never has**: camera added, removed, tuned,
reordered, and the object detector configured. A site administered from the console, which is the
only way one can be administered before an account exists, left no trace of any of it. The wording
now lives once, in `SiteEvents`, called by both surfaces - which found that the page had been
interpolating a `List<string>` into every `camera-tuned` note it would ever write.

**And removing a camera does not stop it being recorded, which the settings page said the opposite
of.** Its confirmation read *"Recording stops."* It does not: the reload deliberately skips a plan
whose camera has gone, so the recorder keeps writing into a folder retention has just stopped
sweeping. Two correct decisions that compound into a tree nothing will ever expire. Both surfaces
say it now, and the "delete it by hand" advice - which cannot succeed while the recorder holds the
open clip - waits for the restart. **751 checks**, up from 733.

**Where a fresh session should start.** Nothing is urgent, nothing is broken, and **nothing is
undeployed** - the review is finished and the 12:07 deploy put all of it in force. The honest
first answers are the backlog's two one-line decisions (where an update would come from, and
authentication for a caller that is not a browser) and the overnight measurement below.

~~**The deploy is the first thing to raise**~~ - **done 2026-08-24 at 12:07 at the site's
instruction.** Seventeen code commits for ~6 seconds of not recording; the tabs and the
Rearrange control are live, and so is everything else. The site's next visit to the settings
page and the wall will look different, and now this file says so in the past tense.

~~**One thing is worth raising with the site rather than acting on.**~~ **Resolved by the
deploy**: the `bus` drop of 2026-08-23 20:28 went into force with the restart, exactly as that
panel's notice said a restart would do. `cam-17`'s sidecars are labelled against the new list
from 12:08 onwards.

~~**And one gap this session found and deliberately did not close**~~ - **closed 2026-08-24.**
Disabling a camera was recorded on neither surface, and building it found that it is the entry
which *outlives its own evidence*: a removed camera keeps its footage for ever, while a disabled
one is still configured, so retention goes on expiring a tree nothing will refill - and a
fortnight later the log line is the only thing left that says the camera ever recorded. The
console had a second fault four lines from the first, `config disable` being silent about a
running recorder while `config set <cam> enabled false` warned. **758 checks.** See "Disabling a
camera was silent on both surfaces" at the top.

The three items that were on this list before the deploy are all closed, and so are the two backlog
items the handover before last pointed at:

1. ~~**Ask the site whether to deploy.**~~ **Done 2026-08-23 at 15:47** - sixteen commits, six
   seconds of not recording, verified from the new heartbeat rather than from the copy.
2. ~~**Re-run `retention --drill`** at the real rate.~~ **Done, and the rate was the smaller half
   of what was wrong with it** - the drill was also writing a substream tier this site stopped
   keeping on 2026-08-21, which is the tier the space pass sheds first. **Day 15 and 15 days of
   clips, with 14 days fitting**, against day 9 and 7.
3. ~~**Then the backlog.**~~ **Item 6's prerequisite and most of item 6 are done** (one stylesheet,
   then the theme switch), and **items 7 and 8 are built** - the installer and the uninstaller.

**So a fresh session picks its own starting point. In rough order of value:**

- ~~**The next deploy**~~ - **done 2026-08-24 at 12:07**: all seventeen commits, ~6 seconds of
  not recording, verified by looking (see the state block). `OpenTrueView.previous` now holds
  `98ded49` and is the way back until the site has lived with this one.
- ~~**Sections P and M of the review file**~~ - **done 2026-08-24, the thirteenth session**, so
  the review holds nothing open. See "The review's P and M sections, worked through end to end"
  near the top.
- **The rest of the update path, item 2**, which is now a much smaller item than it was. *What is
  installed* and *what is changing* are answered; **what is not** is a release channel, code
  signing, and the three modes the site asked for - and the honest first question is where an
  update would come **from**, since this repository has no remote. That is a decision to put to the
  site before any of it is built: an updater with no signed source to fetch from is a scheduled
  task with write access to `C:\Program Files` running as SYSTEM, which is a liability rather than
  a feature.
- **The backlog otherwise**, where **three of the site's eight items are untouched**: the phone
  app, Home Assistant, and the fun half of themes. Read the paragraph above them first - they
  overlap three ways, and all three overlaps have now been paid off (the CSS is one file,
  `install.ps1`/`uninstall.ps1` exist, and the settings page is already split).

  **Item 4, the sortable wall, was the one with no decision outstanding and it is now built** -
  see the section near the top. The constraint this list warned about turned out not to exist:
  `zoom.js` is bound to `#zoomPic` inside the expanded dialog and never to a tile, so the wheel and
  a drag over a tile were already nobody's gesture. **Going and reading which element a handler is
  bound to took a minute and would have saved a design.** What it found instead is a much better
  finding, and it is in that section.

  **None of the three left is blocked on code**, which is worth saying plainly: the phone app and
  Home Assistant both want one decision, and the fun themes want somebody's taste.

  ~~**The phone app and Home Assistant are both blocked on the same missing piece** - authentication
  for a caller that is not a browser - so whichever is taken first should build that, and the other
  becomes much smaller.~~ **Built 2026-08-25 - API tokens, see "A caller that is not a browser can
  authenticate now" at the top.** What both still need is the exposure decision (next-step 6),
  which is the site's.
- **The overnight run (next-step 3)**, which is still the most valuable *measurement* on the list
  and now has more to confirm than ever: seven changes a short test cannot see, plus a week of
  `cam-17` sidecars that `observe` exists to produce, plus the first real check of whether 14 days
  of retention behaves as the drill predicts.
- **`cam-24`, `cam-17`, `cam-20`** - next-step 2. `cam-24` is the busiest camera on the fleet and
  is triggered by its own detector, which is a camera-side setting rather than one of ours.

**And two things that are the site's rather than a build's**, neither blocking:

- **Retiring Blue Iris**, which would let clip retention go back to 30 days and fit with 439 GB
  spare. It holds ~2.0 TB on `V:\VideoStor` and is kept deliberately as a development reference.
- ~~**Deleting `C:\Program Files\OpenTrueView.previous`**~~ **Done 2026-08-24 evening at the
  site's instruction**, after the zoom-fix deploy was verified. Note `deploy-build.ps1` will
  recreate it on the next deploy - it copies the outgoing install aside every time - so this
  is a recurring tidy-up, not a one-off.

**0. Live adjustment without restarting the recorder — asked for 2026-08-22, and DONE as of
2026-08-23. The threshold, the detection zone, all three retention clocks, the three clip timings,
the substream segment length, the trigger filter and — conditionally, per camera — `aiMode` are
all live on both surfaces. Nothing is left on this item that is code.** The tuning loop items 1, 2
and 3 all depend on — change a threshold or a zone, look, change again — no longer costs a restart,
and neither does lowering a retention clock on a volume that is filling, shortening the tail on
every clip, or backing out a gate that is suppressing footage. See "Changing a setting without
restarting the recorder" at the top of this file for what was built, how it was measured, and the
sixth trap (the pre-roll buffer) that the design missed.

   **Everything below the threshold and the zone is in the repository and not on this machine.**
   The installed build is the 08:39 one, which carries the threshold, the zone and the retention
   clocks. The clip timings, the segment length, the trigger filter and `aiMode` are committed and
   undeployed — and until they are deployed the surfaces correctly answer `aiMode` with "restart
   it", because the running recorder's heartbeat has no `CanClassify` field to answer with.

   **The page reads the table now, which was the loose end.** It had a single boolean,
   `staleRecorder`, so it advised a restart for every recording setting — including the detection
   zone, which is instant. It is per key from the same table `config set` reads, computed by
   diffing the stored record against the one replacing it, and it says both halves of a mixed save
   at once. Two holes closed with it, both of which had never said anything at all: the retention
   panel, and the password field.

   **What was left, in the order it was taken.** The first three were the same pattern as the
   three before them; the fourth was not, and is the only one that changed the table itself:

   1. ~~**The clip timings — post-roll, merge window, max clip.**~~ **Done 2026-08-23**, and it
      was the awkward one as expected — see "And the clip timings" at the top. The shape worth
      copying for what is left: a record of only the live fields, latched when a clip opens, and a
      message that says *when* it lands rather than claiming it is in force now.
   2. ~~**Segment length**, read per frame in the continuous recorder's rotation test.~~ **Done
      2026-08-23**, and it found that `storage.minFreeGb` had two consumers and only one of them
      read the holder - see "the hole it found" at the top of this file.
   3. ~~**Object classes and trigger topics**, matched per event.~~ **Done 2026-08-23**, and it
      broke the pattern twice - not latched, and read off the event task. See "the one live pair
      that is not latched" at the top of this file.
   4. ~~**`aiMode`** last, and **analysed rather than built**.~~ **Done 2026-08-23**, and it is
      the only one of the five that changed the table rather than being wired into it - see "it is
      not one setting, it is three transitions with three answers" at the top of this file. The
      blocker was never wiring: `LiveTunable` answered per key and this answer is per camera, so
      the table grew a fourth answer and `LiveNotice` grew a camera. **It was still not resolved
      by marking the key `Live` and applying it where possible**, which is the silent failure the
      table exists to prevent arriving through the one key it could not describe.

   **The rule that keeps this honest, and the only thing that can really go wrong:** a key stays
   `NeedsRestart` in `LiveTunable` until something actually applies it, and `LiveTunable.Applied` —
   composed from the holders that do the applying — lists what does. The self-test asserts the two
   sets are identical, so moving a key without wiring it fails and wiring one without moving it
   fails. Do not "tidy" that by moving keys ahead of the code — advertising a setting as live while
   nothing applies it tells a site no restart was needed and leaves the setting silently never in
   force, which is worse than the restart it saves.

   **And a fourth holder is a three-line edit rather than a design**, which is the useful thing to
   know before starting item 1: declare its own `Applies`, name it in `LiveTunable.Applied`, and
   apply it from `ApplyLiveSettings`. The composition lives in `LiveTunable` rather than in the
   test on purpose — the one edit that marks a key live is made in that file, three lines from the
   list of who applies it.

1. **Decide the storage policy. Still the most urgent thing on this list, and much less urgent
   than it looked until 2026-08-23 at 13:00 - the rate had been measured against a clock that
   stopped when the substream stopped being kept.**

   ```
     what it said                          what is true
     2026-08-21   196.4 GB/day              ~80 GB/day of wall clock, 98.6 per 24h of recording
     2026-08-22   384.7 GB/day              fills in about 20 days, not 3.4
     2026-08-23   469.2 GB/day              257.7 GB on disk, 1.58 TB free
   ```

   All three were the whole archive divided by the twelve hours of the August soak - see "The
   storage rate was measured against a clock that had stopped". **The trend was the archive
   growing.**

   **At ~80 GB/day the configured 30-day clip policy wants about 2.9 TB against 1.58 TB free**, so
   it still does not fit and the space pass is still what is actually in force - but from about
   day twenty rather than day four, and **retiring Blue Iris (2.0 TB on `V:`) would make it fit
   comfortably**, which at 469 GB/day it could not have. `retention --drill` has already shown
   where the space pass settles, and its inputs are now worth re-running.

   The heaviest cameras are `cam-25` at 19.6%, `cam-26` at 15.8%, `cam-23` at 14.7% and `cam-21`
   at 11.1%, and the busiest by clip rate is **`cam-24` at 13.5 an hour, triggered by its own
   detector** - a camera-side sensitivity question rather than one of ours, and not a camera any
   earlier session flagged.

   **The doubling on 2026-08-22 was written up as probably `cam-20` losing its detection zone.**
   That reading is retired along with the numbers under it: there was no doubling. What is real is
   that this fleet's detectors fire hard on both sides - `cam-24` and `cam-23` camera-triggered,
   `cam-25`, `cam-17` and `cam-20` ours. **It wants `triggers` and `motion --map` per camera before
   anything is changed**, and it can now wait for the overnight run in item 3 rather than needing
   an answer before the weekend.

   **Changing a retention clock no longer costs a restart**, as of 2026-08-22 - see item 0. It
   applies at the next sweep, within half an hour, and the recorder says when that is. That
   removes the last practical reason to put this decision off: it can be lowered, watched for a
   day and raised again without the property stopping being recorded for any of it.

   **The drill was re-run on 2026-08-23, and it had two things wrong with it rather than one.**
   The rate was the known-broken 180 GB/day; the part nobody had noticed is that it wrote a
   **substream tier for every camera every day whatever the config said**, and that is the tier the
   space pass sheds first. So it was reporting a squeeze that costs a safety net, on a fleet that
   has no safety net to lose. Both fixed - see "And the same trap was in the retention drill, one
   layer along" - and the answer changed materially:

   ```
     was    fills on day 9,  settles at 9 days of clips + 1 of continuous,  7 days would fit
     is     fills on day 15, settles at 15 days of clips,                  14 days would fit
   ```

   **14 days of clips fit this volume today with nothing deleted early**, against a 30-day policy
   written down - so the gap is a factor of two rather than the factor of four this item assumed,
   and half of that improvement is the old `fits` line having reserved ~270 GB for a tier nothing
   writes.

   **What is worse than it looked, and is the reason this is still item 1:** when this volume
   fills, there is nothing expendable to shed. The old answer lost a safety net first; the real
   one deletes a day folder of motion clips - the evidence - on day 15 and every day after.

   ### So the decision is now two priced options rather than an open question

   Both measured with `retention --drill` on 2026-08-23, at this fleet's own 96.9 GB/day:

   ```
     keep Blue Iris     1466 GB free   fills day 15, settles at 15 days of clips
                                       -> the written 30-day policy is fiction from day 15 on,
                                          and what it deletes early is evidence
                                       -> lower storage.retentionDays to 14 and it is honest

     retire Blue Iris   ~3450 GB free  "The policy fits: 3011 GB held at steady state,
                                        439 GB still free"
                                       -> 31 clip days, the space pass NEVER fires,
                                          nothing deleted early, no policy change needed
   ```

   **Retiring Blue Iris makes the written policy fit outright**, with 439 GB to spare - which is a
   stronger result than this item has ever been able to state, and it is not "close to fitting", it
   is the space pass never running at all. Blue Iris holds ~2.0 TB on `V:\VideoStor` and is kept
   deliberately as a development reference; that was the right call while OpenTrueView was being
   built and it is now the whole of the storage problem.

   ~~**Lowering the clock costs no restart** (item 0), so the reversible half can be done today.~~
   **Done 2026-08-23 at 16:10, at the site's instruction: `storage.retentionDays` is 14.** No
   restart, one line changed, and `retention` reports **"nothing to remove"** because the oldest
   footage here is four days old - the written policy now matches what the disk can actually
   honour, rather than promising thirty days it fills before reaching. See "Clip retention is 14
   days, and setting it found the log's own blind spot".

   **What is still open is the other half**: retiring Blue Iris makes the 30-day policy fit
   outright, with 439 GB spare and the space pass never firing. 14 days is honest for the volume
   as it stands and goes back up the moment the space is there. That is the site's call.
2. **Four cameras want work. `.25` and `.20` now have detection zones; `.26` and `.23` do not.**
   Read the rest of this item as history - it is the reasoning that led to the zones, and the
   threshold figure in it is superseded twice over.

   *What follows was written before zones existed.* It was found the same day
   by the per-camera storage split and it is the largest single lever on this site's storage:
   **`.25` is 24.6% of the fleet's footage** on half the clips of the cameras below it, because its
   scene sits exactly on the detection threshold — median score 0.24% against a 0.25% trigger, 343
   bursts in ten minutes, so every clip merges into the next until it hits the ten-minute cap and
   the mean clip is 210 MB. It is on `motionMode pixel`, so this is entirely our own detector.
   Measured suggestion: `config set cam-25 motionThreshold 0.009`. Not applied — raising a
   threshold on a live security camera is the site's call — but it is worth about a quarter of
   189 GB/day, more than the post-roll cut and more than any retention change. See "Storage usage,
   graphed" in the backlog.

   **Corrected 2026-08-21, and the suggested threshold is now known to be wrong in both
   directions.** Looking at *where* in the frame the changes fall says the cause is a palm tree in
   the bottom-right corner, and 0.9% neither stops it nor is safe: in a windy minute the palm
   alone still triggers ~55% of frames at that setting, while 0.9% is already above a distant
   person at 0.33%. **What `.25` needs is a detection zone** - see "What cam-20 and cam-25 are
   actually triggering on".

   **And zones were built the same day, so this item is now one command rather than a decision
   with no remedy behind it.** On the live recorder, ignoring the palm takes `cam-25` from 181
   motion events in three minutes to 35, and from a clip that never closes to one that does:

   ```
   config set cam-25 motionIgnore "0.563,0.556,0.313,0.444"     the palm, 14% of the frame
   config set cam-20 motionIgnore "0,0,1,0.167"                 the road beyond the fence
   ```

   **Applied 2026-08-21 at the site's instruction**, both of them, to the live config and backed
   up first. What each is worth in GB/day is the overnight run in item 3, not a three-minute one.
   See "Detection zones".

   **Two things came out of applying them and both are still open.** Re-measuring `cam-25` in the
   afternoon found a **second vegetation source** - tree trunks and dappled light on the fence
   along the top of its frame, changing 63% of the time - which is not covered by the palm zone
   and is a candidate for a second region. And the same re-measurement is what caught the map
   ranking a passing car above a becalmed palm; see "The map pointed at the car park".

   The other two, and there is now a choice about how. `.26` fires its own detector on
   changes OpenTrueView's cannot see at all - 35 clips an hour of nothing - so its sensitivity wants
   lowering in its own web UI. `.23` is watching a parking-deck light dim every 231 seconds, and
   as of 2026-08-20 **OpenTrueView's own detector ignores that light and still sees everything else**:
   scored over its own footage, pixel detection triggers on 41-79% of its daytime clips and on
   0 or 1 frames of its night ones. So `config set cam-23 motionMode pixel` is now an alternative
   to a detection zone, priced from measurement - see "Telling a lamp from a person". Between them
   the two cameras are a large share of the night's storage.

   And a fourth, found 2026-08-21 by `triggers`: **`.45` is recording its main stream continuously**
   - 7.5 clips an hour at a mean of 8m02s, which is sixty minutes of footage per hour. It hid from
   the storage split because at 1920x1080 and 4 fps its clips are only 18 MB, so it is a fifteenth
   of `.25`'s bill while recording twice as constantly. Same mechanism, measured the same way: 295
   bursts in 605 seconds against a 0.25% threshold its scene never exceeds by much. It is already on
   `motionMode pixel` by the audit's own finding, so like `.25` this is entirely our detector and
   entirely the site's decision. See "What has been cutting the clips".
3. **Another overnight run, and it is now the most valuable buildable thing on this list.** It was
   one measurement when it was written; it is now the only way to confirm **seven** changes that a
   150-second test cannot see. **The two newest are the reason to do it sooner rather than later:**
   - **what the two detection zones are worth**, on `cam-25` and `cam-20`, against the measured
     196 GB/day. A three-minute test showed `cam-25`'s motion events fall 181 to 35 and its clips
     start closing again; only a night says what that is in gigabytes, and `cam-25` is a quarter
     of this site's storage.
   - **whether 0.25% is still the right threshold now that detection actually samples at 4 fps.**
     It ran at 0.64 for its whole life until 2026-08-21, so every live observation behind that
     number was made at a sixth of the intended rate. Six times the samples means a subject
     displaces less between frames and scores lower, while triggering far sooner - the direction
     is known and the magnitude is not. `motion --file` over a night's clips answers it.
   - what the post-roll cut from 30s to 10s actually bought, against the measured 189 GB/day. The
     `measured` panel makes this a comparison rather than an estimate.
   - that `cam-17`'s extradata **stays** at 114 bytes rather than climbing. The fault it replaces
     grew quadratically with run length, so only a long run proves it stopped.
   - that the RTP clock repair holds for a whole night on `.20`, `.31` and `.32`, and that the
     32-bit timestamp wrap - which every camera reaches after about thirteen hours at 90 kHz -
     passes through it without a stumble. The self-test pins the wrap synthetically, but **no run
     on real hardware has ever lasted long enough to cross one**.
   - what `cam-25`'s threshold change is worth, if next-step 2 is taken first. The per-camera
     storage split makes that a before-and-after rather than an argument.
   - the 6-hour quiet-window verdict, which still has nothing to say.

   **Power-cycle the three Reolinks first**, or the run measures the repair rather than the fleet.
   And `machine --watch` is now the sampler, so the run needs no throwaway harness this time.

   **Two Linux items belong to this run rather than to a second one**, added 2026-08-21: the ten
   credentialed cameras, which means the `env` password encoding end to end with an
   `EnvironmentFile`; and **the systemd units, which have still never been loaded by systemd**
   because WSL does not run them. Running the night under the units on a real Linux host settles
   both at once and is the honest test of `deploy/systemd/` — a unit file that has only been read
   is a unit file nobody has tested.

   **Whether it runs on Windows or on Linux is now a choice rather than a constraint**, which it
   was not when this item was written.

4. **~~Run it on Linux.~~ Done 2026-08-21, including a recording run.** WSL 2.7.12, Ubuntu 26.04,
   mirrored onto `192.168.20.0/24`. **465 of 465** on both platforms, `config check` against the
   fleet, seven minutes of real recording as the service user with exact segment rotation and
   every file decoding, and `OpenTrueView.Web` serving from an arbitrary working directory. Nine
   failures on the first self-test run found three real defects — see "What running it found"; the
   certificate one was regenerating its own fingerprint on every start-up.

   **Two things about Linux remain, and neither is a question about the code.** The **systemd
   units have never been loaded by systemd**, because WSL does not run them — reviewed rather
   than tested, and with them the `EnvironmentFile` path for camera passwords. And the recording
   run covered the four Reolinks rather than the fleet, because the other ten need the real
   password: that is the `env` encoding end to end, and it is worth folding into next-step 3's
   overnight run rather than doing twice.
5. **The ONNX tier** (YOLOX / NanoDet / MobileNet-SSD under ONNX Runtime, per the licence rules)
   to turn "something moved" into "a person moved". **The only large feature still outstanding.**
   `PixelMotionDetector` is the seam it plugs into and `TriggerAudit` is the pattern for deciding
   whether to believe it. The case for it is stronger after the soak: **eight of fourteen cameras
   cannot be relied on to report their own motion**, so a person/vehicle gate built on camera-side
   classification would rest on six. It is also the only item here that needs something fetched
   from outside — a model file — which is worth agreeing before starting rather than during.

   **~~Designed and being built 2026-08-22~~ Built 2026-08-22, and the backlog now holds nothing
   that is code — see "The object tier: OpenTrueView ships no AI, and can use one".** The thing that
   needed agreeing was agreed and it settled the whole shape: the site's instruction was
   *separate from OpenTrueView, optional, not bundled*, so **neither the model nor the runtime
   ships**. The detector is a subprocess with a line protocol, the way FFmpeg is a subprocess,
   which also keeps the zero-NuGet line — `Microsoft.ML.OnnxRuntime` would have been the first
   dependency and a hundred megabytes of inference binaries in every install that never uses one.
   What OpenTrueView ships is the protocol, a reference script, and a settings panel whose job is to
   make a non-bundled model something a site can actually get working.

   **What is left is not code**, and it is three things: **a model**, which is the site's to
   choose and which nobody has yet run through this; **what it costs on this fleet**, which
   belongs with next-step 3's overnight run rather than being estimated twice; and **whether a
   gate is worth having here at all**, which is what `observe` exists to answer and which takes a
   week of sidecars rather than an afternoon. `deploy/onnx/detect.py` is the reference detector
   and it has been **reviewed and never run** — there is no Python on this host, the same honest
   caveat `deploy/systemd/` carries.

6. **Put the wall on the property network, when the site wants it.** Nothing technical is in the
   way any more. Two commands, and both belong to whoever runs the site:

   ```
   users add <name> admin                         create the first administrator
   OpenTrueView.Web.exe --urls https://0.0.0.0:5443   then check the fingerprint with:  cert
   ```

   `/machine.html` answers every question that stands in front of that decision, and its
   "what would happen if I bound it here" box runs the real rules against a proposed binding.

7. ~~**The backlog is down to one item that is code: recording audio.**~~ **Done 2026-08-21 - the
   backlog now holds no code at all.** See "Recording audio": three codecs rather than one, off by
   default, per camera, and verified against pcm_mulaw, pcm_alaw and aac.

8. ~~**Make the recorder survive a reboot.**~~ **Built 2026-08-21 as `autostart` - see "Coming
   back after a reboot". The code is done; what is left is one decision the site owns.**

   It installs a scheduled task on Windows and reports on Linux, and on this fleet
   `autostart --install` **refuses**, correctly. A start-up entry runs as SYSTEM, and **all
   fourteen camera passwords are `dpapi-user`**, which SYSTEM cannot open - so the recorder would
   come up every morning, skip every camera, exit, and leave the light in the menu bar exactly as
   grey as it is now. Measured: fourteen skips, *"Nothing left to record"*, exit 1, no heartbeat.

   **So the site chooses between two things, and neither is a build's to choose:**

   ```
   config passwd <camera> --machine     x14, then:  autostart --install
                                        comes back after a power cut, runs as SYSTEM

   autostart --install --at-logon       comes back when somebody signs in
                                        keeps the narrower password scope, needs no elevation
   ```

   The first is the one that actually answers "records the property without somebody remembering
   to start it"; it costs moving fourteen secrets to a scope any process on this host can read.
   The second needs nothing and is weaker.

   **Closed 2026-08-22. The site took the boot variant.** The passwords were re-scoped with
   `config passwd all --rescope machine --apply` — ten to `dpapi-machine`, four already empty and
   therefore `plain` — and an elevated console installed the start-up entry. **Measured, not
   assumed: the recorder starts as SYSTEM and arms all fourteen cameras**, so the property is
   recorded after a power cut with nobody logged in. That was the whole point of the item.

   What the site accepted for it: those ten passwords now open for anything running on this host.
   `config passwd all --rescope user --apply` reverses it and would break the boot entry, which
   `autostart` would then report.

   **And the web app was armed the same way**, at the site's request: a second start-up task, also
   SYSTEM, after `autostart --grant-system` let SYSTEM read the account store and the certificate.
   Both are verified running as SYSTEM with nobody logged in - the recorder arming fourteen
   cameras, the web app serving and reporting `setupAvailable: false`, which is the proof it read
   the accounts rather than concluding there were none.

9. ~~**Create the first administrator.**~~ **Done by the site 2026-08-21 at 16:02**, through the
   first-run form. `users` on the live config lists one account, `admin`, an administrator, and
   as of 2026-08-21 it shows **never signed in** - the pages have been driven from the console
   and from scratch configs since. Worth knowing rather than assuming the account is in use.

**Closed on 2026-08-20, and each has its own section below.** Listed so a fresh session does not
re-raise them: retention proven to delete (`retention --drill`, which found a dry run that
understated itself), partial-frame lighting suppression (designed against the clips; the elegant
theory was wrong), the camera clocks (14 of 14 within six seconds, from three cameras up to 21
years out), user management, the unbounded parameter-set collection on `cam-17`, the three
Reolinks' stopped RTP clocks, HTTPS, the event log, machine state, the camera-UI link, the running
order, the per-camera storage split, the review calendar, the webserver panel, mouse-wheel zoom,
and every camera's MAC address. **And on 2026-08-21: camera time on the footage** — which found
that the health page had been reporting `clock ok` about the wrong number on twelve of fourteen
cameras — **hardware accelerated decoding**, closed by being disproved, and **trigger counts**,
re-scoped to what the sidecars can honestly answer. **And the Linux port, 2026-08-21** — built,
run, and recording, with only the systemd units left unexercised.

**Twenty-two of those found a fault while being built**, and each is written up next to the feature
that exposed it. They are worth reading together, because they are one habit rather than thirteen
accidents — every one was found by *using* the thing rather than by reading it, and most were
invisible from the writing side. **The last two are the argument for the whole habit**: nothing
about the Linux port was expected to touch the certificate or the camera clocks, and asking the
question is what found both:

| Found by | What it was |
|---|---|
| exporting from a camera | `cam-17`'s parameter sets growing without bound |
| verifying that fix | three Reolinks with stopped RTP clocks |
| generating a certificate and reading it back | `::1` expanding, so the fingerprint changed every start-up |
| running `log` against the real config | the self-test writing 120 fabricated entries into the live audit trail |
| the machine panel's first reading | a "session leak" that was Blue Iris's HTTP connection |
| typing nonsense into the binding preview | *"it would start"* for a URL Kestrel refuses |
| looking for a MAC across four vendors | a namespace split that reads as a fleet-wide refusal |
| reading a camera's own clock beside its overlay | twelve cameras passing a clock check about the wrong number |
| timing every decoder without counting frames | the five fastest produced no picture at all |
| asking whether it would run on Linux | the account store and a private key unprotected there, silently |
| summarising what cut the clips | a camera reporting motion under a topic nobody had recorded |
| writing a systemd unit | the web app serving 404 for every page when started from another directory |
| running the self-test on Linux | **a new certificate, and a new fingerprint, on every start-up** |
| the same run, one check further down | two ways every camera's clock would have been written wrong |
| opening the wall after a change | `[hidden]` not hiding - fourteen good pictures captioned "no picture" |
| drawing the archive the next hour | the same fault on a second page, captioning loaded thumbnails "no preview" |
| a screenshot with no menu in it | a shared script cached for hours, leaving every page with no navigation |
| signing in as an actual viewer | the wall telling every viewer the whole site was not recording |
| reading the tail of a verification run | a counter given a second meaning, reporting a healthy site as short of disk |
| turning the substream off | the liveness signal it had been silently providing |
| adding audio to a Dahua | a second DESCRIBE after SETUP, which cost that camera every clip |
| editing a file with a perl one-liner | **my own edit double-encoding five characters, and the check I ran to be sure passing anyway** |
| asking *where* in the frame, not how much | **the threshold this file recommends for `.25` cannot work at any setting** |
| counting the frames a new report was built on | **pixel detection running at 0.64 fps for its whole life, while saying 4** |
| drawing a rectangle and reading back where it landed | a drag measured against the border box and drawn against the padding box |
| counting how many cameras the settings page drew | **a backtick in an explanation ending the template literal it sat in - no cameras at all** |
| being asked why a CPU figure disagreed with Task Manager | a percentage printed for years without saying what it was a percentage of |
| being told the labelled version was still alarming | that explaining a misleading headline does not stop it being the headline |
| re-running the map four hours later | **it offered a zone over the car park, because a passing car outranks a becalmed palm** |
| the site asking why one card appeared twice | **a dialog setting its own `display`, so the closed log sat at the foot of the settings page** |
| the site asking whether the CPU text changes per machine | this property's core count, thread count, subnet, camera counts and **Blue Iris** written into pages that ship |
| the same sweep, counting bytes rather than reading | **nine characters of the perl encoding bug still live on the wall page**, two days after the repair was recorded as done |
| the site asking for a way back to the defaults | **the built-in settings written down twice, disagreeing on post-roll - 30 against 10** |
| listing which cameras had overrides | **ten of fourteen** with the safety net **pinned** by a tick-box that could not say "inherit" |
| looking at the recorder buttons | `class="save"` and `class="ghost"` on a page that defines neither, so three buttons were raw browser defaults |
| asking what would start the recorder at boot | **all fourteen camera passwords unreadable by the account a boot task would run as** - an install that looks identical to no install |
| trying to prove that, and failing | `CryptUnprotectData` **ignores the scope flag**, so `Secret.Enc` is a record on the read path and not a parameter |
| reading Task Scheduler's own defaults | a task that **stops itself after three days**, and one that stops when a UPS takes over |
| reading back a task that had just been written | the principal returned as a SID while the trigger in the same file kept the name |
| adding one explanation to the settings page | **the backtick trap again, in the same file, one session later** - no cameras at all |
| looking at the label the refusal told somebody to find | it named a tick-box the page does not call that |
| being asked why the solution would not build | **a deployment problem wearing a compiler's clothes** - the live recorder running out of `bin\Debug` |
| driving the new panel from a scratch site | it reported the installed entry using the scratch config, because the field answered a question it had not been asked |
| writing a panel for a second page | four CSS classes that page has never defined - the same fault, caught before it shipped this time |
| starting the recorder from PowerShell | it shut down **cleanly** when the console closed, so it read as a deliberate stop |
| re-scoping fourteen passwords | **four of them were DPAPI-encrypting an empty string** - the Reolinks, wrapping nothing |
| asking what the web app reads before arming it | `users.json` and the private key hardened to owner **plus Administrators, which SYSTEM is not** |
| reading an install that had worked | **a task query refused for permission, reported as a task that was not there** |
| a message explaining an error it had not read | *"you need an elevated console"* about a log-on entry, which needs none |
| checking the build with a grep for `error` | **five warnings**, on a project whose bar is none |
| using `Get-Process().Path` as an ownership test | it is not one - `GetOwner` returning access-denied is |
| moving the install to Program Files | a scheduled task stores an **absolute path**, so the entry silently named a directory that no longer existed |
| saving a camera card and reading the config back | **a control that rendered, styled and wired itself and was never sent** - the POST body is an explicit list, not a sweep |
| pointing a gated camera at a detector that could not start | nothing, and that is the finding: it recorded anyway, said why, and said it again in the summary |
| letting a detector die on purpose | **its last words were thrown away** - stderr snapshotted before it was drained, losing the one line that says why |
| measuring a drawn box against the wrong rectangle | **not a bug** - `getBoundingClientRect` reports the border box and an absolute child is placed against the padding box |
| running a real model against real cameras | **the frames were the wrong shape** - stretching 16:9 to a square model input cost up to 2.8x of a detection on the marginal scenes |
| a detector reporting 0.0s of CPU while plainly working | **a venv `python.exe` is a shim** that re-execs the base interpreter, so a filter on its path measures a process that does nothing |
| an import that failed on a host nobody had tried | **onnxruntime 1.29 wants a newer VC++ runtime than this 2020-vintage host has** - pin an older wheel before touching the machine |
| the site asking how to see it observing | **the tier was writing what it saw into every sidecar and surfacing it nowhere** - not the API, not the archive, not review |
| six cameras having recorded nothing since breakfast | **FFmpeg unreachable by the account both services run as** - and a heartbeat reporting all fourteen as watching, because arming is not detecting |
| asking who the FFmpeg check is really about | **the obvious check would have passed all morning** - it runs at a console, as the one account whose PATH has it |
| reading the machine PATH before writing it | `setx /M PATH "%PATH%;..."` would merge the **user** PATH into it and flatten every `%SystemRoot%` |
| making the recorder light amber | it decided start-from-stop off the **colour**, so a blind-but-running recorder would have offered to start a second one |
| printing where FFmpeg is next to a verdict about the recorder | **two copies, and it named the one the recorder never runs** |
| saving a camera card and reading back what the server said had changed | **the Record audio box was never sent** - so ticking it did nothing, and every unrelated save of that card silently switched audio off. The same fault as the `aiMode` select, three lines from the comment warning about it |
| making one more setting live and reading what the page then said about it | **both surfaces said "In force now" about a retention clock that will not be swept against for half an hour** - live and instant taken as one claim, and already wrong before the clip timings arrived |
| writing down where a clip timing's built-in value comes from | **a fourth copy of the post-roll**, in `ClipOptions`' own initialisers - agreeing with the other three today, which is the only state that copy is ever in until it is not |
| comparing two freshly parsed topic overrides | **a record with an array member compares it by reference**, so every reload would have reported a change nobody made, on every camera, for ever |
| making the segment length live and looking for who else reads the free-space floor | **`storage.minFreeGb` was live for the sweep and stale for the tier it pauses** - one setting, two readers, and the guard that exists for exactly this asks a question one step too narrow |
| taking the fact a design had named, and asking what it actually decides | **`Watching` is nearly the right fact and not the right one** - a site that configures a detector mid-run has the substream open and still cannot start the tier, so both surfaces would have said "in force now" about nothing at all |
| the site asking whether 469 GB/day included Blue Iris | **it was Open True View alone and it was six times too big** - the rate divides by a clock derived from the substream tier, and this site stopped keeping the substream two days earlier, so every figure since was the whole archive divided by the twelve hours of the August soak. Written into this file three times and read as a worsening trend |
| re-running the retention drill at the corrected rate, as the handover said to | **the rate was the smaller half of what was wrong with it** - the drill wrote a substream tier for every camera every day whatever the config said, and that is the tier the space pass sheds first. It was modelling a squeeze that costs a safety net, on a fleet with no safety net to lose. Same trap as the storage rate, one layer along: *a fixture that always supplies the tier being divided by - or sacrificed - cannot find out what happens when it is gone* |
| asking what the auth gate would do with a newly shared stylesheet | **the sign-in page would have rendered unstyled and said nothing** - a gated stylesheet is a 302 to the sign-in page, and a browser handed HTML where it asked for CSS discards it in silence. Invisible to anybody already signed in, which is everybody who would have tested it |
| adding `theme.js` and leaving it out of the allowlist on purpose | **the guard written one commit earlier caught it**, on the first asset the sign-in page acquired after it existed - which is the argument for inverting a guarantee rather than writing it down |
| computing the contrast ratios instead of asserting them | **`--line` is 1.4:1 on both the light and dark palettes**, against the 3:1 asked of an interface edge, and `--signal` is 3.92:1 on light. Pre-existing, recorded rather than quietly changed, and the sharpest argument for why a contrast theme is a requirement and not a fourth mood |
| setting this site's retention to 14 days and then looking for it in `log` | **it was not there** - the settings page wrote `retention-changed` and `config set` wrote nothing, so a clock lowered at the console left no trace at all. The entry the log most needs: the change is invisible until a sweep acts on it, and the footage that would date it is the footage it deleted |
| writing that warning, and asking what else deletes unexpired footage | **raising `storage.minFreeGb` does** - by the space pass rather than by age - and it got no warning. Different halves of `Retention.Sweep`, same consequence |
| a clean rebuild, after an incremental one said `0 Warning(s)` | **a CS8604 of my own** on a project whose bar is zero - `WebRootPath` is nullable. The same shape as the session that checked a build with a grep for `error` and hid five |
| asking what an installer would have to arm, and in what order | **a boot entry armed over no cameras is armed over nothing** - the guard that refuses one over passwords SYSTEM cannot open asks that of the fleet that exists when somebody installs, and a first install is the one state where there is nothing to refuse. Every camera added afterwards defaults to exactly the scope it would have refused |
| running the installer instead of reading it | **a `-Data` parameter for something the product does not let you choose** - config resolution's third rule is compiled in, so it changed only where the script *looked* while every command read the real path. Pointed at a scratch directory it "created" a config and moved the **live** site's footage root to a temp folder, and sailed past its own running-recorder refusal for the same reason |
| exercising the uninstaller's legal-hold refusal | **the footage root and the holds can come from two different sites** - one is read from the config and the other by running the installed build, so a stray `OPENTRUEVIEW_CONFIG` makes `-DeleteFootage` check one site and delete another's video |
| writing the installer's FFmpeg check the obvious way | **`config check` needs a config**, and a machine being installed for the first time has none - so the check that would have prevented the six-camera outage would have printed "could not read a verdict" on the only case that matters |
| two PowerShell variables four letters apart | **names are case-insensitive**, so `$probe` holding a page of output clobbered `$Probe` holding a path, and the next step tried to run the text as a command |
| asking what an updater would compare, and looking for where the installed version lives | **it was in the binaries all along and nothing read it** - the SDK has stamped the source commit into every publish since the first one, so the installed files have carried `1d5acb6` the whole time while every session re-derived that hash by hand into prose, where it was wrong three times |
| asking what that stamp says about a build made over uncommitted edits | **nothing, which makes it a claim rather than a version** - Source Link records whatever `HEAD` points at and says nothing about the working tree, so a deploy comparing installed `1d5acb6` against staged `1d5acb6` would report nothing to do while holding edits nobody had committed |
| putting that stamp on the machine panel, and then running the machine panel | **it could not see the recorder or the web app at all** - `TotalProcessorTime` is refused for another account's process and was the unguarded first line of the method, so both SYSTEM-owned processes were caught by a `catch` that reads "access denied" as "it exited". `machine` reported OpenTrueView at 1% of this host while measuring only the CLI that asked. Three neighbouring properties were already guarded for precisely this reason |
| reading the event log after a deploy, to see what the site had been doing with it | **the object detector panel had never said that a save needs a restart** - the site dropped a class from its list twice and was told only "Saved.", while `SubjectWindow` is built once when the run makes its plans. The console had been warning correctly all along, so it is one fact, two surfaces, and only one of them telling anybody - the same shape as `config set` not logging a retention change, with the surfaces swapped |
| wiring that message and then pressing the real Save button | **the endpoint answered perfectly and the page threw the answer away** - `saveAi` calls `loadAi()`, which replaces the panel's `innerHTML`, so a notice inserted before it vanishes in silence and looks exactly like the bug being fixed |
| counting every event slug against the files that write it, instead of checking one | **five entries the settings page records and the console never has** - camera added, removed, tuned, reordered, and the object detector configured. So a site administered from the console, which is the only way one can be administered before an account exists, left no trace of any of it. Same fault as `config set` not logging a retention change, found the day before and repaired for the storage keys alone. *Sweep the class rather than the instance, and the cheap way to sweep is to count* |
| moving that wording into one writer before it had a second caller | **the page interpolated a `List<string>` straight into the note**, so every `camera-tuned` entry it would ever have written read the name of a collection type where the change should be. Latent only because this site has never used the encoder panel |
| asking what a removed camera's folder does next | **the recorder goes on recording it and retention has just stopped sweeping it** - two decisions that are each correct and that compound into a tree nothing will ever expire. The settings page's confirmation said the reverse in as many words, *"Recording stops."*, and both surfaces advised deleting a folder by hand that cannot be deleted while the recorder holds its open clip |
| asking what else meets the log's own criterion, having counted slugs the day before | **disabling a camera was recorded on neither surface**, so the count that found five others could not find it - there was no slug to count. It is the entry that **outlives its own evidence**: a removed camera keeps its footage for ever, a disabled one is still configured and goes on being expired by a sweep nothing refills, so a fortnight later the log line is all that says the camera ever recorded. *A count finds drift; only the criterion finds symmetric silence* |
| splitting the settings page, then looking for who links into it | **`machine.html` has linked to `/settings.html#autostart` since that panel was built, and there has never been an element with that id** - so it landed at the top and scrolled nowhere, and looked like it worked because the panel was visible further down the slab. Tabs would have turned a merely imprecise link into one that shows the wrong panel, so the tab took the token the link and the CLI and the API already use |
| moving the log's card while splitting that page | **the "12 entries of 40" count was written to a span behind the modal backdrop** - updated only by `renderLog`, which only runs while the dialog is open, so it was written exclusively at the moments it could not be read, and kept a stale filter count afterwards. The oldest shape in this file, in miniature |
| the two spellings of that same edit, four lines apart in one file | **`config disable` said nothing about a running recorder and `config set <cam> enabled false` warned** - the one-fact-two-surfaces drift this project has now met three times, arriving between two verbs on one surface. The worse of the two to be silent on, because `disable` reads as an instruction that took effect and a running recorder goes on recording a camera that has just been disabled |
| asking a wall that draws part of the fleet to write the whole fleet's order | **`/api/cameras/order` takes a partial list as a prefix**, which is what lets `config order` send one id - and the wall renders enabled cameras only, so posting the whole of what it draws would sweep every disabled camera to the end of the fleet as a side effect of dragging one tile. Measured: slot 5 to slot 14, with nothing on screen saying so, and invisible for ever on this site because all fourteen cameras are enabled. The settings page never met it because that page draws every camera |
| going and reading which element `zoom.js` is bound to, before designing around it | **nothing, and that is the finding** - it is bound to `#zoomPic` inside the expanded dialog and has never been bound to a tile, so the wheel-and-drag conflict this file had warned about for a day did not exist. A minute of looking retired a design constraint; the real conflict is one element along, between a drag and the click that expands a tile |
| holding an arrow key down on the new control | **two requests rewriting `opentrueview.json` at once, and the second 500s** - every save endpoint does load-modify-save, so two of them can collide on the file or, worse, silently lose an update. Fixed where this feature caused it and deliberately *not* in the config writer: a retry there converts a loud refusal into a quiet lost update. **The writer itself was fixed the next day** - a lock rather than a retry, which is the row below |
| the line marked "should never fire", firing | **a queued save is the wall being legitimately ahead of the config**, and rebuilding on that difference threw away every move made while the first request was in the air. Three presses moved a tile three places and it came back one |
| taking the loud failure seriously enough to ask what the quiet one was | **two load-modify-saves that interleave both SUCCEED, and the second write wins whole** - so the sharing violation everybody saw was the survivable half, and the half nothing reported at all was a change vanishing while its own response cheerfully described it. The obvious repair - retry the replace, as `EventLog` already does for an append - is the one thing that must not be done here: it converts the loud failure into the silent one. Measured by racing it: **8 concurrent `config set` processes landed 1 change, and land 8 with a lock** |

The two smoke tests found their own: a query parameter with no default, and a monitoring page that
showed stale numbers when its server went away. **And the recording run on Linux found the machine
panel printing every mount point twice** — plus one thing that looked like a defect and was not,
which is written up under "The one thing that looked like a defect and was not" because chasing it
was still the right call.

**Everything else that has been asked for is in "The backlog" below**, with priorities as the
site gave them. That list is the product; the six items above are the next moves.

**Eight more arrived on 2026-08-23 and are at the top of that backlog, unprioritised**: a phone app
(view, history, legal hold), an update path with three modes, breaking up the settings page, a
sortable live wall, Home Assistant - which was asked for as research and has been researched -
themes, an installer and an uninstaller. **Read the paragraph above them before picking one**,
because they overlap three ways: the phone app and Home Assistant both want authentication for a
caller that is not a browser and a decision about exposure beyond loopback; the settings page and
the themes are the same seven `<style>` blocks; and the update path, the installer and the
uninstaller are one family that `deploy/deploy-build.ps1` is already two thirds of.

**Three of the eight are now built** - the installer and the uninstaller on 2026-08-23, and
**breaking up the settings page on 2026-08-24**, which is item 3 and is now seven tabs. That
leaves
the **update path** as the remaining member of that family, and it is a much easier item than it
was: the pre-flight, the stop-and-start ordering, the "everything checkable before the recorder
stops" rule and the verify-by-heartbeat ending now exist in **four** scripts under `deploy/` that
have all been run here, rather than in a paragraph. Most of the CSS overlap has been paid off too.

**And the update path was started on 2026-08-23**, which closes the two questions that had to come
before any of it: what is installed, and what would change. What remains of it is a decision about
where an update comes from rather than code — see item 2. **Four and a half left**: the phone app,
the update path's remaining decision, the sortable wall, Home Assistant, and the fun half of
themes.

**The phone app is the one with a design already decided**, and it is not a narrower wall: a list
of camera icons, one camera at a time, and the camera picked is what defines every clip and every
picture after it. Never an index, never several streams at once.

**How to run it, and where the evidence is.** For development, `dotnet run --project OpenTrueView.Web`
then http://127.0.0.1:5087, and `dotnet run --project OpenTrueView.Probe -- run` for the recorder. Add
`--urls https://127.0.0.1:5443` to serve it over TLS — the certificate makes itself, and `cert`
prints the fingerprint to check it against.

**But this site's own two processes are the published install at `C:\Program Files\OpenTrueView`**,
since 2026-08-22, and they should be started from there rather than with `dotnet run` — which
rebuilds on every invocation and only resolves from the repository root. Deploying a change to
them needs **an elevated console**, which is the price of the install being somewhere this
account cannot write:

**Do it with [`deploy/deploy-build.ps1`](deploy/deploy-build.ps1) rather than by hand**, written
2026-08-23 for exactly this and dry-run by default. Publish both projects into a staging folder
from an ordinary console first, then run one elevated command:

```
dotnet publish OpenTrueView.Probe -c Release -o <staging>
dotnet publish OpenTrueView.Web   -c Release -o <staging>

    (elevated)
    powershell.exe -NoProfile -ExecutionPolicy Bypass ^
      -File "...\deploy\deploy-build.ps1" -Staging "<staging>" [-Apply]
```

It exists because the by-hand version is six commands typed while the property is not being
recorded, and because the ordering is the difficult part rather than the copying. It self-tests
the staged build **before** it stops anything, keeps the old install at
`C:\Program Files\OpenTrueView.previous` so there is a way back, stops the recorder with a
`recorder.stop` file and waits for the heartbeat to go, mirrors the staged build in, restarts both
through their scheduled tasks, and then **verifies by reading the new heartbeat** - `LiveTunables`,
the armed count, the detecting count, and whether the web app read the account store rather than
offering to create a first administrator. It says how many seconds the property was not recorded.

**On a machine that has no install yet, that script is the wrong one** - it refuses, deliberately,
because replacing an install and creating one are different jobs and only the first needs a way
back. [`deploy/install.ps1`](deploy/install.ps1) is the other one, and it takes the same staging
folder:

```
    (elevated)
    powershell.exe -NoProfile -ExecutionPolicy Bypass ^
      -File "...\deploy\install.ps1" ^
      -Staging "<staging>" -Footage V:\OpenTrueView [-Autostart logon|boot] [-Apply]
```

It will not choose the camera password scope, the boot variant or the first administrator, and it
verifies with `config check` from the build it just installed rather than reporting that the copy
worked. [`deploy/uninstall.ps1`](deploy/uninstall.ps1) takes it off again, keeps the footage unless
told otherwise, and refuses to delete any that is on legal hold.

The by-hand equivalent, if the script is ever not the answer:

```
dotnet publish OpenTrueView.Probe -c Release -o "C:\Program Files\OpenTrueView"
dotnet publish OpenTrueView.Web   -c Release -o "C:\Program Files\OpenTrueView"
```

with **both stopped first** — a running program's DLLs cannot be overwritten, and the publish
fails with the same MSB3021 an ordinary build used to. Stop the recorder with the panel or a
`recorder.stop` file, never a kill. Start it again with the light in the menu bar, `/machine.html`,
or `schtasks /run "OpenTrueView recorder"`; **starting it from a terminal or from PowerShell's
`Start-Process` gets a recorder that dies with that console.**

**And on the Linux box, which exists on this host as of 2026-08-21.** `wsl -d Ubuntu` gets a shell
on `192.168.20.19`; OpenTrueView is installed at `/opt/opentrueview`, its config at `/etc/opentrueview`, and it
runs as the `opentrueview` service user. Rebuild and reinstall it with:

```
dotnet publish OpenTrueView.Probe -r linux-x64 --self-contained false
dotnet publish OpenTrueView.Web   -r linux-x64 --self-contained false
wsl -d Ubuntu -u root -- cp -r /mnt/c/.../publish/. /opt/opentrueview/   # then chmod +x the two apphosts
```

**Install it onto ext4 and never leave it on `/mnt/c`** — DrvFs carries no Unix permissions, so the
0600 that protects `users.json` and the certificate's private key would silently mean nothing, and
the self-test check for it would be testing the mount rather than the code. Same reason `/tmp` is
where its scratch files go. [`deploy/systemd/README.md`](deploy/systemd/README.md) is the real
install.

**Testing against the fleet without touching the site.** Copy `opentrueview.json` somewhere scratch,
point `OPENTRUEVIEW_CONFIG` at the copy and `config set storage.root` at a scratch folder, and the
real recorder runs against the real cameras while writing nothing into `V:\OpenTrueView` and no
accounts into `C:\ProgramData`. That is how today's live verification was done, and it is worth
doing that way — the archive on `V:` is real footage of a real property. **`users.json`, `web-cert.pfx` and
`events.jsonl` all follow the config**, so pointing `OPENTRUEVIEW_CONFIG` at a scratch copy also gives
a scratch account store, a scratch certificate, a scratch event log and a scratch clock history;
`users --path`, `cert --path` and `log --path` say which files an invocation is really using, the
same way `config path` does. **`OPENTRUEVIEW_CONFIG` aims the web app too**, which is the only way to
exercise the pages without creating an account on the live site — that first administrator is the
site's to choose, and it is still not created. Set the variable in the environment that launches
`OpenTrueView.Web` and the sign-in page names the account store it read, which is how to check it took. The soak's own measurements are kept in [`soak-2026-08-19/`](soak-2026-08-19/README.md) —
a sample a minute, the run's log with the routine traffic stripped, and the closing per-camera
tally — because the storage sizing, the audit's grace period and the Reolink packet flood are all
argued from numbers in there.

**Four things to be careful about:**

- ~~Nothing has been soak-tested beyond a couple of minutes.~~ **Soaked for twelve hours overnight
  2026-08-19/20 and it held** — clean shutdown, nothing leaked, every camera within one segment of
  perfect rotation, 45 error lines in the whole run and all of them in the first second.
  ~~What is still untested is retention actually deleting something.~~ **Exercised 2026-08-20**
  against a tree of backdated day folders - both clocks, and the space pass that had never run
  anywhere - and it found a bug in the dry run while it was there. See "Retention, finally
  exercised". What no drill can cover is retention deleting *this site's own* footage, and only
  a fortnight of running provides that.
- **The site does not have room for its own retention policy, but it is closer than this file said
  until 2026-08-23.** At the **~80 GB/day** it actually writes under motion-only recording, 30 days
  of clips wants about **2.9 TB** against 1.58 TB free — full in about 20 days. The 189 GB/day
  below is the *soak-era* figure and is correct for the period it measured, when the substream was
  still being kept; the 469 GB/day this file carried for two days is not, and is written up under
  "The storage rate was measured against a clock that had stopped". This is a policy decision, not
  a bug. **First lever pulled 2026-08-20: post-roll 30s → 10s** (see below), and `retention
  --drill` puts the whole thing beyond argument: re-run at this fleet's own rate on 2026-08-23 it
  fills on **day 15** and settles at **15 days of clips**, with 14 days fitting against the 30
  written down. **And nothing expendable is shed on the way** - this fleet keeps no substream, so
  every folder the space pass takes is motion clips. See "And the same trap was in the retention
  drill, one layer along".
- **Reolink cameras leak RTSP sessions continuously, and it corrupts anything that does not defend
  against it.** Not only on reconnect, as first written up: `cam-32` pushed **15.7 million foreign
  RTP packets** down one twelve-hour session during the soak, about 364 a second, start to finish.
  Found 2026-08-19 and handled in `RtspClient` by locking onto one SSRC and always
  sending TEARDOWN. It is the sharpest edge on this fleet — read "Reolink replays stale
  sessions" below before touching the streaming path.
- **Six cameras still need their encoder set by hand**, in their own web UIs: the four Reolinks
  refuse ONVIF encoder writes outright, `.45` stores them without applying them, and `.27`
  clamps. `config tune --verify` and the health page's `--wire` check both name them correctly;
  nothing in OpenTrueView can fix them. Since 2026-08-20 the health page carries a link straight to
  each camera's own UI, which is where all six of those have to be done — along with `.26`'s
  sensitivity, `.23`'s detection zone and the Reolinks' clocks.

**Still true and still unfixed from earlier sessions:** `.17` is on a trivial default password that
travels in URLs, it is the one camera with real person/vehicle classification, and its ONVIF event
service has now refused **every one of ~700 subscription attempts** across a twelve-hour run. It
wants a power cycle before anything else is concluded about it. (Camera clocks were on this list
from the first day and came off it on 2026-08-20 - see "The clocks, fixed".)
is on a trivial default password that travels in URLs, it is the one camera with real
person/vehicle classification, and its ONVIF event service has now refused **every one of ~700
subscription attempts** across a twelve-hour run. It wants a power cycle before anything else is
concluded about it.

## The backlog

Requested 2026-08-20, priorities as given. This is the product wish-list; the numbered list above
is what is next *now*. Each item carries a note on the seam it plugs into or the constraint that
already shapes it, because on this project most of the work in any feature turns out to be
something already written down somewhere in this file.

### Asked for 2026-08-23, and not yet prioritised

Eight, in the order the site gave them. **No priority was assigned to them and none is invented
here** - the High/Medium/Low sections below carry the site's own ordering from 2026-08-20, and
these have not been placed in it. What each item *does* carry is what this codebase already
decides about it, which on four of them is most of the design.

**They are not eight independent items**, and the overlaps are worth reading before picking one:

- the **phone app**, **Home Assistant**, and any off-site access at all meet the same two missing
  pieces - **a way for a caller that is not a browser to authenticate**, and **a decision about
  exposure beyond loopback**;
- **breaking up the settings page** and **theming** it are the same file, seven times over, so
  whichever is done first should leave the CSS in a state the other can use;
- and the **update path**, the **installer** and the **uninstaller** are one family sharing the
  same pre-flight, the same stop-and-start ordering, and the same rule that everything checkable
  is checked before the recorder stops. `deploy/deploy-build.ps1` is already two thirds of all
  three.

#### 1. A phone app: view, history, legal hold

**Start by deciding whether it is an app at all**, because the honest first answer is a **PWA** -
the pages exist, they are already role-aware through `session.js`, and legal hold is already an
operator's button. A native pair costs two more codebases, an Apple developer account and a
release process, on a product whose whole shape is zero dependencies and one implementation of
everything. The case *for* native is push notification of motion, which nothing here has asked
for yet and which is the only thing a PWA genuinely cannot do well on iOS.

**The site said what the phone is, and it is not the wall.** Instructed 2026-08-23, and it
decides the architecture rather than the styling: **a list of camera icons, and one camera at a
time.** Tap a camera, then watch it live or look at its history. **No index, and never several
streams playing at once** - the camera picked is what defines every clip and every picture on the
screen after it.

**So the wall does not reflow into this.** Its premise is fourteen things at once and the phone's
premise is one thing at a time, which is a different page rather than a narrower one. That is
worth saying plainly because "make the wall responsive" is the obvious reading of "phone app" and
it is the wrong one.

**And it is right for reasons this file has already measured, not only as a preference.** All
fourteen tiles live cost 9.1% of one core *on the server* and add an RTSP session per camera to a
fleet already carrying up to five - and that is the easy end. On the phone it is fourteen
decoders, fourteen sockets and a cellular link, on a device that will drop to stills and look
broken. One camera at a time keeps the cost of a viewer at exactly one session.

**The icon list already exists and is deliberately not a live picture.** `ClipIndex.Poster` gives
the newest clip's thumbnail per camera from two directory listings and no camera traffic at all -
it was built for the archive's camera filter strip, for the reason that drawing that strip must
not put fourteen requests on a fleet that is also recording. That argument is stronger on a phone,
not weaker, and it means the list costs nothing before anybody has chosen anything.

**After the pick, the filter is a query the API already answers.** `ClipIndex.Query` takes a
camera, `/api/clips` already filters by one, `FootageCalendar` already knows which days that
camera has footage for, and the review page already takes a camera. So this is an information
architecture rather than a new back end - which is the reason it can be a PWA at all.

Four things this project already knows that shape it:

- **The gate is not the app, it is remote access.** The wall is loopback-bound and refuses plain
  HTTP anywhere else; next-step 6 is putting it on the property network, and a phone off the
  property is a further step again - a VPN, or a port forward and a certificate somebody's phone
  will trust. Self-signed is the problem here rather than an inconvenience: a phone gives a much
  worse click-through story than a desktop browser, and this file's whole position on the
  fingerprint is that it must be compared out of band. **Decide the exposure before writing an
  app**, or the app is a client for something unreachable.
- **Live video on an iPhone needs one specific line.** iPhone Safari had no Media Source at all
  until **iOS 17.1**, which shipped `ManagedMediaSource` - API-compatible with MSE, which is what
  `index.html` already drives. But it **only activates when `disableRemotePlayback` is set true on
  the video element** (or an AirPlay `<source>` alternative is supplied); without that,
  `sourceopen` never fires. That is a wall of fourteen tiles that silently never start, on the one
  device the feature is being built for, with nothing in the console saying why - so it belongs in
  the code before anybody tests on a phone and concludes HEVC is the problem. The stills layer
  underneath means it degrades rather than breaks, which is exactly why it would go unnoticed.
- **The archive and review pages are the "history" half and they already work off `ClipIndex`**;
  what they are not is laid out for a phone. The review timeline is a wheel-and-drag instrument
  and wants a touch story of its own, and `zoom.js` is written against pointer events rather than
  touch gestures.
- **A hold from a phone is `POST /api/clips/hold` and is already operator-only**, and it already
  records who placed it. Nothing new is needed there beyond authentication.

#### 2. An update path: automatic, ask the owner, or never  -  STARTED 2026-08-23

**The two questions an updater has to answer before it can do anything are now answered**, and they
were the ones nothing could answer: *what is installed* and *what would change*. Every build states
the commit it came from, the recorder states its own in the heartbeat, and `deploy-build.ps1` reads
both off the files and lists the commits going in. See "The install has always known which build it
is" near the top of this file.

**What is left is the part that needs a decision rather than code, and it should be put to the site
first: where would an update come from?** This repository is local with no remote, there is no
release channel and no code signing, and this entry already says signature verification "is not a
nicety on that path, it is the whole of its safety". An updater built before that is answered is a
scheduled task running as SYSTEM with write access to `C:\Program Files` and nothing trustworthy to
fetch — which is a liability wearing a feature's clothes, and is exactly the shape this file keeps
recording. **The three modes are the easy half.**


**Three modes as asked, and the default has to be one of the last two.** An NVR that updates
itself unattended at four in the morning is the failure this file keeps meeting in other forms -
an install that looks identical to no install - except self-inflicted and fleet-wide.

The constraints are already written down and they are unusually specific for something unbuilt:

- **Updating means not recording**, because you cannot overwrite a running program. The recorder
  must be stopped with a stop file and never killed - a clean stop closes open clips and writes
  their sidecars, and a kill has cost this site eleven clips' trigger positions across two
  incidents. The rename migration is the measured precedent: **about 90 seconds of not recording**,
  end to end, and 2 seconds of that was the stop.
- **It needs elevation**, because the install is `C:\Program Files\OpenTrueView` and is read-only to
  the account both processes run as. So the updater is a scheduled task as SYSTEM, or a service -
  and that is a program with write access to the install, running as SYSTEM, fetching code from
  the internet. **Signature verification is not a nicety on that path, it is the whole of its
  safety.** There is no code signing today and no release channel; both are part of this item
  rather than assumed around it.
- **The self-test is the gate, and it is already the right shape.**
  `deploy/migrate-to-opentrueview.ps1` copies a **staged build that has already been self-tested**
  rather than publishing inside the elevated step, and checks everything checkable *before*
  stopping the recorder. An update that cannot pass `selftest` on the target machine should never
  reach the install directory, and one that fails afterwards should be able to put the previous
  publish back - which means keeping it.
- **What it must check before it starts** is the same list the migration ran: FFmpeg resolvable by
  the account that records, the config readable, the footage root writable, and the boot entries
  still naming a path that exists. A scheduled task stores an **absolute path**, so an update that
  moves anything must re-point it - that has bitten once already.
- **Ask-the-owner needs somewhere to ask.** The natural surface is the settings page, beside the
  recorder controls, and the natural record is the event log, which already carries every other
  change to the site. An update applied is exactly the kind of fact that is hard to reconstruct
  afterwards, which is the test that decides what belongs in that log.

#### 3. Break up the settings page  -  BUILT 2026-08-24

**Done - seven tabs. See "The settings page is seven tabs" near the top of this file** for what it
cost, the measurement that justified it (cameras is **87%** of the page and accounts is 1.6%), the
`[hidden]` trap that was already disarmed by a fix written for the wall three days earlier, and the
`machine.html` link to `#autostart` that turned out never to have worked. The three constraints
below were the right three and every one of them is honoured; they are kept because they are the
reasons it looks as it does.

It is one slab: storage, retention, site defaults, fourteen camera cards, accounts, the object
detector, autostart, and the log dialog. Tabs, or a sidebar - the shape is a judgement, and three
things constrain it rather than the choice being free:

- **`/settings.html#log` is a documented deep link** and `/log.html` redirects to it, so whatever
  is built must still open the log from a hash. Any tab scheme wants the hash to select the tab.
- **The camera cards are most of the page**, so "cameras" is the tab that has to be good; the rest
  are one panel each. Fourteen cards is already a lot of scrolling before anybody has changed
  anything, and this is the page where a save costs a running NVR something.
- **Two traps live in this file specifically.** No backticks in a `data-info` attribute - one has
  ended the template literal the cards are built in **twice**, in consecutive sessions, and the
  symptom is *no cameras at all*. And a class that means "styled like the rest of the site"
  silently means nothing on a page that never defined it - `.save`, `.ghost`, `.note` and `.alarm`
  have each done that here. Count the cards after the change; do not read the diff and assume.

**The CSS half of the overlap with item 6 is done**, as of 2026-08-23: the palette is in
`wwwroot/theme.css` rather than in this page's `<style>` block, so breaking the page up no longer
means deciding what happens to twenty-one copies of a dozen tokens. What is still in this page's
own block is what is genuinely this page's - its layout, its cards, its dialogs - which is the
part a tab scheme has to reorganise anyway. **The count to run afterwards is 14 cards and ~335
inputs**, which is what it renders today.

#### 4. A sortable live wall  -  BUILT 2026-08-24

**Done, and the first of the two answers below was the one taken.** See "The wall can be
rearranged" near the top of this file for what it cost - the sharpest part being that
`/api/cameras/order` takes a partial list as a **prefix** while the wall draws enabled cameras
only, so posting the whole of what it draws would have swept every disabled camera to the end of
the fleet, silently and invisibly on a site where nothing is disabled.

**And the conflict this entry warned about was not there.** `zoom.js` is bound to `#zoomPic`
inside the expanded dialog and has never been bound to a tile, so wheel-over-tile and
drag-over-tile were already nobody's gesture - worth going and looking at rather than reasoning
about. The real conflict is one element along, between a drag and the click that expands a tile,
and it is settled by a mode rather than by a distance threshold.

**Grouping is still not built**, for the reason the last paragraph gives.


**The order already exists and there must not be a second one.** `config order` moves entries in
the one camera list, and the wall, the archive, the review picker, the health page and `config
list` all render that list without sorting it - which is a rule with teeth, because `config list`
broke it once by ordering by id and disagreed with five surfaces invisibly.

So this is a design decision rather than a feature, and it has exactly two honest answers:

- **Drag-to-reorder on the wall that writes the same list** - `POST /api/cameras/order` already
  exists and already takes a partial list. A second surface, one fact, and every other page
  follows the drag. This is the answer that fits everything else here.
- **A per-viewer arrangement stored in that browser** - defensible *only* for the wall, because a
  wall is a way of looking rather than an order of record, and only if it is plainly a personal
  view and is never written back. The moment it is shared or persisted server-side it is the
  second source of truth this project already paid to remove.

What must not happen is a sort that lives in the wall's JavaScript and disagrees with the archive.
Worth deciding at the same time: **grouping** was raised and deliberately not built when ordering
was - fourteen tiles is a page, forty would want headers, and that is a layout question rather
than an ordering one.

#### 5. Home Assistant integration - research

**Researched 2026-08-23, and the shape is clearer than expected.** What follows is what the
research found; what is *not* decided is which of the three routes this project takes, which is
the actual open question.

**The dominant pattern for a self-hosted NVR is MQTT with Home Assistant's discovery topics** -
Frigate is the reference implementation and the thing any site will compare this to. The NVR
publishes a retained `homeassistant/binary_sensor/<id>/config` per entity, then publishes state,
and HA creates the entities by itself with nothing typed by anybody. Motion becomes a
`binary_sensor`, and automations key off it.

**What OpenTrueView would publish is events and facts, not video.** Home Assistant already talks
RTSP and ONVIF to cameras directly and does not need this product for a picture. What it cannot
get anywhere else is what *this* system knows: motion with the trigger source, the object tier's
subject label, a clip id with its thumbnail, recorder up or down, cameras armed but **not
detecting**, GB/day, free space against the floor, and legal holds. The heartbeat and
`RecordingState` already compute exactly that and expose it to nothing but the pages.

Three routes, and the trade is one this project has made twice before:

| | what it costs |
|---|---|
| **An MQTT client in the recorder** | there is none in the framework. `MQTTnet` is MIT, so the objection is the **zero-NuGet line** rather than the licence - and MQTT 3.1.1 publish is a small binary protocol, comparable to the SOAP, RTSP, SNTP and DPAPI work already hand-rolled here. Gains discovery, retained state, and the pattern every HA user expects |
| **HA webhooks over HTTPS** | **no dependency at all** - one `HttpClient` POST per event to `/api/webhook/<id>`. Gains triggers, loses discovery and entity state, so sensors would have to be configured by hand |
| **A custom component, shipped as a protocol rather than as code** | exactly the arrangement the object tier already has: OpenTrueView exposes an API and the site installs a Python component from HACS. The honest fit for a product that ships no runtime it does not need - and it needs the same missing piece the phone app does |

~~**That missing piece is the thing to build first whichever route wins: authentication for a caller
that is not a browser.**~~ **Built 2026-08-25** - API tokens, exactly the shape this paragraph
asked for: long-lived, role-capped, revocable, recorded in the event log both ways, and
deliberately *not* on the security stamp so a password change cannot kill an integration. See "A
caller that is not a browser can authenticate now" at the top. `users token add <name>
home-assistant viewer` is the working first step for any of the three routes.

Also worth knowing before anybody starts: **the four Reolinks publish no ONVIF events at all, and
eight of fourteen cameras cannot be relied on to report their own motion**, so an integration that
forwarded camera-side events would cover six cameras. Forwarding **OpenTrueView's own** triggers is
the thing worth exposing, and it is the reason this is worth more than pointing HA at the cameras.

#### 6. Themes: light, dark, high contrast - and the fun ones

Asked for 2026-08-23, after the five above: light, dark, a contrast theme, **and room for
something with character - techy, sci-fi**. The mechanism for it is already built and dormant on
every page; the shape of the CSS is the reason this is not a small job anyway.

**The switch is nearly free, because the hook is already on every page.** Each page carries
`:root[data-theme="dark"]` beside a `@media (prefers-color-scheme: dark)` block, so the pages
already follow the operating system's preference **and** already honour a forced theme - and
**nothing anywhere writes that attribute.** There is no control, in any page or in `session.js`.
A manual light/dark switch is therefore an attribute, a `localStorage` key and a control in the
menu bar, next to the recorder light.

~~**What is actually in the way is that the palette is written down twenty-one times.**~~ **Done
2026-08-23: it is written down once, in `wwwroot/theme.css`.** Until then seven pages carried their
own `<style>` block, each stating the same dozen tokens three times over - light, the media query,
the forced-dark attribute - plus three more copies of `--live` in `session.js`, and there was **no
`.css` file in `wwwroot` at all**. Adding themes would have multiplied twenty-one by the number of
themes, on a project whose hardest-won lesson is that **a value written down twice will eventually
disagree with itself, invisibly, because each copy is right where it is read**.

**They had not drifted, which is the only reason this was a tidy-up rather than a bug hunt** -
every light palette byte-identical except `--tile`, which the five pages with video tiles carry and
`login` and `settings` do not, a real difference rather than a mistake. The pleasant version of the
problem, fixed before it became the other one. See "One palette, in one file" below for what it
cost and the trap it nearly shipped with.

~~**So the switch really is nearly free now**~~ **- and it was built the same day.** A `<select>`
in the menu bar with **System / Light / Dark / High contrast**, the choice in `localStorage` per
browser, and `theme.js` applying it in `<head>` so there is no flash and the sign-in page honours
it too. **The high-contrast theme is measured rather than asserted** - 19.68:1 body text, 4.33:1
interface edges - and measuring it found that the ordinary light and dark palettes do not meet the
3:1 asked of an edge. See "And then the switch" above.

**What is left of this item is the fun one**, which was asked for as *room for something with
character - techy, sci-fi*. Nothing structural is in the way now: it is one more
`:root[data-theme="..."]` block in `theme.css` and one more entry in `CHOICES` in `theme.js`. The
constraints below are what it has to respect, and the first is absolute.

Four things a theme feature has to get right here, and the first is the one with teeth:

- **A theme may never touch the picture.** No tint, filter, scanline or CRT curve over video, no
  themed overlay on a frame, and nothing that changes what a recorded pixel looks like. This is an
  evidence viewer: it already refuses to interpolate a magnified frame past 3x because inventing
  detail is the one thing it must not do, and a sci-fi theme that greens the footage is the same
  fault wearing a nicer coat. **Chrome only** - and that constraint is what makes the fun themes
  safe rather than what stops them.
- **The recording states must stay four states.** REC, watching, not detecting and not recording
  are read at a glance off colour, and the menu-bar light is deliberately green / grey / amber with
  **no red anywhere in it**. A theme that flattens amber into orange-ish or drops `--live` for
  something prettier takes the distinction with it - and "not detecting" cost this site six cameras
  for six hours before it could be said at all. `--live` used to be defined in `session.js`, in all
  three theme states; it is in `theme.css` with the rest of the palette now, and `theme.css` says
  in those words that all four states must stay separable in any theme added to it.
- **Contrast is a requirement, not a palette.** A high-contrast theme means measured ratios - 4.5:1
  for body text, 3:1 for large text and interface edges - and it has to hold on the pages where
  text sits over video and thumbnails, which is where the current palettes are least tested. It is
  also the theme most likely to be somebody's only usable option, so it is the one to build second
  rather than last.
- **Where the choice lives is a decision.** Per browser in `localStorage` is right for a preference
  about looking, matches how the wall already remembers what this machine cannot decode, and needs
  no schema. Per account survives a new phone and would ride on `Users`. Per browser first; do not
  do both.

**And one thing to know before anybody adds a typeface to a theme.** The pages already pull Saira
and IBM Plex from `fonts.googleapis.com`, so they have an external dependency today - fine on this
host, which has egress, and not fine on an isolated network or a site that blocks it. A theme that
adds more remote fonts multiplies that, and every theme should fall back to a system stack rather
than to whatever the browser picks by default.

#### 7. An installer  -  BUILT 2026-08-23

**Done - [`deploy/install.ps1`](deploy/install.ps1). See "An installer and an uninstaller" near
the top of this file for what it does, the three things it refuses to decide, and the two bugs
running it found.** The table below is the reasoning it was built from and every row of it is in
the script; it is kept because those are the reasons the script looks as it does.

**One thing about it is unexercised and worth knowing**: the create-a-config branch is dry run
only on this host, because this host has a site and the script correctly refuses to install over
one. Everything else - the preconditions, the self-test of the staged build, the FFmpeg check and
both refusals - was driven against this machine.


**Every step of that prose has cost this site something at least once**, which is the whole
argument for the item - the list below is not a design, it is this file's own scar tissue in
order:

| step | what it cost when it was got wrong |
|---|---|
| publish **both** projects into one folder | a web app whose `wwwroot` did not come with it binds its port and answers 404 for every page |
| **no config inside the install** | rule 2 of config resolution must fall through, because a scheduled task cannot set an environment variable. A stray `opentrueview.json` there silently aims the recorder at it |
| the camera password **scope** | `dpapi-user` cannot be read by SYSTEM, so a boot entry gives fourteen skips, *"Nothing left to record"*, exit 1, no heartbeat and a grey light - **an install indistinguishable from no install** |
| `autostart --install`, run **from the install directory** | an entry is built from the executable beside it and a task stores an **absolute** path; an earlier move left one naming a directory that no longer existed, and Task Scheduler called it healthy |
| `autostart --grant-system` | SYSTEM is neither the owner nor an Administrator, so without it the web app finds no accounts and offers to create a first administrator on a site that already has one |
| FFmpeg on the **machine** PATH | six cameras recorded nothing for six hours. And write the registry value directly preserving `REG_EXPAND_SZ` - **never `setx /M`**, which merges the user PATH in and flattens every `%SystemRoot%` |
| a footage root off `C:` | `StorageTarget` validates by **writing a file**, because inspecting permissions proves nothing |

**Three things it must not do**, and they are what stops an installer becoming a liability:

- **It must not choose the password scope or the boot variant.** Those are the site's - one widens
  ten credentials to anything running on the host, the other settles whether the property is
  recorded after a power cut with nobody logged in. `autostart --install` already refuses rather
  than guessing, and an installer must inherit that refusal rather than paper over it.
- **It must not create the first administrator.** That account is the site's to choose, and the
  first-run form is loopback-only by construction.
- **It must verify at the end rather than report success**, the way `deploy-build.ps1` does:
  heartbeat present, armed and detecting counts, the web app reading the account store. "The copy
  succeeded" is not evidence that anything records.

**Shape**: a PowerShell script beside the other two is the honest fit - both of those have now been
executed here, an MSI is a new toolchain, and nothing about this product wants a wizard. Make it
idempotent, the way `config add` refreshes a camera in place rather than duplicating it.

#### 8. An uninstaller, and the one hard decision in it  -  BUILT 2026-08-23

**Done - [`deploy/uninstall.ps1`](deploy/uninstall.ps1).** Everything below is what it does, and
the hard decision was resolved the way this entry proposed: keeping the footage is the default,
deleting it is a separate flag, and that flag **refuses while anything is on legal hold**. That
refusal was driven against a scratch site with a real hold on it, which is the branch nothing else
would ever have run.

**And it found something this entry did not anticipate**: the footage root is read from the config
while the legal holds are read by running the installed build, so a stray `OPENTRUEVIEW_CONFIG` or
a stray `opentrueview.json` in the working directory makes `-DeleteFootage` check one site for
holds and delete another site's video. Both are refusals now. See the section near the top.


**The ordering is already established** by the migration script and is not the difficulty: remove
the boot entries **first**, so nothing restarts onto paths that are about to vanish; stop the
recorder with a **stop file** and never a kill; then remove.

**The difficulty is the footage, and it is a genuine one.** This site holds 236 GB of real
evidence of a real property, some of it under legal hold. So:

- **Keeping it is the default, and deleting it is a separate explicit flag.** Removing software
  must not remove evidence as a side effect - the same rule `config remove` already follows, where
  removing a camera keeps its footage and the confirmation says so.
- **A delete must refuse while anything is on legal hold**, naming every held clip. `Holds` already
  knows which they are, and a hold is a promise made to somebody outside this system.
- **The event log is the other thing not to bin quietly.** It is the record of who did what to this
  site, and an uninstaller that erases the audit trail is a convenience for exactly the wrong
  person. Keep it, or export it and say where it went.

Two smaller judgements worth writing down now: the **FFmpeg PATH entry** should be left alone,
because an uninstaller cannot know whether it put it there and other things may depend on it; and
`C:\CamWatch-AI` is **not its business** - the object detector is outside the product by design,
which is the whole point of shipping no model and no runtime.

**Installer, updater and uninstaller are one family.** They share the same pre-flight, the same
stop-and-start ordering, and the same rule that everything checkable is checked before the
recorder stops. Item 2 is the updater; whoever builds any one of the three should look at
`deploy-build.ps1` first, because it is already two thirds of all of them.

### High

~~**Legal hold: mark a clip undeletable.**~~ **Done 2026-08-20 - see "Legal hold".** The design
decision below went the second way: held footage stays where it is and retention takes a per-file
path for the few folders that contain a hold. What follows is the reasoning as it stood.

**Legal hold: mark a clip undeletable.** Protects footage that matters for a future claim, and it
is the legitimate exception to the standing rule that holding more than the written policy is a
discovery problem. Two things make it harder than a flag:

- It has to be honoured by **both** halves of `Retention.Sweep`, and the space pass is the one
  that matters. Per `retention --drill`, this site fills on day 15 and the space pass is the
  policy actually in force from then on - so a hold that only blocked age expiry would protect
  nothing here.
- Retention deletes **whole directories**, which is the property the entire storage design rests
  on ("expiry is a directory listing, not a walk of every file's timestamp across several
  terabytes"). One held clip inside a day folder breaks that. The real design decision is whether
  a held clip *moves* out of the day tree into a `hold/` folder, or whether retention learns a
  slower per-file path for the days that contain one. Moving it is cheaper and makes the hold
  visible on disk; it also means the clip stops being where the archive expects it, so
  `ClipIndex` has to learn about it either way.

~~**User management.**~~ **Done 2026-08-20 - see "User management".** Viewer / operator / admin,
cookie authentication, PBKDF2 from the framework, **no new dependency**. The reasoning below stood
up: the split fell exactly where it was predicted to, along the line between reading footage and
changing how the site is run. What follows is the case as it was made.

**User management.** This is the gate on ever exposing the web app at all: `OpenTrueView.Web` is bound
to **loopback deliberately** (next-step 16) precisely because there is no authentication, and it
edits where footage is written and lists the camera inventory. Nothing about remote access,
webserver settings or logging-who-did-what can honestly land before it.

Buildable without breaking the zero-NuGet line: cookie authentication is in ASP.NET Core itself and
`Rfc2898DeriveBytes` is in the framework, so no package is needed. Wants at least viewer /
operator / admin, because the settings page can change the storage root and enter camera passwords
and the review page cannot.

### Medium

~~**Export to MP4 for insurance or the police.**~~ **Done 2026-08-20 - see "Export".** All three
things it had to get right were the right three, and the gap one turned out to be much the most
important. It also found a recorder bug on `.17` - see "cam-17's parameter sets grow without
bound". What follows is the case as it was made.

**Export to MP4 for insurance or the police.** The recorder already writes fragmented MP4 that
remuxes cleanly, and FFmpeg as a subprocess is permitted (linking is not), so a trim-and-remux
export is close to free and stays inside the no-transcode rule. Three things it has to get right:
spanning segment boundaries (`ContinuousIndex` already knows where the gaps are, and a gap must
never be silently closed up); carrying the evidentiary metadata - camera, wall-clock start and end,
what triggered it; and deciding what to do for a recipient who cannot decode HEVC, which is ten of
the fourteen cameras. That last one is the only place a transcode could be justified, and it is a
decision rather than a detail. Pairs with the legal hold: the export is what gets handed over, the
hold is what stops the original expiring.

~~**Record audio.**~~ **Done 2026-08-21 - see "Recording audio".** The survey below was right
about everything and the build confirmed it: three codecs rather than one, three cameras with no
track at all, and cam-23 declaring a rate the standard contradicts. **The backlog is now empty of
code.** What follows is the case as it stood.

**Record audio.** The Dahua units already return fully populated G.711 `AudioEncoderConfiguration`,
so audio is live on them whether or not it is recorded. **Off by default and per-camera opt-in** -
several states are two-party consent and it is a larger legal exposure than video, which is already
written into the operational cautions. Technically it is a second RTP track through the
depacketiser and a second track in `Fmp4Writer`'s `moov`/`moof`, which is real work; G.711 itself
is trivial and carries no codec-licensing question.

### What the cameras actually offer, asked on the wire

`Sdp.Parse` has always read every media section and everything above it has always taken the video
one and dropped the rest. `stream` now reports what else was there, which is the same standing rule
this fleet has enforced four times already: **ONVIF is a statement of intent and the SDP is what is
about to arrive.** Surveyed 2026-08-21, substream unless noted:

| Camera | audio offered | |
|---|---|---|
| `.24 .26 .29 .30` | **PCMA 8000** | G.711 A-law, as the paragraph above assumed |
| `.17` | **PCMU 8000** | G.711 µ-law |
| `.23` | **PCMU 16000** | see below |
| `.20 .25 .31 .32` | **MPEG4-GENERIC 16000** | AAC. Not G.711 at all |
| `.22` | **none on the substream, PCMU 8000 on the main stream** | |
| `.21 .27 .45` | **none on either stream** | |

**Three things follow that the backlog line did not know:**

**1. It is three codecs, not one.** The four Reolinks send **AAC**, which needs RFC 3640 AU headers
in the depacketiser and an `mp4a`/`esds` sample entry rather than G.711's `ulaw`/`alaw` — and AAC
is patent-encumbered where G.711 is not. Remuxing it is still only remuxing, so it stays inside the
no-transcode rule, but "G.711 is trivial and carries no codec-licensing question" is true of ten
cameras and not of four.

**2. Three cameras have no audio track at all**, on either stream — `.21 .27 .45` — and `.22` has
one only on the main stream. So *which tier* is recorded decides whether there is any audio, per
camera: the continuous substream tier would be silent on `.22` while its clips carried sound. That
is a per-camera, per-tier fact and it has to be discovered rather than configured.

**3. `cam-23` declares payload type 0 at 16000 Hz**, and payload type 0 is defined by RFC 3551 as
PCMU at **8000**. The camera's own `rtpmap` wins, and anything taking the rate from the static
payload type would write that camera's audio at half speed with nothing complaining — the same
shape as Media1 reporting an H.265 encoder as `H264`, and the same remedy. `Sdp` already reads the
declared rate; the self-test now pins it from cam-23's own SDP body, along with the metadata track
being neither video nor audio.

Also worth knowing before starting: **every one of these cameras also offers
`application vnd.onvif.metadata`**, which is where a camera-side detector's bounding boxes travel.
Nothing here reads it, and it is a separate feature from audio — but it is the same second-track
plumbing, so whoever builds one should look at the other first.

~~**Hardware accelerated decoding.**~~ **Answered 2026-08-21 - see "Decoding for review, measured".
The answer on this host is no, and the deliverable is the measurement that says so.** The case
below was built on a number that turned out to be mostly decoder start-up rather than decoding, and
five of the nine methods on this box report success by producing nothing - including vaapi, which is a Linux API. What follows is the case
as it was made.

**Hardware accelerated decoding.** Worth being precise about where this would pay, because the
recording path never decodes anything and never should. There are exactly two decoders in the
system: the pixel motion detector, which runs at 160x90 and costs **0.8% of one core per camera**,
so hardware acceleration would cost more in setup than it saves; and `FrameServer`, which renders
runs of frames out of 4K HEVC for review and measures **377 ms for a single frame** at 960 px.
That second one is the whole of the case.

~~**Sort the cameras on the wall.**~~ **Done 2026-08-20.** `config order <camera> <n>`, and up/down
arrows on the settings page. What follows is the case as it was made, and the answer to the
"position or group" question it poses turned out to be **neither**.

**Sort the cameras on the wall.** Currently the order is whatever order they are in
`opentrueview.json`, which is the order they were added. Wants a position or group per camera in the
config so the wall, the review page and the archive all agree - a sort order that lives only in one
page's JavaScript is a sort order that disagrees with the others.

**There is no position field, and adding one would have been the mistake.** The list already had
an order - the order cameras were added - and every surface already rendered them that way. The
only thing missing was a way to *change* it. So `OpenTrueViewConfig.Reorder` and `MoveCamera` move
entries in the list, and the list order **is** the display order, everywhere:

```
$ config order cam-32 1
'cam-32' moved from 14 to 1 of 14.
The wall, the archive, the review picker and the health page all follow this.
```

A position field would be a second source of truth about the same thing, and the two would
disagree the first time a camera was removed. The corollary is a rule with teeth: **nothing may
re-sort that list.** One thing was — `config list` ordered by id, so the CLI already disagreed with
the other five surfaces, invisibly on this fleet because `cam-17 … cam-45` happen to sort the same
way and visibly the moment anybody renames one or reaches `cam-10`. It stopped, and now prints the
position number instead.

**Verified on all five surfaces at once**: moving `cam-32` up three places from the settings page
changed `/api/settings` (the wall), `/api/clips` (the archive's camera list), the review picker,
the health page and `config list` — because all five read the same list and none of them sorts it.
Ten self-test checks, including the two ways a reorder request can be malformed: a **partial** list
is a prefix rather than a truncation, so a caller moving one camera need not enumerate the fleet
correctly, and a **repeated** id does not duplicate a camera — which would otherwise be saved twice
and recorded from twice, two recorders on one camera from a typo in a request body.

Still open, and deliberately not built: **grouping**. Fourteen tiles is a page; forty would want
headers, and that is a different feature with a layout question in it rather than an ordering one.

~~**Mouse-wheel zoom.**~~ **Done 2026-08-20** as `wwwroot/zoom.js`, on the wall's expanded viewer
and the review page. Both notes below were right, and the second one turned out to be the whole
feature. What follows is the case as it was made.

**Mouse-wheel zoom.** Note the precedent and the conflict: `/review.html` already binds the wheel
to zooming the *timeline* about the cursor, so wheel-over-video and wheel-over-timeline have to be
told apart. Worth knowing that zooming a substream tile is close to pointless - five cameras have
nothing better than 352x240 - so zoom should pull the main stream, which is exactly the trade the
two-tier design exists to make.

**The conflict resolved itself**, and it is worth saying why rather than claiming credit: the
timeline's wheel handler is bound to *the canvas element*, not to the document, so the two are told
apart by which element the pointer is over and never by a guess. Verified both ways - wheeling over
the picture leaves the timeline where it was, and wheeling over the timeline leaves the picture at
whatever magnification it had.

### The gesture is not the feature; what it fetches is

**Magnifying a substream reveals nothing.** Five cameras here have nothing better than 352x240 and
the Reolinks 640x360, so past about 2x it is the same pixels drawn larger. The detail is in the
main stream. So:

- **On the wall**, going past 2x while on live video **pulls the main-stream still** — up to
  4096x1944 against the substream's 640x360 — and says so on the picture, because a viewer that
  swapped itself silently would read as a glitch.
- **On the review page**, past 2x on the continuous tier the readout says *"substream — the clip
  has the detail"*, or *"no clip covers this moment"* when none does. It does not switch by itself:
  the two tiers there are different moments in different files, and moving somebody's playhead
  because they turned a wheel is not the same courtesy as swapping a live view of the same instant.

**Past 3x the smoothing stops** — `image-rendering: pixelated`. Interpolating an already-magnified
352x240 frame invents detail that was never recorded, and inventing detail is the one thing an
evidence viewer must not do. Better that it plainly looks like blocks.

### Three things it had to get right

**1. Zoom about the cursor, not the centre.** Zooming about the centre means chasing the detail
back out of frame at every step. Verified: the picture coordinate under the pointer held at exactly
(256, 144) across four steps from 1x to 2.44x, and zooming back out returned to the origin.

**2. `setPointerCapture` before recording the drag was an ordering bug**, and it is the kind that
only shows up rarely. It throws when the pointer is not active — certain from a synthetic event,
rare but possible in a browser — and with the capture first, that throw skipped the assignment
below it and **killed panning silently**. State first, capture second, capture best-effort: it is
an improvement to a drag that already works, never a precondition for starting one.

**3. The zoom resets on a tier change, and there are two ways into the clip tier.** A pan that
framed something on a 352x240 substream points somewhere quite different on the 4K clip that
replaces it. `setSource` was the obvious path; `openClip` — reached by clicking the tier button
with a clip under the playhead — sets the source *directly* and needed the same reset. Found by
switching tiers and watching the magnification survive.

Verified on live footage: the clamp lands exactly on the computed slack in all four directions,
the ceiling holds at 8x, a drag at 1x is ignored so it cannot swallow a click, double-click
resets, and the transport still plays and steps with the gesture bound over the same picture.

~~**Server and machine state: CPU, GPU, RAM, disk, connections.**~~ **Done 2026-08-20 - see "What
this machine is doing".** The prediction below was right on both counts: it was mostly a promotion,
and the connection count was the number worth watching. It was also right in a way that cost
nothing to find and would have cost the feature: *"flat at 37 today"* is a **total**, and the first
per-camera reading showed three per camera and looked exactly like a leak until `netstat` showed
the third was HTTP. GPU is the one thing not reported, and there is an answer for that rather than
an omission. What follows is the case as it was made.

**Server and machine state: CPU, GPU, RAM, disk, connections.** Most of this already exists as
throwaway code: the soak sampled working set, handles, threads, TCP connections and CPU once a
minute for twelve hours, and `soak-2026-08-19/` holds both the sampler's output and the shape it
should take. Disk is already `StorageUsage` and `Retention.FreeBytes`. This is mostly promoting a
test harness into the product. The connection count is the number worth watching: it is what would
betray an RTSP session leak, and it is flat at 37 today.

~~**Server time or camera time on the footage.**~~ **Done 2026-08-21 - see "Camera time on the
footage".** Both caveats below were the whole of the work, and the second one turned out to need a
file rather than a reading: `ClockReading` measures drift *now*, and the question is always about a
moment that has passed. It also found that the health page had been reporting success about the
wrong number on twelve of fourteen cameras. What follows is the case as it was made.

**Server time or camera time on the footage.** Directly on top of the clock work. OpenTrueView stamps
every trigger with **our** clock on purpose, because a camera 3,130 days out would ask
`PreRollBuffer` for a moment it never held - and that stays the default. What changed on 2026-08-20
is that camera time became usable at all: fourteen of fourteen are now within six seconds. Two
caveats for the UI: the burnt-in on-screen clock is still an hour behind on most units until
November, and `ClockReading` already measures per-camera drift, so a viewer showing camera time
should be able to say how far out that camera was.

### Low

~~**An event log: logins, camera failures, and what changed.**~~ **Done 2026-08-20 - see "The
event log".** The prediction below was right about the shape and right about the day-one list: all
five of those events are in it, and the *camera failures* half is deliberately not, for the reason
the same paragraph gives. What follows is the case as it was made.

**An event log: logins, camera failures, and what changed.** ~~Depends on user management for the
half about who did it.~~ **Unblocked 2026-08-20** - accounts exist, and nothing is currently
recorded about what any of them does except the name on a legal hold. The shape is already known
from the soak: the useful log is the one with the routine traffic stripped out, because twelve
hours of healthy operation produced 45 error lines and all of them were in the first second. The
events worth having on day one are the ones that are hard to reconstruct afterwards - a hold
released, the storage root moved, a camera removed, a password changed, and a run of failed
sign-ins.

~~**Storage usage, graphed.**~~ **Done 2026-08-20**, and it was *not* only a rendering. What
follows is the case as it was made; the correction is underneath it.

**Storage usage, graphed.** `StorageUsage.Measure` already walks the tree and returns bytes per
tier per day, and `retention --drill` already answers "what does this policy cost me in thirty
days". This is a rendering of numbers that exist rather than new measurement.

**The numbers existed per day. They did not exist per camera** — and per camera is the half that
can be acted on, because lowering retention shortens how long everything is kept while tuning one
camera stops it being written at all. The walk was already visiting every camera's day folders and
throwing the attribution away, so `StorageCamera` costs nothing. It is on `config check` and on the
settings page beside the retention controls, sorted heaviest first, with a **mean clip size**
column.

### It found the biggest single storage fact on this site, in its first run

```
  heaviest     camera        share    clips   mean clip   continuous
               cam-25          24.6%     104    210.5 MB     0.46 GB
               cam-21          15.3%     182     68.6 MB     1.44 GB
               cam-26          12.9%     209     43.4 MB     2.81 GB
```

**`cam-25` is a quarter of the fleet's storage with half the clips of the cameras below it.** Its
mean clip is 210 MB against a fleet mean nearer 45, and the soak's own diagnosis missed it
completely — that analysis went by *clip count*, which is where `.26` (35/hour) and `.23` (23/hour)
stand out and where `.25` does not appear at all.

`motion --file` over one of its clips says why, and it is our own detector rather than the
camera's:

| | cam-25 | cam-21 | cam-26 |
|---|---|---|---|
| median score | **0.24 %** | 0.00 % | 0.00 % |
| would trigger | **47.9 % of frames, 343 bursts** | 0.4 %, 1 burst | 2.5 %, 4 bursts |

A **median sitting exactly on the 0.25 % threshold** is a scene with continuous near-threshold
movement, and 343 bursts in 625 seconds is one every 1.8 s — far inside the 10 s post-roll plus
20 s merge window, so every clip runs into the next until it hits the ten-minute cap. That is the
mechanism behind 210 MB clips, and it is the one thing on the storage list that is entirely
OpenTrueView's own: `.25` is a Reolink pinned to `motionMode pixel`, so nothing camera-side is
involved.

**The measured suggestion is `config set cam-25 motionThreshold 0.009`** — about 0.9 % of the
frame, which `motion --file` proposes from that clip's own distribution. **Deliberately not
applied**, for the same reason `.23`'s mode change was not: raising a threshold on a live security
camera trades storage for the chance of missing something, and that is the site's call. But it is
now a decision with a number on it, and it is worth roughly **24 % of 189 GB/day** — considerably
more than the post-roll cut, and more than any retention change can be.

That is the general point about this feature and the reason it was worth more than a rendering:
**a fleet total says how much, and only a per-camera split says what to do about it.**

~~**Webserver settings: port, firewall, whether the IP is public.**~~ **Done 2026-08-20** as a
panel on `/machine.html` — see the correction under the case below, which is that it cannot be a
*settings* page at all. What follows is the case as it was made.

**Webserver settings: port, firewall, whether the IP is public.** ~~After user management, not
before.~~ **Unblocked 2026-08-20.** Two things it now has to get right rather than invent: the app
already refuses to start off loopback without an administrator, so this page is a front end for a
rule that exists rather than a new one; and it is the natural place to surface HTTPS, which since
2026-08-20 means showing **the certificate's fingerprint** rather than warning that there is no
certificate. That page is where somebody would go to read it off a machine they are already
signed in on — which is exactly the wrong place to read it from if they are checking for a
man-in-the-middle, so it has to say to compare it against `cert` at the console rather than
against the browser they are holding. The public-IP check is a genuinely good idea on this host specifically: it has working
internet egress, which is why the NTP firewall rule had to be scoped to `192.168.20.0/24` rather
than left open - an unscoped allow would have turned it into a public NTP reflector.

**It reports and changes nothing, and that is the shape of the thing rather than a shortcut.**
Where the app listens is decided by `--urls` on the command line that started it, so a running
server cannot move itself; a port field with a Save button would either lie or restart the server
out from under whoever pressed it. What the panel does instead is answer every question standing
between somebody and that decision. It lives on `/machine.html` because it is a fact about the
host, and that is where a person already goes to ask about the host.

```
  listening on                 http://127.0.0.1:5087
  reachable off this machine   no — loopback only
  encrypted                    no — plain HTTP, which is only allowed on loopback
  an administrator exists      yes
  Windows firewall             on for every profile

  192.168.20.19   Ethernet                      this network
  127.0.0.1       Loopback Pseudo-Interface 1   this machine only
```

**"What would happen if I bound it here?"** takes a URL and runs it through `WebExposure` — *the
same code that will decide when somebody actually tries it*, rather than a second description of
the rules. Typing `http://0.0.0.0:5087` returns the real refusal, in full, including the two ways
past it.

### Three things it had to get right

**1. The preview was wrong in the reassuring direction, and that is the one way it must not be.**
Found by typing nonsense into the box: `WebExposure` treats anything it cannot parse as **exposed**
— failing towards the dangerous reading is the entire point of that method — but nothing
downstream objects to a string with no scheme, so the preview cheerfully answered *"it would
start"* for `not a url at all`, which Kestrel refuses to bind. The URL shape is now checked first,
and it is parsed **by hand rather than through `Uri`**, because `http://+:5087` and `http://*:5087`
are exactly how somebody puts this on the network and neither is a legal URI host — a preview built
on `Uri.TryCreate` would refuse the very case it exists to warn about.

**2. The fingerprint must not be checked in the browser showing it.** This is the panel somebody
will find it on, and it is the wrong place to make the comparison: if something were sitting
between them and this machine it would be serving them this page too. The panel says so in those
words and sends them to `cert` at the console.

**3. The firewall answer is deliberately narrower than the question.** Reading whether one specific
inbound rule applies means reasoning about hundreds of rules, profiles, scopes and precedence, and
getting it subtly wrong yields the worst possible output — a page saying a port is open when it is
shut, or shut when it is open. So it reports whether the firewall is **running**, which is cheap,
certain and the first thing anybody needs, and hands over the command rather than drawing a
conclusion. That command is **scoped to `192.168.20.0/24`**, always, for the reason above.

**The public-address check found the honest answer rather than the expected one.** This host's only
non-loopback address is `192.168.20.19`, which is private — its internet egress is through NAT, and
egress does not make a host publicly *addressable*. So the warning correctly does not fire here.
The scoping of the firewall command is not conditional on it, because a forwarded port at the
router would change that answer without changing anything this code can see.

~~**Click through to a camera's own web UI.**~~ **Done 2026-08-20.** `CameraWeb.UrlFor`, on the
health page beside each camera, in the settings payload, and in `config show`. The caveat below
was the whole of the work and it was the right caveat; a second one turned up next to it, which
is the ONVIF port. What follows is the case as it was made.

**Click through to a camera's own web UI.** Cheap, and this fleet needs it more than most: six
cameras need their encoder set by hand, `.26` needs its sensitivity lowered, `.23` wants a
detection zone, and the four Reolinks can only have their clocks set in Reolink's own app. One
caveat with teeth - `.17` hands out URLs with a working credential in them, so a link must be built
from the host and never from a stored URI. `ProfilePicker.StripCredentials` is the precedent.

**What it took, beyond the obvious.** `CameraWeb` is a file rather than a string concatenation for
two reasons, and only the first was predicted:

- **Built from `Host` and nothing else.** Trimming a stored URL back to its origin is the shortcut
  that suggests itself, and on `.17` it would put a live credential into an `href`, into browser
  history and into a `Referer` header. The self-test feeds it four smuggled forms - userinfo, a
  query string with `password=`, and a full ONVIF URL with `admin:123456@` - and pins that none
  survives. The links carry `rel="noopener noreferrer"` for the same habit: without `noreferrer`
  the camera is told which page linked to it.
- **Port 80, never the ONVIF port.** Reusing `DeviceServiceUrl`'s port is the other obvious
  shortcut, since it is already stored and already resolved - and Reolink answers ONVIF on **8000**
  while serving its web interface on 80. That would have sent four of the fourteen to something
  that is not their UI, and the failure would have looked like a broken camera rather than a
  broken link. Verified on `cam-20`: `onvif http://192.168.20.20:8000/...`, `its own UI
  http://192.168.20.20/`.

Verified on the page: fourteen links, every one built from its host, none containing `@`,
`password` or a credential.

~~**A calendar for finding a moment.**~~ **Done 2026-08-20**, and it found a real hole while it was
being built. What follows is the case as it was made.

**A calendar for finding a moment.** `/review.html` has the day timeline; what is missing is
navigation *between* days. `ClipIndex` and `ContinuousIndex` already know exactly which days have
footage and which have gaps, so a calendar that greys out the empty days is reading data that is
already there.

**A month at a time, empty days greyed rather than hidden.** The dropdown answers *"which day"*;
the calendar answers *"which days is there anything at all"*, which is the question somebody has
when they know roughly when something happened and not exactly. Empty days stay visible because
**"there is nothing on the 14th" is itself an answer**, and on this site it is the answer retention
will increasingly be giving. The calendar opens on the month being looked at rather than on today,
since a reviewer has usually arrived from a clip weeks back.

Each day is marked with what it has: **clips and substream**, **substream only** — the ordinary
shape of a quiet day and the whole reason the safety net exists — or **clips only**.

### The hole it found

That last mark is not decorative. The day picker asked `ContinuousIndex.DaysWithFootage`, which by
its name and by its implementation knows only about the **substream** tier. So a day with motion
clips and no continuous segments — exactly what a day looks like when the safety net was off for
that camera — **was absent from the picker entirely**, and its clips were unreachable from the
review page, while `/clips.html` listed them perfectly well.

That is the sharpest possible version of the failure this page exists to prevent: *footage that
exists and cannot be found*. `FootageCalendar` walks both tiers, and `DaysWithFootage` was
**deleted rather than left beside it** — a narrower answer under a name that reads like the right
one is a trap for whoever reaches for it next.

Two smaller things it now gets right, both pinned by the self-test:

- **An empty day folder is not a day with footage.** They exist — the recorder creates the
  directory when it opens a file, and a run stopped in its first second leaves one behind. Offering
  it in a picker is offering an empty page.
- **The sidecar and the thumbnail are not clips.** A clip has `.mp4.json` and `.mp4.jpg` beside it,
  and a day that counted those would claim three times its footage. The check writes all three and
  expects the count to be one.

Verified against the live archive: fourteen cameras, two days each, and `cam-31` and `cam-32`
correctly show 2026-08-20 as **substream only** — 50 segments, no clips, which is what those two
quiet Reolinks actually did.

**Camera stats: bitrate, triggers, fps, resolution, codec, IP, MAC, name.** Most of it is already
pinned in `opentrueview.json` - codec, resolution, frame rate, GOP and bitrate are all recorded per
profile - and `CameraHealth` measures the ones that matter on the wire rather than trusting ONVIF.
Two genuinely missing: **MAC address**, which ONVIF's `GetNetworkInterfaces` returns and nothing
here asks for; and **trigger counts**, which exist at runtime in the run summary and the trigger
audit but are not persisted anywhere.

**MAC done 2026-08-20**, and **all fourteen cameras now have one** — read on `config add` and on
`config rescan`, stored in `opentrueview.json`, and shown by `config show`, the health page and
`/api/settings`. Best-effort throughout: a camera that will not say must still be addable, and a
stored MAC is kept when a later call is refused, because a MAC does not change and losing one to a
single failed call would be a silent downgrade.

**Why it is worth having on a fleet addressed by IP.** An address is where a camera is today; the
MAC is which camera it is. Under DHCP a unit that comes back on a different address is
indistinguishable from a different unit — and this fleet is worse than most for that, because the
ONVIF model strings are `IPC`, `General IP Camera` and `VD-2T81-AS`, and **four cameras share a
name**.

### The fleet's own MACs confirm what the model strings only implied

```
  cam-20   EC:71:DB:63:D2:36     cam-29   C0:39:5A:5A:78:F9
  cam-25   EC:71:DB:CE:9E:8F     cam-30   C0:39:5A:5A:78:99
  cam-31   EC:71:DB:98:1B:26
  cam-32   EC:71:DB:8B:2E:B5
```

The four Reolinks share `EC:71:DB` — one OUI, which is the first machine-readable confirmation of
a grouping this file has been asserting from model strings since the survey. And `.29` and `.30`,
the two units whose model string is identical, share **five** bytes and differ in the last: two
cameras out of one batch. The OUI is also the only machine-readable answer to the NDAA question
recorded under "Operational cautions", which until now rested on reading vendor names off ONVIF.

### The bug worth remembering, because it looks like a fleet-wide refusal

`GetNetworkInterfaces` returns its wrapper in the **device WSDL** namespace and everything inside
it in the ONVIF **schema** namespace — `NetworkInterfaces` is `tds`, but `Info`, `Enabled` and
`HwAddress` are `tt`. Reading the lot as `tds` finds nothing **on every camera**, which is
indistinguishable from a fleet that refuses the call, and is exactly what it looked like for one
round of live probing across four vendors. The parsing is now separated from the call as
`OnvifDevice.MacFrom`, so the self-test can hand it a real response body instead of needing a
camera; that check is what pins the namespaces.

### And `probe` did not take a camera id

Found while testing this. CLAUDE.md has claimed since `config add` was written that a configured
camera's id works anywhere a host does, and `stream` was taught it on 2026-08-20 — `probe` was the
other exception, and it is the tool whose whole purpose is asking a camera what it is. Half of
what it reports needs authentication, and this fleet's credentials are in DPAPI precisely so
nobody has to know them, so without it `probe` quietly reported less than it could. `probe cam-22`
now works.

~~**Trigger counts are not done, and are worth re-scoping before they are.**~~ **Re-scoped and
built 2026-08-21 as `triggers` — see "What has been cutting the clips".** The re-scoping was the
right call and the paragraph below was the whole design: it is a query over the sidecars, the
merged-trigger number is still deliberately absent, and the command says so on every run rather
than printing a number under a name it does not deserve. It found `cam-27` reporting motion under a
topic this file had never recorded, and `cam-45` recording its main stream continuously. What
follows is the case as it was made.

**Trigger counts are not done, and are worth re-scoping before they are.** The per-camera storage
split added the same day already reports clips per camera, and every clip's sidecar records which
detector fired — so most of what this line asked for is now a query over data already on disk
rather than a counter the recorder has to persist. What is genuinely missing is triggers that did
*not* produce a clip because they merged into one already open, and that would need a new write on
the recorder's hot path. Worth deciding whether anyone wants that number before adding it.

## Hard constraints

This code is expected to ship inside a product that gets **sold**, so licence hygiene is
not optional. Same reasoning that got QuestPDF removed from InvenCloud.

| Rule | Why |
|---|---|
| No vendor SDKs (Hikvision, Dahua, Uniview) | Binary blobs with EULAs. The cameras speak RTSP + ONVIF; that is enough. |
| **Ultralytics YOLO (v5/v8/v11) is banned** | AGPL-3.0. Use YOLOX / NanoDet / MobileNet-SSD (Apache 2.0) under ONNX Runtime (MIT). **Since 2026-08-22 OpenTrueView ships neither a model nor a runtime** — the site installs one and OpenTrueView runs it as a subprocess, so this rule is enforced by naming it in `config ai --models` and on the settings panel rather than by a build. Note that **model weights carry their own licence, separate from the code that runs them.** |
| FFmpeg only as a subprocess, never linked | LGPL when stock, **GPL** if built `--enable-gpl`. A separate process is mere aggregation. The build installed on the NVR host (Gyan 9.0 full) **is** `--enable-gpl --enable-version3`, though not `--enable-nonfree`, so it is redistributable but carries GPL obligations if ever shipped alongside the product. If OpenTrueView is to bundle FFmpeg rather than expect it present, prefer an LGPL build. |
| Never transcode, only remux | Keeps CPU near zero and stays clear of codec-patent licensing — the browser does the decoding. |
| **Support H.264 and H.265 equally** | Decided 2026-08-18. The installed fleet is genuinely mixed and reconfiguring it away is not on the table. Because we only ever remux, OpenTrueView implements neither an encoder nor a decoder — the camera encodes, the browser decodes. See the codec section below for what this costs. |
| Rejected outright | ZoneMinder (GPL), Shinobi, Emgu CV (GPL/commercial dual). |

`OpenTrueView.Probe` currently has **zero NuGet dependencies** — raw SOAP over `HttpClient`.
Keep it that way where practical.

## Design decisions already made

- **Dual stream.** Motion detection and the live grid both run on the camera's substream
  (~640x480, ~512 kbps). Recording and click-to-expand use the main stream. This is the
  single most important decision — it is what makes a 16-camera wall viable.
- **Continuous substream recording as a safety net**, alongside motion-triggered main-stream
  clips. Motion-only recording always eventually loses the one incident that mattered.
  **Built 2026-08-19** — see the two-tier model below.
- **Pre-roll must snap to keyframes.** H.264 clips cannot start mid-GOP. See below.
- **Camera-side smart detection as a pre-filter.** Modern cameras classify person/vehicle
  on their own silicon and publish it over ONVIF. Free, zero CPU. Use it as a gate, not as
  the final word; add ONNX object detection later only if the camera's own labels are weak.
- **Write fragmented MP4**, not plain MP4. A plain MP4 writes its index at close, so a power
  cut leaves an unplayable file. fMP4 stays playable when truncated and needs no transcode
  to serve to a browser.
- **Event merging matters more than it sounds.** Without a merge window, one person pacing a
  lot produces 22 separate clips and the archive becomes useless.
- **Everything a site differs on lives in `opentrueview.json`, and adding a camera is one command
  with an IP in it.** Decided 2026-08-19. The fleet survey is the argument: the right record
  profile, the right view profile, the real codec, and whether the GOP will wreck pre-roll all
  vary per camera and none of them is something an installer should be expected to know. So
  `config add` discovers them and writes them down, and the recorder reads the file rather
  than re-deriving anything at start-up. Corollary: **pin the choice, do not recompute it** —
  a camera silently switching which stream it records after a firmware update is exactly the
  class of failure that only surfaces when someone needs the footage.
- **Codec-agnostic pipeline: H.264 and H.265 are both first-class.** Decided 2026-08-18,
  after probing found five of nine cameras emitting HEVC. Nothing in the pipeline decodes,
  so the codec only has to be *understood* at three points — everywhere else moves opaque
  byte ranges and must not care:

  | Layer | Codec-sensitive? | Detail |
  |---|---|---|
  | RTSP client (DESCRIBE/SETUP/PLAY, auth, RTP framing) | no | Reads the codec name from the SDP `rtpmap` and hands it on. |
  | RTP depacketiser | **yes** | H.264 (RFC 6184): 1-byte NAL header, single 1-23, STAP-A 24, FU-A 28. H.265 (RFC 7798): 2-byte header with a 6-bit type, AP 48, FU 49. |
  | Keyframe flag | **yes** | H.264 IDR is NAL type 5. H.265 IDR is types 16-21. Getting this wrong silently corrupts every clip, because `PreRollBuffer` trusts the flag completely. |
  | Parameter sets | **yes** | H.264 SPS 7 / PPS 8. H.265 VPS 32 / SPS 33 / PPS 34. Needed to build the sample entry. |
  | `PreRollBuffer` | no | Only ever asks "is this frame a keyframe". |
  | fMP4 writer | mostly no | Same box structure; only the sample entry differs: `avc1` + `avcC` vs `hvc1` + `hvcC`. |

  So put the NAL parsing behind one small interface with two implementations, and keep the
  codec out of every other type. Doing this from the start is cheap; retrofitting it after
  an H.264-only recorder exists is not.

- **The HEVC cost lands on the viewer, not the recorder.** Browser HEVC playback exists in
  current Safari, Chrome and Firefox but generally rides on *hardware* decode with no
  software fallback — it plays on a modern laptop and fails on an older leasing-office
  desktop. That is a client-compatibility problem to solve in deliverable 2 (transcode at
  the relay for incompatible clients, or serve those cameras' H.264 substream instead),
  not a reason to constrain the recorder.


### The two-tier recording model

**Superseded 2026-08-21 - see "The recording model changed" at the top.** The substream is now
watched for motion and not kept unless a camera is switched to keep it, so the "safety net" half
of what follows describes a tier that is off by default. Everything about *how* the tiers work is
still exactly right, and the table below is still what happens when a site turns the net back on.
Kept because the argument for the net is the argument somebody will want when they discover what
motion-only recording misses.

Settled 2026-08-19, and it is the shape of the whole recorder:

| | Substream tier | Main-stream tier |
|---|---|---|
| What | continuous, fixed-length segments | motion-triggered clips |
| Why | safety net + the motion source | the evidence |
| Bitrate | 64-512 kbps | 4-8 Mbps |
| Retention | short (default 14 days) | full policy (default 30 days) |
| Under disk pressure | **stops first, deleted first** | keeps going |

The flow, in order:

1. The substream records **continuously**, and is also what any motion detection runs on.
   Decoding 4K at 6 fps for sixteen cameras is not viable; decoding 640x360 is.
2. Motion fires. The trigger reaches **back** `preRoll` seconds into `PreRollBuffer`, which
   snaps to the enclosing keyframe, and starts a clip off the **main stream** from there.
3. The clip records forward for `postRoll` seconds after the last motion.
4. Motion during `postRoll + mergeWindow` **continues the same file** rather than opening a
   new one. Repeat until motion stops; the clip closes at `lastMotion + postRoll + merge`.
5. `maxClipMinutes` caps it, so a stuck sensor cannot record until the disk fills.

Steps 2-5 were already built and verified on 2026-08-18 (one person moving for a minute
produced **56 events → 1 clip of 84s**, closing to the second). Step 1 is the new part.

**The two tiers are supervised independently, and that is the point.** A camera whose ONVIF
event service has fallen over — `.17` does this — still has a working RTSP stream, and there
is no reason for the safety net to stop because the trigger source did. It is also what
finally covers the four Reolinks, which publish no ONVIF events at all and until now were
skipped entirely by `run`.

**Continuous is the expendable tier.** It pauses below `storage.minFreeGb` while motion clips
carry on, and the retention sweep deletes continuous folders before day folders when space is
short. Evidence of a known incident outranks footage of a day when nothing happened.

### Storage and tuning are the admin's call, and the tool has to say so

The knobs exist so a site can be sized deliberately rather than discovered to be full. Both
`config list` and `config check` print the two figures that matter, and they mean different
things:

- **Continuous is a floor.** It is written whether or not anything happens. If it does not
  fit, nothing else matters.
- **Clips are a ceiling.** Only a camera triggering non-stop would reach it, and real sites
  land far below.

Measured on four of the fleet: continuous costs **0.9 Mbps ≈ 9.7 GB/day ≈ 0.14 TB at 14
days**, against a clip ceiling of ~10 Mbps. That ratio is the argument for the whole design —
the safety net costs roughly a tenth of what it insures.

**Frame rate, GOP and bitrate are camera settings, not recorder settings, and this is forced
by the no-transcode rule.** Without decoding there is no way to drop frames from an H.264 or
H.265 stream: every non-keyframe is a delta from its predecessor, so discarding one corrupts
everything after it until the next IDR. So `config set` deliberately has **no** frame-rate
key; `config tune` pushes the value to the camera over ONVIF Media2 instead. It defaults to a
dry run because it changes the cameras and not just our own file, and it **reads back** after
writing, because cameras clamp values they dislike while accepting the request.

### The keyframe thing

Measured by `dotnet run -- selftest`, asking for 10s of pre-roll:

| Camera GOP | Actual clip start | Overshoot |
|---|---|---|
| 1s | −10.96s | 0.59s |
| 2s (Hikvision default) | −11.96s | 1.59s |
| 8s | −17.96s | 7.59s |

**Set every camera's I-frame interval to 1× its frame rate.** Costs ~10-15% bitrate, buys
sub-second pre-roll accuracy. Do this before tuning anything else.

Pre-roll RAM is a non-issue: 16 cameras × 20s × 6 Mbps ≈ 229 MB.

## Paths

**The Windows paths below are live as written, since the rename migration ran on 2026-08-22.** Two
exceptions to read as the target rather than as the state: **the Linux paths**, because the WSL
install was not migrated and is still `/opt/camwatch` and `/etc/camwatch`; and **the source
folder**, which is deliberately still called `CamWatch`. `C:\CamWatch-AI` is not a mistake either —
see the rename section at the top for why those three keep the old name.

**Running it.** `OpenTrueView.slnx` at the repo root means `dotnet build` works from there. But
`dotnet run` still needs to know *which* project, so either `cd` into one or use `--project`:

```
cd C:\Users\Camera\Desktop\CODE\CamWatch\OpenTrueView.Probe
dotnet run -- <command>

dotnet run --project C:\Users\Camera\Desktop\CODE\CamWatch\OpenTrueView.Probe -- <command>
```

| What | Where | Notes |
|---|---|---|
| Source | `C:\Users\Camera\Desktop\CODE\CamWatch` | `OpenTrueView.slnx` builds both projects. **The folder is still called CamWatch, deliberately** — renaming it changes the key this project's Claude Code memory and session history are filed under, which is a real cost for a cosmetic gain. Rename it on purpose or not at all |
| **Install** | **`C:\Program Files\OpenTrueView`** | **the Release publish both live processes run from, since 2026-08-22. Read-only to the account they run as, so deploying needs an elevated console. Deliberately has no `opentrueview.json` in it, so config resolution falls through to the installed path — that is the pin a scheduled task cannot express any other way** |
| Config | `C:\ProgramData\OpenTrueView\opentrueview.json` | all 14 cameras, written 2026-08-19 |
| **On Linux** | `/etc/opentrueview/` and `/var/lib/opentrueview/footage` | the same layout, per platform. **Not** `CommonApplicationData`, which is the root-only `/usr/share` there. The binaries live at `/opt/opentrueview` in this host's WSL |
| Accounts | `C:\ProgramData\OpenTrueView\users.json` | beside whichever config is in force; `users --path` prints it. **None created yet on this site** |
| Web certificate | `C:\ProgramData\OpenTrueView\web-cert.pfx` | beside the config, same as accounts; `cert` prints its fingerprint. Machine-scope DPAPI, owner + Administrators only. **Made 2026-08-20 on this host** |
| Event log | `C:\ProgramData\OpenTrueView\events.jsonl` | beside the config, not under the footage root - the root moving is one of the things it records. Bounded at 4 MB plus one rollover |
| Clock readings | `C:\ProgramData\OpenTrueView\clocks.jsonl` | beside the config too. Every reading any command has taken of a camera's clock, so footage can be placed against the clock that camera had *then*. Written by `config check` and the health page; 2 MB plus one rollover |
| Decode verdict | `C:\ProgramData\OpenTrueView\decode.json` | which decoder review uses on this host and the timings behind it. Absent means software, which is also the right default. `machine --decode` prints it |
| Recorder heartbeat | `C:\ProgramData\OpenTrueView\recorder.json` | written every 10s while `run` is going, removed on a clean stop, stale after 60s. **Present means a recorder is running**; it is a liveness signal and not a lock |
| Stop request | `C:\ProgramData\OpenTrueView\recorder.stop` | put down to ask the recorder to shut down cleanly, cleared when it does or when one starts |
| Footage root | `V:\OpenTrueView` | `storage.root`; change on the settings page or with `config set storage.root <path>` |
| Motion clips | `{root}\{camera id}\{yyyy-MM-dd}\*.mp4` | kept `storage.retentionDays` (30) |
| Continuous | `{root}\{camera id}\{yyyy-MM-dd}\continuous\cont-*.mp4` | kept `storage.continuousRetentionDays` (14) |
| **FFmpeg** | **`C:\Program Files\FFmpeg\bin`, on the machine `PATH`** | **Put there 2026-08-22, and it is what the two services resolve.** A second copy remains at `%LOCALAPPDATA%\Microsoft\WinGet\Packages\Gyan.FFmpeg_*\ffmpeg-9.0-full_build\bin`, on the **user** `PATH` only, and that is what a console resolves - `config check` names both when they differ. Never linked; a subprocess only. **Do not point the machine `PATH` into a user profile**: a service that depends on somebody's `AppData` breaks when that profile is touched, which is precisely what cost six cameras six hours |
| **The object detector** | **`C:\CamWatch-AI`** on this host — `config ai` prints it | **not part of the install**, and outside the repository on purpose. OpenTrueView ships no model and no runtime; it runs whatever command the site configured, as a subprocess. Here that is a venv on Python 3.12.10 with **onnxruntime 1.19.2** (1.29 and 1.22 both fail on this host's 2020-vintage VC++ runtime) and `yolox_nano.onnx`. **Configured on the live config, with no camera switched on** |

**Config resolution order**, highest first — worth knowing because it is easy to edit one file
and run against another:

1. `OPENTRUEVIEW_CONFIG` environment variable, if set to a path
2. `opentrueview.json` in the **current working directory** — so a stray copy in `OpenTrueView.Probe`
   would silently shadow the installed one. There is deliberately none there.
3. `C:\ProgramData\OpenTrueView\opentrueview.json` — the installed location, and what is in use now

`config path` prints which file is actually being used. Run it first whenever a command seems
to be looking at the wrong fleet.

**Running it unattended is a different question, and both halves of it bite.** `dotnet run
--project OpenTrueView.Probe` only resolves from the repo root, and it rebuilds on every invocation, so
neither part of it belongs in a scheduled task. Use the built executable and **pin the config** -
a task runs with whatever working directory the scheduler hands it, and rule 2 above means a stray
`opentrueview.json` anywhere in that path silently aims the command at a different fleet:

```
set OPENTRUEVIEW_CONFIG=C:\ProgramData\OpenTrueView\opentrueview.json
C:\Users\Camera\Desktop\CODE\CamWatch\OpenTrueView.Probe\bin\Debug\net10.0\OpenTrueView.Probe.exe config time all --apply
```

Verified from three unrelated working directories. `config path` is still how to find out what a
given invocation is really reading - run it *as the task*, once, before trusting the task.

**And the web app had a third half of the same problem, found 2026-08-21 while writing the systemd
unit.** ASP.NET Core resolves `wwwroot` against the *working directory* too, so the published app
started from anywhere but its own folder came up, bound its port, logged *"The WebRootPath was not
found"* at warning level, and then **answered 404 for every page in the site** - a running server
with no site, which is a worse failure than refusing to start and which nothing about the command
line makes look wrong. Reproduced on this host, fixed in `Program.cs` rather than in a unit file,
and now a **refusal**: a web root that is not there stops start-up and names both paths. See
[`deploy/systemd/`](deploy/systemd/README.md).

**On Linux this is a systemd unit rather than a scheduled task**, and `deploy/systemd/` carries
four of them - the recorder, the web app, and a `config time all --apply` service with a daily
timer for the seven cameras on hand-set clocks. Same two rules, in unit-file form:
`Environment=OPENTRUEVIEW_CONFIG=...` because a service gets whatever working directory the manager
hands it, and the built executable rather than `dotnet run`. It is also where the camera passwords
arrive, through `EnvironmentFile=`.

**The footage root must move off `C:` before this runs for real** — and the host already has
the right drives:

| Drive | Size | Free | In use by |
|---|---|---|---|
| `C:` | 953 GB | 861 GB | OS. **Not for footage.** |
| `V:` (Vid1) | 3,711 GB | 1,745 GB | `V:\VideoStor` — Blue Iris archive, 1,966 GB / 2,336 files |
| `W:` (Vid2) | 1,895 GB | 707 GB | `W:\Video` — Blue Iris "New", 1,187 GB / 1,454 files |

`storage.root` was moved off `C:` to **`V:\OpenTrueView`** on 2026-08-19, through the settings
page. `W:` is the other candidate but is the fuller of the two and is where Blue Iris writes
its current footage.

## The live wall

Built 2026-08-19, at `/` in `OpenTrueView.Web` (settings moved to `/settings.html`). All 14 cameras
on one page, tiles on the substream, click to expand onto the main stream.

**It is video wherever the browser can decode the substream and stills everywhere else** — on this
host, since 2026-08-19, that is **all fourteen and none**. The stills half is described here; the
video half is the next section. The two are not alternatives, they are layers: **every** tile
starts on stills and only switches to video once a frame has actually been decoded, so a tile is
never blank and a failure in the video path degrades rather than breaks.

**Why stills remain the floor**, even now that every tile here plays. The viewing machine decides,
not the fleet: browser H.265 playback rides on hardware decode that an older leasing-office desktop
may not have, and this host proved the failure mode itself by refusing a 4K HEVC file that FFmpeg
decoded without a single error. A snapshot comes from the camera's own JPEG encoder, so it works
on **every** camera regardless of codec, needs no relay, no transcoding and no new dependency.

Two things found while building it, both of which would have gone unnoticed:

**1. Cameras ignore the profile on a snapshot request.** Hikvision `.22` returns the same
3840x2160, 1.4 MB JPEG for `?Profile_1` and `?Profile_2` — asking for the substream's snapshot
gets the main stream's resolution anyway. Fourteen of those once a second is ~19 MB/s pulled off
the camera VLAN to draw a page of thumbnails. Fixed by caching each camera's snapshot for its own
polling interval - twice its measured service time, clamped 200 ms to 5 s, per variant, so several
viewers, a fast refresh and an open expanded view share one fetch *(the "900 ms" this paragraph
used to quote predates per-camera pacing)* - and scaling to
480 px with FFmpeg as a subprocess. **Measured: 1,400 KB → 13 KB per tile, a 100x reduction**,
with all 14 cameras live at 1 fps.

**2. `.17` puts a working credential in every URL it hands out** — and this one is worth
carrying forward, because it silently defeated the password protection everywhere it touched:

- its ONVIF **snapshot** URI contains the password in **plain text**;
- its ONVIF **stream** URI contains `password=<md5>`, and that MD5 *is* what the camera accepts,
  so it is a credential, not a redaction. Confirmed it is the MD5 of the fleet's actual password.

That stream URI was being stored verbatim in `opentrueview.json`, so one camera's working credential
sat in the clear in a file whose entire point is that passwords live in DPAPI. Now fixed:
`ProfilePicker.StripCredentials` removes `username`/`password`-style query parameters and any
`user:pass@host` userinfo before a URL is stored, and snapshot URIs are resolved at runtime and
never written to disk at all. Verified `.17` streams perfectly with the credentials stripped,
using ordinary RTSP Digest — which is what `RtspClient` was doing anyway.

**Still to do on that camera:** its password should be rotated, since it has been travelling in
URLs, and it is the one camera on the fleet with real person/vehicle classification.

### How fast the wall can go, measured

The refresh ceiling is **per camera and varies by 23x**, so a single rate is always wrong for
someone. Measured directly, substream requested:

| Camera | Snapshot latency | Size | Resolution returned |
|---|---|---|---|
| `.26` Amcrest | **638 ms** | 1.74 MB | 3840x2160 — ignores the profile |
| `.22` Hikvision | 274 ms | 1.36 MB | 3840x2160 — ignores the profile |
| `.17` | 99 ms | 48 KB | 1024x480 — **honours the substream** |
| `.32` Reolink | **27 ms** | 154 KB | 2560x1440 |

So the wall now paces each camera at **twice its own measured service time**, floored at 200 ms
and capped at 5 s, and reports the interval in an `X-Poll-After` header the page schedules from.
`.32` updates several times a second; `.26` is left alone at about 0.8/s. Unthrottled the whole
wall reaches ~16 frames/sec against ~8.7 at the "1 / sec" setting — the gain is modest because
the 4K cameras dominate, and that is the honest ceiling rather than a tuning failure.

Two real costs bound it, neither of them the browser:

- **The cameras.** A 4K JPEG encode is not free, and these cameras are *simultaneously* serving
  RTSP to the recorder and to Blue Iris. A smoother wall is not worth dropped recording frames.
- **Host CPU.** Scaling costs ~80 ms of FFmpeg process start per snapshot; at ~15 scales/sec
  that is over a core spent on thumbnails. Now skipped entirely for images already under 250 KB,
  which covers `.17` and the Reolinks.

**One failure observed under load was ours, not a camera's.** `.32` showed "not answering" and
stayed that way while curl fetched from it in 17 ms and its RTSP kept recording — a transient
ONVIF lookup during the burst had been cached as a failure for the full ten-minute TTL. Failed
lookups are now remembered for 20 seconds, successes for ten minutes. Worth remembering the
shape: *cache the failure as long as the success and a blip becomes an outage.*

Incidental: `.17`'s event service is again answering `ter:BlockedThreadUpperLimit` and refusing
subscriptions, exactly as documented. The backoff behaved (20s, then 40s) and **the continuous
tier kept recording throughout** — which is the independent-supervision design doing its job.
That camera most likely needs a power cycle.

## Live video, without a relay and without transcoding

Built 2026-08-19, `OpenTrueView.Web/LiveStream.cs` plus the MSE client in `index.html`. This is
next-step 17's hybrid, and it is the recorder's own pipeline pointed at a socket instead of a
file: `RtspClient` → depacketiser → `Fmp4Writer` → WebSocket → MediaSource. **No new dependency,
no relay process, no transcode anywhere** — the camera encodes and the browser decodes, exactly
as the no-transcode rule requires.

**It now covers all fourteen cameras.** The rest of this section is how it got to six; the
H.265 half is the next section, and it is worth reading for how the six became fourteen by
deleting a check rather than by adding a feature.

**It covered six cameras, not the four expected.** The plan said "the four Reolinks"; in fact
`ProfilePicker` had already chosen H.264 *view* profiles for `.21` (1280x720) and `.24` (704x480)
back at config time, because those genuinely are the best sub-720p streams those units offer.
CLAUDE.md had recorded that six cameras *could* offer H.264 — what was not noticed is that the
config already pinned it. **The capability was sitting in `opentrueview.json` unused.** Worth a
general lesson: before building a feature for a subset, read what the config already decided.

Measured on the live fleet, all six playing at once for 25 seconds:

| Camera | Stream | Timeline vs wall clock | fps | Dropped | Latency |
|---|---|---|---|---|---|
| `.21` | 1280x720 | **1.000x** | 20.1 | **0** | 0.09s |
| `.24` | 704x480 | **1.000x** | 7.9 | **0** | 0.82s |
| `.32` | 640x352 | **1.000x** | 7.0 | **0** | 1.48s |
| `.20` | 640x352 | **1.000x** | 4.0 | **0** | 2.60s |
| `.25` | 640x352 | **1.000x** | 4.0 | **0** | 2.41s |
| `.31` | 640x352 | **1.000x** | 4.0 | **0** | 2.23s |

Latency tracks the GOP: the Reolinks' substreams run a 4.0s keyframe interval (not the 2.5s the
config records for their *main* stream) and a new viewer cannot start before one arrives.

The pictures were checked against the camera's *own* JPEG through the stills path — two entirely
independent routes off the same camera — and correlate **0.80-0.95**. That is a stronger check
than a screenshot: it proves the video is the scene it claims to be, not merely that something
decoded.

Load went **down**. The wall's snapshot rate fell from ~8.7/sec to **4.4/sec** because six
cameras stopped being polled, and `.32`'s video costs **161 kbps** — less than polling its
snapshots did, with no JPEG encode asked of the camera at all.

Four design points, each of which was paid for during the build:

- **One RTSP session per camera, however many people are watching.** Verified: three viewers of
  `.32` opened together each received byte-identical streams (296,434 bytes, 91 messages) within
  30 ms of each other. This is not an optimisation — every camera already carries two sessions
  from Blue Iris plus up to two from the recorder, and a session per browser tab is how a wall
  left open on three screens starts costing recording frames.
- **One frame is deliberately held back.** A sample's duration is only knowable once the *next*
  frame's RTP timestamp arrives. `Fmp4Writer.WriteFragment` grew an optional `nextRtpTimestamp`
  for this; without it a single-frame fragment falls back to a flat 25 fps and a 4 fps camera's
  timeline runs six times too fast. The cost is one frame of latency and the gain is the 1.000x
  column above.
- **Stills underneath, always, and video only once a frame has decoded.** The lesson from the
  recorder applies directly here: `canPlayType('...hvc1...')` returned **"probably"** on the very
  host that then failed to decode. So the switch to video is driven by `timeupdate` actually
  advancing, never by a capability query, and `video.onerror` puts the tile straight back on
  stills.
- **Refusals distinguish "not yet" from "never".** A camera the server cannot hand to any browser
  is refused with `fatal: true` and the page stops trying; a dropped session is not, and the page
  reconnects with backoff. *(Written when HEVC was refused server-side. It is not any more — see
  the next section — so `fatal` now means only a substream that is neither H.264 nor H.265, or a
  password that could not be read. A machine that cannot decode is the page's business now, and
  it remembers.)*

Expanding a tile offers both, because neither wins outright: **video** is the substream moving at
640x352, **still** is the main stream at 2560x1440 once a second. Motion is what you expand for
most of the time; detail is what you expand for when you are trying to read something. The
expanded viewer is a second subscriber on the *same* session, so it costs the camera nothing.

### Live video on every camera: the HEVC refusal was wrong

Done 2026-08-19. **All fourteen tiles are live video.** The change to `LiveStream` was almost
entirely *deletion*: the check that refused any substream that was not H.264.

**The refusal was built on a real measurement applied to the wrong thing.** This file has recorded
since the recorder was written that Chromium on this host refused an HEVC file FFmpeg decoded
without a single error — true, and that file was **3840x2160**. Live video only ever uses the
*substream*. Re-measured by feeding recorded fMP4 substream segments straight into a
`SourceBuffer`, every HEVC size on the fleet played: **320x240, 352x240, 640x360, 704x480 and
1024x480**, 2.5 s each, no error. Only the 4K main stream still fails. **The limit is picture size
and decoder level, not the codec** — and eight cameras had been on stills for it.

The lesson is the one already written here in three other places, and this was the last place in
the project still breaking it: **decide a decode question by attempting it, never by inspecting a
codec name.** `LiveStreamHub.Supports` now asks only whether the camera has a substream at all.

**The decision belongs to the viewer's machine, not to the server.** A leasing-office desktop with
no HEVC decoder will fail where this host succeeds, so `index.html` remembers what *this* machine
was shown it cannot decode, in `localStorage`, for a day. Re-opening ten doomed RTSP sessions on
every page load is real load on cameras that are also recording; a day is short enough that a
browser update or a new graphics driver gets re-tested for the price of one failed session. The
stills layer underneath is unchanged, so a failure still degrades rather than breaks.

Measured with all fourteen playing at once, 30 seconds, this host:

| | Result |
|---|---|
| Tiles on video | **14 of 14** |
| Timeline vs wall clock | 0.96-1.07x (the spread is a background tab, not drift) |
| fps | each camera's own: 20 on `.17` and `.21`, 3.6-8 on the rest, 26.7 on `.26` |
| Dropped frames | **0 on eleven of fourteen**; 16, 20 and 5 on `.27`, `.31`, `.32` |
| Buffer ahead of the playhead | 0.5-2.8 s, tracking each camera's keyframe interval |
| **Server cost, all 14 streams** | **9.1% of one core, 109 MB** — it is remuxing, not decoding |

**What it costs the fleet** is one more RTSP session per camera while the wall is open, and *zero*
snapshot polling for any camera showing video — the same trade that made the six cheaper than
stills. Every camera now carries two sessions from Blue Iris, one from the wall, and up to two
from `run`. Nothing has hit a session cap, but this is now the most sessions this fleet has ever
carried at once and it is the first thing to check if unexplained stream drops appear.

#### The codec string, and the recorder bug it exposed

The one part of this that a browser can reject outright is the RFC 6381 codec string: get it wrong
and `addSourceBuffer` throws and the tile never starts. For H.265 it is
`hvc1.{space}{profile}.{compat}.{tier}{level}.{constraints}` — e.g. `hvc1.1.6.L120.80` — and the
fields come out of profile_tier_level in the SPS. Two things in the format are easy to miss: the
**compatibility flags are written in reverse bit order** (Main's `0x60000000` becomes the "6"
everyone recognises), and the **six constraint bytes drop their trailing zeros**.

The first attempt produced `hvc1.1.C0000006.L0.00.00.03.00.00.03` — a string naming **level
zero**, with `03` bytes scattered through it. Those `03`s are the tell: **emulation prevention.**
An encoder inserts a `0x03` after any pair of zero bytes so a start code cannot appear inside a
NAL, and profile_tier_level is *mostly zero bytes*, which makes it one of the likeliest places in
the whole bitstream to contain one. Reading it raw shifts every field after the first pair of
zeros.

**And `Fmp4Writer` had exactly the same bug, in the recorder, since the day it was written.**
`hvcC` copies those same twelve bytes by offset for the same reason, and it was copying them
escaped. Confirmed by reading the box out of a segment recorded this morning:

```
old   hvcC 01 01 60 00 00 03 00 80 00 00 03 00 00 f0 ...   compat 60000003, level 0x00
new   hvcC 01 01 60 00 00 00 80 00 00 00 00 00 78 f0 ...   compat 60000000, level 0x78 = 4.0
```

So **every H.265 file OpenTrueView has ever written carries a malformed decoder configuration
record** — wrong compatibility flags, shifted constraint flags, and a general_level_idc of zero,
which is not a level at all.

**Why nobody noticed, and why that is the interesting part.** Decoders take the real parameter
sets from the arrays inside `hvcC`, which are stored verbatim and were always correct, and largely
ignore the record's own copy of the profile fields. So FFmpeg decodes those files perfectly,
`ffprobe` reports `Main, level 120` for old and new files alike — reading it from the bitstream,
not from the box — and Chromium plays them. The file is wrong in a way that only appears if
something trusts the container over the bitstream, which some hardware decoders and stricter
players do. It is the exact inverse of this project's standing rule: here *we* were the ones
writing a container that disagreed with the stream inside it.

Old recordings are not rewritten — they play, and rewriting an evidence archive to fix a field
nothing reads is a worse idea than leaving it. Files written from now on are correct. Verified on
a fresh 45-second recording of `.23`: 268 frames written, **268 decoded by FFmpeg with no
errors**, and the corrected `hvcC` above.

### Reolink replays stale sessions, and it silently corrupts recordings

This is the most important finding of the session, and it is **not** confined to the live path —
it was a live bug in `RtspClient` that any recorder reconnect could hit.

**What happens.** A Reolink that still believes in an earlier RTSP session sends that session's
RTP down the *newest* interleaved TCP connection. Measured on `.25` and `.32`: one connection
delivering **three** simultaneous RTP streams, identical frame sizes, three unrelated random
timestamp bases, each advancing correctly at 4 fps. Earlier in the session `.20` was delivering
**five**. The count grows with every connection that is not torn down cleanly.

**Why it is dangerous.** Fed into one depacketiser they assemble into a plausible-looking frame
sequence whose neighbours' timestamps differ by *hours* — observed sample durations of 950,485,683
and 872,832,240 ticks, i.e. ~10,500 seconds each, between frames a quarter of a second apart. The
recorder bakes RTP timestamps into the file as real timing, on purpose, so this lands in the MP4
as truth. Nothing throws. Nothing looks broken until someone plays the clip.

And it is worst exactly where it matters: **every reconnect is a transient the supervisor is
designed to absorb**, so the camera most likely to be corrupted is the one that has been dropping
and recovering all night.

**Two fixes, both in the shared client:**

1. **Lock onto one SSRC.** RFC 3550 says an RTP session carries one synchronisation source;
   `RtspClient.ReadPacketsAsync` now takes the first SSRC it sees and drops the rest, counting
   them in `ForeignPackets`. Both recorders report a non-zero count rather than swallowing it —
   a camera doing this is a fact the operator should be told, not a detail to absorb silently.
2. **Send TEARDOWN.** Closing the socket is not enough; the session stays registered and the
   camera replays it onto the next connection. The recorders already did this; the new live path
   did not, which is what created the mess that exposed the bug. *We were causing it.*

**A third bug fell out of the same behaviour, and it is the more general one.** CLAUDE.md already
recorded that "RTSP messages can arrive interleaved with media, so the reader must consume a whole
message". **The mirror case is also real: media can arrive in front of an RTSP reply.** A Reolink
pushes RTP for its stale session as soon as the connection opens, so `DESCRIBE` and `PLAY` were
reading binary as a status line and reporting `PLAY failed: 0 <a screenful of rubbish>RTSP/1.0 200
OK` — a camera answering **200 OK**, reported as broken. `SendOnceAsync` now skips any interleaved
frames sitting in front of a reply. Treat the two directions as one rule: **on an interleaved
connection, either kind of data can precede the other, and both readers must skip what they are
not looking for.**

Verified after the fixes: all six cameras play, `record` on `.20`'s substream wrote 88 frames and
FFmpeg decoded **88 with no errors**, and the self-test still passes.

### A status-line convenience took the whole wall down

Found the same day, in code that predated all of this. `SnapshotProxy` measures service time per
*variant* — `{id}|{main|sub}|{width}` — because a camera answers a 480 px substream tile and a
full-size main-stream expansion at very different speeds. `PollIntervalsMs()` folded those keys
back to `{id}` with `ToDictionary`, **which throws on a duplicate key**.

So the first time anyone expanded a tile, that camera gained a second variant, and because the
dictionary was rebuilt on *every* snapshot request, **every camera's snapshot began returning 500**
— the entire wall went dark, not just the expanded tile. Replaced with
`PollAfterMs(id, main, width)`, which answers for the exact request being served. The header is
more honest too: `.17` now reports 200 ms for its substream and 655 ms for its main stream, a
distinction the per-camera map could not express even when it was not throwing.

Two general shapes worth keeping: *a nicety must not be able to break the picture*, and *an
aggregation that discards a key is a bug waiting for the second key to arrive.*

## The settings pages: health, cameras, and one implementation of each

Built 2026-08-19. `/health.html` in the browser, `config check [camera] [--wire]` on the command
line, and **both run the same code** — `CameraHealth.InspectAsync`. Two implementations of "is
this camera healthy" would drift, and the one in the UI would be the one people believed.

**Everything it reports is measured against the camera, never read back from it.** That is the
standing rule here and it has now been paid for four times — the codec, the picture size, the
keyframe interval, and the GOP that `.45` accepted and never applied. A health page that echoed
ONVIF's own claims would confidently show a 1s GOP on a camera sending 4s, which is worse than
showing nothing at all.

Six checks per camera: password readable, ONVIF answering, the SDP codec against what is stored,
whether an event service exists, whether there is a substream, and — only when asked — the
keyframe interval measured on the wire.

**Failures and notes are different things, and the split is deliberate:**

- **ONVIF being down is a note, not a failure.** A camera whose ONVIF has fallen over — `.17`
  does this — still streams, and the recorder is built to keep the safety net running when it
  does. Marking that red would train people to ignore red.
- **A codec disagreement is a failure.** Recording it produces clips that only fail on playback,
  months later, when someone needs them.
- **No event service is a note**, and the advice depends on what is already configured: a camera
  already on pixel detection is covered, one that is not gets told to be.

**The keyframe measurement is opt-in because it is the only check that costs the fleet
anything** — twelve seconds of main stream per camera, against cameras that are also recording.
Without it the whole fleet checks in about 25 seconds.

Verified on the live fleet: **14 of 14 healthy**, and `--wire` on `.45` reproduces the documented
lie exactly:

```
keyframes  .   4.00s on the wire, 4.1 fps - the config says 1.00s
               this camera accepted a setting it never applied, so pre-roll will overshoot
               by up to 4.0s. It needs changing in its own web UI, or a reboot
```

That ordering matters: the disagreement is reported *before* the plain "your GOP is too long"
warning, because it is the more dangerous finding. A camera that is simply slow can be tuned; a
camera that reports success and does nothing will silently keep a wrong pre-roll assumption in
the config forever.

### Encoder controls, and three layers of not believing a camera

Done 2026-08-19. `CameraTuner` is the shared implementation — the third thing extracted this way
after probing and health, for the same reason: a second implementation would eventually disagree
about *whether a camera had done what it was told*, which is precisely the question this exists
to answer.

Frame rate, keyframe interval and bitrate are on the camera and not in `opentrueview.json`, and the
no-transcode rule forces that: without decoding there is no way to drop frames from an H.264 or
H.265 stream, because every non-keyframe is a delta from its predecessor. So there is nothing for
the recorder to do with a frame-rate preference except pass it on — and then check.

**A camera can decline in three ways, and only the first is loud:**

| | What happens | Who does it here |
|---|---|---|
| 1 | The SOAP call faults | rare |
| 2 | It succeeds and the camera reports the **old** value | all four Reolinks — their encoder config is effectively read-only |
| 3 | It succeeds, reports the **new** value, and keeps sending the old one | `.45` — reports 1.0s, emits 4.0s |

Only opening the stream catches the third, which is why `verify` exists and why it costs twenty
seconds. A readback cannot tell case 3 from success, and the config would then record a keyframe
interval nothing honours — worse than an outright failure, because nothing would look wrong.

Whatever happens, the config is updated to what the camera **reports**, so it stays an account of
the fleet rather than of our intentions. And "accepted but ignored" is rendered as its own
outcome — amber, not green and not red — because it is neither.

Verified through both the CLI and the endpoint, using writes that are idempotent on this fleet:

- `.22`, already at its target: `applied`, readback matches, and the wire says
  `1.00s average keyframe spacing (6.1 fps, 20 keyframes)`.
- `.32`, a Reolink: `ignored` — *"asked for GOP 6, the camera still reports 10"*, with the advice
  to change it in the camera's own web UI. Exactly the documented behaviour.

The page defaults to a dry run and the Apply confirmation says plainly that it changes the camera
itself, not just OpenTrueView.

### Adding and removing cameras from the page

Done 2026-08-19, and it closes the last gap that forced a fresh install to the command line.
`CameraProvision.AddAsync` is the shared implementation, the same way `CameraHealth` is: a UI that
built its own camera entries would eventually pick a different record profile than `config add`
does, and *that* failure surfaces months later as a camera that recorded the wrong stream.

One field an installer already knows — an IP — and everything else is read off the camera. The
probe's findings are shown rather than folded away into a success tick, because they are the
reason to probe rather than ask. Re-adding `.32` reported its real complaint:

```
record GOP is 1.7s, so pre-roll can overshoot by that much.
Set the camera's I-frame interval to 6 (1x its frame rate) in its own web UI.
```

**Re-adding a configured camera refreshes it in place.** Verified on `.32`: same id, same name,
`motionMode pixel` and its threshold both intact, password untouched, still fourteen cameras.
That matters because re-probing is the correct response to changing a camera's settings, and it
would be a nasty surprise if it silently reset the tuning.

**Removing a camera does not delete its footage, and the confirmation says so.** Retention already
refuses to touch a directory whose camera is not configured, and the two must agree — otherwise
removing a camera either orphans footage nothing will ever expire, or deletes evidence as a side
effect of tidying a list. Keeping it is the safe half of that. Verified end to end: `cam-32`
removed, its six files still on disk, `retention` correctly reporting nothing to remove, then
re-added and the whole config diffed back to byte-equivalent.

Incidental: the gateway at `.1` answers ONVIF's path with a web page, so "this is not a camera"
arrived as several hundred characters of HTML in a form field. Capped at 200.

Two more things the settings page can now do, both of which had been CLI-only:

- **`motionMode` and the pixel threshold per camera.** Newly worth surfacing, because `auto` is
  now a real choice rather than the absence of one. The threshold is shown as a percentage,
  because "0.25% of the frame" is what it means to a person, and stored as a fraction, because
  that is what the detector compares against.
- **Password entry.** One way only: `/api/settings` has never carried a password value and still
  does not, so there is nothing to prefill and nothing to leak into a cached page. An empty
  password is accepted as a real value rather than refused — the four Reolinks genuinely have
  none, which is the same distinction `Secret` already draws. Loopback binding was doing real work
  for this endpoint in particular; since 2026-08-20 it is **admin-only** as well, which is what
  makes the binding a choice rather than the only protection.

### Trigger topics, read off the camera

Done 2026-08-19, and it was the last setting that existed only on the command line.

**The page asks the camera what it publishes rather than asking a person to remember it.** The
entire reason `triggerTopics` exists is a camera whose detector arrives under a name the built-in
classifier does not recognise — and nobody knows that name until the camera says it. Expecting an
installer to type `RuleEngine/CellMotionDetector/Motion` from memory is how a feature like that
goes unused. `/api/cameras/{id}/topics` returns the advertised topic set with **what the classifier
currently makes of each one**, so the topics worth ticking are exactly the ones already labelled
*not a trigger*. Ticking writes into the same field that can be typed into, so there is one value
and not two.

**A bug caught in the first click, and worth keeping in mind for any list a camera hands back.**
`GetEventTopicsAsync` returns each topic with its property list appended for display —
`RuleEngine/CellMotionDetector/Motion   [Rule, IsMotion]`. Ticking that put the whole string in the
field, and an override is matched against a live event's topic with `Contains`, so it would have
matched **nothing** and silently stopped that camera triggering anything at all. The endpoint now
splits the name from the annotation and only the name is ever the value. *A string assembled for a
person to read must never be the string a machine matches on.*

**And it answered a question the audit could not.** `.21`, `.22` and `.45` were all condemned
tonight for reporting no motion, and the obvious suspicion was a topic nothing recognised. It is
not: all three advertise `RuleEngine/CellMotionDetector/Motion`, the classifier already treats it
as a trigger, and they subscribe and answer polls. So **a topic override would not fix them** —
their detectors are switched off or unconfigured in their own web UIs, which is a job for the
camera and not for `opentrueview.json`. That took one click per camera to establish and would have
taken an evening of guessing without it.

**The fleet uses two topic names, not one, and that was not noticed until 2026-08-21.** Everything
written down here says `RuleEngine/CellMotionDetector/Motion`. `triggers` over the archive found
that **`cam-27` reports under `VideoSource/MotionAlarm`** and is the only camera that does — 56 of
its clips were cut by it. The classifier already recognises it, so nothing was broken; what matters
is that **two Hikvision-family units use two different names**, which is exactly the situation
`triggerTopics` exists for and exactly the thing nobody thinks to check on a new install. Worth
reading the topic column of `triggers` after adding any camera.

Object classes sit next to it as a plain comma-separated field. On this fleet it is close to
decorative — one camera of fourteen classifies anything — but it is per-camera precisely because
of that.

## The clip archive

Built 2026-08-19 — next-step 13. `clips` on the command line, `/clips.html` in the browser.

**The index is the footage tree, not a database, and that is a decision rather than a shortcut.**
The notes had planned MariaDB. The disk is already the authority here: clips are filed under
`{root}/{camera}/{yyyy-MM-dd}/` precisely so retention can be a directory delete, and every
storage decision above rests on that. An index that lives beside the footage inherits all of it
for nothing — it is deleted when the footage is deleted, it survives a copy to another disk, it
needs no service running, no schema migration and no NuGet package, and it can always be rebuilt
by walking the tree. A database buys query power this does not need yet: fourteen cameras at a
hundred clips a day for thirty days is forty-odd thousand entries, which is a listing rather than
a query problem. `ClipIndex.Query` is the seam if that ever changes — nothing above it touches
the filesystem.

**Two sources, and the fallback matters more than the fast path.** `ClipRecorder` writes a small
`<clip>.mp4.json` sidecar as it closes each clip, carrying what only the recorder ever knew: where
the trigger landed inside the file, what raised it, how many frames went in. Where no sidecar
exists the entry is reconstructed from the filename and the file itself. That is the difference
between an archive with holes in it and one that is merely thinner in places, and for an evidence
store it is the whole ballgame — every clip recorded before today is in exactly that state, and
all four of them list correctly.

**The fallback is late by the pre-roll, and it is worth knowing why.** A clip is *named* when it
opens, which is the moment of the trigger, but the footage begins a whole pre-roll earlier.
Measured on `.26`: file named `134345`, footage starts `134334`. So an entry read off the filename
is 10.7s late — precisely the interval someone searching for "just before it happened" cares about
most. The sidecar is what fixes that, and the listing marks which entries have one.

**Thumbnails are rendered on demand and kept.** Rendering at record time would put an FFmpeg
launch on the recording path for every clip, and most clips are never looked at. Rendering per
request would cost ~250 ms on every scroll. So the first request renders and writes `<clip>.jpg`
next to the clip, and everything after is a file read. Measured: **296 ms to render from a 4K HEVC
clip, 1-3 ms cached, ~9 KB each** — 54 KB for the whole archive so far. It lands inside the day
folder, so retention deletes it with the footage and nothing else has to know it exists.

**The frame is taken at the trigger, not at the start** — for the same reason the fallback is
late. Frame zero of every clip is reliably a picture of a scene where nothing has happened yet, so
thumbnailing it would make every card in the archive look identical.

**The player says why when it cannot play something.** Ten of fourteen cameras record HEVC.
Opening `.26`'s clip reproduces the documented failure exactly — the container parses, the
duration and dimensions read fine, seeking works, and then
`DECODER_ERROR_NOT_SUPPORTED: GetVideoDecoderConfigCount failed`. The page catches it and says the
file is fine and to open it in VLC, rather than showing a black rectangle. `.20`'s H.264 clip
plays normally: 3072x1728, 88s, zero dropped frames. Same rule as the live wall — **a real decode
attempt with an error handler, never a capability query.**

Incidental but useful: clips now record *what* triggered them, not just the object class. On this
fleet the class is almost always null — one camera of fourteen classifies anything — so without
this the archive could not distinguish a camera-detected clip from one the pixel detector cut. It
shows as `RuleEngine/CellMotionDetector/Motion` or `pixel`, which matters more now that the
trigger audit can switch a camera over on its own.

```
clips [camera] [--days n] [--all]     newest first, grouped by day
```

## Reviewing the footage: `/review.html`

Built 2026-08-19. The clip archive answers *"show me what triggered something"*. This answers the
question the continuous tier exists for and nothing could ask until now: **"show me 14:20 to 14:40
on that camera, whether or not anything decided it was worth recording"** — with slow motion in
both directions, frame stepping, and a clock that reads the time of day rather than an offset into
a file.

Until this existed the continuous tier was **write-only**. Fourteen days of substream footage were
being recorded, retained, costed and swept, and there was no way to look at any of it short of
finding the file on disk. That is a strange thing for a safety net to be, and it is the gap this
closes.

**The timeline is the page.** A 24-hour ruler carrying both tiers at once: a bar for every
continuous segment, a mark for every motion clip, and a playhead. Scroll zooms about the cursor,
drag scrubs, and clicking a moment loads whichever file covers it — *which file that is, is
OpenTrueView's problem and never the reviewer's*. Clips and segments are the same timeline because
they are the same day: find the moment in the substream, then switch to the main stream for the
detail, at the same wall clock.

**A gap in the bar is time nothing was recorded, and it is never smoothed over.** Running off the
end of a segment says so — `6m53s with nothing recorded — skipped to 13:43:18` — rather than
sliding silently into the next one. The distinction between *nothing happened* and *nothing was
recorded* is the entire difference between footage that exonerates and footage that misleads, and
a review tool that blurs it is worse than no review tool.

### Four things about playback that are not obvious

**1. There is no reverse playback in HTML video.** A negative `playbackRate` is not implemented in
any shipping browser, so backwards is done by seeking: every animation frame moves `currentTime`
back by the elapsed wall clock times the rate. It therefore lands on the nearest decodable point,
which means **reverse is exactly as smooth as the camera's keyframe interval** — the eight cameras
now at a 1s GOP scrub cleanly, the four Reolinks at 1.7-2.5s and `.45` at 4s step. That is the
encoder showing through, not a defect, and it is one more thing the GOP fix bought. A seek still
in flight is never given another on top of it, or the decoder spends the whole time seeking and
presents nothing.

**2. The frame interval is measured, never assumed.** Main streams here run 4-20 fps and the
substreams differ again, so a hard-coded 1/25s step would be wrong on every camera on this fleet.
`requestVideoFrameCallback` times the frames the browser actually presents and the median gap is
used, so one press of the step key really is one frame. Same rule as everywhere else here: the
bitstream is ground truth, ONVIF and convention are hints.

**3. The clock stops when the picture does.** In rendered-frame mode the playhead freezes the
moment it outruns the buffer. A clock that carried on past the last frame would be putting a time
under a picture from a different moment, which in an evidence tool is the one unforgivable bug.

**4. Running out of frames while *paused* is not the same event as running out while playing.**
Both look identical from inside the player - the buffer is empty - but the first is someone
parking the playhead at the end of a segment, and jumping them seven minutes down the timeline for
standing still is its own kind of lie. Only playback crosses a boundary. Found by testing, after
the first version teleported a parked playhead.

### The frame server, and what it is really for

`FrameServer` renders runs of frames out of recorded footage as JPEG, and it is what takes review
from six cameras to **all fourteen**.

**The problem it solves is measured, not assumed.** This host's Chromium refuses `.23`'s 3840x2160
HEVC clip with `DECODER_ERROR_NOT_SUPPORTED: GetVideoDecoderConfigCount failed` while FFmpeg
decodes the same bytes without a single error — the failure CLAUDE.md has recorded since the
recorder was written. Ten of fourteen cameras record HEVC main streams, so without this the clip
tier is reviewable on four cameras and unreviewable on ten.

**It does not break the no-transcode rule**, and the reason is worth stating precisely: that rule
governs the *recording* path. Nothing rendered here is ever written to the archive, and the clip
itself is still served untouched to anything that can play it. Review is also not real time, which
is exactly why this is affordable and why a transcoding relay for the *live* wall still is not.

**A run, not a frame — that is the whole trick.** The expensive part is the process launch and the
seek, not the decoding. Measured on this fleet:

| Request | Cost | Per frame |
|---|---|---|
| 1 frame, 352x240 HEVC substream | 70 ms | 70 ms |
| **12 frames, 352x240 HEVC substream** | **121 ms** | **10 ms** |
| 1 frame, 3840x2160 HEVC clip at 960 px | 377 ms | 377 ms |

So two seconds of substream footage costs about one frame's worth of work, and the client buffers a
run ahead of the playhead and shows the frames on its own clock. Concurrency is capped at a quarter
of the cores: review happens while the recorder is running, and the recorder is the reason the
footage exists at all.

The client splits the run on JPEG start markers, which is safe because inside entropy-coded data
every `FF` is followed by `00` — a bare `FF D8 FF` is always a real marker and never picture data.

**Verified on live footage**, playing at ¼x with the browser's decoder entirely out of the loop:

| Case | Result |
|---|---|
| `.23` substream, 352x240 HEVC, ¼x forward | 996 ms of footage in 4.0 s of wall clock (want 1000) |
| `.23` substream, ¼x reverse | −1000 ms in 4.0 s |
| Frame step | 167 ms — exactly 1/6 s, the rate that camera is pinned at |
| `.23` **4K HEVC clip**, ¼x, rendered at 960x540 | 1246 ms in 5.0 s, no stall, 24 frames buffered |
| Clip archive → "Open in review" → decode fails → frames | automatic, and it lands on the same moment |

The switch to rendered frames is driven by **`video.onerror` — a real decode attempt** — never by
a capability query, for the reason this file has recorded since the first HEVC clip:
`canPlayType('...hvc1...')` answers `"probably"` on this very machine for files it then refuses.

### The clip player got the same transport

`/clips.html` no longer hands the browser's own control bar to an evidence file. Same speeds, same
reverse, same frame stepping, a time-of-day clock, and a scale with the trigger marked on it — the
implementation is shared (`wwwroot/review.js`), for the same reason `CameraHealth` is shared
between the health page and `config check`. When the browser cannot decode a clip, the player links
to the review page rather than growing a second copy of the frame path.

One thing that fell out of this: **a clip with no sidecar has no length in the listing** — the
archive deliberately refuses to launch ffprobe per clip to find one — so its scale would have
collapsed to zero width. The file knows its own duration by the time metadata loads, and that is
where the extent now comes from. Verified on `.20`'s un-indexed clip: 88 s recovered, scale
`08:52:07 → 08:53:34`.

### Segment durations, and why not the obvious answer

A continuous segment carries no sidecar — it is written by the second, forever, and one sidecar per
segment would be tens of thousands of files for the tier whose whole value is being cheap. ffprobe
per segment is worse: a day of five-minute segments is 288 process launches for one page of
timeline.

So a segment ends **when it was last written to**, capped by the next segment's start. The obvious
answers are both wrong, and the fleet proves it: `cam-32`'s six segments on 2026-08-19 have starts
up to **3.8 hours apart** and not one of them runs longer than 99 seconds, because the recorder was
started and stopped through the morning. Taking the next start as this one's end would have drawn
six bars covering the whole morning and claimed footage that does not exist.

### What is still limited

- **The picture is only as good as the tier.** Continuous is the substream: 320x240 on `.27` and
  `.45`, 352x240 on four more. For reading a plate or a face, switch to the clip — that is what the
  tier toggle is for, and what the two-tier design was always for.
- **Rendered-frame mode is not live.** It buffers ~2 s ahead, so a stall is possible on a 4K clip
  at 4x or more. The clock stops rather than lying about it.
- **Nothing above ½x is worth much on a 4 fps camera** — sixteen real frames a second means four
  distinct pictures. The slow end is the useful end here, which is why the rate buttons are
  crowded below 1x and thin above it.

## Motion detection for cameras that report none

Built 2026-08-19. Four Reolinks advertise `RuleEngine/CellMotionDetector/Motion` but have never
been observed to fire it, so without this they contribute a continuous substream and no clips
at all. `PixelMotionDetector` + `FrameDifferencer` fill that gap.

**It decodes, and that does not break the no-transcode rule.** The recording path still never
decodes anything — nothing the detector produces is ever written. Detection needs pixels, so
frames go to **FFmpeg as a subprocess** (permitted; linking is not) and come back as 160x90
greyscale at 4 fps, about 14 KB a frame.

**Fed over stdin, not pointed at the camera.** Two consequences, both deliberate:
- No second RTSP session. It consumes the substream `ContinuousRecorder` is already pulling,
  through the `FrameReceived` seam built for it. Pixel detection therefore *requires* continuous
  recording to be on for that camera, which `run` says plainly rather than silently doing nothing.
- **No camera password in any command line.** Pointing FFmpeg at an RTSP URL would put the
  credential in argv, which this project avoids everywhere else.

Detection is best-effort by construction: a bounded drop-oldest channel, so a stalled decoder
costs detection latency and never back-pressures the loop that is also feeding the recorder.
A detector that dies is logged and the substream keeps recording.

### Three things that cost time here, all silent failures

**1. FFmpeg flags that produce nothing.** Measured against a captured Reolink substream, out of
14 decodable frames:

| Flags | Frames out |
|---|---|
| `-flags low_delay` | 14 |
| `-probesize 32 -analyzeduration 500000` | 14 |
| `-analyzeduration 0` | **0** — disables stream detection entirely |
| `-fflags nobuffer` | **0** — on a raw elementary-stream pipe |

Both failures look exactly like a missing decoder from the outside. The probe limits are not
tuning either, they are required: FFmpeg's defaults buffer 5 MB or 5 seconds before emitting
anything, and a 64 kbps substream needs *ten minutes* to produce 5 MB. **Do not add
`-fflags nobuffer`.**

**2. The default threshold was wrong by 3x, in the direction that hides subjects.** "About 1% of
the frame" sounds conservative and is not: most of this fleet is 4K, and scaled to 160x90 a
person at moderate distance is roughly 4x12 pixels — **0.33% of the picture**. The original
0.8% threshold ignored exactly the subject the camera exists to catch, silently. The default is
now **0.25%**, and the self-test pins both ends: a person-sized object (1.22%) triggers, a
distant one (0.33%) triggers, low-level sensor noise (0.00%) does not.

**3. Whole-frame changes are suppressed.** Above 70% changed it is the IR cut filter switching
at dusk, a security light, or headlights raking a wall — not a subject. Left in, every camera
triggers twice a day at exactly the hours nobody is watching. Partial-frame lighting - a lamp
over part of the view - is a separate and harder case, and is handled below.

### Telling a lamp from a person

Built 2026-08-20, closing what was then next-step 6. `FrameDifferencer` has always suppressed whole-frame
changes above 70% - the IR cut filter switching, headlights raking a wall - but cam-23's
parking-deck light is a *partial*-frame change at 6.4-7.6% and slipped straight through, 23 clips
an hour, all night. The soak's own note said this wanted designing against the clips rather than
guessing, and the clips were on disk to design against. This is what they said.

**The rule, in one line: a change far larger than any person, all of it moving the same way, with
the scene still on both sides of it, is a light rather than a subject.**

Measured on this fleet's own footage - five lighting events across three cameras, against fourteen
consecutive frames of a real subject on cam-26:

| | same sign | frame before | frame after |
|---|---|---|---|
| cam-23's light, x8 | **100%** | 0.00% | 0.00% |
| cam-29 and cam-30 at dusk | **100%** | 0.00% | 0.00% |
| cam-26, a real subject | **50-58%** | 1.2-3.7% | 1.2-3.7% |

Both halves are needed and neither is sufficient. **One-signed** is the physics: a light going out
darkens everything it lit and brightens nothing, while a subject crossing a scene darkens what it
covers and brightens what it uncovers. But something pale arriving in a dark scene is one-signed
too - the case CLAUDE.md warned about when it said this needed designing - so the verdict is
**held for one frame** and only becomes suppression if the scene is still again. A step change in
the scene is over by the next frame; a subject is not.

**Stillness is required on both sides.** A light changing in a scene that is already moving is not
worth suppressing: the clip is open regardless, so there is nothing to save and a subject to risk.

**What it costs is one frame of trigger latency - 250 ms against a ten-second pre-roll - and only
for changes that are one-signed and larger than any person.** Nothing else is delayed by anything.

**The safety argument is the 3% floor, not the thresholds.** A person at moderate distance is
0.33% of the frame and 1.22% close up; nothing that could be a subject is put to this test at all,
so the worst a mistuned rule can do is decline to suppress. That is the same direction the
whole-frame ceiling already errs in - it is 70%, not 40%. Pinned by the self-test, now **100
checks**, in all four directions: the light is suppressed, a pale object that keeps moving still
triggers one frame later, a subject-sized change is never held however one-signed, and a lighting
change during motion is left alone.

**The elegant theory was wrong, and the footage is what said so.** The first design fitted the
brightness change against the starting brightness, on the reasoning that illumination is
*multiplicative* - dim a lamp to 0.8x and every pixel it lit keeps 80% of what it had - while a
flat object is *subtractive*, replacing whatever was there with its own colour whatever that was.
That predicts a clean straight line for a lamp and a slope of -1 for a white shirt, and it would
have separated the two beautifully. Against cam-23's actual light it scores **0.13 to 0.21**, and
only 13-18% of the changed pixels land where the fitted scale says they should. The light does not
scale the region uniformly; it lights part of it. Both numbers are still measured and reported by
`motion --explain`, because seeing them is what settled it, but neither decides anything.

```
motion x --file <clip> --explain
```

shows every change large enough to be tested, with what the scene looked like on either side of
it, and what the rule made of it. It is the instrument this was designed with:

```
  frame     at      area  same sign    R2   scale    before     after  verdict
     44   11.0s   7.22 %     100 %  0.21   0.82x   0.00 %   7.22 %  motion
     45   11.3s   7.22 %     100 %  0.21   0.82x   7.22 %   0.00 %  lighting
```

### And it does not save this site a byte, yet - which is the more useful finding

**cam-23's clips are cut by the camera's own detector, not by ours.** Every sidecar on those
23-an-hour clips reads `RuleEngine/CellMotionDetector/Motion`, because cam-23 is one of the six
cameras whose own detector the soak found to be working, so `auto` stands our observer down
entirely. Suppressing a light in a detector that is not the one pulling the trigger changes
nothing at all.

What it does is turn next-step 2 from "not a code change" into a choice with evidence behind it.
Scored across cam-23's own clips, our detector and the camera's disagree exactly where it matters:

| cam-23 clips | pixel detection triggers |
|---|---|
| Daytime (13:35, 17:00, 17:38, 18:03, 18:37) | **119 to 1,039 frames, 41-79% of each clip** |
| Night (20:23 through 02:51, sampled every ninth clip) | **0 or 1 frames** - and every one of them carries a suppressed lighting event |

So `config set cam-23 motionMode pixel` would keep the daytime detection and stop essentially all
of the night's clips, and it is now a decision that can be made from numbers. It is **deliberately
not applied here**: it swaps a working camera-side detector for ours on a live security camera,
and that is the site's call rather than a build's. Worth a day's comparison first - the same
`motion --file` sweep, run against a day's clips after the switch.

The other eight cameras need no such decision, because pixel detection is *already* the trigger on
all of them - the four Reolinks by pin, and `.17 .21 .22 .45` by the audit's promotion. On those
the suppression is live from now on, and the 23:00 sweep found lighting events on cam-20 and
cam-21 that will no longer cut a clip.

### Tuning it

Sensitivity cannot honestly be chosen at a desk. Two instruments:

```
motion <camera> [secs]              live meter; walk in front of the camera
motion <camera> [secs] --map        where in the frame the change is, and what ignoring it buys
motion x --file <clip.mp4>          score footage you already have, and get a suggested threshold
motion x --file <clip.mp4> --explain  every large change, with what the lighting rule made of it
```

`--file` answers the question that actually gets asked: *would this threshold have caught the
thing we missed*. Verified on real footage — a Blue Iris clip scored 5 trigger frames across 3
bursts, while two static live scenes peaked at 0.07%, well under the threshold. Both the live
and file paths were checked against the *same* 20 seconds of `.17` substream and agreed.

### Trigger source selection

`motionMode` is `auto` (default), `onvif`, `pixel`, `both`, or `off`.

**The four Reolinks are set to `pixel` (2026-08-19).** They advertise
`RuleEngine/CellMotionDetector/Motion` and never fire it — they are old units on old firmware,
so their ONVIF implementation is advertisement without substance, the same way their encoder
configuration accepts writes and ignores them. `auto` cannot tell that apart from a working
detector, so it is set explicitly rather than guessed. Treat a Reolink's ONVIF surface as
read-only and largely decorative; the RTSP stream is the only part of it that is real.

**`auto` now checks rather than assumes** — built 2026-08-19 as `TriggerAudit`, and it is what
closes next-step 18. It used to answer "does this camera have an event service" and treat yes as
"this camera reports motion". That is wrong for four of fourteen here, and it produces the
quietest failure the system has: a camera streaming perfectly, subscribed successfully,
recording no clips at all, night after night, with nothing anywhere to say so. The Reolinks were
found by hand.

**The instrument is pixel detection, and that is the whole idea.** Counting zero events proves
nothing on its own — a camera watching an empty corridor at 3am is *supposed* to report nothing.
What separates a broken detector from a still scene is a second, independent opinion about
whether anything moved, and we already have one running on the substream the continuous recorder
is pulling anyway. So under `auto` the pixel detector runs as an **observer**: it witnesses and
does not cut clips. Then:

| Evidence | Verdict | What happens |
|---|---|---|
| The camera's own detector fires, ever | `OnvifWorks` | Immediately. The observer is **stood down** — nothing left to check. |
| 3+ separate occasions of motion, none of them reported, after a 10-minute grace — **and its event service was answering polls throughout** | `OnvifSilent` | The observer is **promoted to a trigger** for the rest of the run, and the run says what to pin. |
| The same, but **its event service never answered a single poll** | `OnvifUnreachable` | Observer promoted just the same, but it is named as a camera to fix rather than one to pin. Added 2026-08-19 after the soak caught `.17` being condemned for a fault it did not have. |
| Nothing at all for 6 hours | `NothingMoved` | Said once. Not a fault — but that detector has still never been tested. |
| Anything less | — | Keep watching, say nothing. |

Occasions, not frames: the detector fires several times a second while something is moving, so
one person crossing the view is one piece of evidence and not twelve.

It is the same rule that already governs the codec, the dimensions and the keyframe interval on
this fleet, applied one layer further out: **ONVIF is a statement of intent, and only something
measured settles it.** The promotion is deliberate — recording nothing is a worse outcome than
recording more than expected, and it is justified by measurement rather than by advertisement.
It is deliberately **not** written back to `opentrueview.json`: that is a standing decision about the
site, so the run says loudly what to pin and leaves the pinning to whoever runs it.

**What it costs, measured:** an observer is **~0.8% of one core** (four of them consumed 0.9 CPU
seconds over 30 seconds of wall clock). Ten would be under a tenth of a core, which is why the
observers start eagerly rather than being deferred until the grace period expires — the
complexity of starting and stopping detectors inside the recording supervisor is not worth
saving that.

Two things to know when testing it: a `run --for <secs>` shorter than the 10-minute grace can
never reach a verdict against a camera, by design; and the observer decodes **HEVC substreams
too**, so the audit covers the whole fleet and not only the H.264 cameras.

Verified on live hardware, `run cam-22 cam-26 --for 150`:

- `.26`'s own detector fired at 76s → clip with 10.8s of pre-roll → at the next audit tick,
  `audit  its own detector fired, so it is real - pixel observation stopped`. Summary:
  `trigger audit: its own detector fired 8x - working`.
- `.22` saw nothing move and reported nothing: `trigger audit: nothing moved, so its detector is
  still untested` — which is the honest answer, not a clean bill of health.
- `.32`, pinned to `pixel`, gets no audit at all and behaves exactly as before. A mode set by
  hand is a decision already made.

The decision rules are pinned by the self-test in both directions, because both ways of being
wrong are expensive: condemn a working detector and the whole fleet runs pixel detection it does
not need; acquit a dead one and that camera goes on recording nothing.

### Verified end to end on live hardware, 2026-08-19

`run cam-20 cam-25 cam-31 cam-32 --for 100`, all four in pixel mode:

| Camera | Result |
|---|---|
| `.20` | pixel trigger → clip, **10.5s of pre-roll before the trigger**, 3072x1728, 352 frames, 88s |
| `.25` | pixel trigger → clip, **11.9s of pre-roll before the trigger**, 2560x1440, 362 frames, 97s |
| `.31` `.32` | quiet, no clips — static scenes, correctly no false positives |

Both clips decode with **zero errors** and frames written equal frames decoded (352→352,
362→362). So the whole chain works: substream pulled once, decoded to 160x90 grey by an FFmpeg
subprocess, frame-differenced, trigger raised onto the bus, clip cut from the *main* stream
reaching back before the trigger through `PreRollBuffer`.

That is the first evidence of a camera on this fleet producing a motion clip without any
camera-side detection at all, which was the whole point — and it means the Reolinks are no
longer a quarter of the fleet recording nothing.

## What cam-20 and cam-25 are actually triggering on

Measured 2026-08-21, against the live cameras rather than against the archive, because the
previous answer was inferred from clip counts and turned out to be about the wrong thing.

**The question was why those two fire every few seconds.** Both are Reolinks pinned to
`motionMode pixel`, so it is entirely OpenTrueView's own differencer, and every sidecar on both says
`pixel`. What nothing had asked before is **where in the frame** the changed pixels are, and that
single question answers it for both cameras and overturns the remedy this file had recorded.

### The first attempt measured the wrong picture

`motion --file` over a cam-20 clip scores **0.00% to 0.21%, would trigger 0 frames** — on a clip
its own detector cut. That is not a contradiction, it is a category error: **the clips are main
stream and the detector only ever sees the substream.** `motion --file` is the right instrument
for "would this threshold have caught the thing we missed" and the wrong one for "why did this
camera trigger", and nothing in the tool says so.

### Where the change is, at the detector's own 160x90

Folding the changed pixels into a coarse grid over 45-75 seconds of live substream:

| | cam-20 | cam-25 |
|---|---|---|
| shape over time | flat 0.00%, then discrete rise-and-fall bursts | **sustained 1.5-3.5%, never returns to zero** |
| median frame score | 0.03% | 1.01% |
| where the change is | **38% in the top strip**, y under 15 | **85% in the bottom-right corner** |
| what is there | the road and forecourt **beyond the boundary fence** | **a palm tree in the near foreground** |
| bursts per minute | 12 | continuous |

Two different causes, and neither is what the notes assumed.

**cam-25 is a palm.** Fine-toothed fronds a few metres from the lens, filling about a seventh of
the frame against plain tarmac and sky — every frond edge is high contrast and they move in any
breeze. It is the worst possible subject for frame differencing.

**cam-20 is other people's traffic.** Its recurring triggers are almost entirely in the top strip:
of the eight largest changes, six put **79-126 changed pixels in the top strip and 0-3 in the whole
rest of the picture.** That is vehicles moving on the road behind the fence.

**The detector is not broken, and cam-20 proves it.** The one large event in 75 seconds scored
**25.63%, with 3,621 of its changed pixels outside the top strip** — a car pulling out of a bay on
the property. Real events look nothing like the background ones; they are thirty times bigger and
in a different place.

### It is not the 64 kbps substream, which was the obvious suspect

A starved encoder churning on high-detail foliage would look identical from the score alone, and
the remedy would be bitrate rather than geometry. So the main stream was captured **at the same
moment** as the substream and scaled to the same 160x90 — same scene, 64x the bitrate:

| cam-25, same 40 seconds | mean | median | frames over 0.25% | bottom-right share |
|---|---|---|---|---|
| substream, 64 kbps | 1.03% | 1.01% | 96% | 85% |
| main stream, 4096 kbps | **1.05%** | **1.00%** | **92%** | **85%** |

Indistinguishable. **The palm is genuinely moving**, and raising the substream bitrate would buy
nothing.

### The threshold cannot fix either camera, and for cam-25 it is not a trade at all

This is the correction. The notes recommended `config set cam-25 motionThreshold 0.009` and priced
it at about a quarter of 189 GB/day. Swept against the camera's own footage, with a person at
**0.33% distant and 1.22% close** for reference:

| threshold | cam-25 whole frame | cam-25 with the palm excluded |
|---|---|---|
| 0.25% (today) | 96% of frames | 42% |
| 0.50% | 84% | **5%** |
| **0.90% (the suggestion)** | **~55%** | 0% |
| 1.50% | 19% | 0% |
| 2.50% | 1% | 0% |

**0.9% does not stop the palm** — in a windy minute it still triggers over half of all frames — and
it is **already above a distant person**. Silencing the palm by threshold alone needs about 2.5%,
which is double a close-up person: the camera would stop detecting people entirely. The palm
outscores the subject, so there is no threshold that separates them. cam-20 is the same shape, more
mildly: its background traffic peaks at 0.90%, so the threshold that quiets it also blinds the
camera to anyone but a close subject.

**Excluding the region costs nothing in sensitivity**, because the excluded region is not where
subjects appear:

| | bursts in the sample | with the region excluded |
|---|---|---|
| cam-25 (palm, 14% of frame) | 40 | **9** |
| cam-20 (background road, 17% of frame) | 15 | **3** |

### ~~So the fix is a detection zone, and there isn't one~~ There is now

**Built the same day - see "Detection zones" below.** `motionThreshold` was the only knob, `.23`
was already recorded as wanting a zone, and this was the first time the missing feature had been
priced: on these two cameras worth roughly a 4-5x cut in triggers **with no loss of detection**,
against a threshold change that cannot achieve it at any setting. Measured afterwards on the live
recorder, `cam-25` goes from 181 motion events in three minutes to 35, and from a clip that never
closes to one that does.

What remains is per camera and still the site's, but the technical half is done:

- **cam-25** — the palm is 14% of the frame in the bottom-right corner, and ignoring it is one
  `config set` or one drag on the settings page. Moving or cutting back the palm is the other
  answer and the more permanent one.
- **cam-20** — nothing on the property is at fault; it is watching a public road beyond the fence.
  The top 17% of the frame is the region.

Neither is applied to the live config here, for the reason every tuning decision on this fleet is
left alone: a zone is a promise to stop looking somewhere, and that is the site's promise to make.

**And the general lesson is the one this project keeps relearning, one layer further in:** a
detector reports *how much* changed, and every remedy in this file so far has been aimed at that
number. *Where* it changed was measurable all along, from data already in flight, and it is the
half that says what to do about it.

### One thing worth knowing before anybody repeats this

Pulling cam-20's substream with plain `ffmpeg -t 75 -vf fps=4` produces **a zero-byte file**. Its
RTP clock is stopped — the documented fault on `.20`, `.31` and `.32` — so every packet carries the
same timestamp, `-t` never elapses and `fps` emits nothing. It needs
`-use_wallclock_as_timestamps 1`, which is the same substitution `RtpClockRepair` makes internally
and the reason `motion cam-20` works while raw FFmpeg does not. A second capture, killed mid-write,
also left an MP4 with no `moov` atom and nothing could read it — which is exactly why the recorder
writes fragmented MP4 and a useful reminder of what the plain container costs.


## The object tier: OpenTrueView ships no AI, and can use one

Designed 2026-08-22, at the site's instruction, and it is next-step 5 - the last item on that
list that was ever code. The question it answers is the one the pixel detector cannot: *something
moved* is what a differencer knows, and **was it a person** is what anybody actually wants.

**The shape, in one rule: OpenTrueView never needs AI, and turns it on if somebody puts one there.**

```
config ai                                  what is configured, and whether it answers
config ai --models                         what may legally be installed, and the one thing not to
config ai --detector <cmd> [--args <s>]    the command that classifies frames
                                           [--classes person,car] [--size 416x416] [--fps 2]
config ai --check                          start it and see whether it answers at all
config ai --try <camera>                   run it against a live frame and show what it found
config ai --off                            forget all of it

config set <camera> aiMode <off, observe or gate>
```

Nothing above is set on a fresh install, nothing about the recorder changes while it is unset,
and `run` says nothing about it. That is the whole of the deployment story.

### Why the model is not bundled, and why the runtime is not linked either

Two separate things could have shipped and neither does.

**The model** is the obvious one, and the site settled it: *"CW should be separate from AI, but
can use AI at the preference of the person installing it - not bundled."* The three ways to do it
and what each costs:

| | The site does | The cost |
|---|---|---|
| bundle a model | nothing | 10-30 MB in an install that mostly will not use it, and one licence review that has to hold for every future site |
| fetch on first use | nothing, if it has egress | a download at the worst possible moment, on a host whose camera VLAN is deliberately isolated - and a silent failure when it is blocked |
| **the site supplies one** | **finds and places a file** | **it has to be explained well, or it goes unused** |

The third, and the third column is what the settings panel exists to pay off.

**The runtime is the less obvious one.** `Microsoft.ML.OnnxRuntime` is a NuGet package, so the
natural build links it and ships a hundred-odd megabytes of native inference binaries with every
copy of OpenTrueView whether or not any model is ever configured. That would be **this project's first
NuGet dependency**, held at zero deliberately through authentication, HTTPS, `CertificateRequest`,
DPAPI-by-P/Invoke, the export path and the whole Linux port - and it would put the AI machinery
inside the install the site had just asked to keep it out of.

So the detector is a **subprocess**, which is exactly the arrangement FFmpeg has and for exactly
the same reasons - licence separation, no linking, and a crash that cannot take the recorder with
it. There is already a proven implementation of this shape in the recorder:
`PixelMotionDetector` pipes raw frames to FFmpeg over stdin and reads results back, bounded and
drop-oldest so a stalled decoder costs detection latency and never back-pressures the loop feeding
the recorder. The object tier is that again, one process further out.

**What OpenTrueView ships instead of a model is a protocol and a reference script** -
[`deploy/onnx/detect.py`](deploy/onnx/README.md), about a hundred lines of text, no binaries and
no licence entanglement, which the site points at whichever model it chose.

### The protocol, which is the actual deliverable

Raw frames in, one line of JSON out, one line per frame, forever.

```
stdin    RGB24, width x height x 3 bytes per frame, back to back. No header, no framing -
         the sizes are agreed up front, the same way FFmpeg's rawvideo output already is.

stdout   line 1  {"ready":true,"model":"yolox-nano","classes":80,"input":[416,416]}
         then    {"d":[{"c":"person","p":0.91,"x":0.31,"y":0.22,"w":0.08,"h":0.30}]}
                 {"d":[]}

stderr   free text, logged with the camera's prefix
```

Four things in that are decisions rather than syntax:

- **One line per frame, always, including empty ones.** The stream carries no frame numbers, so
  the only thing keeping the two sides in step is the count. A detector that answers only when it
  found something drifts silently, and every box after the first miss belongs to a different
  moment.
- **Boxes are fractions of the frame**, never pixels - the same choice `MotionRegion` made and for
  the same reason: the input size is a tuning parameter, and a box in 416x416 units quietly means
  somewhere else the day somebody changes it.
- **The ready line is a handshake, and it is what makes the panel possible.** A detector that
  starts, loads nothing and blocks forever is otherwise indistinguishable from a quiet scene. It
  is also the only place OpenTrueView learns what model it is talking to, which is what it prints.
- **Class names are the detector's, not ours.** OpenTrueView matches the strings the site listed
  against the strings the model emits, case-insensitively, and says on the panel which of the
  wanted classes the model does not know - because `person` against a model whose label is
  `people` is a gate that silently passes nothing.

### Three modes, and the default is off

Per camera, like the detection zone and like audio, and `off` unless somebody chose otherwise.

| | What it does |
|---|---|
| **off** | the detector is not started for this camera. The default, and what an unconfigured site is |
| **observe** | it runs and **changes no decision**. What it saw is written into the clip's sidecar |
| **gate** | pixel motion cuts a clip only when a wanted class was seen near it |

**`observe` before `gate` is the same rule `TriggerAudit` already enforces one layer down**, and
it is worth stating as the rule rather than as a courtesy: *a detector this fleet has not watched
is a detector this fleet has no reason to believe.* The audit exists because "the camera has an
event service" was taken as evidence that the camera reports motion, and on this fleet that was
wrong for four of fourteen - a quarter of the site recording nothing, found by hand after weeks.
A classifier is the same bet with the same failure mode and a bigger blast radius, because `gate`
can only ever **suppress** a clip that motion had already decided to cut.

So `observe` is where a camera starts, it costs nothing but CPU, and it produces exactly the
evidence needed to decide: a week of sidecars saying what the classifier thought was in the frames
that got recorded anyway.

**Nothing is promoted automatically**, which is deliberate and is the one place this departs from
the audit. The audit promotes the pixel observer to a trigger by itself, because the failure it
corrects is *recording nothing*, and recording more than expected is the safe direction. A gate
fails the other way - towards recording less - so it is never something a run decides.

### The gate is a window, not a frame, and that is honest rather than convenient

Motion detection and object detection are two decoders running at two rates on the same stream,
so there is no frame identity between them and pretending otherwise would be a fiction. The gate
therefore asks *"was a wanted class seen within the last N seconds"*, defaulting to 3 - long
enough to cover one classifier frame at 2 fps plus the jitter either side, short enough that a
person leaving the scene does not hold the gate open for a car park's worth of shadows.

**And it opens on doubt.** An object detector that has stopped answering, has not answered yet, or
has never produced a ready line does **not** suppress anything: the gate passes, and the run says
so once. A gate that failed closed would turn a crashed Python process into a site that silently
stopped recording, which is the same shape as the boot-entry failure this file spent a session
on - an install that looks identical to no install.

### What it costs, and where it does not

The pixel detector is **0.8% of one core per camera** - fourteen of them are about 7% of a core
on this host, measured. An ONNX detector is genuinely more expensive, order of 10-50 ms per frame
per camera on CPU, which is why two things are true by construction:

- **It runs at its own rate**, default 2 fps rather than the differencer's 4, because a subject
  crossing a frame is worth classifying twice a second and not four times.
- **The recording path still never decodes anything.** Same rule as pixel detection: nothing this
  produces is ever written as video, so the no-transcode constraint is untouched. What lands on
  disk is a label in a sidecar.

The real number for this fleet is a measurement rather than an estimate, and it belongs with
next-step 3's overnight run. `machine` is where it will show, as ffmpeg processes and CPU.

### Licence, which is the actual reason the model choice is written down

The hard-constraints table has said since the first day that **Ultralytics YOLO (v5/v8/v11) is
banned** - AGPL-3.0, in a product that gets sold - and that YOLOX, NanoDet and MobileNet-SSD under
ONNX Runtime (MIT) are the permitted route. Handing model choice to the site hands that question
to every site, one of which will download an AGPL checkpoint and put the product in breach with
nobody at this end knowing.

So the panel and `config ai` **name the models that are safe and name the one that is not**, in
those words, with links. It is the cheapest possible mitigation and it is the whole of what a
non-bundled model costs.

Worth knowing separately: **model weights carry their own licence, distinct from the code that
runs them.** Some published checkpoints are trained on datasets with terms of their own. That is
the real content of "it needs something fetched from outside" - not the download, the provenance.

### The settings panel: links, a path that is checked, and a picture

The site asked for *"helpful links and tools in settings to make that happen"*, and this is the
half that decides whether a non-bundled model is a good decision or an unused feature.

- **Links to the permitted models**, with file name and size beside each so somebody knows they
  got the right thing. Built the way `CameraWeb` builds a camera link - never assembled from
  something stored, `rel="noopener noreferrer"`.
- **The detector command, checked by running it.** `StorageTarget` validates a footage root by
  *actually writing a file*, because share/NTFS/inherited-deny layering means inspecting
  permissions proves nothing. Same here: the check starts the detector and waits for its ready
  line, because a path that exists proves nothing about a model that loads.
- **A `data-info` icon** carrying the licence rule, so it is one click away rather than a
  paragraph nobody reads. **No backticks in it** - that has killed the settings page twice, and
  there is a comment beside the last one saying so.
- **What it costs on this host, measured.** The same restraint as `machine --decode`: run it, time
  it, print what happened, and let a weaker box get its own answer.

**The one that earns the panel is the picture.** `ZoneFrame` already pulls a live substream frame
in exactly the geometry the detector works in - it exists because the wall's snapshot path returns
the *main* stream on this fleet, in a different aspect ratio, so a rectangle drawn on it would
cover the wrong part of the scene with nothing looking wrong. Run the model on that same frame,
draw the boxes it returns on top, and the install check, the tuning instrument and the proof it
works are all one click:

```
  cam-26   FRONT ENTRY        2 detections, 340 ms
           person 0.91        vehicle 0.68
```

That is the standing rule of this project applied to one more thing: **decide it by attempting it,
never by inspecting a name.** A model file that loads and detects nothing is the quiet failure
here, and a picture with no boxes on it is the only thing that catches it.


### Built the same day, and verified against the live fleet

Everything above was designed and then built, in five commits. **The code is done; what is not
installed is a model**, which is the site's to choose and is the whole point of the shape.

| | |
|---|---|
| `ObjectDetector` | the subprocess plumbing, `PixelMotionDetector`'s shape one process further out |
| `DetectorProtocol` | the wire format, pure and pinned by the self-test |
| `SubjectWindow` | the gate's judgement, clock-injected like `TriggerAudit` |
| `AiModels` | what may legally be installed, shared by the CLI and the panel |
| `AiCommands` | `config ai`, and the stub that stands in for a model |
| `SubstreamFrame` | the frame grab, extracted out of the web app so both surfaces measure on one picture |

**540 self-test checks**, up from 508.

**What it was verified against.** There is no model on this host and no Python to run one, so the
stub is what stood in: `config ai --stub` is a detector that detects nothing, or one thing on
demand, and it is a test harness rather than a feature - deliberately absent from the usage text,
because somebody finding it in the help would reasonably conclude OpenTrueView came with a detector.

| Checked | Result |
|---|---|
| the protocol over a real pipe | **5 frames in, 5 answers out**, in the self-test, with no Python involved |
| `config ai --try cam-26` | pulled a real substream keyframe off the live fleet, decoded it, put it through a detector and parsed the answer |
| **observe**, on cam-25, 120s | 201 frames classified, 2 clips, and **both sidecars carry `"subject":"person 0.90"`** beside the trigger |
| **gate**, same camera, 90s | **86 triggers, 0 clips** - said once every ten seconds as it happened and again in the summary |
| **a detector that cannot start**, still on gate | **one clip of 60.8s recorded anyway**, with the reason said at the moment and the summary reading *"the detector never answered, so every trigger was recorded"* |
| the panel, in a browser | a live 640x360 frame from cam-26 with one box on it, measured at **exactly 25/25/50x50 per cent** against the picture |

**The third row is the one that matters** and it is now measured rather than argued. A dead helper
process does not become a site that silently stopped recording.

### It caught the failure the design predicted, in both places

A site asking for `people` from a model that says `person` is a gate that looks configured and
records nothing. `config ai --try` says so:

```
      person         0.90   at 0.25,0.25 0.50x0.50   not a class this site asked for

  ! Not one of the classes this site asked for (people, pedestrian)
    appears above. If this model spells them differently, a gate built on that
    list would record nothing at all. The names above are the model's own.
```

and so does the panel, which additionally draws that box **dashed and muted** rather than solid
green - the two states exist precisely because *what the model saw* and *what this site counts*
are different facts, and the gap between them is the whole of this failure.

### Four decisions that are only visible in the code

**The gate is in `ClipRecorder`, not on the pixel path**, so it is consulted for every trigger
whichever source noticed it. A camera-side detector firing on a palm in the wind is exactly what
this is for, and gating only our own triggers would have left half this fleet ungated for a reason
nobody could later reconstruct.

**`OnvifTriggered` is raised *before* the gate.** That signal is what `TriggerAudit` counts to
decide whether a camera's own detector works at all, and that question is about the camera rather
than about what we did with what it said. Gating it would have the audit condemn a working
detector on a quiet night - the exact mistake it exists to stop somebody making by hand.

**Nothing about this tier can reach `Validate`.** `run` exits 2 on anything `Validate` returns, so
an optional classifier that could stop the property being recorded would be the failure it exists
to prevent, built into the front door. `AiProblems` is a separate list, said by `config ai`, by
`config check` and by the panel - at the moment somebody is looking at the thing it refers to. A
camera left on `gate` after the detector was removed resolves to **off**, because both obvious
answers are unsafe: still gating stops it recording, and "gating is working" is a lie.

**The object detector is not restarted when it dies.** The gate opens when the classifier cannot
be asked, so a dead detector costs precision and never footage - and restarting a helper that is
failing for a permanent reason, every few seconds, all night, would fill the log of a site that is
recording perfectly well. It comes back when the substream recorder does.

### Three faults found by running it, and one that was not a fault

- **`TryAsync` threw away the detector's last words.** It snapshotted stderr *before* draining it,
  so a dying detector's one useful line - the missing Python package, the model file it could not
  open - was lost in exactly the case where it is the most valuable thing on the screen. Drained
  first now.
- **The camera card's select was never sent.** That POST body is an explicit list of fields rather
  than a sweep of `[data-f]`, so the control rendered, styled itself, wired up to the inherit-state
  renderer and silently did nothing. **The same shape as every other fault in this file**, and
  found the same way - by saving a card and reading the config back, rather than by watching a
  page that reported success either way.
- **A handshake reading "1 classes".**

**And one that looked like a fault and was not**, worth recording because chasing it was still
right: the boxes measured 25.1% against the frame's bounding rect rather than 25.0%. That is the
1px border - an absolutely positioned child is placed against the *padding* box while
`getBoundingClientRect` reports the *border* box - and measuring against the image instead gives
exactly 25. The zone editor next door has the same structure for the same reason, and this is the
mirror of the drag bug already written up there. Nothing was changed.

### What was left, and what happened to it

Written at the end of the build, and **the first two were closed the same day** - see the next
section, which is what running a real model found.

- ~~**A model.** Nobody has run a real one through this.~~ **Installed and run 2026-08-22**:
  Python 3.12.10, onnxruntime 1.19.2, `yolox_nano.onnx`. It worked on its first execution, and it
  found that the frames were being sent in the wrong shape.
- ~~**What it costs on this fleet.**~~ **Measured: 15% of one core and 78 MB per camera** at
  2 fps, which is about 19x the pixel differencer and roughly 2.1 cores across all fourteen.
- **Whether a gate is worth having here at all.** Still open, still what `observe` is for, and
  still a week of sidecars rather than an afternoon. ~~**No camera on this site is switched
  on**~~ - **`cam-17` OFFICE 1 was put on `observe` by the site at 19:57 on 2026-08-22**, through
  the settings page, and it is the first camera on this property to use the object tier. Read off
  the live config rather than told: `config show cam-17` is the authority.
  **In force since the 08:39 deploy on 2026-08-23**, because `aiMode` needed a restart then and a
  deploy is one. So the week of sidecars has started, and the tier is now costing this host
  something for the first time. *(It stopped needing a restart later the same day - see "`aiMode`
  is the last one" at the top - but not on the installed build, whose heartbeat cannot answer the
  question the surfaces now ask.)*

  **Measured on the running site rather than estimated: about 15% of one core and 45-49 MB**, from
  `CPU Time` on the detector process over 33 seconds of wall clock, and 11m31s of CPU in the first
  69 minutes - which is the same 15% the single-frame measurements predicted. Two `python.exe`
  processes as expected: the 2 MB venv shim and the interpreter doing the work.

  **And it works, which is a different question from running.** `detect cam-17` classified **51
  frames in 25 seconds - exactly the configured 2 fps** - and recognised the office furniture:
  chair on 100% of frames, bottle on 82%, tv on 61%, all at 25-34%. Nothing counted, correctly:
  they are under the 0.40 floor *and* not classes this site asked for. Its clips since the restart
  carry `"trigger":"pixel"` and no subject, which is what an empty office looks like rather than a
  detector that has failed - and the difference between those two was worth thirty seconds to
  establish.

  **One thing to know before reading a week of its sidecars.** `cam-17`'s substream is
  **1024x480**, which is 2.13:1, and the detector is configured `--size 640x360`, which is 16:9 -
  so this camera's frames are **stretched**, which is the exact distortion measured at up to
  **2.8x of a detection** on the marginal scenes when the letterbox fix went in. It is a setting
  rather than a defect - `config ai --size` is site-wide and this is the one camera on it - and it
  is deliberately not changed here, because the honest way to settle it is to compare against a
  week of sidecars rather than to adjust the instrument in the middle of the measurement.

### And then a real model was installed and run, which changed one of the decisions above

Done 2026-08-22, at the site's instruction, and it is the reason the caveat above about
`detect.py` being reviewed-and-never-run is gone. **What is installed on this host:**

| | |
|---|---|
| Python | **3.12.10**, per-user via winget, into `%LOCALAPPDATA%\Programs\Python\Python312` |
| A venv | **`C:\CamWatch-AI\venv`**, so nothing lands in a system site-packages |
| Runtime | **onnxruntime 1.19.2** and numpy 2.5.2 — the version matters, see below |
| Model | **`C:\CamWatch-AI\yolox_nano.onnx`**, 3,659,407 bytes, SHA-256 `c789161e…18a0b7d` |
| Licence | **Apache-2.0, read off the GitHub API** rather than from anybody's memory |

The model is 416x416 in, `[1, 3549, 85]` out — 3549 being 52² + 26² + 13², so it is the
un-decoded grid form and the script's `yolox_decode` is the path it needs. Nothing about that was
guessed: the shapes were read off the model before it was ever handed a frame.

**The reference script worked on its first execution**, which is worth saying plainly because
this file has spent two sessions warning that a reviewed-and-never-run file is not a tested one.
It was right to warn and the warning was discharged by running it.

### onnxruntime 1.29 does not work on this host, and the fix is not the obvious one

`import onnxruntime` fails with *"DLL load failed while importing onnxruntime_pybind11_state: A
dynamic link library (DLL) initialization routine failed"*. The module wants `MSVCP140.dll` and
`VCRUNTIME140.dll`, both of which are **present** — at **14.26, from 2020**. Recent onnxruntime
builds want a newer one.

The obvious fix is a machine-wide Visual C++ redistributable, which needs elevation and is a real
change to the host this property is recorded by. **The cheaper fix is a version pin**, found by
walking backwards: 1.29 fails, 1.22 fails, **1.19.2 works**. No system change, no elevation, and
the NVR is left as it was.

Worth generalising, because it will recur on any older host: **when a Python native module fails
to initialise, try an older wheel before touching the machine.** The dependency is real but the
version that needs it is a choice.

### The frame was the wrong shape, and it was costing real detections

**This is the finding that changed a design decision.** The tier shipped sending frames
**stretched** to `--size`, with `--size` defaulting to the model's input of 416x416 — so a 16:9
substream was squashed to 1:1 before anything looked at it. The reasoning was sound as far as it
went: a stretch preserves fractions in each axis, which makes the box contract trivially correct.

It was also expensive. The same camera pixels, stretched against letterboxed, through the same
model:

| | stretched | letterboxed | |
|---|---|---|---|
| `cam-25` SIDE PARKING | 0.121 | **0.241** | 2.0x |
| `cam-24` DRIVE ENTRY | 0.069 | **0.192** | 2.8x |
| `cam-26` FRONT ENTRY | 0.655 | **0.715** | 1.1x |
| `cam-21` PARKING 1 | **0.365** | 0.331 | 0.9x |

Three of four improve, and **the two that improve most are the two that were finding nothing** -
which is the half that decides anything. A detector that is already confident stays confident
either way.

**The fix is on the detector's side, not OpenTrueView's**, and that is the important part of it.
OpenTrueView now sends **the camera's own shape** - the default is 640x360 rather than 416x416 - and
`detect.py` letterboxes into whatever its model wants, exactly as YOLOX's own preprocessing does,
then maps the boxes back through the scale. That is ordinary preprocessing and it belongs on the
side that knows the model. The wire contract is unchanged: boxes are still fractions of the frame
the detector was handed.

The letterbox resize is **twenty lines of numpy** rather than a dependency. OpenCV or Pillow would
each be one line and each would be a third thing a site must install correctly before any of this
works, which is the wrong trade for a script whose whole job is to be easy to get running.

### The boxes are in the right place, and only a picture could say so

A box can be plausible and wrong, and the letterbox mapping is precisely the arithmetic that
fails by putting everything a consistent few per cent out - which reads as "the model is a bit
vague" rather than as a bug. So the boxes were burned into the frame the model was actually given
and looked at:

- **`cam-30` BACK OFFICE** - `laptop 0.42` sits exactly on the monitor and `keyboard 0.46` exactly
  on the keyboard, to the pixel. (COCO has both `tv` and `laptop`; a monitor on a desk is a fair
  confusion and not an error.)
- **`cam-29` BACK ENTRY** - `potted plant 0.75` sits exactly on the dried arrangement in the
  corner. The two `refrigerator` boxes at 0.26 and 0.37 are the glass door and the stairwell, and
  **the 0.40 confidence floor rejects both** - which is the floor doing its job on real false
  positives rather than on a hypothesis.

### The whole chain, in the recorder

Four minutes on `cam-26` and `cam-21` in `observe`, against a scratch footage root:

```
cam-26  cont   ai: OpenTrueView sends 640x360; this model wants 416x416, so frames are letterboxed
cam-26  cont   ai: detector ready - yolox_nano.onnx, 80 classes, 640x360
cam-26  clips  motion: RuleEngine/CellMotionDetector/Motion
cam-26  clips  clip: opened ...-111508.mp4 with 63 pre-roll frames (10.1s before trigger)

cam-26   object tier (observe): 503 frame(s) classified, 503 with something wanted
cam-21   object tier (observe): 481 frame(s) classified, 0 with something wanted
```

503 frames in 240 s is **2.1 fps**, which is the configured rate. And the sidecar of that 4K H.265
clip carries the whole point of `observe`:

```json
"trigger":"RuleEngine/CellMotionDetector/Motion", "subject":"car 0.69", "triggerAt":10.077
```

The clip was cut by the camera's own detector and labelled by ours, and neither decision changed
the other. `cam-21`'s 0 is correct rather than a failure - the car it can see is at 0.28, under
the floor.

### What it costs, measured rather than estimated

The open question from the day it was built, now answered on this host: **yolox_nano at 2 fps,
letterboxed into 416x416.**

| | |
|---|---|
| Per camera | **15% of one core, 78 MB** |
| Two cameras, measured over 100 s | 29.2 s of CPU = 29% of one core = **1.21% of this 24-processor host** |
| Extrapolated to all fourteen | **~2.1 cores and ~1.1 GB** |

**That is roughly 19x the pixel differencer**, which is 0.8% of a core per camera, and it is an
order of magnitude more than everything else OpenTrueView does put together - the whole recorder is
about 1% of this host. Affordable here, at about 8.75% of a 24-core box, and **not free anywhere**.
A site running this on four cores should switch it on per camera and watch `machine`, not switch
it on fleet-wide and hope.

**And `machine` will not show it**, which is worth knowing before somebody goes looking: the
detector is a Python process, not an OpenTrueView one, so it lands in the machine total and not in the
OpenTrueView column. The ffmpeg count does move, by one per camera.

### The measurement error, which is the usual shape

The first cost reading said **0.0 seconds of CPU and 8 MB** for two detectors that were plainly
working. The filter was `Get-Process python | where Path -like "C:\CamWatch-AI\*"`, and it matched
exactly the wrong thing: **a venv's `python.exe` is a 4 MB launcher shim that re-executes the base
interpreter**, so the process doing 15% of a core is `%LOCALAPPDATA%\Programs\Python\Python312\
python.exe` and the one being measured had done nothing at all.

Same shape as everything else in this file - a number that is correct about what it measured and
wrong about the question - and found the same way, by disbelieving a figure that was too good.
Match detectors on their **command line**, not on the interpreter's path.

### Where it is now

**The detector is configured on the live site** as of 2026-08-22, backed up first as
`opentrueview.json.backup-20260822-112424`. The diff is **one added `ai` block and nothing removed**,
and **no camera was using it** - so the running recorder was untouched and nothing about what this
property records changed. *(That held until 19:57 the same evening, when the site put `cam-17` on
`observe`. See the item above.)* `config ai --try` works against the live fleet:

```
cam-22  GARAGE 2      * car 0.62 at 0.24,0.00 0.13x0.10
cam-26  FRONT ENTRY   * car 0.69 at 0.23,0.01 0.12x0.12
cam-30  BACK OFFICE     keyboard 0.46, laptop 0.40   (not classes this site asked for)
```

**Switching a camera on is one command and it is the site's to make**, because it is the point at
which this starts costing CPU and, on `gate`, the point at which it can stop a clip being
recorded:

```
config set cam-26 aiMode observe        watch, change nothing, and label every clip
```

**Since 2026-08-23 it costs no restart either**, on any camera whose substream is already open -
which on this fleet is all fourteen. That matters most in the other direction: a `gate` that is
suppressing footage can be backed out at once rather than at the next convenient moment to stop
recording the property.

What is still open is unchanged in kind and much sharper in detail: **a night**. Every number here
comes from single frames pulled by hand and one four-minute run. Whether 0.40 is the right floor
on this fleet, how often yolox_nano misses a person at the distances these cameras see, and what
2.1 cores does to a host that is also writing 196 GB/day are all next-step 3's business.

### Seeing it work, which turned out to be mostly missing

Asked for straight after the model went in: *is there a way to see that it is observing? To see
percentage of this is a human, this is a car?* The honest answer was **mostly no**, and the gap
was in an odd place - the tier was already writing what it saw into **every clip's sidecar** and
that field was surfaced **nowhere at all**. Not in the clips API, not on the archive, not on the
review page. Recorded and invisible.

Two things, answering different halves of it.

```
detect <camera> [secs]        what it is seeing right now, and what it is filtering out
```

**The live meter, and the direct analogue of `motion <camera>`** - there for the same reason,
which is that sensitivity cannot honestly be chosen at a desk and neither can trust. `--try`
answers *does this work* about one frame; this answers *what does it see out there, and how sure
is it*:

```
  FRONT ENTRY (cam-26)   45s, 2 fps, 640x360
  looking for person, car, truck, bus, bicycle, motorcycle at 40% or better
  this camera is set to off, so nothing here is affecting what gets recorded

  13:56:29  * car 65%  (person 33%)
  13:56:29  * car 71%  (truck 28%)
  13:56:30  * car 72%  (truck 27%)  (airplane 26%)

  93 frame(s) classified, 100% with something this site counts as a subject

  what it saw        frames  of the time     best   counts here
  car                    93         100%      70%   yes
  truck                  18          19%      36%   no - never reached the 40% floor
  airplane               13          14%      34%   no - not a class this site asked for
  person                 10          11%      57%   yes
  umbrella                4           4%      31%   no - not a class this site asked for
```

**Everything it saw is shown, including what is filtered out, in brackets** - and that is the
feature rather than a detail. A meter that showed only what passed would be useless for the one
decision it exists to inform, because **a confidence floor cannot be chosen from the scores that
already clear it.** The table above is what says whether 40% is right on this camera: `person`
reached 57%, `truck` never got past 36% on what is plainly the same car, and `airplane` and
`umbrella` are the model being wrong at exactly the level the floor is there to discard.

**It reads the substream directly rather than going through the recorder**, so it works on a
camera whose `aiMode` is off - which is the normal case, because the reason to watch is to decide
whether to switch it on.

### And the subject is on the archive card now

Over the thumbnail rather than down in the fact line, because **it is the only thing on a card
that says what the clip is _of_** - and scanning a page of forty for "the one with a person in
it" is the entire reason `observe` writes it down. Also on the clip player, worded as *"saw car
69% at the trigger"*: one reading of one moment rather than a claim about the whole clip, which
is what it actually is.

### One spelling of a percentage

`Detection.ToString` is the single place, used by the meter, by the gate's reason and by the
string written into every sidecar, so the three cannot drift - the same argument that put every
built-in default in `RecordingDefaults`. Written out by hand rather than with `:P0`, which under
`InvariantGlobalization` renders **"91 %"** with a space: fine in a console column and wrong in a
badge on a thumbnail.

Cosmetic footnote: sidecars written before this say `car 0.69` and ones after say `car 69%`. No
clip on the live site carries either, because no camera is switched on.

### Two instruments of mine were wrong, and neither was the code

- **A build reported 10 warnings** on a project whose bar is zero. Every one was a *file-copy
  retry* against a DLL the scratch web app was holding open - MSB3021, the same lock this file
  records forcing the move to Program Files. Checked rather than assumed, because it also records
  a session where a grep for `error` hid five real warnings.
- **A sign-in returned `nosuchuser` for an account that demonstrably existed**, in a store the same
  app was writing its event log to. That was my test harness posting `username` where the endpoint
  takes `name`. What settled it before anything got "fixed" was `/api/session`, which **names the
  file it read** - so the store could be eliminated as a suspect in one call. That field exists
  because this file already recorded how easily `OPENTRUEVIEW_CONFIG` aims the web app somewhere
  unexpected; it earned its place today.
## Somewhere to get back to

Built 2026-08-21, asked for by the site after it started using the settings page: *should settings
like this have a return back to default, and are there other tweaks that might benefit?*

Yes - and the question found that **the defaults did not agree with themselves.**

```
config reset <camera>                 empty a camera's overrides so it follows the site again
config reset defaults|storage         put the site defaults or the retention policy back
                                      [--apply]  - a dry run until then
```

and three buttons: **Back to built-in** on the site defaults and on the retention policy, **Back
to site defaults (N overrides)** on every camera card.

### The built-in settings were written down twice, and one pair had drifted

A new config was seeded with a **30 second post-roll**. The fallback used when the field is absent
said **10**. Same setting, two answers, and which one a site got depended on how the field came to
be unset. Everything else in the two tables agreed, which is what made the odd one out invisible.

**Neither copy was wrong where it was read**, and that is the whole difficulty: `ClipOptionsFor`
was right, the seed was right, and nothing ever asked them the same question at once. Reading the
code would not have found it. It surfaced the moment somebody asked for a button, because "put it
back" has exactly one answer or it is not a button.

It matters by more than tidiness. Post-roll is a floor under every clip - pre 10 + post 30 + merge
20 is the 60 second minimum this file records the soak measuring, at about a seventh of the clip
tier - so the two tables differ by 20 seconds of 4K on the end of every clip a fresh site records.

**And the settings page held a third and fourth copy**, as `?? 10` and `?? 20` behind each field.
That is the worst of the four: it is the copy somebody reads off the screen and believes.

`RecordingDefaults` is now the only place they exist, `StorageOptions` names its three, and
`/api/settings` reports them so the page asks rather than remembers. **The self-test asks both
tables at once**, and re-introducing the drift on purpose makes it fail:

```
[FAIL] what a new config is seeded with is what an unset field falls back to
       (seeded pre 10 post 30, resolved pre 10 post 30)
```

The general rule, and it is the same one this file keeps arriving at from a new direction: **a
default written down twice is a default that will eventually disagree with itself, and the
disagreement is invisible because each copy is right where it is read.**

### Four decisions in the buttons

**They fill the form; Save writes it.** A reset that saved by itself would be a second path into
the config that looks like tidying up rather than changing what the property records. Filling the
form runs it through the same Save, the same validation and the same live clip-floor line, so
`65s / 27 MB → 40s / 16 MB` is on screen before anybody agrees to it.

**A camera's reset empties its overrides rather than typing the site's numbers into them.** Those
are identical on the day and are different futures: an emptied field follows a later change to the
site default, and a copied one never does again. The button cannot show that difference, so the
self-test pins it.

**Absent rather than inert when there is nothing to undo.** A control that does nothing when
pressed teaches people the page is broken; one that is not there says "you are already on the
defaults" without a sentence. On this site both site-level buttons are correctly absent.

**Retention says what it would delete, in days of footage.** It is the one reset here that
destroys evidence, and lowering a clock is not a policy that applies from now on - the next sweep
deletes everything already older than the new number, and `retention --drill` says this volume is
in the space pass daily anyway:

```
Back to built-in would change clips 90 → 30 days, continuous 60 → 14 days — and the next
retention sweep would then delete every motion clip between 30 and 90 days old, and every
substream segment between 14 and 60 days old. That footage does not come back.
```

Raising reads *"Nothing would be deleted by it: every clock is going up or staying put."* A
warning that fires on the safe direction too is a warning nobody reads.

### And four things deliberately have no reset

Each for its own reason, and the reasons are not the same one:

| | why not |
|---|---|
| **Audio** | inherits from nothing by design - a legal exposure, not a preference. There is no default to return to |
| **The detection zone** | describes *this camera's view*. Clearing `cam-25`'s silently would put the palm back to 181 motion events in three minutes, so the reset keeps it **and says it is keeping it** |
| **Trigger topics, object classes** | what a camera says about itself, discovered rather than chosen - `cam-27`'s topic is not a departure from a site default |
| **The footage root** | there is no built-in answer to where a site's video lives. The value a reset would "restore" is a first-run placeholder on `C:`, so it would undo the most consequential storage decision this site has made |

### The tick-box that could not say "inherit", and the ten cameras that were living with it

`Continuous` is `bool?` everywhere behind the page - null means "follow the site" - and the page
sent `.checked`, which has two states. So **saving any camera pinned it either way**, and a later
change to the site default silently stopped reaching that camera.

Listing what each card had pinned found it: **ten of fourteen cameras had the safety net pinned
to false**, against a site default that is also false. Identical in effect. The day somebody
turned the safety net back on site-wide, it would have reached four cameras and nothing would
have said so.

It is a three-state select now, reading `inherit (no)` so the resolved value is on screen next to
the choice.

**Cleared on the live config 2026-08-21 at the site's instruction**, backed up first as
`opentrueview.json.backup-20260821-203609`. Ten `config set <cam> continuous -`, one per camera, and
**not `config reset`** - that would have taken `motionMode pixel` off `cam-17`, `cam-20`, `cam-25`,
`cam-31` and `cam-32` as well, which is the pin those five depend on to detect anything at all.
The diff against the backup is **ten removed lines, all of them `"continuous": false,`, and
nothing added**; `config list` prints byte-identical output either side, because the value being
cleared and the value being inherited were both `off`.

**The recorder was deliberately not restarted.** `config set` warns that a running recorder is
still using the settings it started with, and that warning is right in general and does not apply
here: the effective value did not move, so the running process already agrees with the file. On an
NVR, restarting for a no-op is the more expensive mistake - it closes and reopens fourteen RTSP
sessions and interrupts recording to change nothing. Worth knowing the note cannot tell the two
cases apart, because it compares nothing: it fires on any recording setting, which is the safe
direction for it to err in.

### The count in this file was wrong first time, and the file is the reason

It said eleven. It is ten. The miscount came from reading the settings page's own card list, where
the number was right, and then writing it down beside a `grep` of the config that had also matched
`defaults.continuous` - the site default, which is not a camera. Corrected here rather than
quietly, because a fleet count in this file is the sort of thing a later session will act on
without re-deriving.

### The recorder buttons were never styled

Found while answering the same message. `machine.html` puts `class="save"` and `class="ghost"` on
three buttons and **defines neither**, so Start recording, Stop recording and the binding preview's
Check have been rendering as raw browser buttons - which is why that panel reads as unfinished
beside a settings page whose Save is teal.

The same shape as `[hidden]` not hiding and as `#logdlg` showing: **a class that means "styled like
the rest of the site" and silently means nothing on the one page that forgot to say what it is.**

The recorder pair now carries the state as well as the verb: Start is `--live`, the same green as
the menu-bar light, so the two agree; Stop is **outlined** in the refused colour rather than filled
with it, because stopping recording is a legitimate thing to do that should merely not be a reflex.

## Detection zones

Built 2026-08-21, immediately after the finding above, because that finding ended with "the fix
is a detection zone, and there isn't one". `MotionZone.cs` and `MotionMap.cs` in the recorder,
`ZoneFrame.cs` and a drawing editor on the settings page, `config set <cam> motionIgnore` and
`motion <cam> --map` on the command line.

```
config set <camera> motionIgnore "x,y,w,h[;x,y,w,h]"   parts of the picture to leave alone
config set <camera> motionIgnore -                     watch all of it again
motion <camera> --map [secs]                           where the change actually is
```

**It is the first thing in this system that acts on _where_ something changed.** Every number
pixel detection has ever produced is one score per frame, so every remedy anybody reached for was
a threshold - and on two cameras here no threshold can work, because the thing triggering them
outscores a person. The information that says so was in the differencer the whole time and was
being discarded one frame at a time.

### Ignore, not watch-here, and that is a safety argument

The same feature could have been "only look here", which is the more natural thing to say out
loud. It is the wrong default direction. An empty or mistyped watch-here list means the camera
watches **nothing**, silently - and a camera recording nothing is the quietest failure this system
has, the one it took a twelve-hour soak and a purpose-built audit to catch four cameras doing. An
empty or mistyped ignore list means the camera watches everything, which is what it did before
anybody touched it.

Every real case on this fleet is "ignore that bit" in any event: a palm on `.25`, a public road on
`.20`, a lamp on `.23`.

Refusals follow the same direction. A zone covering the whole picture is refused by `config set`,
by the API and by `config check`, naming `motionMode off` as the honest way to say that. One
unparseable rectangle refuses the **whole** edit rather than saving the rest, because a zone that
quietly ignores less than it was told to is this feature's own failure mode, one level up.

**Per camera, and deliberately with no site default** - unlike almost every other override here. A
zone is a statement about one view, and a site default would be a way to blind fourteen cameras
with one edit.

### Two denominators, and one of them was a trap

A masked pixel comes out of the numerator. Which total it is measured against depends on the
question, and using one number for both would have broken something silently either way:

| | measured against | because |
|---|---|---|
| **the trigger threshold** | the **whole frame** | a person is 0.33% of the picture because of where they are standing, not because of how much of it anybody is watching. Measure the trigger against the watched area and every threshold silently tightens the moment a zone is added - so adding a zone would change behaviour in the part of the scene it was supposed to leave alone |
| **the lighting ceiling** | the **watched area** | mask 40% of a picture and a dusk transition that changes every remaining pixel is only 60% of the *frame*, under the 70% ceiling - so the IR cut filter would sail through as motion on exactly the cameras somebody had just tuned |

Both are pinned by the self-test, including the dusk one, which is the half nobody would have
noticed until a November evening.

Fractions of the frame rather than pixels, because the analysis grid is a tuning parameter and a
zone stored in 160x90 units would quietly mean somewhere else the day it changed. A pixel is
ignored when its **centre** falls inside a rectangle - the ordinary rasterisation rule, chosen
because it is predictable rather than because it rounds the safe way; rounding "safely" would make
a small region round away to nothing.

### The map pointed at the car park, and share of change is why

Found 2026-08-21 while applying the zones to the live config, and it is the most important thing
in this section. **Ask the map the same question at a different time of day and it can give you a
rectangle over the thing the camera exists to watch.**

The morning samples on `cam-25` all agreed: 82-85% of the change in the bottom-right corner, which
is the palm. Re-run at 15:15, with the sun moved round and the palm in deep shade, and the answer
came back:

```
  0,0,0.313,0.667              the top-left, 21 % of the frame
  it carries 91 % of all the change in this sample
```

That is the **parking bays**. Applying it would have masked a fifth of the picture including the
part with cars and people in it, and nothing afterwards would have looked wrong - a zone's effect
is invisible by construction, because what it suppresses never happens.

**The cause is that share-of-change cannot tell a thing from an event.** A vehicle crossing a car
park moves an enormous number of pixels for three seconds and is gone. A palm moves a smaller
number continuously, all day. Over ninety seconds where one car crossed and the palm was becalmed,
the car wins on total pixels by a wide margin - and the tool was ranking on total pixels.

### So the map measures persistence too, and that is what decides

Per cell, **the fraction of frames in which anything in it changed** - which separates the two
cleanly, because they differ by an order of magnitude in exactly that dimension:

| | share of change | of the time |
|---|---|---|
| `cam-25`'s palm, windy morning | 85% | **20-26% of frames** |
| a vehicle crossing the bays | 91% | **a few frames in hundreds** |

A cell must now be both concentrated **and** changing in at least a fifth of all frames before it
can be part of a suggestion. Re-run against `cam-25` afterwards, the car park is correctly not
offered, and what surfaces instead is a narrow slice at the top of the frame changing **63% of the
time** - which on inspection is tree trunks and dappled sunlight through foliage onto a chain-link
fence. A second vegetation source on that camera, and a real one.

Both grids are printed, because the difference between them is the whole judgement:

```
  and how much of the time each was changing - a thing, not an event

      3    4   11   63   38    7   16   34    .    .    .    .    .    5    .    .
      3    .    7   25   19    .    7   38    .    .    .    .    .    .    .    .
      ...
      .    .    .    .    .    .    .    .    .    7    9    6    5    2   10    .
```

The refusal message changed with it, because "the change is spread out" was no longer the only
reason to decline: *"it comes in bursts rather than continuously, and both of those are what a
scene with things happening in it looks like. A zone is for something that moves all day and is
never a subject."*

**Pinned by the self-test**, with a synthetic large-but-brief change that must not be offered as a
zone - which is the car, and which the old implementation would have suggested.

**The general shape is one this project keeps meeting from a new angle.** The first version of this
tool measured the right quantity and ranked on it, and the quantity was still the wrong one: *how
much* changed says where the pixels were, and only *how often* says whether it is a thing or
something happening. It is the same lesson as counting frames written without checking they
decoded, and as timing decoders without counting their output - a number that is correct and does
not mean what it is being used to mean.

**And it is an argument for sampling more than once.** Even with persistence, a single ninety-second
window is a single window: the palm reads 20-26% in wind and 5-10% in shade. The tool now declines
rather than misleads when a sample has nothing persistent in it, but "run it again at a different
hour" is still the honest instruction, and the report says to check it against the picture for
exactly this reason.

### `motion --map`, which is the instrument the zone is aimed with

Shipping the zone without a way to point it would have been half a feature. `--map` collects where
the changed pixels are, folds them onto a coarse grid, suggests a rectangle and **replays the
frames it actually saw through the real differencer** with and without it:

```
  each cell is its share of every changed pixel in the sample

      .    .    .  0.7  1.1    .  0.9  3.3    .    .    .    .    .    .    .    .
      .    .    .    .  1.1    .    .  2.0    .    .    .    .    .    .    .    .
      ...
      .    .    .    .    .    .    .    .    .    .  6.4  8.4  7.4  5.3  2.0    .
      .    .    .    .    .    .    .    .    .  7.8  9.2  6.8    .    .    .    .

== the region worth ignoring ==

  0.563,0.556,0.313,0.444      the bottom-right, 14 % of the frame
  it carries 84 % of all the change in this sample

                        now      with it ignored
  frames triggering    85 %       17 %
  bursts                 19         31
  median score        0.74 %      0.10 %
```

Through the real `FrameDifferencer` rather than by subtracting the heat, because the question is
what the *recorder* would have done - and the recorder holds one-signed changes for a frame,
suppresses whole-frame lighting and warms up first. A tally that skipped all that would be an
estimate of a different program.

It **declines to suggest anything** when the change is spread evenly, and says so. A zone is a
promise to stop looking somewhere; offering one for a camera whose change is genuinely all over
the picture is advising somebody to blind it a bit at a time.

Collection is opt-in - the recorder walks these same pixels fourteen times over per frame and has
no use for a heatmap.

### Saved is not the same as in force, and nothing had ever said so

**Narrowed 2026-08-22 and finished 2026-08-23.** The site asked for live adjustment after meeting
this warning - see "Changing a setting without restarting the recorder" at the top. The paragraph
below stays true of the settings that define a *stream*, and stopped being true of thresholds,
detection zones, the clip timings, the segment length, the trigger filter, retention and (per
camera) `aiMode`. **The warning itself was then the problem**: it fired on any recording setting
because it compared nothing, so it would have been crying wolf on exactly the ones this feature
fixed. It is per key now, from the one table, and it takes the camera too.

The recorder loads `opentrueview.json` once, at start-up, and never again. That is right - re-reading
it mid-run would mean re-deriving a camera's profile while a clip is open - but it means every
recording setting on the settings page has always had a gap between being saved and being used,
and neither the page nor `config set` mentioned it.

It became worth fixing with zones because a zone is the first setting somebody will change, look
at the result, and change again. Watching the recorder carry on exactly as before is a very
reasonable way to conclude the feature does not work.

So both surfaces now say it, from the heartbeat that already exists:

```
cam-25: motionThreshold = 0.003

  ! A recorder is running (pid 23264) and is still using the settings it
    started with. Restart it for this to take effect.
```

**Unsure counts as not running.** An unreadable or stale heartbeat says nothing, because sending
somebody to interrupt recording for no reason is the worse mistake on an NVR. Sixty seconds is the
staleness window everywhere else and this reuses it rather than inventing a second definition of
alive, which would eventually disagree with the REC light.

It applies to every recording setting, not only zones - pre-roll, post-roll, motion mode,
thresholds - all of which have had this property since `run` was written.

### Drawing it, and the canvas that had to be right

Nobody can aim a rectangle in fractions, so the settings page has an editor: drag on the picture,
a cross to remove, a live "watching 86% of the picture" readout. The hidden text field stays the
single source of truth and carries the same string the CLI takes, to the same `Mask.Parse`, so the
two cannot come to disagree about what a zone means.

**The obvious canvas is the wall's snapshot, and it is the wrong one.** Cameras on this fleet
ignore the profile on a snapshot request - asked for `cam-23`'s substream, the camera returns the
same **3840x2160** main-stream JPEG it returns for the main profile. Meanwhile that camera's
substream is **352x240**, which is 4:3, and the detector scales it to 160x90, which is 16:9. So
the detector's picture is that substream stretched, and a rectangle drawn on a main-stream
snapshot is a rectangle in a different coordinate space. Nothing would look wrong. The zone would
simply cover the wrong part of the scene - and a zone covering the wrong part of the scene is
invisible by construction, because what it suppresses never happens.

So `ZoneFrame` pulls the substream itself over the same `RtspClient` the recorder uses, takes a
keyframe and the frame after it, and scales it to 640x360 - **the same stretch `scale=160:90`
applies**, aspect ratio and all. A 4:3 substream therefore looks slightly wide in the editor, and
that is correct rather than a bug: it is the shape the differencer works in and the shape a zone's
fractions refer to. Loaded only when a card is opened, and cached for 20s, because otherwise
visiting the settings page opens an RTSP session to all fourteen cameras.

**Honest footnote: the misalignment did not actually materialise on the cameras checked.** Compared
against `cam-23`'s main-stream snapshot, the cars and the kerb line land within a few pixels, so
that camera's substream is the same field of view squashed rather than cropped, and the snapshot
would have worked. The point is that this is now true by construction rather than by luck on the
two cameras somebody happened to test.

Two smaller things the editor had to get right, both found by driving it:

- **A click is not a region.** Without a minimum size a stray click adds a rectangle that ignores
  nothing and cannot be seen in order to be removed.
- **The drag was reading a coordinate space two pixels wide of the one it drew in.** The picture
  box has a 1px border and its bounding rect includes it, while the overlay is `inset:0` and the
  rectangles are positioned in percentages of *that*. 0.4% of error, invisible, and exactly the
  drift this whole feature exists to prevent. Both now read the same element, so it is structural
  rather than something to keep in step.

### What it is worth, measured on the live fleet

The `motion` meter on `cam-25`, same camera, minutes apart:

| | frames triggering | bursts |
|---|---|---|
| no zone | **110 of 129 (85%)** | 1, continuous |
| the palm ignored (14% of the frame) | **8 of 137 (6%)** | 2, discrete |

And the **real recorder**, three minutes each way against a scratch footage root:

| | motion events | clips |
|---|---|---|
| no zone | **181** in 180s - one a second | 1, and it **never closed** |
| the palm ignored | **35** | 2, and the first **closed at 117s** |

That second table is the one that matters, and the byte column is deliberately absent from it: in
a three-minute window with genuine activity in the car park, both runs recorded most of the time
and the sizes were within 4% of each other. **What changed is that clips can end.** Without the
zone `cam-25` is in the state the archive shows - one clip merging into the next until it hits the
ten-minute cap, 210 MB at a time. With it, motion stops for long enough that a clip closes. The
storage saving is real but it is an overnight measurement, not a three-minute one, and it belongs
with next-step 3.

`motion --file` honours the camera's zone too, so the offline tuning tool and the live recorder
agree: the same recorded clip scores 31% of frames in 78 bursts without the zone and 7.3% in 16
with it.

**Seventeen self-test checks**, 465 to 482, including that a subject outside the zone scores exactly
what it scored before the zone existed, that dusk is still suppressed under one, that a region
drawn off the edge is clamped rather than refused, and that an evenly-changing scene is offered no
zone at all.

### And it found that pixel detection had been running at a sixth of its stated rate

Not a zone bug - a fleet-wide one, found because `--map` made the frame count worth looking at.
`motion cam-25 60` analysed **36 frames in 60 seconds** while the log line beside it said
`analysing 160x90 grey at 4 fps`.

The detector feeds FFmpeg a **raw elementary stream over a pipe**, which carries no timestamps -
that is what makes it elementary - so FFmpeg stamps it at its own default of **25 fps**. The
cameras here send 4 to 20. Asking `fps=4` of a 4 fps stream that FFmpeg believes is 25 fps does not
pass every frame, it keeps 4 of every 25. Measured directly on `cam-25`'s substream, fed exactly as
the detector feeds it:

```
119 frames in  ->  19 frames out
```

So live pixel detection has been running at **0.64 fps since the day it was written**, sampling a
subject once every 1.6 seconds. Every file-based measurement in this document is unaffected - a
file has real timestamps, so `motion --file` was always correct - which is why nothing ever looked
wrong: the instrument used for tuning was the one that worked.

**It cannot be fixed by decimating before FFmpeg**, which is the obvious move: every non-keyframe
is a delta from its predecessor, so dropping encoded frames corrupts everything after them until
the next IDR. Decimation has to happen after decoding, and after decoding we are the ones holding a
clock. The `fps` filter is now used for **file** input only, where it does what it says, and live
frames are decimated on arrival time - which is the right clock here and breaks no rule, because
nothing the detector produces is ever written to a file.

The tolerance is 90% of the interval rather than 100%, and that matters: a camera sending exactly
4 fps into a 250 ms gate has half its frames arrive a millisecond early and dropped, halving the
rate again - the same mistake one layer down.

| | before | after |
|---|---|---|
| `cam-25`, 4 fps camera | 0.6 fps analysed | **3.2 fps** |
| `cam-17`, 20 fps camera | ~3.2 fps | **3.9 fps**, held there by the decimator |

**The severity tracked the camera's frame rate, and it was worst where it mattered most.** A 20 fps
camera came out near 3.2 fps by accident and looked fine. A 4 fps camera got a sixth of the
intended rate - and the 4 fps cameras are the four Reolinks, which are pinned to `motionMode pixel`
precisely because they report no motion of their own. The cameras most dependent on this detector
were the ones it was sampling least.

**What it changes about detection is worth stating rather than assuming.** Six times as many
samples means consecutive frames are closer in time, so a moving subject displaces less between
them and scores *lower* per frame - while being sampled far more often and triggering far sooner.
The trigger is now up to 250 ms behind an event rather than up to 1.6 s. Whether the 0.25%
threshold wants revisiting on that basis is a question for the overnight run in next-step 3, which
now has a fifth thing to measure.

## Blue Iris is the incumbent, and it is running right now

Discovered 2026-08-19. **Blue Iris 5 is installed and its `BlueIris` service is Running**, with
14 cameras enabled and actively recording. Four things follow, and the first is the one that
will bite:

1. **Keeping it running is a development asset, not a problem** — decided 2026-08-19. It is a
   working reference NVR on the same footage, its clips are test material for `motion --file`,
   and it means the site keeps recording while OpenTrueView is still being built. Worth knowing
   that every camera is already carrying two RTSP sessions from it and `run` adds up to two
   more; cameras do cap concurrent sessions, so if unexplained stream drops ever appear across
   the fleet at once, this is the first thing to rule out. Nothing has hit that limit so far —
   but **the wall now adds a fifth session per camera** while it is open, since every tile is
   live video rather than six of them, so the margin is thinner than it was. One session per
   camera however many people are watching, which is what makes that affordable at all.

   **Confirmed by measurement 2026-08-20**, and with one correction worth carrying: Blue Iris
   holds **two RTSP sessions plus one HTTP** per camera, so a raw connection count reads *three*
   on a perfectly healthy camera. `machine` splits the two, because the RTSP column is the only
   one a session leak shows up in. Measured now, with the recorder stopped: 2 RTSP on twelve
   cameras, **1 on `.26` and `.27`** — which independently reproduces point 3 below, that `.26`
   has no substream configured in Blue Iris and `.27` has no path at all.
2. **It is a working reference for storage.** ~3.15 TB of footage for 14 cameras across the
   two drives, with the "New" folder capped at ~1.7 TB / **15 days** before it moves to the
   archive. That independently corroborates OpenTrueView's 14-day continuous default, and the
   two-folder new→archive arrangement is the same shape as the two-tier retention.
3. **Its camera list cross-validates `ProfilePicker`.** Blue Iris pairs a main and a sub URL
   per camera, and every pairing matches what OpenTrueView chose independently over ONVIF —
   Hikvision `Channels/101` + `/102`, Dahua `subtype=0` + `subtype=1`, Reolink
   `h264Preview_01_main` + `_sub`. Two exceptions worth noting: `.26` has **no** substream
   configured in Blue Iris, and `.27` has **no path at all** (`:80//:554:1[]`).
4. **`.28` exists in its config but is disabled**, which is why the network scan never found
   it. There is a fifteenth camera position, not fourteen.

**~~No friendly camera names exist anywhere yet.~~ All fourteen now do**, named by the site
through the settings page on 2026-08-21 - see the list at the top of this file. The reasoning
below is why it had to be a person doing it, and it is kept because it explains why the ONVIF
model string is not a name.

Blue Iris still calls them `My Camera 1`-`My Camera 15`, i.e. the factory defaults, and OpenTrueView
derives an unnamed camera's name from the ONVIF model string (`General VD-2T81-AS`) - four of
which are the same string, which is why this matters more here than on most fleets. The
`LinseyDoor_Cam2...mp4` on the Desktop was a hand-renamed export, not a configured name. So naming
the fleet is real, unavoidable, human work — nothing can be imported. `config set <cam> name
"Front gate"` is how it lands, or the name field on the settings page.

**Security finding, worth fixing before anything ships.** Blue Iris addresses `.17` as
`/stream0?username=admin&password=<md5-of-a-trivial-default>`. That hash is
`MD5("123456")` — verified. So the one camera on this fleet with genuine person/vehicle
classification is on a trivial default password, passed in a query string. Two separate
problems: the weak credential, and a scheme that puts it in URLs, logs and process lists.
OpenTrueView itself never does this — it uses RTSP Digest and keeps the password in DPAPI — but
the camera still needs its password changed.

### Cameras can always be adjusted by hand, and for six of them that is the only way

`config tune` is a convenience, not the authority. The six cameras that refused it over ONVIF
(`.20 .25 .31 .32` Reolink, `.45`, and `.27`'s clamp) can simply be set in their own web UI,
and anything OpenTrueView cannot reach — encoder profile, zones, schedules, IR cut, password —
belongs there anyway. After changing a camera by hand, run:

```
config rescan <camera>          pick up the new resolution / codec / GOP
config tune <camera> --verify   confirm on the wire what it is really sending
```

`rescan` is what stops the config drifting away from the fleet, and the whole design depends
on the config being an account of what the cameras *are*, not what they were when added.

## Current state

`OpenTrueView.Probe` — builds clean, **701 self-test checks pass**, and has now run twelve hours
against the whole fleet without leaking anything. Commands:

```
Setting up
dotnet run -- config init [--local]        create opentrueview.json
dotnet run -- config add <host> [u] [p]    probe a camera and add it  [--name] [--id] [--machine]
dotnet run -- config add-subnet 192.168.20 scan a /24 and add everything that answers
dotnet run -- config list | show <cam>     what is configured
dotnet run -- config set <key> <value>     site setting; three words for a per-camera one.
                                           A running recorder is asked to pick up the settings
                                           that can be, and told about the ones that cannot
dotnet run -- config set <cam> motionIgnore "x,y,w,h[;...]"
                                           parts of the picture pixel detection leaves alone.
                                           Aim it with 'motion <cam> --map'; '-' clears it
dotnet run -- config reset <cam>           empty a camera's overrides so it follows the site.
                                           Its audio and its detection zone are kept
dotnet run -- config reset defaults|storage  put the site defaults or the retention policy back
                                           to the built-in ones  [--apply]
dotnet run -- config order <cam> <n>       move a camera in the order every page shows
dotnet run -- config passwd <cam>          re-enter a password  [--machine] [--env VAR]
dotnet run -- config passwd <cam|all> --rescope machine|user
                                           move stored passwords between DPAPI scopes without
                                           retyping them - machine scope is what a recorder
                                           starting at boot needs  [--apply]
dotnet run -- config rescan [cam|all]      re-read profiles after changing camera settings
dotnet run -- config tune <cam|all> --gop auto [--apply]   write fps/GOP/bitrate to the camera
dotnet run -- config check [cam] [--wire]  validate, check FFmpeg is startable by the
                                           account that records, then connect to every camera
dotnet run -- config time [cam|all] [--apply]  read every camera's clock; point them at NTP
dotnet run -- config time <cam> --history      every reading ever taken of it  [--at <moment>]
dotnet run -- config ai                    is an object classifier set up, and does it work.
                                           OpenTrueView ships no model and no inference runtime;
                                           this is how a site points at one it installed
dotnet run -- config ai --models           what may legally be installed, and the one thing not to
dotnet run -- config ai --detector <cmd> [--args "..."] [--classes person,car] [--size 416x416]
dotnet run -- config ai --check            start it and see whether it answers at all
dotnet run -- detect <cam> [secs]          watch what the object detector sees, live, with the
                                           scores it is filtering out as well as the ones it keeps
dotnet run -- config ai --try <cam>        put a real frame from a real camera through it and
                                           print what came back. The install check
dotnet run -- config set <cam> aiMode <off, observe or gate>
                                           what it does on that camera. Off unless set, per
                                           camera, and no site default - gate is the only
                                           setting in OpenTrueView that can stop a clip being recorded

Recording
dotnet run -- run [cam...] [--for secs]    record the fleet: motion clips, and the substream
                                           watched for motion. Writes a heartbeat beside the
                                           config; stops cleanly on a 'recorder.stop' file
dotnet run -- retention [--apply]          what the retention policy would delete
dotnet run -- retention --drill [days]     run the policy against a backdated tree and watch it work
dotnet run -- clips [cam] [--days n]       browse the clip archive, newest first
dotnet run -- reindex [cam] [--days n]     find clips still in the fragmented form - a power cut,
                                           or recorded before indexing existed - and rewrite
                                           them with their index  [--apply]
dotnet run -- triggers [cam] [--days n]    what has been cutting the clips, per camera
dotnet run -- hold [clip-id] [reason]     protect a clip from retention  [--release] [--list]
dotnet run -- export <clip-id|cam from to>  cut footage out to hand over  [--write] [--h264]

Who can use the web app
dotnet run -- users                       who can sign in, and as what  [--path]
dotnet run -- users add <name> [role]     create an account  [--password-env VAR] [--must-change]
dotnet run -- users passwd <name>         set a password; signs that account out everywhere
dotnet run -- users role <name> <role>    viewer | operator | admin
dotnet run -- users disable|enable <name> suspend an account without losing its record
dotnet run -- users remove <name>         delete it

Serving the web app over HTTPS
dotnet run -- cert [--path]               the certificate, what it names, and its fingerprint
dotnet run -- cert --new [name...]        replace it - everyone who trusted the old one must re-trust

What was done to this site
dotnet run -- log [--days n]               sign-ins, holds, exports, and every change  [--who] [--did]
dotnet run -- machine [--watch]              what this host is doing, and what OpenTrueView costs it
dotnet run -- machine --decode [--measure]   which decoder review uses here, and why
dotnet run -- autostart                      does this site come back after a reboot? Both the
                                             recorder and the web app  [--web for one of them]
dotnet run -- autostart [--web] --install [--at-logon]
                                             make it. Refuses when the entry would run as an
                                             account that cannot read what it needs - the camera
                                             passwords for the recorder, the account store for
                                             the web app  [--remove]
dotnet run -- autostart --grant-system       let SYSTEM read users.json and web-cert.pfx, which a
                                             web app started before anybody logs in needs

Inspecting one camera (no config needed)
dotnet run -- discover [seconds]          WS-Discovery (multicast; blocked across VLANs)
dotnet run -- scan 192.168.20             TCP sweep a /24 for RTSP / vendor ports
dotnet run -- probe <cam|host> [u] [p]     device info, MAC, profiles, stream URLs, event topics
dotnet run -- events <host> [user] [pass] [secs]   live ONVIF event stream
dotnet run -- selftest                    759 checks + pre-roll accuracy table
dotnet run -- stream <cam|rtsp-url> [secs] [--audio]
                                            pull live video, depacketise, report GOP, the RTP clock
                                            and every media section the camera offered. --audio
                                            also pulls the audio track and checks that samples
                                            divided by the declared rate match the RTP clock,
                                            which is the one number that catches a misread payload
dotnet run -- record <rtsp-url> [secs] [out.mp4]   write a fragmented MP4 clip to disk
dotnet run -- watch  <cam|host> [secs] [outdir]    motion-triggered clips from one camera
```

Once a camera is in the config, its id works anywhere a host does, and its stored
credentials, chosen profile and tuning are used. `OPENTRUEVIEW_CONFIG` overrides the config path;
otherwise a `opentrueview.json` in the working directory wins, then `%ProgramData%\OpenTrueView\`.

Credentials come from `CAM_USER` / `CAM_PASS` or a masked prompt — deliberately not from
argv, which is world-readable in the process list.

- `Soap.cs` — SOAP 1.2 + WS-Security UsernameToken digest. The digest is
  `SHA1(rawNonceBytes || created || password)`; using the base64 nonce text instead is the
  classic cause of "Sender not authorized".
- `Discovery.cs`, `Scanner.cs` — finding cameras. Port 8000/88/8080 alone are **not** a
  camera signal (they produced false positives against a Heimdall dashboard); only 554,
  8554 and 37777 count.
- `OnvifDevice.cs` — device info, media profiles (incl. `GovLength`), event topic set.
  **Media1 alone is not enough — for two independent reasons.**
  1. Dahua/Amcrest answer both `GetProfiles` and `GetVideoEncoderConfiguration` with a stub
     containing only `Name` and `UseCount` — no resolution, no rate, no GOP — which silently
     rendered every Dahua profile as `0x0 @ 0 fps`.
  2. Media1 predates HEVC, so its `GovLength` sits under an `<H264>` element that does not
     exist on an H.265 stream. Hikvision's H.265 profiles therefore parsed *perfectly except
     for the one number the entire pre-roll design turns on*, which is a far more dangerous
     failure than the obviously-broken Dahua case.

  Both are fixed by falling back to **Media2** (`ver20/media/wsdl`), where `GovLength` is an
  *attribute* on `tr2:Configurations` and H.265 is representable at all. The fallback fires
  when resolution **or** GOP is missing — keying it on resolution alone misses case 2.

  Three related traps, all of which bit: matching the service namespace on `/media/wsdl`
  catches both ver10 and ver20 (match the full `/ver10/` and `/ver20/` strings); Dahua
  reports frame rates as `"6.000000"`, which `int.TryParse` rejects, silently yielding 0 fps;
  and **Reolink serves ONVIF on port 8000**, which made four cameras look like ONVIF was
  switched off. `ResolveDeviceUrlAsync` now tries 80 then 8000 using the unauthenticated
  `GetSystemDateAndTime` that ONVIF requires every device to answer.
- `EventMonitor.cs` — ONVIF PullPoint long-poll, with START/stop edge and object-class
  extraction across vendor naming differences.
- `PreRollBuffer.cs` — the design-critical piece. Evicts and extracts on whole GOPs.
- `RtpClockRepair.cs` - watches the camera's RTP clock and supplies one from arrival time when it
  stops. Three of the four Reolinks stopped theirs on 2026-08-20, which produced files holding every
  frame and no timing at all. Deliberately breaks the no-jitter rule, because the alternative is a
  file nothing can play - and says so loudly rather than papering over a broken camera.
- `RtspClient.cs` — RTSP 1.0 over **interleaved TCP**, with Basic and Digest auth. TCP rather
  than UDP because it needs no inbound RTP port pairs through the VLAN boundary and cannot
  silently drop packets; head-of-line blocking is irrelevant when writing to disk. Two things
  that bite: a 401 on the first request is normal (the camera is announcing its scheme, not
  refusing), and RTSP messages can arrive *interleaved with media*, so the reader must consume
  a whole message when a frame does not begin with `$` or the next read lands mid-header.
  **The mirror case is equally real and cost a session to find: media can arrive in front of an
  RTSP *reply*, so `SendOnceAsync` skips interleaved frames before reading a status line.** One
  rule, both directions.
  It also keeps the session alive: `GET_PARAMETER` (or `OPTIONS`) every half-timeout, on its
  own task, writes serialised behind a lock. **Dahua cameras drop the stream at ~83s without
  this**; Hikvision and Reolink do not, which is exactly why it is easy to miss.
  Finally it **locks onto one SSRC** and counts what it drops in `ForeignPackets`, because
  Reolink multiplexes stale sessions onto the newest connection and the result is a file with
  hours of drift baked into it. See the live-video section; this is the sharpest edge here.
- `Sdp.cs` — enough of RFC 4566 to get the codec, clock rate, control URL and out-of-band
  parameter sets. H.264 packs those into one `sprop-parameter-sets`; H.265 splits them across
  `sprop-vps` / `sprop-sps` / `sprop-pps`.
- `Depacketiser.cs` + `H264Depacketiser.cs` + `H265Depacketiser.cs` — the codec-sensitive
  layer, one interface and two implementations. Shared logic (NAL buffering, Annex-B framing,
  access-unit assembly, prepending parameter sets to keyframes) lives in the base class; only
  the payload split and the "is this a keyframe / a parameter set" tests differ. The HEVC NAL
  header is **two bytes** with the type at `(b0 >> 1) & 0x3F` — using H.264's `b0 & 0x1F`
  yields a stream that looks plausible until something tries to decode it.
  Access units are closed on an RTP **timestamp change** as well as on the marker bit: per
  RFC 3550 all packets of one access unit share a timestamp, so that is definitive, whereas
  the marker is only a claim.
  **Parameter sets are keyed on the id they declare, not on their bytes**, and replaced rather
  than collected - `cam-17` varies two trailing bytes of its SPS and the old rule kept every one
  of them for the life of the process. There is a hard ceiling of 32 behind that, for the next
  camera rather than this one. See "Bounding the parameter sets".
- `Mp4Box.cs` — box construction. Everything in MP4 is length + 4CC + payload; the only trap
  is that *which* boxes are FullBoxes (a version byte and 3 flag bytes before the payload) is
  per-box in the spec and not guessable, and getting one wrong shifts every later field by 4.
- `SpsReader.cs` — pulls width and height out of the SPS, undoing RBSP emulation-prevention
  bytes first. Worth the ~200 lines because the bitstream is ground truth: ONVIF has already
  been caught lying about the codec on this fleet, so it cannot be trusted for dimensions
  either. Verified independently — it derives 2560x1440 and 3840x2160, matching ONVIF.
  `BitReader.Unescape` is that unescaping on its own, because **bit-reading is not the only
  thing that needs it** — anything copying bytes out of a NAL by offset does too, and both
  places that did were getting it wrong.
- `Fmp4Writer.cs` — init segment (ftyp + moov) then a moof+mdat per fragment, cut on keyframe
  boundaries because that is the only place a fragment may legally start. Things that cost
  time here, all of which fail *silently*:
  - **`mvex` is what declares the file fragmented.** Omit it and a player reads the empty
    sample table, concludes the track has no samples, and plays nothing — the file opens fine.
  - The sample table (`stts`/`stsc`/`stsz`/`stco`) must stay **empty**; the fragments describe
    the samples. Filling both in and having them disagree is a classic unplayable file.
  - MP4 stores NALs **length-prefixed**, not Annex-B. The depacketiser emits Annex-B (which is
    what the pre-roll buffer and any future ONNX tier want), so the conversion happens here.
  - `trun`'s `data_offset` is measured from the first byte of the enclosing `moof`, so the moof
    has to be built once to learn its own length before the offset can be filled in.
  - Sample durations come from **RTP timestamps**, not arrival times, or network jitter gets
    baked into the file as real timing.
  - The *last* sample of a fragment has no successor to measure against, so it reuses the
    previous interval — right to within a frame when recording, and wrong by 6x for a live
    single-frame fragment, which is why `WriteFragment` takes an optional `nextRtpTimestamp`.
    Recording never has that value; the live path holds a frame back precisely to have it.
  - **Open the file with `Fmp4Writer.CreateOutput`, never `File.Create`.** The latter takes an
    exclusive lock, and an exclusive lock on a file that is playable-while-being-written is the
    one thing that can make it useless. See "The recorder was locking every file it was writing".
  - **`hvcC` copies profile_tier_level out of the SPS by offset, so emulation prevention has to
    be undone first.** It was not, until 2026-08-19, and every H.265 file written before then
    carries `60 00 00 03` for compatibility flags it should read `60 00 00 00`, shifted
    constraint flags, and a general_level_idc of **zero**. Nothing complained for two months
    because decoders read the real parameter sets from the arrays and ignore this copy. The
    arrays are still stored escaped, which is correct — only parsed *fields* need unescaping.
- `ClipRecorder.cs` — the recorder proper: ONVIF events on one task, RTSP frames on another,
  producing motion-triggered clips that begin before their own trigger. Design points:
  - **All clip state is mutated only on the frame loop.** The event task does nothing but
    record that motion happened; the frame loop decides what that means. Otherwise pre-roll
    extraction races with frames still arriving.
  - **Triggers are stamped with our clock, never the camera's.** Camera clocks on this fleet
    are up to 21 years out — a trigger timestamped from one of those would ask `PreRollBuffer`
    for a moment it has never held.
  - The clip closes at `lastMotion + PostRoll + MergeWindow`, so motion resuming inside the
    window continues the same file rather than opening a new one.
  - Pre-roll is written as a single fragment. Legal, because `PreRollBuffer.Since` guarantees
    it starts on a keyframe and a fragment may span several GOPs.
  - `MaxClipLength` exists so a stuck sensor cannot record until the disk fills.
- `Config.cs` — `opentrueview.json`: storage, site defaults, and a list of cameras each pinning
  its **record** and **view** profile. Both streams are stored explicitly rather than
  re-derived at start-up, because the fleet survey proved there is no fleet-wide rule (see
  `ProfilePicker`). Overrides are nullable throughout so "not set" stays distinct from "set
  to the value that happens to equal the default", and `ClipOptionsFor` is the single place
  the camera-override → site-default → built-in fallback precedence lives. Saves via temp
  file + `File.Replace`, so a crash mid-save cannot leave the site with no camera list.
  **The camera list's order is the display order**, on every surface — `Reorder` and `MoveCamera`
  move entries rather than numbering them, and nothing anywhere may re-sort it. See "Sort the
  cameras on the wall" in the backlog.
  **`RecordingDefaults` is the only place the built-in settings are written down**, and
  `StorageOptions` names its three the same way. They were written twice until 2026-08-21 and had
  drifted apart on post-roll — 30 as the seed for a new config against 10 as the fallback for an
  absent field — with nothing able to see it, because each copy was right where it was read. The
  self-test asks both at once now. **Do not add a second copy of any of these numbers**, in this
  file or in a page; `/api/settings` reports them so the browser has no reason to hold one.
  **There was a third copy until 2026-08-23**, in `ClipOptions`' own property initialisers - the
  ones `watch` prints, so they are a value somebody sees rather than dead code. They agreed, which
  is the only state a duplicated default is ever in until it is not. They read `RecordingDefaults`
  now and the self-test asks them too.
- `Secret.cs` — camera passwords, encrypted with **DPAPI reached by P/Invoke** rather than
  the `System.Security.Cryptography.ProtectedData` package, to hold the zero-NuGet line. It
  is about forty lines. Three encodings: `dpapi-user` (default), `dpapi-machine` (for a
  service running as a different account), and `env` (vault-injected). `plain` remains,
  because the four Reolinks' password is genuinely **empty**, which is not the same as unset,
  and an empty `CAM_PASS` reads back as unset on Windows. A failed decrypt is reported as
  "re-enter the password", never as corruption — a user-scoped secret read by a service
  account looks exactly like that and is entirely recoverable.
- `ProfilePicker.cs` — picks the record and view streams. Record is the largest picture;
  view is the largest stream under 1280x720, falling back to the smallest available. This
  exists because "profile 0 is main, profile 1 is the substream" is wrong on this fleet:
  the second profile ranges 1280x720 down to 320x240 and on several units the *third* is
  better. It also emits the notes that turn a survey finding into installer-facing advice —
  GOP over 1.5s, sub-6 fps main stream, HEVC-only, substream below 640x360.
- `ConfigCommands.cs` — the `config` verbs. `add` is one command with an IP in it; everything
  an installer should not be expected to know is discovered and written down. `check` is the
  important one: it validates the file and then *connects*, comparing the SDP codec against
  what is stored, because Media1 has no legal `H265` value and firmware therefore reports an
  HEVC encoder as H264. It also sizes the fleet's continuous-recording ceiling against actual
  free space. `reset` is the way back — one key at a time has always been `set <cam> <key> -`,
  and the whole block is `config reset <camera>`, which **empties** the overrides rather than
  copying the site's current numbers into them. It keeps the camera's audio setting and its
  detection zone, because neither is a departure from a site default. Dry run until `--apply`.
- `EventTopics.cs` — decides whether an ONVIF notification is worth recording. See the
  status-topic finding below; this is not fussiness, it is the difference between a working
  recorder and one that records continuously forever.
- `ContinuousRecorder.cs` — the substream tier: fixed-length fMP4 segments, cut on keyframe
  boundaries because that is the only place a fragment may legally start. Each segment is
  standalone (its own init segment), so any one of them plays alone and a truncated one plays
  up to its last complete fragment. `FrameReceived` is the seam for the detection tier that
  does not exist yet, and it keeps firing even when writing is paused for disk space — running
  out of disk should not mean stopping detection. Two things that would silently misbehave:
  the segment end time is passed into the close path rather than read off the pending
  fragment buffer (by then it has usually just been flushed, which yields a zero-length
  segment), and the free-space check is on a 30s timer rather than per frame, because
  `DriveInfo` is a syscall and this loop runs at the substream's full frame rate for every
  camera at once.
- `Retention.cs` — **two tiers, two clocks.** Continuous folders expire on
  `storage.continuousRetentionDays`, day folders on `storage.retentionDays`, and the continuous
  sweep runs first so a day past the substream cutoff but inside the clip cutoff loses the bulk
  and keeps the evidence. Under space pressure it deletes continuous first regardless of age.
  Deliberately narrow: it will only delete a directory whose name parses as a date, or the
  `continuous` folder inside one, and whose camera is **configured** — a camera removed from
  the config keeps its footage until someone deletes it on purpose. Clip bytes are measured
  non-recursively so the continuous subfolder is not double-counted, which would make the
  space pass think it had freed twice what it did. `retention` alone is a dry run; `--apply`
  acts.
- `RunCommand.cs` — the fleet supervisor: up to **two** recorders per camera (clips and
  continuous) plus the retention loop, until Ctrl+C. `watch` records one camera and stops when
  its stream stops, which is right for a test and useless for a product — every failure that
  matters here is transient. The backoff resets only if the recorder survived two minutes, so
  a camera refusing connections is not hammered. Directories resolve **per clip and per
  segment**, not per run, or a recorder up for a month files everything under the day it
  started and retention-by-directory has nothing to work with. It prints the storage
  consequences of the plan before it starts, because that is the number the admin owns.
- `MotionZone.cs` - the parts of a picture pixel detection is told to leave alone: a rectangle in
  fractions of the frame, and the mask that rasterises a list of them onto the analysis grid.
  **Ignore-here rather than watch-here**, because an empty watch-here list blinds a camera in
  silence and an empty ignore list changes nothing. Owns the two denominators that keep a zone
  from quietly changing the threshold's meaning or breaking dusk suppression - see "Detection
  zones", which is the one part of this worth reading before touching it.
- `LiveTunable.cs` - what each setting does to a *running* recorder: live, needs-a-restart,
  nothing the recorder reads, or - for exactly one key - **it depends on the camera**. **One
  table, and it is the vocabulary rather than an annotation on it** - both `config set` switches
  consult it before dispatching, so a case added to either is unreachable until this says what the
  key does. That makes one direction of drift structural instead of a rule somebody has to
  remember. The third bucket exists because without it the honest answer gets rounded up to yes:
  renaming a camera used to tell somebody to restart the recorder that records their property. The
  fourth exists because `aiMode` genuinely has no single answer, and the alternative to admitting
  that was rounding it to whichever answer is true more often - which on this fleet would have
  been right fourteen times out of fourteen and wrong on the first site that is not this one.
  `CameraFacts` is what it asks, read off the heartbeat rather than the config, because the config
  is the thing that has just been edited.
- `LiveSettings.cs` - the per-camera holder the recorder reads through, on the `Plan` rather than
  on a recorder because recorders are replaced on every reconnect and a camera that dropped would
  otherwise revert to the settings it started the day with. It holds two things and holds them
  **differently**, which is worth reading before adding a third. The detection settings are a
  **merge, not a swap**: `Apply` overwrites only the live fields of the record in use, because
  `PixelMotionOptions` also describes an FFmpeg process already running. The clip timings are a
  record carrying nothing else - `ClipTimings` - because the options a clip recorder is using are
  assembled per recorder and thrown away with it, so there is nothing durable to merge into. Both
  reach the same guarantee: nothing that is not live can be applied, and **`PreRoll` is
  deliberately not a member of `ClipTimings`** - the self-test says so, because completing the set
  is exactly the tidy-looking edit that would blind a clip's pre-roll. `Applies` lists what it
  really handles
  and it is half of `LiveTunable.Applied`, which the self-test asserts equals the table's live
  set - what stops a setting being advertised as instant while nothing applies it.
  **It also refuses, which is new as of 2026-08-23**: `canClassify` is a constructor argument
  rather than something callers check, so `Apply` declines an `aiMode` this camera could never run
  and reports it in `Declined`. That makes "a camera is never told about a tier it cannot run" a
  property of the class rather than a guard somebody has to remember - and the refusal is printed,
  because a surface judging on a ten-second-old heartbeat can be wrong and the recorder cannot.
- `LiveRetention.cs` - the site-wide holder, because the sweep is site-wide: one loop for the
  whole fleet, so one object rather than one per camera. **The sweep is not its only
  reader**, as of 2026-08-23: the free-space floor in it is what pauses the substream tier, and the
  continuous recorder reads it through here rather than from the record it was built with. Hands back a whole `StorageOptions` so
  the sweep reads the type it always read, and **merges rather than swaps** for a sharper reason
  than its per-camera twin - the footage root arrives in the same record and must never be
  adopted, or the sweep would expire one tree while the recorders wrote into another. Acts at the
  next sweep rather than at once, deliberately, and records when that was so the reload can say
  how long the wait is.
- `LiveNotice.cs` - what to say to somebody who has just saved something, given what they moved
  and what is running. **The judgement, and none of the wording**: `config set` and the settings
  page both call it, and the remedies differ - a console says "restart it", a browser links to
  the panel that would. Pure, so the self-test drives every combination without a recorder, and
  the one side effect - dropping `recorder.reload` - stays with each caller where it can be seen.
  `Lands` is the third thing it answers, added 2026-08-23: **when** a picked-up key is really acted
  on, from `LiveTunable.LandsWhen`. Empty means every one of them is in force now, which is what
  makes it safe for a surface to say so - and both surfaces had been saying it regardless.
  `RestartWhy` is the fourth, added the same day with `aiMode`: **why** a key that is live on most
  cameras is not live on this one. It takes a camera now as well as the keys, and both call sites
  always had one to give.
  **`RemovalNotice` is in the same file and is deliberately not a case of it.** Everything above
  answers a question about keys and says a change is *not yet* in force; a removal has no keys and
  says the camera *still is* - the recorder goes on recording one that has been forgotten, into a
  folder retention has just stopped sweeping. Same staleness rule, opposite direction.
- `SettingChanges.cs` - what a save actually moved, in the table's vocabulary, by diffing the
  stored record against the one replacing it. A card posts fifteen fields at once, and warning
  about the fourteen that did not move is how the page came to advise a restart for a zone that
  was already in force. **Every diff ends in a catch-all**: the named comparisons are normalised
  away and the rest of the record is compared wholesale, so a field added next year is reported
  under a name the table does not know - which resolves to needing a restart.
- `MotionMap.cs` - where the change is rather than how much of it there was, and the instrument
  the zone is aimed with. Folds the changed pixels onto a coarse grid, suggests a rectangle, and
  replays the frames it saw through the **real** `FrameDifferencer` to say what ignoring it would
  buy. Declines to suggest anything when the change is spread evenly, because a zone is a promise
  to stop looking somewhere. Opt-in: the recorder has no use for a heatmap.
- `Ffmpeg.cs` - the one binary OpenTrueView cannot work without, and the check that says whether it is
  there. **It answers two questions, not one**: whether the caller can start it, and whether the
  account that actually records the property can - which are different, and only the second one
  matters. `OnlyForMe` is the state that reads as healthy and is not, and it is what six cameras
  were in for six hours on 2026-08-22. `Resolvable` is decided by **starting** it, because a
  hand-rolled `PATH` search is a second implementation of the operating system's own search order.
  `ForAService` is null off Windows and null when the machine `PATH` cannot be read, and **no
  caller treats null as a fault** - unsure is not a reason to refuse. See the section at the top.
- `ObjectDetector.cs` - the object tier: an outside classifier run as a **subprocess**, told what
  is in each frame. `PixelMotionDetector`'s shape one process further out, deliberately, because
  that arrangement has twelve hours of soak behind it. Also `DetectorProtocol`, which is the wire
  format as a pure function of a string - the piece most likely to be subtly wrong, and a parser
  that can only be exercised by starting a Python process is a parser nobody exercises. And
  `SubjectWindow`, which is the gate's whole judgement, clock-injected like `TriggerAudit`, and
  **opens on doubt**: a classifier that has crashed, has not answered yet, or was never set up
  suppresses nothing. That is the property the tier rests on rather than a nicety. And `AiTier`,
  which is the live half of `aiMode` - read per trigger and per lifecycle pass, never latched,
  because a trigger is over the instant it is judged.
- `AiModels.cs` - what may legally be installed and the one thing that may not, shared by
  `config ai --models` and the settings panel. A table rather than a paragraph because a licence
  rule written down twice is one that will eventually disagree with itself. Deliberately carries
  no release file names: assets get renamed between versions, and a confidently wrong filename
  beside a download link is worse than none.
- `AiCommands.cs` - the `config ai` verb, most of which is not configuration. It explains, it
  lists what to fetch, and `--try` puts a real picture from a real camera through the detector -
  the same rule `StorageTarget` follows by writing a file to validate a footage root. `--stub` is
  a detector that detects nothing, for exercising the protocol without a model; it is a test
  harness rather than a feature and is deliberately absent from the usage text.
- `SubstreamFrame.cs` - one picture from a camera's substream in the geometry the detectors work
  in. Extracted out of the web app's `ZoneFrame` when `config ai --try` became a second caller,
  and the thing that would have drifted between two copies is **which coordinate space a
  measurement was made in** - which is invisible by construction when it goes wrong.
- `TriggerAudit.cs` — decides at runtime whether a camera's own detector actually works, using
  pixel detection as the instrument, and promotes the observer to a trigger when the camera is
  shown to be silent. Pure and clock-injected, so the self-test can drive nine hours through it
  in a millisecond. It distinguishes a camera that answered its polls and reported nothing from
  one that never answered at all — the same symptom, opposite remedies, and it took a soak to
  notice. See "Trigger source selection" and "The soak test".
- `CameraProvision.cs` — probing a host and turning it into a camera entry, shared by `config add`
  and the settings page. Re-adding a configured camera refreshes it in place and keeps everything
  set by hand.
- `CameraTuner.cs` — writing fps / keyframe interval / bitrate to a camera and then finding out
  whether it did it. Shared by `config tune` and the settings page.
- `CameraClock.cs` - reading and setting camera clocks, shared by `config time` and the health
  page. Probes the NTP server over SNTP before pointing anything at it, seeds a badly wrong clock
  by hand before handing it to NTP, compares time zones by meaning rather than by spelling, and
  falls back to a hand-set clock on the three cameras whose own NTP client makes things worse.
  **`PosixTimeZone` finds the DST changeovers by watching the zone, not by reading its
  `AdjustmentRule`s** - Windows stores floating rules and Linux stores concrete dates per year, and
  the version that read the rules dropped the whole DST clause off Windows. The abbreviation table
  is keyed on both spellings of a zone id for the same reason.
- `ClockHistory.cs` - every reading ever taken of a camera's clock, so footage can be placed
  against the clock that camera had *then* rather than the one it has now. Never interpolates: a
  correction is a step, and averaging across it invents a drift the camera never had. Records the
  camera's **face** separately from its UTC drift, because on this fleet those differ by an hour
  and only one of them is burnt into the picture.
- `CameraHealth.cs` — the one implementation of "is this camera working", shared by `config check`
  and the health page. Everything it reports is measured on the wire; nothing is read back from
  the camera's own settings.
- `Holds.cs` - legal hold: a `<file>.hold` marker beside the footage, carrying who kept it and
  why. Retention honours it in both the age sweep and the space pass, and the clip's sidecar and
  thumbnail are protected with it. Held footage deliberately does not move. Since accounts exist,
  the "who" is the signed-in name rather than free text.
- `Users.cs` - accounts and roles for the web app: PBKDF2-HMAC-SHA256 at 600,000 iterations
  (50 ms measured on this host), a security stamp that revokes open sessions, a sign-in throttle
  with an injectable clock, and `WebExposure`, which decides whether the app may listen where it
  is being asked to - accounts, and since 2026-08-20 encryption, both of which are refusals rather
  than warnings. Kept in the recorder rather than the web app so the self-test can drive it and so
  `users` works without starting a server.
- `UserCommands.cs` - the `users` verb. The web app is the thing being protected, so it cannot be
  the only way to manage the protection: losing the last administrator has to be recoverable by
  somebody standing at the machine.
- `WebCertificate.cs` - the certificate the web app serves HTTPS with, made by OpenTrueView on demand
  and kept beside the config. Machine-scope DPAPI over the private key, because unlike a camera
  password a key cannot be re-entered. Names every address this machine answers to, in the IP form
  a browser matches, and gives each one a single spelling so the fingerprint stays put - see
  "HTTPS, and the one number". `CertCommand.cs` is the `cert` verb, and it exists mostly to print
  that fingerprint next to an explanation of the only thing it is for.
  **`NamesIn` parses the DER and must never go back to `X509Extension.Format()`**, which Windows
  and Linux format completely differently - that cost a start-up-fresh certificate on Linux, which
  is the same symptom the `::1` bug caused on Windows and the one thing this feature cannot have.
- `SecureFile.cs` - the owner plus Administrators on Windows, mode 0600 everywhere else, on the two
  files that hold something worth stealing. Extracted out of `Users` when the certificate arrived:
  what would drift between two copies is which identities keep access to a private key, and the
  weaker copy would not announce itself. **It did exactly that off Windows until 2026-08-21**, where
  it protected nothing and both callers suppressed the warning - see "Running it on Linux".
  `ReadableByOthers` is the question asked of the same class that sets the mode, for the same
  reason.
- `Executable.cs` - how to spell an OpenTrueView command in advice printed to a person, per platform.
  Twenty lines, and it exists because five messages hard-coded `OpenTrueView.Probe.exe` - every one of
  them the kind somebody follows literally, at the moment they are stuck. Same fault as printing
  `w32tm` on a host that has never heard of it.
- `EventLog.cs` - what was done to this site and by whom, one JSON line per event beside the
  config. A much shorter list than "everything that happened", on purpose: the soak proved that a
  log of the routine is a log nobody opens. Never throws, because an audit trail that can refuse
  the action it is auditing is worse than none. `LogCommand.cs` is the `log` verb - named `log`
  because `events` is already the verb for a camera's ONVIF notifications, which are a different
  thing entirely.
- `SiteEvents.cs` - the entries **both** surfaces can cause, written down once. Counting every slug
  against the files that write it found five the settings page recorded and the console did not, so
  a site administered from a console left no trace of adding, removing, retuning or reordering a
  camera, or of configuring an object detector. The wording lives here rather than at ten call
  sites for the reason everything else in this project is shared: five pairs of duplicated
  sentences is five chances to drift. Writing it that way found the page interpolating a
  `List<string>` into every `camera-tuned` note it would ever have written.
- `CameraWeb.cs` - the link to a camera's own web interface, built from its host and from nothing
  else. Two shortcuts it deliberately refuses: reusing a stored URL, which on `.17` would carry a
  live credential into an href; and reusing the ONVIF port, which on the four Reolinks is 8000
  and is not where their UI is.
- `MachineState.cs` - what this host is doing and what OpenTrueView costs it: both processes, the
  ffmpeg count, physical memory by P/Invoke, the volumes, and established connections split per
  camera into RTSP and everything else. That split is the feature: a raw count of three per camera
  is what healthy looks like here, and a panel that called it a leak would be switched off.
  `MachineCommand.cs` is the `machine` verb, and `--watch` is the soak's sampler.
- `Autostart.cs` - whether the recorder comes back after this machine restarts, and installing an
  entry that makes it. **Installs on Windows and reports on Linux**, because a scheduled task can
  be created, read back and removed here while a systemd unit cannot even be loaded here - the
  same restraint `HostFirewall` shows, and the reason `deploy/systemd/` is reviewed rather than
  tested. `AccountBoundCameras` is the sharp part: a start-up entry runs as SYSTEM, and a
  `dpapi-user` password does not open for it, so the install **refuses** rather than producing a
  recorder that starts every morning and records nothing. `Blockers` is separated out so the
  self-test can drive both judgements without a Task Scheduler, and takes `atAConsole` so the page
  and the console give the same verdict with different remedies. `AutostartCommand.cs` is the
  `autostart` verb. The remedy it names is `config passwd --rescope`, which moves a stored
  password between DPAPI scopes **without anybody typing it again** - the plaintext is decrypted
  and re-encrypted inside one process and is never prompted for, printed or passed as an argument.
  Dry run until `--apply`, and it goes both ways.
- `DecodeBench.cs` - which decoder review should use on this host, decided by timing every method
  against this site's own footage rather than by naming one. **It counts the frames each produced**,
  because on this box five of nine methods returned faster than software by returning nothing, and
  the fastest number on the table belonged to one of them. An unmeasured host gets software, and
  nothing displaces it without a 15% margin.
- `WebServerInfo.cs` - how the app is reachable and what it would take to change that: the
  bindings, every address this host has and how far each one reaches, the certificate, and the
  firewall's state. It reports and changes nothing, because a running server cannot move itself.
  `Preview` runs a proposed binding through `WebExposure` rather than describing the rules a
  second time - and checks the URL is bindable first, because failing towards "it would start" is
  the one way a preview must not fail.
- `HostFirewall.cs` - which firewall this host has, whether it is on, and the command to open one
  port to one subnet in that firewall's dialect. Extracted out of `WebServerInfo` when `config
  time` became a second caller, and what would have drifted between two copies is the **scoping**:
  this host has internet egress, so a rule without a source is not a rule for the cameras, it is a
  public service. Which tool is here is read from the filesystem, because `ufw` and `nft` live in
  `/usr/sbin` and a check built on running them would report "no firewall" on a host that has one.
  It never claims a port is open.
- `Export.cs` - cutting a window or a clip out of the archive to hand to somebody, with a manifest
  written beside the file and into it. Refuses to splice across a gap unless that is acknowledged,
  cuts on the keyframe at or before the moment rather than after it, and reads its own output back
  before calling it an export. `ExportCommand.cs` is the `export` verb.
- `ClipIndex.cs` — the archive, read from the footage tree: a sidecar per clip where one exists
  and a reconstruction from the file where it does not. Also the only place a clip id from a URL
  is turned into a path, so the traversal guard lives here and is pinned by the self-test.
- `TriggerStats.cs` - what has been cutting the clips, per camera, off those same sidecars. Counts
  clips cut rather than triggers raised and says so on every run, because a trigger arriving while
  a clip is open extends it - so the honest number is the one it can get and the missing one is
  named rather than approximated. A clip with no sidecar is its own column and never folded into
  either side.
- `RetentionDrill.cs` - a tree of backdated day folders shaped like the real fleet, swept once
  per simulated day by the real `Retention.Sweep`. Footage is written at one byte per megabyte,
  so forty-five days of operation costs a few MB and a second. It is the only evidence retention
  has ever had, and the sweep takes an injectable clock and free-space probe so that the space
  pass - the half that deletes footage which has not expired - can be watched at all.
  **Shaped like the real fleet means the tiers too, which it was not until 2026-08-23**: it wrote
  a `continuous` folder for every camera every day whatever the config said, and the space pass
  sheds that tier first, so it modelled a squeeze that costs a safety net on a fleet that keeps no
  substream. It reads `ContinuousEnabledFor` per camera now, off the **real** entries before they
  are replaced by the bare stand-ins the sweep runs against - that is an override, and reading it
  off the drill config would answer with the site default for all fourteen. A camera that does not
  keep it gets **no folder at all rather than an empty one**, because the sweep enumerates any
  that exists and would sort it to the front of the space pass and free nothing from it.
- `StorageUsage.cs` — what the footage has actually cost, walked off the tree: bytes per tier per
  day, and a rate expressed per 24 hours of *recording* rather than per calendar day.
  **And per camera**, which is the half that can be acted on: a total says how much, and only the
  split says what to do about it. Shared by
  `config check` and the settings page. See "So the storage figures are now measured".
  **The denominator is the whole difficulty and it broke once already**: recording time comes from
  the continuous tier where there is one, because segments measure recorder *uptime* rather than
  activity - and from the clips' own first-to-last write span where there is not, because this site
  stopped keeping the substream and every day after that answered zero hours while its bytes stayed
  in the numerator. `RecordedFrom` says which was used and `StorageUse.MeasuredFrom` reports the
  **weakest** clock in the window, because a rate quoted without saying how its denominator was got
  is how it came to be six times too large for two days. See "The storage rate was measured against
  a clock that had stopped".
- `ContinuousIndex.cs` — the same idea for the continuous tier, and what makes the safety net
  reviewable rather than merely stored. Segment lengths are derived from the last write rather
  than from the nominal length or the next segment's start, and gaps between segments are kept
  rather than smoothed. Owns the traversal guard for segment ids, pinned by the self-test.
- `FootageCalendar.cs` - which days a camera has footage for, and which tier. Replaced a
  continuous-only day list that made a day with clips and no substream invisible in the review
  page's picker - footage that exists and cannot be found, which is the one thing that page is for.
  The old method was deleted rather than left beside it.
- `SelfTest.cs` — 508 checks; should still become a real test project. Now covers the event
  classifier both ways, config round-tripping, override precedence, DPAPI round-trip,
  retention's blast radius and its space pass in all four of its judgements, the trigger audit's
  verdicts in both directions, the archive listing with and without an index entry, the
  continuous timeline's durations and gaps, and — since 2026-08-20 — password verification, the
  sign-in throttle driven through an hour of lockout by an injected clock, the security stamp in
  both directions, whether the web app may listen where it is being asked to, and the web
  certificate - which it verifies by generating one and reading it back, the only way the
  fingerprint-instability bug could have been caught.
  The event log is pinned four ways, including that it cannot break the thing it is logging and
  that no password reaches the file. The machine panel's one judgement is pinned in both
  directions, including that a healthy fleet does not look like a leak. The clock history is
  pinned in fourteen, the sharpest being that a correction is never averaged across and that a
  moment falling inside one is flagged rather than answered confidently.

`OpenTrueView.Web` is eight files plus six pages, and it project-references the recorder so there is
one implementation of everything, never two:

- `Program.cs` — the endpoints. Loopback-bound by default, and every one of them declares which
  role may call it. It refuses to start if any API endpoint does not — see "User management" — and
  it refuses to start on plain HTTP off loopback, since `https://` in `--urls` now costs nothing
  but the four characters. Three things have to hold together before this is reachable from
  anywhere but this machine: the binding, the accounts and the encryption. **And since 2026-08-21
  it refuses to start without its own pages** - the content root comes from the executable's
  directory rather than from the working directory, and a web root that is not there is a refusal
  rather than ASP.NET's warning-and-404-everything.
- `Auth.cs` — the cookie scheme, the stamp check that runs on every request, the gate in front of
  the static files, and the start-up check that no endpoint was left undecided.
- `Sessions.cs` — signing in and out, first-run setup, changing your own password, and the
  account CRUD behind the settings page.
- `Exports.cs` — planning an export and handing the file back as a download, shared with the
  `export` verb through `Export`. Two at a time at most: an H.264 re-encode will use every core it
  is given and the recorder is on this box.
- `ZoneFrame.cs` - one frame of a camera's substream in exactly the geometry pixel detection works
  in, for drawing a zone on. **Not the snapshot path**, which on this fleet answers a substream
  request with the main-stream picture - and on the 4:3 substreams that is a different coordinate
  space, so a rectangle drawn on it would cover the wrong part of the scene with nothing looking
  wrong. Pulls the substream over `RtspClient` and applies the same aspect-breaking stretch the
  detector does.
- `SnapshotProxy.cs` — the stills path: per-camera pacing, a cache the length of each variant's
  own polling interval, FFmpeg downscaling as
  a subprocess, and snapshot URIs resolved at runtime so `.17`'s plaintext password never
  reaches disk.
- `LiveStream.cs` — the video path: one RTSP session per camera fanned out to N WebSocket
  viewers as fragmented MP4, H.264 and H.265 alike. Also the one place that builds an RFC 6381
  codec string, which is the only value here a browser can reject outright. See the live-video
  section for what it cost to get right.
- `ClipArchive.cs` — the archive: thumbnails rendered on first view and cached beside the clip,
  one render at a time per clip so a page of forty cards cannot spawn forty FFmpeg processes.
- `FrameServer.cs` — the review path: runs of JPEG frames rendered out of recorded footage for
  the cameras this browser cannot decode. A run rather than a frame, because the seek and the
  process launch are the cost and the decoding is not. See the review section.
- `MachineMonitor.cs` — samples the host every ten seconds and keeps an hour of it, whether or
  not anybody has the page open. That is the difference between a monitor and a readout:
  everything the soak established about this system is a statement about a trend, and a panel
  that only watched while somebody was looking could never answer "was it doing that an hour ago".

Seven pages: the wall at `/`, the archive at `/clips.html`, review at `/review.html`, health at
`/health.html`, settings at `/settings.html`, sign-in at `/login.html` - which is also the
first-run form and the choose-your-own-password form - and **machine state at `/machine.html`**.
The last two are administrators only.

**The event log is no longer a page.** It is a card on the settings page that opens over it, and
`/log.html` is a stub that redirects to `/settings.html#log` - kept rather than deleted because
the path is in this file, in commit messages and quite possibly in a bookmark, and a 404 is a
worse answer than a redirect. It moved because it is read when somebody is already asking "what
changed here", which is a settings question, and a whole navigation tab for something opened once
a month made the bar longer on every other page.

Four shared scripts: `wwwroot/review.js` is
the transport — variable-speed playback both ways, frame stepping and the time-of-day scale, and
since 2026-08-21 `CW.CameraTime`, which reconciles that clock with the one the camera burnt into
the picture — used by the review page and the clip player alike; `wwwroot/session.js` is loaded first by every page
and puts the signed-in name in the header, removes the controls this role cannot use, and sends
the browser back to sign in when a session ends mid-visit; `wwwroot/export.js` is the export panel,
shared by the clip player and the review timeline so the two cannot disagree about what an export
contains; and `wwwroot/zoom.js` is wheel-to-zoom and drag-to-pan over a picture, shared by the
wall's expanded viewer and the review page so the same wheel does the same thing in both — and so
the *consequence* can differ, which is the point: on the wall it pulls the main stream, on review
it says which tier has the detail.

**Plus `wwwroot/theme.css` and `wwwroot/theme.js`, added 2026-08-23** — the palette, and the
kilobyte that decides which of its blocks wins. Both are loaded in `<head>` by all seven pages,
and both are in `Auth.IsPublic` because the sign-in page is: a gated asset is a 302 the browser
discards in silence. `theme.js` runs before the body paints so a chosen theme does not arrive as a
flash, which is also why it is not part of `session.js` — that loads at the end of the body, and
the sign-in page deliberately does not load it at all.

## Finding a moment in the archive, and taking a piece of it

Built 2026-08-21, from three asks against `/clips.html`. Dates and a camera dropdown were already
there; what was not is any way to say *when in the day*, any way to recognise a camera by sight,
and any way to take less than a whole clip.

**Time of day, filtered in the store rather than in the page.** `ClipIndex.Query` takes a window
and applies it per day, so 22:00 to 06:00 over a fortnight is fourteen nights. It has to live
there for one reason: the listing is capped, so a page filtering afterwards would be filtering
what survived the cap - and on this archive a single noisy night fills 200 clips before the
interesting one is anywhere near the response.

Two decisions inside it, both wrong the other way:

- **A clip matches if it was RUNNING in the window, not if it started there.** Motion merges here,
  so clips reach ten minutes. Measured against the real archive, 22:00-06:00 lets through exactly
  four clips that began at 21:5x - and they are cam-25's and cam-45's ten-minute merges, precisely
  the ones a start-time test would hide. It is also the same test `Export.Plan` applies, and the
  two agreeing is what stops a clip being listed and not exportable.
- **Both midnight cases are one case.** The window can wrap and the clip can cross it, so rather
  than a truth table the window is tested anchored on the day before, the clip's own day, and the
  day after.

**A face per camera**, from `ClipIndex.Poster` - the newest clip, two directory listings, no
sidecar read. Deliberately not a live snapshot: this is the archive rather than a monitor, and
drawing a filter strip should not put fourteen requests on a fleet that is also recording. Past
twenty cameras it falls back to the dropdown, because beyond that the strip is taller than the
listing it filters and scanning forty faces is slower than typing.

**In and out marks on the clip player**, `I` and `O`, drawn on the shared scale by dimming what is
outside the selection. The export already understood a window - it is what the review page sends -
and the player was the only surface with no way to name one, so taking a minute out of a
ten-minute merged clip meant exporting ten and trimming it somewhere else, where whatever came
back would have no manifest and no provenance while looking exactly like the real thing.

Verified on cam-26: 60s marked out of a 3m06s clip produced 27.3 MB against the whole clip's
74.3 MB, starting 0.24s early - the keyframe at or before the mark, which the dialog now says.

## The recorder light, and explanations you can ask for

Four changes to the shared chrome, 2026-08-21, all asked for after seeing the pages running.

### Is it recording, on every page, for everybody

A light in the navigation bar, and for an administrator it is also the switch.

| | |
|---|---|
| **green**, gently pulsing | a recorder is running - cameras armed, clips cut when something moves |
| **grey** | nothing is watching. Not an error: a site may have chosen this |
| **amber** | there was a recorder and its heartbeat has gone stale, so it did not stop - it died |

**No red anywhere in it, deliberately, and that was the request.** Red on a bar like this should
mean something is wrong, and a site that has chosen not to record is not wrong. A colour that
shouts at a deliberate state is a colour people learn to ignore, and then it is not available for
the state that deserves it. Amber is kept for the one state nobody chose.

**The third state is the one worth having.** The recorder removes its heartbeat file on a clean
shutdown, so a heartbeat that is present and stale is not "stopped" - it is a recorder that died
without anybody noticing. That distinction existed in the file all along and nothing had ever
surfaced it.

**Green is a new palette token rather than a hex at the point of use.** The palette here is
teal-based and had no green: `--confirmed` means "this check passed" and appears on every page many
times over. Recording is not a check result, it is a live state, and reusing `--confirmed` would
have made the one element on the bar that changes by itself the same colour as everything that
never does. `--live` is `#1E7A45` on light and `#45C077` on dark, defined in `session.js` beside
the bar it serves, in all three theme states the pages support.

**It is readable by a viewer and clickable only by an administrator.** That is the point of
putting it in the bar rather than leaving it on the machine page: "is any of this being kept" is
the first question anybody has about a security system, and until now the only place to ask it was
a page two of the three roles cannot open. This file already records the shape of that bug - *the
wall telling every viewer the whole site was not recording*. So `/api/recorder` is a new
viewer-level endpoint carrying one bit and a start time, the button is inert without the role, and
the server refuses regardless - verified at 403 for both directions as a viewer.

**Stopping asks; starting does not.** Starting is recoverable in a click. Stopping means the
property is not being recorded, and that should not happen because somebody clicked the wrong
thing on their way to the archive. Neither is instant - a recorder takes a moment to write its
first heartbeat and a stop closes open clips before it goes - so the light is re-read twice
afterwards rather than assumed from the button press, the same rule the machine panel already
follows.

### The log moved onto the settings page

A card that opens the log over the page, rather than a seventh tab. Same endpoint, same grouping
by day, same two colours - `sign-in-refused` and the four things that mean something left the
building. `/log.html` is now a stub redirecting to `/settings.html#log`, and the hash opens the
dialog, so an old link lands on the log rather than merely on the page containing it.

### Explanations you can ask for, rather than paragraphs everybody reads

`data-info` on any element gives it a small circled **i** that opens a dialog. Declarative, swept
once by `session.js` and again by any page that renders its own cards, because there are seven
pages and the alternative is remembering to wire one up each time - the same argument that put the
navigation there.

The text is plain, split into paragraphs on blank lines, with `backticks` becoming code. Escaped
first and then given exactly those two pieces of markup: half of these strings contain a command
or a path, and letting them carry arbitrary HTML would make every future explanation a place to
get quoting wrong for no gain over a blank line.

It is where the long prose went - retention's three fields, the log, where accounts are kept, and
the detection-zone paragraph, which was six lines on every camera card and is now one line and an
icon.

### And the paths came off the pages

`C:\ProgramData\OpenTrueView\users.json` was printed at the foot of the **sign-in page**, to anyone who
could load it. That was fine while the app was loopback-only and is not now that it can be served
over HTTPS to the property network: a filesystem path is a small thing to hand an unauthenticated
caller and it is nothing at all to hand somebody who has not signed in yet.

It earns its place in exactly one case, which is the case it was written for: **there are no
accounts**, somebody is about to create the first administrator, and which file it lands in is
worth checking - a scratch `OPENTRUEVIEW_CONFIG` being the reason it might not be the one they expect.
That case is loopback-only by construction, because the app refuses to start off loopback without
an account. So the line now reads *"the account will be created in ..."* and appears only then.

On the settings page the same path moved behind the icon on the accounts heading, together with
the reason anybody would look for it - which is more useful than the bare path was, and is not on
screen for the ninety-nine visits that are not about that.

### The bug it introduced, and where it came from

The zone explanation contains `` `motion cam-25 --map` `` in backticks - and the camera cards are
built inside a JavaScript template literal, so the first backtick ended the string. The settings
page threw `SyntaxError: Unexpected identifier 'motion'` and rendered **no cameras at all**.

Worth recording because the failure is one step removed from its cause: the syntax error is in a
template literal, and what broke was a data attribute in HTML that happens to live inside one. It
was found by opening the page and counting what loaded - fourteen cameras expected, zero present -
rather than by reading, and it is the same lesson as the perl edit earlier in this file: *the
characters that make prose readable are the characters that terminate strings.*

## One navigation, and the hidden attribute that did not hide

Two page-wide faults, reported as "the menu moves around and the wall says no picture over
fourteen good pictures".

**The navigation was written seven times and had drifted into three shapes**: ghost buttons among
the filter controls on the wall and archive, plain unstyled buttons on review, and text links up
in the eyebrow on health, log, machine and settings - so it changed appearance *and* moved to a
different part of the page depending on where you came from. Worse, every page listed every page
except itself, so the remaining items slid one place along; and review had simply **lost its
Settings link**, which nobody had noticed because there was no single list for it to be missing
from.

One list in `session.js` now, and all seven hand-written navs deleted - every page in that commit
is a pure deletion. **The current page is shown and marked rather than omitted**, which is what
actually stops things moving: measured afterwards, the seven items sit at the same x positions on
six pages whose content widths are 1600, 1600, 1600, 1100, 1100 and 940.

**And `[hidden]` did not hide.** A class setting its own `display` beats the UA stylesheet's
`[hidden]{display:none}`, so an element the script had correctly marked hidden stayed on screen.
The wall captioned fourteen working pictures "no picture / retrying", and the archive captioned
loaded thumbnails "no preview" - the same fault on a second page, which is the argument for
guarding the absence rather than listing the offenders. `[hidden]{display:none !important}` is on
all eight pages now instead of two.

**Static assets now revalidate.** `UseStaticFiles` sends an ETag and no `Cache-Control` at all,
leaving the browser to guess - roughly a tenth of the file's age. With the navigation living in
one shared script and the pages no longer carrying their own, a browser holding yesterday's copy
of that file rendered **every page with no menu at all**. `no-cache, must-revalidate` now: the
ETag makes the answer a 304 with no body, measured at 0 bytes, and the whole site is thirteen
files and about 300 KB on a LAN.

**It applies to every static file rather than to a list of extensions**, which is what made
`theme.css` correct on the day it was added without anybody having to think about it - the same
reason the `[hidden]` rule guards the absence rather than naming the offenders.

## Network notes

Cameras are on **192.168.20.0/24**, isolated from the 192.168.10.0/24 LAN — nothing on
.20.x answers TCP from a .10.x host, and multicast discovery does not cross the boundary.
Development therefore happens **on the NVR host**, which sits on the camera network.

### Camera inventory (surveyed 2026-08-18 from the NVR host, 192.168.20.19)

The original "no host has 554 open" note was **wrong** — it was a scan run from the .10.x
side of the VLAN boundary, which cannot reach these cameras at all. From the NVR host,
**14 cameras answer RTSP** and all 14 return a valid RTSP `OPTIONS` response.

All 14 have now been probed over ONVIF. Vendor mix: 4 Reolink, 5 Hikvision-family,
5 Dahua-family.

| Cam | Vendor / model | ONVIF port | RTSP `OPTIONS` |
|---|---|---|---|
| .17 | D80A_WL (gSOAP) | 80 | 200, no auth |
| .20 | Reolink `IPC` | **8000** | 200, no auth |
| .21 | HS-VST08G2-ISA-SL | 80 | 200, no auth |
| .22 | Hikvision DS-2CD2386G2-ISU/SL | 80 | 200, no auth |
| .23 | Dahua `IP Camera` | 80 | 401 Digest |
| .24 | Dahua `IP Camera` | 80 | 401 Digest |
| .25 | Reolink `IPC` | **8000** | 200, no auth |
| .26 | Amcrest IPC-Color4K-T | 80 | 401 Digest |
| .27 | Hikvision DS-2CD2385FWD-I | 80 | 200, no auth |
| .29 | VD-2T81-AS (Dahua OEM) | 80 | 401 Digest |
| .30 | VD-2T81-AS (Dahua OEM) | 80 | 401 Digest |
| .31 | Reolink `IPC` | **8000** | 200, no auth |
| .32 | Reolink `IPC` | **8000** | 200, no auth |
| .45 | HS-AST08G2-IA | 80 | 200, no auth |

Not cameras: .1 (gateway), .12, .13, .18 — 80/443 only, no RTSP.

**The "five cameras have ONVIF disabled" conclusion was wrong.** Four of them (.20, .25,
.31, .32) are Reolink, and **Reolink serves ONVIF on port 8000, not 80** — they had been
answering the whole time; the probe was simply knocking on the wrong door. Only `.27`
genuinely needed enabling, which was done. `OnvifDevice.ResolveDeviceUrlAsync` now tries
80 then 8000, so a bare IP works for every camera in the fleet.

Credentials are not uniform: the Reolinks are `admin` with an **empty** password, the rest
share one login. Note a Windows wrinkle — an empty `CAM_PASS` env var reads back as unset,
so the tool falls through to its password prompt; pass the empty password as an argument,
or answer the prompt with a bare Enter.

### What the cameras actually stream (probed 2026-08-18, all 14)

Codec figures here are from **Media2 and confirmed against the live RTSP stream**. An earlier
version of this table was wrong — see finding 1.

| Cam | Model | Main stream | fps | kbps | GOP | Other profiles | Smart events |
|---|---|---|---|---|---|---|---|
| .17 | D80A_WL | **H265** 4096x1944 | 20 | 8000 | 80 = **4.0s** | H265 1024x480 @500k | **person/vehicle** |
| .20 | Reolink IPC | H264 3072x1728 | 4 | 4096 | 10 = 2.5s | H264 640x360 @64k | none |
| .21 | HS-VST08G2-ISA-SL | **H265** 3840x2160 | 6 | 8192 | 16 = 2.7s | H265 320x240; **H264 1280x720 @768k** | geometry only |
| .22 | Hikvision DS-2CD2386G2-ISU/SL | **H265** 3840x2160 | 6 | 6144 | 16 = 2.7s | H265 640x360 @128k | geometry only |
| .23 | Dahua IP Camera | **H265** 3840x2160 | 6 | 4096 | 12 = 2.0s | H265 352x240 | face |
| .24 | Dahua IP Camera | **H265** 2688x1520 | 8 | 4096 | 16 = 2.0s | H265 352x240; **H264 704x480** | face |
| .25 | Reolink IPC | H264 2560x1440 | 4 | 4096 | 10 = 2.5s | H264 640x360 @64k | none |
| .26 | Amcrest IPC-Color4K-T | **H265** 3840x2160 | 6 | 4096 | 16 = 2.7s | H265 352x240; H265 704x480 @512k | face, people-count |
| .27 | Hikvision DS-2CD2385FWD-I | **H265** 3840x2160 | 6 | 8192 | 16 = 2.7s | H265 320x240 @128k | geometry only |
| .29 | VD-2T81-AS | **H265** 3840x2160 | 6 | 4096 | 16 = 2.7s | H265 352x240 | face |
| .30 | VD-2T81-AS | **H265** 3840x2160 | 7 | 8192 | 16 = 2.3s | H265 352x240 | face |
| .31 | Reolink IPC | H264 2560x1440 | 4 | 4096 | 10 = 2.5s | H264 640x360 @64k | none |
| .32 | Reolink IPC | H264 2560x1440 | 6 | 4096 | 10 = 1.7s | H264 640x360 @160k | none |
| .45 | HS-AST08G2-IA | **H265** 1920x1080 | 4 | 2048 | 16 = **4.0s** | H265 320x240; H265 GOP 50 = **12.5s** | geometry only |

Four findings, each of which contradicts something the design assumed:

**1. The fleet is overwhelmingly H.265: 10 of 14, not the 6 first recorded here.**
Only the four Reolinks (`.20 .25 .31 .32`) are H.264. Every Hikvision-family and every
Dahua-family camera encodes HEVC.

The first count was wrong because **Media1's `Encoding` field has no legal `H265` value, so
firmware reports an H.265 encoder as `H264`.** Caught on `.22`: Media1 said H264, Media2 said
H265, and `stream` proved the wire format was H265. Believing Media1 would have routed HEVC
into the H.264 depacketiser and produced silent garbage — the failure would have surfaced as
unplayable clips long after recording. `OnvifDevice` now prefers Media2 for **every** profile
rather than only for profiles Media1 left obviously incomplete.

Two consequences worth carrying forward:
- **Never trust an ONVIF-declared codec.** Select the depacketiser from the SDP `rtpmap`,
  which is what the camera is actually about to send. `stream` already does this.
- **Only 6 of 14 cameras can offer the browser an H.264 stream at all** — the four Reolinks,
  plus `.21` (H.264 third stream, 1280x720) and `.24` (H.264 SubStream2, 704x480). The other
  eight are HEVC on every profile, so any "serve H.264 to incompatible clients" fallback in
  the viewer covers less than half the fleet and the rest would need transcoding. *(True, and
  it turned out not to matter: browsers here decode the HEVC substreams directly, so no such
  fallback was needed. See "Live video on every camera".)*

**2. Not one camera meets the "GOP = 1x frame rate" rule.** Every GOP is 1.7-4.0s, and
`.45`'s third stream is a 12.5s GOP. Per the `selftest` table that is 1.6-3.6s of pre-roll
overshoot on most cameras and ~12s on `.45`. Cheapest large win available; do it before
any recorder tuning.

**3. Main-stream frame rates are 4-8 fps, not the ~25 the storage model assumed.** Only
`.17` runs at 20. At 4 fps (`.20 .25 .31 .45`) a person crossing frame gives roughly four
samples — thin for identification. Storage will land well under the 5.8 TB budget, so
there is headroom to raise frame rate; that is a deliberate quality decision, not a default.

**4. The substream plan must be per-camera, not fleet-wide.** The design assumed a
~640x480 / ~512 kbps substream everywhere. Actual: `.21` (1280x720), `.24`/`.26` (704x480),
`.17` (1024x480) and the four Reolinks (640x360) are usable; `.23 .29 .30` offer only
352x240 and `.27`/`.45` only 320x240. Several cameras' *third* profile beats their second,
so profile choice has to be resolved per camera at config time.

**Camera-side smart detection is far too inconsistent to build on.** Exactly one camera
(`.17`) advertises person/vehicle classification. Five Dahua-family units offer face
detection (`.26` adds people-counting); four Hikvision-family units advertise only
geometric rules, whose `ObjectId` is a tracking handle rather than a class; and the four
Reolinks publish **no smart topics at all**. So the ONVIF pre-filter survives only as a
per-camera optimisation. **A uniform person/vehicle gate across this fleet requires the
ONNX tier** (YOLOX / NanoDet / MobileNet-SSD under ONNX Runtime, per the licence constraints) —
**which exists as of 2026-08-22, and wants a model installed rather than code written.** See
"The object tier".

### The GOP fix, applied 2026-08-19 — and what it exposed

`config tune all --gop auto --apply` run against all 14 cameras. **Result measured on the
wire, not from ONVIF:**

| Outcome | Cameras | Before → after (observed keyframe spacing) |
|---|---|---|
| Applied exactly | `.17 .21 .22 .23 .24 .26 .29 .30` (8) | 2.0-4.0s → **~1.00s** |
| Applied, clamped | `.27` | 2.67s → **~1.3s** (encoder settled near 8 frames, not the 6 requested) |
| Stored, not applied | `.45` | 4.0s → **still 3.96s** — ONVIF reports 1.0s |
| Refused silently | `.20 .25 .31 .32` (Reolink) | **unchanged**, 2.5s / 1.7s |

So 9 of 14 improved, 8 of them exactly. Pre-roll overshoot on those eight is now ~1s instead
of up to 4s, which was the entire point of next-step 4.

**Re-run independently with `--verify` and it reproduced exactly** — same eight at 1.00s, `.27`
at 1.33s, `.45` at 3.96s, the four Reolinks still reporting 10. The command is idempotent, so
re-running it is the right way to check the fleet has not drifted: it reports
`8 updated, 6 accepted-but-ignored, 0 failed` and that tally is now the honest one, because
`--verify` demotes the cameras that only *claim* to have taken the setting.

**Three vendor behaviours worth carrying forward, all of which look like success:**

1. **Reolink exposes no Media2 service at all.** They are all H.264, so Media1 *can* express
   their encoder — `GovLength` lives in an `<H264>` child element rather than as an attribute,
   and the request needs `ForcePersistence`. `OnvifDevice` now falls back to Media1 for exactly
   this case. It makes no difference: all four accept the SOAP call without a fault and then
   report the old value. **Their ONVIF encoder configuration is effectively read-only.**
2. **`.45` reports the new value and keeps streaming the old one.** `GetProfiles` says
   `GovLength 4` (~1.0s); the RTSP stream sends keyframes 3.96s apart. It stored the setting
   without applying it — probably wants a reboot.
3. **`.27` silently clamps.** Asked for 6, reports 6, emits about 8.

**This is why `--verify` exists.** A readback cannot distinguish case 2 from success, and case
2 is the dangerous one: the config would have recorded a 1s GOP that the camera never adopted,
and pre-roll would have been quietly wrong by 3 seconds with nothing looking broken. `config
tune --verify` now opens the stream afterwards and measures the real keyframe spacing, and a
camera that fails that check is counted as ignored rather than updated.

It is the same rule that already governs codec selection, applied one layer further out:
**ONVIF is a statement of intent, the bitstream is ground truth.** That rule has now been paid
for three times on this fleet — the codec, the dimensions, and now the keyframe interval.

Still to do by hand, in each camera's own web UI: `.20 .25 .31 .32` (Reolink), `.45` (or
reboot it and re-measure), and `.27` if 1.27s is not close enough.

### Most of what a PullPoint subscription carries is not motion

Found 2026-08-19, the first time the multi-camera recorder was run against live cameras.
Hikvision `.22` produced **two clips and 46 MB in seventy seconds** with nothing whatsoever
happening in front of it. The recorder was treating every ONVIF notification as a trigger,
and a PullPoint subscription carries the camera's *whole* notification surface:

```
tns1:Monitoring/ProcessorUsage                      <-- fires on a timer, forever
tns1:Monitoring/OperatingTime/LastReboot
tns1:Monitoring/OperatingTime/LastClockSynchronization
tns1:Device/HardwareFailure/StorageFailure
tns1:Device/Trigger/Relay
```

`ProcessorUsage` alone means a 4K camera records continuously until the disk fills. Two
separate fixes were needed, and both matter:

1. **Topic classification, allowlist not denylist** (`EventTopics`). An unrecognised topic
   does **not** record. The opposite failure — a camera whose detector we do not recognise,
   silently recording nothing — is quieter and just as bad, so ignored topics are counted and
   **named in the run summary**, and `config set <cam> triggerTopics <fragment>` overrides the
   classifier without a code change.
2. **`PropertyOperation="Initialized"` is not an event.** ONVIF requires a camera to replay
   the current value of every property when a subscription opens; `.22` sends seven. The
   event pump re-subscribes *by design* whenever a camera drops the subscription, so without
   this every reconnect fires a clip off stale state — and `.17` reconnects a lot.

After the fix the same run recorded nothing, correctly, and reported exactly which topics it
had declined to act on. `events` now marks each topic `[not a trigger]` or `[initial state]`
live, which is the fastest way to work out what a new camera model calls its detector.

Incidental finding: Amcrest `.26` publishes `tns1:AudioAnalytics/Audio/DetectedSound`. It is
not treated as a trigger by default, which is the right call given the two-party-consent
exposure — but note the camera is listening whether or not we record it.

Audio note: the Dahua units return fully populated `AudioEncoderConfiguration` (G.711),
i.e. audio is live on them. Given the two-party-consent exposure, audio should be switched
off per-camera rather than merely ignored by the recorder.

**Surveyed on the wire 2026-08-21**, because the ONVIF configuration is not the question - what
the camera puts in its SDP is. Ten of the fourteen offer an audio track, in **three different
codecs**, and three offer none at all. `stream <camera>` now names every media section the camera
offered. See "Record audio" in the backlog for the table and for the three things it changes about
that item - the sharpest being `cam-23` declaring RTP payload type 0 at 16000 Hz when the standard
defines it as 8000.

### Clock drift was real, and fatal to multi-angle review until 2026-08-20

**Fixed the same day - see "The clocks, fixed" below.** The survey that follows is what it
looked like before, and is kept because every number in it is an argument for something.

`GetSystemDateAndTime` against every ONVIF-reachable camera, compared to host UTC:

| Camera | Mode | Camera UTC | Drift | Reported TZ |
|---|---|---|---|---|
| .17 | Manual | 2018-01-22 17:04Z | **−3130 days** | CST-8 |
| .21 | NTP | 2026-08-18 21:26Z | +74 s | CST+8 |
| .22 | Manual | 2026-08-18 22:59Z | **+5609 s** | CST+8 |
| .23 | Manual | 2006-12-01 17:13Z | **−7200 days** | GMT+08:00 |
| .24 | Manual | 2005-06-02 07:39Z | **−7748 days** | GMT-08:00PDT |
| .26 | Manual | 2026-08-18 21:37Z | +686 s | GMT-08:00 |
| .29 | Manual | 2026-08-18 21:42Z | +1020 s | GMT-08:00 |
| .30 | Manual | 2026-08-18 21:28Z | +158 s | GMT-08:00 |
| .45 | NTP | 2026-08-18 21:26Z | +74 s | CST+8 |

Three cameras are years out. Among the ones that are merely *wrong*, .22 and .21 sit
**93 minutes apart** — so an incident recorded on both is unreconstructable today.

The two cameras set to `NTP` mode are still +74 s off, so their sync is failing rather than
merely being switched off. It is **not** an egress problem: the NVR host on .20.19 pings
8.8.8.8 and the .1 gateway fine, so the camera VLAN does have a route out. The likelier
cause is the factory NTP target — these units still report `CST+8`, i.e. untouched Chinese
factory defaults, and typically ship pointing at a Chinese NTP pool that is slow or
unreachable from here. Worth confirming per-camera rather than assuming.

**NVR host time — fixed 2026-08-18.** `w32time` was Stopped/Manual; it is now
Running/Automatic, peered to `time.windows.com` + `pool.ntp.org`, stratum 3, with a
confirmed successful sync. Note that `w32tm /config … /update` errors with `0x80070426`
if the service is not already running — the registry write still lands, so start the
service first and the error is harmless.

Being an NTP *client* is not enough: on Windows client SKUs the `NtpServer` provider ships
`Enabled=0 / InputProvider=0` and there is no inbound UDP/123 firewall rule, so the host
will not answer the cameras. Both must be set before pointing any camera at .20.19. Scope
the firewall rule to `192.168.20.0/24` — this host has working internet egress, so an
unscoped UDP/123 allow turns it into a public NTP reflector.

Fix before recording anything: stand up an NTP server reachable from .20.x (the NVR host
itself is the obvious candidate — it has working upstream), point every camera at it, and
set every camera's TZ to the property's actual zone rather than the factory CST+8.

### The clocks, fixed - 2026-08-20

The oldest unfixed problem on this fleet, and the one that made the multi-angle review this whole
system exists for impossible. Before: **8 of 14 cameras more than five seconds out**, three of them
by 3,130, 7,200 and 7,748 days, and `.21` and `.22` sitting 93 minutes apart. After:

```
  camera    host             mode     UTC drift    on its face  timezone
  cam-17    192.168.20.17    NTP      under 1 s    -1.0 h       PST8PDT
  cam-21    192.168.20.21    Manual   under 1 s    -1.0 h       PST+8:00:00PDT07:00:00
  cam-23    192.168.20.23    NTP      -1 s         -1.0 h       PST8PDT
  ...
  14 of 14 within six seconds
```

```
config time [camera|all] [--apply]    read every clock; point them at an NTP server
                                      [--server host] [--tz POSIX-TZ] [--manual] [--dst on|off]
```

`CameraClock` is the shared implementation, the fourth thing extracted this way after probing,
health and tuning. Dry run by default, because it changes the cameras and not our own file.

**The host end was already done and the notes were wrong about it.** `w32time` is Running,
`NtpServer` is `Enabled=1`, `AnnounceFlags=5`, there is an enabled inbound UDP/123 rule, and it is
stratum 3 with a successful sync. The missing half was always the cameras. `config time` probes the
server over SNTP - forty lines, no dependency - **before** writing anything, because a camera
cannot tell you its time source is unreachable. It stays wrong and says nothing, which is exactly
the state two cameras on this fleet were in.

**OpenTrueView still never trusts a camera clock**, and none of this changes that: triggers are stamped
with our clock because a camera 3,130 days out would ask `PreRollBuffer` for a moment it has never
held. What camera time governs is the OSD burnt into the footage, the camera's own event
timestamps, and whether two angles of one incident line up.

#### Four ways a camera lied about its clock, all of them reported as success

**1. The daylight-saving flag double-counts, and you cannot have both clocks right.** ONVIF's
`DaylightSavings` reads like "is summer time in force", and a POSIX TZ string with transition rules
in it already says that. Measured on cam-30, both ways, twice:

| flag | its own screen | its UTC |
|---|---|---|
| on | **right** | **+60 min** |
| off | -1.0 h | **right** |

That firmware applies the rule *and* the flag, to the stored clock rather than to the display. UTC
wins: it is what OpenTrueView compares, what ONVIF event timestamps carry, and what reconstruction
needs. The cost is that most of the fleet's on-screen clock reads an hour behind until November,
which is ugly and is burnt into the footage - a firmware fault worth knowing about rather than one
worth breaking UTC for.

**2. Cameras re-render the zone, and comparing the text calls that a refusal.** Send
`PST8PDT,M3.2.0/2,M11.1.0/2` to a Hikvision and read back
`PST+8:00:00PDT07:00:00,M3.2.0/02:00:00,M11.1.0/02:00:00`. Identical zone, spelled out. Compared as
strings that is four cameras reported as accepted-but-ignored for ever, with the same setting
re-pushed on every run - which is precisely the noise that hides a *real* ignored write.
`CameraClock.SameZone` parses both to offsets and rules and compares those. Same lesson as the
trigger topics: **a string assembled for a person to read must never be the string a machine
matches on.**

**3. Three cameras' own NTP client sets the clock wrong, by exactly the offset of this zone.**
`.21`, `.22` and `.45` - the HS/Hikvision units. Seed them by hand and they read correctly; switch
them to NTP and they jump **+7.0 h**, with their local time going the same way, because that
firmware treats the time the server hands it as *local* and converts it to UTC a second time. This
was found by making it worse: those three were fine before this session and the first fleet-wide
apply put two of them 7 hours out.

So `config time` tries NTP, measures, and puts the camera back into a hand-set clock if the
measurement says the switch made things worse. The finding is then **pinned** rather than
rediscovered - `config set cam-21 clockManual true` - because recomputing it would mean switching
three cameras to NTP, watching them jump seven hours, and switching them back, on every single run.
Same rule as the record profile: discover it once, write it down.

**4. The Reolinks discard clock writes entirely** - not the mode, not the zone, not even the time
itself. Seeding cam-31 by hand left it exactly where it was, at -5 s, having reported success. That
makes the clock the **fourth** thing those units accept and ignore, after the encoder
configuration, the motion topics and the time source. Their clocks have to be set in Reolink's own
app; nothing here can touch them.

They are pinned as `clockReadOnly`, and the reason that flag exists is a scheduled task. Without
it, four cameras report a failed write on every single run and the command exits non-zero for ever
- and **a task that always fails is a failure signal nobody reads**, which is the same argument
this file already makes about marking a down ONVIF service red on the health page. With it, they
are read, their drift is reported, and no write is attempted. They are currently within five
seconds, apparently from some sync of their own; if that ever wanders, the tool will say so and the
remedy is somebody opening the Reolink app.

#### Two things that had to be built to get there

**Seed the clock before handing it to NTP.** An NTP client that will not step a large offset is the
classic way a camera sits years wrong while cheerfully reporting NTP mode. Every camera more than
five seconds out gets the current UTC written straight onto it in Manual mode first, and is then
switched to NTP - which is exactly what a person does in the camera's own web UI, and is what
closed 3,130 and 7,748 days in one call each.

**The POSIX TZ sign is west-positive**, the opposite of the UTC offset everyone else writes.
Pacific is `PST8PDT`, not `PST-8`. Getting it backwards puts the fleet sixteen hours out rather
than eight, and the strings differ by one character - so the self-test pins it, along with the zone
comparison, at **114 checks**. `PosixTimeZone` derives the string from this host's own zone, so the
site's zone is whatever the NVR is set to and nobody types anything.

Incidental, and consistent with everything else known about that unit: **cam-45 drops roughly one
device-service call in three.** One retry on a dropped connection turns "unfixable" into "needs
asking twice". It is the same camera that accepts encoder settings and never applies them, and that
the trigger audit caught advertising motion it never reports.

#### What still needs doing

- **cam-30 reverts its NTP server to `time.google.com`** between runs, so every run writes
  192.168.20.19 back onto it and reports one update. Its clock stays right, because that public
  server works - but the point of pointing cameras at the NVR was to stop depending on egress from
  an isolated VLAN, so the write is worth continuing to make. One SOAP call a run is the cost of
  meaning it.
- **The hand-set cameras drift.** `.21 .22 .45` and the four Reolinks are on Manual clocks now.
  Re-running `config time all --apply` re-seeds anything more than five seconds out, so this wants
  a scheduled task rather than a memory - and one that runs the built executable with
  `OPENTRUEVIEW_CONFIG` pinned, not `dotnet run`. See "Paths".
- **On-screen time is an hour behind** on everything using the zone rules, until DST ends in
  November. Cosmetic against UTC, and in the camera's own firmware. **Measured across the fleet
  2026-08-21: twelve of fourteen, with `cam-17` and `cam-31` the exceptions** - and the readout on
  the review page and the clip player now says so against the footage itself. See "Camera time on
  the footage". The `cam-27` reads-+6h note that stood here is retired: it now reads −1.0 h like
  the rest.
- **`config check` and `/health.html` now carry a clock row**, because a camera years out streams
  perfectly, records perfectly and passes every other check on the page. It is a warning and not a
  failure, since nothing OpenTrueView writes is wrong because of it.

## Next steps

0. ~~Install a .NET SDK.~~ **Done 2026-08-18** — SDK 10.0.400 via winget. Build clean,
   `selftest` passes, `scan 192.168.20` reproduces the 14-camera inventory.
1. ~~Probe a real camera for `GovLength` and smart topics.~~ **Done 2026-08-18** — **all 14
   cameras** probed; see the stream table above. Required three fixes to `OnvifDevice.cs`
   first (Media2 fallback, float frame rates, Reolink's port 8000).
2. ~~Decide the H.265 question.~~ **Resolved 2026-08-18: both codecs are supported.** No
   camera reconfiguration on codec grounds; the work moves into the depacketiser instead.
3. ~~Enable ONVIF on the cameras that 404.~~ **Done/void 2026-08-18** — `.27` genuinely
   needed enabling and was fixed; the other four were Reolinks answering on port 8000 all
   along.
4. ~~Set every camera's GOP to 1x its frame rate.~~ **Done 2026-08-19** via `config tune all
   --gop auto --apply`. 8 of 14 now measure ~1.00s on the wire, one clamped to 1.27s; the four
   Reolinks and `.45` refused it silently and need their own web UI. See the GOP section above.
5. ~~Finish the time fix.~~ **Done 2026-08-20** as `config time`. The host end turned out to have
   been finished already - `w32time` running, the NtpServer provider enabled, an inbound UDP/123
   rule in place and a successful sync - so the whole of what was left was the cameras. Fourteen
   of fourteen are now within six seconds. See "The clocks, fixed".
6. Choose the live-wall/motion profile **per camera** — the usable second/third stream
   differs per unit, and five cameras have nothing better than 352x240.
7. Run `events` while walking in front of `.17` (the only unit advertising person/vehicle)
   and a Dahua (face detection) to see how the labels behave in practice. The four Reolinks
   publish no smart topics at all, so they will need motion from the ONNX tier or from
   pixel-difference on their 640x360 substream.
8. ~~RTSP client + depacketisers.~~ **Done 2026-08-18.** `RtspClient` (interleaved TCP,
   Digest/Basic auth) plus both depacketisers behind `IDepacketiser`, exercised by the new
   `stream` command. Verified against real hardware:
   - `.20` (Reolink, H.264): 51 frames in 15s at 4.0 fps, GOP 1.91-2.09s — matches ONVIF.
   - `.22` (Hikvision, H.265): 151 frames in 25s at 6.1 fps, gap sequence
     `0.17  2.67  2.66  2.62  2.67  2.63  2.63  2.68  2.76  2.64`.
     The steady ~2.65s matches `GovLength 16 / 6 fps` exactly. The short first gap is the
     camera emitting an IDR on PLAY before resuming its schedule — camera behaviour, not a
     depacketiser fault, and worth remembering when the recorder starts measuring GOPs itself.
9. ~~fMP4 segment writer.~~ **Done and fully verified 2026-08-18**, via the new `record`
   command: RTSP -> depacketiser -> `PreRollBuffer` -> fMP4 on disk. FFmpeg 9.0 was installed
   on the NVR host to validate this independently.

   | Check | H.264 (`.32`) | H.265 (`.22`) |
   |---|---|---|
   | ffprobe container | `avc1`, Baseline, 2560x1440, L5.1 | `hvc1`, Main, 3840x2160, L5.1 |
   | duration / rate | 18.23s, 5.87 fps | 19.89s, 6.03 fps |
   | full decode (`-f null -`) | **no errors** | **no errors** |
   | frames written -> decoded | 107 -> **107** | 120 -> **120** |
   | extracted frame | clean, correct colour | clean 4K, correct colour |

   Both also pass an independent box walk (all required boxes present, every length walks to
   EOF, `moof` and `mdat` counts equal), and H.264 played in Chromium with 0 corrupted frames.

   **Truncation resilience confirmed** — the whole reason for choosing fMP4. `h265.mp4` cut to
   55% of its length mid-fragment still yielded **57 of 120 frames**, with errors confined to
   the incomplete trailing fragment. A power cut costs the fragment in flight, not the clip.

   **Chromium could not decode the H.265 file** — `DECODER_ERROR_NOT_SUPPORTED:
   GetVideoDecoderConfigCount failed` — while FFmpeg decoded the same bytes without a single
   error. So this is a missing hardware decoder on the host, not a file defect, and it is a
   live preview of the viewer's problem: 10 of 14 cameras are HEVC. Note too that
   `canPlayType('video/mp4; codecs="hvc1..."')` returned **"probably"** on the very machine
   that then failed to decode, so the viewer's fallback logic must be a real decode attempt
   with an error handler, never a capability query.
10. ~~Session keepalive.~~ **Done and verified 2026-08-18.** All three vendor families
    advertise `timeout=60` and all three list `GET_PARAMETER`, which is what the client now
    uses (falling back to `OPTIONS`), sent every 30s — half the timeout, so one lost keepalive
    does not end the session.

    A/B tested at 140s per run, well past the 60s timeout:

    | Camera | Without keepalive | With keepalive |
    |---|---|---|
    | Dahua `.26` | **DROPPED at ~83s** — "Connection closed by camera", 484 frames | 843 frames, full 140s |
    | Hikvision `.22` | survived, 841 frames | 841 frames, 4 keepalives |
    | Reolink `.32` | survived, 832 frames | — |

    **Only the Dahua family actually enforces the timeout**, but that is 5 of 14 cameras, so
    keepalive is not optional. Hikvision and Reolink appear to treat inbound interleaved media
    as session activity; Dahua does not, and counts only RTSP requests. Worth knowing that a
    short test cannot detect this at all — the failure is invisible below ~80s.

    Two implementation points that matter:
    - Once PLAY has started the socket carries media, so a keepalive must be **written without
      reading its own reply**. The reply arrives interleaved and is drained by the packet
      reader. The same applies to TEARDOWN after streaming.
    - Writes are serialised behind a lock, because the keepalive loop runs on its own task;
      two half-written request lines interleaved on the socket would desynchronise the session
      permanently. Concurrent *reading* is fine — TCP is full duplex.

    Verified non-disruptive: with keepalives every 30s the Hikvision delivered exactly the same
    841 frames as without, and the GOP cadence stayed flat across 52 intervals (2.59-2.76s).
11. ~~Motion-triggered clips.~~ **Done and verified 2026-08-18** — `watch <host>` resolves the
    camera over ONVIF, records its largest profile, and cuts clips on ONVIF motion.
    Verified against `.17`, the one camera with real person classification, on live footage:
    a `<Human>` trigger produced a 4096x1944 HEVC clip that ffmpeg decoded with no errors
    (760 frames written, 760 decoded), containing **7.8s of footage from before the trigger
    fired** — confirmed by extracting a frame from 2s in.

    **The merge window is worth exactly as much as CLAUDE.md claimed.** One person moving
    around for a minute generated **56 events**, which without merging would have been ~18
    unusable clips. It produced **1 clip of 84s**. Closing time was exact: last motion
    16:41:16 + 10s post-roll + 20s merge = closed 16:41:46.

    **`.17`'s ONVIF event service is fragile, and this shapes the design.** It answers
    `ter:BlockedThreadUpperLimit` once a handful of PullPoint subscriptions have accumulated,
    and repeated testing exhausted it to the point of refusing every subscription. Two lessons
    already burned in:
    - Failure in the event pump must be **recoverable**, never fatal. A recorder whose event
      pump dies silently goes on streaming and never records anything again.
    - The retry must **back off on the right signal**. Resetting the backoff when `Subscribe`
      succeeds is useless here, because subscribe succeeds and *pull* is what fails; that
      version re-subscribed 28 times in 3 minutes and caught 9 events, where one subscription
      left alone caught 56. Backoff now resets only after a successful pull.

    **The fragility is specific to `.17`, not general.** The same recorder against Dahua `.26`
    subscribed once, needed **zero restarts**, and turned 18 events into 2 clips — correctly
    merged within each burst and correctly split across the ~30s gap between them, with the
    second clip carrying the full **10.1s pre-roll**. Both clips are 3840x2160 HEVC and
    stream-copy remux cleanly.

    Caveat worth carrying: repeated subscribe/unsubscribe cycles during this testing left
    `.17`'s event service refusing almost every subscription, and it had not recovered after
    several minutes. It most likely needs a power cycle. Treat that camera's ONVIF event stack
    as a known-weak component and avoid rapid re-subscription against it.
12. ~~Configuration, so cameras can be added at install time.~~ **Done 2026-08-19.**
    `opentrueview.json` plus the `config` verbs, DPAPI-encrypted passwords, per-camera profile
    pinning and tuning overrides, retention, and `run` — the supervised multi-camera recorder.
    Verified against four live cameras (`.22 .26 .32 .45`, three vendors, both codecs): all
    four added by IP in one command each, `config check` connected to all four and confirmed
    the SDP codec matched what was stored, and `run` drove three concurrently with correct
    per-camera event subscriptions and keepalives. This is what found the status-topic bug
    above.
13. ~~Clip index + thumbnail at motion peak.~~ **Done 2026-08-19**, but **not with MariaDB** —
    see "The clip archive". The index is a sidecar per clip plus a walk of the day folders, which
    inherits everything the tree already guarantees: deleted with the footage, survives a copy to
    another disk, no service to run, no schema to migrate, no NuGet package, and rebuildable from
    the files themselves. Forty-odd thousand entries at full retention is a listing, not a query
    problem. `ClipIndex.Query` is the seam if a database is ever warranted; nothing above it
    touches the filesystem. Thumbnails are rendered on first view by FFmpeg and cached beside the
    clip, taken at the trigger rather than at the start.
14. ~~Continuous substream recording.~~ **Done and verified 2026-08-19.**
    `ContinuousRecorder` writes fixed-length fMP4 segments off the substream; `run` drives it
    alongside the clip recorder, supervised independently. Two-tier retention with a separate,
    shorter clock for the substream. Verified against live hardware, both codecs:

    | Check | H.264 (`.32` sub) | H.265 (`.22` sub) |
    |---|---|---|
    | ffprobe container | `avc1`, 640x352 | `hvc1`, Main, 640x360 |
    | segment rotation | 3 segments, 1.1m / 1.0m / 0.4m | 3 segments, 1.0m / 1.0m / 0.5m |
    | full decode (`-f null -`) | **no errors** | **no errors** |
    | frames written → decoded | — | 369 → **369** |
    | truncated to 55% | — | **193 of 369 frames recovered** |

    Note the H.264 segment reports 640x**352**, not the 640x360 ONVIF advertises: `SpsReader`
    reads the real encoded height off the bitstream, and 352 is the macroblock-aligned truth.
    Another instance of the standing rule that ONVIF is a hint and the bitstream is ground
    truth.

    Storage measured across four cameras: continuous is **0.9 Mbps ≈ 9.7 GB/day ≈ 0.14 TB at
    14 days**, against a motion-clip ceiling of ~10 Mbps. So the earlier "~30 TB for 45 days of
    everything" figure was the wrong thing to plan against — it priced *continuous main-stream*
    recording, which is not what this does. The real floor is the substream tier, and it is
    about a tenth of the clip ceiling.

    Also fixed as a side effect: the four Reolinks are no longer skipped. They publish no
    ONVIF events, so they get no motion clips, but their substream is now recorded
    continuously — which is the whole point of the safety net.

15. ~~A frame-rate knob.~~ **Done 2026-08-19** as `config tune`, which writes frame rate,
    keyframe interval and bitrate to the camera over ONVIF Media2. `--gop auto` resolves 1×
    frame rate per camera. Dry run by default; reads back after writing because cameras clamp
    silently. The write path is verified against `.45` (wrote GOP 16 → 16, i.e. a deliberate
    no-op round trip, and the readback confirmed) — **so the SOAP path works, but no camera on
    this fleet has actually had its settings changed yet.** Running `config tune all --gop auto
    --apply` is next-step 4 below, and it is a decision to make deliberately, not a default.
16. **Settings UI — started 2026-08-19.** `OpenTrueView.Web` (ASP.NET Core, project-references the
    recorder so there is one implementation of the config, not two). Bound to **loopback** on
    port 5087 deliberately: it edits where footage is written and lists the camera inventory,
    so exposing it to the property network should be a decision with authentication in front of
    it, never a default. Passwords are never sent to the browser — only how they are held.

    **That authentication landed 2026-08-20**, so the sentence above is now a description of a
    choice rather than of the only protection. The binding is still loopback by default, and the
    app refuses to start off loopback until an administrator exists. See "User management".

    ```
    dotnet run --project OpenTrueView.Web      then http://127.0.0.1:5087
    ```

    Done: **storage location** (volume picker, live validation, retention and free-space floor),
    site recording defaults, and per-camera overrides including continuous and segment length.
    `StorageTarget` does the validation and lives in the recorder so `config set` can share it —
    it checks by **actually writing a file**, because share/NTFS/inherited-deny layering means
    inspecting permissions proves nothing, and it reports footage left behind at the old root,
    which retention would otherwise silently stop expiring.

    Still to add: cameras add/remove, password entry, trigger topics and object classes, the
    `config tune` encoder controls, and a health view.

17. **Web viewer — live wall done 2026-08-19, and the MSE half done the same day.** All 14
    cameras on one page, paced per camera, cached and downscaled server-side, click-to-expand
    onto the main stream. See "The live wall" and "Live video, without a relay" above.

    ~~The hybrid: MSE where the substream is H.264, stills elsewhere.~~ **Done.** It landed on
    **six** cameras rather than the four planned, because `.21` and `.24` already had H.264 view
    profiles pinned in the config. Verified at 1.000x wall clock, zero dropped frames, and it
    *reduced* the wall's load on the fleet. It also found the Reolink stale-session bug, which
    was corrupting the recorder's timestamps too.

    ~~What is left is only the HEVC half.~~ **Done the same day, and it was a deletion.** The
    reason recorded here for holding it was wrong: the claim that MSE will not decode HEVC was
    "proven on this very host" — on a **3840x2160** file. Live video only ever uses the substream,
    and all five HEVC substream sizes on this fleet play. `LiveStream` now picks the depacketiser
    from the SDP and refuses nothing on codec grounds, and **the wall is fourteen of fourteen**.
    No relay, no transcode, 9.1% of one core for all of them. See "Live video on every camera",
    including the malformed `hvcC` the codec string exposed in the recorder.

    The general lesson is the one this file already stated and this refusal quietly broke:
    **decide a decode question by attempting it, never by inspecting the codec name.**

    The clip archive browser is done too, at `/clips.html` - see "The clip archive".

    The settings half is under way as `OpenTrueView.Web` (item 16). What the admin UI still has to
    cover, all of which already exists behind the CLI — the ticked rows are done:

    | Page | Backing |
    |---|---|
    | Cameras: **add, remove**, rename, enable/disable, password | done - shares `CameraProvision` with `config add` |
    | Per-camera recording: pre/post/merge, max clip | `RecordingOverrides`, per camera or site |
    | Continuous: on/off, segment length | `Tuning.Continuous`, `SegmentMinutes` |
    | Retention: clip days, continuous days, free floor | `StorageOptions` |
    | **Motion mode + pixel threshold + detection zone** | done - the zone is drawn on the substream as the detector sees it |
    | Camera encoder: fps, GOP, bitrate | **done** - shares `CameraTuner` with `config tune`, verifies on the wire |
    | Health: reachable, codec agrees, GOP on wire | **done** - `/health.html`, shares `CameraHealth` with `config check` |
    | Review: scrub a day, slow motion both ways, frame step | **done** - `/review.html`, shares `ContinuousIndex`/`ClipIndex` with the CLI |
    | Triggers: object classes, topic overrides | **done** - and the page reads the camera's own topic set rather than asking anyone to type one |

    Two things the page must get right, both learned the hard way above: a storage figure
    shown next to the retention controls, because that is the number the admin is actually
    responsible for and it is invisible otherwise; and encoder changes reported from the
    **wire**, never from the ONVIF readback, or the page will confidently show a 1s GOP on a
    camera sending 4s.

18. ~~Finish motion trigger selection.~~ **Done 2026-08-19** as `TriggerAudit`. `auto` can now
    tell a camera that advertises a motion topic from one that actually fires it, because it
    stops asking the camera and measures instead: the pixel detector runs as an observer, and a
    camera that never reports motion the observer plainly saw is called out and overruled. The
    four Reolinks no longer *need* `motionMode pixel` set by hand — the pin is now a way to skip
    the audit, not the only way to get clips. See "Trigger source selection" for the rules, the
    measured cost and the live verification.

    ~~**Still outstanding: the ONNX tier**~~ **Built 2026-08-22 - see "The object tier".** Both
    predictions here were right: `PixelMotionDetector` is the seam it plugs into, and the audit is
    the second seam - `observe` before `gate` is exactly "witness, then decide", with the one
    difference that nothing is ever promoted automatically, because the audit promotes towards
    recording more and a gate fails the other way.

## The soak test

**2026-08-19 16:11 to 2026-08-20 04:11.** The whole fleet, `run --for 43200`: twelve hours, all 14
cameras, both tiers, with a resource sample every minute. Until this, the longest run this project
had ever done was **150 seconds**, and everything designed for the long run — the keepalive, the
retention loop, the supervisor's backoff, the trigger audit's grace and quiet window, the midnight
rollover — had never had one.

**It ran the full twelve hours and shut down cleanly**, closing every open clip and flushing every
open segment on the way out. Final tally: **1,523 clips and 2,004 segments, 88.6 GB, 3,563 files.**

| | Start | End |
|---|---|---|
| Working set | 535 MB | **395 MB** |
| Handles | 722 | **611** |
| Threads | 56 | **36** |
| TCP connections | 37 | **37** |

Over **711 samples**: memory 60-680 MB about a mean of 419, handles never above the opening 722,
connections never above 37. **Nothing leaked** — not memory, not handles, not threads, and not
RTSP sessions, which is the one a camera would have punished us for.

**Every camera wrote 143 or 144 segments.** Twelve hours at five minutes is 144. Across fourteen
cameras and 2,004 rotations there is no drift.

**And in twelve hours the log contains 45 error lines, all of them inside the first second** — the
startup decode noise described below, fixed the same night. After 16:11:54 there is not one error,
warning, restart or dropped stream in the entire run.

*The findings below are timestamped, because when each one appeared is part of what it means.*

### One Reolink pushed 15.7 million packets that were not ours

`cam-32` opened its clip-tier RTSP session at 16:11:47 and held it for the full twelve hours
without a single reconnect. Over that session the camera delivered **15,708,158 RTP packets from
other synchronisation sources** — about 364 a second, perhaps 4 Mbps of it — every one of them
identified and dropped by the SSRC lock, while the camera's real stream recorded 143 segments and
three clips without a flaw.

This is the strongest possible vindication of a fix made hours earlier the same day, and it
corrects the shape of the problem as this file described it. The stale-session replay was written
up as something that happens **on reconnect**, to be absorbed as a transient. It is not: on this
camera it is a **continuous flood for as long as the session is open**, and it was there for every
one of the twelve hours. Without the SSRC lock those packets go into the depacketiser and land in
the file as hours of timestamp drift, and the recorder that would have been worst affected is the
one that ran perfectly all night.

**What it found in the first seventeen minutes:**

- **`.45`'s motion detection is advertisement without substance, and nothing knew.** The trigger
  audit condemned it at 16:27: *"motion was seen on 3 separate occasions and this camera reported
  none of it"*, promoted the pixel observer to a real trigger, and named the fix. **This is the
  audit doing the exact job it was built for, on a camera nobody suspected** — and it is the fifth
  camera on this fleet whose ONVIF motion is decorative. It fits what was already known about that
  unit: `.45` is also the camera that accepts encoder settings over ONVIF and never applies them.
  Pinned with `config set cam-45 motionMode pixel` after the finding.
- **Segment rotation is exact.** 42 segments in the first 17 minutes: 3 from every one of the 14
  cameras, on the 5-minute schedule, with no camera missing or doubling.
- **`.17`'s event backoff is bounded at 60 s.** It re-subscribes, is refused with
  `ter:BlockedThreadUpperLimit`, waits, repeats — around 700 futile attempts over a night, none of
  which disturbs anything else, and it never recovers on its own. That camera needs a power cycle;
  the recorder's job is only to not make it worse, and it does not.
- **Memory fell rather than grew**: 535 MB at T+1min to 380 MB at T+16, as the audit stood down
  the pixel observers on cameras whose own detectors had proved themselves. CPU 68% of one core to
  23% for the same reason. Handles (≈615), threads (38) and TCP connections (37) flat.
- **A one-second burst of decode noise at startup**, 277 messages across 4 of 14 cameras:
  `non-existing PPS 0 referenced`, `PPS id out of range: 0`. The pixel observer was feeding FFmpeg
  the moment frames arrived rather than waiting for the first keyframe, so the decoder saw a
  mid-GOP fragment referencing parameter sets it had never been given. Harmless — the differencer
  has a warmup anyway — but it is noise at exactly the moment an operator is watching the log to
  see whether the thing started properly. **Fixed the same night**: `PixelMotionDetector.Push`
  drops everything before the first keyframe. Re-run against the same four cameras, **274 messages
  became 0** and all four detectors still started.

**Write rate:** 2.7 GB in the first 17 minutes, i.e. **~8.8 GB/hour**, against a continuous-tier
floor of 3.1 Mbps (~1.4 GB/hour). The difference is motion clips off the main streams in daylight;
the overnight rate is one of the things this run exists to measure.

### The audit condemned two cameras that were not guilty

The closing summary contradicted the run's own log, and that is how this was found. `.21` and
`.22` were condemned in the first half-hour — *"motion was seen on N separate occasions and this
camera reported none of it"* — and the final summary reported both as **"its own detector fired
5x / 48x — working"**, with no mention that they had been condemned or that pixel detection had
been cutting their clips all night.

The timeline is the finding:

| Camera | Condemned | Its detector first fired | Fired over the run |
|---|---|---|---|
| `.22` | 16:32:45 | **16:35:25** — 2m40s later | 48 times |
| `.21` | 16:21:45 | **16:35:36** — 14m later | 5 times |

Neither detector is decorative. **They report sparsely** — five times in twelve hours, on `.21` —
and a sparse detector is indistinguishable from a dead one inside any ten-minute window where the
observer sees three bursts. The ten-minute grace was calibrated on a fleet where a working detector
fires promptly, and this fleet has two that do not.

Three changes, all of them about not overstating what was measured:

1. **The grace is 30 minutes, not 10.** The cost is bounded and small — the observer witnesses
   throughout, so all that is deferred is cutting clips on a camera that may be broken. The cost of
   the old value was telling an operator to permanently pin a camera whose detector works.
2. **A verdict can be withdrawn.** `OnvifLate`: when a condemned camera's detector fires after all,
   the audit says so once, and **withdraws the advice to pin**. Pixel detection stays on for the
   rest of the run, because recording more than expected is the safe failure — but nobody should
   be told to disable a detector that plainly works.
3. **The summary reports the recant first**, because "working" is true of a recanted camera and
   hides both the earlier verdict and the hours of pixel-cut clips that followed it.

The general lesson is the sharper version of the one from the morning: an instrument that samples
for ten minutes cannot distinguish *rare* from *never*, and if it reports "never" it will be
believed. `.17` and `.45` remain condemned on the same evidence, and after twelve hours that
verdict is worth much more: **139 and 194 occasions of motion, none of them reported.**

### At one hour: only 6 of 14 cameras have a working motion detector

The audit had settled ten of the twelve cameras it was watching, and the fleet it describes is not
the fleet anyone thought was there:

| Verdict | Cameras | |
|---|---|---|
| Its own detector fired — real | `.23 .24 .26 .27 .29 .30` (6) | all Dahua-family or Hikvision-family |
| Motion seen, camera reported none | `.17 .21 .22 .45` (4) | observer promoted to a trigger |
| Not audited, pinned to pixel already | `.20 .25 .31 .32` (4) | the Reolinks |

So **eight of fourteen cameras cannot be relied on to report their own motion**, against the four
that were known about this morning. That is the single most valuable thing this run has produced,
and no amount of desk reasoning would have got there: `.21` and `.22` subscribed cleanly, answered
polls all hour, and simply never mentioned any of the motion the observer plainly saw.

It also strengthens the case for the ONNX tier considerably. A person/vehicle gate built on
camera-side classification would now be resting on six cameras, one of which is the only unit that
classifies anything at all.

**Steady state over the hour, all fourteen cameras recording both tiers:**

| | T+1min | T+62min |
|---|---|---|
| Working set | 535 MB | **408 MB** |
| Handles | 722 | **589** |
| Threads | 56 | **32** |
| TCP connections | 37 | **37** |
| CPU | 68% of a core | **22%** |

Nothing grows. Memory, handles and threads all *fell* as the audit stood down observers on the
cameras that proved themselves, and the connection count has not moved at all — which is the
number that would betray a session leak. Segment rotation stayed exact: **168 segments, twelve
from every one of the fourteen cameras**, no gaps and no doubles.

### The audit was accusing the wrong component, and the soak proved it

`.17` was condemned in exactly the same words as `.21` and `.22` — *"this camera reported none of
it, so its event service is advertisement without substance"* — and for `.17` that is **not what
happened**. Its event service answers `ter:BlockedThreadUpperLimit` and had, at that point, failed
**69 consecutive subscribe-then-poll cycles**. It never reported motion because it was never in a
position to report anything.

The verdicts are indistinguishable from the outside and their remedies are nearly opposite:

- **`.21`, `.22`, `.45`** — subscribed, answered polls, reported nothing. Pin `motionMode pixel`;
  the detector is decorative.
- **`.17`** — never answered a poll at all. **Pinning pixel mode here would be the wrong move**:
  it would permanently mask a detector that may be perfectly good, on the strength of one night
  when the camera was out of threads. That camera wants a power cycle.

Fixed the same evening. `TriggerAudit` now takes a `RecordEventServiceAnswered` signal, raised by
the event pump on a **completed poll** — deliberately not on a successful subscribe, because on
`.17` the subscribe is exactly the part that works. A fourth verdict, `OnvifUnreachable`, promotes
the observer just the same (recording nothing is still the worse failure) but says so differently
and withholds the advice to pin. Both paths are pinned by the self-test, which is now **69
checks**.

Worth naming the general shape, because it will recur: **an instrument that can only see one
symptom will report one cause.** The audit measured "did this camera report motion" and had no way
to ask "was it able to". Every future check of this kind needs the same second question.

*The running soak is still on the old binary — rebuilding would have needed the recorder stopped —
so its remaining verdicts and its closing summary will use the old wording.*

### The recorder was locking every file it was writing

The worst finding of the run, and one that only a long recording could produce. Pulling a
thumbnail for a clip that had been open six minutes came back **503**, and the reason was not the
archive:

```
ffmpeg -ss 1 -i 192_168_20_45-20260819-181414.mp4   ->  Permission denied
cp    192_168_20_45-20260819-181414.mp4 /tmp        ->  Device or resource busy
```

`File.Create` opens with `FileShare.None`, and all three writers used it. So **while a file was
being recorded, nothing else on the machine could read it** — not FFmpeg, not a copy, not the
viewer. A clip stays open for up to `maxClipMinutes` (10), and a continuous segment for 5, which
means **the most recent five minutes of every camera's footage was permanently unreadable**. An
NVR whose one unanswerable question is *"show me what just happened"* has the priority exactly
backwards.

It also quietly threw away the reason fMP4 was chosen in the first place. This file has said since
the writer was built that fragmented MP4 "stays playable when truncated" and that a power cut costs
only the fragment in flight — all true of the *bytes*, and all unavailable behind an exclusive
lock. The format was doing its job and the file handle was hiding it.

Fixed with `Fmp4Writer.CreateOutput`, one place, `FileShare.Read`, used by the clip recorder, the
continuous recorder and the `record` command. Readers see whole fragments because every fragment is
flushed as it is written; a reader arriving mid-fragment gets the file up to the last complete one,
which is the truncation case the format already survives.

**Verified against a camera writing live**, with the recorder still holding the file open:

| | Before | After |
|---|---|---|
| `ffmpeg -ss 3 -i <open segment>` | Permission denied | **a clean 22 KB frame of the scene** |
| `cp <open segment>` | Device or resource busy | **541,103 bytes copied** |
| `ffprobe` | Permission denied | **h264 640x352** |

Two things follow that are worth carrying:

- **The archive now says which clips are being recorded.** A clip in progress has no sidecar and
  a length of zero, because the sidecar is written when it closes — which made it identical in
  the listing to a clip whose recorder died. `ClipEntry.Recording` separates them from the
  filesystem alone: **no sidecar plus a write in the last 30 seconds**. The card says
  `● recording now` instead of `no index entry`, and since clips merge for as long as motion
  continues — up to ten minutes — that is the state an incident unfolding *right now* is in.
  Verified live during the soak: two of two hundred cards, exactly the two clips open at that
  moment.
- **Fixing the lock created a second bug immediately.** Thumbnails are rendered once and cached
  beside the clip forever, so an in-progress clip — which previously failed to render at all —
  would have had a permanent thumbnail taken from a second in, rather than from a trigger
  position that is not known until the clip closes. A cached picture of the wrong moment is worse
  than no picture, because nothing ever re-renders it. In-progress clips are therefore rendered
  every time and never cached, with a 10-second cache header instead of a day.
- **Test what a second process sees, not just what the writer did.** Everything about this
  recorder was verified by writing files and then reading them afterwards, and the one thing that
  never happened in 150-second runs was reading one *during*.

### The number the whole design turns on: 30-day clip retention does not fit

Measured over the first 5.3 hours, and this is the finding that matters most to the site:

| | Measured |
|---|---|
| Written | **8.1 GB/hour = 194 GB/day** |
| of which continuous | 33 GB/day (the 3.1 Mbps floor, exactly as planned) |
| of which **motion clips** | **161 GB/day** |
| Clips | 664, **mean 148 s, median 75 s**, 60.5 MB each |
| Clips hitting the 10-minute cap | **52** |
| Clips under a minute | **0** |
| Main-stream footage recorded | **27.4 hours out of 74 camera-hours — 37% of all camera-time** |

At that rate the configured policy — clips 30 days, continuous 14 — wants **5.3 TB**. `V:` has
**1.7 TB free**. The site fills in about nine days and then retention starts deleting under space
pressure, which sacrifices the continuous safety net first and still does not close a gap that
size.

**Three things are worth separating here, because only one of them is a fault.**

1. **The disk is not small; it is occupied.** `V:` is 3.7 TB and Blue Iris's archive holds about
   2 TB of it. Retiring the incumbent roughly doubles the headroom, which at this rate is the
   difference between 7 days of clips and about 20.
2. **The clip tier is behaving like continuous main-stream recording**, which is precisely what
   the two-tier design exists to avoid. The cause is arithmetic, not detection: post-roll 30 s
   plus a 20 s merge window, on top of a 10 s pre-roll, means **no clip can ever be shorter than 60
   seconds** - which is exactly why none of the 1,523 came in under a minute. Motion
   recurring inside that window extends the same file. The median clip is 75 s and the mean is
   148 s, so most clips are one brief event plus a minute of aftermath, and 52 of them ran into
   the ten-minute cap. Halving post-roll would take a large bite out of 161 GB/day without
   changing what gets caught.
3. **The detectors are not misfiring.** See the dusk finding below - the two independent detectors
   agreed closely all evening, which is evidence about the scenes rather than about the
   instruments.

None of these is OpenTrueView's decision to make. Retention is a policy the site owns, and this file
has said from the start that holding more than the written policy is a discovery problem. What the
soak changes is that the choice can now be made against a **measured** 194 GB/day instead of
against a ceiling nobody expected to reach.

### Midnight, which had never happened before

At 8h18 the run crossed midnight — **the first time any OpenTrueView process has**, since the longest
previous run was 150 seconds. It is the one moment that tests a decision `RunCommand` has carried
since it was written: *directories resolve per clip and per segment, not per run*, because a
recorder up for a month would otherwise file everything under the day it started and
retention-by-directory would have nothing to work with.

It behaved:

- All fourteen cameras opened `2026-08-20` folders. First clip of the new day at **00:00:21**.
- The segment that **straddles** midnight stays in the old day, filed by the moment it began:
  `cont-20260819-235709.mp4` ends at 00:02:13 and the next one opens as `cont-20260820-000213.mp4`.
  That is the right call for a tier retention deletes by whole directory — a file cannot be half
  expired.
- Both days appear in the review page's day list and the archive lists them separately, so nothing
  above the tree needed to know a day had turned over.

### So the storage figures are now measured, not only predicted

Both `config check` and the settings page have always shown two numbers: the continuous floor
(right) and a clip ceiling assuming every camera triggers without pause (a number no site reaches).
**A floor everyone exceeds and a ceiling nobody reaches do not bracket anything** — the useful fact
was in neither. `StorageUsage` now walks the footage tree, the same authority retention and the
archive already use, and both surfaces report what it actually cost. Same code, one implementation,
exactly as `CameraHealth` is shared:

```
  clips        up to 73.5 Mbps -> ~23.83 TB at 30 days   (only if every camera triggered constantly)
  .            the continuous tier fits; the clip ceiling on top of it does not. Usually fine -

  measured     210.0 GB/day over 7.5h of recording (190.7 clips + 19.3 continuous)
               65.3 GB on disk now -> ~5.99 TB held at the current policy
  !            at this rate the policy does not fit: the disk fills in about 8.7 days and
               retention starts deleting early. Lower storage.retentionDays, cut post-roll, or add space.
```

**The rate is per 24 hours of *recording*, and getting that wrong is how the feature would have
lied.** The first version divided today's footage by the hours since midnight, which assumes the
recorder started at midnight. This soak started at 16:11, so it reported **66 GB/day for a fleet
writing 210** — an understatement of three times, on the single number an admin uses to size a
disk. The continuous tier is the honest clock: it writes fixed-length segments whenever the
recorder is up and stops when it is not, so **segments ÷ cameras × segment length is recording
time**, and it costs nothing to read. Verified against this run: 7.4 h derived, 7.35 h actual.

Incidental, and it explains part of the gap between the two sets of figures: the predicted
continuous floor of 3.1 Mbps (33 GB/day) is **1.7× the measured 19.3 GB/day**. The estimate falls
back to a pixel-rate rule of thumb where a camera does not report its bitrate, and VBR encoders
undershoot their cap badly on a static night scene. The floor was never wrong in the direction that
matters, but it is not tight.

### Post-roll cut to 10s, 2026-08-20

`config set defaults.postroll 10`, site-wide, no per-camera override shadowing it. The soak's own
arithmetic is the argument: post-roll 30 plus a 20s merge window meant **no clip could be shorter
than 60 seconds** - pre-roll 10 + post-roll 30 + merge 20 - and none of the 1,523 clips was. A
single second of motion cost a full minute of 4K. The new floor is 40 s.

At the measured 0.41 MB per second of main-stream footage, twenty seconds less tail on each of
1,523 clips is **12.1 GB over the twelve hours — about 24 GB/day, roughly 14%** of the clip tier.

Two things that estimate does not capture, and the reason the real figure has to be measured rather
than predicted:

- **It should be a little better than 14%**, because a shorter tail also un-merges: motion
  recurring 35 seconds later now starts a new clip instead of extending the old one across the gap.
- **And a little worse**, because each of those new clips carries its own 10s pre-roll, so a split
  duplicates footage the merged version had once.

The `measured` panel added the same night is exactly the instrument for settling it: run another
night and compare GB/day. **What it costs** is twenty seconds of "what happened next" — someone
leaving frame, a car pulling away. Pre-roll is untouched at 10s, so nothing is lost from *before*
a trigger, which is the half that cannot be reconstructed.

The 52 clips that ran into the ten-minute cap will barely change: continuous motion still merges
regardless of the tail.

**And the setting now explains itself.** Post-roll was already tweakable in three places — the
*Site defaults* panel, a per-camera override on every camera, and `config set defaults.postroll` —
so nothing was missing except the one thing that mattered: **none of them said what the number
does.** The three fields add up to a floor under every clip, and it took a twelve-hour soak to
notice that the floor was a full minute of 4K for a one-second event. A setting whose consequence
needs a soak to discover is a setting nobody will tune.

So the panel now computes it live, as it is typed, and prices it against what this fleet actually
writes:

```
Shortest possible clip: 40s — pre-roll 10 + post-roll 10 + merge 20. A single second of
motion records that much. At what this fleet writes, each clip's floor is roughly 16 MB
of main stream before anything interesting is in it.
```

Typing 30 back into post-roll reads `60s … roughly 25 MB`, which is the configuration this site
ran all night, stated in the units of the decision. Worth generalising: **a number in a settings
form is not a setting until the form says what it costs.**

### Dusk doubles the clip rate across the whole fleet

Between about 19:40 and 21:00 the fleet produced roughly twice its usual clips — 180 in the 20:00
hour against 84-118 in every other — and **10 to 12 of the 14 cameras were firing simultaneously**
in every ten-minute bucket. Thumbnails from that window show empty scenes: an empty parking deck,
an empty entrance.

The interesting part is *which* detector fired:

| Hour | Total clips | Pixel detector | Camera's own detector |
|---|---|---|---|
| 18:00 | 89 | 41 | 48 |
| 19:00 | 88 | 51 | 37 |
| **20:00 (dusk)** | **180** | **96** | **84** |
| 21:00 | 90 | 37 | 46 |

**Both roughly doubled.** So this is not a threshold that wants raising - our detector and the
cameras' own detectors, which are entirely independent instruments, agree closely hour by hour and
agree about dusk too. What changed is the light: the IR cut filter switching, and an hour of
falling light before it. `FrameDifferencer` already suppresses whole-frame changes above 70%, which
catches the instant of the switch and not the slow ramp around it.

That agreement is also the best evidence yet that **pixel detection is a fair substitute** for the
eight cameras that cannot report their own motion: across five hours it tracked the working
detectors within about 20%.

Worth knowing before choosing a remedy: a dusk suppression window would silence every camera at
exactly the hour a property is least occupied and least well lit, which is not obviously the right
trade for a security system. The cheaper lever is the post-roll arithmetic above.

### What the fleet is actually recording at night, camera by camera

The overnight rate did **not** fall — 10.9 GB/hour at 22:00, higher than the daytime 8.1 — so the
night footage is worth understanding rather than assuming. `motion --file`, built months ago for
exactly this question, scores a recorded clip and says whether *our* detector would have fired on
it. Pointed at the night's own clips it separates the causes cleanly, and they are per camera:

**`.23` — a light on a timer, and it is provably that.** Twenty-three clips an hour, arriving with
uncanny regularity: 231, 231, 233, 213, 245, 232, 210, 234 seconds apart. Every clip peaks at
**6.4-7.6%** of the frame changing, a huge signal, lasting one or two frames. Measuring the mean
luminance three seconds either side of the trigger, on six consecutive clips:

```
220928  before 57 -> after 50      221651  before 57 -> after 50
221321  before 57 -> after 50      222042  before 57 -> after 50
222433  before 57 -> after 50      222824  before 57 -> after 50
```

Identical every time. The scene dims by about 13% and, between clips, returns to 57 without ever
triggering — so the lights **fade up slowly and cut off sharply**, and only the sharp edge is a
detection. That is a parking-deck light on an occupancy or timer control, and it costs about
28 minutes of 4K footage an hour, all night, on one camera.

**`.26` — the camera's own detector is far more sensitive than ours.** The highest clip count on
the fleet (35 an hour), and `motion --file` on its footage reports `score range 0.00% to 0.25%,
would trigger 0 frames`. Its luminance does not move either (118 → 116). So it is firing on
something our detector cannot see at all: most likely sensor noise at night gain, or slight
movement in the palms that frame that entrance. Nothing in OpenTrueView is doing this - it is
camera-side sensitivity, and it is adjustable in that camera's web UI.

**`.20`, `.21`, `.22` — marginal pixel triggers.** Peaks around **0.41%**, one frame, against a
0.25% threshold. These are the ones a per-camera threshold would clean up cheaply, and the only
group where our own tuning is the answer.

So the storage bill is not one problem. Roughly: one camera watching a light switch, one camera
whose own detector is over-sensitive, three cameras a threshold nudge would quieten - and the rest
recording things that are genuinely there. **None of it is fixed by lowering the recorder's
retention**, which is why the diagnosis was worth an hour.

One idea this raises, deliberately **not** implemented tonight: `FrameDifferencer` suppresses
whole-frame changes above 70%, which catches an IR cut filter switching but not a *partial*-frame
lighting change like `.23`'s. A test for "the brightness of a region moved without its edges
moving" would catch both. It needs care — a person in a white shirt walking into frame also
changes brightness over a region — so it wants designing against these clips rather than guessing,
and the clips are now on disk to design against.

## Retention, finally exercised

Built 2026-08-20, and it closes the last major path in this project with no evidence behind it.
Retention had run **hundreds of times against the live fleet and correctly found nothing to do
every single time**, because the oldest footage on disk is a day old against a thirty-day policy.
"It has never thrown" is not the same as "it works", and it is destructive in both directions: a
sweep that deletes a day early destroys evidence, and one that deletes nothing fills the volume
and stops the recorder.

```
retention --drill [days] [--disk gb]
```

`RetentionDrill` builds a tree of backdated day folders shaped like the real fleet - four clips
with a sidecar and a thumbnail beside each, a `continuous` subfolder of segments, one folder per
camera per day - and runs the **real** `Retention.Sweep` across it once per simulated day,
advancing the clock. Forty-five days of operation in about a second.

**Footage is written at one byte per megabyte.** Proving that a 5.4 TB policy does not fit a
1.7 TB volume by writing 5.4 TB of zeroes is a test nobody runs twice, and the sweep does not care
how big a file is: it compares folder sizes to each other and to a floor. Both sides of every
comparison are scaled alike, so the ordering and the arithmetic are the ones the real fleet would
produce. The free-space probe scales back up before answering, so the floor the sweep reads out of
the config is the site's genuine `minFreeGb` in real gigabytes and not a model of one.

**The first run of the drill was wrong by four times, and the reason is worth keeping.** Clip
files were scaled and their sidecars and thumbnails were not, so 9 KB of thumbnail became 9 GB of
model footage and the fleet appeared to write 706 GB/day instead of 180. It filled the volume on
day three and looked entirely plausible doing it. **In a scaled model, everything scales or the
model is about the thing you forgot.** The fix is also the honest answer: at one byte per
megabyte a thumbnail rounds to nothing, which is exactly what the soak measured - 54 KB of
thumbnails against 88.6 GB of footage.

### What it took to make retention testable at all

`Retention.Sweep` now takes a `SweepEnvironment` - a clock and a free-space probe - defaulting to
the real ones. Age expiry was always testable by backdating a folder name. **The space pass was
not, and it is the half that deletes footage which has not expired.** It only runs on a volume
that is genuinely nearly full, so short of filling a real disk there was no way to watch any of
its four judgements happen. All four are now pinned by the self-test, which was 95 checks when it was
written and is 100 now:

| Judgement | Why it is the one that matters |
|---|---|
| The substream tier goes before any evidence | A day when nothing happened is worth less than the clips that recorded one |
| Oldest first | The least-bad thing to lose |
| **Today is never a candidate** | Deleting what is being written turns a full disk into a lost incident |
| It stops the moment the floor is met | A sweep that keeps tidying past the point of need is deleting evidence for nothing |

**A real bug fell out of making it drivable: a dry run under space pressure named one folder and
stopped.** The loop broke after the first victim because nothing had actually been freed, so the
condition could never change - correct as far as termination goes, and it meant `retention`
answered *"what would this cost me"* with the first folder and none of the rest. **A destructive
plan that understates itself is the wrong way round.** The dry run now carries its own running
total of what it has decided to delete, and reports the whole plan.

That total goes *through* the free-space probe rather than being added to its answer afterwards,
which is not fussiness: a probe that models a volume rather than reading one measures footage in
its own units, and a notional figure added on the far side of that conversion is a unit mismatch
nothing would ever report. It was wrong that way for one build and every check still passed.

### What the drill says about this site, and it is worse than the estimate

Run against the real config - 14 cameras, the soak's measured 180 GB/day, `V:` with 1,668 GB free:

```
  date        held        clips  cont  oldest  removed      free
  2026-07-15   1623.5 GB      9     9      8d        0     45 GB
  2026-07-16   1648.3 GB     10     2      9d      113     20 GB
              ! 113 further folder(s) removed to stay above the 20 GB free-space floor
  2026-07-17   1641.9 GB     11     1     10d       40     27 GB
  ...          unchanged for the remaining 34 days
```

**The volume fills on day nine and the space pass runs every day for ever after.** That figure was
predicted independently in these notes from the soak's arithmetic - "full in about nine days" -
and the drill reaches it by actually deleting folders, which is as close to corroboration as this
project gets.

**The policy in force becomes 11 days of clips and 1 day of continuous, against the 30 and 14
written down.** Two things follow that the estimate never showed:

- **The safety net is not degraded, it is gone.** The space pass sheds continuous footage first
  regardless of age - correct, and by design - but under sustained pressure that means the tier
  collapses to today and stays there. Fourteen days of substream retention becomes one. It is
  worth deciding on purpose rather than discovering.
- **Retiring Blue Iris is not enough.** Re-run against the whole 3.6 TB volume and it still fills,
  on day 21, settling at 23 days of clips and the same single day of continuous.

So the drill closes with what *would* fit at the measured rate: **8 days of clips today, 20 after
Blue Iris retires**, alongside the configured 14 of continuous, with nothing deleted early. That
is the decision next-step 1 has been waiting on, now stated in days rather than in terabytes.

### Every number in this section is superseded, and both halves of why are worth reading

**Corrected 2026-08-23.** The run above is a fair account of a fleet that keeps its substream, and
this site stopped on 2026-08-21 - so it is history rather than the current answer, in two separate
ways that pull in opposite directions:

- **The rate was the soak's**, 180 GB/day, and this site writes about 96 per 24h of recording. So
  it filled the volume nearly twice as fast as it should have.
- **The drill wrote a substream tier regardless of the config**, which handed the space pass
  something expendable to shed and produced the "1 day of continuous" line above. This fleet has
  none, so the sweep goes straight for the clips.

Re-run against the real fleet the answer is **day 15 and 15 days of clips**, with **14 days
fitting** where this section says 8 - the old `fits` line was also reserving ~270 GB for a tier
nothing writes. See "And the same trap was in the retention drill, one layer along" at the top.

**What still stands is everything about the sweep itself**: the fencepost below, the four
judgements of the space pass, the dry run that understated itself, and the scaling argument. Those
are properties of `Retention`, and only the fleet underneath them changed.

**And the fencepost is deliberate.** A thirty-day policy holds **31 dated folders**, because a
folder dated exactly thirty days ago contains footage between 30 and 31 days old; expiring it that
morning would bin evidence a few hours early. Retention errs by under a day in the direction that
can be undone.

## Legal hold

Built 2026-08-20, the first item off the backlog. Footage retention must not delete, whatever the
policy says and however full the disk gets.

```
hold <clip-id> [reason]        protect a clip or a segment from retention
hold --release <clip-id>       let it expire normally again
hold --list                    everything currently protected
```

and a **Hold for evidence** button on the clip player, with a `held` badge on the card. Both read
and write the same thing, because the thing is a file.

**The hold is a `<file>.hold` marker beside the footage**, not a flag in a database, and it
inherits everything that decision already bought the archive: it is deleted when the footage is
deliberately deleted, it survives a copy to another disk, it needs no service running, and it is
visible to anyone who opens the folder. It carries who placed it, when, and why - a note for
whoever finds it in a year rather than a field anything parses.

**Held footage does not move, and that was the design decision.** The tempting implementation is
to shift a held clip into a separate folder, because retention deletes **whole directories** and
one held file inside a day folder ends that property - and that property is what the entire storage
design rests on ("expiry is a directory listing, not a walk of every file's timestamp across
several terabytes"). It was rejected anyway: **an evidence file that changes path because somebody
flagged it invalidates every reference already made to it** - an export, a case note, a URL in an
email. So `Retention` takes a slower per-file path for the few day folders that contain a hold, and
keeps the directory-delete fast path for every other day of the year.

**A hold has to beat the space pass, not just the calendar**, and on this site that is the whole
point. Age expiry is the easy half. `retention --drill` says this volume fills on day 15 and
everything after that is deleted *early* by the space pass - so a hold that only survived the age
sweep would protect precisely nothing here. Both halves are pinned by the self-test, now **129
checks**, along with the three things that are easy to get wrong:

- **The companions go with it.** A held clip's sidecar and thumbnail are protected too, because a
  clip whose index entry was swept away is an evidence file nobody can find. Anything whose path
  starts with the protected one stays, which carries them without needing to know their names.
- **Everything else in that day still expires.** A hold protects footage, not a whole day of the
  archive.
- **A folder that frees nothing must not count as progress.** The space pass loop deletes until it
  is above the floor; a held folder that yields no bytes has to be dropped from the candidate list
  rather than counted, or the sweep would believe it was getting somewhere and stop looking for a
  folder that would actually help. When only held footage is left it says so plainly: *"nothing
  left to delete that is not on legal hold - the hold is doing its job, and this volume is not big
  enough to honour it."*

**Every ambiguous case resolves towards keeping the footage**, because that is the only failure
mode that matters. Re-holding something already held leaves the original note alone - the first
answer to "how long has this been protected" is the one that counts. A marker that will not parse
still means do not delete, and reports itself as `(unreadable note)` rather than being ignored.

**The substream tier can be held too.** It is the expendable tier by design and the first thing the
space pass takes, which makes it the easiest place to lose something - and it is exactly where an
incident lives when no detector fired on it. That is what the safety net is for.

Verified end to end against the live archive: a clip on `V:` held from the command line showed
`held` on its card and *Release hold* on its player without a reload, released from the browser and
the marker vanished from disk, re-placed from the CLI and the page agreed again. One store, two
front ends, no synchronisation - which is the same reason the archive is the footage tree.

~~**What it does not do yet:** nothing stops a hold being placed or released by anyone who can
reach the page.~~ **Closed 2026-08-20.** Placing or releasing a hold is now an **operator's** job,
and the hold records which account did it. `Hold.By` was written as "a note to a future reader,
not a login" because when it was built there were no logins; there are now, and this is the whole
point of having them - a year from now the question about protected evidence is who decided to
protect it, and the answer should not be whatever somebody typed.

**And a release now leaves a trace too**, which the marker by itself could not: deleting it takes
the note with it, so the only record of a hold having existed at all was its absence. `Holds.Read`
is called before `Holds.Release` on both surfaces and what the release undid goes into the event
log. See "The event log".

## Export

Built 2026-08-20, the top Medium item off the backlog, and the other half of the legal hold: the
hold is what stops the original expiring, the export is what actually gets handed to an insurer, a
lawyer or the police.

```
export <clip-id> [out.mp4]                    hand over one whole clip or segment
export <camera> <from> <to> [out.mp4]         a window: "2026-08-20 14:20:00" "+20m"
                                              [--continuous] [--h264] [--allow-gaps] [--write]
                                              [--by <name>] [--reason <text>]
```

and an **Export…** button on the clip player, plus an export of a window around the playhead on
the review page. Both are **operator** work: a viewer can already watch all of this, so the line is
not about who may see the footage - it is that an export is the artefact that leaves the building.
Shared implementation in `Export.cs`, the sixth thing extracted that way, for the usual reason.

**A dry run by default**, like `retention` and `config tune`. What it prints before writing
anything is the point of the whole feature.

### The gap is the feature

Concatenation splices whatever it is given into one continuous-looking stream. Six minutes a
camera was down becomes an **invisible cut** that whoever ends up watching reads as six minutes in
which nothing happened - and they will not have this system in front of them to ask. The review
page already refuses to smooth that over; an exported file has far less excuse, because it travels.

So the gaps are computed before anything is written, and **the export refuses unless they are
acknowledged**:

```
$ export cam-23 "2026-08-20 03:36:00" "+40m" --write

  ! 10 gap(s): 572.9s of 2400s requested is actually covered by footage

      03:36:00 to 03:36:05 (5.8s with nothing recorded)
      03:37:11 to 03:39:52 (161.7s with nothing recorded)
      ...
ERROR: That window has 10 gap(s) where nothing was recorded, so the export would splice
footage from either side of them into one continuous-looking file
```

That is a real 40-minute window on this fleet, and it holds **9.5 minutes** of footage. `--write`
alone will not produce it; `--allow-gaps` is required, and the page has a checkbox that says the
same thing in words. A refusal rather than a warning, because a spliced file cannot be
un-handed-over.

**And a spliced file is never described as a range.** "Covers 03:36 to 03:45" reads as one
continuous stretch, so a gapped export says instead:

```
This file holds   545.6s of footage recorded between 2026-08-20 03:36:05 and
                  2026-08-20 04:11:46, spliced across 10 gap(s). It does NOT run
                  continuously - see below.
```

A gapless one says `This file covers ... continuously`. Both are pinned by the self-test, in both
directions.

**The seam between two consecutive segments is not a gap.** The recorder closes a segment on a
keyframe and opens the next on the following frame, so a fraction of a second between them is
normal; anything under 1.5s is ignored. Without that every multi-segment export would need
acknowledging, and an acknowledgement everybody clicks through protects nothing.

### The manifest, and why it is written twice

Every export carries a plain-text account of what it is - the camera, the tier, what was asked for,
what the file actually contains, the time zone, whether it was re-encoded, who exported it and why,
and every source file it was cut from. It is written **beside the file and into the file**, as an
MP4 `comment` tag, because a manifest that is a separate attachment is one email away from being
lost.

**It takes two FFmpeg passes, and that is deliberate.** The manifest states how long the footage
is, and that is not knowable until the cut exists - copying ends on a packet boundary, so the
length comes out a second or two off whatever was asked for. Writing it in one pass means embedding
a duration the file itself contradicts, which is *exactly* the fault this project already found in
its own `hvcC`: a container disagreeing with the stream inside it, with nothing complaining for two
months. Not a thing to repeat in a file whose whole purpose is to be believed. So: cut, measure,
then remux with the true numbers. The second pass is a stream copy of an already-cut file rather
than of the sources, so it is much the cheaper of the two.

Verified: the embedded manifest, the sidecar and the file's own duration all read **1204.89s**.

### Cutting early rather than late

Copying cannot start anywhere but a keyframe, and FFmpeg's own `-ss` snaps **forwards** - which
drops footage that was asked for. So the enclosing keyframe is found first, with `ffprobe
-read_intervals` on the one segment containing the moment, and the cut is made exactly on it. Same
rule `PreRollBuffer` has always followed, for the same reason: **a second early costs nothing and a
second late can cost the thing somebody is looking for.**

Measured on a 20-minute window: requested 00:10:00-00:30:00, produced 00:09:59-00:30:04. Early at
both ends.

The tail needs slack for the same reason. Copying comes up about 1.7s short on this fleet -
measured, and constant regardless of length - so the cut asks for four seconds more than the window
and the manifest reports what actually came back. The **re-encode gets no slack, because it is
frame accurate** - which it is precisely *because* it re-encodes, and is the one thing that mode is
better at.

### The H.265 problem, which is the reason `--h264` exists

Ten of fourteen cameras record H.265, and a 4K H.265 file is exactly what a recipient's machine
will refuse - this project has had that failure written down since the first clip was recorded.
`--h264` re-encodes, and it is the **only** re-encode anywhere in OpenTrueView.

It does not break the no-transcode rule, and the reason is worth stating precisely: that rule
governs the *recording* path. The archive is never written to, the original stays where it is, and
the default is a straight remux. This is opt-in, and the manifest says so on its face:

```
Processing        RE-ENCODED to H.264 from the camera's original H.265, for a player
                  that cannot decode H.265. The pictures are no longer the camera's
                  own bytes. Ask for the original if that matters.
```

Measured: 62s of 4K HEVC re-encoded in **4.5s**, 28 MB → 57 MB. The page only offers it where it
is the answer to something - it reads the camera's codec and says plainly that it is not needed on
the four H.264 units.

**One tier per export.** Clips and continuous are different pictures of the same moment -
3840x2160 against 352x240 - and splicing them into one file would put a resolution change
mid-evidence. The reviewer picks; the export says which.

### cam-17's parameter sets grow without bound

**Fixed 2026-08-20, in the commit after this one - see "Bounding the parameter sets".** What
follows is the diagnosis as export found it, because every number in it is the argument for the
fix. Found by exporting from cam-17, and it is a **recorder** fault rather than an export one.

`cam-17`'s exports came out as large files nothing could read: FFmpeg's concat demuxer gives up
with *"no start code is found"*. Every other camera on the fleet is fine. The cause is in the
recorded files themselves:

| | extradata per segment |
|---|---|
| every other camera | **24 - 211 bytes** |
| cam-17, 2026-08-19 | 166 bytes |
| cam-17, 2026-08-20 | **293,048 → 296,176 → 299,350 → 302,386** and climbing |

It grows by about 3 KB per five-minute segment. `Depacketiser.AddParameterSet` kept **every
byte-wise distinct** VPS/SPS/PPS it had ever seen, and cam-17 emits an SPS with **two varying
trailing bytes** - a proprietary trailer a decoder ignores - so every one of them looked new. Taken
off the wire, the constant part is 41 bytes and the tail differs every time:

```
4201010160000003000003000003000003005aa00200807858dae49326b96700800001f48000271a04
...271a04 c91b03      ...271a04 c9a003      ...271a04 4cf503      ...271a04 c8c103
```

By the end of the soak that camera's `hvcC` held roughly **6,600 copies of the same SPS**. Growth
is quadratic in run length, which is why a 150-second test can never see it and a twelve-hour one
buries the camera.

**A correction, because the first write-up of this overstated it.** It said cam-17 was writing
5.5x the footage it should, from segments of 1.49 MB on 2026-08-19 against 8.24 MB on 2026-08-20.
That comparison was wrong: **the first file is 45 seconds long and the second is five minutes.**
Per second they are 0.27 and 0.22 Mbps, and keyframes measure 43.8 KB before and 48.6 KB during -
so **the recorded frames were never bloated at all.** cam-17 sends its parameter sets in-band with
its keyframes, so the prepend path in `Emit` never fired for it; the collection only ever reached
disk through the init segment.

What it actually cost, measured:

| | |
|---|---|
| Disk | **293 KB per segment init and climbing**, against 114 bytes now - about 84 MB a day on that one camera |
| Memory | thousands of small arrays, **unbounded**, for the life of the recorder process |
| **Footage** | **cam-17's files cannot be read by FFmpeg's concat demuxer at all** |

The third is the one that matters, and it is what blocked the export. The others are modest. The
lesson is not about the size: it is that a per-camera buffer with no ceiling will eventually find
the one camera on the fleet that fills it.

Export works on all fourteen regardless: the cut is attempted the ordinary way, the result is
**read back**, and anything that cannot be read is retried through MPEG-TS, which carries its
parameter sets inline and never depends on reading them out of a container. Still a stream copy
end to end. Decided by attempting rather than by inspecting which camera it came from, which is
the rule this project already applies to every decode question.

**And the check that catches it had to be got right twice.** The first version compared the
duration before and after the metadata pass and called them equal - but an unreadable file measures
**zero on both**, so it agreed with itself and passed a corrupt 12 MB export. A length that cannot
be read is a failure however many megabytes are on disk.

## Bounding the parameter sets

Fixed 2026-08-20, the commit after export. **A parameter set is now identified by the id it
declares, not by its bytes.**

`SpsReader.ParameterSetId` reads `vps_video_parameter_set_id`, `sps_seq_parameter_set_id` or
`pps_pic_parameter_set_id` out of the NAL, for both codecs - the bit reader and the
profile_tier_level skip it needs were already there for the dimension parsing.
`Depacketiser.AddParameterSet` then keys on `(NAL type, id)` and **replaces** rather than appends,
so a camera repeating the same SPS with a different trailer overwrites it instead of collecting it.

Three things it has to get right, and each is a direction to fail in:

- **An id that will not parse means keep it, never drop it.** Losing a parameter set costs
  footage; keeping a spare costs bytes, and only one of those is recoverable. Such a set is stored
  under a key of its own so two of them cannot silently replace each other.
- **Which means the unparseable path is a way back to unbounded growth**, so there is a hard
  ceiling of 32 sets, oldest evicted. Far above the three or four a real stream uses. It is a
  backstop against the *next* camera, not against this one.
- **Replacing means the init segment carries whichever set was current when the segment opened.**
  For a trailer a decoder ignores that is exactly right. A camera that genuinely changed its SPS
  mid-segment would be changing picture size, which is a larger problem than this one and which
  the keyframe-aligned segment cut already breaks on.

**Verified on live hardware**, four minutes of cam-17 through the real recorder into an isolated
footage root:

| | before | after |
|---|---|---|
| extradata per segment | 293,048 → 302,386, climbing | **114 bytes, constant across four segments** |
| bitrate | 0.22 Mbps | 0.36 Mbps (same picture, different scene) |
| mean keyframe | 48.6 KB | 42.6 KB |

Pinned by the self-test using cam-17's **own SPS bytes**, taken off a recorded segment: an hour of
keyframes at one a second leaves exactly one SPS rather than 3,600, a VPS/SPS/PPS trio stays three
however often it repeats, H.264 behaves the same way, and the ceiling holds against sets whose id
cannot be read. 209 checks to 219.

**The footage already on disk is not rewritten.** Same call as the malformed `hvcC` in August: an
evidence archive is not a thing to rewrite to fix a field, and those files still play. They still
cannot be *joined* by FFmpeg's concat demuxer, which is why export keeps its MPEG-TS fallback.

## Three Reolinks stopped their own clocks, and the recorder could not tell

Found 2026-08-20 while verifying the parameter-set fix, **diagnosed and handled the same day**.
It is the sharpest thing on this fleet after the Reolink session replay, and for the same reason:
it produces footage that looks fine everywhere except where it matters.

### What was happening

Recording `cam-20` produced segments in which **every packet carried `pts 0.000000`**. The recorder
believed it was fine - *"wrote cont-...mp4 - 0.5m, 128 frames, 0.4 MB"* - and it was right about
everything it said: 128 frames in 30 s is exactly cam-20's 4 fps, and the bytes were all there.
ffprobe reported **no duration** and a decoder got **16 frames out of 128**. The footage was in the
file and nothing could play it.

**The instrument that would have caught it did not exist**, and that is the more useful finding.
`stream` reported frame rate, GOP, bitrate and keyframe spacing - all measured from *arrival* time,
which is precisely the clock the recorder deliberately does not use. So a camera whose RTP clock
had stopped looked perfectly healthy in the one tool built to interrogate it. `stream` now reports
the RTP clock as its own section, whether or not it looks wrong:

```
== RTP clock ==  (what gets written into the file as timing)

  advanced      0 ticks at 90000 Hz = 0.00s
  against       21.79s of arrivals
  step          0 ticks median-ish (0.000s between frames)
  !  86 of 86 frames did not advance the clock at all
```

With that, the fleet answers in a minute. It is **three of the four Reolinks**:

| | RTP clock over ~15s |
|---|---|
| `cam-20`, `cam-31`, `cam-32` | **0 ticks. Stopped dead.** |
| `cam-25` (also Reolink) | 12.13s - running |
| `cam-22` Hikvision, `cam-23` Dahua | 14.82s, 14.67s - running |

So it is the camera, not the recorder, and not all Reolinks. The soak's own files from these same
units are correct, so it started at some point on 2026-08-20; the plausible trigger is this
machine's own testing, since the live wall opened and closed sessions to all fourteen cameras
repeatedly that day and these are the units already documented as mishandling session state.
`ForeignPackets` is zero throughout, so it is **not** the stale-session replay.

**`stream` also learned to take a camera id**, which it should always have done - CLAUDE.md has
claimed since `config add` was written that an id works anywhere a host does, and the one tool for
asking a camera what it is really sending was the exception. It defaults to the substream and takes
`--main` for the other.

### What was done about it

The camera's fault is the camera's. **A recorder that writes unusable footage for hours and reports
success is ours**, and that is the half worth fixing: it is the same shape as a detector that never
fires, which this project already built `TriggerAudit` for.

`RtpClockRepair` sits between the depacketiser and both recorders. It prefers the camera's clock
always, and supplies one from arrival time when the camera's does not advance.

**This deliberately breaks the no-jitter rule**, and the reasoning is worth keeping. That rule -
sample durations come from RTP timestamps, never arrival times - is right whenever there is a real
clock to prefer. When there is not, the choice is not between a good clock and a bad one; it is
between timing that is slightly wrong and **a file that cannot be played at all**. A few
milliseconds of jitter is a worse recording. No timing is not a recording.

Three things it has to get right:

- **The rule is per frame, not per verdict.** RFC 3550 gives every packet of one access unit the
  same timestamp - that is how the depacketiser finds frame boundaries - so two *assembled* frames
  sharing one is already an error, and correcting it is not second-guessing a healthy camera. The
  first version only acted once the clock was *proved* stopped, and the dozen frames that went
  through while it was deciding kept the frozen timestamp. Those are the first frames of the file,
  so the first fragment came out with 2.8-second samples and a timeline that then jumped backwards.
  **Deciding late is fine; emitting a broken timestamp while deciding is not.**
- **A repair must not reintroduce the fault.** After even one nudged frame our clock sits ahead of
  the camera's, so handing its raw values back afterwards steps backwards or stands still. An
  offset is carried, which keeps the timeline monotonic *and* preserves the camera's own intervals
  exactly - so a single glitch costs one frame rather than the whole stream. The self-test caught
  this: nine samples still failed to advance until the offset was added.
- **Unsigned arithmetic throughout.** RTP timestamps are 32-bit and wrap after about thirteen hours
  at 90 kHz. A wrap read as a signed jump backwards would condemn every camera on the fleet
  overnight.

It **never switches back**: a camera whose clock resumes mid-stream would put a discontinuity in
the middle of a segment, and the two clocks share no origin. A reconnect starts fresh.

**And it says so, twice** - once when the verdict is reached and again at teardown, because a run
is long and nobody should have to scroll back an hour to learn the footage was timed from arrival:

```
cam-20  cont   rtp clock: this camera has sent 13 frames without advancing its timestamp
               (2.8s of them). Its clock has stopped, so timing is being taken from arrival
               time instead - slightly jittery, against footage with no timing at all.
               The camera wants a power cycle.
cam-20  cont   warning: its RTP clock stopped, so 515 frame(s) were timed from arrival
               instead - power-cycle it
```

**Verified on live hardware**, both tiers, against a healthy camera in the same run:

| | before | after |
|---|---|---|
| cam-20 continuous | no duration, **16 of 240 frames decoded** | **60.87s, 240 of 240, 0 errors** |
| cam-20 clips (3072x1728) | — | **27.02s, 110 of 110, 0 errors** |
| cam-22, healthy, same run | correct | **correct and untouched** - no warning, no substitution |

The jitter is visible and is the price: cam-20's frame spacing clusters around 0.31s rather than a
tight 0.25s, while cam-22's sits at a regular 0.16s. Pre-roll still works on the repaired camera -
*"opened with 43 pre-roll frames (10.4s before trigger)"*.

**The three cameras still want a power cycle.** This makes their footage usable; it does not make
their clocks work, and a camera timing its own frames is always better than this doing it for them.

## User management

Built 2026-08-20, the second High item off the backlog and the last thing standing between this
app and the property network. **Viewer, operator, administrator; cookie authentication;
PBKDF2-HMAC-SHA256; no new dependency.** `Users.cs` and `UserCommands.cs` in the recorder,
`Auth.cs` and `Sessions.cs` in the web app, `/login.html` and `session.js` on the page side.

```
users [--path]                        who can sign in, and as what
users add <name> [viewer|operator|admin]   [--password-env VAR] [--must-change]
users passwd <name>                   set a password; signs that account out everywhere
users role <name> <role>              takes effect on their next click, without signing them out
users disable|enable <name>           suspend without losing the account's record
users remove <name>
```

**The split is between reading footage and running the site**, which is exactly where the backlog
predicted it would fall:

| | May |
|---|---|
| **viewer** | the wall, the archive, the review timeline, the clip player, the health page |
| **operator** | and place and release legal holds, and run the checks that pull footage off a camera |
| **admin** | and storage, retention, cameras, camera passwords, encoder settings, and these accounts |

The roles are **ordered**, so every check reads `role >= Operator` rather than listing the roles
that qualify. Adding a fourth role later must not mean revisiting every endpoint.

**Accounts live in `users.json`, beside whichever `opentrueview.json` is in force.** Not *in* it:
`opentrueview.json` is an account of the fleet, it is read by the recorder at start-up, copied between
machines and pasted into support tickets - which is precisely the argument `Secret` already makes
for not putting camera passwords in it in the clear. Logins have a different lifetime, a different
blast radius, and no business being loaded by a recorder. The file is written with inheritance
stripped and an ACL of the owner plus Administrators, because it holds password verifiers.

Following the config has a sharp edge worth knowing: the same rule that lets a stray
`opentrueview.json` in a working directory silently aim a command at a different fleet will silently
aim the web app at a different set of logins. That is still the right trade - a development config
sharing the site's real accounts would be worse - which is why `users --path` exists and why the
sign-in page names the file it read.

### The binding and the accounts are one decision

This is the finding that shaped the whole feature. `OpenTrueView.Web` has been bound to loopback since
it was written, and this file has said all along that putting it on the LAN "should be a decision
someone makes, with authentication in front of it". Authentication existing does not make that
decision automatic, and the failure that would let the two come apart is quiet and entirely
plausible: somebody adds `--urls http://0.0.0.0:5087` to reach the wall from the leasing office,
and it works, and **nothing about a working page says that nobody had created an account yet.**

So `WebExposure.Refusals` runs at start-up and the app will not come up in that state:

```
OpenTrueView.Web refuses to start:

  Listening on http://0.0.0.0:5099 with no accounts would put the camera inventory, the
  storage settings and the legal holds on the network with nothing in front of them.
  Create the first administrator first:  OpenTrueView.Probe.exe users add <name> admin
```

Loopback with no accounts is **allowed**, and is the first-run state: reaching loopback already
means standing at this machine, which is strictly more power than any account here grants. Off
loopback with an administrator starts, with a warning that plain HTTP means the password and the
cookie cross the network in the clear.

**`IsLoopback` deliberately fails towards "exposed".** `http://+:5087` and `http://*:5087` are
exactly how somebody puts this on the network and neither parses as a host, so anything
unparseable counts as reachable. Being wrong in the other direction is the entire thing this
exists to prevent. Pinned by the self-test in both directions.

### An allowlist is a thing you can forget to add to

Twenty-two API endpoints now declare which role may call them. The first pass gave twenty-one of
them a policy and **missed `/api/volumes`** - which lists every drive on the host with its free
space - because that one is written on a single line and did not match the shape of the others.
Nothing about reading the code would have told you: the endpoint looked exactly as it always had.
It was caught by testing what a viewer could actually reach, which is not a thing anyone will
remember to do again.

So the guarantee is **inverted**. Instead of checking that the protected endpoints are protected,
`Auth.UndecidedEndpoints` walks the route table after everything is mapped and refuses to start if
any `/api` endpoint carries neither an authorization policy nor `AllowAnonymous`:

```
OpenTrueView.Web refuses to start: these API endpoints do not say who may call them.

  /api/volumes

Give each one .RequireAuthorization(Auth.Viewer|Operator|Admin), or .AllowAnonymous() if it
is genuinely public.
```

An endpoint added a year from now either declares a policy or the app does not start, and the
mistake is made while somebody is looking rather than found later by somebody else. Verified by
removing the policy again and watching it refuse.

Worth generalising, because it is the same shape as three other things in this file: *when
correctness depends on remembering to add something to a list, check for the absence instead.*

### Five things that only look like details

**1. `/api/settings` answers differently depending on who asks, and it had to.** The live wall
cannot draw a tile without the camera list, and the camera list is also the part of that response
that has kept this app on loopback. So a viewer gets identity and stream shape - id, name, host,
enabled, picture size, codec, whether the browser can play it - and an operator or admin gets the
whole thing: the storage root, the retention policy, the measured GB/day, the per-camera tuning,
the validation problems, and how each camera's password is held. Verified that the wall reaches
**14 of 14 live, 13 on video** on the redacted payload.

**2. Static files needed a gate of their own.** Endpoint authorization covers the API, but
`UseStaticFiles` has no endpoint and no policy - without a middleware in front of it,
`/settings.html` is served to anybody who asks. The page would be empty because every call behind
it is refused, but an empty settings page is a confusing way to be told to sign in.

**3. The security stamp means "revoked", and a role change is not that.** The first version
re-rolled the stamp whenever the role changed, on the reasoning that a demotion has to be
immediate. It is - but re-rolling achieves that by **ending the session**, so promoting a colleague
to operator threw them out of whatever they were looking at. Measured: promotion returned
`signedOut: true` and the next request 401'd.

The store is consulted on every request anyway, so the role in the cookie is only ever a cache of
it. Rebuilding the principal when the two disagree makes a demotion take effect on the very next
click **without** signing anybody out, and a promotion likewise. Verified against one open session:
viewer → operator → viewer, `403 → 404 → 403` on the hold endpoint, no sign-out; then a password
reset by an admin, and 401 on the next request. That leaves the stamp meaning exactly one thing,
which is what a password change and a suspension need and a role change does not.

**4. An unknown username costs a full hash.** Returning early would make a name that exists
measurably slower to reject than one that does not - the same account-enumeration leak as a
distinct error message, only quieter and harder to notice. So an unknown name is verified against
a throwaway salt and always fails. The self-test measures the ratio and it is **0.99x**. The
message is identical for both, and a *suspended* account is only told it is suspended after it has
proved it knows the password.

**5. Hiding a control is a courtesy, never the rule.** `session.js` removes what a role cannot use,
and the server refuses the request regardless. Two consequences that had to be handled: anything
touching one of those controls has to tolerate its absence - a viewer opening a clip threw on
`showHold` until it did - and the hiding is done by **removing the marker attribute**, not by a
second CSS rule, because `display: revert` goes back to the browser's default and discards the
page's own `display: flex` on a control label.

### The cost of a password, measured

600,000 PBKDF2-HMAC-SHA256 iterations, which is the current OWASP figure. Measured on this host:

| iterations | per verification |
|---|---|
| 100,000 | 8.3 ms |
| 210,000 | 17.6 ms |
| **600,000** | **50.0 ms** |
| 1,000,000 | 83.1 ms |

The whole range is affordable for a handful of people signing in, so take the expensive end. The
count is **stored per account**, so it can be raised again in five years without invalidating
anybody's password: an account hashed at an older cost still signs in and is quietly re-hashed at
the current one, which is possible only at that moment because it is the only moment the plaintext
exists. Pinned by the self-test.

**50 ms is not by itself a defence** - it allows perhaps twenty guesses a second per core - so
`SignInThrottle` counts failures per account and grows the delay: three free attempts, then 2s, 4s,
8s and so on to a five-minute ceiling. Per account rather than per connection, because this app
sits behind loopback or a single LAN and every attempt looks like it came from the same place. A
correct password clears the count outright, or somebody else's guessing locks the owner out, which
turns the throttle into the attack. The clock is injected the way `TriggerAudit`'s and
`Retention`'s are, so the self-test drives an hour of lockout in a millisecond.

### First run, and how somebody gets in at all

With no accounts, opening the app on loopback offers to create the first administrator. `/api/setup`
is the one endpoint that answers a caller who has not signed in, and it checks two things itself
rather than trusting the page: that **no accounts exist at all**, so it can never be a way to add
one later; and that the request came from **this machine**.

The second is what makes the first safe, and it is the connection's own address - never
`X-Forwarded-For`, which is written by whoever is in front and, when nothing is in front, by the
caller. This app has no reverse proxy in its design, so trusting that header would be a header away
from a free administrator account.

**An account whose password an administrator chose is not yet that person's account.** It carries
`mustChangePassword`, and until they choose their own they can reach nothing but the form to do it
- the API answers 403 with a reason and pages redirect. Changing it re-issues the cookie, so
choosing a password does not sign you out of the page you chose it on.

**The last administrator cannot be demoted, suspended or removed** - from the page or from the CLI.
The command line could recover from that, which is why the verb exists at all, but doing it by
accident from a settings page on a machine somebody may not have physical access to is not a
mistake worth allowing. The page disables the controls as well as the server refusing them, so it
does not offer something it knows will fail.

### What this now unblocks, and what it does not

Three backlog items were explicitly waiting on this and are now unblocked: **remote access** and
**webserver settings** (port, firewall, whether the IP is public), and the **event log**, whose
"who did it" half had nowhere to come from. The event log was built the same day - see "The event
log" - and remote access is now only a decision, since HTTPS landed too. Webserver settings is
still unbuilt.

What it does **not** do:

- ~~**No HTTPS.**~~ **Done 2026-08-20, the next commit - see "HTTPS, and the one number".** The
  reasoning below was half right: a certificate that proves a name to the public internet is
  indeed a site decision, and it is also not the thing a fourteen-camera property on an isolated
  VLAN can have. OpenTrueView makes its own instead, and plain HTTP off loopback is now refused rather
  than warned about.
- ~~**Nothing is logged.**~~ **Done 2026-08-20, two commits later - see "The event log".** Who
  signed in, who released a hold and what it undid, who moved the storage root, who took an
  export off the site. This feature was its prerequisite and it turned out to be the whole of it:
  the log needed nothing from accounts except the name.
- **No password reset without an administrator.** There is no mail on this host and no second
  channel, so a forgotten password is recovered by somebody standing at the machine running
  `users passwd`. For a fourteen-camera property that is the right amount of machinery.
- **Sessions are eight hours, sliding.** A wall left open all day stays signed in because it polls
  constantly; an abandoned browser does not.

## HTTPS, and the one number that makes it worth anything

Built 2026-08-20, the commit after user management, and it closes the gap that feature left open.
`WebCertificate.cs` and `CertCommand.cs` in the recorder, about forty lines of wiring in
`OpenTrueView.Web/Program.cs`. **Zero new dependencies** - `CertificateRequest` and DPAPI are both in
the framework, the latter reached exactly the way `Secret` reaches it.

```
OpenTrueView.Web.exe --urls https://0.0.0.0:5443     the certificate appears by itself
cert                                             where it is, what it names, its fingerprint
cert --new [name...]                             replace it, naming more hosts if needed
```

**The notes said a certificate was "a site decision, not a build", and that was half right.** It
is true of a certificate that proves a name to the public internet. It is false of what this
property will actually use: nobody is issuing a public CA certificate for an address on an
isolated VLAN, so "decide on a certificate" resolves to "stay on plain HTTP for ever", which is
what had happened. So OpenTrueView makes its own, on demand, the first time it is asked to serve
HTTPS, and the decision left to the site is the honest one - **whether to trust this machine's
key**.

### What a self-signed certificate is worth, stated plainly

It **encrypts**, which stops anything with a port on that switch reading the sign-in password and
the session cookie out of the traffic. That is the failure that is actually likely here, and it
is now closed.

It does **not prove identity** on its own. A browser has no reason to believe this key belongs to
this host, which is why it warns, and an active man-in-the-middle could present one of its own.
The remedy is the fingerprint, and it is the whole point of the feature rather than a diagnostic
detail - so both `cert` and the app's own start-up say so in those words:

```
  SHA-256   6F:9C:96:77:ED:3F:28:3E:94:5A:9E:CA:D1:80:2A:45:C3:CE:36:1A:2D:C4:F3:80:E8:83:93:0D:CE:5E:59:2E

  The browser will warn about this certificate, because nothing vouches for it but this
  machine. That warning is worth exactly one action: open the certificate the browser was
  served, find its SHA-256, and compare it to the line above.

    they match      the warning meant "nobody vouched for this", and you just have
    they differ     something is between you and this machine - do not sign in
```

Verified end to end on this host: the string `cert` prints and the string OpenSSL reads off the
live socket are the same 32 bytes, and they stay the same across a restart.

### Plain HTTP off loopback is now a refusal

It was a warning from the day authentication landed until this commit. It stopped needing to be
one, for two reasons:

- **A start-up warning is read once by whoever typed the command and by nobody afterwards** - the
  same argument this file already makes about a scheduled task that always fails. The command
  ends up in a service definition and the warning scrolls past on a machine nobody is watching.
- **A password that has crossed the network in the clear cannot be un-crossed.** Same shape as the
  export refusing to splice a gap: a refusal, not a warning, because the thing being prevented is
  not recoverable afterwards.

What changed to make that reasonable is that **the remedy became free**. Refusing before this
commit would have meant refusing to run until somebody obtained a certificate; now it means
adding four characters to a URL.

```
OpenTrueView.Web refuses to start:

  Listening on http://0.0.0.0:5099 means the sign-in password and the
  session cookie cross the property network in the clear, where anything on that
  switch can read them.
  Serve HTTPS instead - the certificate is made for you:  --urls https://0.0.0.0:5443
  Check its fingerprint before trusting it:               OpenTrueView.Probe.exe cert
  If something in front of this already terminates TLS:   --insecure-http
```

`--insecure-http` exists for one real case - a reverse proxy terminating TLS in front, where the
plain hop is a loopback-shaped hop this code cannot see. Having said so is then **warned about on
every start**, not only the first, because the flag is typed once and lives in a service
definition for years.

**Loopback is untouched.** `http://127.0.0.1:5087` is still the default and still the ordinary way
to run this; the refusal only ever fires on a binding that is reachable from somewhere else, and
`WebExposure.IsLoopback` already fails towards "exposed" for the wildcard forms.

### Four things that only look like details

**1. `::1` comes back out of a certificate as `0000:0000:0000:0000:0000:0000:0000:0001`, and that
alone would have destroyed the feature.** `Ensure` remakes the certificate when this machine has
gained a name it does not cover - a DHCP lease moving, or a static address on the camera VLAN,
which otherwise rots quietly into a name-mismatch error indistinguishable from the self-signed
warning. Compared as text, Windows' expanded IPv6 rendering never matches the `::1` the machine
reports, so the certificate was remade **on every single start-up** and the fingerprint somebody
had checked was wrong by the time they next looked - which is exactly what a man-in-the-middle
looks like. Found by generating one and reading it back, which is the only way it could have been
found, and it is the same rule this project applies everywhere else: *the artefact is ground
truth, not the thing that produced it.* `WebCertificate.Canonical` gives an address one spelling;
the self-test pins the fingerprint across three consecutive starts.

**2. A certificate has to name the host the way it was typed, and on a property network that is a
bare IP.** An address must go in as an **IP** entry in the subject alternative names, not a DNS
one, or no browser matches it. The certificate this host now serves carries
`DNS:localhost, DNS:MPMS-CAM, IP:192.168.20.19, IP:::1, IP:127.0.0.1`.

**3. Without the serverAuth extended key usage, Chrome refuses outright** - no click-through, and
an error naming none of the reason. It is three lines and it is not decoration.

**4. No HSTS, deliberately.** HSTS on a host serving a self-signed certificate removes the
click-through entirely, so the site would be reachable only from machines that had already
installed the certificate as trusted - a lockout delivered by a security header.

### Where the key lives, and why the scope differs from a camera password

`web-cert.pfx`, beside `opentrueview.json` and `users.json` for the same reason they are, wrapped in
**machine-scope** DPAPI and taken down to the owner plus Administrators. Verified on this host:
the file opens `01 00 00 00` rather than a PKCS#12 `30`, and its ACL is exactly
`BUILTIN\Administrators` and `MPMS-CAM\Camera`, uninherited.

Machine scope rather than user scope, and unlike a camera password that is not a trade-off. A
camera password is recoverable - the worst case is somebody re-typing it - which is why `Secret`
defaults to the user scope and reports a failed decrypt as "re-enter the password". **A private
key cannot be re-entered**, and this has to stay readable by whatever account ends up running the
web app as a service. The cost is that the file is useless if copied to another machine, which is
right: it names *this* host. A key this machine cannot unwrap therefore reads as **absent** rather
than as an error - refusing to serve HTTPS over a stale file would let the file decide the site
cannot have encryption.

`SecureFile.Harden` is the ACL work, extracted out of `Users` when the second caller arrived. The
thing that would have drifted between two copies is *which identities keep access to a private
key*, and the weaker of the two would not have announced itself.

### What is still true

- **The certificate is not trusted by anything.** Every browser warns on first visit, every time
  until somebody installs it. That is inherent, and the fingerprint is the answer to it.
- **Renewal changes the fingerprint.** It happens automatically 30 days before expiry, or when
  this machine gains a name the certificate does not cover, and it says so both times. Anyone who
  installed the old one has to install the new one. Two years is the life, so this is rare.
- **The wall has still not been put on the property network.** Nothing here decides that; it
  removes the last technical reason not to.

## The event log

Built 2026-08-20, and it was the last backlog item blocked on something else rather than on
priority. Until this morning there were no accounts, so the "who" half of *"logins, camera
failures, and what changed"* had nowhere to come from. There are now, and this is the whole point
of having had them: a year from now the question about protected evidence is who decided to
protect it, and until this commit the only answer anywhere on the site was whatever somebody had
typed into a hold's own marker.

```
log [--days n] [--who name] [--did slug]     what was done to this site, and by whom
```

and `/log.html`, **admin only**, with a filter and a day grouping. `EventLog.cs` and
`LogCommand.cs` in the recorder; the page and the CLI read the same file.

### What is in it is a much smaller list than "everything that happened"

**The soak settled this before the feature existed.** Twelve hours of healthy operation produced
45 error lines and all of them were in the first second, and this file already recorded the
lesson: *the useful log is the one with the routine traffic stripped out.* So recording clips,
sweeping retention, rotating a segment and reconnecting to a camera are **not** events. They are
the job, and the footage tree already accounts for every one of them - which is the same argument
that made the clip archive a directory listing rather than a database.

What is here is the set of things that are **hard to reconstruct afterwards**:

| | |
|---|---|
| Who signed in, and from where | and every refusal, with what was wrong |
| Accounts | created, role changed, suspended, re-enabled, removed, password set |
| Legal holds | placed, and released **with what the release undid** |
| Exports | camera, window, size, and whether it was spliced across a gap |
| The site | storage root moved, retention policy changed, camera added or removed, camera password set, encoder written |
| The web app | every start, with the binding and whether it was encrypted |
| The certificate | replaced, with the new fingerprint |

### Five things that are not obvious

**1. A release records what it undid.** `Holds.Read` is called *before* `Holds.Release`, because
the marker carries who placed the hold and why, and the moment it is deleted that is gone for
ever. A release with no record of what it cancelled is precisely the entry somebody would most
want a year later. Both the page and the CLI do it.

**2. "At the console" is its own fact, not a missing address.** Standing at this machine is
strictly more power than any account grants - it is the reasoning behind the whole first-run
design - so `Actor.Console` is a field rather than something inferred from a null `from` column. A
year from now nobody should have to work that out from an absent value.

```
  2026-08-20 13:24:10  tester            hold-released    cam-22/2026-08-20/...041107.mp4
                                                          placed 13:24 by tester - claim 2026-114
  2026-08-20 13:23:41  Camera (console)  account-created  reviewer
```

**3. A run of refused sign-ins is computed, not left to the reader.** One wrong password is a
typo; three against one account is the thing worth noticing, and it is invisible in a list where
every single line is unremarkable. Three or more raises a banner on the page and a `!` line on the
CLI. The threshold lives in one place per surface for now - **worth folding into the endpoint if a
third reader ever appears**, which is the same reason `CameraHealth` is shared.

**4. It never throws, and it cannot refuse the action it is auditing.** Releasing a hold must not
fail because a log file was locked. Every write returns whether it landed and every caller ignores
it. Pinned by the self-test, which points the log at a path a directory is sitting on.

**5. The file is shared for reading while it is being written**, which is the soak's own lesson
about the recorder applied one file further out: an exclusively-opened file is one nothing else on
the machine can read, and the entire point of an audit trail is that somebody can read it while
the thing being audited is still running. Two processes genuinely do write it - the recorder's CLI
and the web app - so an append retries briefly on a sharing violation rather than dropping the
entry. Verified: a `users add` at the console and a sign-in through the browser landed in one file
seconds apart, in order.

### Where it lives, and the one thing that decided that

Beside `opentrueview.json`, like `users.json` and `web-cert.pfx` - and specifically **not** under the
footage root. One of the things it records is *the footage root moving*, and a log that relocates
itself along with the thing it is logging would have a hole exactly where the interesting entry
should be.

Bounded at 4 MB with one rollover file, which at these rates is tens of thousands of entries. A
log that grows for ever is a log nobody opens and eventually a disk nobody expected to fill.

### Admin only, and the reason is not the obvious one

An operator can place a hold and take an export, so letting them read their own trail looks
reasonable. It is not: this log carries every username, the addresses they signed in from, and
every refused attempt with **whether the name existed**. The rest of the design goes to real
trouble to make an unknown username indistinguishable from a wrong password - the throttle, the
identical message, the full hash against a throwaway salt measured at 0.99x - and handing over the
list would undo all of it.

**Recording that distinction is still right**, and it is safe for one specific reason rather than
by oversight: an administrator can already list every account, so nothing is revealed that
`/api/users` does not hand over anyway. And it is the difference between *somebody is guessing at
usernames* and *somebody is guessing at this person's password*, which are different situations
with different responses. Verified: `nosuchuser` and `wrongpassword` both appear, and the operator
who could see neither gets a clean 403 rather than a broken page.

### The first thing it caught was itself

Written up because it is the shape this project keeps meeting and because it was found the only
way it could have been - by running the tool and then reading the file it writes.

The self-test makes about **forty certificates a run**, each into its own temp path, to pin that
the fingerprint is stable and that a broken one is replaced. `WebCertificate.Create` logs a
`certificate-replaced` event, correctly - and it logged to `EventLog.ResolvePath()`, which follows
the config and therefore pointed at `C:\ProgramData\OpenTrueView\events.jsonl` no matter where the
certificate itself was written. So **three self-test runs put 120 entries into the live site's
audit trail**, every one of them claiming this machine had replaced its own web certificate, each
with a fingerprint that was never served to anybody.

Three things about it are worth keeping:

- **A test writing into production state is a worse fault than the one it was testing for.** The
  entries were not merely noise: an unexpected `certificate-replaced` is exactly what somebody
  investigating a fingerprint mismatch would go looking for, and forty fabricated ones is the
  worst possible answer to that question.
- **The fix is a definition rather than a flag.** A certificate written to some other path is not
  *this site's* certificate, so it has no business in this site's history. `Create` logs only when
  the path it was given is the resolved one.
- **The live log is the only place it was visible.** Every check passed, before and after. It was
  found by running `log` against the real config to see what a day's testing had produced, which
  is the same move that found the recorder's file lock during the soak: *look at what a second
  reader sees, not only at what the writer did.*

The 40 entries that existed at that point were deleted, and it is worth being explicit that this
is not a precedent — every one of them was fabricated by a test in the preceding ten minutes, on a
site whose log had never held a real event. The file has since been rebuilt from nothing and three
further self-test runs leave it absent, which is the check now pinned.

### What it does not do

- **Nothing the recorder does is logged.** `run` writes clips and segments and reports them in its
  own summary; none of that reaches here, by the design above. If a *camera failure* log is ever
  wanted - which was in the original backlog line - the seam is the supervisor's backoff, and the
  hard part is not writing it but deciding which reconnect is worth an entry, on a fleet where one
  Reolink pushed 15.7 million foreign packets down a healthy session.
- **No retention or deletion entries.** Retention deletes by policy rather than by decision, and
  an entry per swept folder would drown everything else. `retention --drill` is how that half is
  answered.
- **It is not tamper-evident.** Anyone who can write `events.jsonl` can rewrite it, and the ACL is
  the owner plus Administrators. Making it append-only or signed is a different feature with a
  different threat model, and on a single-tenant NVR the honest description is a record of what
  happened, not a chain of custody.

## What has been cutting the clips

Built 2026-08-21, the last fragment of the camera-stats backlog line - and the notes were right
that it wanted re-scoping first. `TriggerStats.cs` and `triggers [camera] [--days n]`.

**It is a query over the sidecars, not a counter on the recorder.** By the time this came up, most
of what the line asked for already existed on disk: the per-camera storage split reports clips per
camera and every clip's sidecar records what fired. So nothing new is written and nothing is added
to the path that is also assembling frames for fourteen cameras at once.

**And it counts clips cut, not triggers raised**, which it says on every run:

```
  These are clips cut, not triggers raised. Motion arriving while a clip is already open
  extends it rather than starting a new one, so one person crossing a lot is one clip and
  not the fifty triggers behind it.
```

That is the genuinely missing number and it is deliberately still missing: counting merged triggers
means a write on the recorder's hot path, and it is worth somebody wanting it before it is added.
Printing it under the name "trigger counts" without saying so would be the same fault as a topic
string assembled for a person and then matched on by a machine.

### It found three things in its first run, over three days of the live archive

```
  camera    clips  per hour   its own    pixel   none   mean clip   mean size
  cam-21      182      15.4         0      182      -       1m21s     68.6 MB
  cam-26      209      14.6       207        0      2       1m34s     43.4 MB
  cam-22      147      12.7         4      143      -       1m08s     44.3 MB
  cam-23      163      11.2       160        0      3       1m35s     43.8 MB
  cam-45       88       7.5         0       88      -       8m02s     18.2 MB
  cam-25      104       5.4         0      102      2       6m51s    210.5 MB
  ...
       859  pixel   OpenTrueView's own differencer
       608  RuleEngine/CellMotionDetector/Motion
        56  VideoSource/MotionAlarm
```

**1. More than half this archive was cut by OpenTrueView's own detector, not by the cameras.** 859
clips of 1,523. Four of those cameras are the Reolinks, pinned by hand; the rest - `.17`, `.21`,
`.22`, `.45` - are the trigger audit's promotions, and **this is the first measurement of what that
promotion actually did.** The soak established that eight of fourteen detectors cannot be relied
on; this says what that cost in footage.

**`cam-22`'s 4 against 143 is the recant, in numbers.** Its own detector was condemned at 16:32,
fired at 16:35, and the audit withdrew the verdict but left pixel detection running for the rest of
the run - which is exactly what four camera-cut clips and a hundred and forty-three pixel-cut ones
look like from the archive.

**2. `cam-27` reports motion under a topic this file has never mentioned.** Everything written down
here says `RuleEngine/CellMotionDetector/Motion`. `cam-27` - a Hikvision DS-2CD2385FWD-I - is the
only camera on the fleet using **`VideoSource/MotionAlarm`**, and it accounts for all 56. The
classifier already recognises it, so nothing is broken; what is worth knowing is that **two cameras
of the same vendor family use two different topic names**, which is precisely the situation
`triggerTopics` exists for and precisely the thing nobody would think to check on a new install.

**3. `cam-45` is recording its main stream continuously**, and nothing had noticed because it is a
cheap camera. 88 clips over 11.7 hours at a mean of **8m02s** - 7.5 clips an hour times eight
minutes is sixty minutes of main-stream footage per hour. It never appeared in the storage split
because at 1920x1080 and 4 fps its clips are only 18 MB, so it is a fifteenth of `cam-25`'s bill
while recording twice as continuously.

The mechanism is the one already documented for `cam-25`, and `motion --file` over its own footage
confirms it: **median 0.07% against a 0.25% threshold, but 295 bursts in 605 seconds** - one every
two seconds, far inside the 10 s post-roll plus 20 s merge, so every clip runs into the next until
it hits the ten-minute cap. Its scores top out at 0.52%, so this is a scene of continuous
low-amplitude movement rather than a scene with events in it.

**So the "three cameras want work" item now has a fourth, and `.45` is the cheapest to fix**: it is
already on `motionMode pixel` by the audit's own finding, so like `cam-25` this is entirely
OpenTrueView's detector and entirely the site's decision. Not applied here, for the same reason: raising
a threshold on a live security camera trades storage for the chance of missing something.

### Two things it had to get right

**The denominator is measured from the clips, never assumed.** Clips per hour divided by hours
since midnight assumes the recorder started at midnight - which is the exact mistake `StorageUsage`
made and which understated this site's write rate by three times. The span here is first clip to
last clip's end, which assumes nothing, and is floored so one clip cannot report an infinite rate.

**A clip with no sidecar is neither side.** Every clip written before the sidecar existed is in that
state, and so is one whose recorder died. It gets its own column rather than being folded into
either, and the pixel share is computed over what is known - because a total that quietly absorbs
the unknown is how a fleet gets described from part of its data. Nine self-test checks, 366 to 375.

## Running it on Linux

**Decided 2026-08-21: this is a wanted feature, not a hypothetical.** The site asked for it after
the assessment below, so what was a portability survey is now a work item - it is next-step 4, and
the ordered plan is at the end of this section.

**Both projects cross-compile for `linux-x64` with zero errors and zero warnings**, and almost all
of the system is portable already. That was the whole of what could be said when the port was
written, and this file's own standing rule applied to it: *"it has never thrown" is not the same as
"it works"*. **It has now been run there** - WSL was installed and this host rebooted the same day -
and the rule was right: the first run failed nine checks. See "What running it found".

```
dotnet publish OpenTrueView.Probe -r linux-x64 --self-contained false
dotnet publish OpenTrueView.Web   -r linux-x64 --self-contained false
```

Both target `net10.0` rather than `net10.0-windows`, every Windows call is behind an
`OperatingSystem.IsWindows()` guard with the platform attributes to match, and there is **no
drive-letter parsing anywhere** - paths go through `Path` and volumes through `DriveInfo`.

**What is portable is the whole of the interesting part**: the RTSP client and both depacketisers,
the fMP4 writer, `PreRollBuffer`, both recorders, retention and the drill, the clip and continuous
indexes, holds, export, the trigger audit, pixel detection, accounts and PBKDF2, the event log, the
clock history, the decode benchmark, and every page. FFmpeg is a subprocess, which is the same
subprocess there. Connections come from `IPGlobalProperties` and processes from `Process`, both of
which work.

### Three things degrade, and one of them was doing so silently

**1. `SecureFile.Harden` returned `false` on anything but Windows - and both callers suppressed the
warning there.** So a Linux install wrote `users.json` (password verifiers) and `web-cert.pfx`
(a private key) with whatever the umask gave them, typically world-readable, and **nothing said a
word**. That is exactly the fault this file names elsewhere: a secret that quietly stopped being
protected is worse than one that was never claimed to be.

It compounds, which is why it matters more on Linux than the equivalent would on Windows: **DPAPI
is Windows-only too**, so on Windows the key is wrapped *and* restricted, and on Linux the file
mode is the only thing protecting an **unwrapped** private key. **Fixed 2026-08-21**:
`File.SetUnixFileMode` to **0600**, which is in the framework and holds the zero-NuGet line the
same way reaching DPAPI by P/Invoke does. Deliberately not 0640 with a group - there is no
equivalent of the Administrators rule, and a service account that needs to read this should *own*
it rather than be let in through a group somebody else can also be added to. `ReadableByOthers`
now answers on both platforms and lives beside the thing that sets the mode, so the check and the
setting cannot drift.

**2. Camera passwords fall back to plaintext.** `Secret` already warns loudly, which is right, but
a `opentrueview.json` full of plaintext camera passwords is what that whole class exists to prevent.
**The answer on Linux is the `env` encoding, which already exists** - `config passwd <cam> --env
VAR` - with the variable supplied by systemd's `EnvironmentFile` or a secrets manager. Worth making
that the documented default there rather than a fallback nobody reads about. A libsecret or
gnome-keyring backend would be the closer equivalent and is a real piece of work.

**3. The machine panel loses two rows.** Physical memory comes from `GlobalMemoryStatusEx`
(`/proc/meminfo` would be a few lines) and the firewall state from `netsh` (there is no single
equivalent - `ufw`, `firewalld` and bare `nftables` are three different answers, and the existing
design of *reporting whether it is running and handing over the command* is the right shape for
that too). Both already report "unknown" rather than failing.

### Two things need a decision rather than code

**`Environment.SpecialFolder.CommonApplicationData` is `/usr/share` on Linux**, which is root-only,
so the default config path would not be writable by a service user. `/etc/opentrueview` for the config
and `/var/lib/opentrueview` for everything that follows it is the conventional answer, and
`OPENTRUEVIEW_CONFIG` already overrides it today. The default footage root is `./clips` off Windows,
which for a systemd unit is wherever it happened to be started - it wants an absolute default.

**And the decode verdict would genuinely differ.** `vaapi` is the Linux video acceleration API and
the reason `machine --decode` finds nothing to use on this host is partly that it is Windows: the
UHD 770 has full HEVC decode and VAAPI is how Intel's media driver exposes it. Since the candidate
list is now derived from `ffmpeg -hwaccels` rather than hard-coded, **a Linux install would try it
without anything being changed**, and would either pin it or say why not. That is the whole point
of having built the measurement rather than the feature.

### The plan, in order

Nothing here is large. It is a list of small platform-specific answers, and the reason it is worth
doing in this order is that the first two are the only ones that can lose something.

**Items 1 to 7 are done, 2026-08-21. Item 8 - actually running it - is not, and it is the only
step that settles anything.** What follows is what each turned out to be; the reasoning is in the
commit messages and the sharpest findings are summarised under "What it cost to answer" below.

- ~~Both projects publish for `linux-x64`, zero warnings.~~ Still true, checked after every change.
  `InvariantGlobalization` is already on, which is what keeps a minimal container from needing ICU.
- ~~`SecureFile` hardens to **0600** off Windows instead of doing nothing.~~ Done. This was the
  defect that merely asking the question found.

**1. ~~Default paths.~~ Done.** `OpenTrueViewConfig.InstalledPath` is **`/etc/opentrueview/opentrueview.json`**
off Windows - `CommonApplicationData` resolves to `/usr/share`, which is root-only, so the
installed path was one a service user cannot write and the first thing it could not write is its
own camera list. `StorageOptions.Root` is **`/var/lib/opentrueview/footage`**, absolute, because
`./clips` for a systemd unit is wherever the manager happened to start it.

Two constants and not one, because footage does not belong under `/etc` - and the self-test now
pins that they cannot collapse into each other, along with the five files that resolve *beside*
the config rather than carrying a platform rule of their own. That invariant is what makes
`OPENTRUEVIEW_CONFIG` aim a whole scratch site.

**2. ~~Camera passwords.~~ Done, and it went further than the note suggested.** `Secret.Protect`
**refuses** off Windows rather than falling back to plaintext with a warning that both callers
folded into a notes list. A refusal for the same reason the web app refuses plain HTTP off
loopback: the remedy is cheap - `--env` already existed - and a password written into a file that
gets copied between machines cannot be un-written. `--plaintext` is somebody saying they mean it.

An **empty** password is never refused on any platform, because there is nothing in it to protect
and refusing it would be four Reolinks that cannot be configured at all.

A `secret-tool`/libsecret backend is the closer equivalent of DPAPI and is still a real piece of
work. It would be a subprocess, like FFmpeg, so it holds the zero-NuGet line.

**3. ~~`/proc/meminfo`.~~ Done.** `MemTotal` and `MemAvailable` - and `MemAvailable` rather than
`MemFree`, which is the whole content of the item: free memory on a Linux box that has been up a
while is nearly nothing because the page cache holds the rest, so a panel reading it would warn
about memory on every healthy NVR. A kernel too old to have the line says unknown rather than
substituting.

**4. ~~The firewall row.~~ Done, as `HostFirewall`.** `netsh` has no single equivalent - `ufw`,
`firewalld` and bare `nftables` are three answers - and **the existing design was already the
right shape**: report whether a firewall is *running*, refuse to reason about whether one port is
open, hand over the command. All that changed is which dialect the command is in.

Detected **from the filesystem rather than by running anything**, because `ufw` and `nft` live in
`/usr/sbin`, which is not on a service user's PATH, and a check built on "does it run" would
report *no firewall* on a host that has one - the reassuring direction, and the one this must
never fail in. Which tool is here and whether it is on are two fields now, because they fail
separately.

**5. ~~`config time`'s NTP advice.~~ Done.** chrony where it is present, with the `allow` line that
it serves nobody without; ntpd's `restrict`; and **systemd-timesyncd named as the trap it is** - it
is an SNTP client and cannot serve time, so a host with only timesyncd needs chrony installed
rather than configuring.

**6. ~~The footage volume marker.~~ Done.** The longest mount point containing the path, on both
platforms, so there is still no drive-letter parsing anywhere - a Windows drive root ends in a
separator and is therefore its own boundary, and `/var` does not claim `/variable-data`.

**7. ~~A systemd unit.~~ Done - four of them, in [`deploy/systemd/`](deploy/systemd/README.md).**
The recorder, the web app on HTTPS, and `config time all --apply` with a daily timer for the seven
cameras on hand-set clocks. `Environment=OPENTRUEVIEW_CONFIG=` is pinned in every one, because a
service gets whatever working directory the manager hands it. `EnvironmentFile=` is where item 2's
camera passwords arrive.

**8. ~~Then run it.~~ Done 2026-08-21, and it is the item that paid for the other seven.** WSL was
installed at the site's request, the host was rebooted, and Ubuntu 26.04 came up mirrored onto the
camera VLAN - see "Where the Linux box came from". **The self-test failed nine checks on its first
run there**, from three real defects; all three are fixed and it is **465 of 465 on both
platforms**, including the three checks that had never executed anywhere. What is left of this item
is a recording run, which is a measurement rather than a question - see "What running it found".

### Where the Linux box came from

Installed 2026-08-21, at the site's request. **WSL 2.7.12** from the Microsoft Store, plus the
`VirtualMachinePlatform` optional feature, which is the only Windows feature modern WSL needs -
the old `Microsoft-Windows-Subsystem-Linux` component stays *disabled* and that is correct rather
than a half-finished install, because since WSL 2.0 the store package carries its own drivers.

Enabling `VirtualMachinePlatform` needs a restart, and this host is the one Blue Iris records the
property from - so the reboot was left as the site's decision rather than a build's. **The site
took it the same day**, and afterwards:

```
wsl --install -d Ubuntu          Ubuntu 26.04 LTS, WSL 2
wsl -- ip addr                   eth0 = 192.168.20.19/24 - mirrored, not NAT
apt install aspnetcore-runtime-10.0 ffmpeg      10.0.11 and 8.0.1, both from Ubuntu's own repos
```

**OpenTrueView is installed at `/opt/opentrueview` inside the VM, on ext4 rather than left on `/mnt/c`.**
That is not tidiness: DrvFs does not carry real Unix permissions, so the self-test's mode-0600
check run from there would have been testing the mount rather than the code - which is exactly the
class of false result this whole exercise exists to avoid.

### The networking mode is the whole point, and the default is wrong for it

`~/.wslconfig` was written at install time with **`networkingMode=mirrored`**, and this is the one
setting that decides whether the exercise is worth anything. WSL2 defaults to NAT: the VM sits
behind a virtual switch on its own subnet and its traffic is translated to this host's address.
Against the question *"does OpenTrueView work on a box on the camera VLAN"* that answers something
adjacent and not the question:

| under NAT | |
|---|---|
| RTSP and ONVIF to a camera | would work - outbound TCP, translated to 192.168.20.19 |
| `discover` (WS-Discovery) | would **not** - multicast does not cross the NAT |
| `OpenTrueView.Web` reachable on the LAN | would **not** - inbound needs a portproxy on the host |
| the address a camera sees | this host's, never the VM's |

Mirrored mode gives the VM this host's own interfaces, so it is on `192.168.20.0/24` in the way
the question requires rather than in a way that happens to work for two protocols out of four. It
needs Windows 11 22H2+ and WSL 2.0+; this host is 10.0.26200 with WSL 2.7.12. `dnsTunneling=true`
goes with it - without that, name resolution inside the VM is the first thing to break.

**If mirrored ever misbehaves, delete `~/.wslconfig` and WSL falls back to NAT** - at which point
most of OpenTrueView still runs and `discover` does not, which is worth knowing before blaming the
code. `firewall=true` is deliberately left off and the file says why: this host's firewall rules
are scoped to `192.168.20.0/24` on purpose, and debugging OpenTrueView and a new firewall layer at the
same time is two problems.

## What running it found

**The self-test failed nine checks the first time it ran off Windows**, from three defects, and
that is the answer to whether items 1-7 were worth doing without item 8. **None of the nine was
visible from Windows and none would have been found by reading.**

**Eight of the nine were one bug in `WebCertificate.NamesIn`**, and it is the serious one. It read
a certificate's subject alternative names off `X509Extension.Format()`, which delegates to the
platform - and the two disagree. Windows returns one `DNS Name=localhost` per line; Linux returns
a single OpenSSL-style line, `DNS:localhost, DNS:MPMS-CAM, IP Address:127.0.0.1, ...`, with no
newlines and no `=` at all. The parser split on both, so on Linux all seven names collapsed into
one entry that matched nothing.

That is not a display bug. `Ensure` compares that list against the names this machine answers to
and remakes the certificate when one is missing - so a list matching nothing means **a fresh
certificate, and a fresh fingerprint, on every start-up**. This file already records that exact
failure being found and fixed once on Windows, from an entirely different cause (`::1` expanding),
and why it is the one that must not happen: *a fingerprint that changes between somebody checking
it and looking again is indistinguishable from a man in the middle.* Two causes, one symptom, two
platforms. It is now parsed out of the DER via `X509SubjectAlternativeNameExtension`, which has no
platform behaviour in it - and the comment that used to sit there saying nothing security-critical
turned on it is gone, because it was wrong.

**The ninth was the camera clocks, and it hid two faults rather than one.** The check skipped
itself with a failure - `FindSystemTimeZoneById("Pacific Standard Time")` finds nothing on Linux,
and `InvariantGlobalization`, which is what keeps a minimal container from needing ICU, takes the
Windows-to-IANA mapping away with it. Underneath it:

1. `Abbreviations` was keyed on Windows zone ids only, so `America/Los_Angeles` fell through to
   the STD/DST placeholder and every camera would have been sent `STD8DST`. Cosmetic in the sense
   that nothing parses those letters - on a fleet where what the overlay says took a whole feature.
2. **Worse, and only visible once the first was fixed**: `PosixTimeZone` copied month, week and
   day out of `AdjustmentRule.DaylightTransitionStart`. That works on Windows because the registry
   stores *floating* rules - "the second Sunday in March". .NET builds its rules on Linux from the
   tz database, which lists **concrete dates per year**, so `IsFixedDateRule` is true and the guard
   dropped the entire DST rule. Cameras would have been sent a bare `PST8`: no summer time at all,
   so from March to November every camera's clock and its burnt-in overlay would sit an hour behind
   the property - on a fleet where twelve of fourteen already read an hour out for an unrelated
   firmware reason.

Transitions are now found by **watching the zone** rather than by reading how .NET happened to
represent its rules: 365 offset lookups and two short binary searches, once, when a TZ string is
written. There is no platform branch in it, which is the point - one implementation both platforms
are checked against - and it produces byte-identical output on Windows, `PST8PDT,M3.2.0/2,M11.1.0/2`
and Berlin's `CET-1CEST,M3.5.0/2,M10.5.0/3`.

### And then it worked, against the real fleet

**465 of 465 on both platforms**, including the three checks that had never executed on any
machine: mode 0600, the `/usr/` path rule, and the plaintext-password refusal.

`config check` was run from the VM against the **four Reolinks**, which is the whole fleet minus
the ten whose passwords are DPAPI blobs this machine cannot read by design. They were chosen
because their password is genuinely *empty*, so the entire path was exercised without a credential
existing anywhere:

```
-- IPC (cam-20)  192.168.20.20
   password   ok    (empty, stored in the clear)
   onvif      ok    Manufacturer IPC fw V1.0.0.1
   rtsp       ok    SDP says H264
   events     ok    http://192.168.20.20:8000/onvif/event_service
   clock      ok    Manual, under 1 s - but its own screen reads -1.0 h
   substream  ok    640x360 H264 @ 4 fps, GOP 2.5s
```

Four for four. Note `:8000` - the Reolink ONVIF port quirk resolved correctly from Linux, which is
the sort of thing that would have been a plausible casualty of a different network stack.

`stream cam-20` exercised the RTSP client, the depacketiser and the pre-roll buffer: 47 frames at
4.1 fps, 3 keyframes, GOP measured at 3.94s, the AAC audio track correctly identified and not
recorded. **And it independently reproduced the stopped RTP clock** - 0 ticks over 11.38s, 46 of 46
frames not advancing - from a different operating system and a different network stack, which is
much stronger evidence than a second run on Windows would have been that the fault is the camera's.

`OpenTrueView.Web` was started **from `/`**, the case that used to serve 404 for every page: `login.html`
200, the authenticated pages 302 to sign-in, no `WebRootPath` warning. And off loopback with no
account it refused, correctly, on both grounds at once.

### And then it recorded

Done 2026-08-21, seven minutes, the four Reolinks, **as the `opentrueview` service user rather than as
root** - so the permission model the systemd units describe was exercised rather than skipped.
Four cameras and not fourteen for the same reason as `config check`: the other ten hold DPAPI
blobs this machine cannot read by design, and supplying the real fleet password would mean putting
it somewhere this project deliberately does not. The four are also the ones pinned to
`motionMode pixel`, so this runs **OpenTrueView's own detector** rather than a camera's.

| | |
|---|---|
| Written | 3 clips and 8 segments, 119 MB, by `opentrueview:opentrueview` |
| Segment rotation | **every camera exactly 2 segments**, the first 5.0-5.1m against a 5m setting |
| Pre-roll | 45 frames, **10.6-10.7s before the trigger**, on both cameras that fired |
| Pixel detection | `analysing 160x90 grey at 4 fps` on all four - the FFmpeg subprocess decode path |
| Frames written -> decoded | **exact on all eleven files** |
| Clean shutdown | closed the open clip at 420s and flushed every segment |

**`RtpClockRepair` fired on `.20`, `.31` and `.32` and not on `.25`** - which is precisely the
fleet fact this file recorded on 2026-08-20, reproduced from a different operating system and a
different network stack. It is much better corroboration than a second Windows run would have
been, and it is the third independent measurement of those three cameras.

**The clips are our own detector's, and `cam-25` behaved exactly as its storage analysis predicts**
- two clips in seven minutes against `cam-20`'s one and nothing at all from `.31` and `.32`.

### The one thing that looked like a defect and was not

Four of the eleven files drew `ffmpeg -f null -` complaints, which by this project's standard is a
failure - the bar has always been *frames written equals frames decoded, no errors*. They are not
decode errors. Every one reads `Application provided invalid, non monotonically increasing dts to
muxer in stream 0: 9 >= 9` - the **null muxer's** own rounding, two consecutive frames landing on
one output tick.

Worth chasing rather than waving away, because "same timestamp twice" is the exact fault
`RtpClockRepair` exists to prevent. It is not that: measured, the sample durations run 9184-9358
ticks with **no 1-tick samples at all**, so the guard in `Derive` is doing its job. What the
warnings actually mark is the arrival-time jitter that the repair openly trades for - *"slightly
jittery, against footage with no timing at all"*.

**And it is not a Linux fault, which is the half worth knowing.** The same four cameras recorded on
Windows the same evening produce the same warnings in the same places - 36, 53 and 43 - and
`cam-25`, the one Reolink whose RTP clock still runs, is **clean on both platforms**. That is as
neat a control as this fleet is ever going to offer: the warnings track the broken clock, not the
operating system. What is new is only that nobody had pointed this particular check at a
clock-repaired file before.

### Two things it did find, both on the machine panel

Neither is serious and both are the kind of thing only running it shows:

- **The volumes table printed every Linux mount point twice**, the second copy truncated -
  `/usr/lib/wsl/drivers /usr/lib/wsl/dr…`. The two columns are sized for `C:\` and `Vid1`;
  `DriveInfo` off Windows returns the mount point as the name *and* as the label. A label now
  earns its column only by differing from the name, and the name column sizes itself.
- **Pseudo-filesystems listed as "0.0 GB total, 0.0 GB free"** - `/sys/kernel/tracing` and
  friends, which .NET reports as `Fixed`. The panel is where somebody decides where footage
  lives, so a row that can never be the answer is noise on it.

`machine` also confirmed the two Linux-only readings that had until now only been checked against
synthetic data: `/proc/meminfo` reports **30.2 GB available** of 31.2 - the number `MemFree` would
have given is near zero - and the footage marker picked `/` correctly out of **fifteen** real
mounts. `clips`, `triggers` and `retention` all read back the tree that had just been written.

### What it cost to answer

Four items found a real defect, and none of them is Linux-specific - which is the pattern this file
has recorded eleven times already and is the argument for having done the port at all:

| Found by | What it was |
|---|---|
| asking whether it would run on Linux | the account store and a private key unprotected there, silently |
| making the password refusal a failure | `config add` printing the one failure that names its own remedy as a bare sentence, because notes were only printed on the success path |
| writing the systemd unit | **`OpenTrueView.Web` serves 404 for every page when started from any other directory** |
| running the self-test there | **a new certificate, and a new fingerprint, on every start-up** - plus two ways the camera clocks would have been written wrong |

The third is the sharpest of the build items and it is a Windows bug too. ASP.NET Core resolves `wwwroot` against the
*working directory*; the published app started from an unrelated folder comes up, binds its port,
logs *"The WebRootPath was not found"* at warning level, and answers nothing. Reproduced on this
host. It is now a **refusal** that names both paths, and the content root is taken from the
executable's own directory - but only when that directory has a `wwwroot`, because overriding it
unconditionally fixes the deployment and breaks `dotnet run`, which the first attempt did.


**One thing that is a note rather than a task: case sensitivity.** Linux filesystems are
case-sensitive and several id comparisons are `OrdinalIgnoreCase`. It is safe as written, and worth
knowing why rather than rediscovering it: **paths are always built from `cam.Id` in the config**,
never matched case-insensitively against what is on disk, so the tree stays internally consistent.
The two ignore-case comparisons that touch real paths - retention's "is this folder a configured
camera" and the legal-hold `StartsWith` - both err towards *keeping* footage, which is the correct
direction for both.

**And FFmpeg has to be on `PATH`**, as it does here. Note the standing licence rule still applies:
a distribution's `ffmpeg` package may be a `--enable-gpl` build, which is fine to invoke as a
subprocess and carries obligations if ever shipped alongside the product.

## Decoding for review, measured

Built 2026-08-21. `DecodeBench.cs` in the recorder, `machine --decode [--measure]` on the command
line, a tile on `/machine.html`, and `FrameServer` asking it which decoder to use.

**The backlog asked for hardware accelerated decoding. The answer on this host is no, and the
useful thing is the measurement rather than the feature.**

### The number the case rested on was mostly not decoding

The backlog's argument was one figure: `FrameServer` at **377 ms for a single 4K frame**. Broken
down against a real clip on this box:

| | |
|---|---|
| demux, open and seek, no decoding (`-c copy`) | **44 ms** |
| decode one frame | 274 ms |
| decode 48 frames | 494 ms |

So the first frame costs ~230 ms and every frame after it costs **4.7 ms**. That 230 ms is decoder
start-up - buffer allocation and thread-pool setup for a 3840x2160 stream, which single-frame
decoding gets no benefit from; `-threads 1` is actually *faster* for one frame, at 227 ms. Hardware
acceleration addresses the 4.7 ms, not the 230.

### Five of the nine methods win the benchmark by producing nothing

This is the finding worth carrying, and it is this project's own recurring shape - **a number
nothing checked** - in a place nobody would look for it.

Every method this FFmpeg build reports, against a real clip, 12 frames, best of three:

```
  works                       produces nothing, and is faster for it
  software      169 ms          amf        77 ms   amfrt64.dll absent - no AMD GPU here
  d3d11va       228 ms          cuda       78 ms   Cannot load cuMemAllocAsync
  dxva2         241 ms          vaapi      78 ms   Failed to initialise VAAPI connection
  vulkan        265 ms          d3d12va   113 ms   Failed to create Direct 3D 12 device
  qsv           380 ms          opencl    166 ms   More than one matching device found
```

**The five fastest results on the machine are all failures.** A benchmark that timed without
counting frames would have recommended `amf` - a runtime for a graphics card this host does not
have.

**`vaapi` is the sharpest of them, and it was only tried because somebody asked.** It is the
**Linux** video acceleration API; this build lists it because the FFmpeg configure enables it, and
there is no libva driver on Windows for it to connect to. On a Linux NVR with this same Intel iGPU
it would be the *right* answer - it is how Intel's media driver is exposed there. Here it fails in
78 ms. **On a naive timing it ties for the best result on the machine with a method that also does
not work.**

**And the candidate list is no longer one somebody chose.** It was five hard-coded methods against
the nine this build reports, so `vaapi`, `d3d12va`, `amf` and `vulkan` were never tried at all -
including the one that would have won outright. `CandidatesAsync` now derives the list from
`ffmpeg -hwaccels`, with a known-good filter chain where one is needed and a plain `-hwaccel`
otherwise, so a method the next FFmpeg build adds is tried rather than silently absent. Trying one
that cannot work costs tens of milliseconds and a line saying why - and *"there is no VA-API driver
on this operating system"* and *"we asked for it wrongly"* are different findings with different
remedies, only the first being a fact about the host. The same distinction `TriggerAudit` draws
between a camera that reported nothing and one that was never able to.

Two of the failures were ours rather than the host's, and both were fixed rather than recorded as
absent:

- **`qsv` written the obvious way fails on the filter graph.** A hardware decoder hands back frames
  in its own surface format, and the software `scale` filter cannot read one - *"impossible to
  convert between the formats"*. It does not fall back, it fails, in 313 ms. Written correctly -
  `vpp_qsv` on the GPU then one `hwdownload` - it works, and is then the *slowest* working method.
- **`opencl` needs a device index** on a host with two GPUs. Left disqualified rather than fixed:
  it is a filter accelerator rather than a decoder, and the error names itself clearly enough that
  nobody will read it as "the hardware does not work".

So `DecodeBench` **counts the JPEGs** and disqualifies anything that did not produce the run it was
asked for.

### What it says about this host

`machine --decode --measure` against this site's own heaviest clip, and reproducible to within
2 ms across runs:

```
  method      best     frames
  ----------  -------  --------
  software      169 ms      12
  d3d11va       228 ms      12
  dxva2         241 ms      12
  vulkan        265 ms      12
  qsv           380 ms      12
  amf            77 ms    -   amfrt64.dll failed to open
  cuda           78 ms    -   Cannot load cuMemAllocAsync
  vaapi          78 ms    -   Failed to initialise VAAPI connection
  d3d12va       113 ms    -   Failed to create Direct 3D 12 device
  opencl        166 ms    -   More than one matching device found
```

**Four of the nine work and software beats every one of them.** 24 cores against a UHD 770, at a
run length where
the fixed cost dominates and a GPU's fixed cost is the larger one. Hardware only starts to pay at
runs the page never asks for: at 48 frames QSV is 473 ms against software's 544, a 13% win, and
the review client asks for `2 × fps` frames - **twelve on most of this fleet**.

**And on the substream tier it is a disaster**: 352x240 HEVC, 12 frames, software **58 ms** against
QSV's **294 ms** - five times slower on the tier people scrub most. A blind `-hwaccel auto` would
have been a large regression dressed as an optimisation.

### So the deliverable is the instrument

`FrameServer` asks `DecodeBench.Chosen()`, which reads a pinned verdict beside the config. Four
rules, each of which is a way of being wrong:

- **An unmeasured host gets software.** Not as a fallback - as the default. It is the only method
  that cannot be several times slower, and a site that has not been measured must not be guessed at.
- **Nothing is used unless it beats software by 15%.** A few per cent is inside the noise of a box
  that is also recording, and what it buys is a second decode path that can stop working when a
  graphics driver is updated, on a machine nobody is watching.
- **Measured against this site's own footage**, not a synthetic file: the codec, the picture size
  and the keyframe interval these cameras produce are the entire question.
- **The frames are counted, not just the time.** See above.

A different site - a weaker CPU, a modern GPU - will get a different answer, which is exactly why
the answer is measured rather than named. That is the same rule this file already applies to the
codec, the picture size, the keyframe interval and whether a browser can decode HEVC, applied to
one more thing.

**The verdict is pinned on this host as of 2026-08-21: `software`.** `machine --decode` prints it
with the numbers behind it, and `/machine.html` carries it beside the ffmpeg count - which is where
the machine panel's own note said hardware decoding's effect would show, if it ever had one.

Two smaller things pinned by the self-test, at **366 checks**: a JPEG marker is counted **byte
aligned**, because a nibble-unaligned search over the same buffer's hex finds `ffd8ff` inside
ordinary picture data - which is how the shell version of this check reported 50 frames out of a
48-frame run; and a hardware chain must derive its own height (`h=-1`), because a hardware scaler
given a fixed one distorts anything that is not 16:9, and five cameras here are 4:3.

**What is not changed, and was never the point:** the recording path still never decodes anything,
and the pixel detector still runs at 160x90 for 0.8% of a core, where hardware setup would cost more
than the work.

## Camera time on the footage

Built 2026-08-21, the item that was nearest the top of the backlog. `ClockHistory.cs` in the
recorder, `/api/clock/{id}` in the web app, and `CW.CameraTime` in `wwwroot/review.js` - so the
review page and the clip player carry the same line and cannot disagree about what a camera's
overlay read.

**The problem is one number against another.** The page says `00:02:24`. The picture underneath it
has `23:02:23` burnt into the corner by the camera. Somebody reconstructing an incident has to
decide which to believe, and until this commit nothing in OpenTrueView said a word about it.

```
config time <camera> --history [--days n] [--at "2026-08-20 03:36:00"]
```

### A reading is about the instant it was taken, and footage outlives it

This is the whole design and it is why there is a file rather than a call. `CameraClock.ReadAsync`
answers what a camera's clock says **now**. Three cameras here were 3,130, 7,200 and 7,748 days out
until 2026-08-20, so a clip recorded the day before carries an overlay reading 2018 or 2005 while
the camera today is within a second. Putting today's *"under 1 s"* beside that footage would not be
an approximation - it would be a straightforward lie about evidence.

So every reading is written down when it is taken. **The health page is what gives the history its
resolution**: it reads all fourteen clocks on every load, and `config check` shares that code, so
the file fills up as a side effect of ordinary use rather than needing a job of its own. Repeats
are coalesced to one an hour; **a reading that has moved is never coalesced, whatever the
interval**, because the step is the entire point of the file and one recorded an hour late puts an
hour of footage on the wrong side of it.

**It never interpolates.** A clock that is corrected does not slide from 7,748 days out to nothing;
it steps, in one SOAP call, at a moment nobody recorded to the second. Averaging across that step
invents a drift the camera never had for every moment in between. The answer is always the
**nearest** reading, and when the two readings either side of a moment disagree by more than five
seconds the estimate says so instead of choosing:

```
    the clock was corrected around this time - this is the nearer reading, but which side
    of the correction this moment fell on was not recorded
```

### The face and the UTC drift are different numbers, and only one of them is on the picture

The first version recorded UTC drift alone, which is what `ClockReading.Drift` has always been.
Against this fleet that would have been worse than nothing: it declares thirteen of fourteen
cameras in step, and twelve of them have an overlay an hour away from it.

| | answers |
|---|---|
| **UTC drift** | do two cameras' footage of one incident line up |
| **the face** - camera local wall clock against ours | why the overlay says something else |

Both are stored per sample. The readout shows **the face**, because that is the number a reviewer
can see; the CLI prints both. The cause is already written up under "The clocks, fixed" - this
firmware applies a zone string that carries the transition rules **and** the ONVIF daylight-saving
flag on top of it, so the face double-counts while UTC stays right.

### What it found, measured across the whole fleet

```
  cam-17  under 1 s     cam-24  -60.0 min     cam-30  -60.0 min
  cam-20  -60.0 min     cam-26  -60.0 min     cam-31    -2.9 s
  cam-21  -60.0 min     cam-27  -60.0 min     cam-32  -60.1 min
  cam-22  -60.0 min     cam-29  -60.0 min     cam-45  -60.0 min
  cam-23  -60.0 min     cam-25  -60.0 min
```

**Twelve of fourteen cameras have a burnt-in clock an hour behind. Two do not: `cam-17` and
`cam-31`.** That is a fleet fact this system could not previously state at all, and it is the
answer to a question somebody will ask the first time they read a timestamp off a still.

It also **corrects a note in this file**: `cam-27` was recorded on 2026-08-20 as *"stranger still -
its UTC is right and its face reads +6 h"*. Measured 2026-08-21 it reads −1.0 h like the rest of
the fleet. Either it was misread or it settled; either way the +6 h claim is retired.

`cam-31` being right is worth a second look, because it is one of the four Reolinks whose clock
writes are discarded entirely. Nothing here set it. Its own app did, and it happens to be correct -
which is the same reason its UTC is within three seconds.

### The health page reported success on all of it

`config check` and `/health.html` have carried a clock row since 2026-08-20 and it read
`clock ok NTP, under 1 s` on every one of those twelve cameras. True, and about the wrong number.
The row now says both:

```
  clock      ok    NTP, under 1 s - but its own screen reads -1.0 h
                   recording and review are unaffected; the burnt-in overlay is not
```

Still `ok` rather than a warning, and deliberately: nothing OpenTrueView records is wrong because of
it, and marking twelve of fourteen cameras amber would train people to ignore amber - the same
argument this file already makes about a down ONVIF service. The advice line is one short clause
for the same reason, because twelve cameras say it in a row.

### Three things the readout had to get right

**1. The timeline stays on our clock, always.** It is tempting to offer camera time as a second
time base for the whole page, and it would be wrong. The archive is *filed* by our clock - that is
what the day folders mean and what every clip and segment boundary is measured in - so re-basing
the axis onto a camera that was 7,748 days out would put the footage somewhere the footage is not.
What a reviewer needs is to reconcile one visible number with another, and that is a line of text
next to the clock rather than a coordinate system.

**2. Silence is not an answer.** An absent line reads as agreement. So a camera with no readings
says `camera clock: not recorded for this moment` in the same place a camera with readings says
what it read, and the confidence sits in the tooltip - *"nearest reading is 12.2 h away"*.

**3. Changing camera clears the line before it asks for the new one.** The lookup is debounced by
250 ms so that scrubbing across a day costs one request rather than one per minute crossed. Without
an explicit clear, that quarter second leaves `on camera: 17:13:44 · −7200 days` sitting under a
different camera's picture. A stale line here is a claim about evidence, so it goes the moment it
stops being about what is on screen. Verified: hidden at 150 ms, correct at 600 ms.

Answered server-side and never by asking the camera, for the reason at the top - and because an
ONVIF call on a path the playhead walks would be both slow and certainly the wrong answer. Cached
per camera per minute, which is as fine as a step function ever needs to be. Verified on the live
archive through both surfaces: the review page on `cam-23` at `00:02:24` reads
`on camera: 23:02:23 · −60 min`, and `cam-17` on the same page reads `camera clock agrees`.

**Twenty-nine self-test checks**, 341 to 356, including that footage from before a correction is
placed on the clock the camera had then, that the correction itself is never averaged across, that
a moment inside one is flagged rather than answered, that a clock which has moved is written
immediately rather than on the next hour, that a face which moves while UTC does not is also
written - which is what November will do to most of this fleet - and that an unwritable history
refuses quietly rather than breaking the health check that was writing it.

## What this machine is doing

Built 2026-08-20. `machine` on the CLI, `/machine.html` for administrators, `MachineState.cs` and
`MachineMonitor.cs`. This is the Medium backlog item, and the notes were right that it is **mostly
a promotion rather than a new measurement** — the soak's sampler measured working set, private
bytes, handles, threads, established connections and CPU once a minute for twelve hours, and every
conclusion this project has about whether the recorder is healthy came out of that one CSV. It was
throwaway harness code. `soak-2026-08-19/samples.csv` is the shape this follows.

```
machine                      what this host is doing, right now
machine --watch [--every n]  the soak's sampler, as a command
```

### The first reading corrected a number in this file, and then corrected itself

The panel's very first run against the live fleet showed **three connections on twelve of the
fourteen cameras** and two on `.26` and `.27`. This file has recorded since 2026-08-19 that "every
camera already carries two RTSP sessions from Blue Iris", so three looked like a session leak — and
the concern rule as first written would have flagged all twelve.

`netstat -ano` settles it in one command: Blue Iris holds **two on 554 and one on 80**. The
documented number was right about RTSP; the third connection is HTTP, which is ONVIF and the
snapshot path and is not a session at all.

So connections are **split on the port**, and it is the difference between a panel that works and
one that gets switched off:

```
  camera      host              rtsp  other
  cam-22      192.168.20.22        2      1
  cam-26      192.168.20.26        1      1
```

**A concern is raised on RTSP alone, above six.** The legitimate maximum is five — two from Blue
Iris, up to two from `run`, one more while the wall is open — and the ceiling has headroom over
that on purpose: an alarm that fires on a busy afternoon is an alarm nobody reads by the time it
means something. Pinned by the self-test in all four directions, including that twelve HTTP
connections to one camera is the snapshot path doing its job and not a leak.

Incidental corroboration worth noting: `.26` and `.27` carry **one** RTSP session where everything
else carries two, which independently reproduces what this file recorded from reading Blue Iris's
own configuration — `.26` has no substream configured there and `.27` has no path at all.

### Four things it reports that are not obvious

**1. Both processes, because they are different questions.** The web app restarts whenever
somebody restarts it; the recorder runs for months and is the one whose handle count means
anything. A panel that sampled only itself would report the healthy half. And the row for the
process doing the sampling is **marked as such** — `machine` on the command line is itself a
`OpenTrueView.Probe`, so without that the reader sees a row claiming the recorder has been up for no
time at all.

**2. FFmpeg is counted, not listed.** It is the only thing on this box that decodes anything —
thumbnails, the review page's frame server, the pixel detectors — and they come and go by the
second, so a list would be stale before it rendered. How many are running is the answer to "why is
this machine busy" more often than anything else here.

**3. CPU is a rate, so the first sample has nothing to be a rate against**, and it reports **null
rather than zero**. "Not measured yet" and "idle" are different, and a page that draws them alike
says a busy recorder is asleep for its first second. There is a quarter-second floor under the
division too, or two samples taken back to back report a number in the thousands.

**4. GPU is not reported, and that is an answer rather than an omission.** Nothing in OpenTrueView uses
one: the recording path never decodes by design, the pixel detector runs at 160x90 for 0.8% of a
core, and the only real decoding is FFmpeg as a subprocess. Reporting an idle adapter's name would
be decoration. The backlog item that would change this is **hardware accelerated decoding**, whose
whole case is `FrameServer` at 377 ms for a single 4K frame — if that is ever built, the ffmpeg
count on this panel is where its effect would show.

**That was answered on 2026-08-21 and the answer was no**, so the panel gained a *"review decodes
with"* tile beside the ffmpeg count rather than a GPU reading — because what matters is which
decoder is in use and whether that was measured or is the default, and on this host software is
both. Reporting the adapter would still be decoration: this box has two, and the one that could
help cannot load its runtime. See "Decoding for review, measured".

### The CPU number was right and did not mean what it looked like

Asked 2026-08-21: *"what is confusing is % of 1 core, that you are displaying, where task manager
says 7%. Why 1 core? are we only running on 1 core?"*

**No - and the question is the fault of the number, not the reader.** `MachineSample.CpuPercent` is
CPU time over wall-clock time, which is **share of one core**: 100% means one core fully busy, and
a process with sixty-odd threads can and does exceed it. Task Manager divides the same work by the
core count. On this 24-processor host the two differ by 24x, so a recorder at 22% of a core is
**0.9%** in Task Manager, and a host at 7% in Task Manager is about 170% of a core - nearly two
cores' worth - across everything running.

Nothing was ever confined to one core. It is a unit, not a limit, and it is a good unit: it is what
lets a measurement here be compared with one taken on a different box, which is why the soak
numbers in this file are in it. But it was printed as a bare `cpu%` next to figures a reader has
Task Manager open beside, and that is the whole of the problem.

**It took three goes, and the first two are the instructive ones.**

1. **Share of one core, unlabelled.** The honest engineering unit, and it showed `32.5%` beside a
   Task Manager reading `8%`.
2. **Both numbers, with a footnote explaining the difference.** Still wrong, and the reply said
   why: *"the amount you are displaying is alarming. why can't it match what the CPU task manager
   is saying."* The headline was still the alarming one. **An explanation underneath does not undo
   a number somebody has already reacted to** - and a monitoring tile whose headline is alarming,
   whose alarm turns out to be a unit conversion, is worse than no tile: it costs an
   investigation, and the second time it does that nobody believes the panel again.
3. **One number, in the units of the question.** *"OpenTrueView utilizes % of CPU is simply the
   easiest way to explain what is happening"* - which is right, and is where it should have
   started. One `cpu` column, one tile, the same figure Task Manager shows.

```
  process         pid     cpu   working   private  handles  threads  up
  OpenTrueView.Probe    9052  4.4%    155 MB   118 MB      644       51  0m

  cpu is the share of this whole 24-processor host that OpenTrueView is using -
  the same figure Task Manager shows, and not a share of one core.
```

**The per-core figure did not go away, it went behind the info icon** - which is what that feature
is for, and it arrived two asks earlier. Somebody who wants to know why the engineering notes quote
a different number can ask; nobody has to read it to find out OpenTrueView is using 1.9%.

The answer to the question underneath it, checked rather than asserted: the recorder's processor
affinity mask is **`0xFFFFFF`, all 24 logical processors**, across 34 threads. It was never pinned
to anything. The old display demonstrated it in passing without anybody noticing - it read
`103.4%` during the start-up burst, and a figure above 100% of one core is not something one core
can do.

### And then a second tile beside it, which is what actually cleared it up

Asked for straight after: *"next to the CPU box display put one for Machine total CPU that is the
same as what the task manager is. this will help clear up any confusion."* Right, and it does more
than the three rewrites above it did - **a percentage is only large or small next to something.**
"OpenTrueView is using 1.0%" invites "of what, and is that a lot"; the two tiles side by side answer
both without a sentence:

```
  OPENTRUEVIEW CPU                         MACHINE TOTAL CPU
  1.0%                                 9.1%
  of this machine's CPU, across 2      everything on this host — OpenTrueView is 11% of it
```

The share is computed rather than left to the reader, because "1.0 and 9.1" is two numbers and
"OpenTrueView is 11% of it" is the answer.

**Measured with `GetSystemTimes` on Windows and `/proc/stat` off it**, in both cases as the change
between two samples - the same shape as the memory reading beside it, and reached the same way.
Not a `PerformanceCounter`: `"Processor", "% Processor Time", "_Total"` is the obvious call and it
needs `System.Diagnostics.PerformanceCounter`, which would have been this project's **first NuGet
dependency** for a number two OS calls already hold.

Two things in the arithmetic that would have been quietly wrong:

- **Windows counts idle inside kernel time**, so the total is kernel + user and the busy part is
  that less idle. Adding all three overstates the denominator and reports a busy machine as calm.
- **`iowait` counts as idle** in `/proc/stat`. A core waiting on a disk is not doing work, and on
  an NVR writing several megabytes a second that is not a rounding error.

**Verified against a known load rather than against another reading**, because three tools
sampling a fluctuating host over three different windows disagree by a few points and prove
nothing. Six busy threads on a 24-processor box is +25 points:

| | host CPU |
|---|---|
| baseline | 10.9%, 10.6% |
| during six busy threads | 26.2% (ramping), **35.8%, 36.4%** |

10.7 + 25 = 35.7 against 35.8 observed. OpenTrueView's own column stayed at ~1% throughout, which is
the other half of the check: the two figures are independent, and the synthetic load correctly
belonged to neither.

**It is the same fault this file keeps recording, in the mildest possible form**: a number that is
correct, and is read as something else. Frames written that never decoded, decoders timed without
counting their output, a clock check about the wrong clock, a detector's score that says magnitude
and not place - and now a percentage with an unstated denominator. The remedy is the same every
time, which is to say what the number is of.

### What the recorder actually costs, measured 2026-08-21

Sampled per process over twenty seconds, with the recorder running and the wall open:

| | share of one core | of this 24-core host |
|---|---|---|
| **AnyDesk** | **63.6%** | 2.7% |
| OpenTrueView recorder | 22-26% | ~1.0% |
| the browser showing these pages | 10.9% | 0.5% |
| all fourteen ffmpeg detectors together | ~7% | 0.3% |
| **whole machine** | | **9%** |

**All of OpenTrueView is about 30% of one core, or 1.2% of this host** - and the largest consumer on
the box, by a factor of three over the recorder and a factor of five over everything else by
lifetime CPU, is **AnyDesk**. That is worth knowing rather than filing away: this host is
administered over remote desktop, AnyDesk's cost is proportional to how much of the screen is
changing, and the live wall is fourteen tiles of moving video. Watching the recorder is more
expensive than running it.

**There is a real burst, and it is at start-up.** Watched settling, twenty seconds apart:

```
  cpu   55% → 33% → 30% → 22% → 23% → 21%      (share of one core)
  ffmpeg 14 →  14 →   9 →   9 →   9 →   9
  memory                    1169 MB → 637 MB
```

All fourteen pixel detectors start at once and the trigger audit then stands down the ones whose
cameras have a working detector of their own. About double the steady cost for a minute or two,
which matches what the twelve-hour soak measured, and it is the thing anybody would describe as a
spike.

**Nothing here is worth optimising, and that is the finding.** The steady 22% is the job - 28 RTSP
sessions, ~7 MB/s of RTP depacketised, fourteen pre-roll buffers holding ten seconds of main stream
each, and fMP4 writing. The detectors are 7% of a core between them, so even removing detection
entirely would reclaim a third of one core out of twenty-four.

One genuine inefficiency was found and **deliberately not fixed**: the frame-rate repair earlier the
same day moved decimation out of FFmpeg into C#, so FFmpeg now scales every decoded frame rather
than one in five on the faster cameras. `-use_wallclock_as_timestamps 1` was verified to fix that
properly on a live pipe - 100 frames from 25 seconds of cam-25, exactly 4 fps - but all fourteen
decoders together are 7% of one core, so the recoverable amount is around 2%, against a change to a
detection path that had only just started working correctly. Written down rather than done, in case
a future site runs this on something much smaller.

### Sampled whether or not anybody is looking

`MachineMonitor` runs on a ten-second timer in the web app and keeps an hour — 360 points of nine
numbers, which is nothing. That is deliberate and it is the whole difference between a monitor and
a readout: **everything the soak established is a statement about a trend**, and if the page
sampled only while somebody had it open, the answer to *"was it doing that an hour ago"* would
always be "nobody knows". The tiles carry sparklines because flat-or-climbing is the only question
being asked of those numbers.

Longer than an hour belongs to `machine --watch`, or to a real time-series store if this ever needs
one — and the honest position is that a fourteen-camera property does not.

**Admin only**, for the same reason `/api/volumes` is: it describes the machine rather than the
footage, and it names every process and every established connection on it.

### Measured on this host

```
  MPMS-CAM   Microsoft Windows 10.0.26200
    24 processors, memory 11.7 GB of 63.8 GB used

    time      cpu%    working   private  handles  threads  ffmpeg  conns  free GB
    13:42:36    0.4%    112 MB    46 MB      860       55       0     52     1648
    13:42:56    0.0%    116 MB    48 MB      863       56       0     52     1648
    13:43:00    1.2%    115 MB    48 MB      864       56       0     52     1648
```

Flat handles, flat threads, flat connections — the same shape the soak reported over twelve hours,
now visible in thirty seconds and without a harness.

## Recording audio

Built 2026-08-21, the last item of code on the backlog. `AudioDepacketiser.cs`, a second track in
`Fmp4Writer`, a per-camera opt-in, and a line on the settings page saying what it means.

**The backlog said G.711 is trivial and carries no codec-licensing question, which is true of ten
cameras and false of four.** Surveyed on the wire rather than from ONVIF, because several of these
cameras return a fully populated `AudioEncoderConfiguration` and send no audio media section at
all. What each camera offers is now stored in `opentrueview.json` as `audio`, read at `config add` and
`config rescan`: **eleven of fourteen offer audio on their record stream**, and `.21`, `.27` and
`.45` offer none, so the settings page can say "this would record silence" before somebody ticks a
box.

| | |
|---|---|
| G.711, both laws | ten cameras. The payload is the samples; a packet is an access unit |
| AAC under MPEG4-GENERIC | the four Reolinks. RFC 3640, and a different problem entirely |

**AAC needs the AU headers**: a 16-bit length **in bits**, then headers whose field widths come
from the fmtp line, then the units back to back, several per packet. `sizelength` is 13 in the
common case and is not guessable - read it wrongly and every unit boundary in the packet shifts.

### cam-23 declares a rate the standard says is something else

It advertises RTP payload type 0, which RFC 3551 fixes as PCMU at **8000 Hz**, and then says
`PCMU/16000` in its rtpmap. Its access units are **640 bytes** against cam-17's 320 for the same
40 ms - exactly double, which is what 16 kHz looks like.

A reader following the standard rather than the camera records that camera at half speed with
every other number still looking right. The rtpmap wins, and it is the same rule this fleet has
now paid for five times: **what the camera says it is about to send beats what a table says it
must be.** Pinned by the self-test from that camera's own SDP shape.

### What the file has to get right, all of it silent when wrong

- **The audio mdhd timescale is the sampling rate**, not the video timescale. At 90000 an 8 kHz
  track plays eleven times too fast and the file looks entirely normal.
- **Both `trex` boxes are required.** A track with trafs and no trex is the audio version of
  omitting `mvex`: the file opens, the video plays, the sound is ignored.
- **Two trafs share one `mdat`**, so the second data_offset is the first plus however many bytes
  of video went in front. Wrong, and the audio track reads video bytes as sound.
- **`esds` writes its descriptor lengths as variable-length integers**, as the spec asks. Every
  AAC config on this fleet fits in one byte, so a fixed byte would be correct here and wrong on
  the first camera that sends a longer one.

**Audio reaches back with the pre-roll.** A clip whose pictures start ten seconds before the
trigger and whose sound starts at the trigger is a clip where somebody speaks and the words land
under the wrong footage. Where the two buffers do not begin together - and they never quite do,
because the video pre-roll snaps to a keyframe - the audio track simply starts later, through
`tfdt`. Nothing is invented and no silence is fabricated.

### Verified on three codecs

| Camera | File | Video | Audio |
|---|---|---|---|
| cam-17 | hevc 4096x1944 + **pcm_mulaw** 8000 | 109.708s | 109.760s |
| cam-24 | hevc 2688x1520 + **pcm_alaw** 8000 | 89.814s | 89.805s |
| cam-20 | h264 3072x1728 + **aac** 16000 | 48.211s | 48.933s |

cam-17 decodes with **zero errors**. The check that catches the worst failure is the level: mean
**-25.9 dB** with a peak of **-1.7 dB**. Video bytes read as mu-law would sit near 0 dB and flat -
that is a room with sound in it, not a track pointed at the wrong offset.

### And it broke a camera, which is why it was run

Finding the audio track meant a second `DESCRIBE` - **after `SETUP`**. Dahua enforces the RTSP
state machine and answers `455 Method Not Valid in This State`, then again after every reconnect:
cam-24 recorded **nothing at all**, five restarts, no clips. The D80A and the Reolinks do not
enforce it, so the fault was invisible on two of the three cameras it had been tested against and
total on the third. Described once and kept, now.

**The SSRC lock also had to become per channel.** One source per connection was right while a
session carried one track; a second track means two entirely legitimate sources on one socket, so
a single lock would have dropped every packet of whichever arrived second - and which one that was
would depend on timing. Verified by measuring video with and without audio on cam-24: 119 frames,
8.0 fps, GOP 2.00s, identical to the decimal both ways.

### Off, and with no site default

Per camera, defaulting to false, and **deliberately not routed through the site-defaults mechanism
every other override uses**. Several states are two-party consent: a camera over a lobby desk and a
camera over a car park are not the same decision, and a site default is exactly how one decision
gets made once and inherited fourteen times. The settings page says that next to the box.

## Controlling the recorder

Built 2026-08-21. `RecorderControl.cs`, two admin endpoints, and a panel at the top of
`/machine.html`. Until this there was no way to start or stop the recorder except a console on the
NVR, which is the gap behind "how do I know it is running". Knowing is the REC / watching /
not-recording indicator; controlling is here.

**Stopping is a request, not a kill.** The recorder holds open clips - up to ten minutes of one,
because motion merges - and writes each sidecar when the clip closes. Terminate it and the footage
survives, because fragmented MP4 is playable when truncated, but the index entry saying when the
trigger fired is never written. **Measured twice on the same day**: a hard kill left **7 clips with
no index entry**; the graceful stop, asked for while 6 were open, left **none**.

`recorder.stop` beside the config, checked every second, cleared when a recorder starts - so a stop
left behind by a previous run cannot shut down the next one the instant it comes up, which would be
indistinguishable from a recorder that refuses to start.

**Starting is a detached process, deliberately not a child.** A recorder spawned as a child of the
web app dies when the web app restarts, and the web app is the thing somebody restarts to change a
port. It refuses when one is already running: two recorders on one fleet is two RTSP sessions per
camera per tier, two sets of clips in one directory and two heartbeats overwriting each other, and
nothing about the result would look obviously wrong.

**On the machine page rather than the wall**, because the wall is for watching and a Stop button
beside fourteen live pictures is one somebody eventually presses while looking at something else.
Both actions are logged.

## Coming back after a reboot

Built 2026-08-21, and it is next-step 8 - the last item on that list that was code rather than a
decision or a measurement. `Autostart.cs` and `AutostartCommand.cs` in the recorder, three admin
endpoints, and a second half to the recorder card on `/machine.html`.

```
autostart                            does the recorder come back after a reboot?
autostart --install [--at-logon]     make it
autostart --remove                   stop it coming back
```

Until this, the recorder was a process somebody started. There was a panel to start and stop it,
a heartbeat saying whether it was running and a light in the menu bar showing that - and none of
it survived a power cut. **The gap was never "how do I start the recorder"; it was that nothing
started it when nobody was there.**

### The account is the whole problem, and it is not the trigger

The obvious shape is a scheduled task with a start-up trigger. That runs before anybody logs in,
which on Windows means it runs as **SYSTEM** - and **every one of this fleet's fourteen camera
passwords is `dpapi-user`**, wrapped to the `MPMS-CAM\Camera` account's own master key, which
SYSTEM does not have. Including the four Reolinks, whose password is genuinely *empty* and was
encrypted anyway.

**What that install would look like is why it is a refusal rather than a warning**, and it is the
quietest failure shape this project has met yet:

| | |
|---|---|
| Task Scheduler | task created, runs at boot, exits 0x1 |
| The recorder | starts, skips all fourteen with `password unreadable`, prints *"Nothing left to record"* into a scheduled task's standard error, which is nowhere |
| The heartbeat | never written |
| The light in the menu bar | **grey - exactly as it is now** |

So somebody installs it, reboots, sees the same grey light they saw before, and has no reason at
all to think the install failed. Nothing is red, nothing is logged, and the only trace is a
`Last Run Result` column in a dialog nobody opens.

**Measured, not reasoned - the consequence half.** A scratch copy of the live config with the
password blobs replaced by bytes this account cannot open, run against a scratch footage root:
fourteen `skip cam-NN: password unreadable`, `Nothing left to record.`, **exit 1, and no
`recorder.json` written**. That is the state above, reproduced.

~~**The scoping half is DPAPI's documented behaviour and was not measured here**~~ - **it was
measured on 2026-08-22, and both directions hold.** With the passwords moved to `dpapi-machine`,
an elevated console installed the boot entry and `schtasks /run` started it: the recorder came up
as **SYSTEM** and armed **all fourteen cameras**, which is fourteen machine-scoped secrets opening
under an account that is not the one that wrote them. Against the user-scoped run above - fourteen
skips and no heartbeat - that is the claim confirmed from both ends rather than argued.

The task's principal reads back `UserId SYSTEM, LogonType ServiceAccount, RunLevel Highest`, and
the process it starts cannot have its path read from an ordinary token, which is what a
SYSTEM-owned process looks like from outside.

**A correction that came out of trying to measure it.** The first attempt flipped the scratch
config's `enc` from `dpapi-user` to `dpapi-machine` and expected decryption to fail. It did not -
all fourteen opened and the recorder planned the whole fleet. **`CryptUnprotectData` ignores the
`CRYPTPROTECT_LOCAL_MACHINE` flag**: the blob itself records its scope, so on the read path
`Secret.Enc` chooses only which of two remediation messages to print. That makes the field the
config's own *record* of how a secret was written, and nothing re-derives it - so
`AccountBoundCameras` trusts it, and a config whose `enc` said one thing about a blob written the
other way would be believed. `config passwd --machine` is what keeps it true.

### So there are two installs, and the tool refuses to choose

```
                        at start-up                  at log on
  comes back            immediately, no logon        when somebody signs in
  runs as               SYSTEM                       MPMS-CAM\Camera
  camera passwords      14 of 14 UNREADABLE          all 14 fine
  needs                 an administrator prompt      nothing
```

Both are printed, neither is recommended. The difference between them is whether this site
re-encodes fourteen camera passwords to a scope **any process on this host can read** - which is a
decision about how the site holds its credentials, and is the site's the same way a detection zone
and a motion threshold are. What the tool does is put the cost of each on the screen.

`autostart --install` therefore **refuses** on this fleet and names the fourteen cameras and both
ways forward. `--at-logon` installs without elevation and is the honest compromise: the recorder
comes back when somebody signs in, which is weaker than "after a power cut" and is not nothing.

### The second refusal: an entry cannot carry `OPENTRUEVIEW_CONFIG`

Task Scheduler has no way to set an environment variable - there is no field for it in the task
XML and no `schtasks` switch. So the entry cannot pin the config the way
`Environment=OPENTRUEVIEW_CONFIG=` does in the systemd unit. What it *can* pin is a **working
directory**, and an install directory with no `opentrueview.json` in it makes rules one and two of the
resolution order fall through to the installed path. That is the pin, expressed the only way that
surface can express it.

Which means installing from a scratch environment would arm **the live fleet** while somebody
believed they were arming the scratch one. So that is refused too, with both paths printed. A
fourth resolution rule - a `--config` flag on `run` - was considered and rejected: the whole Paths
section rests on three ordered rules and `config path` answering them, and a fourth way in is a
fourth thing that can disagree.

### Four Task Scheduler defaults that are wrong for a recorder

The task is registered from XML rather than assembled from `schtasks` switches, because the
settings that decide whether this survives a month have no switch at all:

| | default | here | why |
|---|---|---|---|
| `ExecutionTimeLimit` | **three days** | `PT0S` | Task Scheduler *stops* the task after it. A recorder installed with a bare `schtasks /create` records the property for three days and then stops, on a timer, with nothing anywhere saying why |
| `StopIfGoingOnBatteries` | true | false | an NVR on a UPS is "on battery" the moment the mains flickers, so the default turns the thing bought to keep it recording into the thing that stops it |
| `DisallowStartIfOnBatteries` | true | false | same, at boot |
| `MultipleInstancesPolicy` | ignore-new is not the default | `IgnoreNew` | pressing Run in Task Scheduler while one is going would otherwise be two recorders on one fleet - which `RecorderControl.Start` already refuses for the same reasons |

Plus `RestartOnFailure` three times at a minute, which is the outer supervisor matching the unit
file's `Restart=always`, and a 30-second trigger delay standing in for
`After=network-online.target` - not load-bearing, since the recorder retries a camera it cannot
reach, but it keeps fourteen failures out of the log of every boot.

**The readback is not the string that was written.** Registering the principal `MPMS-CAM\Camera`
reads back as `S-1-5-21-1810292657-1622978294-615905392-1001`, while the *trigger's* own `UserId`
in the same file stays as the name. A report that echoed what it read would answer "who does this
run as" with a SID. Same rule as everywhere else on this project: **read it back, and do not trust
what you sent.** `RunLevel` also vanishes when it is the default, which is fine and is why the
armed test is the trigger rather than the whole document matching.

### It installs on Windows and reports on Linux, deliberately

A scheduled task is something this process can create, read back and remove, and all three have
been exercised here. A systemd unit needs root and a file copied into `/etc/systemd/system`, and
the only Linux on this project is a WSL distro that **does not run systemd at all** - so an
installer for it could be written and could not be tried. That is exactly how `deploy/systemd/`
came to hold four units nobody has ever loaded, and writing a second untested thing on top of them
is not the answer to the first.

So off Windows `autostart` reads `systemctl is-enabled` and hands over the three commands from
`deploy/systemd/README.md`. Same shape `HostFirewall` settled on, for the same reason: it never
claims something is running that it has not read. `Manager()` detects systemd by the existence of
`/run/systemd/system` rather than by running `systemctl`, because that binary is in a directory a
service user's PATH omits - the same trap that would have had `HostFirewall` reporting "no
firewall" on a host that has one.

### What it also reports, and one note it will always give this site

An entry can be present and useless in five ways, and each is read off the definition rather than
assumed: switched off, no trigger at all, an `ExecutionTimeLimit` somebody else set, stopping on
battery, and **pointing at an executable that is no longer there**. That last one is what a task
left behind after an install moved looks like, and Task Scheduler calls it healthy until the day
it runs.

There is a sixth that is a note rather than a fault: **the entry points into a build output
directory.** When this was written that was not hypothetical - the live recorder was
`OpenTrueView.Web\bin\Debug\net10.0\OpenTrueView.Probe.exe`, started from the site's own interface, and
it is why the install moved to Program Files later the same day. It is a note and not a refusal
because refusing would have refused the install this site actually had at the time. The coupling
runs both ways and bit this session: **`dotnet build` on the solution
fails while the recorder is running**, because the running recorder holds `OpenTrueView.Probe.dll`
open in the web app's output directory. Building `OpenTrueView.Probe` alone works, and
`dotnet build OpenTrueView.Web -o <scratch>` is how the web app was built and driven without stopping
anything the site is using.

### Verified

On this host, non-elevated, with the site's own recorder left running throughout:

| | |
|---|---|
| Install, read back, remove | at log on, from the CLI **and** from the page - task created, trigger and principal correct, all four settings landed, gone afterwards |
| The four settings | read out of the registered XML: `PT0S`, both battery flags false, `IgnoreNew`, `RestartOnFailure 3 x PT1M` |
| Rule two, in practice | an entry installed beside a `opentrueview.json` correctly reported *that* config rather than the installed path |
| Refusal: account-bound | all fourteen named, both remedies given, exit 1 |
| Refusal: config mismatch | both paths printed, exit 1 |
| The consequence it refuses over | fourteen skips, `Nothing left to record.`, exit 1, no heartbeat |
| Self-test | **508 checks**, up from 486 |

**Nothing on the live installation changed.** `opentrueview.json` was last written at 20:47, before
this session; no footage was written into `V:`; the recorder ran throughout. Two entries *are* in
the live event log - `autostart-changed` at 22:12 and 22:14 - and they are **correct and stay**:
an entry really was installed on this host and really was removed. That is the opposite of the
self-test's fabricated `certificate-replaced` entries, which recorded something that never
happened.

**The running web app predates this**, so the panel is not on the site's own machine page until
somebody restarts `OpenTrueView.Web`. The CLI is available now.

### Arming the web app, and three ways it looked like it had failed

Done 2026-08-22, asked for straight after the recorder. `autostart` now takes `--web` and reports
both entries; they are **separate tasks on purpose**, because folding them into one switch would
mean a site that wanted the recording guarantee had to accept an HTTP server starting with it.

**The check that mattered was made before installing anything, and it was not the obvious one.**
The recorder reads camera passwords; the web app does not. What it reads is `users.json` and
`web-cert.pfx`, and `SecureFile.Harden` took those down to **owner plus Administrators** - and
**SYSTEM is neither of those**. So a start-up entry would have started, bound its port, found no
accounts it could read, and offered to create a first administrator on a site that already has
one. Nothing about that looks broken, which is the whole reason it is a refusal.

`SecureFile.Harden` now grants SYSTEM as well, and **that is not a weakening**: SYSTEM holds
`SeBackupPrivilege` and can take ownership of anything on this host, so the ACL never excluded it
- what it keeps out is other ordinary accounts, unchanged. Worth noting `ReadableByOthers` has
always counted **three** rules as normal, naming exactly *owner, Administrators and SYSTEM*. The
reader had been describing an intent the writer never implemented. It is `autostart --grant-system`
rather than a silent step inside the install, because widening who can read a file of password
verifiers should be something somebody typed.

### Denied is not absent

**The install worked and this tool said it had not.** Three separate things hid a correct
deployment, and every one of them is a shape this file already warns about:

| | |
|---|---|
| The success message | hardcoded to *"The recorder starts…"* whichever entry it installed - true about the wrong thing |
| `schtasks /query` | answers **Access is denied** for a task created from an elevated console, and the code read that as *not installed* - so `autostart` reported **after a reboot: NO** about an entry that was armed and running |
| `schtasks /run` | prints `SUCCESS: Attempted to run…` **without checking the task exists**, so it confirmed nothing |

The middle one is the real defect and it is the mirror of the rule `HostFirewall` follows: that
one refuses to claim a port is open, and this one claimed a task was absent because it was not
allowed to look. `AutostartReport.Unreadable` is a third state now - *"CANNOT TELL - the entry is
there and unreadable from here"* - the install buttons are hidden in that state so nobody installs
a second entry over one they cannot see, and `Remove` no longer refuses on it, since the delete
may well work where the query did not. `Autostart.Denied` is pinned three ways, including that a
zero exit code is never a denial whatever the text says.

**The asymmetry is what made it baffling.** `OpenTrueView recorder` reads back perfectly and
`OpenTrueView web` does not, from the same console - because the recorder entry was first created
*without* elevation and later overwritten with `/f`, and an overwrite keeps the original security
descriptor. Two identical-looking entries, one readable and one not.

**It also cost a wrong diagnosis out loud**, which is worth recording: the access-denied branch
swallowed what `schtasks` had actually said and asserted *"creating one needs an elevated
console"*. That is true of a start-up entry and false of a log-on one, so it sent the search off
towards privilege when the answer was in the message it had thrown away. It prints what the tool
said now, under both headings. **A message that explains an error it has not read will eventually
explain the wrong error.**

### The reboot

Done 2026-08-22 at the site's instruction, and it is the only thing that could close this. Every
check before it tested the *action* - `schtasks /run` starts the same process the trigger would.
None of them tested the **trigger**, and none could say whether SYSTEM reads a machine-scoped
DPAPI secret before any user profile is loaded.

```
  boot                                        09:14:40
  recorder and web app started                09:15:23   43s after boot
  explorer.exe - the interactive session      09:16:43   123s after boot
```

**Both services were running eighty seconds before a desktop existed.** That is the whole claim,
and the ordering is what proves it: nothing about a logon had happened yet. Both processes refuse
an owner query, which is what SYSTEM ownership looks like from a standard token.

They came back working rather than merely running:

| | |
|---|---|
| Cameras armed | **14 of 14** - fourteen machine-scoped secrets opening for SYSTEM pre-logon |
| The web app | serving, and `setupAvailable: false` - it read `users.json` rather than concluding there were none |
| Recording | clips at 09:18:00, 09:18:03, 09:19:42 |
| The 30s trigger delay | enough for the camera VLAN; no camera was skipped for being unreachable |

**The recorder was stopped gracefully before the reboot rather than left to the shutdown.** This
file already records what a hard kill costs - seven clips with no index entry - and a reboot is a
hard kill with a longer fuse. Checked afterwards: of the forty newest clips every one has its
sidecar except the one that was open at the time, which is the documented state and not a
casualty.

**Blue Iris went down with it**, so for the boot window the property was recorded by nothing at
all. That gap is unavoidable - a boot trigger can only be tested by booting - and it is worth
knowing before anybody does this again casually.

### Two things about verifying this, both mine

**The zero-warning bar was broken and reported as clean.** `SecureFile.ReadableBySystem` produced
five CA1416 warnings - the analyser cannot follow an `OperatingSystem.IsWindows()` guard into a
LINQ lambda - and it went unnoticed because the build was being checked with a grep for `error`.
The publish output in a hand-run console is what surfaced it. The Windows half is its own
`[SupportedOSPlatform]` method now, and the check is for warnings as well as errors.

**And `Get-Process().Path` is not an ownership test.** Reading it fails for a SYSTEM-owned process
*sometimes*, which made it look briefly as though the two services were running as the wrong
account. `Win32_Process.GetOwner` returning **ReturnValue 2** is the reliable signal, and it
confirms both are SYSTEM. A check that is usually right is worse than no check when the question
is which account something runs as.

### Moving fourteen passwords without typing one

Built 2026-08-22, because arming the boot entry needed it and the only way to do it was wrong.

```
config passwd <camera|all> --rescope machine|user   [--apply]
```

**`config passwd --machine` re-encrypts, and it asks for the password to do it.** Fourteen times,
that is fourteen chances to mistype a credential, and it puts a password back through a keyboard
and a shell history purely to change *how it is wrapped*. The value is not changing at all.

So `--rescope` decrypts under the scope the secret has and re-encrypts under the scope asked for,
inside one process. **The plaintext is never prompted for, never printed, never an argument.**
It is a dry run until `--apply`, because widening fourteen credentials is exactly the sort of
thing to see listed first, and it goes both ways so a site that changes its mind is not hunting
for passwords.

Three refusals in it, all in the direction of not losing a secret: a password that **will not
open** under this account is left exactly as it was and named; `env` is left alone, because a
vault-injected variable is a deliberate arrangement and not a DPAPI blob to reinterpret; and
`plain` is left alone for the same reason.

### Ten moved, not fourteen - and that is right

The run reported **10 to `dpapi-machine`** and four to `plain`, which looks like a partial failure
and is not. `Secret.Protect("")` has always returned `plain`, on every platform, because there is
nothing in an empty string to protect - and the four Reolinks' password is *genuinely empty*. They
had been holding a DPAPI blob wrapping nothing.

It does not weaken what this file said yesterday: all fourteen really were `dpapi-user`, and
SYSTEM really would have failed on all fourteen, because a blob wrapping an empty string is still
a blob only one account can open. What is new is that four of them were encrypting nothing at all.
Pinned by the self-test, because *"10 machine, 4 plain"* reads as something having gone wrong
until somebody knows why.

**The whole edit was 28 lines** against the backup - fourteen `enc` values, nothing else - and the
config was backed up first as `opentrueview.json.backup-20260822-081214`.

### Where it is installed, and why that mattered on 2026-08-22

**Both live processes ran out of `OpenTrueView.Web\bin\Debug\net10.0\`** — the recorder started from
the site's own interface, so it inherited that path. Two consequences, and the second is the one
that got this moved:

- The autostart panel flagged it as a note: an entry pointing into build output is one that a
  clean or a rebuild moves the ground under.
- **`dotnet build` on the solution failed**, because the running recorder holds `OpenTrueView.Probe.dll`
  open in the web app's output directory. Not a compile error — MSB3021, a file copy. Both
  projects built individually the whole time, which is what made it look like a code problem when
  it was a deployment one.

So both are published Release to **`C:\Program Files\OpenTrueView`** and started from there, and the
solution builds.

**It went there in two steps and the intermediate one is worth knowing about**, because a fresh
session will find `C:\CamWatch` in the git history and not on disk. The move was made first to
`C:\CamWatch`, which needs no elevation — and that is exactly what was wrong with it: an install
directory this account can write to is one that anything running as this account can replace the
recorder binary in. The site asked for the protected location the same day, so an elevated
console created `C:\Program Files\OpenTrueView`, the verified bits were **copied** rather than
re-published into it, and `C:\CamWatch` was deleted.

Copied rather than re-published on purpose: the bits at that point were the ones already running
and already checked, and re-publishing inside an elevated shell would have introduced a fresh
build nobody had looked at into the one step that could not easily be undone. The elevated console
did the privileged part and nothing else — the processes are started unprivileged, because a
recorder has no business holding administrator rights.

**Two costs, both worth stating plainly:**

- **Every deploy now needs an elevated console.** `dotnet publish -o "C:\Program Files\OpenTrueView"`
  from an ordinary prompt fails on permissions.
- **Updating still needs the processes stopped**, which is not a defect however identical it looks
  to the bug this whole move fixed: you cannot overwrite a running program. The difference is that
  it is now a deploy step somebody chooses, rather than an ordinary build blocked by an unrelated
  process.

**Nothing in the install is written to at runtime**, which is what makes a read-only install safe
here and what made the move a straight copy rather than a permissions exercise: the config,
accounts, certificate, event log, clock history and decode verdict all resolve *beside*
`opentrueview.json` in `ProgramData`, and the footage is on `V:`. That invariant has been load-bearing
three times now — it is what lets `OPENTRUEVIEW_CONFIG` aim a whole scratch site, what let the Linux
port keep `/etc` and `/var/lib` apart, and what lets this directory be one nobody can write to.

**And the autostart entry had to be re-pointed**, because a scheduled task stores an absolute path
and the old one named `C:\CamWatch\CamWatch.Probe.exe`. One `autostart --install --at-logon` run
*from the new location* does it, since the entry is built from the executable beside whatever
installs it. Left alone it would have been the fault the report already checks for — *"it would
run X, and there is nothing there"* — which Task Scheduler calls a healthy task until the morning
it runs.

**And a recorder started from a console dies with it.** CLAUDE.md has said this since the panel
was built and it was re-confirmed by walking into it: one spawned with PowerShell's
`Start-Process` armed all fourteen cameras, wrote its heartbeat, and then **shut down cleanly** a
minute later when that console closed — cleanly, so the heartbeat was removed and it read exactly
like a deliberate stop. `schtasks /run "OpenTrueView recorder"` is the detached way from a shell, and
it is also the honest end-to-end test of the entry: the recorder it starts is the one a log on
would start, and it decrypted all fourteen `dpapi-user` passwords, which is the at-logon
arrangement working against the real fleet rather than against an argument.

### The controls moved to the settings page

Asked for the same day: *at login by default but in settings page there should be the option for
running as a service.* Both halves done.

**The choice lives on `/settings.html` now** — a card with three buttons, *When I log on*, *As a
service, at boot*, and *Not at all*. That is the right home and the machine page was the wrong
one: how the recorder starts is a **standing decision about how the site is run**, like retention
and the footage root, not a reading of what the host is doing this second. The machine page keeps
a one-line readout and a link, because "would this come back" is a fact about the host and belongs
on the page somebody already goes to for those.

**"As a service" is what it is called and not quite what it is**, so the explanation says so: it
is a scheduled task with a start-up trigger, **not an entry in `services.msc`**, and somebody
looking for it there will not find it. That is the kind of near-miss this file keeps recording,
so it is written down next to the word rather than left to be discovered.

Two things fell out of building it, both the same shape as the label fault above:

- **The refusal named buttons that no longer exist.** It said *press "Start it when I log on"*,
  which was the machine page's label. Fixed to the settings page's own wording. That is now three
  times in two days that a message has pointed at a control by a name the page does not use, which
  is worth a rule: **quote the label, and go and read it.**
- **The panel used `.note`, `.alarm`, `.lead` and `.kv` on a page that defines none of them.**
  Exactly the fault this file already records three times over — a class that means "styled like
  the rest of the site" and silently means nothing on the page that never said what it is. Caught
  before it shipped this time, by looking for the definitions rather than assuming; the panel uses
  the settings page's own `msg()` helper instead.

### A field that was right about the wrong question

`ConfigTheEntryWouldUse()` answers *"what config would an entry installed from here resolve"*, and
it was being displayed beside *"runs as"* and *"runs"*, which describe **an entry that already
exists**. Those are different questions with the same answer on any ordinary install — and
different answers the moment the process reading the report lives somewhere else.

Found by driving the panel from a scratch site: it reported the installed entry using the scratch
config, when the entry points at `C:\CamWatch` and would resolve `C:\ProgramData`. Now
`AutostartReport.Config` is derived from **the entry's own executable** via `Autostart.ConfigFor`,
and two self-test checks pin it.

It is the smallest possible instance of the thing this file is mostly about: *a number that is
correct, and is read as the answer to a question it was not asked* — and it was invisible on every
install where it did not matter, which is to say invisible everywhere except while somebody was
looking at it hardest.

### And the backtick trap caught me, in the same file, one session later

CLAUDE.md already records a `data-info` explanation containing backticks ending the JavaScript
template literal the camera cards are built in, so the settings page rendered **no cameras at
all**. Adding an explanation to the password field's *service account* tick-box did it again -
`SyntaxError: Unexpected identifier 'After'`, zero cards - and it was found the same way, by
opening the page and counting what loaded rather than by reading.

Twice in the same file in consecutive sessions makes it a rule rather than an anecdote: **no
backticks in a `data-info` on the settings page.** There is an HTML comment saying so beside the
one that caused it. It is also worth knowing that the *first* symptom is not the attribute - it is
a syntax error naming a word from the middle of the prose, one layer removed from anything that
looks like markup.

**And the message that panel gives had the same fault in a milder form.** The refusal written for
the console tells somebody to run `config passwd <camera> --machine`, which is no use to anybody
reading it in a browser. `Blockers` now takes `atAConsole`, and **only the remedy changes, never
the judgement** - the page says to tick *service account* on the Settings page and names the
control exactly as that page labels it, which is a detail that was wrong first time round and was
caught by going and looking at the label. Same rule as `Executable.cs` spelling a command per
platform, and `HostFirewall.AllowCommand` spelling one rule in four dialects.

## The one I did to myself, and why the check did not catch it

Worth its own section because it is the sharpest instance in this file of a check passing for the
wrong reason, and the mistake was mine rather than a camera's.

Editing `index.html` with `perl -0pi -e` and a `\x{2014}` escape put perl into character semantics
for the whole file, so every byte it wrote back was re-encoded and existing UTF-8 went round the
loop a second time. `C2 B7` became `C3 82 C2 B7`, and the status line that read `·` started reading
`Â·`. Five characters, in one file, unnoticed for two commits.

Perl said so, in four words - **"Wide character in print"** - and it is the only sign there is.

**The check I ran to be safe was `iconv -f UTF-8 -t UTF-8`, and it came back clean.** Double-encoded
UTF-8 *is* valid UTF-8; it just says different characters. A validity check cannot see a mojibake
bug, and I took it as proof of something it does not test. That is the same shape as every finding
in the table above, applied to my own tooling.

Repaired by undoing exactly one encoding layer, and verified by **counting characters against the
last good commit** rather than by looking at it: 7 middle dots and 3 multiplication signs, matching
the file before it broke, plus the one em dash the edit meant to add.

Use the raw bytes - `\xe2\x80\x94` - in a byte-mode perl substitution, or pass `-CSD`. Not `\x{}`.

### And the repair was incomplete, which nobody noticed for two days

Found 2026-08-21 while answering an unrelated question about the machine page. **Nine more
double-encoded characters were still live in `index.html`** - seven em dashes and two ellipses -
so the first line of the wall's own footer had been reading `H.264 â€" the camera's own bytes`
to anybody who scrolled down.

The count above is why. It verified **middle dots and multiplication signs**, because those are
the characters that had visibly broken, and the em dashes in the same file went round the same
encoding loop unexamined. *A check aimed at the symptom that was noticed passes while the rest
of the damage sits beside it.* The honest check is the one that asks for **zero** of the damaged
byte sequence in the whole repository, not the right number of the characters somebody spotted:

```
grep -rcP '\xc3\xa2\xc2\x80|\xc3\x82\xc2' --include=*.html --include=*.js --include=*.cs .
```

Two hits today: this file, in the paragraph above describing the bug, and nothing else. The
repair was verified the same way as the first one and by arithmetic as well - 1 good em dash plus
7 damaged is the 8 there are now, 0 plus 2 is 2, and the file lost exactly 27 bytes, which is
nine characters at three bytes saved each.

## Operational cautions

- Use CMR surveillance drives (WD Purple, Seagate Skyhawk). Consumer SMR drives fail under
  sustained multi-stream writes, and it presents as random dropped segments.
- NTP every camera, or timestamps will not line up when reconstructing an incident across
  several angles.
- **Audio off by default, per-camera opt-in.** Several states are two-party consent for
  audio; it is a larger legal exposure than video.
- Set retention deliberately. Holding 90 days when the written policy says 30 is a
  discovery problem if there is ever litigation.
- NDAA §889 bans Hikvision and Dahua gear at any property with federal funding or a
  government tenant, regardless of how it is viewed. **Assessed 2026-08-18: not applicable
  to this property** (no federal funding, no government tenant). Re-check if the tenant mix
  changes. Note the fleet is not uniform: 5 Hikvision-family and 5 Dahua-family units are in
  scope of the ban, but the 4 Reolinks (.20 .25 .31 .32) are not, so a partial remediation is
  possible if the tenancy ever changes.
