# QA-01 Product Quality Model and Assessment (ISO/IEC 25010)

| Item | Value |
|---|---|
| Version | 1.0 (2026-12-06) |
| Product version assessed | 2.0.0 (branch `standard`, commit 066c0ec) |
| Standard reference | ISO/IEC 25010:2023 (product quality model) · ISO/IEC 12207 6.3.8 · CMMI PPQA |

This document sets out which product quality characteristics matter for Santa Robot Studio, and the evidence for each one. It also records the gaps that are known today. It uses the nine characteristics of ISO/IEC 25010:2023. The 2011 names are given in brackets.

**Rating:** ✅ met with evidence · ⚠ partly met, gap recorded · ❌ not met · n/a not relevant.

## 1. Quality priorities

The software commands moving industrial robots, so the characteristics are ranked:

1. **Safety** and **Reliability**: unintended or unexpected motion is the main hazard (PM-01 R-01).
2. **Interaction capability**: an operator who misreads the state can cause a hazard too.
3. **Functional suitability**, **Security**, **Maintainability**.
4. **Performance efficiency**, **Compatibility**, **Flexibility**.

## 2. Assessment

### 2.1 Functional suitability

| Sub-characteristic | Evidence | Rating |
|---|---|---|
| Completeness | All 18 functional requirements (SRS-F-01…18) trace to code (SI-03) | ✅ |
| Correctness | Unit tests (46), self-test (52 checks) | ⚠ Hardware tests HW-01…10 not yet run |
| Appropriateness | Workflow follows the operator steps Connect → Enable → Motor → Jog → Teach → Run | ✅ |

### 2.2 Performance efficiency

| Sub-characteristic | Evidence | Rating |
|---|---|---|
| Time behaviour | Status polling every 500 ms. Command timeouts: 5 s for ordinary commands, 120 s for motion (SRS-N-04). STOP is sent out of band, without waiting for a running command (SRS-S-05) | ✅ |
| Resource utilization | Points file limited to 2 MB and 1000 points | ✅ |
| Capacity | One controller per application instance (by design) | ✅ |

There is no measured STOP latency yet. **Action Q-03:** measure the time from the STOP click to `$Abort` going out in HW-05.

### 2.3 Compatibility

| Sub-characteristic | Evidence | Rating |
|---|---|---|
| Co-existence | RC+ must be Offline while the app is connected (User guide §1), and the app detects PROGRAM mode | ✅ |
| Interoperability | Epson Remote Ethernet protocol (SI-02 §2), with strict reply parsers (SRS-N-03) | ⚠ Tested on one firmware version only (PM-01 R-02) |

### 2.4 Interaction capability (usability)

| Sub-characteristic | Evidence | Rating |
|---|---|---|
| Appropriateness recognizability | The status banner says whether the robot can move and what to do next (SRS-N-02) | ✅ |
| Learnability | User guide SI-06, step indicator ①②③ | ✅ |
| Operability | `Esc` stops, `T` teaches, Enter connects, buttons on each row | ✅ |
| User error protection | Confirmations (SRS-S-07), joint-limit check (SRS-S-04), delete confirmation, the password is never saved | ✅ |
| User engagement | Consistent dark theme, toast after teaching | ✅ |
| Inclusivity | Status is shown by colour **and** text. No screen-reader names (`AutomationProperties`) set | ⚠ Q-05 |
| Self-descriptiveness | Tooltips, hints, chips | ✅ |

### 2.5 Reliability

| Sub-characteristic | Evidence | Rating |
|---|---|---|
| Faultlessness (maturity) | Warnings are errors, all .NET analyzer rules on (`AnalysisMode=All`, §2.10), CI gate, 46 unit tests | ⚠ Workflow logic in `MainWindow.xaml.cs` has no unit tests (M4) |
| Availability | Desktop app, runs on demand | n/a |
| Fault tolerance | Connection loss disables motion and disconnects. Unknown motor state is reported, not guessed (SRS-S-08) | ✅ |
| Recoverability | RESET clears the controller error. Points can be exported and imported | ⚠ No autosave of points (Q-02) |

### 2.6 Security

| Sub-characteristic | Evidence | Rating |
|---|---|---|
| Confidentiality | The controller password is never written to disk (only the IP and port are saved, in `%AppData%`) | ⚠ The Remote Ethernet protocol sends it in plain text. The robot network must be isolated (Q-04) |
| Integrity | Imported points are validated (size, count, joint limits) | ✅ |
| Non-repudiation | No persistent record of the commands sent | ⚠ Q-01 |
| Accountability | No operator identity is recorded | ⚠ Q-01 |
| Authenticity | Controller password (`$Login`) | ✅ |
| Resistance | CI fails on NuGet packages with known vulnerabilities | ✅ |

### 2.7 Maintainability

| Sub-characteristic | Evidence | Rating |
|---|---|---|
| Modularity | Separate projects: App (UI), Epson (protocol), Core (models, kinematics) | ✅ |
| Reusability | `EpsonClient` and `Core` have no UI dependency | ✅ |
| Analysability | Command log in Diagnostics, design document SI-02, traceability SI-03 | ✅ |
| Modifiability | `MainWindow.xaml.cs` is 1,282 lines holding both UI and workflow logic | ⚠ M4 |
| Testability | Protocol and core are unit-tested, with a simulated controller in the self-test | ⚠ UI workflow not testable (M4) |

### 2.8 Flexibility (portability)

| Sub-characteristic | Evidence | Rating |
|---|---|---|
| Adaptability | Robot models are profiles in `C8Profile.cs` (SI-07 §5) | ✅ |
| Installability | MSI installer, self-contained (no separate .NET runtime needed), built by the release workflow (§2.12) | ⚠ Code signing needs a certificate (§2.12) |
| Replaceability | Points file is plain JSON | ✅ |
| Scalability | n/a for a single-cell tool | n/a |

### 2.9 Safety (new in 25010:2023)

| Sub-characteristic | Evidence | Rating |
|---|---|---|
| Operational constraint | Motion-enable interlock and pre-motion checks (SRS-S-01…03) | ✅ |
| Risk identification | PM-01 §6 risk table | ✅ |
| Fail safe | Any fault, disconnect or 2 minutes idle disables motion (SRS-S-02). Hold-to-jog stops on release or focus loss (SRS-S-09) | ✅ |
| Hazard warning | Red banner for E-stop, safeguard or error. The UI states that STOP is not safety-rated (SRS-S-06) | ✅ |
| Safe integration | Safety functions stay in the controller and the hardware E-stop. The software is **not** safety-rated (§4) | ✅ by design |

### 2.10 Code and build quality checks (automated)

| Check | Status | Evidence |
|---|---|---|
| Zero compiler warnings | ✅ | `TreatWarningsAsErrors` in `Directory.Build.props` (all projects) |
| Static code analysis | ✅ | `AnalysisMode=All`. Every rule that is switched off has a written reason in `.editorconfig`, and every single suppression has a justification in the code. The first run (2026-12-06) found about 300 warnings: 2/3 were the ConfigureAwait rule, which is wrong for WPF, and the rest were fixed or justified (see below) |
| Dependency vulnerabilities | ✅ | CI step `dotnet list package --vulnerable` |
| Unit tests in CI on every commit | ✅ | GitHub Actions, 46 tests plus the 52-check self-test |
| Test coverage of critical logic | ⚠ | Line coverage measured in CI (Cobertura, attached to each run). On 2026-12-06: reply parsers (`EpsonStatus`, `EpsonPose`, `EpsonLivePose`) and `MotionSettings` 100 %, `C8Profile` 95 %, `PreviewKinematics` 71 %, `EpsonClient` 25 % (network paths are exercised by the self-test, which is not measured), App 0 % |
| Clean separation (no logic in `.xaml.cs`) | ❌ | `MainWindow.xaml.cs` (1,282 lines) holds the workflow: arming, interlock checks before calls, jog, teach, sequences. Action M4 |

Real defects the analyzers found and that were fixed:
* Culture-dependent `StartsWith` in the controller reply parsers (`ReadRobotModelAsync`, position reads) and `int.Parse` of the error code in `EpsonStatus`. On a PC with some regional settings, valid replies could have been rejected or misread.
* The read-loop `CancellationTokenSource` was not disposed on disconnect (a small leak on every reconnect).
* Exception types missing their standard constructors. `JsonSerializerOptions` was created on every save.

A justified suppression that deliberately differs from the analyzer's advice: `CA1849` on STOP. `Cancel()` stays synchronous so that the abort fires immediately.

### 2.11 Runtime stability and performance

| Check | Status | Evidence (2026-12-06) |
|---|---|---|
| No UI freezes | ✅ code review · ⏳ profiler | All controller I/O uses `async`/`await`. No `.Result`, `.Wait()` or `Thread.Sleep` in the app. Status polling (500 ms) skips a tick while a request is running, so ticks never pile up. STOP bypasses the command queue. Profiler run is test case RT-01 (SI-04 §4a) |
| Flat memory | ✅ protocol layer · ⏳ UI | `--soak 3000`: 3,000 connect/poll/disconnect cycles, 600 of them with the connection dropped. Managed heap +24 KB, OS handles +31, levelling off at cycle 1,800 (thread-pool threads), no linear growth. Runs in CI with 200 cycles. Code review: child windows subscribe only to their own controls; one `LogReceived` subscription per client, released with the client. UI profiler run is RT-02 |
| Graceful error handling | ✅ | Every button handler catches and reports its own errors. **New:** last-resort handlers in `App.xaml.cs` (UI thread, background tasks, fatal) log the error, send STOP, disable motion and show a clear message, so the app never closes silently. **New:** error log `%AppData%\SantaRobotStudio\logs\errors-<date>.log` (kept 30 days) records connect failures, connection loss, failed commands, STOP failures, unreadable settings and import failures. Checked by launching the app with a corrupt `connection.json`: it started, showed the message and logged the parse error. Network loss on the real robot is RT-03. No USB or serial devices are used |

### 2.12 Windows platform compliance

| Check | Status | Evidence (2026-12-06) |
|---|---|---|
| Runs as a standard user | ✅ | `app.manifest` requests `asInvoker`. The app writes only to `%AppData%\SantaRobotStudio` and to files the operator picks. No registry or Program Files writes, no services, and only outgoing TCP (no firewall rule needed). The development account is **not** an administrator (medium integrity), and the app has been run and connected from it. Re-check on the operator PC with RT-05 |
| Multi-monitor and DPI | ✅ | `app.manifest` declares per-monitor v2 DPI awareness (it was missing: Windows stretched the window as a bitmap on the second monitor). Tested on two monitors (100 % and 125 %): the window reports per-monitor awareness (2), and DPI changes 96 → 120 when moved, rendering sharply on both. All UI is vector (text and glyphs, no bitmaps). The minimum window size was lowered from 1150×680 to 1024×560, so the window fits a 1366×768 screen at 125 % and a 1080p screen at 175 %. At that size STOP, the banner and TEACH stay visible and the panels scroll. A layout bug was fixed where the point-table buttons slid under Import/Export on narrow screens. 4K at 200 % is RT-06 |
| Clean install and uninstall | ✅ built · ⏳ install test | `installer/` builds an MSI (WiX 5). Per-machine install to `Program Files\Santa Robot Studio`, with 404 files and one Start-menu shortcut. The package writes no registry values of its own; Windows Installer adds only its standard uninstall entry. `MajorUpgrade` replaces older versions. Checked by administrative extraction: all 404 files present, and the extracted program starts. Install and uninstall need an administrator, so they are RT-07. Operator data in `%AppData%` is kept on uninstall, as user data should be |
| Digital signature | ⚠ prepared | The release workflow signs the program files and the MSI with SHA-256 and an RFC 3161 timestamp, then verifies them, **when** the secrets `SIGN_CERT_PFX_BASE64` and `SIGN_CERT_PASSWORD` are set. Without them it builds an unsigned MSI and shows a warning. Needs a code-signing certificate (Q-07) |

### 2.13 Secrets and reproducible builds

| Check | Status | Evidence (2026-12-06) |
|---|---|---|
| No hardcoded secrets | ✅ | Scanned the working tree and the full Git history for passwords, keys, tokens, certificates and `.pfx`/`.env`/`.key` files: none found. The controller password is entered each time, never saved (only IP and port are stored), cleared from the field after connecting, and masked as `$Login,********` in the command log. A self-test check now guards this. `TestClient --actual-pose` takes its connection from environment variables instead of source. Release-signing credentials are GitHub secrets. Windows Credential Manager is not needed because nothing is stored. If "remember password" is ever added, it must use Credential Manager (DPAPI), never a file |
| Reproducible builds | ✅ | One command after `git clone`: `dotnet build`. `global.json` pins the SDK (10.0.404, patch roll-forward only), and CI installs exactly that SDK. `packages.lock.json` pins every direct and transitive package, and CI restores in locked mode. `Deterministic` plus `ContinuousIntegrationBuild` on CI. **Checked:** two fresh clones in different folders built in CI mode with no setup steps, 0 warnings, tests passing, and byte-identical binaries (`App.exe`, `App.dll`, `Epson.dll`, `Core.dll` SHA-256 equal). The MSI uses a pinned WiX SDK (5.0.2) |

## 3. Quality improvement actions

| ID | Characteristic | Action | Priority |
|---|---|---|---|
| Q-01 | Security: accountability | Write the full command log to a daily file. **Partly done:** errors and failures are now logged with user name and time (§2.11); normal commands are not yet | High |
| Q-02 | Reliability: recoverability | Autosave the points table, and offer to restore it after a crash | Medium |
| Q-03 | Performance | Measure STOP latency in HW-05 and record it in the test report | Medium |
| Q-04 | Security: confidentiality | State in the User guide that the robot must be on an isolated network or VLAN | High (doc only) |
| Q-05 | Interaction: inclusivity | Add `AutomationProperties.Name` to icon-only buttons (▲ ▼ ✕ ⟳ ▶) | Low |
| M4 | Maintainability, reliability | Move workflow logic into a view-model with unit tests (PM-01 M4) | High |
| Q-07 | Security: authenticity | Obtain a code-signing certificate (OV certificate from a CA, or Azure Trusted Signing) and add it as GitHub secrets. Unsigned builds trigger a SmartScreen warning. Reputation builds over the first downloads even when signed | High (before first release to a customer) |
| Q-06 | Reliability: testability | Turn the self-test's simulated controller into xUnit integration tests, so `EpsonClient` coverage is measured (target ≥ 80 %) | Medium |

Each action goes through change control (CM-01 §5) as a GitHub issue before it is worked on.

## 4. Domain standards: what applies

| Standard | Applies? | Reason / what is done |
|---|---|---|
| **IEC 62304** (medical device software lifecycle) | **No** | The product is not a medical device and is not part of one. If it is ever used in a medical device, the project would have to be reclassified (software safety class A/B/C), and it would need ISO 14971 risk management, a SOUP list and the 62304 maintenance process. That is a new project decision, not a document update. |
| **ISO 10218-1/-2** (industrial robot safety) | Indirectly | Safety requirements are met by the Epson controller, the safety-rated hardware E-stop and the cell safeguarding, not by this software. The software only adds interlocks to reduce risk (SRS-S-01…09). |
| **ISO 13849-1 / IEC 62061** (functional safety of machinery) | **No** for this software | No safety function is implemented in software. The STOP button is a normal stop, not a safety stop, and the UI says so (SRS-S-06). Any change that would make the software part of a safety function needs a new safety assessment first. |
| **ISO/IEC 25010** (product quality) | Yes | This document |
| **ISO/IEC 29110 / 12207 / CMMI** (process) | Yes | [00-Process-Overview](00-Process-Overview.md) |

Re-check this table whenever the intended use changes (for example a new customer domain), and record the decision in a meeting record.
