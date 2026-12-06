# SI-01 Software Requirements Specification

| Item | Value |
|---|---|
| Product | Santa Robot Studio |
| Version | 2.0.0 |
| Status | Baselined for release 2.0.0 |
| Standard reference | ISO/IEC 29110 SI.2 (Software requirements analysis) · ISO/IEC 12207 6.4.2 / 6.4.3 |
| Owner | Project lead |

Every requirement has a stable ID. IDs are never reused; a removed requirement is marked *Withdrawn*. Each requirement is verified by at least one test listed in [SI-03 Traceability Matrix](SI-03-Traceability-Matrix.md).

**Verification method:** U = unit test, I = integration self-test (simulated controller), H = hardware test case on a real controller, R = review/inspection.

## 1. Purpose and scope

Santa Robot Studio is a Windows desktop application that lets a trained operator monitor and jog an Epson 6-axis robot (C8 series, CX7) through an RC800 controller over **Remote Ethernet**, teach points, and run point sequences or controller programs.

**Out of scope:** safety functions. The application is *not* a safety-related control system. Personnel safety relies on the controller, its safety board, guarding and the hardware emergency stop.

## 2. Users and operating environment

| Item | Description |
|---|---|
| Users | Trained robot operators and commissioning engineers |
| Platform | Windows 10/11 x64, .NET 10 desktop runtime |
| Controller | Epson RC800 (RC+ 8), Remote Ethernet enabled, AUTO mode |
| Robots | C8-A701, C8-A901, C8-A1401, CX7-A901 |
| Network | Dedicated Ethernet link PC ↔ controller (default 192.168.0.1:5000) |

## 3. Functional requirements

| ID | Requirement | Verify |
|---|---|---|
| SRS-F-01 | The software shall connect to the controller by IP address, TCP port and Remote Ethernet password, and log out cleanly on disconnect. The password shall not be stored. | I, H |
| SRS-F-02 | While connected, the software shall read the controller status every 500 ms and display mode, ready, motor, E-stop, safeguard, error/warning code and task state. | U, I, H |
| SRS-F-03 | On connect, the software shall read the robot model and select the matching joint-limit profile. An unknown model shall block motion. | U, I |
| SRS-F-04 | The software shall read the actual pose (X, Y, Z, U, V, W and J1–J6) on demand and, when *Live update* is on, with every status poll. | U, I, H |
| SRS-F-05 | The operator shall be able to switch motors ON and OFF. The state shown shall come only from an explicit controller readback. | U, I, H |
| SRS-F-06 | The operator shall be able to reset controller errors and the E-stop latch (`$Reset`). | I, H |
| SRS-F-07 | The operator shall be able to jog each joint (J1–J6) and each Cartesian axis (X, Y, Z, U, V, W in the base frame), in *step* mode (one move per click) or *hold* mode (moves while held). Step size: joint ≤ 10°, linear ≤ 50 mm, orientation ≤ 10°. | U, I, H |
| SRS-F-08 | Power (Low/High), speed (1–100 %) and acceleration (1–100 %) shall be applied to the controller before every motion command. | U, I |
| SRS-F-09 | The operator shall be able to teach a point from the actual robot position, re-teach, rename, comment, edit joint values, reorder and delete points. | H, R |
| SRS-F-10 | Points shall be exportable to and importable from JSON. Import shall reject files > 2 MB, more than 1000 points in total, and points outside the selected model's limits. | R, H |
| SRS-F-11 | The operator shall be able to move the robot to a selected point by a joint move (`Go`). | I, H |
| SRS-F-12 | The operator shall be able to run all points in order, once or repeating until STOP, and pause/continue the sequence between moves. | H |
| SRS-F-13 | The operator shall be able to start a controller main function (0–63) and pause, continue and stop controller programs. | I, H |
| SRS-F-14 | The operator shall be able to read a digital or memory I/O bit. | I |
| SRS-F-15 | The operator shall be able to read the controller's configured joint ranges (pulses) for diagnosis. | U |
| SRS-F-16 | All commands and responses shall be shown in a command log, with an option to hide status polling. | R |
| SRS-F-17 | An offline workspace shall allow points to be edited and previewed on a generic 3D model without sending any controller command. | U, R |
| SRS-F-18 | The software shall remember the last controller IP address and port (not the password). | R |
| SRS-F-19 | Hand control: the software shall track the operator's hand with a camera (MediaPipe helper on the same PC, UDP on 127.0.0.1 only) and map the index fingertip in the central 70 % of the image onto a work-area box (X/Y range, working height Z, orientation) set by the operator. Pointing and holding still for 1 s locks a target; a thumbs-up requests a straight-line move to it at the working height (vertical first, then horizontal, tool orientation unchanged). | U, I, H |

## 4. Safety-related requirements

These requirements reduce the risk of unintended motion caused by the software. They do **not** make the software a safety function (see §1).

| ID | Requirement | Verify |
|---|---|---|
| SRS-S-01 | Motion commands shall be possible only after the operator presses ENABLE MOTION and confirms that the cell is clear and the hardware E-stop is within reach. | H, R |
| SRS-S-02 | Motion shall be disabled automatically on: STOP, E-stop/safeguard/error seen in status, any controller fault, disconnect, robot model change, and 2 minutes without a motion command. | H, R |
| SRS-S-03 | Before every motion command the software shall verify: AUTO mode, ready, no error, no E-stop, safeguard closed, no task running or paused, robot 1 selected, motors ON. If any check fails, nothing is sent that moves the robot. | I, H |
| SRS-S-04 | Every joint target (point move, sequence, joint jog) shall be checked against the selected model's catalog joint limits before it is sent. | U, I |
| SRS-S-05 | STOP (button or Esc) shall send `$Abort` and `$Stop` immediately, also while another command is in progress, and shall disable motion. | I, H |
| SRS-S-06 | The user interface shall state that the software STOP is not a safety-rated stop and that a hardware E-stop is required. | R |
| SRS-S-07 | Home, move to point, sequence start, program start and switching to High power shall require an explicit confirmation. | R, H |
| SRS-S-08 | A motor command shall never be repeated automatically. A missing or unreadable motor readback shall be reported as UNKNOWN, never assumed. | U, I |
| SRS-S-09 | Hold-to-jog shall stop when the button is released, the window loses focus, STOP is pressed, a joint limit is reached, or after 30 s. Each segment shall be ≤ 2° (joint) or ≤ 5 mm / 2° (Cartesian). | I, H |
| SRS-S-10 | Hand moves shall be possible only while motion is enabled, Low power is selected, and the operator has switched on *Allow hand moves* and confirmed the warning; they switch off whenever motion is disabled or the work area changes. Targets outside the work area shall be rejected before sending. A thumbs-up shall request at most one move per locked target. During a hand move a fist, the hand leaving the camera view, or no tracker message for 300 ms shall send STOP. Gesture control is not a safety function. | U, I, H |

## 5. Non-functional requirements

| ID | Requirement | Verify |
|---|---|---|
| SRS-N-01 | The STOP button, RESET button and controller status shall always be visible, on every screen. | R |
| SRS-N-02 | The status banner shall tell the operator in plain words whether the robot can move and, if not, the next action. | R, H |
| SRS-N-03 | Malformed or unexpected controller replies shall be rejected with an error; values shall never be guessed. | U |
| SRS-N-04 | Ordinary commands shall time out after 5 s; a single motion command after 120 s. A lost connection shall disable motion and disconnect. | I |
| SRS-N-05 | The build shall treat compiler warnings as errors, and every change shall pass the CI pipeline (build, unit tests, self-test). | R |
