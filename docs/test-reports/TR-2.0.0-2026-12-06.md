# Test Report: release 2.0.0

| Item | Value |
|---|---|
| Software version | 2.0.0 (branch `standard`) |
| Date | 2026-12-06 |
| Tester | Automated (developer workstation) |
| Controller / robot | Simulated controller only. **Hardware testing not yet performed.** |

## 1. Automated tests

| Level | Command | Result |
|---|---|---|
| Build | `dotnet build SantaRobotStudio.slnx` (warnings as errors) | ✅ Succeeded, 0 warnings |
| Unit | `dotnet test SantaRobotStudio.Tests` | ✅ 44 passed, 0 failed |
| Integration | `TestClient --self-test` | ✅ ALL 51 TESTS PASSED (simulated controller only) |

## 2. Hardware test cases (SI-04 §4)

| ID | Result | Notes |
|---|---|---|
| HW-01 | ⏳ Not run | |
| HW-02 | ⏳ Not run | |
| HW-03 | ⏳ Not run | |
| HW-04 | ⏳ Not run | |
| HW-05 | ⏳ Not run | |
| HW-06 | ⏳ Not run | |
| HW-07 | ⏳ Not run | |
| HW-08 | ⏳ Not run | |
| HW-09 | ⏳ Not run | |
| HW-10 | ⏳ Not run | |

## 3. Defects found

None.

## 4. Release decision

**Not yet releasable to production.** Release 2.0.0 changes the operator UI (motor toggle, per-row Go, hold-to-move as default). All HW cases must pass on a real controller before 2.0.0 is tagged.
