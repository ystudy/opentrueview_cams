#!/usr/bin/env python3
"""
A reference detector for OpenTrueView's object tier.

OpenTrueView ships no model and no inference runtime. This script is the other half of the
contract - about two hundred lines of text with no binaries in it - so that a site can point
OpenTrueView at whichever permitted model it chose without anybody writing this from scratch.

The protocol, in full:

    stdin    raw RGB24 frames, --size wide by --size high, 3 bytes per pixel, back to back.
             No header and no framing: the size is agreed on the command line.

    stdout   one line of JSON per frame, ALWAYS, including empty ones. The first line is a
             handshake. Boxes are fractions of the frame you were handed, not pixels.

               {"ready":true,"model":"yolox-nano","classes":80,"input":[640,360]}
               {"d":[{"c":"person","p":0.91,"x":0.31,"y":0.22,"w":0.08,"h":0.30}]}
               {"d":[]}

    stderr   anything you like. OpenTrueView logs it against the camera, and shows it first when
             something goes wrong - which is when it is worth the most.

One line per frame is the load-bearing part. Nothing on the wire carries a frame number, so
the count is the only thing keeping the two sides in step; answer only when you found
something and every box after the first miss belongs to a different moment, silently.

--size is WHAT OPENTRUEVIEW SENDS, and it is not the model's input size. Set it to the camera's
substream shape - 640x360 on this fleet - and let this script resize. That is the way round it
has to be, and it was measured rather than assumed:

    OpenTrueView stretches to whatever --size says, because an axis-aligned stretch preserves
    fractions in each axis and that is what makes the box contract trivially correct. Point
    --size at a square model input and you are stretching a 16:9 camera to 1:1 before anything
    has looked at it. Against four cameras on this fleet, letterboxing instead of stretching
    raised the best score on three of them - 0.121 to 0.241 on one, 0.069 to 0.192 on another -
    and it helps most on the marginal scenes, which are the ones where it decides anything.

So: OpenTrueView sends the camera's own shape, and this script letterboxes to the model's input the
way YOLOX's own preprocessing does, then maps the boxes back to fractions of the frame it was
handed. Every detector has to do some version of this; it is ordinary preprocessing and it
belongs on the side that knows what the model wants.

    Install:  pip install onnxruntime numpy
    Run:      detect.py --model yolox_nano.onnx --size 640x360

Licence: YOLOX, NanoDet and MobileNet-SSD are Apache-2.0 and are fine here. Ultralytics YOLO
(v5/v8/v11) is AGPL-3.0 and must not be used in OpenTrueView - see 'config ai --models'. Check the
weights as well as the code; a permissively licensed project can publish checkpoints trained on
data with terms of its own.

RUN, on 2026-08-22, against yolox_nano.onnx and this fleet's own cameras - Python 3.12.10,
onnxruntime 1.19.2, numpy 2.5.2. It loaded, answered a blank frame correctly, and found a car on
cam-26 at 0.66 and one on cam-21 at 0.37. What it has NOT had is a night: every number here comes
from single frames pulled by hand.

One thing found by running it, worth knowing before pinning onnxruntime: **1.29 and 1.22 both
failed on this host** with "DLL load failed ... initialization routine failed", because the
Visual C++ runtime here is 14.26 from 2020 and those builds want a newer one. 1.19.2 works. If
that error appears, pin an older onnxruntime before reaching for a machine-wide redistributable.
"""

import argparse
import json
import sys

try:
    import numpy as np
except ImportError:
    sys.stderr.write("numpy is not installed. Try: pip install numpy onnxruntime\n")
    sys.exit(1)

try:
    import onnxruntime as ort
except ImportError:
    sys.stderr.write("onnxruntime is not installed. Try: pip install onnxruntime\n")
    sys.exit(1)


# The 80 COCO classes, in the order every model trained on COCO emits them. Override with
# --labels if your model was trained on something else, or the names will be confidently wrong.
COCO = [
    "person", "bicycle", "car", "motorcycle", "airplane", "bus", "train", "truck", "boat",
    "traffic light", "fire hydrant", "stop sign", "parking meter", "bench", "bird", "cat",
    "dog", "horse", "sheep", "cow", "elephant", "bear", "zebra", "giraffe", "backpack",
    "umbrella", "handbag", "tie", "suitcase", "frisbee", "skis", "snowboard", "sports ball",
    "kite", "baseball bat", "baseball glove", "skateboard", "surfboard", "tennis racket",
    "bottle", "wine glass", "cup", "fork", "knife", "spoon", "bowl", "banana", "apple",
    "sandwich", "orange", "broccoli", "carrot", "hot dog", "pizza", "donut", "cake", "chair",
    "couch", "potted plant", "bed", "dining table", "toilet", "tv", "laptop", "mouse",
    "remote", "keyboard", "cell phone", "microwave", "oven", "toaster", "sink", "refrigerator",
    "book", "clock", "vase", "scissors", "teddy bear", "hair drier", "toothbrush",
]


def size(text):
    parts = text.lower().replace(",", "x").split("x")
    if len(parts) != 2:
        raise argparse.ArgumentTypeError("write a size as 416x416")
    return int(parts[0]), int(parts[1])


def read_exactly(stream, count):
    """One whole frame, or None at end of stream. A short read is normal on a pipe."""
    chunks = []
    got = 0
    while got < count:
        chunk = stream.read(count - got)
        if not chunk:
            return None
        chunks.append(chunk)
        got += len(chunk)
    return b"".join(chunks)


def resize(img, width, height):
    """
    Bilinear resize, in numpy, because the alternative is a dependency.

    OpenCV or Pillow would each do this in one line and each would be a third thing a site has to
    install correctly before any of this works. Twenty lines of numpy is the cheaper trade for a
    script whose whole job is to be easy to get running.
    """
    h, w = img.shape[:2]
    if (w, h) == (width, height):
        return img

    # Sample at pixel centres, or everything lands half a pixel up and left of where it belongs.
    x = (np.arange(width) + 0.5) * w / width - 0.5
    y = (np.arange(height) + 0.5) * h / height - 0.5

    x0 = np.clip(np.floor(x).astype(int), 0, w - 1)
    y0 = np.clip(np.floor(y).astype(int), 0, h - 1)
    x1 = np.clip(x0 + 1, 0, w - 1)
    y1 = np.clip(y0 + 1, 0, h - 1)

    fx = np.clip(x - x0, 0, 1)[None, :, None]
    fy = np.clip(y - y0, 0, 1)[:, None, None]

    a = img[np.ix_(y0, x0)] * (1 - fx) + img[np.ix_(y0, x1)] * fx
    b = img[np.ix_(y1, x0)] * (1 - fx) + img[np.ix_(y1, x1)] * fx

    return a * (1 - fy) + b * fy


def letterbox(img, width, height):
    """
    Fits the frame into the model's input without changing its shape, padding the rest.

    Returns the canvas and the scale used, because the scale is what maps a box in model pixels
    back to a box in the frame OpenTrueView sent - and getting that wrong puts every box somewhere
    plausible and wrong, which is the one failure nothing downstream can see.

    Padded bottom-right with 114 grey, which is what YOLOX's own preprocessing does. Centring the
    picture instead would need the offset carried through the mapping as well as the scale; there
    is no accuracy in it, and there is one more thing to get wrong.
    """
    h, w = img.shape[:2]
    r = min(width / w, height / h)
    fitted = resize(img.astype(np.float32), max(1, int(round(w * r))), max(1, int(round(h * r))))

    canvas = np.full((height, width, 3), 114.0, dtype=np.float32)
    canvas[:fitted.shape[0], :fitted.shape[1]] = fitted

    return canvas, r


def yolox_decode(raw, width, height):
    """
    Undo YOLOX's grid encoding, which its ONNX export leaves for the caller to do.

    Output is (1, N, 5 + classes): cx, cy, w, h, objectness, then one score per class, with the
    first four in units of their own feature-map cell. The three strides are fixed by the
    architecture rather than by the export.
    """
    grids, expanded = [], []

    for stride in (8, 16, 32):
        gh, gw = height // stride, width // stride
        yv, xv = np.meshgrid(np.arange(gh), np.arange(gw), indexing="ij")
        grids.append(np.stack((xv, yv), 2).reshape(1, -1, 2))
        expanded.append(np.full((1, gh * gw, 1), stride))

    grid = np.concatenate(grids, 1)
    strides = np.concatenate(expanded, 1)

    out = raw.copy()
    out[..., :2] = (out[..., :2] + grid) * strides
    out[..., 2:4] = np.exp(out[..., 2:4]) * strides
    return out


def nms(boxes, scores, threshold):
    """Plain greedy non-maximum suppression. Boxes are x1, y1, x2, y2."""
    x1, y1, x2, y2 = boxes[:, 0], boxes[:, 1], boxes[:, 2], boxes[:, 3]
    areas = np.maximum(0.0, x2 - x1) * np.maximum(0.0, y2 - y1)
    order = scores.argsort()[::-1]

    keep = []
    while order.size > 0:
        best = order[0]
        keep.append(best)

        xx1 = np.maximum(x1[best], x1[order[1:]])
        yy1 = np.maximum(y1[best], y1[order[1:]])
        xx2 = np.minimum(x2[best], x2[order[1:]])
        yy2 = np.minimum(y2[best], y2[order[1:]])

        overlap = np.maximum(0.0, xx2 - xx1) * np.maximum(0.0, yy2 - yy1)
        union = areas[best] + areas[order[1:]] - overlap

        # A zero-area box would otherwise divide by zero and suppress everything after it.
        iou = np.where(union > 0, overlap / np.maximum(union, 1e-9), 0.0)
        order = order[1:][iou <= threshold]

    return keep


def main():
    ap = argparse.ArgumentParser(description="A OpenTrueView object detector, over stdin and stdout.")
    ap.add_argument("--model", required=True, help="path to the .onnx file")
    ap.add_argument("--size", type=size, default=(640, 360),
                    help="what OpenTrueView sends - the camera substream shape, NOT the model input")
    ap.add_argument("--conf", type=float, default=0.25, help="drop anything under this")
    ap.add_argument("--nms", type=float, default=0.45, help="overlap above which duplicates are merged")
    ap.add_argument("--labels", help="a file of class names, one per line. Default is COCO's 80")
    ap.add_argument("--rgb", action="store_true",
                    help="the model wants RGB. YOLOX wants BGR, which is the default")
    ap.add_argument("--threads", type=int, default=2,
                    help="the recorder is on this box too - leave it some cores")
    args = ap.parse_args()

    width, height = args.size

    labels = COCO
    if args.labels:
        with open(args.labels, encoding="utf-8") as f:
            labels = [line.strip() for line in f if line.strip()]

    options = ort.SessionOptions()
    options.intra_op_num_threads = args.threads
    options.inter_op_num_threads = 1

    try:
        session = ort.InferenceSession(args.model, options, providers=["CPUExecutionProvider"])
    except Exception as ex:                                   # noqa: BLE001 - it goes to stderr
        # This is the line OpenTrueView shows first when the check fails, so it has to say the path.
        sys.stderr.write(f"could not load {args.model}: {ex}\n")
        sys.exit(1)

    name = session.get_inputs()[0].name
    model_shape = session.get_inputs()[0].shape

    # Read off the model rather than asked for on the command line. It is the one place the
    # answer is not a matter of opinion, and it is the number every box's position depends on.
    # A dynamic axis comes back as a string; fall back to what OpenTrueView is sending.
    def axis(index, fallback):
        v = model_shape[index] if len(model_shape) > index else None
        return v if isinstance(v, int) and v > 0 else fallback

    model_size = (axis(3, width), axis(2, height))

    if model_size != (width, height):
        # Not a fault. Sending the camera's own shape and letting this script letterbox is the
        # arrangement that works better - see the note at the top - so this says what is
        # happening rather than warning about it.
        sys.stderr.write(f"OpenTrueView sends {width}x{height}; this model wants "
                         f"{model_size[0]}x{model_size[1]}, so frames are letterboxed into it\n")

    stem = args.model.replace("\\", "/").rsplit("/", 1)[-1]

    print(json.dumps({"ready": True, "model": stem,
                      "classes": len(labels), "input": [width, height]}), flush=True)

    frame_bytes = width * height * 3
    stdin = sys.stdin.buffer

    while True:
        raw = read_exactly(stdin, frame_bytes)
        if raw is None:
            return                                            # OpenTrueView closed the pipe

        try:
            found = detect(session, name, raw, width, height, labels, args, model_size)
        except Exception as ex:                               # noqa: BLE001
            # One bad frame must cost one frame, never the process: dying here would leave
            # OpenTrueView's gate open for the rest of the night, which is safe but useless.
            sys.stderr.write(f"frame failed: {ex}\n")
            sys.stderr.flush()
            found = []

        # ALWAYS a line, even an empty one. See the note at the top: this is the sync.
        print(json.dumps({"d": found}), flush=True)


def detect(session, name, raw, width, height, labels, args, model_size):
    image = np.frombuffer(raw, dtype=np.uint8).reshape(height, width, 3)

    if not args.rgb:
        image = image[:, :, ::-1]                             # RGB -> BGR, which YOLOX wants

    # Letterboxed to the model's input rather than stretched to it. See the note at the top: on
    # this fleet that is worth up to 2.8x on the marginal scenes, which are the ones that matter.
    mw, mh = model_size
    canvas, scale = letterbox(image, mw, mh)

    # YOLOX takes raw 0-255 rather than a normalised tensor, which is unusual and is why there
    # is no /255 here. A model that wants normalising needs it added.
    tensor = np.ascontiguousarray(canvas.transpose(2, 0, 1)[None], dtype=np.float32)

    raw_out = session.run(None, {name: tensor})[0]

    # An export made with --decode_in_inference has done the grid arithmetic already; its boxes
    # are in pixels and are far larger than a feature-map cell. Guessing from magnitude is ugly
    # and it beats getting it silently wrong in one direction for ever.
    decoded = raw_out if raw_out[..., 2:4].max() > mw else yolox_decode(raw_out, mw, mh)

    predictions = decoded[0]
    scores = predictions[:, 4:5] * predictions[:, 5:]
    classes = scores.argmax(1)
    best = scores.max(1)

    keep = best > args.conf
    if not keep.any():
        return []

    boxes = predictions[keep][:, :4]
    best, classes = best[keep], classes[keep]

    # centre x, centre y, w, h  ->  x1, y1, x2, y2
    corners = np.empty_like(boxes)
    corners[:, 0] = boxes[:, 0] - boxes[:, 2] / 2
    corners[:, 1] = boxes[:, 1] - boxes[:, 3] / 2
    corners[:, 2] = boxes[:, 0] + boxes[:, 2] / 2
    corners[:, 3] = boxes[:, 1] + boxes[:, 3] / 2

    found = []

    for label in np.unique(classes):
        mine = classes == label
        for index in nms(corners[mine], best[mine], args.nms):
            x1, y1, x2, y2 = corners[mine][index] / scale     # model pixels -> sent-frame pixels

            # Fractions of the frame we were given, clamped: a box half off the edge is a real
            # detection of something half out of shot, and a negative fraction is not drawable.
            x1, x2 = max(0.0, x1 / width), min(1.0, x2 / width)
            y1, y2 = max(0.0, y1 / height), min(1.0, y2 / height)

            found.append({
                "c": labels[label] if label < len(labels) else f"class{label}",
                "p": round(float(best[mine][index]), 3),
                "x": round(float(x1), 4),
                "y": round(float(y1), 4),
                "w": round(float(x2 - x1), 4),
                "h": round(float(y2 - y1), 4),
            })

    return found


if __name__ == "__main__":
    try:
        main()
    except KeyboardInterrupt:
        pass
    except BrokenPipeError:
        pass                                                  # OpenTrueView went away first
