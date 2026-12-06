using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using SantaRobotStudio.Epson;

/// <summary>
/// Resource-leak soak test (QA-01 runtime stability). Repeats connect → poll → disconnect
/// against the simulated controller, plus connection-loss cycles, and checks that managed
/// memory and OS handles stay flat. Run: dotnet run --project SantaRobotStudio.TestClient -- --soak [cycles]
/// </summary>
internal static class SoakTest
{
    public static async Task<bool> RunAsync(int cycles)
    {
        var process = Process.GetCurrentProcess();
        // Warm-up: JIT, thread pool and socket stack allocate once on first use.
        await CycleAsync(polls: 5, dropConnection: false);
        await CycleAsync(polls: 1, dropConnection: true);
        (long mem, int handles) baseline = Measure(process);
        Console.WriteLine(Inv($"Baseline: managed {baseline.mem / 1024} KB, handles {baseline.handles}"));

        var sw = Stopwatch.StartNew();
        for (int i = 1; i <= cycles; i++)
        {
            // Every 5th cycle the controller drops the connection mid-session.
            await CycleAsync(polls: 10, dropConnection: i % 5 == 0);
            if (i % Math.Max(1, cycles / 5) == 0)
            {
                var m = Measure(process);
                Console.WriteLine(Inv($"Cycle {i,4}: managed {m.mem / 1024} KB, handles {m.handles}"));
            }
        }

        var end = Measure(process);
        long memGrowthKb = (end.mem - baseline.mem) / 1024;
        int handleGrowth = end.handles - baseline.handles;
        Console.WriteLine(Inv($"{cycles} cycles in {sw.Elapsed.TotalSeconds:F1} s. Growth: managed {memGrowthKb} KB, handles {handleGrowth}"));

        // Thresholds allow for allocator and thread-pool noise; a per-cycle leak
        // (a socket, a CancellationTokenSource, a subscribed event) grows linearly and exceeds them.
        bool ok = memGrowthKb < 512 && handleGrowth < 50;
        Console.WriteLine(ok ? "SOAK PASSED: memory and handles flat" : "SOAK FAILED: possible resource leak");
        return ok;
    }

    private static async Task CycleAsync(int polls, bool dropConnection)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var server = dropConnection
                ? Task.Run(() => DroppingControllerAsync(listener))
                : Task.Run(() => SelfTest.FakeControllerAsync(listener));
            await using (var robot = new EpsonClient { TimeoutMs = 3000 })
            {
                robot.LogReceived += _ => { };
                await robot.ConnectAsync("127.0.0.1", port, "");
                if (dropConnection)
                {
                    // Controller vanishes (cable pulled / power lost): the request must fail
                    // with IOException and the client must report itself disconnected.
                    try { await robot.GetStatusAsync(); throw new InvalidOperationException("Expected connection loss"); }
                    catch (IOException) { }
                    if (robot.IsConnected) throw new InvalidOperationException("Client still reports connected after loss");
                }
                else
                {
                    for (int i = 0; i < polls; i++)
                    {
                        await robot.GetStatusAsync();
                        await robot.ReadMotorStateAsync();
                        await robot.ReadActualPoseAsync();
                    }
                }
            }
            await server.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally { listener.Stop(); }
    }

    /// <summary>Accepts the login, then closes the socket on the next request without replying.</summary>
    private static async Task DroppingControllerAsync(TcpListener listener)
    {
        using var socket = await listener.AcceptTcpClientAsync();
        var stream = socket.GetStream();
        using var reader = new StreamReader(stream, System.Text.Encoding.ASCII);
        using var writer = new StreamWriter(stream, System.Text.Encoding.ASCII) { AutoFlush = true, NewLine = "\r\n" };
        await reader.ReadLineAsync();          // $Login
        await writer.WriteLineAsync("#Login,0");
        await reader.ReadLineAsync();          // next request
        socket.Client.LingerState = new LingerOption(true, 0); // abortive close (RST), like a pulled cable on reconnect
    }

    private static (long mem, int handles) Measure(Process process)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        process.Refresh();
        return (GC.GetTotalMemory(forceFullCollection: true), process.HandleCount);
    }

    private static string Inv(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);
}
