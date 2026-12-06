using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace SantaRobotStudio.Core;

public enum HandGesture { None, Unknown, OpenPalm, Fist, Point, ThumbsUp, Pinch }

public readonly record struct Vec2(double X, double Y);

/// <summary>One message from HandTracker/hand_tracker.py (protocol v1).</summary>
public sealed record GestureFrame(
    long Sequence,
    double Fps,
    bool HandPresent,
    HandGesture Gesture,
    HandGesture RawGesture,
    string Handedness,
    double Score,
    Vec2 Palm,
    Vec2 IndexTip,
    Vec2 PointDirection,
    double HandSize,
    IReadOnlyList<Vec2> Landmarks,
    DateTime ReceivedUtc)
{
    /// <summary>Open palm visible: the future "motion allowed" condition. Anything else means stop.</summary>
    public bool DeadmanHeld => HandPresent && Gesture == HandGesture.OpenPalm;

    public static GestureFrame Parse(byte[] json, DateTime receivedUtc)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || root.GetProperty("v").GetInt32() != 1)
            throw new FormatException("Unsupported gesture protocol version.");

        bool hand = root.GetProperty("hand").GetBoolean();
        var landmarks = new List<Vec2>();
        if (hand && root.TryGetProperty("landmarks", out var lmArray) && lmArray.ValueKind == JsonValueKind.Array)
        {
            foreach (var p in lmArray.EnumerateArray()) landmarks.Add(ReadVec(p));
            if (landmarks.Count != 21) throw new FormatException("Expected 21 hand landmarks.");
        }

        return new GestureFrame(
            Sequence: root.TryGetProperty("seq", out var seq) ? seq.GetInt64() : 0,
            Fps: Number(root, "fps"),
            HandPresent: hand,
            Gesture: hand ? ParseGesture(Text(root, "gesture")) : HandGesture.None,
            RawGesture: hand ? ParseGesture(Text(root, "raw")) : HandGesture.None,
            Handedness: Text(root, "handedness") ?? "",
            Score: Number(root, "score"),
            Palm: Vec(root, "palm"),
            IndexTip: Vec(root, "index_tip"),
            PointDirection: Vec(root, "point_dir"),
            HandSize: Number(root, "size"),
            Landmarks: landmarks,
            ReceivedUtc: receivedUtc);
    }

    public static HandGesture ParseGesture(string? name) => name switch
    {
        "OPEN_PALM" => HandGesture.OpenPalm,
        "FIST" => HandGesture.Fist,
        "POINT" => HandGesture.Point,
        "THUMBS_UP" => HandGesture.ThumbsUp,
        "PINCH" => HandGesture.Pinch,
        "NONE" or null => HandGesture.None,
        _ => HandGesture.Unknown
    };

    private static string? Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;

    private static double Number(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var e) || e.ValueKind != JsonValueKind.Number) return 0;
        double v = e.GetDouble();
        return double.IsFinite(v) ? v : throw new FormatException($"Invalid {name}.");
    }

    private static Vec2 Vec(JsonElement root, string name) =>
        root.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.Array ? ReadVec(e) : default;

    private static Vec2 ReadVec(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Array || e.GetArrayLength() < 2) throw new FormatException("Expected [x, y].");
        double x = e[0].GetDouble(), y = e[1].GetDouble();
        if (!double.IsFinite(x) || !double.IsFinite(y) || Math.Abs(x) > 10 || Math.Abs(y) > 10)
            throw new FormatException("Invalid coordinate.");
        return new Vec2(x, y);
    }

    public override string ToString() => HandPresent
        ? string.Create(CultureInfo.InvariantCulture, $"#{Sequence} {Gesture} palm ({Palm.X:F3}, {Palm.Y:F3})")
        : $"#{Sequence} no hand";
}

/// <summary>
/// Receives gesture frames on 127.0.0.1 only. Frames from other addresses or that do not
/// parse are counted as rejected and ignored. Events are raised on a background thread.
/// </summary>
public sealed class GestureReceiver : IDisposable
{
    public const int DefaultPort = 50555;

    /// <summary>A frame older than this means the tracker has stopped: treat as "no hand".</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromMilliseconds(300);

    private readonly int _requestedPort;
    private UdpClient? _udp;
    private CancellationTokenSource? _cts;
    private GestureFrame? _latest;
    private long _received;
    private long _rejected;

    public GestureReceiver(int port = DefaultPort)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(port);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, 65535);
        _requestedPort = port;
    }

    public event Action<GestureFrame>? FrameReceived;

    public bool IsRunning => _udp != null;
    public int BoundPort { get; private set; }
    public GestureFrame? Latest => Volatile.Read(ref _latest);
    public long Received => Interlocked.Read(ref _received);
    public long Rejected => Interlocked.Read(ref _rejected);

    /// <summary>Throws SocketException if the port is already in use.</summary>
    public void Start()
    {
        if (_udp != null) return;
        _udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, _requestedPort));
        _cts = new CancellationTokenSource();
        BoundPort = ((IPEndPoint)_udp.Client.LocalEndPoint!).Port;
        var udp = _udp;
        var token = _cts.Token;
        _ = Task.Run(() => ReceiveLoopAsync(udp, token));
    }

    public void Stop()
    {
        var cts = _cts;
        var udp = _udp;
        _cts = null;
        _udp = null;
        Volatile.Write(ref _latest, null);
        try { cts?.Cancel(); } catch (ObjectDisposedException) { }
        udp?.Dispose();
        cts?.Dispose();
    }

    public void Dispose()
    {
        Stop();
        _udp?.Dispose();
        _cts?.Dispose();
        GC.SuppressFinalize(this);
    }

    public static bool IsFresh(GestureFrame? frame, DateTime nowUtc) =>
        frame != null && nowUtc - frame.ReceivedUtc <= StaleAfter;

    private async Task ReceiveLoopAsync(UdpClient udp, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            UdpReceiveResult result;
            try
            {
                result = await udp.ReceiveAsync(ct);
            }
            catch (OperationCanceledException) { return; }
            catch (ObjectDisposedException) { return; }
            catch (SocketException) when (!ct.IsCancellationRequested) { continue; } // e.g. ICMP port unreachable
            catch (SocketException) { return; }

            if (!IPAddress.IsLoopback(result.RemoteEndPoint.Address) || result.Buffer.Length > 16384)
            {
                Interlocked.Increment(ref _rejected);
                continue;
            }

            GestureFrame frame;
            try
            {
                frame = GestureFrame.Parse(result.Buffer, DateTime.UtcNow);
            }
            catch (Exception ex) when (ex is JsonException or FormatException or KeyNotFoundException or InvalidOperationException)
            {
                Interlocked.Increment(ref _rejected);
                continue;
            }

            Volatile.Write(ref _latest, frame);
            Interlocked.Increment(ref _received);
            try { FrameReceived?.Invoke(frame); } catch { }
        }
    }
}
