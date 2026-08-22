# The object tier: installing a detector

OpenTrueView ships **no model and no inference runtime**, on purpose. It records, detects motion and
cuts clips without one, and nothing about the recorder changes until a detector is configured.
This directory is what you need if you want one.

**Nothing here is required.** If you are reading it because something told you to install AI to
make OpenTrueView work, that is wrong — go back and read `config ai`, which says the same thing.

## What it buys you

Pixel detection answers *something moved*. That is what cuts most of this fleet's clips, and it
cannot tell a person from a palm tree in the wind, from a car on the road beyond the fence, or
from a car-park light on a timer. An object detector answers **what** moved, and per camera you
can then either record that alongside every clip (`observe`) or record only the clips where it
recognised something (`gate`).

## What to install

Two things, both yours rather than ours:

| | |
|---|---|
| **A runtime** | [ONNX Runtime](https://onnxruntime.ai) — MIT. `pip install onnxruntime` |
| **A model** | one of the permitted ones below |

Run `config ai --models` for the same list at the console.

### Permitted

| Model | Licence | |
|---|---|---|
| [YOLOX](https://github.com/Megvii-BaseDetection/YOLOX) (nano or tiny) | Apache-2.0 | 80 COCO classes. The nano and tiny variants are the ones sized for a CPU, and the repository has the ONNX export |
| [NanoDet-Plus](https://github.com/RangiLyu/nanodet) | Apache-2.0 | Same classes, built for CPU and mobile |
| [MobileNet-SSD](https://github.com/onnx/models) | Apache-2.0 | Least accurate of the three and the easiest to find already converted |

`detect.py` here is written for **YOLOX**. The other two decode their outputs differently and
need their own post-processing — the protocol is the same, so it is one function to change.

### Not permitted

**Ultralytics YOLO (v5, v8, v11) is AGPL-3.0 and must not be used here.** It is the first thing
most people find when they search for "YOLO onnx", which is exactly why it is named. AGPL reaches
software that is sold or offered over a network, and OpenTrueView is both. A commercial licence from
Ultralytics is the other way, and it is a decision for whoever sells the product rather than for
whoever installs it.

**Check the weights as well as the code.** A permissively licensed project can publish
checkpoints trained on data with terms of its own. That is the real content of "this needs
something fetched from outside" — not the download, the provenance.

## Setting it up

```
pip install onnxruntime numpy

config ai --detector C:\OpenTrueView-AI\venv\Scripts\python.exe ^
          --args "C:\OpenTrueView-AI\detect.py --model C:\OpenTrueView-AI\yolox_nano.onnx --size 640x360" ^
          --size 640x360 ^
          --classes person,car,truck,bus,bicycle
```

**`--size` is the camera's shape, not the model's input**, and it has to match on both sides —
OpenTrueView sends exactly that many bytes per frame and `detect.py` reads exactly that many. Get them
different and the two go out of step immediately.

Pointing `--size` at the model's input is the tempting mistake and it is expensive. OpenTrueView
*stretches* to whatever you ask for, so `416x416` squashes a 16:9 camera to 1:1 before anything
looks at it. Measured against four cameras on this fleet, letterboxing instead raised the best
score on three of them — **0.121 → 0.241** on one and **0.069 → 0.192** on another — and it helps
most on the marginal scenes, which are the only ones where a classifier decides anything. So send
the camera's shape and let the script letterbox; it says on stderr when it is doing so.

**If `import onnxruntime` fails** with *"DLL load failed … initialization routine failed"*, the
host's Visual C++ runtime is older than the wheel wants. **Pin an older onnxruntime before
reaching for a machine-wide redistributable** — on this NVR, 1.29 and 1.22 both fail and 1.19.2
works.

**Then check it, because nothing so far has:**

```
config ai --check              starts it, sends one blank frame, prints what came back
config ai --try cam-26         pulls a real frame from a real camera and shows what it found
```

`--try` is the one that matters. A model that loads and recognises nothing is the quiet failure
of this whole tier, and the only thing that catches it is a picture with something in it.

## Switching cameras on

Per camera, off until you say otherwise:

```
config set cam-26 aiMode observe     it runs, and changes no decision
config set cam-26 aiMode gate        only records clips where it saw something wanted
```

**Start with `observe`.** It costs nothing but CPU and writes what the detector saw into every
clip's sidecar, so a week of them tells you whether to believe it. `gate` is the only setting in
OpenTrueView that can cause a clip *not* to be recorded, and a classifier you have not watched on
this camera is a classifier you have no reason to trust on it.

The gate **opens when in doubt**: a detector that has crashed, has not answered yet, or never
produced a ready line suppresses nothing. A dead helper process must not become a site that
silently stopped recording.

## The protocol, if you would rather write your own

`detect.py` is a reference, not a requirement. Anything that speaks this is a detector:

```
stdin    raw RGB24, width x height x 3 bytes per frame, back to back. No header.

stdout   {"ready":true,"model":"yolox-nano","classes":80,"input":[416,416]}
         {"d":[{"c":"person","p":0.91,"x":0.31,"y":0.22,"w":0.08,"h":0.30}]}
         {"d":[]}

stderr   anything. OpenTrueView logs it, and shows it first when something goes wrong.
```

Three rules:

1. **One line per frame, always, including empty ones.** Nothing on the wire carries a frame
   number, so the count is the only thing keeping the two sides in step. Answer only when you
   found something and every box after the first miss belongs to a different moment, silently.
2. **Boxes are fractions of the frame you were handed**, not pixels. Frames arrive stretched to
   the agreed size rather than letterboxed, which is what makes that work — an axis-aligned
   stretch preserves fractions in each axis. Letterbox internally if you like, as long as what
   comes back is fractions of what you were given.
3. **Class names are yours.** OpenTrueView matches the site's list against your strings
   case-insensitively and never translates. `config ai --try` prints your names next to the
   site's list and says so when none of them match — which is the failure where a gate looks
   configured and passes nothing.

## What it costs

The pixel differencer is about 0.8% of one core per camera. Inference is one to two orders of
magnitude more per frame, which is why OpenTrueView classifies at 2 fps by default rather than 4, and
why `--threads` on `detect.py` defaults to 2: the recorder is on this box too, and it is the
reason the footage exists.

Watch it on `/machine.html`, which counts processes and CPU.

## What has actually been run

~~This script has been reviewed and never run.~~ **Run on 2026-08-22** against `yolox_nano.onnx`
and this fleet's own cameras — Python 3.12.10, onnxruntime 1.19.2, numpy 2.5.2. It loaded on its
first execution, answered a blank frame correctly, and its boxes land **to the pixel**: on cam-30
the `keyboard` box sits exactly on the keyboard and the `laptop` box exactly on the monitor,
checked by burning them into the frame the model was given rather than by trusting the numbers.

Also measured: **15% of one core and 78 MB per camera** at 2 fps, which is about 19× the pixel
differencer and roughly 2.1 cores across a fourteen-camera fleet. Not free. Switch it on per
camera and watch `/machine.html` — note the detector is a Python process, so it lands in the
machine total rather than in the OpenTrueView column, and the ffmpeg count moves by one per camera.

**What it has not had is a night.** Every figure here comes from single frames pulled by hand and
one four-minute recording run. Whether 0.40 is the right confidence floor for these scenes, and
how often a nano model misses a person at the distances these cameras see, are questions only a
long run answers.
