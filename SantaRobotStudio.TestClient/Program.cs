
using SantaRobotStudio.Epson;

if (args.Contains("--actual-pose"))
{
    await using var device = new EpsonClient();
    device.LogReceived += Console.WriteLine;
    // Connection from the environment, never from source code (defaults: Epson factory address, no password).
    var robotIp = Environment.GetEnvironmentVariable("SANTA_ROBOT_IP") ?? "192.168.0.1";
    var robotPort = int.TryParse(Environment.GetEnvironmentVariable("SANTA_ROBOT_PORT"), System.Globalization.NumberStyles.Integer,
        System.Globalization.CultureInfo.InvariantCulture, out var p) ? p : 5000;
    await device.ConnectAsync(robotIp, robotPort, Environment.GetEnvironmentVariable("SANTA_ROBOT_PASSWORD") ?? "");
    var state = await device.GetStatusAsync();
    if (!state.Ready || state.Running || state.Error || state.EStop || state.Safeguard || state.SeriousError || state.Paused || state.Warning)
        throw new InvalidOperationException("Controller not in expected idle state.");
    if (await device.GetCurrentRobotAsync() != 1) throw new InvalidOperationException("Unexpected robot.");
    Console.WriteLine(await device.ReadActualPoseAsync());
    Console.WriteLine("Final status: " + (await device.GetStatusAsync()).ErrorCode);
    return;
}

if (args.Contains("--soak"))
{
    int idx = Array.IndexOf(args, "--soak");
    int cycles = idx + 1 < args.Length && int.TryParse(args[idx + 1], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : 200;
    Environment.Exit(await SoakTest.RunAsync(cycles) ? 0 : 1);
}

if (args.Contains("--self-test"))
{
    await SelfTest.RunAsync();
    return;
}

Console.WriteLine("SANTA ROBOT STUDIO V1.0");
Console.WriteLine("EPSON C8 - Continuous Monitoring");

await using var robot = new EpsonClient();

robot.LogReceived += Console.WriteLine;

Console.Write("Robot IP: ");
string ip = Console.ReadLine() ?? "192.168.0.1";

Console.Write("Port: ");
int port = int.Parse(Console.ReadLine() ?? "5000", System.Globalization.CultureInfo.InvariantCulture);

Console.Write("Password: ");

var password = new System.Text.StringBuilder();

while (true)
{
    var key = Console.ReadKey(true);

    if (key.Key == ConsoleKey.Enter)
        break;

    if (key.Key == ConsoleKey.Backspace)
    {
        if (password.Length > 0)
            password.Length--;
    }
    else if (!char.IsControl(key.KeyChar))
    {
        password.Append(key.KeyChar);
    }
}

Console.WriteLine();

using var cts = new CancellationTokenSource();

Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

try
{
    await robot.ConnectAsync(ip, port, password.ToString());

    password.Clear();

    int robotNumber = await robot.GetCurrentRobotAsync();

    Console.WriteLine($"Robot No: {robotNumber}");
    Console.WriteLine("Press CTRL+C to stop monitoring.");


    Console.WriteLine();
    Console.WriteLine("=== SPEL+ VARIABLE TEST ===");

    try
    {
        string testValue =
            await robot.GetVariableAsync("g_StudioTest");

        Console.WriteLine($"Test Value: {testValue}");

        string pose =
            await robot.GetVariableAsync("g_StudioPose$");

        var p = EpsonPose.Parse(pose);
        Console.WriteLine("Stored snapshot (freshness unknown)");
        Console.WriteLine(FormattableString.Invariant(
            $"XYZ: {p.X:F3}, {p.Y:F3}, {p.Z:F3} mm"));
        Console.WriteLine(FormattableString.Invariant(
            $"UVW: {p.U:F3}, {p.V:F3}, {p.W:F3} deg"));
        Console.WriteLine(FormattableString.Invariant(
            $"J1-J6: {p.J1:F3}, {p.J2:F3}, {p.J3:F3}, {p.J4:F3}, {p.J5:F3}, {p.J6:F3} deg"));
    }
    catch (Exception ex) when (ex is EpsonException or FormatException or OverflowException)
    {
        Console.WriteLine(
            $"Pose unavailable: {ex.Message}");
    }

    Console.WriteLine();


    while (!cts.IsCancellationRequested)
    {
        EpsonStatus status = await robot.GetStatusAsync();

        Console.WriteLine(
            $"[{DateTime.Now:HH:mm:ss.fff}] " +
            $"Ready={status.Ready} | " +
            $"Auto={status.Auto} | " +
            $"Running={status.Running} | " +
            $"Error={status.Error} | " +
            $"Code={status.ErrorCode:D4}");

        await Task.Delay(500, cts.Token);
    }
}
catch (OperationCanceledException)
{
    Console.WriteLine("Monitoring stopped.");
}
catch (Exception ex)
{
    Console.WriteLine($"[ERROR] {ex.Message}");
}
finally
{
    await robot.DisconnectAsync();

    Console.WriteLine("Disconnected.");
}
