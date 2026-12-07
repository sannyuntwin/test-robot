using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SantaRobotStudio.Core;
using SantaRobotStudio.Epson;

namespace SantaRobotStudio.App;

// The controller client is disposed asynchronously in DisconnectCoreAsync (on Disconnect and window close);
// a WPF Window has no synchronous Dispose point for an async-disposable field.
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "Disposed in DisconnectCoreAsync.")]
public partial class MainWindow : Window
{
    private static readonly TimeSpan ArmTimeout = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan HoldMaxDuration = TimeSpan.FromSeconds(30);
    private const double HoldJointSegmentMaxDeg = 2;
    private const double HoldLinearSegmentMaxMm = 5;
    private const double HoldOrientationSegmentMaxDeg = 2;

    private static readonly Brush GreenBrush = Rgb(0x16, 0xA3, 0x4A);
    private static readonly Brush RedBrush = Rgb(0xDC, 0x26, 0x26);
    private static readonly Brush AmberBrush = Rgb(0xD9, 0x77, 0x06);
    private static readonly Brush BlueBrush = Rgb(0x25, 0x63, 0xEB);
    private static readonly Brush OrangeBrush = Rgb(0xF9, 0x73, 0x16);
    private static readonly Brush GreyBrush = Rgb(0x33, 0x41, 0x55);
    private static readonly Brush DimTextBrush = Rgb(0x94, 0xA3, 0xB8);
    private static readonly Brush SurfaceBrush = Rgb(0x33, 0x41, 0x55);
    private static readonly Brush TextBrush = Rgb(0xF1, 0xF5, 0xF9);
    private static readonly Brush DarkTextBrush = Rgb(0x11, 0x18, 0x27);
    private static readonly Brush StepDoneBrush = Rgb(0x4A, 0xDE, 0x80);
    private static readonly Regex MotorReply = new(@"RX: #Execute,""\s*-?[01]\s*""$", RegexOptions.Compiled);

    private EpsonClient? _robot;
    private readonly PoseFreshness _freshness = new();
    private bool _busy;
    private bool _polling;
    private bool _allowClose;
    private bool _armed;
    private bool _holdActive;
    private DateTime _lastMotion = DateTime.MinValue;
    private CancellationTokenSource? _motionCts;
    private bool _sequenceRunning;
    private bool _sequencePaused;

    private EpsonStatus? _status;
    private bool? _motorOn;
    private string? _detectedModel;
    private bool _modelLocked;
    private bool _modelMismatch;

    private readonly ObservableCollection<PointRow> _points = [];
    private int _pointNumber;
    internal static readonly JsonSerializerOptions IndentedJson = new() { WriteIndented = true };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(2.5) };
    private RadioButton[] _speedPresets = [];

    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SantaRobotStudio", "connection.json");

    public MainWindow()
    {
        InitializeComponent();
        JointControls.ItemsSource = new[] { "J1", "J2", "J3", "J4", "J5", "J6" };
        CartesianControls.ItemsSource = new[] { "X", "Y", "Z", "U", "V", "W" };
        ModelPicker.ItemsSource = C8Profile.Models;
        ModelPicker.SelectionChanged += (_, _) =>
        {
            if (_armed) Disarm("Robot model changed — motion disabled.");
            LivePreview.SetModel(Profile);
            PreviewHint.Text = Profile is { } p
                ? $"{p.Name}: {(p.Name == "CX7-A901" ? "CX7 likeness" : "standard 6-axis view")} scaled to {p.FlangeReachMm} mm catalog reach — not a calibrated model."
                : "Standard 6-axis arm — select a robot model to scale it.";
            Controls();
        };
        PointGrid.ItemsSource = _points;
        RunList.ItemsSource = _points;
        PointGrid.SelectionChanged += (_, _) =>
        {
            if (RunList.SelectedItem != PointGrid.SelectedItem) RunList.SelectedItem = PointGrid.SelectedItem;
            Controls();
        };
        RunList.SelectionChanged += (_, _) =>
        {
            if (RunList.SelectedItem is PointRow row && PointGrid.SelectedItem != row) SelectPoint(row);
        };
        _points.CollectionChanged += (_, _) => PointCount.Text = _points.Count == 1 ? "1 point" : $"{_points.Count} points";
        _speedPresets = [SpeedPreset5, SpeedPreset10, SpeedPreset25, SpeedPreset50, SpeedPreset100];
        _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); TeachToast.Visibility = Visibility.Collapsed; };
        LoadConnectionSettings();
        _timer.Tick += async (_, _) => { CheckArmTimeout(); await PollAsync(); };
        Deactivated += (_, _) => _holdActive = false; // releasing focus ends a hold-to-jog
        PreviewKeyDown += async (_, e) =>
        {
            if (e.Key == Key.Escape && _robot != null) { await StopAllAsync("ESC"); return; }
            // T = teach, unless the user is typing in a text field or editing the point table.
            if (e.Key == Key.T && Keyboard.Modifiers == ModifierKeys.None && TeachButton.IsEnabled &&
                Keyboard.FocusedElement is not System.Windows.Controls.Primitives.TextBoxBase and not PasswordBox &&
                !PointGrid.IsKeyboardFocusWithin)
            {
                e.Handled = true;
                Teach_Click(TeachButton, e);
            }
        };
        Closing += async (_, e) =>
        {
            if (_allowClose) return;
            e.Cancel = true;
            if (_busy && !_polling) { Message.Text = "Motion or request in progress — press STOP, then close again."; return; }
            await DisconnectCoreAsync();
            _allowClose = true;
            // Close() is ignored while the window is still inside Closing, so defer it.
            _ = Dispatcher.BeginInvoke(new Action(Close));
        };
        UpdateSpeedText();
        Controls();
    }

    // ------------------------------------------------------------------
    // State helpers
    // ------------------------------------------------------------------

    private static SolidColorBrush Rgb(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private C8Profile? Profile => ModelPicker.SelectedItem as C8Profile;

    private MotionSettings Settings => new(
        (int)Math.Round(SpeedSlider.Value),
        (int)Math.Round(AccelSlider.Value),
        HighPower.IsChecked == true);

    private double JointStep =>
        JStep01.IsChecked == true ? 0.1 :
        JStep05.IsChecked == true ? 0.5 :
        JStep5.IsChecked == true ? 5 :
        JStep10.IsChecked == true ? 10 : 1;

    private double CartesianStep =>
        CStep01.IsChecked == true ? 0.1 :
        CStep5.IsChecked == true ? 5 :
        CStep10.IsChecked == true ? 10 :
        CStep50.IsChecked == true ? 50 : 1;

    private void Controls()
    {
        bool connected = _robot != null;
        bool busy = _busy && !_polling; // background polling never greys out the UI
        ConnectButton.IsEnabled = !connected && !busy;
        DisconnectButton.IsEnabled = connected && !busy;
        ConnectForm.Visibility = connected ? Visibility.Collapsed : Visibility.Visible;
        ConnectedInfo.Visibility = connected ? Visibility.Visible : Visibility.Collapsed;
        ReadRangesButton.IsEnabled = IoButton.IsEnabled = TeachButton.IsEnabled = connected && !busy;
        ReteachButton.IsEnabled = connected && !busy && !_sequenceRunning && PointGrid.SelectedItem is PointRow;
        SnapshotButton.IsEnabled = connected && !busy && LiveEnabled.IsChecked != true;
        Ip.IsEnabled = Port.IsEnabled = Password.IsEnabled = !connected && !busy;

        ArmToggle.IsEnabled = connected;
        ModelPicker.IsEnabled = !_armed && !_modelLocked;
        MotionPanel.IsEnabled = connected && _armed && (!busy || _holdActive);
        SequencePanel.IsEnabled = ProgramPanel.IsEnabled = connected && _armed && !busy;
        // Turning motors ON needs motion enabled; turning them OFF is always allowed.
        MotorButton.IsEnabled = connected && !busy && (_motorOn != false || _armed);
        BarResetButton.IsEnabled = connected && !busy;
        StopButton.IsEnabled = connected;
        PauseButton.IsEnabled = StopProgramButton.IsEnabled = connected;
        ContinueButton.IsEnabled = connected && _armed;
        PointGrid.IsReadOnly = _sequenceRunning;
        if (RunFlowButton != null)
        {
            bool flowReady = connected && !busy && _armed && _motorOn == true &&
                _flowDraft.Length > 0 && _modelLocked && !_modelMismatch &&
                !string.IsNullOrEmpty(_flowModel) && string.Equals(_flowModel,_detectedModel,StringComparison.OrdinalIgnoreCase);
            RunFlowButton.IsEnabled = StepFlowButton.IsEnabled = flowReady;
            ResetFlowButton.IsEnabled = !busy;
        }
        UpdateStatusBar();
    }

    /// <summary>The first thing that currently prevents motion, in plain words; null when nothing does.</summary>
    private string? MotionBlockReason(bool checkArm, bool checkMotor)
    {
        if (_robot == null) return "Connect to the controller.";
        if (_modelMismatch)
            return $"Controller reports robot model \"{_detectedModel}\" — this app has no joint-limit profile for it, so motion is blocked.";
        if (Profile == null) return "Select the robot model.";
        var s = _status;
        if (s == null) return "Waiting for controller status…";
        if (s.EStop) return "Emergency stop is active — release it, then press Reset alarm.";
        if (s.Safeguard) return "Safeguard (safety door) is open — close it, then press Reset alarm.";
        if (s.Error || s.SeriousError) return $"Controller error {s.ErrorCode:D4} — press Reset alarm.";
        if (s.Teach || s.Test) return "Controller is in TEACH/TEST mode — turn the pendant key to AUTO.";
        if (!s.Auto) return "Controller is in PROGRAM mode — set RC+ Connection to Offline (or close RC+).";
        if (s.Paused) return "A controller task is paused — press Continue or Stop program.";
        if (s.Running) return "A controller program is running — press Stop program before jogging.";
        if (checkArm && !_armed) return "Press ENABLE MOTION.";
        if (!s.Ready) return "Controller is not ready.";
        if (checkMotor && _motorOn == null) return "Motor state UNKNOWN — wait for confirmed feedback.";
        if (checkMotor && _motorOn == false) return "Motors are OFF — press Motor ON.";
        return null;
    }

    private static void Chip(TextBlock chip, string text, Brush background, bool active)
    {
        chip.Text = text;
        chip.Background = background;
        chip.Foreground = active ? Brushes.White : DimTextBrush;
    }

    private void UpdateStatusBar()
    {
        bool connected = _robot != null;
        Chip(ChipConnection, connected ? "CONNECTED" : "OFFLINE", connected ? GreenBrush : GreyBrush, connected);
        Chip(ChipArmed, _armed ? "MOTION ENABLED" : "MOTION OFF", _armed ? OrangeBrush : GreyBrush, _armed);

        var s = connected ? _status : null;
        if (s == null)
        {
            Chip(ChipMode, "MODE —", GreyBrush, false);
            Chip(ChipReady, "READY —", GreyBrush, false);
            Chip(ChipMotor, "MOTOR —", GreyBrush, false);
            Chip(ChipEStop, "E-STOP —", GreyBrush, false);
            Chip(ChipSafeguard, "SAFEGUARD —", GreyBrush, false);
            Chip(ChipError, "ERROR —", GreyBrush, false);
            Chip(ChipTask, "TASK —", GreyBrush, false);
        }
        else
        {
            if (s.Teach) Chip(ChipMode, "TEACH", AmberBrush, true);
            else if (s.Test) Chip(ChipMode, "TEST", AmberBrush, true);
            else if (s.Auto) Chip(ChipMode, "AUTO", GreenBrush, true);
            else Chip(ChipMode, "PROGRAM", AmberBrush, true);

            Chip(ChipReady, s.Ready ? "READY" : "NOT READY", s.Ready ? GreenBrush : AmberBrush, true);

            if (_motorOn == true) Chip(ChipMotor, "MOTOR ON", OrangeBrush, true);
            else if (_motorOn == false) Chip(ChipMotor, "MOTOR OFF", GreyBrush, true);
            else Chip(ChipMotor, "MOTOR ?", GreyBrush, false);

            Chip(ChipEStop, s.EStop ? "E-STOP ACTIVE" : "E-STOP OK", s.EStop ? RedBrush : GreyBrush, s.EStop);
            Chip(ChipSafeguard, s.Safeguard ? "SAFEGUARD OPEN" : "SAFEGUARD OK", s.Safeguard ? RedBrush : GreyBrush, s.Safeguard);

            if (s.Error || s.SeriousError) Chip(ChipError, $"ERROR {s.ErrorCode:D4}", RedBrush, true);
            else if (s.Warning) Chip(ChipError, $"WARNING {s.ErrorCode:D4}", AmberBrush, true);
            else Chip(ChipError, "NO ERROR", GreyBrush, false);

            if (s.Paused) Chip(ChipTask, "PAUSED", AmberBrush, true);
            else if (s.Running) Chip(ChipTask, "RUNNING", BlueBrush, true);
            else Chip(ChipTask, "IDLE", GreyBrush, false);
        }

        bool needsReset = s != null && (s.Error || s.SeriousError || s.EStop || s.Safeguard);
        BarResetButton.Background = needsReset ? AmberBrush : SurfaceBrush;
        BarResetButton.Foreground = needsReset ? Brushes.White : TextBrush;

        // Motor: one toggle that shows the real state.
        if (_motorOn == true)
        {
            MotorButton.Content = "●  MOTOR ON";
            MotorButton.Background = GreenBrush;
            MotorButton.ToolTip = "Motors are ON — click to turn them OFF.";
        }
        else
        {
            MotorButton.Content = _motorOn == false ? "●  MOTOR OFF" : "●  MOTOR ?";
            MotorButton.Background = SurfaceBrush;
            MotorButton.ToolTip = _motorOn == false
                ? MotionBlockReason(checkArm: true, checkMotor: false) ?? "Motors are OFF — click to turn them ON."
                : "Motor state unknown — click to turn motors OFF.";
        }

        Step(StepConnect, "1 Connected", connected);
        Step(StepArm, "2 Motion enabled", _armed);
        Step(StepMotor, "3 Motor ON", connected && _motorOn == true);

        var reason = MotionBlockReason(checkArm: true, checkMotor: true);
        ShowBanner(reason);
        MotionPanel.ToolTip = reason;
        SequencePanel.ToolTip = reason;
        ProgramPanel.ToolTip = reason;
    }

    private static void Step(TextBlock step, string text, bool done)
    {
        step.Text = (done ? "✓ " : "○ ") + text;
        step.Foreground = done ? StepDoneBrush : DimTextBrush;
    }

    /// <summary>One plain-language answer to "can I move the robot, and if not, what do I do next?"</summary>
    private void ShowBanner(string? reason)
    {
        var s = _robot != null ? _status : null;
        (string title, string detail, Brush color) =
            _robot == null ? ("NOT CONNECTED", "Enter the controller IP and press Connect.", GreyBrush)
            : _sequenceRunning ? (_sequencePaused ? "SEQUENCE PAUSED" : "SEQUENCE RUNNING", "STOP or Esc halts the robot.", BlueBrush)
            : _busy && !_polling ? ("ROBOT COMMAND IN PROGRESS", "STOP or Esc halts the robot.", BlueBrush)
            : s is { EStop: true } ? ("E-STOP ACTIVE", "Release the emergency stop, then press RESET.", RedBrush)
            : s is { Safeguard: true } ? ("SAFEGUARD OPEN", "Close the safety door, then press RESET.", RedBrush)
            : s is { Error: true } or { SeriousError: true } ? ($"CONTROLLER ERROR {s.ErrorCode:D4}", "Fix the cause, then press RESET.", RedBrush)
            : reason == null ? ("READY TO MOVE", "Motor on and motion enabled — jog, teach or run.", GreenBrush)
            : reason.StartsWith("Press ENABLE MOTION", StringComparison.Ordinal) ? ("MOTION DISABLED", "Step 2: press ENABLE MOTION. You can already teach points without it.", AmberBrush)
            : reason.StartsWith("Motors are OFF", StringComparison.Ordinal) ? ("MOTOR OFF", "Step 3: press MOTOR to turn the motors on.", AmberBrush)
            : ("NOT READY TO MOVE", reason, AmberBrush);

        BannerTitle.Text = title;
        BannerDetail.Text = detail;
        BannerBorder.BorderBrush = color;
        var c = ((SolidColorBrush)color).Color;
        BannerBorder.Background = new SolidColorBrush(Color.FromArgb(0x30, c.R, c.G, c.B));
    }

    private void ShowToast(string text)
    {
        TeachToastText.Text = text;
        TeachToast.Visibility = Visibility.Visible;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    private void LoadConnectionSettings()
    {
        try
        {
            if (!File.Exists(SettingsPath)) return;
            using var doc = JsonDocument.Parse(File.ReadAllText(SettingsPath));
            if (doc.RootElement.TryGetProperty("Ip", out var ip) && ip.ValueKind == JsonValueKind.String) Ip.Text = ip.GetString();
            if (doc.RootElement.TryGetProperty("Port", out var port) && port.ValueKind == JsonValueKind.Number) Port.Text = port.GetInt32().ToString(CultureInfo.InvariantCulture);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or FormatException or InvalidOperationException)
        {
            ErrorLog.Write("Saved connection settings unreadable, defaults used", ex);
            Message.Text = "Saved connection settings could not be read; default address shown.";
        }
    }

    /// <summary>Remembers the last controller address (never the password).</summary>
    private static void SaveConnectionSettings(string ip, int port)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(new { Ip = ip, Port = port }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private void Touch() => _lastMotion = DateTime.Now;

    private void CheckArmTimeout()
    {
        if (_armed && !_busy && !_sequenceRunning && DateTime.Now - _lastMotion > ArmTimeout)
            Disarm("Motion auto-disabled after 2 minutes without a motion command.");
    }

    private bool Confirm(string text, string confirmText, string title = "Confirm robot motion",
        DialogKind kind = DialogKind.Motion) =>
        AppDialog.Confirm(this, title, text, confirmText, kind);

    /// <summary>Waits for a background status poll to finish, then marks the UI busy.</summary>
    private async Task<bool> BeginBusyAsync()
    {
        for (int i = 0; i < 60 && _busy && _polling; i++) await Task.Delay(50);
        if (_busy || _robot == null) return false;
        _busy = true;
        Controls();
        return true;
    }

    private void EndBusy()
    {
        _busy = false;
        Controls();
    }

    // ------------------------------------------------------------------
    // Connection and monitoring
    // ------------------------------------------------------------------

    private async void Connect_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _robot != null) return;
        if (!int.TryParse(Port.Text, out var port) || port < 1 || port > 65535)
        { Message.Text = "Invalid TCP port."; return; }
        _busy = true; Controls();
        try
        {
            _robot = new EpsonClient();
            _robot.LogReceived += line => Dispatcher.InvokeAsync(() => AppendLog(line));
            string ip = Ip.Text.Trim();
            await _robot.ConnectAsync(ip, port, Password.Password);
            SaveConnectionSettings(ip, port);
            ConnectedText.Text = $"Connected to {ip}:{port}";
            await _robot.GetCurrentRobotAsync();
            await DetectModelAsync(_robot);
            Message.Text = _modelMismatch
                ? "Connected, but the robot model has no joint-limit profile — motion is blocked."
                : "Connected.";
            _timer.Start();
        }
        catch (Exception ex)
        { ErrorLog.Write("Connect failed", ex); await DisconnectCoreAsync(); Message.Text = ex.Message; }
        finally { Password.Clear(); _busy = false; Controls(); }
        await PollAsync();
    }

    private async Task DetectModelAsync(EpsonClient robot)
    {
        try
        {
            _detectedModel = await robot.ReadRobotModelAsync();
            var match = C8Profile.Match(_detectedModel);
            _modelLocked = true;
            _modelMismatch = match == null;
            ModelPicker.SelectedItem = match;
            ModelSource.Text = match != null ? $"detected: {_detectedModel}" : $"controller: {_detectedModel} — no profile";
            ModelSource.Foreground = match != null ? GreenBrush : RedBrush;
        }
        catch (Exception ex) when (ex is EpsonException or FormatException)
        {
            _detectedModel = null;
            _modelLocked = false;
            _modelMismatch = false;
            ModelSource.Text = "not detected — select manually";
            ModelSource.Foreground = AmberBrush;
        }
    }

    private void AppendLog(string line)
    {
        if (HidePolling.IsChecked == true &&
            (line.Contains("GetStatus", StringComparison.Ordinal) || line.Contains("Motor(1)", StringComparison.Ordinal) || MotorReply.IsMatch(line)))
            return;
        if (CommandLog.Text.Length > 25000) CommandLog.Clear();
        CommandLog.AppendText($"{DateTime.Now:HH:mm:ss.fff} {line}\n");
        CommandLog.ScrollToEnd();
    }

    private async Task PollAsync()
    {
        if (_busy || _robot == null) return;
        _busy = true; _polling = true;
        try
        {
            var robot = _robot;
            var s = await robot.GetStatusAsync();
            _status = s;
            try { _motorOn = await robot.ReadMotorStateAsync(); }
            catch (Exception ex) when (ex is EpsonException or FormatException) { _motorOn = null; }
            Updated.Text = $"Last status: {DateTime.Now:HH:mm:ss.fff}";
            if (_armed && (s.EStop || s.Safeguard || s.Error || s.SeriousError))
                Disarm(s.EStop ? "Emergency stop detected — motion disabled."
                     : s.Safeguard ? "Safeguard open — motion disabled."
                     : $"Controller error {s.ErrorCode:D4} — motion disabled.");
            if (LiveEnabled.IsChecked == true) await ReadLiveAsync();
        }
        catch (Exception ex)
        {
            ErrorLog.Write("Status poll failed, disconnecting", ex);
            _polling = false;
            await DisconnectCoreAsync();
            Message.Text = $"Connection lost: {ex.Message} Motion disabled. Check the network cable and controller, then reconnect.";
        }
        finally { _polling = false; _busy = false; Controls(); }
    }

    private void LiveToggle(object sender, RoutedEventArgs e)
    {
        _freshness.Reset();
        ClearPose();
        if (PoseQuality != null) PoseQuality.Text = "Waiting for position read";
        if (SnapshotButton != null) SnapshotButton.IsEnabled = _robot != null && !_busy && LiveEnabled.IsChecked != true;
    }

    private async Task ReadLiveAsync()
    {
        if (_robot == null) return;
        try
        {
            var pose = await _robot.ReadActualPoseAsync();
            if (LiveEnabled.IsChecked != true) return;
            DisplayPose(pose);
            PoseQuality.Text = $"Direct position read • {DateTime.Now:HH:mm:ss.fff} (sequential samples)";
        }
        catch (Exception ex) when (ex is EpsonException or FormatException or OverflowException)
        {
            _freshness.Reset();
            ClearPose();
            PoseQuality.Text = $"Telemetry unavailable: {ex.Message}";
        }
    }

    private void DisplayPose(EpsonPose p)
    {
        Cartesian.Text = FormattableString.Invariant($"X {p.X:F3}  Y {p.Y:F3}  Z {p.Z:F3}\nU {p.U:F3}  V {p.V:F3}  W {p.W:F3}");
        Joints.Text = FormattableString.Invariant($"J1 {p.J1:F3}  J2 {p.J2:F3}  J3 {p.J3:F3}\nJ4 {p.J4:F3}  J5 {p.J5:F3}  J6 {p.J6:F3}");
        LivePreview.RenderPose(p.JointArray(),
            FormattableString.Invariant($"X {p.X:F1}   Y {p.Y:F1}   Z {p.Z:F1} mm\nU {p.U:F1}   V {p.V:F1}   W {p.W:F1} °"));
    }

    private async void ReadRanges_Click(object sender, RoutedEventArgs e)
    {
        if (!await BeginBusyAsync()) return;
        var robot = _robot!;
        RangeInfo.Text = "Reading configured pulse limits...";
        try
        {
            var ranges = await robot.ReadConfiguredJointRangesAsync();
            RangeInfo.Text = string.Join("\n", ranges.Select((v,i) => $"J{i+1}: {v.Minimum} .. {v.Maximum}")) +
                $"\nRead {DateTime.Now:HH:mm:ss} • diagnostic snapshot, not safety limits.";
        }
        catch (Exception ex)
        {
            RangeInfo.Text = "Unavailable: " + ex.Message;
            if (!robot.IsConnected) await DisconnectCoreAsync();
        }
        finally { EndBusy(); }
    }

    private async void Snapshot_Click(object sender, RoutedEventArgs e)
    {
        if (!await BeginBusyAsync()) return;
        var robot = _robot!;
        ClearPose();
        try
        {
            var p = await robot.ReadActualPoseAsync();
            DisplayPose(p);
            PoseQuality.Text = $"Direct snapshot • {DateTime.Now:HH:mm:ss.fff}";
            Message.Text = "Position retrieved.";
        }
        catch (Exception ex)
        {
            Message.Text = $"Pose unavailable: {ex.Message}";
            if (!robot.IsConnected) await DisconnectCoreAsync();
        }
        finally { EndBusy(); }
    }

    private async void Disconnect_Click(object sender, RoutedEventArgs e)
    {
        if (_busy && !_polling) return;
        for (int i = 0; i < 60 && _polling; i++) await Task.Delay(50);
        _busy = true; Controls();
        try { await DisconnectCoreAsync(); }
        finally { EndBusy(); }
    }

    private async void Io_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(IoBit.Text, out int bit) || bit < 0)
        { IoValue.Text = "Invalid bit"; return; }
        if (!await BeginBusyAsync()) return;
        var robot = _robot!;
        IoValue.Text = "Reading...";
        try
        {
            bool memory = MemoryIo.IsChecked == true;
            bool value = await robot.ReadIoAsync(bit, memory);
            IoValue.Text = $"{(memory ? "Memory" : "Digital")} {bit}: {(value ? "ON" : "OFF")} @ {DateTime.Now:HH:mm:ss}";
        }
        catch (Exception ex)
        {
            IoValue.Text = "Unavailable"; Message.Text = ex.Message;
            if (!robot.IsConnected) await DisconnectCoreAsync();
        }
        finally { EndBusy(); }
    }

    // ------------------------------------------------------------------
    // Motion enable (arming)
    // ------------------------------------------------------------------

    private void Arm_Checked(object sender, RoutedEventArgs e)
    {
        if (_armed) return;
        var reason = MotionBlockReason(checkArm: false, checkMotor: false);
        if (reason != null || Profile is not { } profile)
        {
            ArmToggle.IsChecked = false;
            Message.Text = "Cannot enable motion: " + (reason ?? "select the robot model.");
            return;
        }
        if (!Confirm(
                $"Enable remote motion for {profile.Name}?\n\n" +
                "• The cell is clear of people and obstacles.\n" +
                "• The hardware emergency stop is within reach.\n" +
                "• Tool, base and controller limits (Range/XYLim) are configured.\n\n" +
                "The software STOP button is not a safety-rated stop.",
                "Enable motion", "Enable motion"))
        {
            ArmToggle.IsChecked = false;
            return;
        }
        _armed = true;
        Touch();
        ArmToggle.Content = "✓  MOTION ENABLED";
        ArmToggle.Background = OrangeBrush;
        ArmToggle.Foreground = DarkTextBrush;
        ArmToggle.ToolTip = "Click to disable motion";
        ArmState.Text = $"{profile.Name} joint limits • auto-disable after {ArmTimeout.TotalMinutes:0} min without motion";
        Message.Text = "Motion enabled.";
        Controls();
    }

    private void Arm_Unchecked(object sender, RoutedEventArgs e)
    {
        if (_armed) Disarm("Motion disabled by operator.");
    }

    /// <summary>
    /// Called by the application's last-resort error handler: stop any hold-to-jog,
    /// disable motion and send STOP. The operator then decides how to continue.
    /// </summary>
    internal void OnUnexpectedError()
    {
        _holdActive = false;
        _sequencePaused = false;
        if (_robot != null) _ = StopAllAsync("Unexpected error");
        else if (_armed) Disarm("Unexpected error — motion disabled.");
    }

    private void Disarm(string reason)
    {
        bool wasArmed = _armed;
        _armed = false;
        _holdActive = false;
        _motionCts?.Cancel();
        if (ArmToggle.IsChecked == true) ArmToggle.IsChecked = false;
        ArmToggle.Content = "ENABLE MOTION";
        ArmToggle.Background = SurfaceBrush;
        ArmToggle.Foreground = TextBrush;
        ArmToggle.ToolTip = null;
        ArmState.Text = "Motion disabled • " + reason;
        if (wasArmed) Message.Text = reason;
        Controls();
    }

    private void HighPower_Checked(object sender, RoutedEventArgs e)
    {
        if (!Confirm("Switch to HIGH power?\n\nFull speed and acceleration become available. " +
                     "Only use this with the safeguard closed and the program verified at low power.",
                     "Switch to high power", "High power"))
            HighPower.IsChecked = false;
        UpdateSpeedText();
    }

    private void HighPower_Unchecked(object sender, RoutedEventArgs e) => UpdateSpeedText();

    private void Speed_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        UpdateSpeedText();
        if (SpeedSlider == null) return;
        int speed = (int)Math.Round(SpeedSlider.Value);
        foreach (var preset in _speedPresets)
            preset.IsChecked = preset.Tag is string t && t == speed.ToString(CultureInfo.InvariantCulture);
    }

    private void SpeedPreset_Checked(object sender, RoutedEventArgs e)
    {
        if (SpeedSlider == null || sender is not RadioButton { Tag: string tag }) return;
        SpeedSlider.Value = int.Parse(tag, CultureInfo.InvariantCulture);
    }

    private void UpdateSpeedText()
    {
        if (SpeedValue == null || AccelValue == null || SpeedSlider == null || AccelSlider == null || HighPower == null) return;
        var s = Settings;
        SpeedValue.Text = $"{s.SpeedPercent} %  ({s.LinearSpeedMmPerSec} mm/s){(s.HighPower ? "" : " • Power Low")}";
        AccelValue.Text = $"{s.AccelPercent} %  ({s.LinearAccelMmPerSec2} mm/s²)";
    }

    // ------------------------------------------------------------------
    // Generic runner for robot operations
    // ------------------------------------------------------------------

    /// <summary>
    /// Runs one robot operation with the UI locked. Precondition/limit failures
    /// (nothing moved) keep motion enabled; controller faults disable it.
    /// </summary>
    private async Task RunAsync(string label, Func<EpsonClient, CancellationToken, Task<EpsonPose?>> op, bool needsArm)
    {
        if (_robot == null) return;
        if (needsArm && !_armed) { Message.Text = "Press ENABLE MOTION first."; return; }
        if (!await BeginBusyAsync()) { Message.Text = "Another command is in progress — try again."; return; }
        if (needsArm && !_armed) { EndBusy(); return; }

        var robot = _robot!;
        using var cts = new CancellationTokenSource();
        _motionCts = cts;
        Message.Text = label + "...";
        try
        {
            var pose = await op(robot, cts.Token);
            if (needsArm) Touch();
            if (pose != null)
            {
                DisplayPose(pose);
                PoseQuality.Text = $"After {label} • {DateTime.Now:HH:mm:ss.fff}";
            }
            Message.Text = $"{label}: done.";
        }
        catch (OperationCanceledException)
        {
            Message.Text = $"{label}: stopped.";
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidOperationException)
        {
            // Rejected before any motion command was sent.
            Message.Text = $"{label} rejected: {ex.Message}";
        }
        catch (Exception ex)
        {
            ErrorLog.Write($"{label} failed", ex);
            if (needsArm) Disarm($"{label} failed — motion disabled.");
            Message.Text = $"{label} failed: {ex.Message}";
            if (!robot.IsConnected) await DisconnectCoreAsync();
        }
        finally
        {
            _motionCts = null;
            EndBusy();
        }
    }

    private async Task StopAllAsync(string source)
    {
        _holdActive = false;
        _sequencePaused = false;
        // Synchronous on purpose: the abort registered on this token must fire now, not later.
#pragma warning disable CA1849
        _motionCts?.Cancel();
#pragma warning restore CA1849
        if (_armed) Disarm($"{source}: STOP — motion disabled.");
        var robot = _robot;
        if (robot == null) return;
        try
        {
            await robot.StopAllAsync();
            Message.Text = $"{source}: Abort + Stop sent. Not a safety-rated stop — verify the robot has halted.";
        }
        catch (Exception ex)
        {
            ErrorLog.Write($"{source}: STOP command failed", ex);
            Message.Text = $"STOP command failed: {ex.Message} — USE THE HARDWARE E-STOP.";
        }
    }

    // ------------------------------------------------------------------
    // Manual control
    // ------------------------------------------------------------------

    private async void Stop_Click(object sender, RoutedEventArgs e) => await StopAllAsync("STOP");

    private void Motor_Click(object sender, RoutedEventArgs e)
    {
        // Motor ON only from a confirmed OFF state; ON or UNKNOWN turns motors off (the safe direction).
        if (_motorOn == false) MotorOn_Click(sender, e);
        else MotorOff_Click(sender, e);
    }

    private async void MotorOn_Click(object sender, RoutedEventArgs e) =>
        await RunAsync("Motor ON", async (r, _) =>
        {
            _motorOn = null; // UNKNOWN until the controller confirms
            UpdateStatusBar();
            await r.SetMotorAsync(true);
            _motorOn = true;
            return null;
        }, needsArm: true);

    private async void MotorOff_Click(object sender, RoutedEventArgs e) =>
        await RunAsync("Motor OFF", async (r, _) =>
        {
            _motorOn = null; // UNKNOWN until the controller confirms
            UpdateStatusBar();
            await r.SetMotorAsync(false);
            _motorOn = false;
            return null;
        }, needsArm: false);

    /// <summary>
    /// $Reset: clears controller errors and the E-stop latch (after the E-stop is released and
    /// the safeguard is closed). Like RC+ Reset, it also restores default Power/Speed/Accel and
    /// turns I/O outputs off. Motion stays disabled; press ENABLE MOTION again afterwards.
    /// </summary>
    private async void Reset_Click(object sender, RoutedEventArgs e)
    {
        if (_armed) Disarm("Reset — motion disabled.");
        await RunAsync("Reset", async (r, _) =>
        {
            await r.ResetAsync();
            _motorOn = null;
            _status = await r.GetStatusAsync();
            try { _motorOn = await r.ReadMotorStateAsync(); }
            catch (Exception ex) when (ex is EpsonException or FormatException) { }
            return null;
        }, needsArm: false);
        if (_status is { } s && Message.Text.EndsWith("done.", StringComparison.Ordinal))
            Message.Text = s.Error || s.SeriousError || s.EStop || s.Safeguard
                ? $"Reset sent, but the controller still reports {(s.EStop ? "E-stop" : s.Safeguard ? "safeguard open" : $"error {s.ErrorCode:D4}")}. Release the E-stop / close the safeguard / fix the cause, then press RESET again."
                : "Reset done — controller clear. Press ENABLE MOTION to continue.";
        Controls();
    }

    private async void Home_Click(object sender, RoutedEventArgs e)
    {
        var settings = Settings;
        if (!Confirm($"Move to the controller HOME position?\n{settings}", "Move to home")) return;
        await RunAsync("Home", async (r, ct) =>
        {
            await r.HomeAsync(settings, ct);
            return await r.ReadActualPoseAsync();
        }, needsArm: true);
    }

    private static (string Axis, int Sign)? JogTarget(object sender) =>
        sender is Button { Tag: string axis, Content: string content } && axis.Length > 0
            ? (axis, content == "+" ? 1 : -1)
            : null;

    /// <summary>Step mode: one move per click. In hold mode the press/release handlers drive motion instead.</summary>
    private async void Jog_Click(object sender, RoutedEventArgs e)
    {
        if (JogModeHold.IsChecked == true) return;
        if (JogTarget(sender) is not { } target) return;
        var (axis, sign) = target;
        var settings = Settings;

        if (axis[0] == 'J')
        {
            if (Profile is not { } profile) { Message.Text = "Select the robot model."; return; }
            int joint = axis[1] - '0';
            double step = sign * JointStep;
            await RunAsync(FormattableString.Invariant($"Jog {axis} {step:+0.###;-0.###}°"),
                async (r, ct) => await r.JogJointAsync(joint, step, profile, settings, ct), needsArm: true);
        }
        else
        {
            bool linear = axis is "X" or "Y" or "Z";
            double step = sign * (linear ? CartesianStep : Math.Min(CartesianStep, EpsonClient.MaxOrientationStepDeg));
            string unit = linear ? "mm" : "°";
            await RunAsync(FormattableString.Invariant($"Jog {axis} {step:+0.###;-0.###} {unit}"),
                async (r, ct) => await r.JogCartesianAsync(axis[0], step, settings, ct), needsArm: true);
        }
    }

    private async void Jog_Press(object sender, MouseButtonEventArgs e)
    {
        if (JogModeHold.IsChecked != true) return;
        if (JogTarget(sender) is not { } target) return;
        if (_robot == null || !_armed || (_busy && !_polling)) return;
        _holdActive = true;
        await HoldJogAsync(target.Axis, target.Sign);
    }

    private void Jog_ReleaseButton(object sender, MouseButtonEventArgs e) => _holdActive = false;

    private void Jog_ReleaseMouse(object sender, MouseEventArgs e) => _holdActive = false;

    /// <summary>
    /// Hold-to-jog: interlocks and speed are applied once, then short segments are sent
    /// until the button is released, STOP is pressed, a joint limit is reached or 30 s pass.
    /// The robot finishes the current segment after release (at most 2° or 5 mm).
    /// </summary>
    private async Task HoldJogAsync(string axis, int sign)
    {
        var settings = Settings;
        bool joint = axis[0] == 'J';
        var profile = Profile;
        if (joint && profile == null) { _holdActive = false; Message.Text = "Select the robot model."; return; }

        bool linear = axis is "X" or "Y" or "Z";
        double segment = joint
            ? sign * Math.Min(JointStep, HoldJointSegmentMaxDeg)
            : sign * Math.Min(CartesianStep, linear ? HoldLinearSegmentMaxMm : HoldOrientationSegmentMaxDeg);
        string label = $"Hold jog {axis}{(sign > 0 ? "+" : "−")}";
        string? stopReason = null;
        int segments = 0;

        await RunAsync(label, async (r, ct) =>
        {
            await r.PrepareJogAsync(settings);
            var q = (await r.ReadActualPoseAsync()).JointArray();
            var clock = Stopwatch.StartNew();
            while (_holdActive && !ct.IsCancellationRequested)
            {
                if (clock.Elapsed > HoldMaxDuration) { stopReason = "30 s limit reached — release and press again."; break; }
                if (joint)
                {
                    int j = axis[1] - '0';
                    var next = (double[])q.Clone();
                    next[j - 1] += segment;
                    if (!profile!.IsWithinLimits(next)) { stopReason = $"{axis} joint limit reached."; break; }
                    await r.JogJointSegmentAsync(j, segment, ct);
                    q = next;
                }
                else
                {
                    await r.JogCartesianSegmentAsync(axis[0], segment, ct);
                }
                segments++;
                Touch();
            }
            _holdActive = false;
            return await r.ReadActualPoseAsync();
        }, needsArm: true);

        _holdActive = false;
        if (stopReason != null) Message.Text = $"{label}: {stopReason}";
        else if (segments > 0 && Message.Text.EndsWith("done.", StringComparison.Ordinal)) Message.Text = $"{label}: {segments} segment(s), released.";
        Controls();
    }

    // ------------------------------------------------------------------
    // Points
    // ------------------------------------------------------------------

    private PointFlowWindow.FlowStep[] _flowDraft = [];
    private string? _flowModel;
    private int _flowCursor;
    private void PointFlow_Click(object sender, RoutedEventArgs e)
    {
        if (_busy && !_polling) { Message.Text = "Finish the current operation before editing a flow."; return; }
        CommitGridEdits();
        string? model = _detectedModel;
        var initial = string.Equals(_flowModel,model,StringComparison.OrdinalIgnoreCase) ? _flowDraft : [];
        var window = new PointFlowWindow(_points.ToArray(),model,initial,(steps,m)=>
        {
            _flowDraft=steps; _flowModel=m; _flowCursor=0;
            FlowRunList.ItemsSource=_flowDraft;
            FlowSummary.Text=$"{steps.Length} steps • {m ?? "unverified model"} • saved joint snapshots";
            Controls();
        }) { Owner=this };
        window.ShowDialog();
    }

    private PointRow? SelectedPoint => PointGrid.SelectedItem as PointRow;

    private void CommitGridEdits()
    {
        PointGrid.CommitEdit(DataGridEditingUnit.Cell, true);
        PointGrid.CommitEdit(DataGridEditingUnit.Row, true);
    }

    private string NextPointName()
    {
        string name;
        do name = "P" + (++_pointNumber);
        while (_points.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)));
        return name;
    }

    private void SelectPoint(PointRow row)
    {
        PointGrid.SelectedItem = row;
        PointGrid.ScrollIntoView(row);
    }

    private async void Teach_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            CommitGridEdits();
            var (_, pose, _) = await ReadCommissioningSnapshotAsync();
            var row = PointRow.FromPose(NextPointName(), pose);
            _points.Add(row);
            SelectPoint(row);
            DisplayPose(pose); PoseQuality.Text = "Taught actual point";
            Message.Text = $"{row.Name} taught.";
            ShowToast($"✓ {row.Name} taught");
        }
        catch (Exception ex) { Message.Text = ex.Message; if (_robot is { IsConnected: false }) await DisconnectCoreAsync(); }
    }

    private async void Reteach_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedPoint is not { } row) { Message.Text = "Select a point first."; return; }
        if (!Confirm($"Replace {row.Name} with the robot's current position?", "Replace point", "Re-teach point", DialogKind.Question)) return;
        try
        {
            CommitGridEdits();
            var (_, pose, _) = await ReadCommissioningSnapshotAsync();
            row.SetPose(pose);
            DisplayPose(pose); PoseQuality.Text = $"Re-taught {row.Name}";
            Message.Text = $"{row.Name} re-taught.";
            ShowToast($"✓ {row.Name} re-taught");
        }
        catch (Exception ex) { Message.Text = ex.Message; if (_robot is { IsConnected: false }) await DisconnectCoreAsync(); }
    }

    private void MoveRow(int delta)
    {
        if (_sequenceRunning) { Message.Text = "Stop the sequence before editing points."; return; }
        if (SelectedPoint is not { } row) return;
        CommitGridEdits();
        int i = _points.IndexOf(row), j = i + delta;
        if (i < 0 || j < 0 || j >= _points.Count) return;
        _points.Move(i, j);
        SelectPoint(row);
    }

    private void MoveUp_Click(object sender, RoutedEventArgs e) => MoveRow(-1);
    private void MoveDown_Click(object sender, RoutedEventArgs e) => MoveRow(+1);

    private void RemovePoint_Click(object sender, RoutedEventArgs e)
    {
        if (_sequenceRunning) { Message.Text = "Stop the sequence before editing points."; return; }
        if (SelectedPoint is not { } row) return;
        CommitGridEdits();
        int i = _points.IndexOf(row);
        _points.Remove(row);
        if (_points.Count > 0) SelectPoint(_points[Math.Min(i, _points.Count - 1)]);
        Message.Text = $"{row.Name} removed.";
    }

    private static PointRow? RowOf(object sender) => (sender as FrameworkElement)?.DataContext as PointRow;

    private void RowGo_Click(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } row) return;
        SelectPoint(row);
        if (!_armed) { Message.Text = $"Press ENABLE MOTION first, then ▶ Go to {row.Name}."; return; }
        MoveToPoint_Click(sender, e);
    }

    private void RowReteach_Click(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } row) return;
        SelectPoint(row);
        Reteach_Click(sender, e);
    }

    private void RowDelete_Click(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } row) return;
        SelectPoint(row);
        if (!Confirm($"Delete point {row.Name}?\nThis cannot be undone.", "Delete", "Delete point", DialogKind.Danger)) return;
        RemovePoint_Click(sender, e);
    }

    private void PointGrid_RowEditEnding(object sender, DataGridRowEditEndingEventArgs e)
    {
        if (e.EditAction == DataGridEditAction.Commit && e.Row.Item is PointRow row && !row.CartesianKnown)
            Message.Text = $"{row.Name} edited — X/Y/Z shown as — until re-taught. Joint limits are checked before moving.";
    }

    private void PointGrid_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        // Double-click moves only while motion is enabled; otherwise it edits the cell as usual.
        if (!_armed) return;
        if (ItemsControl.ContainerFromElement(PointGrid, (DependencyObject)e.OriginalSource) is not DataGridRow) return;
        PointGrid.CancelEdit(DataGridEditingUnit.Row);
        MoveToPoint_Click(sender, e);
    }

    private void ExportPoints_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            CommitGridEdits();
            var dialog = new Microsoft.Win32.SaveFileDialog { Filter = "JSON points|*.json", FileName = "robot-points.json" };
            if (dialog.ShowDialog(this) != true) return;
            var payload = new
            {
                Purpose = "Taught robot points (joint angles are the motion target)",
                Model = Profile?.Name,
                ControllerModel = _detectedModel,
                Points = _points.Select(p => new
                {
                    p.Name,
                    p.Comment,
                    p.Time,
                    JointOnly = !p.CartesianKnown,
                    Pose = new { p.X, p.Y, p.Z, p.U, p.V, p.W, p.J1, p.J2, p.J3, p.J4, p.J5, p.J6 }
                }).ToArray()
            };
            File.WriteAllText(dialog.FileName, JsonSerializer.Serialize(payload, IndentedJson));
            Message.Text = $"{_points.Count} points exported.";
        }
        catch (Exception ex) { Message.Text = ex.Message; }
    }

    private void ImportPoints_Click(object sender, RoutedEventArgs e)
    {
        if (_sequenceRunning) { Message.Text = "Stop the sequence before editing points."; return; }
        try
        {
            CommitGridEdits();
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "JSON points or offline workspace|*.json" };
            if (dialog.ShowDialog(this) != true) return;
            if (new FileInfo(dialog.FileName).Length > 2_000_000) throw new FormatException("File too large.");
            using var doc = JsonDocument.Parse(File.ReadAllText(dialog.FileName));
            var array = doc.RootElement.ValueKind == JsonValueKind.Array
                ? doc.RootElement
                : doc.RootElement.GetProperty("Points");
            var imported = array.EnumerateArray().Select(ParsePoint).ToList();
            if (_points.Count + imported.Count > 1000) throw new FormatException("Too many points (max 1000).");
            if (Profile is { } profile)
                foreach (var p in imported) profile.Validate(p.JointArray());
            foreach (var p in imported)
            {
                if (_points.Any(x => string.Equals(x.Name, p.Name, StringComparison.OrdinalIgnoreCase)))
                    p.Name = NextPointName();
                _points.Add(p);
            }
            Message.Text = $"Imported {imported.Count} points. Joint limits are re-checked before every move.";
        }
        catch (Exception ex) { ErrorLog.Write("Points import failed", ex); Message.Text = "Import failed: " + ex.Message; }
    }

    private static PointRow ParsePoint(JsonElement el)
    {
        string name = el.TryGetProperty("Name", out var n) && n.ValueKind == JsonValueKind.String
            ? n.GetString() ?? "P" : "P";
        string comment = el.TryGetProperty("Comment", out var c) && c.ValueKind == JsonValueKind.String
            ? c.GetString() ?? "" : "";

        PointRow row;
        if (el.TryGetProperty("Pose", out var pose))
        {
            double P(string key) => pose.GetProperty(key).GetDouble();
            row = PointRow.FromJoints(name, new[] { P("J1"), P("J2"), P("J3"), P("J4"), P("J5"), P("J6") });
            bool jointOnly = el.TryGetProperty("JointOnly", out var jo) && jo.ValueKind == JsonValueKind.True;
            if (!jointOnly) row.SetCartesian(P("X"), P("Y"), P("Z"), P("U"), P("V"), P("W"));
        }
        else
        {
            double J(string key) => el.GetProperty(key).GetDouble();
            row = PointRow.FromJoints(name, new[] { J("J1"), J("J2"), J("J3"), J("J4"), J("J5"), J("J6") });
        }
        row.Comment = comment;
        return row;
    }

    // ------------------------------------------------------------------
    // Point motion, sequences and programs
    // ------------------------------------------------------------------

    private async void MoveToPoint_Click(object sender, RoutedEventArgs e)
    {
        CommitGridEdits();
        if (SelectedPoint is not { } point) { Message.Text = "Select a point first."; return; }
        if (Profile is not { } profile) { Message.Text = "Select the robot model."; return; }
        var q = point.JointArray();
        var settings = Settings;
        if (!Confirm($"Joint move (Go) to {point.Name}?\n{point.Describe()}\n{settings}", "Move")) return;
        await RunAsync($"Move to {point.Name}", async (r, ct) =>
        {
            await r.MoveToJointsAsync(q, profile, settings, ct);
            return await r.ReadActualPoseAsync();
        }, needsArm: true);
    }

    private async void RunFlow_Click(object sender, RoutedEventArgs e) => await ExecuteFlowAsync(false);
    private async void StepFlow_Click(object sender, RoutedEventArgs e) => await ExecuteFlowAsync(true);
    private void ResetFlow_Click(object sender, RoutedEventArgs e)
    {
        if (_busy && !_polling) return;
        _flowCursor=0;
        FlowRunList.SelectedIndex=-1;
        FlowSummary.Text=$"{_flowDraft.Length} steps • cursor reset";
    }

    private async Task ExecuteFlowAsync(bool singleStep)
    {
        if (MotionBlockReason(true,true) is { } reason) { Message.Text=reason; return; }
        if (Profile is not { } profile || !_modelLocked || _modelMismatch ||
            string.IsNullOrEmpty(_flowModel) || !string.Equals(_flowModel,_detectedModel,StringComparison.OrdinalIgnoreCase))
        { Message.Text="Flow requires a verified matching controller model."; return; }
        var steps=_flowDraft.Select(s=>s with { Joints=s.Joints?.ToArray() }).ToArray();
        try
        {
            PointFlowWindow.Validate(steps);
            foreach(var s in steps) if(s.Kind=="Go") profile.Validate(s.Joints!);
        }
        catch(Exception ex){Message.Text="Flow validation failed: "+ex.Message;return;}
        int start=singleStep?_flowCursor:0;
        if(start>=steps.Length){Message.Text="Flow finished; reset cursor to start again.";return;}
        int end=singleStep?start+1:steps.Length;
        var settings=Settings;
        if(!Confirm($"Execute {end-start} flow instruction(s) on {_detectedModel}?\nFirst: {steps[start].Description}\n{settings}\nVerify all paths, cell clearance and hardware safeguards locally. Joint moves are not collision checked.","Run point flow"))return;
        await RunAsync("Point flow",async(r,ct)=>
        {
            _sequenceRunning=true; _sequencePaused=false; _flowCursor=start;
            Controls();
            try
            {
                for(int i=start;i<end;i++)
                {
                    while(_sequencePaused) await Task.Delay(100,ct);
                    ct.ThrowIfCancellationRequested();
                    if(!_armed) throw new OperationCanceledException(ct);
                    await r.RequireMotionReadyAsync();
                    ct.ThrowIfCancellationRequested();
                    FlowRunList.SelectedIndex=i;
                    FlowRunList.ScrollIntoView(FlowRunList.SelectedItem);
                    SequenceState.Text=$"Flow {i+1}/{steps.Length}: {steps[i].Description}";
                    var s=steps[i];
                    if(s.Kind=="Go")
                    {
                        await r.MoveToJointsAsync(s.Joints!,profile,settings,ct);
                        DisplayPose(await r.ReadActualPoseAsync());
                    }
                    else
                    {
                        var remaining=TimeSpan.FromSeconds(s.Seconds);
                        while(remaining>TimeSpan.Zero)
                        {
                            while(_sequencePaused) await Task.Delay(100,ct);
                            ct.ThrowIfCancellationRequested();
                            var slice=remaining>TimeSpan.FromMilliseconds(100)?TimeSpan.FromMilliseconds(100):remaining;
                            await Task.Delay(slice,ct);
                            remaining-=slice;
                        }
                    }
                    _flowCursor=i+1;
                    FlowSummary.Text=$"Completed {_flowCursor}/{steps.Length} instructions";
                    Touch();
                }
                SequenceState.Text=singleStep?"Flow step complete":"Flow complete";
                return null;
            }
            catch
            {
                Disarm("Flow interrupted — verify robot state locally before restarting.");
                SequenceState.Text="Flow interrupted";
                throw;
            }
            finally { _sequenceRunning=false; _sequencePaused=false; Controls(); }
        },needsArm:true);
    }

    private async void StartSequence_Click(object sender, RoutedEventArgs e)
    {
        CommitGridEdits();
        if (_points.Count == 0) { Message.Text = "Teach or import points first."; return; }
        if (Profile is not { } profile) { Message.Text = "Select the robot model."; return; }
        var points = _points.Select(p => (Row: p, p.Name, Q: p.JointArray())).ToArray();
        foreach (var p in points)
            if (!profile.IsWithinLimits(p.Q)) { Message.Text = $"Sequence rejected: {p.Name} is outside {profile.Name} joint limits."; return; }

        bool loop = LoopSequence.IsChecked == true;
        var settings = Settings;
        if (!Confirm($"Run {points.Length} points in order{(loop ? ", repeating until STOP" : "")}?\n" +
                     $"First move: Go to {points[0].Name}\n{settings}", "Run sequence")) return;

        await RunAsync("Sequence", async (r, ct) =>
        {
            _sequenceRunning = true;
            _sequencePaused = false;
            Controls();
            try
            {
                int cycle = 0;
                do
                {
                    cycle++;
                    for (int i = 0; i < points.Length; i++)
                    {
                        while (_sequencePaused)
                        {
                            SequenceState.Text = $"PAUSED before {points[i].Name} — Continue or STOP";
                            await Task.Delay(100, ct);
                        }
                        ct.ThrowIfCancellationRequested();
                        SequenceState.Text = $"Cycle {cycle} • moving to {points[i].Name} ({i + 1}/{points.Length})";
                        if (_points.Contains(points[i].Row)) PointGrid.SelectedItem = points[i].Row;
                        await r.MoveToJointsAsync(points[i].Q, profile, settings, ct);
                        Touch();
                        DisplayPose(await r.ReadActualPoseAsync());
                    }
                } while (loop && !ct.IsCancellationRequested);
                return null;
            }
            finally
            {
                _sequenceRunning = false;
                _sequencePaused = false;
                SequenceState.Text = "Sequence idle";
            }
        }, needsArm: true);
    }

    private async void StartProgram_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(ProgramNumber.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int fn) || fn < 0 || fn > 63)
        { Message.Text = "Main function number must be 0–63."; return; }
        if (!Confirm($"Start controller main function {fn}?\nThe controller program defines its own motion and speed.", "Start program")) return;
        await RunAsync($"Start program {fn}", async (r, _) =>
        {
            await r.StartProgramAsync(fn);
            return null;
        }, needsArm: true);
    }

    private async void Pause_Click(object sender, RoutedEventArgs e)
    {
        if (_sequenceRunning)
        {
            _sequencePaused = true;
            Message.Text = "Sequence will hold after the current move. Press STOP to halt immediately.";
            UpdateStatusBar();
            return;
        }
        await DirectAsync("Pause program", r => r.PauseProgramAsync());
    }

    private async void Continue_Click(object sender, RoutedEventArgs e)
    {
        if (!_armed) { Message.Text = "Press ENABLE MOTION first."; return; }
        Touch();
        if (_sequenceRunning)
        {
            _sequencePaused = false;
            Message.Text = "Sequence continuing.";
            UpdateStatusBar();
            return;
        }
        await DirectAsync("Continue program", r => r.ContinueProgramAsync());
    }

    private async void StopProgram_Click(object sender, RoutedEventArgs e)
    {
        if (_sequenceRunning) await StopAllAsync("Stop sequence");
        else await DirectAsync("Stop program", r => r.StopProgramAsync());
    }

    /// <summary>Out-of-band commands that may be sent while another operation is in progress.</summary>
    private async Task DirectAsync(string label, Func<EpsonClient, Task> op)
    {
        var robot = _robot;
        if (robot == null) return;
        try
        {
            await op(robot);
            Message.Text = $"{label}: sent.";
        }
        catch (Exception ex)
        {
            Message.Text = $"{label} failed: {ex.Message}";
            if (!robot.IsConnected && !_busy) await DisconnectCoreAsync();
        }
    }

    private void ClearLog_Click(object sender, RoutedEventArgs e) => CommandLog.Clear();

    // ------------------------------------------------------------------
    // Other windows
    // ------------------------------------------------------------------

    private void Commissioning_Click(object sender, RoutedEventArgs e)
    {
        new CommissioningWindow(ReadCommissioningSnapshotAsync) { Owner = this }.Show();
    }

    private async Task<(EpsonStatus, EpsonPose, bool?)> ReadCommissioningSnapshotAsync()
    {
        if (!await BeginBusyAsync()) throw new InvalidOperationException("Connect first or retry after the current request.");
        var robot = _robot!;
        try
        {
            var status = await robot.GetStatusAsync();
            var pose = await robot.ReadActualPoseAsync();
            bool? motor = null;
            try { motor = await robot.ReadMotorStateAsync(); }
            catch (Exception ex) when (ex is EpsonException or FormatException) { }
            return (status, pose, motor);
        }
        finally { EndBusy(); }
    }

    private void Offline_Click(object sender, RoutedEventArgs e)
    {
        new OfflineStudio { Owner = this }.Show();
    }

    private void ClearPose()
    {
        if (Cartesian == null || Joints == null) return;
        LivePreview?.ShowStandby();
        Cartesian.Text = "X —     Y —     Z —\nU —     V —     W —";
        Joints.Text = "J1 —    J2 —    J3 —\nJ4 —    J5 —    J6 —";
    }

    private async Task DisconnectCoreAsync()
    {
        _timer.Stop();
        Disarm("Disconnected.");
        var robot = _robot; _robot = null;
        if (robot != null) await robot.DisposeAsync();
        _status = null;
        _motorOn = null;
        RangeInfo.Text = "Offline — no configured limit data.";
        _detectedModel = null;
        _modelLocked = false;
        _modelMismatch = false;
        ModelSource.Text = "not detected";
        ModelSource.Foreground = DimTextBrush;
        Updated.Text = "Last status: —";
        IoValue.Text = "—";
        _freshness.Reset();
        ClearPose();
        PoseQuality.Text = "Offline — no position data";
        Message.Text = "Disconnected.";
        ConnectedText.Text = "Connected";
        Controls();
    }
}
