using System.Globalization;

namespace SantaRobotStudio.Core;

/// <summary>Which robot direction the operator's hand moves the cursor when it moves right / up in the camera image.</summary>
public enum HandOrientation
{
    /// <summary>Right = +X, up = +Y.</summary>
    RightPlusX,
    /// <summary>Right = +Y, up = −X.</summary>
    RightPlusY,
    /// <summary>Right = −X, up = −Y.</summary>
    RightMinusX,
    /// <summary>Right = −Y, up = +X.</summary>
    RightMinusY,
}

/// <summary>A target in the robot base frame (mm).</summary>
public readonly record struct RobotXy(double X, double Y)
{
    public double DistanceTo(RobotXy other) => Math.Sqrt((X - other.X) * (X - other.X) + (Y - other.Y) * (Y - other.Y));

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"X {X:F1}  Y {Y:F1}");
}

/// <summary>
/// The rectangle of the robot workspace that the camera's active zone is stretched over, plus the
/// fixed working height. Every hand target lies inside this box; the box is set during commissioning.
/// </summary>
public sealed record HandWorkArea(double XMin, double XMax, double YMin, double YMax, double Z, HandOrientation Orientation)
{
    /// <summary>Margin of the camera image that is not used (0..1), so the hand never leaves the picture at the edge.</summary>
    public const double ZoneMargin = 0.15;

    public const double MinSizeMm = 20;
    public const double MaxSizeMm = 1500;
    public const double MaxAbsMm = 2000;

    /// <summary>Throws <see cref="ArgumentException"/> when the box is not usable.</summary>
    public void Validate()
    {
        foreach (var v in new[] { XMin, XMax, YMin, YMax, Z })
            if (!double.IsFinite(v) || Math.Abs(v) > MaxAbsMm)
                throw new ArgumentException($"Work area values must be numbers within ±{MaxAbsMm} mm.");
        if (XMax - XMin < MinSizeMm || YMax - YMin < MinSizeMm)
            throw new ArgumentException($"Work area must be at least {MinSizeMm} mm in X and in Y (min < max).");
        if (XMax - XMin > MaxSizeMm || YMax - YMin > MaxSizeMm)
            throw new ArgumentException($"Work area must be at most {MaxSizeMm} mm in X and in Y.");
        if (!Enum.IsDefined(Orientation))
            throw new ArgumentException("Unknown orientation.");
    }

    public bool Contains(RobotXy p) =>
        double.IsFinite(p.X) && double.IsFinite(p.Y) &&
        p.X >= XMin && p.X <= XMax && p.Y >= YMin && p.Y <= YMax;

    /// <summary>
    /// Maps a point of the (mirrored) camera image, 0..1 with y down, to the robot box.
    /// Returns null when the point is outside the active zone.
    /// </summary>
    public RobotXy? Map(Vec2 image)
    {
        if (!double.IsFinite(image.X) || !double.IsFinite(image.Y)) return null;
        double span = 1 - 2 * ZoneMargin;
        double u = (image.X - ZoneMargin) / span;          // 0 = left, 1 = right
        double v = (1 - image.Y - ZoneMargin) / span;      // 0 = bottom, 1 = top
        if (u < 0 || u > 1 || v < 0 || v > 1) return null;

        double w = XMax - XMin, h = YMax - YMin;
        return Orientation switch
        {
            HandOrientation.RightPlusX => new RobotXy(XMin + u * w, YMin + v * h),
            HandOrientation.RightPlusY => new RobotXy(XMax - v * w, YMin + u * h),
            HandOrientation.RightMinusX => new RobotXy(XMax - u * w, YMax - v * h),
            HandOrientation.RightMinusY => new RobotXy(XMin + v * w, YMax - u * h),
            _ => null,
        };
    }

    /// <summary>Inverse of <see cref="Map"/> as fractions of the box: (0,0) bottom-left, (1,1) top-right of the screen.</summary>
    public Vec2 ToScreenFraction(RobotXy p)
    {
        double fx = (p.X - XMin) / (XMax - XMin), fy = (p.Y - YMin) / (YMax - YMin);
        return Orientation switch
        {
            HandOrientation.RightPlusX => new Vec2(fx, fy),
            HandOrientation.RightPlusY => new Vec2(fy, 1 - fx),
            HandOrientation.RightMinusX => new Vec2(1 - fx, 1 - fy),
            _ => new Vec2(1 - fy, fx),
        };
    }
}

/// <summary>
/// One Euro filter (Casiez et al., 2012) for a 2D point: smooths hand jitter when the hand is still,
/// follows quickly when it moves.
/// </summary>
public sealed class OneEuroFilter2D(double minCutoffHz = 1.0, double beta = 0.02, double derivativeCutoffHz = 1.0)
{
    private RobotXy? _value;
    private RobotXy _speed;
    private DateTime _last;

    public void Reset() => _value = null;

    public RobotXy Filter(RobotXy input, DateTime timeUtc)
    {
        if (_value is not { } previous)
        {
            _value = input;
            _speed = default;
            _last = timeUtc;
            return input;
        }
        double dt = Math.Clamp((timeUtc - _last).TotalSeconds, 1e-3, 0.5);
        _last = timeUtc;

        var rawSpeed = new RobotXy((input.X - previous.X) / dt, (input.Y - previous.Y) / dt);
        double ad = Alpha(derivativeCutoffHz, dt);
        _speed = new RobotXy(_speed.X + ad * (rawSpeed.X - _speed.X), _speed.Y + ad * (rawSpeed.Y - _speed.Y));

        double speed = Math.Sqrt(_speed.X * _speed.X + _speed.Y * _speed.Y);
        double a = Alpha(minCutoffHz + beta * speed, dt);
        var next = new RobotXy(previous.X + a * (input.X - previous.X), previous.Y + a * (input.Y - previous.Y));
        _value = next;
        return next;
    }

    private static double Alpha(double cutoffHz, double dt)
    {
        double tau = 1 / (2 * Math.PI * cutoffHz);
        return 1 / (1 + tau / dt);
    }
}

public enum HandTargetState
{
    /// <summary>No fresh hand in view.</summary>
    NoHand,
    /// <summary>Hand in view, not pointing into the active zone.</summary>
    Idle,
    /// <summary>Pointing: the cursor follows the fingertip; holding still locks the target.</summary>
    Aiming,
    /// <summary>A target is locked and waits for thumbs-up.</summary>
    Locked,
}

public enum HandTargetEvent { None, Locked, MoveRequested, Cleared }

/// <summary>
/// Hand-target state machine. Point with the index finger to move the cursor, hold still to lock the
/// target, thumbs-up to request a move to it (once per lock). A fist, a lost hand or a stopped tracker
/// clears the target. The request is only a request: the application still checks every interlock and
/// asks the operator to confirm on screen.
/// </summary>
public sealed class HandTargetTracker
{
    private readonly OneEuroFilter2D _filter = new();
    private RobotXy _dwellAnchor;
    private DateTime _dwellStart;
    private bool _dwelling;
    private bool _requested;

    public HandTargetTracker(HandWorkArea area, TimeSpan? dwell = null, double steadyMm = 8)
    {
        ArgumentNullException.ThrowIfNull(area);
        area.Validate();
        if (steadyMm <= 0 || !double.IsFinite(steadyMm)) throw new ArgumentOutOfRangeException(nameof(steadyMm));
        Area = area;
        Dwell = dwell ?? TimeSpan.FromSeconds(1);
        SteadyMm = steadyMm;
    }

    public HandWorkArea Area { get; }
    public TimeSpan Dwell { get; }
    public double SteadyMm { get; }

    public HandTargetState State { get; private set; } = HandTargetState.NoHand;

    /// <summary>Filtered position the hand points at, or null when not pointing into the zone.</summary>
    public RobotXy? Cursor { get; private set; }

    /// <summary>Locked target, or null.</summary>
    public RobotXy? Target { get; private set; }

    /// <summary>0..1 progress of the hold-still timer.</summary>
    public double DwellProgress { get; private set; }

    /// <summary>Clears the target (after a move, STOP, or a change of settings).</summary>
    public void Clear()
    {
        Target = null;
        _requested = false;
        ResetDwell();
        if (State == HandTargetState.Locked) State = HandTargetState.Idle;
    }

    /// <summary>Feeds one frame (null = no frame). Stale frames count as "no hand".</summary>
    public HandTargetEvent Update(GestureFrame? frame, DateTime nowUtc)
    {
        if (!GestureReceiver.IsFresh(frame, nowUtc) || !frame!.HandPresent)
        {
            bool had = Target != null;
            Clear();
            Cursor = null;
            _filter.Reset();
            State = HandTargetState.NoHand;
            return had ? HandTargetEvent.Cleared : HandTargetEvent.None;
        }

        switch (frame.Gesture)
        {
            case HandGesture.Fist:
            {
                bool had = Target != null;
                Clear();
                Cursor = null;
                _filter.Reset();
                State = HandTargetState.Idle;
                return had ? HandTargetEvent.Cleared : HandTargetEvent.None;
            }

            case HandGesture.ThumbsUp:
                Cursor = null;
                _filter.Reset();
                ResetDwell();
                if (Target != null && !_requested)
                {
                    _requested = true;
                    return HandTargetEvent.MoveRequested;
                }
                return HandTargetEvent.None;

            case HandGesture.Point:
                return Aim(frame, nowUtc);

            default:
                // Open palm, pinch, unknown: keep a locked target, stop aiming.
                Cursor = null;
                _filter.Reset();
                ResetDwell();
                State = Target != null ? HandTargetState.Locked : HandTargetState.Idle;
                return HandTargetEvent.None;
        }
    }

    private HandTargetEvent Aim(GestureFrame frame, DateTime nowUtc)
    {
        if (Area.Map(frame.IndexTip) is not { } raw)
        {
            Cursor = null;
            _filter.Reset();
            ResetDwell();
            State = Target != null ? HandTargetState.Locked : HandTargetState.Idle;
            return HandTargetEvent.None;
        }

        var cursor = _filter.Filter(raw, frame.ReceivedUtc);
        Cursor = cursor;
        State = Target != null ? HandTargetState.Locked : HandTargetState.Aiming;

        if (!_dwelling || cursor.DistanceTo(_dwellAnchor) > SteadyMm)
        {
            _dwelling = true;
            _dwellAnchor = cursor;
            _dwellStart = nowUtc;
        }
        DwellProgress = Math.Clamp((nowUtc - _dwellStart) / Dwell, 0, 1);
        if (DwellProgress < 1) return HandTargetEvent.None;

        // Held still long enough: lock (or move the lock) when this is a new place.
        if (Target is { } current && current.DistanceTo(cursor) <= SteadyMm) return HandTargetEvent.None;
        if (!Area.Contains(cursor)) return HandTargetEvent.None;
        Target = cursor;
        _requested = false;
        State = HandTargetState.Locked;
        return HandTargetEvent.Locked;
    }

    private void ResetDwell()
    {
        _dwelling = false;
        DwellProgress = 0;
    }
}
