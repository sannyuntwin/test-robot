using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using SantaRobotStudio.Epson;
using SantaRobotStudio.Core;

internal static class SelfTest
{
    public static async Task RunAsync()
    {
        int count=0;
        void Check(bool condition,string name)
        {
            if(!condition) throw new Exception("FAIL: "+name);
            Console.WriteLine("PASS: "+name); count++;
        }
        var p=EpsonPose.Parse("1,2,3,4,5,6,7,8,9,10,11,12");
        Check(p.X==1 && p.J6==12,"Pose parser");
        try { EpsonPose.Parse("1,2"); throw new Exception("Expected format error"); }
        catch(FormatException){Check(true,"Reject incomplete pose");}
        try { EpsonPose.Parse("NaN,2,3,4,5,6,7,8,9,10,11,12"); throw new Exception("Expected format error"); }
        catch(FormatException){Check(true,"Reject non-finite pose");}
        Check(EpsonStatus.Parse("#GetStatus,00000000001,0000").Ready,"Status decode");
        foreach(var profile in C8Profile.Models) profile.Validate(new double[6]);
        Check(true,"All profile zero positions");
        try { C8Profile.Models[0].Validate(new double[]{241,0,0,0,0,0}); throw new Exception("Expected range error"); }
        catch(ArgumentOutOfRangeException){Check(true,"Reject out-of-range point");}
        var live=EpsonLivePose.Parse("7,1,2,3,4,5,6,7,8,9,10,11,12");
        Check(live.Sequence==7 && live.Pose.J6==12,"Live telemetry parser");
        var freshness=new PoseFreshness();
        Check(!freshness.Observe(7,0),"Initial snapshot not fresh");
        Check(freshness.Observe(8,500),"Changing counter fresh");
        Check(!freshness.Observe(8,2100),"Stopped counter stale");
        freshness.Reset();
        Check(!freshness.Observe(8,2200),"Reconnect requires new counter");
        var seed=new double[]{0,20,20,0,10,0};
        var target=PreviewKinematics.Forward(seed,C8Profile.Models[0]);
        Check(PreviewKinematics.TryInverse(target,seed,C8Profile.Models[0],out _),"Generic IK exact seed");
        var home=PreviewKinematics.Forward(new double[6]);
        Check(Math.Abs(home.X-1030)<0.01 && Math.Abs(home.Y)<0.01 && Math.Abs(home.Z-1100)<0.01,"Standard FK upright zero pose");
        Check(EpsonClient.ParseMotorReadback("#Execute,\" 1\n\""),"Explicit motor ON readback");
        Check(!EpsonClient.ParseMotorReadback("#Execute,\" 0\n\""),"Explicit motor OFF readback");
        try { EpsonClient.ParseMotorReadback("#Execute,0"); throw new Exception("Expected missing readback rejection"); }
        catch(FormatException){Check(true,"Bare acknowledgement never treated as motor state");}
        Check(C8Profile.Match("C8-A901S")?.Name=="C8-A901","Model match C8-A901S");
        Check(C8Profile.Match("C8-A1401")?.Name=="C8-A1401","Model match C8-A1401");
        Check(C8Profile.Match("CX7-A901S")?.Name=="CX7-A901","Detected CX7L model");
        var cx7=C8Profile.Match("CX7-A901S")!;
        Check(cx7.Limits[0]==new JointRange(-180,180) && cx7.Limits[1]==new JointRange(-155,67) &&
              cx7.Limits[2]==new JointRange(-63,193) && cx7.Limits[3]==new JointRange(-270,270) &&
              cx7.Limits[4]==new JointRange(-135,135) && cx7.Limits[5]==new JointRange(-540,540),"CX7L catalog limits");
        Check(C8Profile.Match("CX7-A901UNKNOWN")==null && C8Profile.Match("")==null,"Unknown model has no profile");
        Check(C8Profile.Models[0].IsWithinLimits(new double[6]) && !C8Profile.Models[0].IsWithinLimits(new double[]{0,0,0,0,200,0}),"IsWithinLimits");
        try { new MotionSettings(0,10,false).Validate(); throw new Exception("Expected settings error"); }
        catch(ArgumentOutOfRangeException){Check(true,"Reject 0 % speed");}

        var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        try {
            int port=((IPEndPoint)listener.LocalEndpoint).Port;
            var server=Task.Run(()=>FakeControllerAsync(listener));
            await using var robot=new EpsonClient{TimeoutMs=3000};
            await robot.ConnectAsync("127.0.0.1",port,"");
            Check(robot.IsConnected,"Loopback login");
            Check(await robot.GetCurrentRobotAsync()==1,"Robot ID");
            Check((await robot.GetStatusAsync()).Ready,"Loopback status");
            Check(await robot.ReadIoAsync(0),"Digital I/O");
            Check(!await robot.ReadIoAsync(0,true),"Memory I/O");
            Check(EpsonPose.Parse(await robot.GetVariableAsync("g_StudioPose$")).J6==12,"Loopback variable");

            Check(await robot.ReadRobotModelAsync()=="C8-A901S","Read robot model");
            var model=C8Profile.Models[0];
            var settings=new MotionSettings(5,5,false);
            Check(!await robot.ReadMotorStateAsync(),"Motors initially off");
            try { await robot.JogJointAsync(1,1,model,settings); throw new Exception("Expected motor-off rejection"); }
            catch(InvalidOperationException){Check(true,"Jog rejected while motors off");}

            await robot.SetMotorAsync(true);
            Check(await robot.ReadMotorStateAsync(),"Motor ON readback");

            var after=await robot.JogJointAsync(1,2.5,model,settings);
            Check(Math.Abs(after.J1-2.5)<1e-9,"Joint jog +2.5°");
            try { await robot.JogJointAsync(2,11,model,settings); throw new Exception("Expected step error"); }
            catch(ArgumentOutOfRangeException){Check(true,"Reject jog step > 10°");}

            after=await robot.JogCartesianAsync('Z',-5,settings);
            Check(Math.Abs(after.Z+5)<1e-9,"Cartesian jog Z −5 mm");
            try { await robot.JogCartesianAsync('Q',1,settings); throw new Exception("Expected axis error"); }
            catch(ArgumentOutOfRangeException){Check(true,"Reject unknown Cartesian axis");}

            await robot.MoveToJointsAsync(new double[]{10,-20,30,0,45,90},model,settings);
            var pose=await robot.ReadActualPoseAsync();
            Check(pose.J1==10 && pose.J2==-20 && pose.J6==90,"Go to joint point");

            try { await robot.MoveToJointsAsync(new double[]{300,0,0,0,0,0},model,settings); throw new Exception("Expected range error"); }
            catch(ArgumentOutOfRangeException){Check(true,"Out-of-range target rejected before sending");}

            // J1 = 99 makes the fake controller take 3 s, so STOP can interrupt it.
            using(var cts=new CancellationTokenSource(400))
            {
                try { await robot.MoveToJointsAsync(new double[]{99,0,0,0,0,0},model,settings,cts.Token); throw new Exception("Expected cancellation"); }
                catch(OperationCanceledException){Check(true,"STOP aborts in-flight move");}
            }
            pose=await robot.ReadActualPoseAsync();
            Check(pose.J1==10,"Aborted move did not complete");
            Check(robot.IsConnected,"Connection survives abort");

            await robot.PrepareJogAsync(settings);
            await robot.JogJointSegmentAsync(3,2);
            await robot.JogJointSegmentAsync(3,2);
            await robot.JogCartesianSegmentAsync('X',5);
            pose=await robot.ReadActualPoseAsync();
            Check(pose.J3==34 && Math.Abs(pose.X-5)<1e-9,"Hold-jog segments");
            try { await robot.JogCartesianSegmentAsync('U',11); throw new Exception("Expected step error"); }
            catch(ArgumentOutOfRangeException){Check(true,"Reject oversized hold segment");}

            await robot.HomeAsync(settings);
            Check(true,"Home");
            await robot.StartProgramAsync(0);
            Check(true,"Start main function 0");
            await robot.PauseProgramAsync();
            await robot.ContinueProgramAsync();
            await robot.StopProgramAsync();
            Check(true,"Pause / Continue / Stop program");
            await robot.StopAllAsync();
            Check(robot.IsConnected,"STOP ALL with nothing moving");
            await robot.ResetAsync();
            Check(true,"Reset");

            await robot.SetMotorAsync(false);
            Check(!await robot.ReadMotorStateAsync(),"Motor OFF readback");

            await robot.DisconnectAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
            Check(!robot.IsConnected,"Graceful logout");
        } finally {listener.Stop();}

        // The controller password must never appear in the command log (shown on screen).
        var listener2=new TcpListener(IPAddress.Loopback,0);
        listener2.Start();
        try {
            var server2=Task.Run(()=>FakeControllerAsync(listener2));
            var log=new List<string>();
            await using var robot2=new EpsonClient{TimeoutMs=3000};
            robot2.LogReceived+=log.Add;
            await robot2.ConnectAsync("127.0.0.1",((IPEndPoint)listener2.LocalEndpoint).Port,"Pa55word-test");
            await robot2.DisconnectAsync();
            await server2.WaitAsync(TimeSpan.FromSeconds(5));
            Check(log.Count>0 && !log.Any(l=>l.Contains("Pa55word-test",StringComparison.Ordinal)),"Password masked in command log");
        } finally {listener2.Stop();}
        Console.WriteLine($"ALL {count} TESTS PASSED (simulated controller only)");
    }

    // Minimal RC+ Remote Ethernet simulator. Not a model of real controller timing.
    internal static async Task FakeControllerAsync(TcpListener listener)
    {
        using var socket=await listener.AcceptTcpClientAsync();
        using var stream=socket.GetStream();
        using var reader=new StreamReader(stream,Encoding.ASCII);
        var writer=new StreamWriter(stream,Encoding.ASCII){AutoFlush=true,NewLine="\r\n"};
        var writeLock=new SemaphoreSlim(1,1);
        async Task Reply(string s)
        {
            await writeLock.WaitAsync();
            try { await writer.WriteLineAsync(s); } finally { writeLock.Release(); }
        }
        static string F(double[] v)=>string.Join(" ",v.Select(x=>x.ToString("0.###",CultureInfo.InvariantCulture)));
        bool motor=false;
        var joints=new double[6];
        var cart=new double[6];
        CancellationTokenSource? moving=null;

        while(await reader.ReadLineAsync() is string line)
        {
            int comma=line.IndexOf(',');
            string name=comma<0?line:line[..comma];
            string arg=comma<0?"":line[(comma+1)..];
            switch(name)
            {
                case "$Login": await Reply("#Login,0"); break;
                case "$Logout": await Reply("#Logout,0"); return;
                case "$GetStatus": await Reply("#GetStatus,00100000001,0000"); break;
                case "$GetCurRobot": await Reply("#GetCurRobot,1"); break;
                case "$GetIO": await Reply("#GetIO,1"); break;
                case "$GetMemIO": await Reply("#GetMemIO,0"); break;
                case "$GetVariable": await Reply("#GetVariable,1,2,3,4,5,6,7,8,9,10,11,12"); break;
                case "$SetMotorsOn": motor=true; await Reply("#SetMotorsOn,0"); break;
                case "$SetMotorsOff": motor=false; await Reply("#SetMotorsOff,0"); break;
                case "$Reset": case "$Start": case "$Stop": case "$Pause": case "$Continue":
                    await Reply("#"+name[1..]+",0"); break;
                case "$Abort": moving?.Cancel(); await Reply("#Abort,0"); break;
                case "$Execute":
                {
                    var spel=arg.Trim('"');
                    if(spel=="Print RobotModel$") await Reply("#Execute,\"C8-A901S\"");
                    else if(spel=="Print 0 + Motor(1)") await Reply($"#Execute,\" {(motor?1:0)}\r\n\"");
                    else if(spel.StartsWith("Print CX")) await Reply($"#Execute,\" {F(cart)}\"");
                    else if(spel.StartsWith("Print Agl")) await Reply($"#Execute,\" {F(joints)}\"");
                    else if(spel.StartsWith("JTran "))
                    {
                        var parts=spel[6..].Split(',');
                        joints[int.Parse(parts[0].Trim(),CultureInfo.InvariantCulture)-1]+=double.Parse(parts[1],CultureInfo.InvariantCulture);
                        await Reply("#Execute,0");
                    }
                    else if(spel.StartsWith("Move Here "))
                    {
                        var t=spel[10..];
                        double sign=t[0]=='-'?-1:1;
                        int axis="XYZUVW".IndexOf(t[1]);
                        cart[axis]+=sign*double.Parse(t[3..^1],CultureInfo.InvariantCulture);
                        await Reply("#Execute,0");
                    }
                    else if(spel.StartsWith("Go AglToPls("))
                    {
                        var goal=spel["Go AglToPls(".Length..^1].Split(',')
                            .Select(s=>double.Parse(s,CultureInfo.InvariantCulture)).ToArray();
                        var cts=new CancellationTokenSource();
                        moving=cts;
                        _=Task.Run(async()=>
                        {
                            try { await Task.Delay(goal[0]==99?3000:50,cts.Token); goal.CopyTo(joints,0); await Reply("#Execute,0"); }
                            catch(OperationCanceledException){ await Reply("!Execute,2"); }
                        });
                    }
                    else await Reply("#Execute,0"); // Power, Speed, Accel, SpeedS, AccelS, Home
                    break;
                }
                default: await Reply("!"+name.TrimStart('$')+",11"); break;
            }
        }
    }
}
