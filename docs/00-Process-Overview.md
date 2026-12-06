# Process Overview and Standards Mapping

This project follows **ISO/IEC 29110 Basic Profile** (small entities). That profile is a subset of **ISO/IEC 12207** processes, and its practices meet most of **CMMI maturity level 2**. The tables below show where each expectation is met in this repository.

Product quality is assessed against **ISO/IEC 25010** in [QA-01](QA-01-Product-Quality-ISO25010.md). QA-01 §4 also records which domain standards apply. **IEC 62304 does not apply**, because this is not medical-device software. Robot safety is covered by ISO 10218 through the controller and hardware, not by this software.

## 1. Document index

| ID | Document | Purpose |
|---|---|---|
| PM-01 | [Project Plan](PM-01-Project-Plan.md) | Scope, deliverables, roles, schedule, risks, monitoring |
| CM-01 | [Configuration Management](CM-01-Configuration-Management.md) | Version control, branches, versioning, change control, release |
| SI-01 | [Requirements Specification](SI-01-Requirements-Specification.md) | Numbered functional, safety-related and non-functional requirements |
| SI-02 | [Software Design](SI-02-Software-Design.md) | Architecture, protocol, state machine, data formats |
| SI-03 | [Traceability Matrix](SI-03-Traceability-Matrix.md) | Requirement → design → code → test |
| SI-04 | [Test Plan and Procedures](SI-04-Test-Plan-and-Procedures.md) | Test levels, hardware test cases HW-01…HW-10 |
| SI-05 | [Test reports](test-reports/) | Recorded results per release |
| SI-06 | [User Guide](SI-06-User-Guide.md) | Operator instructions |
| SI-07 | [Maintenance Guide](SI-07-Maintenance-Guide.md) | Build, release, common changes |
| QA-01 | [Product Quality (ISO/IEC 25010)](QA-01-Product-Quality-ISO25010.md) | Quality characteristics, evidence, gaps, applicable domain standards |
| — | [templates/](templates/) | Change request, meeting record, progress record, test report |

## 2. ISO/IEC 29110 Basic Profile

### Project Management (PM)

| Activity | Work product | Where |
|---|---|---|
| PM.1 Project planning | Project plan | PM-01 |
| PM.2 Plan execution | Progress status record, change requests, meeting records | `templates/`, GitHub issues |
| PM.3 Assessment and control | Progress record, corrective actions | PM-01 §5, issues |
| PM.4 Project closure | Acceptance record | Test report §4 (release decision) |

### Software Implementation (SI)

| Activity | Work product | Where |
|---|---|---|
| SI.1 Initiation | Plan reviewed | PM-01 |
| SI.2 Requirements analysis | Requirements specification, verification record | SI-01, PR review |
| SI.3 Architecture and detailed design | Software design, traceability record, test cases | SI-02, SI-03, SI-04 |
| SI.4 Construction | Software components, unit tests | Source code, `SantaRobotStudio.Tests` |
| SI.5 Integration and tests | Test procedures, test report | SI-04, `test-reports/`, CI |
| SI.6 Product delivery | Software configuration, user guide, maintenance documentation | CM-01, SI-06, SI-07, GitHub release |

## 3. ISO/IEC 12207 processes covered

| 12207 process | Covered by |
|---|---|
| 6.3.1 Project planning | PM-01 |
| 6.3.2 Project assessment and control | PM-01 §5, progress records |
| 6.3.4 Risk management | PM-01 §6 |
| 6.3.5 Configuration management | CM-01, Git, CI |
| 6.3.6 Information management | `docs/`, README |
| 6.3.8 Quality assurance | PR checklist, CI gate, reviews, QA-01 quality assessment |
| 6.4.2 / 6.4.3 Stakeholder and system requirements | SI-01 |
| 6.4.4 / 6.4.5 Architecture and design | SI-02 |
| 6.4.7 Implementation | Source code, coding rules (CONTRIBUTING.md) |
| 6.4.8 Integration | Self-test, CI |
| 6.4.9 Verification | Unit tests, integration tests, reviews, SI-03 |
| 6.4.11 Validation | Hardware test cases HW-01…HW-10 |
| 6.4.12 Transition | CM-01 §6 release, SI-06 |
| 6.4.13 Maintenance | SI-07, defect process |

## 4. CMMI level 2 process areas

| Process area | Evidence | Status |
|---|---|---|
| REQM: Requirements management | SI-01 with IDs, SI-03 traceability, change-request template | ✅ |
| PP: Project planning | PM-01 | ⚠ Roles and dates still [TBD] |
| PMC: Project monitoring and control | Progress record template, issues, milestones | ⚠ No records yet |
| CM: Configuration management | CM-01, Git, branches, tags, CI | ✅ (tags begin at v2.0.0) |
| PPQA: Process and product QA | PR checklist, CI gate, safety review rule | ⚠ Branch protection not yet enabled on GitHub |
| MA: Measurement and analysis | CI results, test counts, defect counts by severity | ⚠ Collected but not yet reported |
| SAM: Supplier agreement management | Not applicable (no suppliers) | n/a |

**Level 3 (defined process)** would additionally need an organization-wide standard process, training records, peer-review records and decision analysis. The documents here can serve as the starting point for that.

## 5. Open actions to reach full compliance

1. Fill in the [TBD] fields in PM-01 (roles, dates), and have the project lead approve SI-01 and PM-01.
2. Turn on branch protection for `standard` on GitHub (CM-01 §3).
3. Run HW-01…HW-10 on the real controller and complete the 2.0.0 test report.
4. Keep progress and meeting records in `docs/records/`.
5. Complete M4 (testable view-model) to close the automated-test gap.
6. Work through the quality actions Q-01…Q-05 in QA-01 §3. Q-04 is already done in the User guide.
