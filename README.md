# Santa Robot Studio

Windows application to monitor, jog, teach and run **Epson C8 / CX7** robots through an **RC800** controller over Remote Ethernet.

> ⚠ The software STOP is **not** a safety-rated stop. Keep the hardware emergency stop within reach.

![CI](https://github.com/sannyuntwin/test-robot/actions/workflows/ci.yml/badge.svg?branch=standard)

## Quick start

Requires Windows and the .NET SDK version pinned in `global.json` (10.0.404 or a later 10.0.4xx patch). No other setup: clone, then build.

```
dotnet build SantaRobotStudio.slnx
dotnet run --project SantaRobotStudio.App
```

Tests:

```
dotnet test SantaRobotStudio.Tests                                # unit tests
dotnet run --project SantaRobotStudio.TestClient -- --self-test   # simulated controller
```

## Documentation

This project follows ISO/IEC 29110 (Basic Profile), aligned with ISO/IEC 12207 and CMMI level 2. Start at **[docs/00-Process-Overview.md](docs/00-Process-Overview.md)**.

| For | Read |
|---|---|
| Operators | [User Guide](docs/SI-06-User-Guide.md) · [Controller setup](docs/reference/Controller-Setup-and-Protocol.md) |
| Developers | [Maintenance Guide](docs/SI-07-Maintenance-Guide.md) · [Design](docs/SI-02-Software-Design.md) · [Contributing](CONTRIBUTING.md) |
| Project lead / auditors | [Project Plan](docs/PM-01-Project-Plan.md) · [Requirements](docs/SI-01-Requirements-Specification.md) · [Traceability](docs/SI-03-Traceability-Matrix.md) · [Test Plan](docs/SI-04-Test-Plan-and-Procedures.md) · [Configuration Management](docs/CM-01-Configuration-Management.md) |

## Projects

| Project | Purpose |
|---|---|
| `SantaRobotStudio.App` | WPF operator application |
| `SantaRobotStudio.Epson` | RC800 Remote Ethernet client |
| `SantaRobotStudio.Core` | Robot joint-limit profiles, preview kinematics |
| `SantaRobotStudio.TestClient` | Console monitor and integration self-test |
| `SantaRobotStudio.Tests` | Unit tests |
