# Hand tracker

`hand_tracker.py` reads the laptop camera, tracks one hand with MediaPipe and sends
the recognised gesture and fingertip position to Santa Robot Studio over UDP on this
PC (`127.0.0.1:50555`). **It never talks to the robot controller.** Santa Robot
Studio decides what to do with the gestures and runs every move through its normal
interlocks (see User guide §6, SRS-F-19 and SRS-S-10).

## Setup (once)
Needs 64-bit Python 3.10 or later (tested with 3.14 and MediaPipe 1.3).

```
cd C:\Files\C#Projects\SantaRobotStudio\HandTracker
py -3.14 -m venv .venv
.venv\Scripts\python -m pip install -r requirements.txt
```

On first start the script downloads the hand model (`hand_landmarker.task`,
about 8 MB) next to itself. If the PC has no internet, download it from
https://storage.googleapis.com/mediapipe-models/hand_landmarker/hand_landmarker/float16/latest/hand_landmarker.task
and put it in this folder.

## Run
1. Santa Robot Studio → **✋ Hand control** → **Start listening**.
2. In this folder: `.venv\Scripts\python hand_tracker.py`
   (`--camera 1` for another camera, `--no-preview` to hide the OpenCV window).
3. Q or Esc in the preview window quits. Quitting during a robot move sends STOP.

## Gestures
| Gesture | Hand control |
|---|---|
| Index finger only (point) | Aim: the cursor follows the fingertip. Hold still 1 s to lock the target |
| Thumbs up (other fingers curled) | Move to the locked target (once per lock, only when *Allow hand moves* is on) |
| Fist | Clear the target; during a move: STOP |
| No hand / tracker closed | Clear the target; during a move: STOP |
| Open palm, pinch | Nothing (target kept) |

A gesture is reported after it has been seen in 4 frames in a row (about
0.13 s at 30 fps). A fist and a lost hand are reported at once.

Only the central 70 % of the camera image is used (the dashed box in the app),
so the hand never leaves the picture at the edge.

## Message format (UDP JSON, one per frame)
```
{"v":1,"seq":12,"t":1733470000.123,"fps":29.8,"hand":true,"gesture":"POINT","raw":"POINT",
 "handedness":"Right","score":0.97,"palm":[0.51,0.64],"index_tip":[0.44,0.41],
 "point_dir":[-0.12,-0.99],"size":0.22,"landmarks":[[x,y], ... 21 points]}
```
Coordinates are 0..1 in the mirrored camera image (x right, y down).
