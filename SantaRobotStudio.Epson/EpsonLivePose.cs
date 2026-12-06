using System.Globalization;
namespace SantaRobotStudio.Epson;

public sealed record EpsonLivePose(long Sequence, EpsonPose Pose)
{
    public static EpsonLivePose Parse(string payload)
    {
        var value=payload.Trim().Trim('"');
        var comma=value.IndexOf(',', StringComparison.Ordinal);
        if(comma<1 || !long.TryParse(value[..comma].Trim(),NumberStyles.Integer,CultureInfo.InvariantCulture,out var seq) || seq<=0)
            throw new FormatException("Missing valid telemetry sequence.");
        return new EpsonLivePose(seq,EpsonPose.Parse(value[(comma+1)..]));
    }
}

public sealed class PoseFreshness
{
    private long? _previous;
    private long? _changed;
    public void Reset(){_previous=null;_changed=null;}
    public bool Observe(long seq,long now)
    {
        if(_previous.HasValue && seq!=_previous.Value) _changed=now;
        _previous=seq;
        return _changed.HasValue && now-_changed.Value<=1500;
    }
}
