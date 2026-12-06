using SantaRobotStudio.Core;

namespace SantaRobotStudio.Tests;

public class PreviewKinematicsTests
{
    [Fact, Trait(Req.Trait, "SRS-F-17")]
    public void Straight_chain_reaches_sum_of_link_lengths()
    {
        var home = PreviewKinematics.Forward(new double[6]);
        Assert.Equal(1680, home.X, 0.01);
        Assert.Equal(0, home.Y, 0.01);
        Assert.Equal(450, home.Z, 0.01);
    }

    [Fact, Trait(Req.Trait, "SRS-F-17")]
    public void Inverse_converges_from_exact_seed()
    {
        var seed = new double[] { 0, 20, 20, 0, 10, 0 };
        var target = PreviewKinematics.Forward(seed, C8Profile.Models[0]);
        Assert.True(PreviewKinematics.TryInverse(target, seed, C8Profile.Models[0], out _));
    }

    [Fact, Trait(Req.Trait, "SRS-F-17")]
    public void Model_geometry_matches_catalog_reach()
    {
        foreach (var profile in C8Profile.Models)
        {
            var lengths = PreviewKinematics.LinkLengths(profile);
            Assert.Equal(400, lengths[0], 0.01);
            Assert.Equal(profile.FlangeReachMm, lengths.Skip(1).Sum(), 0.5);
            var tcp = PreviewKinematics.Forward(new double[6], profile);
            Assert.Equal(400, tcp.Z, 0.5);
            Assert.Equal(profile.FlangeReachMm, Math.Sqrt(tcp.X * tcp.X + tcp.Y * tcp.Y), 0.5);
        }
    }

    [Fact, Trait(Req.Trait, "SRS-F-17")]
    public void Larger_model_has_longer_preview_arm()
    {
        var a701 = C8Profile.Match("C8-A701");
        var a1401 = C8Profile.Match("C8-A1401");
        Assert.True(PreviewKinematics.Forward(new double[6], a1401).X > PreviewKinematics.Forward(new double[6], a701).X);
    }

    [Fact, Trait(Req.Trait, "SRS-F-17")]
    public void Chain_rejects_invalid_input() =>
        Assert.Throws<ArgumentException>(() => PreviewKinematics.Chain([0, 0, double.NaN, 0, 0, 0]));
}
