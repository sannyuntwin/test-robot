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

### Changed
- The 3D preview (Live position and Offline workspace) follows the selected robot model: the arm is scaled to the model's catalog flange reach (C8-A701 791 mm, C8-A901 981 mm, C8-A1401 1480 mm, CX7-A901 983 mm) and the camera frames it. The offline TCP readout and IK use the same geometry. Still simplified boxes, not a calibrated model (SRS-F-17).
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
