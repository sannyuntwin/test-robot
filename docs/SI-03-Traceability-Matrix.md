# SI-03 Traceability Matrix

| Item | Value |
|---|---|
| Version | 2.0.0 |
| Standard reference | ISO/IEC 29110 SI.2.6 / SI.3.6 / SI.5 (Traceability record) · CMMI REQM SP 1.4 |

Links each requirement to its design element, code, and verification.

* **Unit tests:** `SantaRobotStudio.Tests`, tagged `[Trait("Requirement", "<ID>")]`. To run the tests for one requirement: `dotnet test SantaRobotStudio.Tests --filter "Requirement=SRS-S-04"`.
* **Self-test (I):** `dotnet run --project SantaRobotStudio.TestClient -- --self-test`. The check names are shown below.
* **Hardware (H):** test cases in [SI-04](SI-04-Test-Plan-and-Procedures.md) §4.

| Req | Design (SI-02) | Code | Unit test (U) | Self-test check (I) | Hardware / review |
|---|---|---|---|---|---|
| SRS-F-01 | §1, §2 | `EpsonClient.ConnectAsync/DisconnectAsync`, `MainWindow.Connect_Click` | — | Loopback login · Graceful logout | HW-01 |
| SRS-F-02 | §2, §4 | `EpsonStatus.Parse`, `MainWindow.PollAsync` | `Status_decodes_each_bit_and_error_code` | Loopback status | HW-01, HW-02 |
| SRS-F-03 | §1 | `C8Profile.Match`, `EpsonClient.ReadRobotModelAsync`, `MainWindow.DetectModelAsync` | `Controller_model_maps_to_profile` · `Unknown_model_has_no_profile` | Read robot model · Unknown model has no profile | HW-01 |
| SRS-F-04 | §2 | `EpsonPose.Parse`, `EpsonClient.ReadActualPoseAsync` | `Pose_parses_twelve_values_in_order` · `Pose_accepts_quoted_payload…` · `Live_pose_requires_positive_sequence` · `Pose_freshness_requires_a_changing_counter` | Loopback variable | HW-02 |
| SRS-F-05 | §2, §3 | `EpsonClient.SetMotorAsync/ReadMotorStateAsync`, `MainWindow.Motor_Click` | `Motor_readback_requires_explicit_value` | Motors initially off · Motor ON readback · Motor OFF readback | HW-03 |
| SRS-F-06 | §2 | `EpsonClient.ResetAsync`, `MainWindow.Reset_Click` | — | Reset | HW-09 |
| SRS-F-07 | §2 | `EpsonClient.JogJointAsync/JogCartesianAsync`, `MainWindow.Jog_Click/HoldJogAsync` | `Jog_step_limits_match_specification` | Joint jog +2.5° · Reject jog step > 10° · Cartesian jog Z −5 mm · Reject unknown Cartesian axis | HW-04, HW-05 |
| SRS-F-08 | §2, §6 | `MotionSettings`, `EpsonClient.PrepareMotionAsync` | `Speed_and_accel_outside_1_to_100_are_rejected` · `Linear_speed_and_accel_scale_with_percent` · `Description_states_power_mode` | Reject 0 % speed | — |
| SRS-F-09 | §5 | `MainWindow.Teach_Click/Reteach_Click/MoveRow/RemovePoint_Click`, `PointRow` | — | — | HW-06, review |
| SRS-F-10 | §5 | `MainWindow.ExportPoints_Click/ImportPoints_Click/ParsePoint` | — | — | HW-06, review |
| SRS-F-11 | §2 | `EpsonClient.MoveToJointsAsync`, `MainWindow.MoveToPoint_Click/RowGo_Click` | — | Go to joint point | HW-07 |
| SRS-F-12 | §3 | `MainWindow.StartSequence_Click/Pause_Click/Continue_Click` | — | — | HW-08 |
| SRS-F-13 | §2 | `EpsonClient.StartProgramAsync/Pause/Continue/StopProgramAsync` | — | Start main function 0 · Pause / Continue / Stop program | HW-10 |
| SRS-F-14 | §2 | `EpsonClient.ReadIoAsync` | — | Digital I/O · Memory I/O | — |
| SRS-F-15 | §2 | `EpsonClient.ParseJointRange/ReadConfiguredJointRangesAsync` | `Joint_range_parses_min_and_max_pulses` | — | — |
| SRS-F-16 | §1 | `MainWindow.AppendLog` | — | — | review |
| SRS-F-17 | §1 | `PreviewKinematics`, `OfflineStudio` | `Straight_chain_reaches_sum_of_link_lengths` · `Inverse_converges_from_exact_seed` · `Chain_rejects_invalid_input` | Generic IK exact seed · Generic FK straight chain | review |
| SRS-F-18 | §5 | `MainWindow.Load/SaveConnectionSettings` | — | — | review |
| SRS-F-19 | §1 | `HandTracker/hand_tracker.py`, `GestureReceiver`, `HandWorkArea`, `OneEuroFilter2D`, `HandTargetTracker`, `HandControlWindow`, `EpsonClient.MoveLinearToXyzAsync` | `HandTargetingTests` (mapping, orientations, filter, lock, re-lock) | Gesture message parse · Gesture UDP receiver · Hand target: straight move to X/Y at working Z | HW-11 |
| SRS-S-01 | §3 | `MainWindow.Arm_Checked` | — | — | HW-03, review |
| SRS-S-02 | §3 | `MainWindow.Disarm/CheckArmTimeout/PollAsync/RunAsync` | — | — | HW-08, HW-09, review |
| SRS-S-03 | §3 | `EpsonClient.RequireMotionReadyAsync` | — | Jog rejected while motors off | HW-03, HW-09 |
| SRS-S-04 | §1, §6 | `C8Profile.Validate/IsWithinLimits`, `EpsonClient.JogJointAsync/MoveToJointsAsync` | `Zero_position_is_valid_for_every_model` · `Target_outside_catalog_limit_is_rejected` · `Non_finite_or_wrong_length_target_is_rejected` · `Cx7_uses_its_own_catalog_limits` | Out-of-range target rejected before sending · CX7L catalog limits · IsWithinLimits | — |
| SRS-S-05 | §2, §6 | `EpsonClient.StopAllAsync`, `MainWindow.StopAllAsync` | — | STOP aborts in-flight move · Aborted move did not complete · Connection survives abort · STOP ALL with nothing moving | HW-08 |
| SRS-S-06 | — | `MainWindow.xaml` (jog card hint, Arm confirmation) | — | — | review |
| SRS-S-07 | — | `MainWindow.Confirm` callers | — | — | HW-07, review |
| SRS-S-08 | §6 | `EpsonClient.SetMotorAsync/ParseMotorReadback` | `Motor_readback_never_guesses_state` | Bare acknowledgement never treated as motor state | HW-03 |
| SRS-S-09 | §3 | `MainWindow.HoldJogAsync/Jog_Press/Jog_Release*`, `EpsonClient.JogJointSegmentAsync/JogCartesianSegmentAsync` | — | Hold-jog segments · Reject oversized hold segment | HW-05 |
| SRS-S-10 | §3 | `MainWindow.TryAllowHandMoves/RequestHandMove/Disarm`, `HandControlWindow.Process/SendStop` | `HandTargetingTests` (zone, invalid area, one request per lock, fist/lost hand/stale clears) | Hand target: invalid coordinate rejected before sending · Stale gesture frame is not fresh | HW-11, review |
| SRS-N-01 | §4 | `MainWindow.xaml` safety bar (outside the tabs) | — | — | review |
| SRS-N-02 | §4 | `MainWindow.ShowBanner` | — | — | HW-02, HW-09, review |
| SRS-N-03 | — | All `Parse*` methods | `Pose_rejects_incomplete_or_non_finite_values` · `Status_rejects_malformed_reply` · `Joint_range_rejects_invalid_reply` | Reject incomplete pose · Reject non-finite pose | — |
| SRS-N-04 | §2 | `EpsonClient.TimeoutMs/MotionTimeoutMs/SendCoreAsync` | — | STOP aborts in-flight move | — |
| SRS-N-05 | — | `Directory.Build.props`, `.github/workflows/ci.yml` | — | — | review |

## Coverage summary

| Category | Requirements | Verified by an automated test (U or I) | Hardware / review only |
|---|---|---|---|
| Functional | 18 | 13 | F-09, F-10, F-12, F-16, F-18 |
| Safety-related | 9 | 6 | S-01, S-02, S-06, S-07 |
| Non-functional | 5 | 2 | N-01, N-02, N-05 |

**Improvement item:** Most of the UI-only requirements (F-09, F-10, F-12, S-01, S-02, S-07) can't be tested automatically because their logic lives in `MainWindow.xaml.cs`. Moving that logic into a view-model would make it unit-testable. This is tracked as a planned change in [PM-01](PM-01-Project-Plan.md) §7.
