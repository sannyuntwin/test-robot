"""
Santa Robot Studio - hand tracker.

Reads a webcam, tracks one hand with MediaPipe, classifies a few gestures and
sends one small JSON message per frame over UDP to Santa Robot Studio on this PC.
This script never talks to the robot controller; the app decides
what a gesture does and runs every move through its own interlocks.

    python hand_tracker.py                 # camera 0, UDP 127.0.0.1:50555
    python hand_tracker.py --camera 1      # another camera
    python hand_tracker.py --no-preview    # no OpenCV window

Keys in the preview window: Q or Esc = quit.
"""

from __future__ import annotations

import argparse
import json
import math
import os
import socket
import sys
import time
import urllib.request

MODEL_URL = ("https://storage.googleapis.com/mediapipe-models/hand_landmarker/"
             "hand_landmarker/float16/latest/hand_landmarker.task")
PROTOCOL_VERSION = 1

# MediaPipe hand landmark indices
WRIST = 0
THUMB_CMC, THUMB_MCP, THUMB_IP, THUMB_TIP = 1, 2, 3, 4
INDEX_MCP, INDEX_PIP, INDEX_TIP = 5, 6, 8
MIDDLE_MCP, MIDDLE_PIP, MIDDLE_TIP = 9, 10, 12
RING_PIP, RING_TIP = 14, 16
PINKY_MCP, PINKY_PIP, PINKY_TIP = 17, 18, 20

BONES = [(0, 1), (1, 2), (2, 3), (3, 4), (0, 5), (5, 6), (6, 7), (7, 8),
         (5, 9), (9, 10), (10, 11), (11, 12), (9, 13), (13, 14), (14, 15), (15, 16),
         (13, 17), (0, 17), (17, 18), (18, 19), (19, 20)]

GESTURES = ("NONE", "UNKNOWN", "OPEN_PALM", "FIST", "POINT", "THUMBS_UP", "PINCH")


# ---------------------------------------------------------------------------
# Gesture classification (pure functions: no camera or MediaPipe needed)
# ---------------------------------------------------------------------------

def dist(a, b) -> float:
    return math.hypot(a[0] - b[0], a[1] - b[1])


def finger_extended(lm) -> dict:
    """Which fingers are straight. lm = 21 (x, y) points in image coordinates (0..1)."""
    wrist = lm[WRIST]
    ext = {}
    for name, tip, pip in (("index", INDEX_TIP, INDEX_PIP), ("middle", MIDDLE_TIP, MIDDLE_PIP),
                           ("ring", RING_TIP, RING_PIP), ("pinky", PINKY_TIP, PINKY_PIP)):
        # A straight finger has its tip clearly farther from the wrist than its middle joint.
        ext[name] = dist(lm[tip], wrist) > dist(lm[pip], wrist) * 1.15
    # Thumb is straight when its tip is well away from the palm (index and pinky knuckles).
    ext["thumb"] = (dist(lm[THUMB_TIP], lm[INDEX_MCP]) > dist(lm[THUMB_IP], lm[INDEX_MCP]) * 1.1
                    and dist(lm[THUMB_TIP], lm[PINKY_MCP]) > dist(lm[THUMB_MCP], lm[PINKY_MCP]))
    return ext


def hand_size(lm) -> float:
    return max(dist(lm[WRIST], lm[MIDDLE_MCP]), 1e-6)


def classify(lm) -> str:
    """Return one of GESTURES for a single frame (no smoothing)."""
    size = hand_size(lm)
    ext = finger_extended(lm)
    fingers = [ext["index"], ext["middle"], ext["ring"], ext["pinky"]]

    if dist(lm[THUMB_TIP], lm[INDEX_TIP]) < 0.30 * size and not ext["index"]:
        return "PINCH"
    if all(fingers):
        return "OPEN_PALM"
    if not any(fingers):
        thumb_up = (ext["thumb"]
                    and lm[THUMB_TIP][1] < lm[THUMB_IP][1] < lm[THUMB_MCP][1]
                    and lm[THUMB_TIP][1] < lm[INDEX_MCP][1] - 0.25 * size)
        return "THUMBS_UP" if thumb_up else "FIST"
    if fingers == [True, False, False, False]:
        return "POINT"
    return "UNKNOWN"


class GestureDebouncer:
    """Reports a gesture only after it was seen in `frames` consecutive frames."""

    def __init__(self, frames: int = 4):
        self.frames = frames
        self.stable = "NONE"
        self._candidate = "NONE"
        self._count = 0

    def update(self, raw: str) -> str:
        if raw == self._candidate:
            self._count += 1
        else:
            self._candidate, self._count = raw, 1
        # Losing the hand or making a fist is reported at once: those mean "stop".
        if raw in ("NONE", "FIST") or self._count >= self.frames:
            self.stable = raw
        return self.stable


def build_message(seq: int, fps: float, hand, raw: str, stable: str) -> dict:
    """hand = None or (landmarks[(x, y, z)], handedness, score)."""
    msg = {"v": PROTOCOL_VERSION, "seq": seq, "t": round(time.time(), 3), "fps": round(fps, 1)}
    if hand is None:
        msg.update(hand=False, gesture="NONE", raw="NONE")
        return msg
    pts, handedness, score = hand
    lm = [(p[0], p[1]) for p in pts]
    palm = ((lm[WRIST][0] + lm[INDEX_MCP][0] + lm[MIDDLE_MCP][0] + lm[PINKY_MCP][0]) / 4,
            (lm[WRIST][1] + lm[INDEX_MCP][1] + lm[MIDDLE_MCP][1] + lm[PINKY_MCP][1]) / 4)
    dx, dy = lm[INDEX_TIP][0] - lm[INDEX_MCP][0], lm[INDEX_TIP][1] - lm[INDEX_MCP][1]
    n = math.hypot(dx, dy) or 1.0
    r4 = lambda v: round(float(v), 4)  # noqa: E731
    msg.update(
        hand=True, gesture=stable, raw=raw, handedness=handedness, score=r4(score),
        palm=[r4(palm[0]), r4(palm[1])],
        index_tip=[r4(lm[INDEX_TIP][0]), r4(lm[INDEX_TIP][1])],
        point_dir=[r4(dx / n), r4(dy / n)],
        size=r4(hand_size(lm)),
        landmarks=[[r4(x), r4(y)] for x, y in lm],
    )
    return msg


# ---------------------------------------------------------------------------
# MediaPipe detector (new Tasks API, falls back to the legacy Solutions API)
# ---------------------------------------------------------------------------

def make_detector(model_path: str):
    import mediapipe as mp

    try:
        from mediapipe.tasks import python as mp_tasks
        from mediapipe.tasks.python import vision

        if not os.path.exists(model_path):
            print(f"Downloading hand model to {model_path} ...")
            urllib.request.urlretrieve(MODEL_URL, model_path)
        options = vision.HandLandmarkerOptions(
            base_options=mp_tasks.BaseOptions(model_asset_path=model_path),
            running_mode=vision.RunningMode.VIDEO,
            num_hands=1,
            min_hand_detection_confidence=0.6,
            min_hand_presence_confidence=0.6,
            min_tracking_confidence=0.5)
        landmarker = vision.HandLandmarker.create_from_options(options)

        def detect(rgb, ts_ms: int):
            image = mp.Image(image_format=mp.ImageFormat.SRGB, data=rgb)
            result = landmarker.detect_for_video(image, ts_ms)
            if not result.hand_landmarks:
                return None
            pts = [(p.x, p.y, p.z) for p in result.hand_landmarks[0]]
            h = result.handedness[0][0]
            return pts, h.category_name, h.score

        return detect, "MediaPipe Tasks HandLandmarker"
    except Exception as ex:  # model download blocked, old mediapipe, ...
        print(f"Tasks API not available ({ex}); trying legacy mediapipe.solutions.hands")

    hands = mp.solutions.hands.Hands(max_num_hands=1, model_complexity=1,
                                     min_detection_confidence=0.6, min_tracking_confidence=0.5)

    def detect_legacy(rgb, _ts_ms: int):
        result = hands.process(rgb)
        if not result.multi_hand_landmarks:
            return None
        pts = [(p.x, p.y, p.z) for p in result.multi_hand_landmarks[0].landmark]
        h = result.multi_handedness[0].classification[0]
        return pts, h.label, h.score

    return detect_legacy, "MediaPipe Solutions Hands (legacy)"


# ---------------------------------------------------------------------------
# Main loop
# ---------------------------------------------------------------------------

def draw_preview(cv2, frame, hand, stable: str, raw: str, fps: float):
    h, w = frame.shape[:2]
    if hand is not None:
        pts = [(int(p[0] * w), int(p[1] * h)) for p in hand[0]]
        for a, b in BONES:
            cv2.line(frame, pts[a], pts[b], (200, 200, 200), 2)
        for i, p in enumerate(pts):
            cv2.circle(frame, p, 6 if i == INDEX_TIP else 4, (0, 140, 255) if i == INDEX_TIP else (255, 255, 255), -1)
    colour = {"OPEN_PALM": (80, 200, 80), "FIST": (60, 60, 230), "POINT": (255, 160, 40),
              "THUMBS_UP": (220, 120, 220), "PINCH": (0, 200, 255)}.get(stable, (160, 160, 160))
    cv2.rectangle(frame, (0, 0), (w, 44), (20, 20, 20), -1)
    cv2.putText(frame, f"{stable}   (raw {raw})   {fps:4.1f} fps", (10, 30),
                cv2.FONT_HERSHEY_SIMPLEX, 0.8, colour, 2)
    cv2.putText(frame, "Point + hold = lock, thumbs-up = move, fist = stop.  Q / Esc = quit",
                (10, h - 12), cv2.FONT_HERSHEY_SIMPLEX, 0.5, (200, 200, 200), 1)


def main(argv=None) -> int:
    ap = argparse.ArgumentParser(description="Santa Robot Studio hand tracker")
    ap.add_argument("--camera", type=int, default=0, help="camera index (default 0)")
    ap.add_argument("--host", default="127.0.0.1", help="receiver address (keep 127.0.0.1)")
    ap.add_argument("--port", type=int, default=50555, help="receiver UDP port (default 50555)")
    ap.add_argument("--width", type=int, default=640)
    ap.add_argument("--height", type=int, default=480)
    ap.add_argument("--no-preview", action="store_true", help="do not open the preview window")
    ap.add_argument("--model", default=os.path.join(os.path.dirname(os.path.abspath(__file__)), "hand_landmarker.task"))
    args = ap.parse_args(argv)

    import cv2  # imported here so the classifier can be tested without OpenCV

    detect, backend = make_detector(args.model)
    print(f"Hand detector: {backend}")

    api = cv2.CAP_DSHOW if sys.platform.startswith("win") else cv2.CAP_ANY
    cap = cv2.VideoCapture(args.camera, api)
    if not cap.isOpened():
        print(f"Cannot open camera {args.camera}. Try --camera 1.")
        return 2
    cap.set(cv2.CAP_PROP_FRAME_WIDTH, args.width)
    cap.set(cv2.CAP_PROP_FRAME_HEIGHT, args.height)

    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    target = (args.host, args.port)
    print(f"Sending gestures to udp://{args.host}:{args.port}  (Ctrl+C or Q to stop)")

    debounce = GestureDebouncer(frames=4)
    seq, last_ts, fps, last_time = 0, 0, 0.0, time.perf_counter()
    try:
        while True:
            ok, frame = cap.read()
            if not ok:
                print("Camera frame not available.")
                time.sleep(0.05)
                continue
            frame = cv2.flip(frame, 1)  # mirror: moving your hand right moves it right on screen
            rgb = cv2.cvtColor(frame, cv2.COLOR_BGR2RGB)

            ts = max(int(time.monotonic() * 1000), last_ts + 1)  # Tasks API needs increasing timestamps
            last_ts = ts
            hand = detect(rgb, ts)

            raw = classify([(p[0], p[1]) for p in hand[0]]) if hand else "NONE"
            stable = debounce.update(raw)

            now = time.perf_counter()
            dt = now - last_time
            last_time = now
            if dt > 0:
                fps = 1.0 / dt if fps == 0 else fps * 0.9 + (1.0 / dt) * 0.1

            seq += 1
            sock.sendto(json.dumps(build_message(seq, fps, hand, raw, stable),
                                   separators=(",", ":")).encode("ascii"), target)

            if not args.no_preview:
                draw_preview(cv2, frame, hand, stable, raw, fps)
                cv2.imshow("Santa hand tracker", frame)
                if cv2.waitKey(1) & 0xFF in (ord("q"), 27):
                    break
    except KeyboardInterrupt:
        pass
    finally:
        # Tell the app the hand is gone so nothing stays "held".
        try:
            sock.sendto(json.dumps(build_message(seq + 1, fps, None, "NONE", "NONE")).encode("ascii"), target)
        except OSError:
            pass
        cap.release()
        if not args.no_preview:
            cv2.destroyAllWindows()
    return 0


if __name__ == "__main__":
    sys.exit(main())
