# SI-07 Maintenance Guide

| Item | Value |
|---|---|
| Version | 2.0.0 |
| Standard reference | ISO/IEC 29110 SI.6 (Maintenance documentation) · ISO/IEC 12207 6.4.13 |

## 1. Development environment

* Windows 10/11 x64
* .NET SDK as pinned in `global.json` (10.0.404, later patches allowed). Check with `dotnet --list-sdks`. `dotnet` refuses to build with a different feature band, so every developer and CI use the same compiler
* VS Code with C# Dev Kit, or Visual Studio 2026
* Git and access to the GitHub repository

## 2. Repository layout

| Path | Content |
|---|---|
| `SantaRobotStudio.App/` | WPF application |
| `SantaRobotStudio.Epson/` | Controller protocol client |
| `SantaRobotStudio.Core/` | Robot profiles, preview kinematics |
| `SantaRobotStudio.TestClient/` | Console tool and integration self-test |
| `SantaRobotStudio.Tests/` | Unit tests |
| `Directory.Build.props` | Version number and shared build settings |
| `docs/` | Lifecycle documents (see [00-Process-Overview](00-Process-Overview.md)) |
| `.github/` | CI workflow, PR and issue templates |

## 3. Build, test, run

```
dotnet build SantaRobotStudio.slnx
dotnet test SantaRobotStudio.Tests
dotnet run --project SantaRobotStudio.TestClient -- --self-test
dotnet run --project SantaRobotStudio.App
```

## 4. Making a release build

Releases are built by GitHub Actions (`.github/workflows/release.yml`) when a tag `vX.Y.Z` is pushed. The workflow produces a signed, self-contained MSI. To build the same locally:

```
dotnet publish SantaRobotStudio.App -c Release -r win-x64 --self-contained true -o publish
dotnet build installer/SantaRobotStudio.Installer.wixproj -c Release
```

The MSI is written to `installer/bin/x64/Release/`. Never change the `UpgradeCode` in `installer/Package.wxs`. The full release procedure is in [CM-01](CM-01-Configuration-Management.md) §6.

## 5. Common maintenance tasks

### Add a robot model

1. Add a `new C8Profile(...)` entry in `SantaRobotStudio.Core/C8Profile.cs` with the catalog joint limits. Cite the manual section in a comment.
2. If the controller's model string doesn't start with the profile name, extend `C8Profile.Match`.
3. Add test cases to `RobotProfileTests` (model matching and limits).
4. Update SRS §2 (robots), the CHANGELOG, and run HW-01 and HW-04 on the new robot.

### Add or change a controller command

1. Implement it in `EpsonClient`. Motion commands must call `PrepareMotionAsync` (interlocks and speed) and go through `ExecuteMotionAsync`.
2. Add the command to the simulated controller in `TestClient/SelfTest.cs` and add a check.
3. Update the protocol table in [SI-02](SI-02-Software-Design.md) §2.
4. Mark the PR as *safety* (see the PR template).

### Update a NuGet package or the SDK

Exact package versions are locked in each project's `packages.lock.json`, and CI restores in locked mode. After changing a `PackageReference`, run `dotnet restore` and commit the updated lock files together with the change. To move to a new SDK, change `global.json` in its own PR.

### Connection settings and secrets

There are no secrets in the source code. The controller password is typed in each time and never saved. `TestClient --actual-pose` reads `SANTA_ROBOT_IP`, `SANTA_ROBOT_PORT` and `SANTA_ROBOT_PASSWORD` from the environment. Release signing uses GitHub secrets (CM-01 §6). Never commit `.pfx`, `.env` or similar files.

### Change requirements

Update [SI-01](SI-01-Requirements-Specification.md) (new IDs, never reuse old ones), [SI-03](SI-03-Traceability-Matrix.md), and add tests tagged with the new ID.

## 6. Known limitations

* `MainWindow.xaml.cs` holds UI and workflow logic together, so it can only be verified by hardware tests and review (see SI-03).
* Joint limits are catalog values. Installed limits (Range/XYLim) are enforced only by the controller.
* The 3D preview is simplified geometry scaled to the model's catalog reach (`PreviewKinematics.LinkLengths`), not a calibrated model of the robot.
