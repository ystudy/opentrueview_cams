# Moving a camera — the API, for the phone app

**For whoever builds the Open True View phone app.** Everything about pointing a camera: the four
endpoints, what they refuse and why, and the two fleet facts that will otherwise make you build the
wrong control.

[`PHONE-APP-BRIEF.md`](PHONE-APP-BRIEF.md) is the authority for pairing, tokens, JSON conventions
and everything that is not movement — this file does not repeat it. Where the two disagree, the
brief wins on the general rules and this file wins on movement.

Written 2026-09-03 against the build installed that day, `520c7e9`.

---

## 1. The shape of it in one paragraph

**One request is one nudge.** You POST a direction, the camera moves for a fraction of a second,
and the server stops it. There is no press-and-hold, no start call and no stop call — deliberately,
and §4 is the reason. **How hard it moves is a stored per-camera setting**, 1 to 10, which you read
and write with its own endpoint and which every other surface (the wall, the console) obeys too. A
nudge does not come back where it started; a **preset** does.

---

## 2. Who may do it

Movement is **operator**. A `viewer` token is refused with 403 on every endpoint here.

That is the same line talking through a camera sits on, and it is drawn deliberately: a viewer may
watch everything on this site, and these are the two things that act on the property rather than
observing it. A move also leaves state behind — the camera stays pointing where you left it,
indefinitely, and nothing on the camera says who left it there.

Pair at `operator` if the app is to move cameras. Pair at `viewer` if it is only to watch, and hide
the controls; see §9.

```
Authorization: Bearer otv_...
Content-Type: application/json
```

---

## 3. The endpoints

| method | path | role | what |
|---|---|---|---|
| POST | `/api/cameras/{id}/ptz/move` | operator | one bounded nudge |
| POST | `/api/cameras/{id}/ptz/preset` | operator | send it to one of its own saved positions |
| GET | `/api/cameras/{id}/ptz/power` | operator | how hard this camera's nudges push |
| POST | `/api/cameras/{id}/ptz/power` | operator | set that, or clear it back to the built-in |
| GET | `/api/settings` | viewer | which cameras may be moved at all, and at what power |
| GET | `/api/cameras/{id}/ptz` | **admin** | the full survey. **The app should not call this** — see §7 |

`{id}` is the camera id from `/api/settings`, e.g. `cam-32`.

**`/api/cameras/{id}/ptz/power` is the only camera setting an operator may write.** Every other
`/api/cameras/*` write is admin and the app should not touch it. The exception is deliberate: see
§5.

---

## 4. Moving: `POST /api/cameras/{id}/ptz/move`

```json
{ "direction": "left" }
```

| field | | |
|---|---|---|
| `direction` | **required** | `left` `right` `up` `down` `in` `out` — case-insensitive |
| `power` | optional | 1–10. **Omit it.** See §5 |
| `seconds` | optional | how long to move. Default 0.4, silently clamped to 2.0 |
| `speed` | optional | a raw 0–1 velocity. **Do not use it.** See §5.4 |

Success is `200`:

```json
{ "moved": true, "seconds": 0.42,
  "power": 5, "speed": 0.5, "held": 0.4, "adjusted": false,
  "note": "power 5 of 10 (0.5 for 0.4s)" }
```

- `seconds` — wall clock for the whole request, including talking to the camera. Not the move.
- `power`, `speed`, `held` — **what actually went out**, which is not always what you asked for.
- `adjusted` — true when the server had to raise the speed and shorten the hold. §5.3.
- `note` — the same thing as one line, safe to show.

### 4.1 One request is one nudge. Do not build press-and-hold

The obvious control is hold-to-pan: start on touch-down, stop on touch-up. **Do not build it.**

It puts the stop in a second request. A dropped connection, a locked phone, a tunnel or a killed
app then leaves a security camera **turning until it hits its own limit** — pointing somewhere
nobody chose, with the recorder still recording and every other signal on the site still green.
Nothing about that looks like a fault; the picture is simply of somewhere else, and it stays that
way until a person notices.

So each request moves and stops itself, three ways over: the camera's own timeout where it honours
one, a hard 2-second ceiling on the server, and a stop issued even if your request is cancelled
mid-move.

**A long pan is several requests.** Send the next when the last returns. The worst a lost client
can cost is the tail of one nudge.

### 4.2 One mover at a time

The server refuses a second concurrent move on the same camera with **429**. Two clients driving
one motor is not something the camera arbitrates — it takes the last thing it was told, and the
result is a camera moving in a direction neither of them asked for.

**Serialise your own presses.** Disable the pad while a request is in flight rather than
discovering 429 once a frame. Do not queue presses either — a queue is press-and-hold wearing a
different coat, and a user who taps five times while nothing appears to happen should get one move,
not five seconds of pan.

### 4.3 A nudge does not come back where it started

Measured on cam-32, 2026-09-01. An equal-and-opposite pair of timed nudges came back **23.0 dB**
from where it started, against a **34.6 dB** floor for two frames of a still scene. Two preset
recalls landed within **0.005 dB** of each other.

So: **a nudge is for looking around, and anything that has to end up somewhere definite is a
preset.** Do not offer a "back where it was" button built out of opposite nudges — it will not
work, and this was measured rather than assumed.

---

## 5. Power: how hard it moves

This is the control the site actually tunes, and the reason it exists is that the fleet default was
too strong for these domes.

### 5.1 Reading it

```
GET /api/cameras/{id}/ptz/power
```

```json
{ "ptzPower": 3, "pinned": 3, "min": 1, "max": 10, "builtIn": 5, "enabled": true }
```

| field | |
|---|---|
| `ptzPower` | what this camera resolves to. **Always present.** Draw the slider here |
| `pinned` | what is actually stored. **Absent means nothing is pinned** and it follows `builtIn` |
| `min`, `max` | the ends of the scale. Read them rather than hard-coding 1 and 10 |
| `builtIn` | what an unpinned camera falls back to — currently 5 |
| `enabled` | whether movement is switched on for this camera at all |

Nulls are omitted from every response on this API (see the brief, §6), so **absent `pinned` is the
null** — it is not an error and not a zero.

`ptzPower` is also on every camera in `/api/settings`, so a movement screen can draw its sliders
from the inventory it already has instead of one call per camera. Same spelling in both.

### 5.2 Writing it

```
POST /api/cameras/{id}/ptz/power     { "power": 3 }      set it
POST /api/cameras/{id}/ptz/power     { "power": null }   clear it, back to the built-in
```

```json
{ "saved": true, "ptzPower": 3, "pinned": 3, "inForce": "the next press" }
```

Out of range is **400**, not a clamp. There is nothing to restart and nothing to wait for: the next
press uses it.

**`null` and `5` are different requests.** They do the same thing today and would part company the
day the built-in moves. If your UI has an "automatic" or "default" position on the slider, send
`null` for it.

**Why an operator may write this at all**, when every other camera setting is admin: the consent
decision is `ptzControl` — whether this camera may be driven — and that stays admin. This only says
how far a press moves a camera somebody has already been allowed to move. Refusing it to the role
that does the moving would mean an operator who finds a camera whipping across a car park can drive
it and cannot calm it down.

### 5.3 Low power is not always a slower move — and your UI must not promise it is

**This is the fleet fact most likely to make you file a bug.**

Measured on cam-32 on 2026-09-01: **these cameras ignore a slow pan outright.** Six consecutive
`left` nudges at speed 0.05 moved the camera **not at all** — flat to three decimal places on a
picture-difference measurement — and 0.15 and 0.25 were the same. The same camera's **tilt** moved
happily at 0.05.

So a power that maps below about half speed cannot be spent on speed. The server sends the slowest
speed the motor is known to act on and **shortens the nudge instead**:

```
  power 5, pan     0.5 for 0.40s      at the floor, untouched
  power 1, pan     0.5 for 0.12s      raised, and held for less to match
  power 1, tilt    0.1 for 0.40s      no floor — tilt has none
```

A lower power is still a smaller movement. It is spent on the other lever.

**What this means for your UI:**

- Do **not** label the slider "speed". Label it power, strength, or how far each press moves.
- `adjusted: true` in the move response tells you it happened. You do not have to show it, but if
  you show a debug or advanced view, `note` is written for a person.
- Do not expect pan and tilt to feel the same at low settings. They do not, and that is the camera.

### 5.4 `speed` exists and is not for you

`speed` is a raw 0–1 velocity sent to the camera **exactly as given**, with no floor applied. It is
the instrument that found the deadband above, and a version of it that quietly corrected itself
would have hidden the finding.

It is documented here only so you recognise it and do not use it. If you send it, it overrides
`power` and you are on your own below 0.5 on a pan.

**Precedence, stated once:** explicit `speed` wins, then explicit `power`, then the camera's stored
`ptzPower`. Send none of them and you get the third, which is what you want.

---

## 6. Presets: `POST /api/cameras/{id}/ptz/preset`

```json
{ "preset": "1" }
```

Accepts the preset's **token** or its **name**, case-insensitively. Success is `200`:

```json
{ "sent": true, "preset": "1" }
```

This is the only call that lands a camera anywhere definite, and it needs no stop machinery — a
camera driving itself to a stored position stops when it arrives.

**The presets are the camera's own**, saved by somebody in the vendor's app. Open True View stores
no positions of its own, deliberately: a second source of truth about where a camera should point
is a fault this project has paid to remove twice.

**And they are not where the site parks the camera.** Measured on cam-32: none of its three saved
positions matched the view it was actually on, the closest being 16.3 dB away. So a preset is *a
place somebody saved*, not a home position — do not label one "reset" or "home" unless the site has
told you that is what it is.

**Getting the list is the gap.** The names and tokens come from `GET /api/cameras/{id}/ptz`, which
is **admin**, so a phone paired at `operator` cannot read them. Today the honest options are:

1. Offer the arrows and no preset picker. This is the recommended first build.
2. Let the site type the preset tokens into the app once, per camera.
3. Ask for an operator-level preset list. It is a small change on this side — raise it (§12).

Sending a token the camera does not have is a **400** naming every preset it does have, so an app
that guesses `1`, `2`, `3` fails informatively rather than silently.

---

## 7. The survey: `GET /api/cameras/{id}/ptz` — admin, and not for the app

It answers *can this camera move, how, and what presets has it got*, by asking the camera. It is
**admin-only** and **the app should not call it**, for a reason beyond the role: it opens an ONVIF
conversation and possibly a vendor-API login **per call**, against a fleet that is also recording
the property. Reolink cameras hand out few sessions and rate-limit rapid logins — driving them too
hard once locked a camera's HTTP API out for an hour.

**Use `/api/settings` instead.** It costs nothing, is `viewer`, and carries the two facts a UI
needs:

```json
{ "id": "cam-32", "name": "GARAGE BAY 1", ..., "ptz": true, "ptzPower": 5 }
```

`ptz` is *has the site switched movement on for this camera*, which is what decides whether to draw
a pad. It is **not** *does this camera have a motor* — nothing can answer that without asking the
camera, and a camera that is switched on and cannot move says so when a button is pressed. That is
one refusal instead of a survey every time somebody opens a camera.

---

## 8. Errors, and which to retry

Every failure comes back as `{"errors":["..."]}`, and the fatal ones add `"fatal": true`.

| status | means | retry? |
|---|---|---|
| **409** `fatal: true` | movement is switched off for this camera, or nothing here can move it | **Never.** No press will fix it |
| **429** | somebody else is moving this camera right now | Once, after the nudge would have ended (~2s) |
| **400** | a direction that is not one, a power outside the scale, a preset it does not have | No — it is a bug in the client |
| **403** | a viewer token | No — hide the control instead |
| **401** | no token, or a revoked one | Re-pair. See the brief |
| **404** | no camera with that id | No |

**Show the server's own wording.** It names the exact remedy in the site's own vocabulary — the
switched-off refusal, for instance, tells the user which tick-box on which page. Writing your own
version of these is how two surfaces come to describe one refusal two ways, which this repository
has paid for three times.

`fatal` is the field that separates *stop asking* from *ask again in a moment*. Honour it.

---

## 9. What to draw, and when

```
if (!camera.ptz)              draw no movement control at all
else if (role < operator)     draw none — the server refuses anyway
else                          six arrows, and a power slider
```

Six directions: `up` `down` `left` `right` and `in` `out` for zoom. Not every camera has every
axis — a camera with zoom and no pan/tilt exists on this fleet — and the only way to know is the
admin survey (§7). Drawing all six and letting an unsupported one fail is acceptable; drawing them
greyed on a guess is not.

**Arrows rather than a drag on the picture.** The web wall made this choice deliberately: a drag
over a live picture already means pan-the-magnified-image, and giving one gesture two meanings
depending on how far somebody has zoomed in is how a camera gets moved by accident on the way to
looking at something. On a phone the same argument is stronger, because a swipe is also how a
person scrolls.

**Disable the pad while a request is in flight** (§4.2), and re-enable it in a `finally` — a pad
left disabled by an error is a camera nobody can move.

---

## 10. Every move is written to the site's log

`camera-moved`, with who, when, which direction, the speed and hold that actually went out, and
which transport carried it. A preset recall is `camera-preset-recalled`.

This is not incidental. Talkback is over when it ends; **a move leaves physical state behind**, the
camera stays where it was left, and nothing on the camera itself records who left it there. "Why is
this camera looking at the wrong thing" is a question somebody arrives with days later, and the
footage that would have shown the change is footage of somewhere else. That entry is the only
answer.

Actions taken with a token are attributed as `name (token label)` — distinct from a browser
session, which logs as the bare account name. So label the app's token something recognisable at
pairing time.

---

## 11. The fleet, as it actually is

Four cameras have motors. All four are Reolink RLC-423 domes, and all four are switched on:

```
  cam-20  GARAGE DOOR 1     pan, tilt, zoom, 4 presets
  cam-25  SIDE PARKING      pan, tilt, zoom, 3 presets
  cam-31  GARAGE BAY 2      pan, tilt, zoom, 3 presets
  cam-32  GARAGE BAY 1      pan, tilt, zoom, 3 presets
```

**No camera has a power pinned**, so all fourteen report `ptzPower: 5` — the built-in, and the
value every move used before the setting existed.

Two things worth knowing, because they explain the shape of this API:

- **The four cameras that move advertise no ONVIF PTZ service at all.** Their motors live behind
  the vendor's own HTTP API. Which transport a camera takes is decided by asking it, never by its
  model name.
- **The camera that advertises PTZ most confidently is a fixed dome over an office** — `cam-17`
  answers with every axis, 255 preset slots and auxiliary lamp and wiper commands, and has no
  motor. It is deliberately **not** switched on. So `ptz: true` in `/api/settings` means *the site
  allowed it*, and nothing in either protocol can tell you a motor turns.

---

## 12. What has not been proved, and what to raise

Stated plainly, because a brief that overstates its own certainty is worse than one with gaps in
it.

- **No camera has been moved at a chosen power.** The arithmetic in §5.3 is pinned by fourteen
  automated checks and the transports are unchanged from the version the site has been using — but
  the success response in §4 is as-implemented rather than as-observed against hardware. Expect the
  field names to be right; sanity-check the values on your first real move.
- **The preset list needs admin** (§6). If the app wants a preset picker, say so and it becomes an
  operator endpoint.
- **Nothing here has been driven from a phone.** The whole API has been exercised with a real
  operator credential over HTTP, and the pairing path is proved from a real phone token elsewhere —
  but this particular set of calls has only ever been made from a laptop.

Anything missing, or any endpoint that would save the app three calls, is worth asking for rather
than working around. This API exists to serve the app; it is not a fixed external thing.
