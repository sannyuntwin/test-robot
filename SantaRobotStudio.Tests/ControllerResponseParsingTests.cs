using SantaRobotStudio.Epson;

namespace SantaRobotStudio.Tests;

/// <summary>Malformed controller replies must be rejected, never guessed (SRS-N-03).</summary>
public class ControllerResponseParsingTests
{
    // ---------- Pose (SRS-F-04) ----------

    [Fact, Trait(Req.Trait, "SRS-F-04")]
    public void Pose_parses_twelve_values_in_order()
    {
        var p = EpsonPose.Parse("1,2,3,4,5,6,7,8,9,10,11,12");
        Assert.Equal((1d, 6d, 7d, 12d), (p.X, p.W, p.J1, p.J6));
        Assert.Equal(new double[] { 7, 8, 9, 10, 11, 12 }, p.JointArray());
    }

    [Fact, Trait(Req.Trait, "SRS-F-04")]
    public void Pose_accepts_quoted_payload_and_invariant_decimals()
    {
        var p = EpsonPose.Parse("\"1.5, 2,3,4,5,6,7,8,9,10,11,-12.25\"");
        Assert.Equal(1.5, p.X);
        Assert.Equal(-12.25, p.J6);
    }

    [Theory, Trait(Req.Trait, "SRS-N-03")]
    [InlineData("1,2")]
    [InlineData("1,2,3,4,5,6,7,8,9,10,11,12,13")]
    [InlineData("NaN,2,3,4,5,6,7,8,9,10,11,12")]
    [InlineData("Infinity,2,3,4,5,6,7,8,9,10,11,12")]
    public void Pose_rejects_incomplete_or_non_finite_values(string payload) =>
        Assert.Throws<FormatException>(() => EpsonPose.Parse(payload));

    // ---------- Status (SRS-F-02) ----------

    [Fact, Trait(Req.Trait, "SRS-F-02")]
    public void Status_decodes_each_bit_and_error_code()
    {
        var s = EpsonStatus.Parse("#GetStatus,00100000001,0000");
        Assert.True(s.Auto);
        Assert.True(s.Ready);
        Assert.False(s.EStop || s.Safeguard || s.Error || s.Running);

        var fault = EpsonStatus.Parse("#GetStatus,00001110000,4001");
        Assert.True(fault.SeriousError && fault.Safeguard && fault.EStop);
        Assert.Equal(4001, fault.ErrorCode);
    }

    [Theory, Trait(Req.Trait, "SRS-N-03")]
    [InlineData("#GetStatus,0010000000,0000")]   // 10 bits
    [InlineData("#GetStatus,00100000002,0000")]  // non-binary
    [InlineData("#Login,00100000001,0000")]      // wrong reply
    [InlineData("#GetStatus,00100000001")]       // missing code
    public void Status_rejects_malformed_reply(string reply) =>
        Assert.Throws<FormatException>(() => EpsonStatus.Parse(reply));

    // ---------- Motor readback (SRS-F-05, SRS-S-08) ----------

    [Theory, Trait(Req.Trait, "SRS-F-05")]
    [InlineData("#Execute,\" 1\n\"", true)]
    [InlineData("#Execute,\" 0\n\"", false)]
    public void Motor_readback_requires_explicit_value(string reply, bool expected) =>
        Assert.Equal(expected, EpsonClient.ParseMotorReadback(reply));

    [Theory, Trait(Req.Trait, "SRS-S-08")]
    [InlineData("#Execute,0")]          // bare acknowledgement is not a state
    [InlineData("#Execute,\"\"")]
    [InlineData("#Execute,\" 2\"")]
    public void Motor_readback_never_guesses_state(string reply) =>
        Assert.Throws<FormatException>(() => EpsonClient.ParseMotorReadback(reply));

    // ---------- Configured joint ranges (SRS-F-15) ----------

    [Fact, Trait(Req.Trait, "SRS-F-15")]
    public void Joint_range_parses_min_and_max_pulses()
    {
        Assert.Equal((-1000L, 2000L), EpsonClient.ParseJointRange("#Execute,\"-1000 2000\r\n\""));
    }

    [Theory, Trait(Req.Trait, "SRS-N-03")]
    [InlineData("#Execute,\"2000 -1000\"")]  // min >= max
    [InlineData("#Execute,\"100\"")]
    [InlineData("#Execute,0")]
    public void Joint_range_rejects_invalid_reply(string reply) =>
        Assert.Throws<FormatException>(() => EpsonClient.ParseJointRange(reply));

    // ---------- Live telemetry ----------

    [Fact, Trait(Req.Trait, "SRS-F-04")]
    public void Live_pose_requires_positive_sequence()
    {
        var live = EpsonLivePose.Parse("7,1,2,3,4,5,6,7,8,9,10,11,12");
        Assert.Equal(7, live.Sequence);
        Assert.Throws<FormatException>(() => EpsonLivePose.Parse("0,1,2,3,4,5,6,7,8,9,10,11,12"));
    }

    [Fact, Trait(Req.Trait, "SRS-F-04")]
    public void Pose_freshness_requires_a_changing_counter()
    {
        var f = new PoseFreshness();
        Assert.False(f.Observe(7, 0));       // first sample proves nothing
        Assert.True(f.Observe(8, 500));      // counter moved
        Assert.False(f.Observe(8, 2100));    // stopped for > 1.5 s
        f.Reset();
        Assert.False(f.Observe(8, 2200));    // reconnect needs a new change
    }
}
