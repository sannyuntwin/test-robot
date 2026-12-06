using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using SantaRobotStudio.Epson;

namespace SantaRobotStudio.App;

/// <summary>
/// One taught or imported point. Joint angles are the motion target.
/// Cartesian values are only shown while they still match the joints;
/// editing a joint value marks them as unknown.
/// </summary>
public sealed class PointRow : INotifyPropertyChanged
{
    private string _name = "P";
    private string _comment = "";
    private readonly double[] _joints = new double[6];
    private double _x, _y, _z, _u, _v, _w;
    private bool _cartesianKnown;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Name { get => _name; set { _name = string.IsNullOrWhiteSpace(value) ? _name : value.Trim(); OnChanged(); } }
    public string Comment { get => _comment; set { _comment = value ?? ""; OnChanged(); } }
    public DateTimeOffset Time { get; set; } = DateTimeOffset.Now;

    public double J1 { get => _joints[0]; set => SetJoint(0, value); }
    public double J2 { get => _joints[1]; set => SetJoint(1, value); }
    public double J3 { get => _joints[2]; set => SetJoint(2, value); }
    public double J4 { get => _joints[3]; set => SetJoint(3, value); }
    public double J5 { get => _joints[4]; set => SetJoint(4, value); }
    public double J6 { get => _joints[5]; set => SetJoint(5, value); }

    public bool CartesianKnown => _cartesianKnown;
    public double X => _x;
    public double Y => _y;
    public double Z => _z;
    public double U => _u;
    public double V => _v;
    public double W => _w;
    public string XText => Fmt(_x);
    public string YText => Fmt(_y);
    public string ZText => Fmt(_z);

    public double[] JointArray() => (double[])_joints.Clone();

    public static PointRow FromPose(string name, EpsonPose pose)
    {
        var row = new PointRow { _name = name };
        row.SetPose(pose);
        return row;
    }

    public static PointRow FromJoints(string name, IReadOnlyList<double> q)
    {
        if (q.Count != 6 || q.Any(v => !double.IsFinite(v))) throw new FormatException($"{name}: six finite joint values required.");
        var row = new PointRow { _name = name };
        for (int i = 0; i < 6; i++) row._joints[i] = q[i];
        return row;
    }

    /// <summary>Replaces joints and Cartesian values with an actual controller reading.</summary>
    public void SetPose(EpsonPose pose)
    {
        var q = pose.JointArray();
        for (int i = 0; i < 6; i++) _joints[i] = q[i];
        (_x, _y, _z, _u, _v, _w) = (pose.X, pose.Y, pose.Z, pose.U, pose.V, pose.W);
        _cartesianKnown = true;
        Time = DateTimeOffset.Now;
        OnChanged(string.Empty); // refresh every column
    }

    public void SetCartesian(double x, double y, double z, double u, double v, double w)
    {
        (_x, _y, _z, _u, _v, _w) = (x, y, z, u, v, w);
        _cartesianKnown = true;
        OnChanged(string.Empty);
    }

    public string Describe() => CartesianKnown
        ? FormattableString.Invariant($"{Name}  X {X:F2}  Y {Y:F2}  Z {Z:F2}")
        : FormattableString.Invariant($"{Name}  J {J1:F2} {J2:F2} {J3:F2} {J4:F2} {J5:F2} {J6:F2}");

    private void SetJoint(int index, double value)
    {
        if (!double.IsFinite(value) || Math.Abs(value) > 720)
            throw new ArgumentOutOfRangeException(nameof(value), "Joint value must be between -720 and 720.");
        if (_joints[index] == value) return;
        _joints[index] = value;
        _cartesianKnown = false; // no longer matches the taught Cartesian position
        OnChanged($"J{index + 1}");
        OnChanged(nameof(CartesianKnown));
        OnChanged(nameof(XText));
        OnChanged(nameof(YText));
        OnChanged(nameof(ZText));
    }

    private string Fmt(double v) => _cartesianKnown ? v.ToString("F2", CultureInfo.InvariantCulture) : "—";

    private void OnChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
