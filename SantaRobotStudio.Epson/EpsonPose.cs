using System.Globalization;

namespace SantaRobotStudio.Epson;

// A stored snapshot is not evidence of fresh controller telemetry.
public sealed record EpsonPose(
    double X, double Y, double Z, double U, double V, double W,
    double J1, double J2, double J3, double J4, double J5, double J6)
{
    public static EpsonPose Parse(string payload)
    {
        var fields = payload.Trim().Trim('"').Split(',');
        if (fields.Length != 12)
            throw new FormatException("Expected 12 pose values.");
        var values = fields.Select(s =>
            double.Parse(s.Trim(), NumberStyles.Float,
                CultureInfo.InvariantCulture)).ToArray();
        if (values.Any(v => !double.IsFinite(v)))
            throw new FormatException("Non-finite pose value.");
        return new EpsonPose(values[0], values[1], values[2],
            values[3], values[4], values[5], values[6], values[7],
            values[8], values[9], values[10], values[11]);
    }

    public double[] JointArray() => [J1, J2, J3, J4, J5, J6];
}
