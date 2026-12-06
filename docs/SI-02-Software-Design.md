# SI-02 Software Design

| Item | Value |
|---|---|
| Version | 2.0.0 |
| Standard reference | ISO/IEC 29110 SI.3 (Architectural and detailed design) · ISO/IEC 12207 6.4.4 / 6.4.5 |

## 1. Architecture

```
┌──────────────────────────────────────────────┐
│ SantaRobotStudio.App   (WPF, net10.0-windows)│  UI, operator workflow, motion enable,
│  MainWindow · OfflineStudio · Commissioning  │  points, sequences
│  PointRow · RobotPreview                     │
└───────────────┬──────────────────────────────┘
                │ uses
┌───────────────▼──────────────┐   ┌─────────────────────────────┐
│ SantaRobotStudio.Epson       │──▶│ SantaRobotStudio.Core        │
│  EpsonClient (TCP protocol,  │   │  C8Profile (joint limits)    │
│  interlocks, motion)         │   │  PreviewKinematics (offline) │
│  EpsonStatus · EpsonPose     │   └─────────────────────────────┘
│  MotionSettings · exceptions │
└───────────────┬──────────────┘
                │ TCP, Remote Ethernet (text protocol, CRLF)
        ┌───────▼────────┐
        │ Epson RC800    │
        └────────────────┘

SantaRobotStudio.TestClient  – console tool: interactive monitor, --actual-pose, --self-test (fake controller)
SantaRobotStudio.Tests       – xUnit unit tests (Core + Epson)
```

| Component | Responsibility | Requirements |
|---|---|---|
| `Core/C8Profile.cs` | Catalog joint limits per model, model matching, target validation | F-03, S-04 |
| `Core/PreviewKinematics.cs` | Illustrative FK/IK for the 3D preview, link lengths scaled to the selected model's catalog reach. Never used for physical motion. | F-17 |
| `Epson/EpsonClient.cs` | Connection, request/response with timeouts, out-of-band STOP, status/pose/I/O reads, motion commands with interlock checks | F-01…F-15, S-03…S-05, S-08, N-03, N-04 |
| `Epson/EpsonStatus.cs`, `EpsonPose.cs`, `EpsonLivePose.cs` | Strict parsers for controller replies | F-02, F-04, N-03 |
| `Epson/MotionSettings.cs` | Power/speed/accel values and validation | F-08 |
| `App/MainWindow.xaml(.cs)` | Screens, status banner, motion enable state machine, jog, teach, points, sequences | F-01…F-18, S-01, S-02, S-06, S-07, S-09, N-01, N-02 |
| `App/PointRow.cs` | One point; joints are the motion target; Cartesian shown only while it matches | F-09, F-10 |
| `App/OfflineStudio.xaml(.cs)` | Offline editing and preview; no controller commands | F-17 |

## 2. Controller protocol mapping

| Operator action | Sent to controller |
|---|---|
| Connect | `$Login,<password>` |
| Status poll | `$GetStatus` → `#GetStatus,<11 bits>,<code>` |
| Motor ON / OFF | `$SetMotorsOn,1` / `$SetMotorsOff,1`, then readback `Print 0 + Motor(1)` |
| Reset | `$Reset` |
| Before every move | `Power Low/High`, `Speed n`, `Accel a,a`, `SpeedS`, `AccelS` |
| Joint jog | `JTran j, step` (target checked first) |
| Cartesian jog | `Move Here ±X(step)` … `±W(step)` |
| Move to point / sequence | `Go AglToPls(j1..j6)` |
| Home | `Home` |
| Start / Pause / Continue / Stop program | `$Start,n` / `$Pause` / `$Continue` / `$Stop` |
| STOP (Esc) | `$Abort` + `$Stop`, out-of-band |

Details: [reference/Controller-Setup-and-Protocol.md](reference/Controller-Setup-and-Protocol.md).

## 3. Motion enable state machine (MainWindow)

```
            Connect                ENABLE MOTION + confirm         Motor ON (readback = 1)
DISCONNECTED ───────▶ CONNECTED ─────────────────────▶ ARMED ───────────────────▶ READY TO MOVE
     ▲                    ▲  ▲                            │                            │
     │ disconnect/        │  └── disarm ◀─────────────────┴────────────────────────────┘
     │ connection lost    │      (STOP, Esc, E-stop/safeguard/error in status, fault,
     └────────────────────┘       model change, 2 min idle, operator)
```

* `_armed` is the software motion enable (SRS-S-01, S-02).
* `EpsonClient.RequireMotionReadyAsync` re-checks the controller state before every move (SRS-S-03), independent of the UI state.
* Errors of type `ArgumentException` / `FormatException` / `InvalidOperationException` mean *nothing was sent that moves the robot*: motion stays enabled. Any other failure disarms (SRS-S-02).

## 4. Status banner logic (SRS-N-02)

Evaluated in this order; the first match is shown:

| Condition | Banner | Colour |
|---|---|---|
| Not connected | NOT CONNECTED | grey |
| Sequence running / paused | SEQUENCE RUNNING / PAUSED | blue |
| Command in progress | ROBOT COMMAND IN PROGRESS | blue |
| E-stop / safeguard / error | E-STOP ACTIVE / SAFEGUARD OPEN / CONTROLLER ERROR nnnn | red |
| All motion checks pass | READY TO MOVE | green |
| Motion not enabled | MOTION DISABLED | amber |
| Motors off | MOTOR OFF | amber |
| Any other block reason | NOT READY TO MOVE + reason | amber |

## 5. Data formats

**Points file (JSON):** `{ Purpose, Model, ControllerModel, Points: [ { Name, Comment, Time, JointOnly, Pose: { X, Y, Z, U, V, W, J1…J6 } } ] }`. The joint angles are the motion target. A plain array of `{ Name, J1…J6 }` (offline workspace format) is also accepted on import.

**Connection settings:** `%AppData%\SantaRobotStudio\connection.json` → `{ Ip, Port }`. The password is never written to disk.

## 6. Design constraints and decisions

| Decision | Reason |
|---|---|
| Point moves use joint targets (`Go AglToPls`) | No arm-configuration ambiguity |
| Motion settings are re-applied before every move | The controller resets them on Motor ON and Reset |
| STOP is sent out-of-band | It must not wait behind a running motion command |
| The motor command is never retried | Repeating could change state unexpectedly; the operator verifies locally |
| Catalog limits only, not installed limits | Installed Range/XYLim are enforced by the controller; the app adds a second check |
