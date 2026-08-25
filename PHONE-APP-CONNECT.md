# Hand this to the session building the phone app

Two files travel together. **[`PHONE-APP-BRIEF.md`](PHONE-APP-BRIEF.md) is the authority** — the
wire contract, every endpoint, the live-video protocol, the JSON conventions. It was enumerated
from the server's route table and measured against the running system, not written from notes.

This file is only the part the brief could not know: **what the server is doing right now**, and
the shortest path to one authenticated request. Everything else, read there. Nothing is restated
here that the brief already says — a fact written down twice is how the two ends come to disagree,
and it is the most expensive mistake this codebase has recorded.

---

## The server, as of 2026-08-25

```
  build            726cc5e
  hostname         mpms.aptcams.com          (dynamic DNS, follows the site's address)
  public address   76.80.33.243              (today's — never hard-code it, that is what the name is for)
  exposed port     5444                      TCP, HTTPS, API-only
  base URL         https://mpms.aptcams.com:5444
```

**The certificate you must pin** — unchanged since 2026-08-19, good until 2028-08-19:

```
  colon form  (what every cert viewer shows)
  6F:9C:96:77:ED:3F:28:3E:94:5A:9E:CA:D1:80:2A:45:C3:CE:36:1A:2D:C4:F3:80:E8:83:93:0D:CE:5E:59:2E

  what the QR carries in `fp` (upper-case hex, colons stripped, 64 chars)
  6F9C9677ED3F283E945A9ECAD1802A45C3CE361A2DC4F380E883930DCE5E592E
```

Verified today in the certificate store **and read back off the live TLS socket** — so what the
pairing code pins is what the phone will really be shown.

### What is done, and the one thing that is not

| | |
|---|---|
| the API-only binding | **armed** — `--api-urls https://0.0.0.0:5444`, and it survives a reboot |
| the host firewall | **open** for inbound TCP 5444 |
| the pairing surface | **live** — Settings → Pairing on the NVR mints the QR |
| **the router forward** | **outstanding at the time of writing.** Confirm with the site |

Until that forward exists, nothing reaches the app from outside — and whether it works is only
testable *from outside the router*, never from the property network. See §18.3 of the brief.

---

## Getting the first connection, in order

**1. Get a token.** The site issues it: Settings → Pairing → *Issue a token and show the code*.
It is shown **exactly once**, inside the QR. Ask for `operator` if the app is to place legal holds,
`viewer` if it only watches — §18.2 of the brief.

> **No token is in this file, deliberately.** It is a live credential for a system watching a real
> property. Scan it, or have the site paste it to you over something you trust. If it leaks, it is
> revoked from the same tab and a new one issued.

**2. Write the pin check before anything else**, and make it the only reason a connection is ever
accepted. Two specifics from §3 of the brief that catch people:

- **The pin is a hash of the whole DER leaf certificate**, not the SPKI pin that OkHttp's
  `CertificatePinner` and most iOS tutorials use. Compute it from the leaf's DER bytes yourself.
- **The certificate does not name `mpms.aptcams.com`.** Its names are `localhost, MPMS-CAM,
  192.168.20.19, ::1, 127.0.0.1`, so ordinary hostname verification fails *before* the pin is
  consulted. You must replace hostname verification with the pin — which is a stronger claim than a
  name signed by nobody, and is safe **only if the pin is enforced strictly**.

  The failure to avoid is the usual one: hostname verification gets disabled to make it work, the
  pin check ends up lenient or quietly lost, and the app then trusts everything while looking fine.
  **Test the mismatch path deliberately** — point it at any other HTTPS host and require a refusal.

**3. Make one request.**

```
GET https://mpms.aptcams.com:5444/api/session
Authorization: Bearer otv_...
```

Success looks like:

```json
{"signedIn":true,"name":"admin","role":"operator","can":{"hold":true,"probeFleet":true,"administer":false}}
```

`role` is the **effective** role — the lesser of the token's cap and the account's own. Show that,
never the cap: a client told "admin" while every admin call answers 403 has been lied to in the
reassuring direction.

**4. Then `GET /api/cameras`** and put the fleet on screen. Build order is §17 of the brief; the
product decision that shapes the whole app — one camera at a time, never a grid — is §1, and it is
a decision rather than a simplification.

---

## Four ways the first hour goes wrong

**An empty 401 is the port working.** Anything without a valid token gets `401` with a **zero-byte
body** — pages included. If you open the base URL in a browser you get a blank page and a 401, and
that is success, not a broken forward. Only *nothing answering at all* means the forward is not
through.

**There is no sign-in. Do not build a login screen.** `/api/session/signin` is shut on that port
even to a valid token, and a session cookie is refused there too. The token is the only way in.

**Nulls are omitted from every response.** The server serialises with `WhenWritingNull`, so every
optional field needs a default in your models or an ordinary reply fails to decode. §6.

**The live-video WebSocket authenticates on the `Authorization` header**, which is why it works for
you and could never have worked from a browser — browsers cannot set headers on an upgrade. §8.

---

## If you need a fact no endpoint returns

That is a **server change**, and it should come back to this repository rather than be worked
around in the app. Send the question; do not reimplement the fact at your end.
