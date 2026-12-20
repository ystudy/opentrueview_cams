# Open True View

Self-hosted NVR and browser-based viewer for IP cameras, built for property-management
sites. Two deliverables in one repository:

1. **Recorder** (`OpenTrueView.Probe`) — watches each camera's substream for motion and
   records motion-triggered **main-stream** clips as fragmented MP4, with audio where a
   site opts in. Also the whole command line: camera discovery and provisioning, health
   checks, retention, export, legal hold, accounts, and the site's audit log.
2. **Web viewer** (`OpenTrueView.Web`) — ASP.NET Core. A live wall of every camera on
   substreams with click-to-expand onto the main stream, a browsable clip archive, a
   day-timeline review page with slow motion and frame stepping, and the settings pages.

Both run on Windows and Linux, target **.NET 10**, and have **zero NuGet dependencies** —
SOAP/ONVIF, RTSP, SDP, the fragmented-MP4 writer, SNTP, STUN, QR encoding, DPAPI and the
G.711 codec are all implemented here rather than pulled in.

FFmpeg is required at runtime and is only ever invoked as a **subprocess**, never linked.

## Installing on Linux

One command on Debian 12/13 or Ubuntu 22.04+, then everything else happens in the browser - see
[`deploy/linux/README.md`](deploy/linux/README.md):

```
curl -fsSL https://github.com/ystudy/opentrueview_cams/releases/latest/download/install.sh | sudo sh
```

## Getting started (from source)

```
dotnet build
dotnet run --project OpenTrueView.Probe -- selftest      # the test suite
dotnet run --project OpenTrueView.Probe -- config init
dotnet run --project OpenTrueView.Probe -- config add 192.168.1.50
dotnet run --project OpenTrueView.Probe -- config check
dotnet run --project OpenTrueView.Probe -- run           # start recording

dotnet run --project OpenTrueView.Web                    # then http://127.0.0.1:5087
```

The web app is bound to loopback by default and **refuses to start** on any other address
until an administrator account exists and the binding is HTTPS. Add
`--urls https://0.0.0.0:5443` and the certificate makes itself; check its fingerprint with
`cert` before trusting it.

`config path` prints which configuration file an invocation is actually reading — worth
running first whenever a command seems to be looking at the wrong fleet.

## Layout

| | |
|---|---|
| `OpenTrueView.Probe/` | recorder, RTSP/ONVIF/MP4 stack, and the CLI |
| `OpenTrueView.Web/` | ASP.NET Core viewer, its pages and shared scripts |
| `deploy/` | install, uninstall and deploy scripts, systemd units, and a reference ONNX detector |
| `soak-2026-08-19/` | measurements from a twelve-hour whole-fleet soak test |
| `CLAUDE.md` | the engineering record — see below |

## Documentation

**[`CLAUDE.md`](CLAUDE.md) is the real documentation.** It is long, and it is the account
of why the code looks the way it does: every design decision, what each one cost to get
right, the measurements behind the storage and detection tuning, and the failures found
along the way. Read "Where things stand" at the end of it first.

- [`PHONE-APP-BRIEF.md`](PHONE-APP-BRIEF.md) — the wire contract for a native client,
  including pairing, live video, and two-way audio. The authority for anything built
  outside this repository.
- [`CODE-REVIEW-2026-08-24.md`](CODE-REVIEW-2026-08-24.md) — a full-codebase review, every
  finding resolved and annotated.

## Before you change anything

Four rules that fail silently when broken:

- **`Secret.DpapiEntropy` must keep saying `CamWatch/camera-credential/v1`.** It is key
  material, not a name — every camera password ever stored was sealed with that exact
  string, and changing it makes all of them permanently unreadable. The self-test pins it.
  Several other paths keep the old *CamWatch* name deliberately; `CLAUDE.md` says which.
- **Never transcode, only remux.** The camera encodes and the browser decodes. H.264 and
  H.265 are equally first-class, and nothing on the recording path decodes video.
- **Decide a capability by attempting it, never by inspecting a name.** ONVIF is a
  statement of intent; the bitstream is ground truth. This repository has paid for that
  lesson on the codec, the picture size, the keyframe interval, the camera clock and
  browser decode support.
- **Ultralytics YOLO (v5/v8/v11) is AGPL-3.0 and is banned here.** The optional object
  tier runs a detector the site installs as a subprocess — no model and no inference
  runtime ships with this — and only YOLOX / NanoDet / MobileNet-SSD under ONNX Runtime
  are permitted. Model weights carry their own licence, separate from the code.

A site's `opentrueview.json` is **never** committed: it holds camera credentials, and the
real one lives beside the install. It is in `.gitignore` and always should be.
