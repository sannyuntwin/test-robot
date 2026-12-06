# Changelog

All notable changes are recorded here. The format follows [Keep a Changelog](https://keepachangelog.com), and versions follow [Semantic Versioning](https://semver.org) (see `docs/CM-01-Configuration-Management.md`).

## [Unreleased]

### Added
- Lifecycle documentation following ISO/IEC 29110 Basic Profile in `docs/`: project plan, configuration management, requirements (SRS IDs), design, traceability, test plan, user guide, maintenance guide, templates.
- Unit test project `SantaRobotStudio.Tests` (44 tests, tagged with requirement IDs).
- GitHub Actions CI: build (warnings as errors), unit tests, self-test.
- Pull request template with safety review checklist; change request and defect report issue templates.
- `Directory.Build.props`: single place for the version number and shared build settings.
- `docs/QA-01`: ISO/IEC 25010 product quality assessment, improvement actions Q-01…Q-05, and the decision on which domain standards apply (IEC 62304 does not).
- CI step that fails on NuGet packages with known vulnerabilities.
- All .NET analyzer rules enabled (`AnalysisMode=All`) with a documented `.editorconfig`; CI collects code coverage.
- Error log in `%AppData%\SantaRobotStudio\logs` and last-resort error handlers: an unexpected error stops motion, disables it and shows a message instead of closing the app.
- Soak test `TestClient --soak N` (memory and handle leaks, connection loss), run in CI; runtime test cases RT-01…RT-04 in SI-04.
- A clear message when the saved connection settings cannot be read.
- MSI installer (`installer/`, WiX 5, self-contained, per-machine) and a release workflow that signs it when a certificate is configured.
- `app.manifest`: per-monitor DPI awareness (sharp on mixed-scaling monitors), runs as invoker (never needs administrator).
- Platform test cases RT-05…RT-08 (standard user, DPI, install/uninstall, signature).

- Reproducible builds: `global.json` pins the SDK; NuGet lock files with locked restore on CI; normalized paths on CI.
- Self-test check that the controller password never appears in the command log.
- Hand control, phase 1 (preview only, no robot motion): `HandTracker/hand_tracker.py` (MediaPipe hand tracking, gestures open palm / fist / point / thumbs-up / pinch with debounce, UDP JSON to 127.0.0.1:50555), `GestureReceiver` in Core (loopback only, 300 ms staleness) and a **Hand control (preview)** window showing the hand, gesture and deadman state. Self-test checks for the message format and receiver.
- Hand control, phase 2 (robot moves): point at the laptop camera to aim at a work-area box (X/Y range, working height Z, orientation, saved in `%AppData%`), hold still 1 s to lock the target, thumbs-up to move: straight to Z, then straight across, tool orientation unchanged (`EpsonClient.MoveLinearToXyzAsync`). Needs ENABLE MOTION, Low power and *Allow hand moves* (with a warning). A fist, hand out of view or a silent tracker sends STOP during the move. Requirements SRS-F-19 and SRS-S-10, risk R-08, test HW-11; 20 unit tests and 2 self-test checks.

### Changed
- `TestClient --actual-pose` reads the controller address and password from environment variables.
- Minimum window size lowered to 1024×560 so the app fits small laptop screens at 125–175 % scaling.
- Confirmation and error popups use a themed dialog (`AppDialog`) instead of the Windows message box: colour by kind (orange motion, blue edit, red delete/error), action-named buttons ("Move", "Delete"), bullet lists. Cancel stays the default: Enter and Esc never confirm. While a popup is open the main window is blurred and darkened. The crash handler falls back to the Windows message box if the themed dialog fails.

### Fixed
- Point-table buttons no longer slide under Import/Export on narrow windows.
- Controller reply parsing no longer depends on the PC's regional settings (ordinal and invariant comparisons).
- Read-loop cancellation source is disposed on disconnect.
- User guide: the robot network must be isolated (the protocol is unencrypted).

### Removed
- Unused `Class1.cs` stubs, `EpsonBuildTool`, `SantaTelemetry.prg`, old `_backup_*` folders (all kept in git history).

### Changed
- `REMOTE_CONTROL_NOTES.md` moved to `docs/reference/Controller-Setup-and-Protocol.md`.

## [2.0.0] - not yet released (pending hardware tests, see docs/test-reports/TR-2.0.0-2026-12-06.md)

### Changed
- Redesigned operator UI: Jog & Teach / Run / Diagnostics tabs; status banner with next action and step progress; single motor toggle; speed presets; Joint/World jog tabs; hold-to-move by default; large TEACH POINT button with `T` shortcut; per-row Go / Re-teach / Delete; dark theme shared by all windows.
- Last controller IP and port are remembered (password is never stored).
- Live position update is on by default.
