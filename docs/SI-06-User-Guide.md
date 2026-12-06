# SI-06 User Guide (Operator)

| Item | Value |
|---|---|
| Version | 2.0.0 |
| Standard reference | ISO/IEC 29110 SI.4.5 / SI.6 (Software user documentation, product operation guide) |

> ⚠ **The software STOP is not a safety-rated stop.** Always keep the hardware emergency stop within reach. Work at Power LOW and low speed until a program has been verified.

## 1. Before you start

**Installation.** Run `SantaRobotStudio-<version>-x64.msi`. Installing needs an administrator once; after that any Windows user can run the app from the Start menu, and no "Run as administrator" is needed. Uninstall from *Settings → Apps*. Your last connection address and the error logs in `%AppData%\SantaRobotStudio` are kept.

* Controller set up as in [reference/Controller-Setup-and-Protocol.md](reference/Controller-Setup-and-Protocol.md): Remote Ethernet enabled, AUTO mode, no E-stop, safeguard closed, no error.
* RC+ is closed or set to *Offline*.
* PC and controller are on the same network (default controller address 192.168.0.1, port 5000).
* That network must be **isolated** (a dedicated cable, switch or VLAN for the robot cell). The Remote Ethernet protocol sends the controller password and all commands unencrypted, so anyone on the same network could read or send them.

## 2. The screen

| Area | What it is for |
|---|---|
| **Header** | Connect / disconnect. Opens the Offline workspace and Commissioning. |
| **Safety bar** (always visible) | **STOP** (also `Esc`), **RESET**, the **status banner**, the steps, and detailed status chips. |
| **Jog & Teach** tab | Live position, motion enable, motor, speed, jog, TEACH, the points table. |
| **Run** tab | Run the point sequence, pause/continue, start a controller program. |
| **Diagnostics** tab | Joint limits, I/O bits, the command log. |

**Status banner colours:** green = ready to move · amber = action needed (the text says what) · red = E-stop, safeguard or error · blue = robot busy · grey = not connected.

## 3. Daily workflow

1. **Connect.** Enter the IP, port and password, then press **Connect**. Step ① turns ✓.
2. **Enable motion.** Press **ENABLE MOTION** and confirm that the cell is clear. Step ② turns ✓. Motion switches itself off after 2 minutes without a motion command, after STOP, or after any fault.
3. **Motor on.** Press **MOTOR**. It turns green (MOTOR ON). Step ③ turns ✓ and the banner shows **READY TO MOVE**.
4. **Choose speed.** Use 5–10 % while teaching. *Fine speed, acceleration & power* has the sliders and High power.
5. **Jog.**
   * *Hold to move* (default): press and hold − or +. The robot stops when you release.
   * *Step per click*: one step per click.
   * The **Joint** tab moves single axes. The **World (XYZ)** tab moves in the base frame. Choose the step size above the buttons.
6. **Teach.** Press **TEACH POINT** or the `T` key. A new row (P1, P2, …) appears with a green "✓ taught" notice.
7. **Check the points.** Use **▶ Go** on a row to move there (you confirm first). Use **⟳** to re-teach at the current position, and **✕** to delete.
8. **Run.** On the Run tab press **▶ Start sequence**. Tick *Repeat until STOP* to loop.
9. **Finish.** Press **MOTOR** to turn the motors off, then **Disconnect**.

## 4. When something goes wrong

| Banner | What to do |
|---|---|
| E-STOP ACTIVE | Make sure it is safe. Release the E-stop, press **RESET**, then enable motion again. |
| SAFEGUARD OPEN | Close the safety door, press **RESET**. |
| CONTROLLER ERROR nnnn | Look up the code in the Epson manual and fix the cause. Press **RESET**. |
| NOT READY: TEACH/TEST mode | Turn the pendant key to AUTO. |
| NOT READY: PROGRAM mode | Close RC+ or set its connection to Offline. |
| Motor state UNKNOWN | Check the robot locally. The software never retries a motor command by itself. |
| Connection lost | Motion is disabled automatically. Reconnect. |

## 5. Points files

**Export** saves all points as JSON. **Import** adds points from a file. Points outside the robot model's limits are rejected, and so are files over 2 MB or more than 1000 points. Joint angles are what the robot moves to. X/Y/Z show "—" after a joint value is edited by hand, until the point is re-taught.

## 6. Keyboard

| Key | Action |
|---|---|
| `Esc` | STOP all motion and disable motion |
| `T` | Teach a point (not while typing in a field or editing the table) |
| `Enter` in the connection fields | Connect |
