# CM-01 Configuration Management and Release Procedure

| Item | Value |
|---|---|
| Version | 1.0 (2026-12-06) |
| Standard reference | ISO/IEC 29110 PM.2 / SI.6 (Software configuration, version control) · ISO/IEC 12207 6.3.5 · CMMI CM |

## 1. Repository

GitHub: `https://github.com/sannyuntwin/test-robot`. All source code, tests, build settings and lifecycle documents are kept under version control. Build outputs (`bin/`, `obj/`, `publish*/`) are never committed (`.gitignore`).

## 2. Configuration items

| ID | Item | Path |
|---|---|---|
| CI-SRC | Source code | `SantaRobotStudio.*/` |
| CI-TEST | Unit and integration tests | `SantaRobotStudio.Tests/`, `SantaRobotStudio.TestClient/SelfTest.cs` |
| CI-BUILD | Build settings and version | `Directory.Build.props`, `*.csproj`, `SantaRobotStudio.slnx`, `.github/workflows/ci.yml` |
| CI-DOC | Lifecycle documents | `docs/`, `README.md`, `CHANGELOG.md` |
| CI-REL | Released build | GitHub release asset, from tag `vX.Y.Z` |

## 3. Branches

| Branch | Purpose | Rule |
|---|---|---|
| `standard` | Process-compliant line of development (this baseline) | Changes only through pull requests with green CI |
| `main` | Original development line | Will be merged from `standard` once the process is adopted |
| `feature/<issue>-<short-name>` | One change request or defect | Branch from `standard`, merge by PR, then delete |

Recommended GitHub setting: protect `standard` (and later `main`) by requiring a pull request, a passing **CI** check, and at least one approving review.

## 4. Versioning

[Semantic Versioning](https://semver.org): `MAJOR.MINOR.PATCH`.

* **MAJOR:** incompatible change to the operator workflow or the points file format.
* **MINOR:** new function, backwards compatible.
* **PATCH:** defect fix only.

The version is set **only** in `Directory.Build.props` (`<Version>`), and in the window title in `MainWindow.xaml`.

## 5. Change control

1. Open an issue (*Change request* or *Defect report*).
2. The project lead approves it in the issue.
3. Create `feature/<issue>-…` from `standard`.
4. Implement the change, and update the tests, `docs/` and `CHANGELOG.md` (*Unreleased*).
5. Open a PR, complete the checklist, and wait for CI to pass. Safety-marked changes need a second approval.
6. Merge, then delete the branch.

## 6. Release procedure (baseline)

1. All approved changes for the release are merged, and CI on `standard` is green.
2. Set `<Version>` in `Directory.Build.props` and the window title. Move the CHANGELOG *Unreleased* entries under the new version and date.
3. Run all hardware test cases (SI-04 §4) and commit the test report to `docs/test-reports/`.
4. The project lead approves the release (records it in the test report §4).
5. Tag:
   ```
   git tag -a v2.0.0 -m "Release 2.0.0"
   git push origin v2.0.0
   ```
6. The **Release** workflow checks that the tag matches `<Version>`, runs all automated tests, builds the self-contained MSI, signs it, and creates the GitHub release with the MSI and its SHA-256. Paste the CHANGELOG section into the release notes.

**Code signing.** Store the certificate as repository secrets: `SIGN_CERT_PFX_BASE64` (the .pfx file, base64-encoded) and `SIGN_CERT_PASSWORD`. Without them the workflow still runs, but the MSI is unsigned and a warning is shown. An unsigned build must not be delivered to a customer.

A tag is never moved or deleted. A fix after a release becomes a new PATCH version.

## 7. Backup and recovery

GitHub holds the master copy, and every developer clone is a full backup. Any released version can be rebuilt from its tag with the commands in §6.
