# PM-01 Project Plan

| Item | Value |
|---|---|
| Project | Santa Robot Studio |
| Plan version | 1.0 (2026-12-06) |
| Standard reference | ISO/IEC 29110 PM.1 (Project planning) · ISO/IEC 12207 6.3.1 · CMMI PP, PMC, RSKM |

Fields marked **[TBD]** must be filled in by the project lead before the plan is approved.

## 1. Product description and scope

A Windows application for monitoring, jogging, teaching and running Epson C8/CX7 robots through an RC800 controller over Remote Ethernet. The requirements are in [SI-01](SI-01-Requirements-Specification.md).

**In scope:** the operator UI, the controller protocol client, points management, sequences, the offline preview, automated tests, and the documentation in `docs/`.
**Out of scope:** safety functions, controller configuration, robot programs (SPEL+), kinematic calibration.

## 2. Deliverables

| Deliverable | Location | Recipient |
|---|---|---|
| Application (release build) | GitHub release / `publish/` | Operators |
| Source code | GitHub repository | Maintainers |
| Requirements, design, traceability | `docs/SI-01…03` | Project lead, reviewer |
| Test plan and test reports | `docs/SI-04`, `docs/test-reports/` | Project lead, customer |
| User guide | `docs/SI-06` | Operators |
| Maintenance guide | `docs/SI-07` | Maintainers |

## 3. Roles

| Role | Responsibility | Person |
|---|---|---|
| Project lead / customer contact | Approves the plan, requirements, change requests and releases | [TBD] |
| Developer | Design, code, unit/integration tests, documents | [TBD] |
| Reviewer | Reviews PRs; second approval for safety changes | [TBD] |
| Test operator | Runs the hardware test cases in the robot cell | [TBD] |

In a one-person team, one person holds several roles. Safety-marked changes still need a second person to review them or to witness the hardware tests.

## 4. Lifecycle and schedule

Development is iterative. Each release goes through the ISO/IEC 29110 SI activities:

```
Change request ─▶ SI.2 Requirements ─▶ SI.3 Design ─▶ SI.4 Build + unit tests
      ▲                                                        │
      │                       SI.6 Delivery ◀── SI.5 Integration + hardware tests
      └─────────────── PM.3 Assessment / next iteration ◀──────┘
```

| Milestone | Content | Target date | Status |
|---|---|---|---|
| M1 | V2.0 UI redesign, repository under configuration management | 2026-12-06 | ✅ Done |
| M2 | Lifecycle documents, unit tests, CI (this baseline) | 2026-12-06 | ✅ Done |
| M3 | Hardware test HW-01…HW-10 passed → tag `v2.0.0` | [TBD] | ⏳ |
| M4 | Move MainWindow logic into a testable view-model | [TBD] | Planned |

## 5. Monitoring and control (PM.2)

* **Progress** is recorded in a progress status record ([template](templates/Progress-Status-Record.md)) at each milestone, or every [TBD] weeks.
* **Changes** are requested through GitHub issues using the *Change request* template. The project lead approves or rejects each one before work starts (impact on requirements, schedule and safety recorded in the issue).
* **Defects** are reported with the *Defect report* template and classified S1–S4. An S1 (safety) defect blocks any release.
* **Meetings** with the customer are recorded with the [meeting record template](templates/Meeting-Record.md) in `docs/records/`.

## 6. Risks

| ID | Risk | Probability | Impact | Mitigation | Owner |
|---|---|---|---|---|---|
| R-01 | Unintended robot motion caused by a software defect | Low | Critical | Interlocks SRS-S-01…09, confirmations, low speed for testing, hardware E-stop, safety review and HW tests for every safety change | Developer / reviewer |
| R-02 | Controller firmware answers differently than expected | Medium | High | Strict parsers (SRS-N-03), never guess values, HW-01…03 after a firmware update | Developer |
| R-03 | Catalog joint limits differ from the installed robot | Medium | Medium | Controller Range/XYLim stay the primary limit; *Read configured limits* in Diagnostics | Test operator |
| R-04 | Only one developer knows the code | High | Medium | This documentation, the maintenance guide, code review | Project lead |
| R-05 | UI logic not covered by automated tests | High | Medium | Hardware tests and review; milestone M4 | Developer |
| R-06 | Network interruption during motion | Medium | High | Timeouts (SRS-N-04), auto-disarm on connection loss, controller stops motion on disconnect (verify in HW-08) | Developer |
| R-07 | Unauthorized commands from someone on the robot network (the protocol is unencrypted) | Low | Critical | Isolated cell network (User guide §1), controller password, hardware E-stop; see QA-01 Q-04 | Project lead |
| R-08 | Hand control misreads a gesture or the fingertip position and moves the robot to an unintended place | Medium | High | SRS-S-10: work-area box, Low power only, lock-then-thumbs-up, one move per lock, fist / hand out of view / tracker silence sends STOP, operator outside the cell, hardware E-stop; HW-11 | Developer / test operator |

## 7. Planned improvements

1. M4: move the workflow logic from `MainWindow.xaml.cs` into a view-model with unit tests (closes the gap in the SI-03 coverage summary).
2. Hardware-in-the-loop test run on a spare controller before each release.
3. Code signing for the release build.
4. Quality actions Q-01…Q-05 from [QA-01](QA-01-Product-Quality-ISO25010.md) §3 (persistent command log, points autosave, STOP latency measurement, accessibility names).
