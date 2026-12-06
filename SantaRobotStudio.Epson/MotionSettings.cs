namespace SantaRobotStudio.Epson;

/// <summary>
/// Motion profile applied to the controller before every motion command.
/// The controller resets Power/Speed/Accel on Motor On and Reset, so the
/// client re-applies these values every time instead of caching them.
/// </summary>
public sealed record MotionSettings(int SpeedPercent, int AccelPercent, bool HighPower)
{
    /// <summary>SpeedS (mm/s) per 1 % of the speed slider for linear moves.</summary>
    public const int LinearSpeedPerPercent = 10;

    /// <summary>AccelS (mm/s²) per 1 % of the acceleration slider for linear moves.</summary>
    public const int LinearAccelPerPercent = 50;

    public int LinearSpeedMmPerSec => SpeedPercent * LinearSpeedPerPercent;
    public int LinearAccelMmPerSec2 => AccelPercent * LinearAccelPerPercent;

    public void Validate()
    {
        if (SpeedPercent is < 1 or > 100)
            throw new ArgumentOutOfRangeException(nameof(SpeedPercent), "Speed must be 1–100 %.");
        if (AccelPercent is < 1 or > 100)
            throw new ArgumentOutOfRangeException(nameof(AccelPercent), "Acceleration must be 1–100 %.");
    }

    public override string ToString() =>
        $"{(HighPower ? "Power HIGH" : "Power LOW")}, speed {SpeedPercent} %, accel {AccelPercent} %";
}

/// <summary>
/// The controller reported a fault, or a command result could not be confirmed.
/// Motion state is uncertain; the UI disables motion when this is raised.
/// </summary>
public sealed class RobotFaultException : Exception
{
    public RobotFaultException() { }
    public RobotFaultException(string message) : base(message) { }
    public RobotFaultException(string message, Exception innerException) : base(message, innerException) { }
}
