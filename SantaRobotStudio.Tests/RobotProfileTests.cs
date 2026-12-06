using SantaRobotStudio.Core;

namespace SantaRobotStudio.Tests;

public class RobotProfileTests
{
    [Theory, Trait(Req.Trait, "SRS-F-03")]
    [InlineData("C8-A901S", "C8-A901")]
    [InlineData("c8-a701", "C8-A701")]
    [InlineData("C8-A1401", "C8-A1401")]
    [InlineData("CX7-A901S", "CX7-A901")]
    public void Controller_model_maps_to_profile(string reported, string expected) =>
        Assert.Equal(expected, C8Profile.Match(reported)?.Name);

    [Theory, Trait(Req.Trait, "SRS-F-03")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("G6-551S")]
    [InlineData("CX7-A901X")]
    public void Unknown_model_has_no_profile(string? reported) =>
        Assert.Null(C8Profile.Match(reported));

    [Fact, Trait(Req.Trait, "SRS-S-04")]
    public void Zero_position_is_valid_for_every_model()
    {
        foreach (var profile in C8Profile.Models)
            profile.Validate(new double[6]);
    }

    [Fact, Trait(Req.Trait, "SRS-S-04")]
    public void Target_outside_catalog_limit_is_rejected()
    {
        var c8 = C8Profile.Models[0];
        Assert.Throws<ArgumentOutOfRangeException>(() => c8.Validate([241, 0, 0, 0, 0, 0]));
        Assert.False(c8.IsWithinLimits([0, 0, 0, 0, 136, 0]));
        Assert.True(c8.IsWithinLimits([240, 0, 0, 0, 135, 0]));
    }

    [Fact, Trait(Req.Trait, "SRS-S-04")]
    public void Non_finite_or_wrong_length_target_is_rejected()
    {
        var c8 = C8Profile.Models[0];
        Assert.False(c8.IsWithinLimits([double.NaN, 0, 0, 0, 0, 0]));
        Assert.False(c8.IsWithinLimits([0, 0, 0]));
        Assert.Throws<ArgumentException>(() => c8.Validate([0, 0, 0]));
    }

    [Fact, Trait(Req.Trait, "SRS-S-04")]
    public void Cx7_uses_its_own_catalog_limits()
    {
        var cx7 = C8Profile.Match("CX7-A901S")!;
        Assert.Equal(
            new JointRange[] { new(-180, 180), new(-155, 67), new(-63, 193), new(-270, 270), new(-135, 135), new(-540, 540) },
            cx7.Limits);
    }
}
