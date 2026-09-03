# Open True View — brief for the phone app

**For the AI building the app.** You are working outside this repository and will not see the
server source, so this file is the contract rather than a summary of one. Everything below is
either read off the server code or measured against the running system; where something is
reasoned rather than measured, it says so.

**Moving a camera has a file of its own: [`PHONE-APP-PTZ.md`](PHONE-APP-PTZ.md).** §8b below is the
short version and that is the long one — the four endpoints, the power setting, the two fleet facts
that will otherwise make you build the wrong control, and what to draw. Read it before writing any
movement code.

```
  server commit      b06e935, 2026-08-25 (plus in-flight work that does not touch this surface)
  live install       b03a54f, C:\Program Files\OpenTrueView, recorder 14/14 armed and detecting
  the site           14 cameras, one property, one recorder, one web app
  the name it has    mpms.aptcams.com   (dynamic DNS, kept current by the recorder)
```

**Open True View is a self-hosted NVR.** A recorder watches each camera's substream for motion and
writes motion-triggered clips off the main stream; a web app serves a live wall and a clip archive
to browsers on the property network. The phone app is a third client, off the property, reaching
the same API through one forwarded router port.

---

## 1. The product decision that shapes the whole app

**One camera at a time. Never a grid.** This is the site's own instruction and it decides the
architecture rather than the styling:

> a list of camera icons, and one camera at a time. Tap a camera, then watch it live or look at
> its history. No index, and never several streams playing at once.

The camera picked is what defines every clip and every picture on screen after it.

**Do not port the web wall.** Its premise is fourteen things at once; the phone's is one thing at
a time. That is a different screen, not a narrower one. It is also right for measured reasons:

- All fourteen live tiles cost **9.1% of one core on the server** and one RTSP session per camera
  on a fleet already carrying up to five sessions each — and that is the cheap end. On the phone
  it would be fourteen decoders, fourteen sockets and a cellular link.
- One camera at a time keeps the cost of a viewer at exactly **one** RTSP session.

**The icon list is free.** `/api/clips` returns a `cameras[]` array with a `poster` clip id per
camera, computed from two directory listings and cached ten seconds server-side. **No camera
traffic at all.** Draw the picker from posters; do not open fourteen snapshot polls to build it.

The screen shape that follows:

```
  Cameras          list of 14, name + poster thumbnail, recording state at the top
    └─ Camera      one camera, full width
         ├─ Live   video, or stills — with a zoom that can pull the main stream
         └─ History  that camera's clips, newest first; a day picker; a clip player
```

---

## 2. Pairing: how the phone gets in

The site opens **Settings → Pairing** in a browser on the property, fills in an account, a label
and a role cap, and presses the button. It gets a QR code. The app scans it. That is the whole
handshake — the app never sees a username or a password.

### The payload is a wire contract, version 1, pinned byte for byte

```json
{"otv":1,"host":"mpms.aptcams.com","port":5443,"fp":"6F9C9677…5E592E","token":"otv_…"}
```

| field | meaning |
|---|---|
| `otv` | identifier **and** payload version. Refuse anything that is not `1`, and say why |
| `host` | bare hostname or address — no scheme, no port, no path. The DDNS name by preference |
| `port` | the TCP port the router forwards. HTTPS |
| `fp` | **SHA-256 of the site's certificate**, upper-case hex, **colons stripped** — 64 chars |
| `token` | a standing API credential. Sent as `Authorization: Bearer` on every request |

Base URL for everything afterwards: **`https://{host}:{port}`**

Store all four. The token is **shown exactly once** and is not recoverable — if the app loses it,
the site must revoke and pair again.

### The QR is minted by the button, never by opening the page

Consequence for you: a code is a live credential the moment it exists. If the user backs out
without scanning, the site should revoke it. Do not build any flow that assumes a QR can be
re-shown or re-scanned later.

---

## 3. TLS: you must pin, and the details are not the usual ones

The certificate is **self-signed by the NVR itself**. Nothing vouches for it. The system trust
store will reject it, and that is correct rather than a problem to work around.

**The fingerprint is the entire identity check.** Get this wrong and the pairing is decorative.

### Three specifics that will bite

**1. It is a certificate hash, not an SPKI pin.** `fp` is SHA-256 over the **whole DER-encoded
leaf certificate** — the value every browser's certificate viewer calls the SHA-256 fingerprint.
It is **not** the base64 SHA-256 of the SubjectPublicKeyInfo that OkHttp's `CertificatePinner` and
most iOS pinning tutorials use. Compute it yourself from the leaf's DER bytes.

```
  iOS       URLSessionDelegate → didReceive challenge → leaf certificate from the trust
            → SecCertificateCopyData → SHA256 → uppercase hex → compare to fp
  Android   custom X509TrustManager: chain[0].getEncoded() → SHA-256 → uppercase hex → compare
```

**2. The certificate does not name `mpms.aptcams.com`.** Measured on the live site today:

```
  subject   CN=MPMS-CAM, O=CamWatch
  names     localhost, MPMS-CAM, 192.168.20.19, ::1, 127.0.0.1
  SHA-256   6F:9C:96:77:ED:3F:28:3E:94:5A:9E:CA:D1:80:2A:45:C3:CE:36:1A:2D:C4:F3:80:E8:83:93:0D:CE:5E:59:2E
```

So **hostname verification will fail** against the DDNS name, before the pin is ever consulted.
The app must replace hostname verification with the pin — which is a *stronger* identity claim
than a name in a SAN list signed by nobody, and is safe **only if the pin is enforced strictly**.

> The failure mode to avoid is the common one: somebody disables hostname verification to make it
> work, and the pin check is lenient or quietly gets lost. Then the app trusts everything and
> looks fine. Write the pin check first, make it the only reason a connection is ever accepted,
> and test the mismatch path deliberately.

There is a server-side alternative worth raising with the site before you build — see §18.1.

**3. Renewal changes the fingerprint, and that un-pairs every phone.** The certificate lives two
years and is remade automatically 30 days before expiry, or whenever the host gains an address it
does not cover. When the pin does not match:

- **refuse the connection**, always;
- say *"this site's certificate has changed — pair again from the Settings page"*;
- **never** offer "trust anyway" or auto-accept the new one. A changed pin and a
  man-in-the-middle are the same observation, and the app cannot tell them apart.

---

## 4. Auth: the token, and what kills it

```
Authorization: Bearer otv_yEiE4eG2TU4xzPlLDK889qLoQ5HAnssBSJQqy-bkCSM
```

On **every** request, including the WebSocket upgrade. There is no cookie, no session, no refresh
and no expiry.

### The role is a cap, not a grant

The effective role is **the lesser of the token's cap and the account's current role**, read from
the store on every request. A token capped at `operator` on an account demoted to `viewer` becomes
a viewer token on its next request, with nothing separate to remember.

Call `GET /api/session` at launch and after any 403 — it reports the **principal's** role, which is
the capped one:

```json
{"signedIn":true,"name":"phone","role":"viewer",
 "can":{"hold":false,"probeFleet":false,"administer":false}}
```

**Drive the UI off `can`, not off an assumption.** A client shown "admin" while every admin call
answers 403 has been lied to in the reassuring direction.

Roles are ordered: `viewer < operator < admin`. A viewer token can watch and browse; **legal hold
and export need operator**; everything about running the site needs admin, and none of that belongs
in this app.

### What kills a token

| | |
|---|---|
| revoked on the Accounts tab, or `users token revoke` | dead on its next request |
| its account suspended, removed, or demoted | dead, or capped lower, on the next request |
| **a password change** | **does not touch it** — deliberately |

There is no renewal. A dead token means pairing again, and the app should say exactly that.

### 401 and 403 are different problems and must look different

- **401** — the credential was rejected, or the pin failed. Send the user to a "pair again"
  screen. **Do not retry in a loop.**
- **403** — authenticated fine, the role is not enough. That is a UI bug or a cap the site chose;
  say what is missing, do not re-authenticate.

> **Never retry a 401 on a timer.** The documented failure this protects against is a machine with
> a revoked token retrying forever from the same address as every healthy phone behind the property
> NAT. Back off, stop, and tell the user.

### The token goes on the WebSocket handshake too, and that decides your client

Live video, listening and talking are all WebSocket upgrades under `/api`, so they need the same
`Authorization: Bearer` header as everything else — and on the exposed binding a **cookie is
refused outright**, so the header is the only way in.

**This rules out a browser-based client for those three.** The browser `WebSocket` constructor
cannot set request headers; only a native client can. The wall gets away with cookies because it
is same-origin on the loopback binding, which is not the position your app is in.

Measured against an API-only binding, 2026-08-26:

```
  listen, with token          UPGRADED -> {"type":"ready","codec":"avc1.42001E,mp4a.40.2",
                                           "audio":{"codec":"aac","rate":16000,"channels":1}}
  listen, no token            UPGRADE REFUSED at the handshake
  talk,   with token          UPGRADED -> {"type":"ready","send":"pcm_s16le","rate":8000,
                                           "channels":1,"packetMs":20,"codec":"PCMU"}
  talk,   camera not switched on
                              UPGRADED -> {"type":"error", ... ,"fatal":true}
```

Note the last one: a **refusal arrives as a message on an upgraded socket**, not as a failed
handshake. Only a missing or bad credential is refused at the handshake itself. So a successful
upgrade is not success — read the first frame before deciding anything.

---

## 5. The exposed port serves the API and nothing else

The router forwards one port to a binding started with `--api-urls`. On that binding the server
serves **nothing but the token-checked API**. The rule has three clauses:

1. the path must be `/api` and below — `/apiary` does not count, and the match is
   case-insensitive both ways (`/API/clips` passes, `/Api/Session/SignIn` stays shut);
2. the request must carry a **Bearer credential that actually authenticated**;
3. four endpoints are shut **even to a valid token** — `/api/session/signin`,
   `/api/session/signout`, `/api/session/password`, `/api/setup`.

Everything else is a **uniform empty 401**: no body, no hint which rule it tripped.

**What this means for you:**

- There is no HTML on that port. No sign-in page, no first-run flow, nothing to fingerprint.
- **The app can never sign in with a username and password over the forwarded port.** The token is
  the only way in. Do not build a login screen.
- A valid session cookie is *also* refused there. Do not try to acquire one.

---

## 6. JSON conventions — read this before writing a single model

- **camelCase** property names throughout.
- **Null properties are omitted entirely.** The server serialises with
  `DefaultIgnoreCondition = WhenWritingNull`. Every optional field must be optional *with a
  default* in your models (Swift `Codable` optionals; kotlinx `@Serializable` with defaults), or
  decoding fails on a perfectly ordinary response.
- Timestamps are ISO 8601 **with the server's local offset**, e.g. `2026-08-25T14:03:11.234-07:00`.
  Parse the offset; do not assume UTC or the phone's zone.
- Durations are seconds as `double` unless the field name ends `Ms`.
- Errors are **not uniform**. Handle all three shapes:
  - `400` → `{"errors":["what is wrong","and this too"]}`
  - `401` on the API-only binding → **empty body, zero bytes**
  - `401`/`429` from a sign-in → `{"error":"…"}` *(you will not hit this — there is no sign-in)*
- `503` from a snapshot means *the camera is not answering right now*, not *no such camera*. A
  missing camera is `404`. Say different things about them.

---

## 7. The endpoints

Everything the app needs is `viewer`, except holds, export, **talking through a camera** and
**moving one**, which are `operator`. Those last two are the endpoints that put something into the
property rather than taking something out of it, and the role split is exactly that line.

**`/api/cameras/{id}/ptz/power` is the one exception to the rule below** that the app should not
touch camera writes: it is served at `operator` on purpose, so a paired phone can soften a camera
it is allowed to drive. Every other `/api/cameras/*` write stays admin.

| method | path | role | what |
|---|---|---|---|
| GET | `/api/session` | anon | who am I, effective role, `can` flags |
| GET | `/api/settings` | viewer | the camera inventory (redacted for viewers) |
| GET | `/api/recorder` | viewer | is anything recording — one bit plus counts |
| GET | `/api/recording` | viewer | per camera: writing / watching / not detecting |
| GET | `/api/cameras/{id}/snapshot` | viewer | a JPEG still |
| WS | `/api/cameras/{id}/live` | viewer | live video as fragmented MP4 — `?audio=true` adds sound |
| WS | `/api/cameras/{id}/talk` | **operator** | talk through the camera's speaker — see §8a |
| POST | `/api/cameras/{id}/ptz/move` | **operator** | one bounded nudge — see §8b |
| POST | `/api/cameras/{id}/ptz/preset` | **operator** | send it to one of its own saved positions |
| GET | `/api/cameras/{id}/ptz/power` | **operator** | how hard this camera's nudges push, 1–10 |
| POST | `/api/cameras/{id}/ptz/power` | **operator** | set that, or clear it back to the built-in |
| GET | `/api/clips` | viewer | the clip listing, and the poster strip |
| GET | `/api/clips/thumb` | viewer | one clip's thumbnail |
| GET | `/api/clips/video` | viewer | the clip, range-served |
| POST | `/api/clips/hold` | **operator** | place or release a legal hold |
| GET | `/api/footage/days` | viewer | which days a camera has footage, and what kind |
| GET | `/api/continuous` | viewer | one camera, one day: segments and clips on one timeline |
| GET | `/api/continuous/video` | viewer | a substream segment, range-served |
| GET | `/api/frames` | viewer | a run of JPEGs out of footage you cannot decode |
| GET | `/api/clock/{id}?at=` | viewer | what that camera's own clock read at that moment |
| POST | `/api/export/plan` | **operator** | what an export would contain, without making one |
| POST | `/api/export` | **operator** | make it, and hand back the MP4 |

Admin endpoints exist (`/api/machine`, `/api/users`, `/api/cameras/*` writes, `/api/ai`,
`/api/ddns`, `/api/autostart`, `/api/webserver`, `/api/pair`). **The phone app should not touch any
of them.** Running the site is the settings page's job; pair with a `viewer` or `operator` cap and
the question does not arise.

### `/api/settings` for a viewer

Deliberately redacted — the inventory needed to draw a picture, and nothing about how the site is
run. No storage root, no retention policy, no passwords in any form:

```json
{"configured":true,
 "cameras":[{"id":"cam-25","name":"SIDE PARKING","host":"192.168.20.25","enabled":true,
             "record":{"width":2560,"height":1440,"codec":"H264"},
             "view":{"width":640,"height":360,"codec":"H264"},
             "live":true,
             "listen":false,"talk":false,
             "ptz":true,"ptzPower":5}]}
```

`live` is the server's answer to *should this camera get a video socket or a stills poll* — it says
only whether the camera has a substream at all, not whether your device can decode it.

`listen`, `talk` and `ptz` say what this site has **switched on** for that camera — all three are
off by default and per camera. They are spelled identically in the admin payload, which is not
tidiness: the wall reads whichever payload the signed-in role gets, and `listen` was once spelled
two ways, so a control appeared for an operator and vanished for an administrator. `ptzPower` is
here too, so a movement screen can draw its slider from the inventory it already has rather than
asking per camera.

---

## 8. Live video

```
GET (upgrade)  /api/cameras/{id}/live            the substream — the ordinary live view
GET (upgrade)  /api/cameras/{id}/live?main=true  the record stream — full resolution
```

**Verified today against the live fleet:** a WebSocket upgrade carrying
`Authorization: Bearer otv_…` returns **101**, then the `ready` frame, then the init segment, then
fragments. Without the header it is **401**. Native clients can set headers on the upgrade
(`URLSession.webSocketTask` with a configured `URLRequest`; OkHttp `Request.Builder().header(...)`),
which browser JavaScript cannot — this is one place the native app has it easier than the web page.

### The message discipline

| frame type | meaning |
|---|---|
| **text** | a JSON control message |
| **binary** | fragmented MP4 bytes — append to the decoder in order |

Tell them apart **by frame type**, never by sniffing the first byte.

**1. The `ready` frame comes first:**

```json
{"type":"ready","codec":"avc1.42001E","width":640,"height":352,"fps":4}
```

- `codec` is the RFC 6381 string — `avc1.*` for H.264, `hvc1.*` for H.265.
- **Use `width`/`height` from here, not from `/api/settings`.** Measured: cam-25's config says
  `640x360` and the wire says `640x352` — the macroblock-aligned truth read out of the SPS. Sizing
  a view from the config gives a slightly wrong aspect on several cameras.

**2. Then one binary message with the init segment** — `ftyp` + `moov`, carrying `mvex`, so it is
a fragmented MP4 and the sample table is deliberately empty.

**3. Then one binary message per frame** — a `moof` + `mdat` pair. The first media segment after
the init segment is always a keyframe; the server withholds fragments until one arrives.

**4. An error frame can arrive at any time:**

```json
{"type":"error","message":"This camera has no substream configured; showing stills.","fatal":true}
```

- `fatal: true` — **do not reconnect.** Nothing about retrying can help, and retrying is load on a
  camera that is also recording the property. Fall back to stills and show the message.
- `fatal: false` — ordinary transient. Reconnect with backoff (500 ms doubling is what the web page
  uses, reset on the first successful frame).

### Four behaviours to design around

- **You are cut loose if you fall behind.** 128 queued messages, about 30 seconds of slack, then
  the socket closes. Fragments are never dropped to keep you — a hole mid-GOP is smeared blocks
  until the next IDR, so disconnecting and restarting cleanly is the correct behaviour. Reconnect
  and you resume at the next keyframe.
- **The server holds the RTSP session 5 seconds after the last viewer leaves**, so a screen
  rotation or a quick back-and-forward does not tear down and rebuild it.
- **The latency floor is the camera's GOP** — a new viewer cannot start before a keyframe arrives.
  On this fleet that is 1–4 seconds. Do not treat a slow first frame as a failure before ~5 s.
- **Stay at the live edge.** There is no value in the past in a live view. If the playhead falls
  more than a few seconds behind the buffer, jump rather than play catch-up.

### Decoding: what the fleet actually sends

**10 of 14 substreams are H.265.** This is the single biggest platform question in the app.

```
  H.264 substreams   cam-17 768x360@20   cam-21 1280x720@30   cam-24 704x480@8   cam-20 640x360@4
                     cam-25 640x360@4    cam-31 640x360@4     cam-32 640x360@7
  H.265 substreams   cam-22 640x360@6    cam-23 352x240@6     cam-26 704x480@30  cam-27 320x240@6
                     cam-29 352x240@6    cam-30 352x240@7     cam-45 320x240@4
```

- **Native (recommended).** Android `MediaCodec` and iOS `VideoToolbox` both decode HEVC on any
  device you will meet. Feed the fMP4 in directly, or unwrap it to access units — this is ordinary
  fragmented MP4, and nothing is transcoded anywhere: the bytes are the camera's own.
- **If you build a PWA instead**, iOS Safari had no `MediaSource` at all before **17.1**, and the
  `ManagedMediaSource` it shipped then **only activates when `disableRemotePlayback` is set true on
  the `<video>` element**. Without that, `sourceopen` never fires, every tile silently stays black,
  and nothing appears in the console. Reasoned from the platform, not measured here.

**Decide decode by attempting it, never by inspecting a codec name.** This is a standing rule in
this project and it has been paid for repeatedly — `canPlayType` returned `"probably"` on a host
that then refused the file. Try the stream; fall back on a real decode error; remember the failure
per `(camera, tier)` for about a day, never permanently.

### `?main=true` costs a second session

The zoomed view may pull the record stream — up to **4096x1944** on cam-17. That is its own RTSP
session on a camera that is also recording, torn down 5 s after you stop. **Only open it while the
user is actually zoomed in**, and close it when they leave. Do not open it to make the first paint
prettier.
---

## 8a. Sound, both ways

Added 2026-08-25, after the site asked whether the app can hear a camera and talk through it. It
can do both, on the cameras a site has switched on — and **both are off everywhere until somebody
switches them on**, per camera, so the first thing the app must do is ask rather than assume.

**Three switches, three different acts.** Do not conflate them; the API does not.

| | what it is | who |
|---|---|---|
| `recordAudio` | the microphone is **kept**, in the clip, on the retention clock | not the app's business |
| `listenAudio` | the microphone is **played live** and kept nowhere | any viewer |
| `talkAudio` | your voice comes **out of the camera's speaker** | operator only |

They are separate because they are separate exposures. Recording keeps what was heard in a file
somebody can be made to hand over; listening keeps nothing; talking puts a sound into a room.
Several states are two-party consent, and a site may be permitted one and not another.

### Listening: `?audio=true` on the live socket

```
GET (upgrade)  /api/cameras/{id}/live?audio=true
```

The microphone arrives as a **second track in the same fragmented MP4** you are already appending.
Nothing about the message discipline changes; there is simply an audio track in the init segment.

**The ready frame tells you what you actually got**, which is not necessarily what you asked for:

```json
{"type":"ready","codec":"avc1.64001E,ulaw","width":768,"height":360,"fps":20,
 "audio":{"codec":"pcmu","rate":8000,"channels":1},"audioUnavailable":null}
```

- `audio` is **null** when the stream carries none, and `audioUnavailable` then says why in words.
  There are three reasons and they need different handling: *"listening is not switched on for this
  camera"* (ask the site), *"this camera offers no audio on its substream"* (try `main=true` — cam-22
  is exactly this), and *"this camera offers no audio on this stream"* on a camera with no
  microphone at all (three of the fourteen).
- The codec string gains `,ulaw`, `,alaw` or `,mp4a.40.2`. **Seven of the eleven microphones here
  are G.711**, which is `ulaw`/`alaw` — those are the real MP4 sample entry types and are what the
  file contains.

**`/api/settings` tells you before you connect.** Each camera carries `listen: true|false` and
`talk: true|false`, so both controls can be drawn correctly on the first paint instead of after a
failed attempt. Both names are stable and are the ones to bind to: the payload an administrator
receives also carries `listenAudio`/`talkAudio`, which are the settings page's spelling of the same
two facts under the keys `config set` takes - **read `listen` and `talk`, which every role gets.**

**It costs one more RTSP session on that camera while somebody is listening** — audio keys its own
session, exactly as `?main=true` does. Open it when the user asks to hear, close it when they stop.
Never open it for a wall of tiles: nobody wants fourteen cameras talking at once, and the phone
shows one camera at a time anyway.

**A note for anyone porting this to a browser:** no browser's Media Source decodes `ulaw` or
`alaw`, so `addSourceBuffer` will throw on a G.711 camera. That is deliberate and correct — the
alternative is naming something the file is not. A native app has no such restriction; decoding
G.711 is a 256-entry lookup table, and iOS and Android both have it built in.

### Talking: `/api/cameras/{id}/talk`

```
GET (upgrade)  /api/cameras/{id}/talk        operator only
```

Send **16-bit PCM, mono, little-endian, at the rate the ready frame names**. Not G.711 — the
server encodes, because which law a camera takes varies across this fleet and a client that
encoded would have to know each camera's menu.

```json
{"type":"ready","send":"pcm_s16le","rate":8000,"channels":1,"packetMs":20,"codec":"PCMA"}
```

Send binary frames of samples, paced in real time. Any size is accepted; the server cuts them into
`packetMs` packets. **Pace them** — do not dump a recorded buffer. Anything beyond 400 ms of
backlog is dropped oldest-first, because this is somebody's voice and a gap beats a delay.

Five things to design around:

- **Only one person can talk through a camera at a time.** A second gets
  `{"type":"error","message":"Somebody else is already talking through this camera.","fatal":true}`.
  Show it. Do not retry.
- **`fatal: true` means never retry this camera.** No speaker, no backchannel, not switched on, a
  password that will not decrypt — none of those improve on the next attempt.
- **Five of the fourteen cameras can do this at all**, and it is hardware: cam-17 OFFICE 1, cam-21
  PARKING 1, cam-22 GARAGE 2, cam-24 DRIVE ENTRY, cam-26 FRONT ENTRY. The rest have no speaker, no
  backchannel, or neither. `audio` on the console is what says so.
- **Every session is written to the event log** as `talked`, with who, which camera and how many
  seconds of sound. Nothing about talkback is recorded as audio, so that entry is the only evidence
  it happened — which is worth telling the user, because they are on the record.
- **Half-duplex is the honest design.** The camera's speaker and its microphone are in the same
  room, so listening while talking is a feedback loop. Mute the listen stream while the talk button
  is held.

### What has not been proved yet

~~**No audible sound has been sent through a camera on this site.**~~ **It has, on 2026-08-26** —
nine sessions through cam-17 OFFICE 1 between 15:40 and 16:44, 1.0s to 3.4s each, PCMA 8000 Hz,
**every one of them authenticated by the phone token rather than a browser cookie.** So this path
is proved with a real voice in it, from a real client, against real hardware.

**And listening works too**, confirmed by the site on 2026-08-27 — which is the only way it could
be, since listening keeps nothing and is deliberately not logged, so no check here can see it.
Both directions are now proved on real hardware from a real client.

---

## 8b. Moving a camera, and how hard

> **The long version is [`PHONE-APP-PTZ.md`](PHONE-APP-PTZ.md)**, which is the authority on
> everything in this section. What follows is enough to know the shape of it.

Four cameras on this fleet have motors. Moving one is **operator** work for the same reason
talking is: it is the second thing in this product that acts on the property rather than observing
it, and unlike a voice it leaves state behind — the camera stays pointing where you left it,
indefinitely, and nothing on the camera says who left it there. Every move is written to the event
log for that reason.

```
POST /api/cameras/{id}/ptz/move      {"direction":"left"}          operator
POST /api/cameras/{id}/ptz/preset    {"preset":"1"}                operator
GET  /api/cameras/{id}/ptz/power                                   operator
POST /api/cameras/{id}/ptz/power     {"power":3}                   operator
```

### One request is one nudge. Never a start/stop pair

The obvious shape is hold-to-pan: one request on press, another on release. **Do not build that.**
It puts the stop in a second request, so a dropped socket, a locked phone or a tunnel leaves a
security camera turning until it hits its own limit — pointing somewhere nobody chose, with the
recorder still recording and every signal on the site still green.

Each request moves and stops itself. A long pan is several of them; the worst a lost client costs
is the tail of one. The server refuses a second mover with **429** while one is in flight, so
serialise your own presses rather than finding that out once a frame.

`direction` is one of `left right up down in out`. `seconds` is optional and is clamped to 2.

### Power is 1 to 10, and it is a stored per-camera setting

This is the control a site actually tunes, because the fleet's default was too strong for these
domes. **Send no `power` at all on an ordinary move** and the server uses that camera's own
setting — which means the wall, the console and your app all move a camera the same way, and a
site that softens a camera softens it everywhere. Send one only if you are giving the user a
per-press override.

`GET .../ptz/power` is what a slider reads:

```json
{"ptzPower":3,"pinned":3,"min":1,"max":10,"builtIn":5,"enabled":true}
```

- `ptzPower` — what this camera resolves to. Always present. Draw the slider here.
- `pinned` — what is actually stored. **Absent means nothing is pinned** and the camera follows
  `builtIn`; JSON nulls are omitted throughout (§6), so absent is the null.
- `enabled` — whether movement is switched on for this camera at all. Off is the normal state and
  the control should be hidden or greyed, not offered and then refused.

`POST .../ptz/power` with `{"power":3}` stores it; `{"power":null}` clears the pin and puts the
camera back on the built-in. Out of range is a **400**, not a clamp. It takes effect on the next
press — nothing is latched and there is nothing to restart.

It is the one camera setting an `operator` may write, deliberately: `ptzControl`, which decides
whether the camera may be driven at all, stays admin, and refusing the power to the role that does
the moving would mean an operator who finds a camera whipping across a car park can drive it and
cannot calm it down.

### Low power is not always a slower move, and your UI should not promise it is

**Measured on cam-32 on 2026-09-01: these cameras ignore a slow pan outright.** Six consecutive
`left` nudges at 0.05 moved it *not at all* — flat to three decimals — and 0.15 and 0.25 were the
same, while the same camera's tilt moved happily at 0.05. So below about half speed the server
sends the slowest speed the motor is known to act on and **shortens the nudge instead**. A lower
power is still a smaller movement; it is just spent on the other lever.

The move response says what actually went out, so you never have to guess:

```json
{"moved":true,"seconds":0.42,"power":1,"speed":0.5,"held":0.12,"adjusted":true,
 "note":"power 1 of 10 (0.5 for 0.12s) - raised to the slowest speed this camera is known to act on, held for less to match"}
```

`adjusted` is true exactly when that happened. Tilt and zoom have no such floor.

### A nudge does not come back where it started — a preset does

Driven for real: an equal-and-opposite pair of timed nudges came back **23.0 dB** from where it
started against a **34.6 dB** still-scene floor, while two preset recalls landed within **0.005 dB**
of each other. So a nudge is for looking around, and anything that has to end up somewhere definite
names a preset.

The presets are **the camera's own**, saved by somebody in the vendor app — this product stores no
positions. `GET /api/cameras/{id}/ptz` lists them, but it is **admin-only** and costs the camera a
session, so do not call it on a screen a paired operator will open. If you need the preset list on
an operator token, raise it (§19); today the honest answer is to offer the arrows and not a preset
picker.

### The refusals, and which to retry

| | |
|---|---|
| **409** with `"fatal":true` | movement is switched off for this camera, or nothing here can move it. **Never retry** — no press will fix it |
| **429** | somebody else is moving this camera right now. Retry once, after the nudge would have ended |
| **400** | a direction that is not one, or a power outside 1–10. A bug in the client |
| **403** | a viewer token. Hide the control rather than showing it and failing |

The server's own wording names the exact remedy in the site's own vocabulary. Show it rather than
writing your own — this repository has paid three times for two surfaces describing one refusal
two ways.

---

## 9. Stills — the floor under everything

```
GET /api/cameras/{id}/snapshot?main=false&w=640
```

The camera's own JPEG. Works on **every** camera regardless of codec, needs no decoder, and is the
right first version of the live screen if you want something working this week.

- `w` is clamped to **120–1920**; `0` or absent means full size.
- `503` = the camera is not answering right now. `404` = no such camera.
- **`X-Poll-After` (milliseconds) is on every response. Schedule the next poll from it.** Cameras
  on this fleet answer between 27 ms and 638 ms, so a fixed rate is either wasteful or hammering.
- `Cache-Control: no-store` — it is a live picture.

**One trap on `main=true`:** where a camera's JPEG encoder undersells its stream (cam-17 returns
1024x480 for a 4096x1944 recording), the server grabs a keyframe off RTSP instead — measured at
**668 ms cold, 15 ms cached**. It is paced server-side, but do not poll `main=true` at video rates.

---

## 10. History: the clip archive

```
GET /api/clips?camera=cam-25&from=2026-08-24&to=2026-08-25&fromTime=22:00&toTime=06:00&limit=200
```

| parameter | |
|---|---|
| `camera` | camera id. Omit for the whole fleet. An unknown id is **404**, not an empty list |
| `from`, `to` | `yyyy-MM-dd`, inclusive |
| `fromTime`, `toTime` | `HH:mm` or `HH:mm:ss` — **both or neither**; half a window is ignored. **It wraps midnight**, so `22:00`→`06:00` across a fortnight is fourteen nights |
| `limit` | 1–2000, default 200 |

Response:

```json
{
  "clips": [{
    "id": "cam-25/2026-08-25/192_168_20_25-20260825-134345.mp4",
    "camera": "cam-25", "started": "2026-08-25T13:43:45.12-07:00",
    "seconds": 84.3, "bytes": 34512900, "frames": 338,
    "width": 2560, "height": 1440, "codec": "H264",
    "trigger": "pixel", "triggerAt": 10.7, "subject": "person 0.91",
    "indexed": true, "recording": false, "held": false
  }],
  "cameras": [{"id":"cam-25","name":"SIDE PARKING","poster":"cam-25/2026-08-25/…mp4"}],
  "limit": 200
}
```

Fields worth understanding rather than just rendering:

- **`id` contains slashes** — `{camera}/{yyyy-MM-dd}/{file}`. It travels as a **query parameter**,
  never a path segment. **URL-encode it.**
- **`triggerAt`** — seconds into the file at which motion fired. Everything before it is pre-roll,
  about 10 seconds. **Seek here when the user opens a clip**; frame zero is reliably a picture of a
  scene where nothing has happened yet.
- **`trigger`** — `pixel` (Open True View's own detector) or an ONVIF topic (the camera's own). More
  than half this archive is `pixel`.
- **`subject`** — what an object classifier saw, e.g. `person 0.91`. Present on very few clips today
  (one camera is in observe mode). **It is the only field that says what a clip is *of*** — put it
  on the card, over the thumbnail, not buried in a detail line.
- **`recording: true`** — this clip is being written *right now*. It has no settled length and no
  thumbnail worth caching. Say "recording now", not "broken". Clips merge for as long as motion
  continues, up to ten minutes, so an incident unfolding now looks exactly like this.
- **`indexed: false`** — no sidecar; length and trigger position were reconstructed from the file
  itself. Older footage. Trust it a little less; do not hide it.
- **`held: true`** — on legal hold; retention will not delete it.

**`cameras[]` is deliberately not filtered by the query** — it is a face per camera, so the picker
stays usable when the listing is narrowed to one. Use it for the camera list screen.

### Thumbnails and playback

```
GET /api/clips/thumb?id=<url-encoded>     JPEG, rendered at the trigger, cached
GET /api/clips/video?id=<url-encoded>     the MP4, range-served
```

- A **recording** clip's thumbnail is `max-age=10`; a finished one is `max-age=86400`. Respect it.
- Clips are plain MP4 with the **moov at the end**. Expect your player to make two range requests —
  one at the tail for the index, then the media. That is by design: moving the index to the front
  was measured to buy 13 ms and cost doubling the disk writes on a recorder that already writes
  ~96 GB/day.
- **107 legacy clips are still in the old fragmented form** and open slowly — tens of seconds. They
  are cam-17 from 2026-08-19/20 and retire around **2026-09-02**. Do not build anything special for
  them; do show a spinner rather than assuming a fast open.

### Legal hold — operator only

```
POST /api/clips/hold?id=<url-encoded>&reason=claim%202026-114
POST /api/clips/hold?id=<url-encoded>&release=true
```

Returns `{"id":…,"held":true,"placed":…,"reason":…,"by":…}`. The **who** is taken from the token's
account, not from anything the app sends. Both directions are written to the site's audit log.

This is the one thing in the app that outlives the person who tapped it — a hold stops retention
deleting that footage by age *and* under disk pressure, on a volume that genuinely fills. Confirm
before placing, and make releasing deliberate.

---

## 11. The continuous tier, and days

```
GET /api/footage/days?camera=cam-25
GET /api/continuous?camera=cam-25&date=2026-08-25
```

`footage/days` gives every day that camera has anything, marked `clipsOnly` / `continuousOnly`, with
a size. Use it to grey out empty days in a date picker — *"there is nothing on the 14th"* is itself
an answer, and on this site retention will increasingly be giving it.

`continuous` returns that day's substream segments **and** that day's clips on one timeline, plus
the pinned frame rate and codec of each tier.

**On this fleet the continuous tier is almost always empty.** Since 2026-08-21 the substream is
watched for motion and thrown away; keeping it is a per-camera switch that is off everywhere. So
`segments` will normally be `[]` and the clips are the whole archive. Build for that, and let the
segment path be a bonus if a site ever turns it back on.

`GET /api/frames?id=…&t=12.5&n=8&fps=6&w=640` renders a run of JPEGs out of any clip or segment,
concatenated, for footage a client cannot decode. Split on the JPEG start marker `FF D8 FF` — safe
because inside entropy-coded data every `FF` is followed by `00`. **You probably do not need this on
native**, where the platform decodes HEVC; it is the browser's escape hatch. `n` is clamped 1–48,
`fps` 0.5–30, `w` 160–1920. The response carries `X-Frame-Start` and `X-Frame-Fps`.

---

## 12. Is any of this being recorded?

**Show this. It is the first question anybody has about a security system**, and a live view answers
a different one — the picture would look identical with the recorder stopped, because live video is
its own RTSP session and has nothing to do with recording.

```
GET /api/recorder     {"running":true,"stale":false,"since":"…","cameras":14,"notDetecting":0}
GET /api/recording    per camera: writing, watching, armedNotDetecting, canTrigger, quietFor
```

**There are four states, not two**, and flattening them loses the one that matters:

| | |
|---|---|
| **REC** | a clip is being written for this camera right now |
| **watching** | armed, detecting, nothing has moved — what a quiet corridor looks like |
| **not detecting** | armed and **blind**. Looks healthy and is not |
| **not recording** | nothing is watching it at all |

`stale: true` on `/api/recorder` means the heartbeat is present but old — the recorder **did not
stop, it died**, and nobody has noticed.

Colour convention, worth copying: green running, grey stopped, amber for stale or blind, and **no
red anywhere**. A site that chose not to record is not an error, and a colour that shouts at a
deliberate state is one people learn to ignore — which then makes it unavailable for the state that
deserves it.

`notDetecting > 0` cost this site six cameras for six hours before it could be said at all. Do not
hide it behind a detail screen.

---

## 13. Rate limits, and what not to retry

- **The sign-in throttles do not apply to you.** Both the per-account throttle (3 free attempts,
  then exponential to a 5-minute ceiling) and the per-address one (20 failures per rolling 10
  minutes, per IPv4 address or IPv6 /64) count **failed sign-ins only**. Token presentations are
  deliberately outside them — a token is 256 bits out of a CSPRNG and guessing does not finish.
- **But that is exactly why a 401 loop is dangerous.** Because tokens are not throttled, a revoked
  token retrying forever is not stopped by anything server-side; it just fills logs and burns
  battery. **Stop on 401. Tell the user. Do not schedule a retry.**
- A failed token presentation writes **no log entry**, by design. Do not expect the site to notice
  your retries for you.
- Poll `/api/recorder` at most every 10–15 s. Fetch `/api/clips` on user action, not on a timer.

---

## 14. Camera clocks — say the true thing under the picture

```
GET /api/clock/{id}?at=<unix milliseconds>
```

**Twelve of the fourteen cameras burn an on-screen clock one hour behind** their own correct UTC —
a firmware fault where the zone rules and the ONVIF daylight-saving flag both get applied. cam-17
and cam-31 read right.

So a clip's picture will disagree with your timestamp, and somebody reconstructing an incident has
to know which to believe. The response gives `faceMs` (what the camera's own screen read, signed,
camera minus us), `driftMs` (its UTC error), `confidence`, `measuredAt` and `corrected`.

**Two rules, both learned the hard way here:**

- **Keep your timeline on the server's clock.** The archive is *filed* by it. Re-basing onto a
  camera that was once 7,748 days out would put the footage somewhere the footage is not.
- **Say the camera's number as a line of text next to the clock**, not as a second time base:
  `on camera: 13:43:45 · −60 min`. And when there is no reading, **say so** — an absent line reads
  as agreement.

---

## 15. The fleet, as it actually is

| id | name | main stream | substream |
|---|---|---|---|
| cam-17 | OFFICE 1 | 4096x1944 H264 @20 | 768x360 H264 @20 |
| cam-21 | PARKING 1 | 3840x2160 H265 @6 | 1280x720 H264 @30 |
| cam-22 | GARAGE 2 | 3840x2160 H265 @6 | 640x360 H265 @6 |
| cam-23 | PARKING 2 | 3840x2160 H265 @6 | 352x240 H265 @6 |
| cam-24 | DRIVE ENTRY | 2688x1520 H265 @8 | 704x480 H264 @8 |
| cam-26 | FRONT ENTRY | 3840x2160 H265 @6 | 704x480 H265 @30 |
| cam-27 | OFFICE 2 | 3840x2160 H265 @6 | 320x240 H265 @6 |
| cam-29 | BACK ENTRY | 3840x2160 H265 @6 | 352x240 H265 @6 |
| cam-30 | BACK OFFICE | 3840x2160 H265 @7 | 352x240 H265 @7 |
| cam-45 | DATA ROOM | 1920x1080 H265 @4 | 320x240 H265 @4 |
| cam-20 | GARAGE DOOR 1 | 3072x1728 H264 @4 | 640x360 H264 @4 |
| cam-25 | SIDE PARKING | 2560x1440 H264 @4 | 640x360 H264 @4 |
| cam-31 | GARAGE BAY 2 | 2560x1440 H264 @4 | 640x360 H264 @4 |
| cam-32 | GARAGE BAY 1 | 2560x1440 H264 @6 | 640x360 H264 @7 |

**Do not hard-code any of this.** It is here so you know what you are designing for — the aspect
ratios are not uniform (five cameras are 4:3), substreams range from 320x240 to 1280x720, and frame
rates run 4–30 fps. Read `/api/settings` and the `ready` frame at runtime.

**The order matters.** `/api/settings` and `/api/clips`'s `cameras[]` return the fleet in the site's
own chosen order — that is one list, written to the config, and the web wall, the archive, the
review picker and the CLI all render it unsorted. **Do not sort it alphabetically.** A phone that
disagrees with every other surface about which camera is second is a real fault on this project.

---

## 16. Things not to do

- **Do not build a login screen.** The token is the only credential, and the API-only port refuses
  sign-in even with a valid token.
- **Do not implement a second source of truth** for the camera order, the camera names, or what a
  clip is. Read them; do not cache them into a shape the server cannot correct.
- **Do not soften a pin mismatch.** No "trust anyway", no "remember this certificate".
- **Do not retry `fatal: true` live errors, or 401s.**
- **Do not open several live streams at once.** One camera at a time is the design, not a
  limitation to route around.
- **Do not poll the fleet to build the picker.** Posters are free; snapshots are not.
- **Do not touch admin endpoints.** Pair with `viewer`, or `operator` if you want holds and export.
- **Do not transcode anything, anywhere.** The bytes are the camera's own from the sensor to the
  screen, and that is what makes the footage evidence. The one exception on the server is an opt-in
  H.264 re-encode inside export, which labels itself in the file's own manifest.
- **Do not invent a "trust this network" or "local mode" shortcut.** The pin is the whole security
  model. There is no second one.

---

## 17. Suggested build order

1. **Pair, pin, and `GET /api/session`.** Nothing else works until the pin is right, and the pin is
   the one piece with no fallback. Test the mismatch path deliberately.
2. **Camera list** from `/api/clips`'s `cameras[]`, with `/api/recorder` at the top.
3. **Live via stills** — `/api/cameras/{id}/snapshot` paced by `X-Poll-After`. This is a complete,
   shippable live view on every camera on the fleet, with no decoder work at all.
4. **History** — `/api/clips` for the chosen camera, thumbnails, and a player that seeks to
   `triggerAt`.
5. **Live video** — the WebSocket, fMP4 into the platform decoder, falling back to the stills you
   already built. Start with an H.264 camera (cam-25 or cam-20), then prove HEVC on cam-23.
6. **Zoom → `?main=true`**, opened only while zoomed and closed when the user leaves.
7. **Holds and export**, if the site wants an operator-capped token.

Steps 1–4 are a genuinely useful app and touch no codec at all. Step 5 is where the platform work
is, and it is the only part that can fail for reasons outside the API.

---

## 18. Open questions for the site — raise these before building

1. **Should the certificate be reissued to name `mpms.aptcams.com` before the first pairing?**
   Running `cert --new mpms.aptcams.com localhost MPMS-CAM 192.168.20.19 127.0.0.1 ::1` on the NVR
   would put the DDNS name in the SAN list, so ordinary hostname verification would pass and the pin
   becomes belt-and-braces rather than the only check. **It changes the fingerprint**, so it has to
   happen *before* any phone is paired, and it re-warns every browser on the property. Cheaper now
   than it will ever be again.
2. **Which role cap?** `viewer` watches and browses. `operator` adds legal hold and export — the two
   actions that leave the building. Pick deliberately; the cap is what limits a stolen phone.
3. **Does the router forward a port yet?** Nothing in this app works from outside until it does, and
   whether a forward reaches the app is only testable from outside the router. The site's own check:
   a phone with Wi-Fi **off** opening `https://<public address>:<port>/api/session` with the token.
   If it does not load: no forward at the router, or carrier-grade NAT above it, which no router
   setting can open.
4. **VPN instead of a forward?** The server's own internet-exposure report recommends WireGuard or
   Tailscale, so the phone joins the property network and no port is opened to anybody. That would
   make the pinning work above unnecessary but not wrong. It is the site's call, and the server
   prices it rather than making it.
5. **Push notification on motion is not in this brief**, and nothing on the server does it today. It
   is the one thing a PWA genuinely cannot do well on iOS, and the only strong argument for native.
   If it is wanted, say so — it needs work on the server side too, and it is a design decision about
   what is worth waking somebody for.

---

## 19. If you need something that is not here

The API surface above is everything the app needs, and it was enumerated from the server's route
table rather than from memory. If a screen you are designing wants a fact that no endpoint returns,
that is a server change and it should come back to this repository rather than be worked around in
the app — a fact implemented twice is how the two ends come to disagree, and it is the single most
expensive mistake this codebase has recorded.
