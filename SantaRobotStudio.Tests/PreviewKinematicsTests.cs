using SantaRobotStudio.Core;

namespace SantaRobotStudio.Tests;

public class PreviewKinematicsTests
{
    [Fact, Trait(Req.Trait, "SRS-F-17")]
    public void Straight_chain_reaches_sum_of_link_lengths()
    {
        Assert.Equal(2130, PreviewKinematics.Forward(new double[6]).Z, 0.01);
    }

    [Fact, Trait(Req.Trait, "SRS-F-17")]
    public void Inverse_converges_from_exact_seed()
    {
        var seed = new double[] { 0, 20, 20, 0, 10, 0 };
        var target = PreviewKinematics.Forward(seed);
        Assert.True(PreviewKinematics.TryInverse(target, seed, C8Profile.Models[0], out _));
    }

    [Fact, Trait(Req.Trait, "SRS-F-17")]
    public void Chain_rejects_invalid_input() =>
        Assert.Throws<ArgumentException>(() => PreviewKinematics.Chain([0, 0, double.NaN, 0, 0, 0]));
}
