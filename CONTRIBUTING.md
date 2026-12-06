# Contributing

The full process is in [docs/CM-01-Configuration-Management.md](docs/CM-01-Configuration-Management.md). In short:

1. **Start from an issue.** Use *Change request* or *Defect report*. Wait for approval before starting work.
2. **Branch** from `standard`: `feature/<issue>-<short-name>`.
3. **Code rules**
   - The build must have no warnings (they are errors).
   - Controller replies are parsed strictly. Never guess a value; throw `FormatException`.
   - Every motion command goes through `EpsonClient.PrepareMotionAsync` (interlocks and speed) and `ExecuteMotionAsync`.
   - Never retry a motor command automatically.
   - Don't add a way to send arbitrary SPEL commands to the controller.
4. **Tests.** Add a unit test tagged `[Trait("Requirement", "SRS-…")]`, or a self-test check, or a hardware test case in `docs/SI-04`.
5. **Docs.** Update `docs/SI-01`/`SI-03` if requirements changed, `docs/SI-06` if the operator workflow changed, and `CHANGELOG.md` under *Unreleased*.
6. **Pull request.** Complete the checklist and wait for CI to pass. Changes to motion, STOP, interlocks or limits need a second reviewer and hardware tests.
