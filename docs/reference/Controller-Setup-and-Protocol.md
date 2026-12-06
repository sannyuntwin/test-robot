# Controller setup and remote protocol reference

## Controller setup (RC+ 8 / RC800)
- Control device: **Remote Ethernet**, Remote Ethernet enabled on the port in the app (default 5000), password as configured.
- Controller in **AUTO** mode, safeguard closed, no E-stop, no error.
- Define **HomeSet** if you want to use Home.
- Configure **Range / XYLim**, Tool and Base on the controller. The app checks only the C8 catalog joint limits; reachability and work envelope are checked by the controller.

## How the app moves the robot
| UI | Sent to controller |
|---|---|
| Motor ON / OFF | `$SetMotorsOn,1` / `$SetMotorsOff,1` + readback via `Print Motor` |
| Reset alarm | `$Reset` |
| Before every move | `Power Low/High`, `Speed n`, `Accel a,a`, `SpeedS`, `AccelS` (re-applied each time) |
| Joint jog | `JTran j, step` (target checked against joint limits first; max 10°) |
| Cartesian jog | `Move Here ±X(step)` … `±W(step)` in the base frame (max 50 mm / 10°) |
| Move to point / sequence | `Go AglToPls(j1..j6)` (joint targets, no arm-config ambiguity) |
| Home | `Home` |
| Start program | `$Start,n` (main function 0–63) |
| Pause / Continue / Stop program | `$Pause` / `$Continue` / `$Stop` |
| STOP ALL (Esc) | `$Abort` + `$Stop`, sent immediately even while a move is in progress |

## Interlocks in the app
- Motion buttons work only after **ENABLE MOTION** (model selected + confirmation).
- Motion is disabled automatically on: STOP, E-stop/safeguard/error seen in status, any controller fault, disconnect, model change, 2 min without a motion command.
- Every move first checks: AUTO, ready, no error/E-stop/safeguard, no task running, robot 1 selected, motors ON.
- Moves, Home, sequences, programs and HIGH power need a confirmation dialog.

The software STOP is **not** a safety-rated stop. Keep the hardware emergency stop within reach.

## First test on the real robot
1. Power LOW, speed 1–5 %, cell clear, E-stop in hand.
2. Motor ON, then jog J1 ±0.1° and confirm the direction and the log replies.
3. Jog Cartesian Z ±0.1 mm, then teach 2 points and use Move to point.
4. Start a 2-point sequence, then test Pause, Continue and STOP during a move.
5. `SantaRobotStudio.TestClient --self-test` runs the same commands against a simulator.
