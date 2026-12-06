# SI-04 Test Plan and Test Procedures

| Item | Value |
|---|---|
| Version | 2.0.0 |
| Standard reference | ISO/IEC 29110 SI.3.4 / SI.4 / SI.5 (Test cases and test procedures) · ISO/IEC 12207 6.4.7–6.4.9 · CMMI VER / VAL |

## 1. Test levels

| Level | What | Where | When | Pass criterion |
|---|---|---|---|---|
| Unit | Parsers, limits, settings, preview kinematics | `SantaRobotStudio.Tests` (xUnit) | Every push and PR (CI) | 100 % pass |
| Integration | Full `EpsonClient` protocol against a simulated controller: login, status, motor, jog, Go, STOP during motion, hold-jog, programs, reset, logout | `TestClient --self-test` | Every push and PR (CI) | "ALL n TESTS PASSED" and exit code 0 |
| Soak (leaks) | 200 connect → poll → disconnect cycles against the simulator; every 5th cycle the controller drops the connection | `TestClient --soak 200` | Every push and PR (CI) | Managed memory growth < 512 KB and OS handle growth < 50 ("SOAK PASSED", exit code 0) |
| Runtime and platform (manual) | UI responsiveness, memory over time, failure injection, standard user, DPI, install/uninstall, signature: test cases RT-01 … RT-08 (§4a) | Developer PC with Visual Studio, plus robot cell for RT-03 | Before every release | All RT cases pass, recorded in the test report |
| System / acceptance | Real controller and robot, hardware test cases HW-01 … HW-10 | Robot cell | Before every release, and after any change marked *safety* in the PR | All HW cases pass, recorded in a test report |

## 2. Running the automated tests

```
dotnet build SantaRobotStudio.slnx
dotnet test SantaRobotStudio.Tests
dotnet run --project SantaRobotStudio.TestClient -- --self-test
dotnet run --project SantaRobotStudio.TestClient -- --soak 200
```

CI runs the same steps (`.github/workflows/ci.yml`) and stores the results as the `test-results` artifact.

## 3. Hardware test preconditions

* RC800 in AUTO, Remote Ethernet enabled, RC+ disconnected or Offline.
* Range / XYLim, Tool and Base are configured on the controller. HomeSet is defined.
* Power LOW, speed 5 % or less, the cell is clear, and the tester holds the hardware E-stop.
* Two people are present for HW-07 … HW-10.

## 4. Hardware test cases

| ID | Requirement(s) | Steps | Expected result |
|---|---|---|---|
| HW-01 | F-01, F-02, F-03 | Enter IP/port/password and press Connect | Header shows "● Connected to ip:port". The model is detected and shown green. The banner says MOTION DISABLED. The chips show AUTO / READY / MOTOR OFF. |
| HW-02 | F-02, F-04, N-02 | With Live update on, move the robot from the teach pendant (TEACH mode), then return to AUTO | Pose values change. The banner shows NOT READY (TEACH/TEST mode) while in TEACH and returns to the previous state in AUTO. |
| HW-03 | F-05, S-01, S-03, S-08 | a) Click MOTOR before enabling motion. b) Press ENABLE MOTION and confirm. c) Click MOTOR. d) Click MOTOR again. | a) MOTOR is disabled (needs motion enabled). b) Step 2 ✓. c) The motors switch on and the button turns green "MOTOR ON". Step 3 ✓, banner READY TO MOVE. d) The motors switch off. |
| HW-04 | F-07 | Step mode: jog J1 +0.1°, then −0.1°. World tab: Z +0.1 mm, then −0.1 mm. | The robot moves in the expected direction by the step. The pose updates. The log shows `JTran` / `Move Here`. |
| HW-05 | F-07, S-09 | Hold mode: hold J6 + for 2 s and release. Hold again and press Esc while holding. Hold for 31 s. | The robot moves while held and stops after release (≤ 1 segment). Esc stops it and disables motion. It stops at 30 s with the message "30 s limit reached". |
| HW-06 | F-09, F-10 | Jog to two positions and press T at each. Rename P1. Re-teach P2 with ⟳. Export, delete all, import. | "✓ P1 taught" appears. The rows match the actual pose. The import restores the same values. |
| HW-07 | F-11, S-07 | Select P1 and click ▶ Go. Answer *No*, then repeat and answer *Yes*. | *No*: nothing moves. *Yes*: the robot moves to P1, and the pose matches P1 within 0.1°. |
| HW-08 | F-12, S-02, S-05 | Run Tab: start the sequence with "Repeat until STOP". Press Pause, then Continue, then STOP during a move. | Pause holds after the current move. Continue resumes. STOP halts within the controller's stopping distance. Motion is disabled, and the banner leaves READY. |
| HW-09 | F-06, S-02, S-03, N-02 | With motion enabled, press the hardware E-stop. Release it and press RESET. | Banner E-STOP ACTIVE (red) and motion is auto-disabled. After release and RESET, the banner shows MOTION DISABLED and steps 2/3 reset. |
| HW-11 | F-19, S-10 | Work area: a small box (e.g. 100 × 100 mm) at a safe height, Low power, speed 10 %. Start the tracker, ENABLE MOTION, ALLOW HAND MOVES. (a) Point and hold: target locks; thumbs-up: the robot goes up/down to Z, then straight to the target. Measure the position. (b) Start a move and make a fist: STOP, motion disabled. (c) Start a move and lower the hand out of view: STOP. (d) Close the tracker during a move: STOP. (e) Tick High power: ALLOW HAND MOVES is refused. (f) Check each orientation setting moves the robot the way the hand moves. | (a) Robot reaches the target within 10 mm at the set Z, orientation unchanged. (b)–(d) Robot stops, banner MOTION DISABLED, hand moves off. (e) Refused with a message. (f) Directions match. |
| HW-10 | F-13 | Start main function 0 (a known safe test program). Pause, Continue, Stop program. | Task chip RUNNING → PAUSED → RUNNING → IDLE. |

## 4a. Runtime stability test cases (manual)

Use Visual Studio **Debug → Performance Profiler** (CPU Usage, .NET Object Allocation, Memory Usage) on a Release build, or **Diagnostic Tools** while debugging.

| ID | Procedure | Expected result |
|---|---|---|
| RT-01 UI responsiveness | Connected, live position on. Profile CPU for 5 minutes while jogging, teaching 20 points, switching tabs and scrolling the command log. | No UI-thread stall over 100 ms in the CPU timeline (no "Not responding"). Network work runs on `await`, never `.Result` or `.Wait()`. |
| RT-02 Flat memory | Take a memory snapshot. Then 20× each: open and close the Offline workspace and Commissioning windows, connect and disconnect, import and export points. Take a second snapshot after a forced GC. | Managed heap within ±5 MB of the first snapshot. No `OfflineStudio`, `CommissioningWindow` or `EpsonClient` instances left in the diff. |
| RT-03 Network loss | During a hold-jog at 5 %, pull the network cable. Repeat with the controller powered off. | Robot stops (controller side). Within 5 s the banner shows NOT CONNECTED, message "Connection lost…", motion disabled. An entry appears in `%AppData%\SantaRobotStudio\logs\errors-<date>.log`. The app stays open. |
| RT-04 Corrupt files | (a) Replace `%AppData%\SantaRobotStudio\connection.json` with random text, then start the app. (b) Import a points file with broken JSON, a 3 MB file, and a point outside the joint limits. | (a) App starts with the default address and the message "Saved connection settings could not be read". (b) "Import failed: …" or rejection message, points table unchanged. Each case is logged. No crash. |
| RT-05 Standard user | On the operator PC, log in with a **non-administrator** account. Start the app (no "Run as administrator"), connect, teach, export points, close. | No UAC prompt. All functions work. Settings and logs appear only under that user's `%AppData%\SantaRobotStudio`. |
| RT-06 DPI and monitors | With two monitors at different scaling (for example 100 % and 150–200 % / 4K), drag the window between them, and maximize it on each. Repeat at the smallest supported screen (1366×768 at 125 %). | Text and icons sharp (not blurry) on both. No clipped controls. STOP, banner and TEACH always visible. |
| RT-07 Install and uninstall | (a) Install the MSI (administrator). Start the app from the Start menu as a standard user. (b) Install the next version over it. (c) Uninstall from *Settings → Apps*. | (a) Program in `C:\Program Files\Santa Robot Studio`, Start-menu entry present. (b) Only one entry in *Apps*, new version shown. (c) Program folder and Start-menu entry gone. No `Santa Robot Studio` entry left under `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall`. `%AppData%` data kept. |
| RT-08 Signature | Right-click the installed `SantaRobotStudio.App.exe` and the `.msi` → *Properties → Digital Signatures*. Download the MSI from the GitHub release and run it. | A valid signature with a timestamp on both. SmartScreen shows the publisher name, not "Unknown publisher". |

## 5. Recording results

Copy [templates/Test-Report.md](templates/Test-Report.md) to `docs/test-reports/TR-<version>-<yyyy-mm-dd>.md`, fill in every case, and commit it with the release. A failed case becomes a defect issue (GitHub → New issue → *Defect report*).

## 6. Regression rule

* Any change: unit and integration tests in CI.
* A change marked *safety* in the PR template: also HW-03, HW-05, HW-07, HW-08 and HW-09.
* Release: all HW cases.
