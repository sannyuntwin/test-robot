using SantaRobotStudio.Epson;

namespace SantaRobotStudio.Tests;

public class MotionSettingsTests
{
    [Theory, Trait(Req.Trait, "SRS-F-08")]
    [InlineData(0, 10)]
    [InlineData(101, 10)]
    [InlineData(10, 0)]
    [InlineData(10, 101)]
    public void Speed_and_accel_outside_1_to_100_are_rejected(int speed, int accel) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new MotionSettings(speed, accel, false).Validate());

    [Fact, Trait(Req.Trait, "SRS-F-08")]
    public void Linear_speed_and_accel_scale_with_percent()
    {
        var s = new MotionSettings(10, 20, false);
        s.Validate();
        Assert.Equal(100, s.LinearSpeedMmPerSec);
        Assert.Equal(1000, s.LinearAccelMmPerSec2);
    }

    [Fact, Trait(Req.Trait, "SRS-F-08")]
    public void Description_states_power_mode()
    {
        Assert.StartsWith("Power LOW", new MotionSettings(5, 5, false).ToString(), StringComparison.Ordinal);
        Assert.StartsWith("Power HIGH", new MotionSettings(5, 5, true).ToString(), StringComparison.Ordinal);
    }

    [Fact, Trait(Req.Trait, "SRS-F-07")]
    public void Jog_step_limits_match_specification()
    {
        Assert.Equal(10, EpsonClient.MaxJointStepDeg);
        Assert.Equal(50, EpsonClient.MaxLinearStepMm);
        Assert.Equal(10, EpsonClient.MaxOrientationStepDeg);
    }
}
