## Change

<!-- What changed and why. Link the change request / defect: "Closes #12" -->

**Requirement IDs affected:** <!-- e.g. SRS-F-09, SRS-S-04, or "none" -->

## Verification checklist

- [ ] CI is green (build, unit tests, self-test)
- [ ] New or changed behaviour has a test tagged with its requirement ID, or a hardware test case (HW-xx) in `docs/SI-04`
- [ ] `docs/SI-01` (requirements) and `docs/SI-03` (traceability) updated if requirements changed
- [ ] `CHANGELOG.md` updated under *Unreleased*
- [ ] User guide (`docs/SI-06`) updated if the operator workflow changed

## Safety review (required if any box applies)

- [ ] Touches motion, motor, STOP, interlocks, limits or confirmations (`EpsonClient`, `MainWindow` motion code, `C8Profile`)
- [ ] Changes commands sent to the controller

If any box above is ticked: second reviewer approval and hardware test cases HW-01 … HW-10 at reduced speed are required before release.
