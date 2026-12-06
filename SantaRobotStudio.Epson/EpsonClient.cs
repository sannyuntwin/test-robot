using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net.Sockets;
using System.Text;
using SantaRobotStudio.Core;

namespace SantaRobotStudio.Epson;

/// <summary>
/// EPSON RC+ Remote Ethernet client.
///
/// A background reader matches each reply (#Cmd,... / !Cmd,...) to the request
/// that is waiting for it. Normal commands are serialized, but "out-of-band"
/// commands ($Abort, $Stop, $Pause, $Continue) bypass that queue so STOP can be
/// sent while a long motion $Execute is still waiting for its reply.
///
/// This is NOT a safety function. A hardware emergency stop and a validated
/// risk assessment are always required.
/// </summary>
public sealed class EpsonClient : IAsyncDisposable
{
    public const double MaxJointStepDeg = 10;
    public const double MaxLinearStepMm = 50;
    public const double MaxOrientationStepDeg = 10;
    public const double MaxAbsoluteMm = 2000;

    private static readonly SearchValues<char> LineBreaks = SearchValues.Create("\r\n");
    private static readonly SearchValues<char> VariableNameForbidden = SearchValues.Create("\r\n,\"");

    private readonly object _gate = new();
    private readonly Dictionary<string, Queue<TaskCompletionSource<string>>> _pending =
        new(StringComparer.OrdinalIgnoreCase);
    // Never disposed on purpose: a STOP or late reply may still be waiting on them while the
    // client is disposed, and SemaphoreSlim only holds unmanaged resources once
    // AvailableWaitHandle is used (it is not).
    [SuppressMessage("Usage", "CA2213:Disposable fields should be disposed", Justification = "See comment above.")]
    private readonly SemaphoreSlim _commandLock = new(1, 1);
    [SuppressMessage("Usage", "CA2213:Disposable fields should be disposed", Justification = "See comment above.")]
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    private TcpClient? _client;
    private StreamReader? _reader;
    private StreamWriter? _writer;
    private CancellationTokenSource? _readCts;
    private volatile bool _connected;

    public bool IsConnected => _connected;

    /// <summary>Timeout for ordinary request/response commands.</summary>
    public int TimeoutMs { get; set; } = 5000;

    /// <summary>Timeout for a single motion command (Go/Move/JTran/Home).</summary>
    public int MotionTimeoutMs { get; set; } = 120_000;

    public event Action<string>? LogReceived;

    private void Log(string line) => LogReceived?.Invoke(line);

    // ------------------------------------------------------------------
    // Connection
    // ------------------------------------------------------------------

    public async Task ConnectAsync(string ip, int port, string password)
    {
        if (password.AsSpan().IndexOfAny(LineBreaks) >= 0)
            throw new ArgumentException("Invalid password characters.");

        await DisconnectAsync();

        try
        {
            var client = new TcpClient { NoDelay = true };
            lock (_gate) _client = client;

            using (var cts = new CancellationTokenSource(TimeoutMs))
                await client.ConnectAsync(ip, port, cts.Token);

            var stream = client.GetStream();
            var reader = new StreamReader(stream, Encoding.ASCII);
            var writer = new StreamWriter(stream, Encoding.ASCII) { AutoFlush = true, NewLine = "\r\n" };
            var readCts = new CancellationTokenSource();

            lock (_gate)
            {
                _reader = reader;
                _writer = writer;
                _readCts = readCts;
            }

            // The read loop ends by cancellation in CloseTransport before the reader is disposed.
#pragma warning disable CA2025
            _ = Task.Run(() => ReadLoopAsync(reader, readCts.Token));
#pragma warning restore CA2025

            string response = await SendAsync(
                string.IsNullOrEmpty(password) ? "$Login" : $"$Login,{password}");

            if (response != "#Login,0")
                throw new IOException("Login failed.");

            _connected = true;
            Log("[OK] Connected");
        }
        catch
        {
            CloseTransport(null);
            throw;
        }
    }

    public async Task DisconnectAsync()
    {
        try
        {
            if (_connected)
                await SendAsync("$Logout", 2000, outOfBand: true);
        }
        catch
        {
            // Always release the connection.
        }
        finally
        {
            CloseTransport(null);
        }
    }

    public async ValueTask DisposeAsync() => await DisconnectAsync();

    // ------------------------------------------------------------------
    // Transport
    // ------------------------------------------------------------------

    private async Task ReadLoopAsync(StreamReader reader, CancellationToken ct)
    {
        Exception reason = new IOException("Connection closed by controller.");
        try
        {
            while (true)
            {
                string line = await reader.ReadLineAsync(ct)
                    ?? throw new IOException("Connection closed by controller.");

                const string executePrefix = "#Execute,\"";
                if (line.StartsWith(executePrefix, StringComparison.Ordinal))
                {
                    int extra = 0;
                    while (line.Length <= executePrefix.Length || !line.EndsWith('"'))
                    {
                        if (++extra > 16 || line.Length > 8192)
                            throw new IOException("Oversized Execute response.");
                        line += "\n" + (await reader.ReadLineAsync(ct)
                            ?? throw new IOException("Incomplete Execute response."));
                    }
                }

                Dispatch(line);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            reason = ex;
        }

        if (ct.IsCancellationRequested) return;
        CloseTransport(reason as IOException ?? new IOException("Controller connection failed: " + reason.Message, reason));
    }

    private void Dispatch(string line)
    {
        string name = line.Length > 1 && (line[0] == '#' || line[0] == '!')
            ? line[1..].Split(',')[0]
            : "";

        TaskCompletionSource<string>? waiter = null;
        lock (_gate)
        {
            if (_pending.TryGetValue(name, out var queue) && queue.Count > 0)
            {
                waiter = queue.Dequeue();
                if (queue.Count == 0) _pending.Remove(name);
            }
        }

        if (waiter is null)
        {
            Log($"RX (unsolicited): {line}");
            return;
        }

        waiter.TrySetResult(line);
    }

    /// <param name="outOfBand">
    /// Skip the command queue. Used for STOP/Abort/Pause/Continue so they can be
    /// sent while another command (typically a motion Execute) is pending.
    /// </param>
    private async Task<string> SendAsync(string command, int? timeoutMs = null, bool outOfBand = false)
    {
        if (!outOfBand) await _commandLock.WaitAsync();
        try
        {
            return await SendCoreAsync(command, timeoutMs ?? TimeoutMs);
        }
        finally
        {
            if (!outOfBand) _commandLock.Release();
        }
    }

    private async Task<string> SendCoreAsync(string command, int timeoutMs)
    {
        string name = command[1..].Split(',')[0];
        var waiter = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        StreamWriter writer;

        lock (_gate)
        {
            writer = _writer ?? throw new IOException("Not connected.");
            if (!_pending.TryGetValue(name, out var queue))
            {
                queue = new Queue<TaskCompletionSource<string>>();
                _pending[name] = queue;
            }
            queue.Enqueue(waiter);
        }

        Log(name == "Login" ? "TX: $Login,********" : $"TX: {command}");

        try
        {
            await _writeLock.WaitAsync();
            try
            {
                using var cts = new CancellationTokenSource(TimeoutMs);
                await writer.WriteLineAsync(command.AsMemory(), cts.Token);
            }
            finally
            {
                _writeLock.Release();
            }
        }
        catch (Exception ex)
        {
            var error = new IOException("Send failed: " + ex.Message, ex);
            CloseTransport(error);
            throw error;
        }

        string response;
        try
        {
            response = await waiter.Task.WaitAsync(TimeSpan.FromMilliseconds(timeoutMs));
        }
        catch (TimeoutException)
        {
            if (name == "Execute") await TryWriteRawAsync("$Abort");
            var error = new IOException(
                $"No reply to {name} within {timeoutMs} ms; connection closed. Verify robot state locally.");
            CloseTransport(error);
            throw error;
        }

        Log($"RX: {response}");

        if (response.StartsWith($"!{name},", StringComparison.OrdinalIgnoreCase))
        {
            int.TryParse(response.Split(',').ElementAtOrDefault(1),
                NumberStyles.Integer, CultureInfo.InvariantCulture, out int code);
            throw new EpsonException(name, code);
        }

        if (!response.StartsWith($"#{name},", StringComparison.OrdinalIgnoreCase) &&
            !response.Equals($"#{name}", StringComparison.OrdinalIgnoreCase))
        {
            var error = new IOException($"Unexpected response: {response}");
            CloseTransport(error);
            throw error;
        }

        return response;
    }

    /// <summary>Fire-and-forget write used only when a reply can no longer be awaited.</summary>
    private async Task TryWriteRawAsync(string command)
    {
        StreamWriter? writer;
        lock (_gate) writer = _writer;
        if (writer is null) return;

        try
        {
            if (!await _writeLock.WaitAsync(1000)) return;
            try
            {
                using var cts = new CancellationTokenSource(1000);
                await writer.WriteLineAsync(command.AsMemory(), cts.Token);
                Log($"TX: {command} (best effort)");
            }
            finally
            {
                _writeLock.Release();
            }
        }
        catch
        {
            // Best effort only.
        }
    }

    private void CloseTransport(IOException? reason)
    {
        List<TaskCompletionSource<string>> waiters;
        TcpClient? client;
        StreamReader? reader;
        StreamWriter? writer;
        CancellationTokenSource? readCts;
        bool wasConnected;

        lock (_gate)
        {
            wasConnected = _connected;
            _connected = false;
            client = _client;
            reader = _reader;
            writer = _writer;
            readCts = _readCts;
            _client = null;
            _reader = null;
            _writer = null;
            _readCts = null;
            waiters = _pending.Values.SelectMany(q => q).ToList();
            _pending.Clear();
        }

        try { readCts?.Cancel(); } catch { }
        readCts?.Dispose();

        var error = reason ?? new IOException("Connection closed.");
        foreach (var waiter in waiters) waiter.TrySetException(error);

        try { client?.Dispose(); } catch { }
        try { writer?.Dispose(); } catch { }
        try { reader?.Dispose(); } catch { }

        if (reason != null && wasConnected) Log("[ERR] " + reason.Message);
    }

    // ------------------------------------------------------------------
    // Read-only commands
    // ------------------------------------------------------------------

    public async Task<EpsonStatus> GetStatusAsync() =>
        EpsonStatus.Parse(await SendAsync("$GetStatus"));

    public async Task<int> GetCurrentRobotAsync()
    {
        string response = await SendAsync("$GetCurRobot");
        return int.Parse(response.Split(',')[1], NumberStyles.Integer, CultureInfo.InvariantCulture);
    }

    public async Task<string> GetVariableAsync(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.AsSpan().IndexOfAny(VariableNameForbidden) >= 0)
            throw new ArgumentException("Invalid variable name.");

        string response = await SendAsync($"$GetVariable,{name}");
        return response["#GetVariable,".Length..];
    }

    public async Task<bool> ReadMotorStateAsync()
    {
        // Explicit robot number and numeric expression; bare #Execute,0 is
        // a command acknowledgement, never proof that the motor is off.
        var reply = await ExecuteAsync("Print 0 + Motor(1)");
        return ParseMotorReadback(reply);
    }

    public static bool ParseMotorReadback(string reply)
    {
        const string prefix = "#Execute,\"";
        if (!reply.StartsWith(prefix, StringComparison.Ordinal) || !reply.EndsWith('"'))
            throw new FormatException($"Motor state unavailable: controller returned no quoted value (reply: {Shorten(reply)}).");
        return reply[prefix.Length..^1].Trim() switch
        {
            "1" => true,
            "0" => false,
            _ => throw new FormatException($"Unknown motor state value (reply: {Shorten(reply)}).")
        };
    }

    private static string Shorten(string reply)
    {
        var flat = reply.Replace("\r", "\\r", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal);
        return flat.Length <= 60 ? flat : flat[..60] + "…";
    }

    /// <summary>Robot model name reported by the controller (SPEL RobotModel$).</summary>
    public async Task<string> ReadRobotModelAsync()
    {
        var reply = await ExecuteAsync("Print RobotModel$");
        const string prefix = "#Execute,\"";
        if (!reply.StartsWith(prefix, StringComparison.Ordinal) || !reply.EndsWith('"'))
            throw new FormatException("Unexpected robot model response.");
        var model = reply[prefix.Length..^1].Trim();
        if (model.Length == 0) throw new FormatException("Empty robot model.");
        return model;
    }

    // Diagnostic only: JRange returns configured pulse limits, not degrees
    // or safety-board limits. Never write controller range settings here.
    public async Task<(long Minimum, long Maximum)[]> ReadConfiguredJointRangesAsync()
    {
        if (await GetCurrentRobotAsync() != 1)
            throw new InvalidOperationException("Robot 1 is not selected.");
        var ranges = new (long Minimum, long Maximum)[6];
        for (int joint = 1; joint <= 6; joint++)
        {
            var reply = await ExecuteAsync(Inv($"Print JRange({joint},1), JRange({joint},2)"));
            ranges[joint - 1] = ParseJointRange(reply);
        }
        return ranges;
    }

    public static (long Minimum, long Maximum) ParseJointRange(string reply)
    {
        const string prefix = "#Execute,\"";
        if (!reply.StartsWith(prefix, StringComparison.Ordinal) || !reply.EndsWith('"'))
            throw new FormatException("No configured range value returned.");
        var tokens = reply[prefix.Length..^1].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length != 2 ||
            !long.TryParse(tokens[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out long min) ||
            !long.TryParse(tokens[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out long max) || min >= max)
            throw new FormatException("Invalid configured pulse range.");
        return (min,max);
    }

    public async Task<EpsonPose> ReadActualPoseAsync()
    {
        // Fixed read-only expressions; no arbitrary execution interface.
        var cart = await ExecuteAsync("Print CX(Here), CY(Here), CZ(Here), CU(Here), CV(Here), CW(Here)");
        var joint = await ExecuteAsync("Print Agl(1), Agl(2), Agl(3), Agl(4), Agl(5), Agl(6)");

        static string ParseSix(string response)
        {
            const string prefix = "#Execute,\"";
            if (!response.StartsWith(prefix, StringComparison.Ordinal) || !response.EndsWith('"'))
                throw new FormatException("Invalid position response.");
            var parts = response[prefix.Length..^1].Split((char[]?)null,
                StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 6) throw new FormatException("Expected six position values.");
            return string.Join(",", parts);
        }

        return EpsonPose.Parse(ParseSix(cart) + "," + ParseSix(joint));
    }

    public async Task<bool> ReadIoAsync(int bit, bool memory = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bit);
        string cmd = memory ? "GetMemIO" : "GetIO";
        string response = await SendAsync(FormattableString.Invariant($"${cmd},{bit}"));
        return response.Split(',')[1] switch
        {
            "0" => false,
            "1" => true,
            _ => throw new FormatException("Invalid I/O response")
        };
    }

    // ------------------------------------------------------------------
    // Interlocks
    // ------------------------------------------------------------------

    /// <summary>
    /// Throws <see cref="InvalidOperationException"/> (nothing was sent that moves
    /// the robot) when the controller is not in a state that accepts remote motion.
    /// </summary>
    public async Task<EpsonStatus> RequireMotionReadyAsync(bool requireMotor = true)
    {
        var s = await GetStatusAsync();
        if (s.EStop) throw new InvalidOperationException("Emergency stop is active.");
        if (s.Safeguard) throw new InvalidOperationException("Safeguard (safety door) is open.");
        if (s.SeriousError || s.Error)
            throw new InvalidOperationException($"Controller error {s.ErrorCode:D4} — reset the alarm first.");
        if (s.Teach || s.Test) throw new InvalidOperationException("Controller is in TEACH/TEST mode; switch to AUTO.");
        if (!s.Auto) throw new InvalidOperationException("Controller is not in AUTO (remote) mode.");
        if (s.Running || s.Paused) throw new InvalidOperationException("A controller task is running or paused.");
        if (!s.Ready) throw new InvalidOperationException("Controller is not ready.");
        if (await GetCurrentRobotAsync() != 1) throw new InvalidOperationException("Robot 1 is not selected.");
        if (requireMotor && !await ReadMotorStateAsync()) throw new InvalidOperationException("Motors are OFF.");
        return s;
    }

    private async Task PrepareMotionAsync(MotionSettings settings)
    {
        settings.Validate();
        await RequireMotionReadyAsync(requireMotor: true);
        // Re-applied every time: Motor On / Reset restore controller defaults.
        await ExecuteAsync(settings.HighPower ? "Power High" : "Power Low");
        await ExecuteAsync(Inv($"Speed {settings.SpeedPercent}"));
        await ExecuteAsync(Inv($"Accel {settings.AccelPercent}, {settings.AccelPercent}"));
        await ExecuteAsync(Inv($"SpeedS {settings.LinearSpeedMmPerSec}"));
        await ExecuteAsync(Inv($"AccelS {settings.LinearAccelMmPerSec2}, {settings.LinearAccelMmPerSec2}"));
    }

    // ------------------------------------------------------------------
    // Motor / alarm
    // ------------------------------------------------------------------

    public async Task SetMotorAsync(bool on)
    {
        // Motor OFF is always allowed; Motor ON needs a ready controller.
        if (on) await RequireMotionReadyAsync(requireMotor: false);

        var reply = await SendAsync(on ? "$SetMotorsOn,1" : "$SetMotorsOff,1");
        if (reply != (on ? "#SetMotorsOn,0" : "#SetMotorsOff,0"))
            throw new RobotFaultException("Motor command acknowledgement not recognized. Verify locally.");

        // The motor command itself is never repeated. Only the read-only state query is
        // repeated, because right after $SetMotorsOn/Off the controller may answer it
        // without a value while the servos are switching. A reply without a value is
        // never treated as a motor state.
        FormatException? lastUnreadable = null;
        for (int attempt = 0; attempt < 15; attempt++)
        {
            await Task.Delay(200);
            try
            {
                if (await ReadMotorStateAsync() == on) return;
                lastUnreadable = null;
            }
            catch (FormatException ex)
            {
                lastUnreadable = ex;
            }
        }
        if (lastUnreadable != null)
            throw new RobotFaultException("Motor command accepted, but motor state is UNKNOWN. Verify locally; do not retry automatically. " + lastUnreadable.Message);
        throw new RobotFaultException("Motor command accepted, but requested motor state not confirmed. Verify locally; do not retry automatically.");
    }

    public async Task ResetAsync() => await SendAsync("$Reset");

    // ------------------------------------------------------------------
    // Motion
    // ------------------------------------------------------------------

    /// <summary>Moves to the controller's HomeSet position (HomeSet must be defined).</summary>
    public async Task HomeAsync(MotionSettings settings, CancellationToken ct = default)
    {
        await PrepareMotionAsync(settings);
        await ExecuteMotionAsync("Home", ct);
    }

    /// <summary>Relative single-joint step. Target is checked against the model's joint limits first.</summary>
    public async Task<EpsonPose> JogJointAsync(int joint, double degrees, C8Profile profile,
        MotionSettings settings, CancellationToken ct = default)
    {
        if (joint is < 1 or > 6)
            throw new ArgumentOutOfRangeException(nameof(joint), "Joint must be 1–6.");
        if (!double.IsFinite(degrees) || degrees == 0 || Math.Abs(degrees) > MaxJointStepDeg)
            throw new ArgumentOutOfRangeException(nameof(degrees),
                $"Joint step must be nonzero and at most {MaxJointStepDeg}°.");

        await PrepareMotionAsync(settings);
        var target = (await ReadActualPoseAsync()).JointArray();
        target[joint - 1] += degrees;
        profile.Validate(target);

        await ExecuteMotionAsync(Inv($"JTran {joint}, {degrees:0.###}"), ct);
        return await ReadActualPoseAsync();
    }

    /// <summary>Relative linear step in the base (world) frame. Reachability is checked by the controller.</summary>
    public async Task<EpsonPose> JogCartesianAsync(char axis, double delta,
        MotionSettings settings, CancellationToken ct = default)
    {
        axis = char.ToUpperInvariant(axis);
        if (!"XYZUVW".Contains(axis, StringComparison.Ordinal))
            throw new ArgumentOutOfRangeException(nameof(axis), "Axis must be X, Y, Z, U, V or W.");
        bool linear = axis is 'X' or 'Y' or 'Z';
        double max = linear ? MaxLinearStepMm : MaxOrientationStepDeg;
        if (!double.IsFinite(delta) || delta == 0 || Math.Abs(delta) > max)
            throw new ArgumentOutOfRangeException(nameof(delta),
                $"{axis} step must be nonzero and at most {max} {(linear ? "mm" : "°")}.");

        await PrepareMotionAsync(settings);
        string sign = delta < 0 ? "-" : "+";
        await ExecuteMotionAsync(Inv($"Move Here {sign}{axis}({Math.Abs(delta):0.###})"), ct);
        return await ReadActualPoseAsync();
    }

    /// <summary>PTP joint move to absolute joint angles (no hand/elbow/wrist ambiguity).</summary>
    public async Task MoveToJointsAsync(IReadOnlyList<double> q, C8Profile profile,
        MotionSettings settings, CancellationToken ct = default)
    {
        profile.Validate(q);
        await PrepareMotionAsync(settings);
        await ExecuteMotionAsync(Inv(
            $"Go AglToPls({q[0]:0.###}, {q[1]:0.###}, {q[2]:0.###}, {q[3]:0.###}, {q[4]:0.###}, {q[5]:0.###})"), ct);
    }

    /// <summary>
    /// Straight-line move to an absolute X/Y at height Z in the base frame, keeping the current tool
    /// orientation and arm configuration: first vertically to Z, then horizontally to X/Y.
    /// The caller checks the target against its work area; the controller checks reach and XYLim.
    /// </summary>
    public async Task<EpsonPose> MoveLinearToXyzAsync(double x, double y, double z,
        MotionSettings settings, CancellationToken ct = default)
    {
        foreach (var v in new[] { x, y, z })
            if (!double.IsFinite(v) || Math.Abs(v) > MaxAbsoluteMm)
                throw new ArgumentOutOfRangeException(nameof(x), $"Target coordinates must be within ±{MaxAbsoluteMm} mm.");

        await PrepareMotionAsync(settings);
        var start = await ReadActualPoseAsync();
        if (Math.Abs(start.Z - z) > 0.05)
            await ExecuteMotionAsync(Inv($"Move Here :Z({z:0.###})"), ct);
        await ExecuteMotionAsync(Inv($"Move Here :X({x:0.###}) :Y({y:0.###}) :Z({z:0.###})"), ct);
        return await ReadActualPoseAsync();
    }

    // ------------------------------------------------------------------
    // Hold-to-jog: prepare once, then send short segments while the button is held
    // ------------------------------------------------------------------

    /// <summary>Checks the interlocks and applies the motion profile once for a hold-to-jog session.</summary>
    public Task PrepareJogAsync(MotionSettings settings) => PrepareMotionAsync(settings);

    /// <summary>
    /// One joint segment of a hold-to-jog session. Call <see cref="PrepareJogAsync"/> first;
    /// the caller tracks the target and checks joint limits before each segment.
    /// The controller status is still checked after every segment.
    /// </summary>
    public async Task JogJointSegmentAsync(int joint, double degrees, CancellationToken ct = default)
    {
        if (joint is < 1 or > 6)
            throw new ArgumentOutOfRangeException(nameof(joint), "Joint must be 1–6.");
        if (!double.IsFinite(degrees) || degrees == 0 || Math.Abs(degrees) > MaxJointStepDeg)
            throw new ArgumentOutOfRangeException(nameof(degrees),
                $"Joint step must be nonzero and at most {MaxJointStepDeg}°.");
        await ExecuteMotionAsync(Inv($"JTran {joint}, {degrees:0.###}"), ct);
    }

    /// <summary>One Cartesian segment of a hold-to-jog session. Call <see cref="PrepareJogAsync"/> first.</summary>
    public async Task JogCartesianSegmentAsync(char axis, double delta, CancellationToken ct = default)
    {
        axis = char.ToUpperInvariant(axis);
        if (!"XYZUVW".Contains(axis, StringComparison.Ordinal))
            throw new ArgumentOutOfRangeException(nameof(axis), "Axis must be X, Y, Z, U, V or W.");
        bool linear = axis is 'X' or 'Y' or 'Z';
        double max = linear ? MaxLinearStepMm : MaxOrientationStepDeg;
        if (!double.IsFinite(delta) || delta == 0 || Math.Abs(delta) > max)
            throw new ArgumentOutOfRangeException(nameof(delta),
                $"{axis} step must be nonzero and at most {max} {(linear ? "mm" : "°")}.");
        string sign = delta < 0 ? "-" : "+";
        await ExecuteMotionAsync(Inv($"Move Here {sign}{axis}({Math.Abs(delta):0.###})"), ct);
    }

    // ------------------------------------------------------------------
    // Controller programs (main functions) and stopping
    // ------------------------------------------------------------------

    public async Task StartProgramAsync(int mainFunction)
    {
        if (mainFunction is < 0 or > 63)
            throw new ArgumentOutOfRangeException(nameof(mainFunction), "Main function number must be 0–63.");
        await RequireMotionReadyAsync(requireMotor: false);
        await SendAsync(Inv($"$Start,{mainFunction}"));
    }

    public async Task PauseProgramAsync() => await SendAsync("$Pause", outOfBand: true);

    public async Task ContinueProgramAsync() => await SendAsync("$Continue", outOfBand: true);

    public async Task StopProgramAsync() => await SendAsync("$Stop", outOfBand: true);

    /// <summary>
    /// Sends $Abort (cancels a motion started by Execute) and $Stop (stops all
    /// tasks) without waiting for other commands. Error replies such as
    /// "nothing to abort" are ignored; transport failures are reported.
    /// </summary>
    public async Task StopAllAsync()
    {
        IOException? failure = null;
        foreach (var command in new[] { "$Abort", "$Stop" })
        {
            try { await SendAsync(command, outOfBand: true); }
            catch (EpsonException) { }
            catch (IOException ex) { failure ??= ex; }
        }
        if (failure != null) throw failure;
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    private Task<string> ExecuteAsync(string spel) => SendAsync($"$Execute,\"{spel}\"");

    private async Task ExecuteMotionAsync(string spel, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using (ct.Register(() => _ = AbortQuietAsync()))
        {
            try
            {
                await SendAsync($"$Execute,\"{spel}\"", MotionTimeoutMs);
            }
            catch (EpsonException) when (ct.IsCancellationRequested)
            {
                throw new OperationCanceledException("Motion aborted.", ct);
            }
            catch (EpsonException ex)
            {
                // Remote code 99 is generic; ask the controller for the SPEL error behind it.
                throw new RobotFaultException(
                    $"Controller rejected \"{spel}\" (remote code {ex.ErrorCode}){await DescribeLastErrorAsync()}.");
            }
        }
        ct.ThrowIfCancellationRequested();

        var s = await GetStatusAsync();
        if (s.EStop || s.Safeguard || s.Error || s.SeriousError)
            throw new RobotFaultException($"Controller fault after motion (code {s.ErrorCode:D4}).");
    }

    /// <summary>Best effort: " — controller error N: message", or empty when unavailable.</summary>
    private async Task<string> DescribeLastErrorAsync()
    {
        try
        {
            var code = QuotedValue(await ExecuteAsync("Print SysErr"));
            if (code == null || !int.TryParse(code, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) || number == 0)
                return "";
            var message = QuotedValue(await ExecuteAsync(Inv($"Print ErrMsg$({number})")));
            return string.IsNullOrEmpty(message)
                ? $" — controller error {number}"
                : $" — controller error {number}: {message}";
        }
        catch (Exception ex) when (ex is EpsonException or FormatException or IOException)
        {
            return "";
        }
    }

    private static string? QuotedValue(string reply)
    {
        const string prefix = "#Execute,\"";
        return reply.Length > prefix.Length && reply.StartsWith(prefix, StringComparison.Ordinal) && reply.EndsWith('"')
            ? reply[prefix.Length..^1].Trim()
            : null;
    }

    private async Task AbortQuietAsync()
    {
        try { await SendAsync("$Abort", outOfBand: true); }
        catch { }
    }

    private static string Inv(FormattableString value) => FormattableString.Invariant(value);
}
