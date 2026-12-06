using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using SantaRobotStudio.Core;

namespace SantaRobotStudio.App;

/// <summary>
/// What the hand-control window may ask of the main window. The window itself has no robot
/// connection: every move goes through the main window's interlocks, STOP and logging.
/// </summary>
internal interface IHandMotionHost
{
    /// <summary>Checks connection, ENABLE MOTION and Low power, and asks the operator to confirm. True = allowed.</summary>
    bool TryAllowHandMoves(HandWorkArea area);

    /// <summary>Starts a move to the target (runs asynchronously; reports back with MoveFinished).</summary>
    void RequestHandMove(RobotXy target, HandWorkArea area);

    /// <summary>STOP, as the STOP button.</summary>
    void RequestStop(string reason);
}

/// <summary>
/// Hand control: shows the MediaPipe hand tracker and turns pointing into robot targets.
/// Point to aim, hold still to lock, thumbs-up to move (only while ALLOW HAND MOVES is on).
/// During a hand move a fist, a lost hand or a stopped tracker sends STOP.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "The receiver is disposed in StopReceiver, which runs on Stop and when the window closes.")]
internal sealed partial class HandControlWindow : Window
{
    private const double CanvasWidth = 640, CanvasHeight = 480;
    private const double MapWidth = 448, MapHeight = 336;

    private static readonly (int A, int B)[] Bones =
    [
        (0, 1), (1, 2), (2, 3), (3, 4), (0, 5), (5, 6), (6, 7), (7, 8),
        (5, 9), (9, 10), (10, 11), (11, 12), (9, 13), (13, 14), (14, 15), (15, 16),
        (13, 17), (0, 17), (17, 18), (18, 19), (19, 20)
    ];

    private static readonly Brush DimBrush = Frozen(0x64, 0x74, 0x8B);
    private static readonly Brush GreyBoxBrush = Frozen(0x33, 0x41, 0x55);
    private static readonly Brush GreenBrush = Frozen(0x16, 0xA3, 0x4A);
    private static readonly Brush RedBrush = Frozen(0xDC, 0x26, 0x26);
    private static readonly Brush OrangeBrush = Frozen(0xF9, 0x73, 0x16);
    private static readonly Brush SkyBrush = Frozen(0x38, 0xBD, 0xF8);
    private static readonly Brush BoneBrush = Frozen(0xCB, 0xD5, 0xE1);
    private static readonly Brush DarkText = Frozen(0x11, 0x18, 0x27);

    private static readonly string AreaFile = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SantaRobotStudio", "hand-area.json");

    private readonly IHandMotionHost _host;
    private GestureReceiver? _receiver;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly Ellipse[] _dots = new Ellipse[21];
    private readonly Line[] _lines = new Line[Bones.Length];
    private readonly Ellipse _cursorDot = new() { Width = 16, Height = 16, Fill = SkyBrush, Visibility = Visibility.Hidden };
    private readonly Ellipse _dwellRing = new() { Stroke = SkyBrush, StrokeThickness = 3, Visibility = Visibility.Hidden };
    private readonly System.Windows.Shapes.Path _targetMark = new()
    {
        Stroke = OrangeBrush, StrokeThickness = 3, Visibility = Visibility.Hidden,
        Data = Geometry.Parse("M -16,0 L 16,0 M 0,-16 L 0,16 M 11,0 A 11,11 0 1 1 -11,0 A 11,11 0 1 1 11,0"),
    };
    private readonly Rectangle _areaRect = new() { Stroke = Frozen(0x47, 0x55, 0x69), StrokeThickness = 2, Width = MapWidth, Height = MapHeight };
    private GestureFrame? _pending;
    private int _renderQueued;
    private HandGesture? _lastShownGesture;
    private HandTargetTracker? _tracker;
    private bool _movesAllowed;
    private bool _moveActive;
    private bool _stopSent;
    private bool _settingToggle;

    internal HandControlWindow(IHandMotionHost host)
    {
        _host = host;
        InitializeComponent();
        for (int i = 0; i < _lines.Length; i++)
        {
            _lines[i] = new Line { Stroke = BoneBrush, StrokeThickness = 3, Visibility = Visibility.Hidden };
            HandCanvas.Children.Add(_lines[i]);
        }
        for (int i = 0; i < _dots.Length; i++)
        {
            double d = i == 8 ? 14 : 9;
            _dots[i] = new Ellipse { Width = d, Height = d, Fill = i == 8 ? OrangeBrush : Brushes.White, Visibility = Visibility.Hidden };
            HandCanvas.Children.Add(_dots[i]);
        }
        MapCanvas.Children.Insert(0, _areaRect);
        MapCanvas.Children.Add(_targetMark);
        MapCanvas.Children.Add(_dwellRing);
        MapCanvas.Children.Add(_cursorDot);

        _timer.Tick += (_, _) => RefreshStatus();
        Closed += (_, _) => { _timer.Stop(); StopReceiver(); };
        LoadArea();
        UpdateBanner();
    }

    private static SolidColorBrush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private static Brush GestureBrush(HandGesture g) => g switch
    {
        HandGesture.OpenPalm => GreenBrush,
        HandGesture.Fist => RedBrush,
        HandGesture.Point => SkyBrush,
        HandGesture.ThumbsUp => Frozen(0xC0, 0x84, 0xFC),
        HandGesture.Pinch => Frozen(0xFB, 0xBF, 0x24),
        _ => DimBrush
    };

    private static string GestureLabel(HandGesture g) => g switch
    {
        HandGesture.OpenPalm => "OPEN PALM",
        HandGesture.Fist => "FIST",
        HandGesture.Point => "POINT",
        HandGesture.ThumbsUp => "THUMBS UP",
        HandGesture.Pinch => "PINCH",
        HandGesture.None => "NO HAND",
        _ => "UNKNOWN"
    };

    private void Log(string text)
    {
        History.Items.Insert(0, $"{DateTime.Now:HH:mm:ss.fff}  {text}");
        while (History.Items.Count > 200) History.Items.RemoveAt(History.Items.Count - 1);
    }

    // ------------------------------------------------------------------
    // Called by the main window
    // ------------------------------------------------------------------

    /// <summary>Turns hand moves off (motion disabled, STOP, disconnect, ...).</summary>
    internal void DisallowMoves(string reason)
    {
        if (!_movesAllowed) return;
        _movesAllowed = false;
        SetToggle(false);
        _tracker?.Clear();
        Log("Hand moves off: " + reason);
        UpdateBanner(reason);
    }

    internal void MoveStarted()
    {
        _moveActive = true;
        _stopSent = false;
        Log("Move started — fist or hand out of view stops");
        UpdateBanner();
    }

    internal void MoveFinished(string result)
    {
        _moveActive = false;
        _tracker?.Clear();
        Log(result);
        UpdateBanner(result);
    }

    // ------------------------------------------------------------------
    // Allow toggle and banner
    // ------------------------------------------------------------------

    private void Allow_Checked(object sender, RoutedEventArgs e)
    {
        if (_settingToggle) return;
        if (_tracker == null)
        {
            SetToggle(false);
            UpdateBanner("Apply a work area first.");
            return;
        }
        if (!_host.TryAllowHandMoves(_tracker.Area))
        {
            SetToggle(false);
            UpdateBanner();
            return;
        }
        _movesAllowed = true;
        _tracker.Clear();
        Log("Hand moves allowed");
        UpdateBanner();
    }

    private void Allow_Unchecked(object sender, RoutedEventArgs e)
    {
        if (_settingToggle) return;
        DisallowMoves("switched off by operator");
    }

    private void SetToggle(bool value)
    {
        _settingToggle = true;
        AllowToggle.IsChecked = value;
        _settingToggle = false;
        AllowToggle.Content = value ? "✓  HAND MOVES ALLOWED" : "ALLOW HAND MOVES";
        AllowToggle.Background = value ? OrangeBrush : GreyBoxBrush;
        AllowToggle.Foreground = value ? DarkText : Brushes.White;
    }

    private void UpdateBanner(string? note = null)
    {
        if (_moveActive)
        {
            Banner.Background = OrangeBrush;
            BannerTitle.Foreground = BannerDetail.Foreground = DarkText;
            BannerTitle.Text = "ROBOT MOVING — make a fist or take your hand away to stop";
            BannerDetail.Text = "Keep your hand in view. Not a safety function: the hardware E-stop is the safety stop.";
            return;
        }
        BannerTitle.Foreground = Brushes.White;
        BannerDetail.Foreground = Frozen(0xCB, 0xD5, 0xE1);
        if (_movesAllowed)
        {
            Banner.Background = Frozen(0x9A, 0x34, 0x12);
            BannerTitle.Text = "HAND MOVES ALLOWED — thumbs-up on a locked target moves the robot";
            BannerDetail.Text = (note == null ? "" : note + " · ") +
                "Point to aim · hold still 1 s to lock · thumbs-up to move · fist clears the target.";
        }
        else
        {
            Banner.Background = GreyBoxBrush;
            BannerTitle.Text = "HAND MOVES OFF — gestures are shown only";
            BannerDetail.Text = (note == null ? "" : note + " · ") +
                "To move: ENABLE MOTION (main window, Low power) → ALLOW HAND MOVES → point, hold still, thumbs-up.";
        }
    }

    // ------------------------------------------------------------------
    // Work area
    // ------------------------------------------------------------------

    private sealed record AreaFileContent(double XMin, double XMax, double YMin, double YMax, double Z, HandOrientation Orientation);

    private void LoadArea()
    {
        try
        {
            if (!File.Exists(AreaFile)) { AreaState.Text = "Not set. Enter the box the robot may reach by hand pointing."; return; }
            var a = JsonSerializer.Deserialize<AreaFileContent>(File.ReadAllText(AreaFile));
            if (a == null) return;
            ShowArea(new HandWorkArea(a.XMin, a.XMax, a.YMin, a.YMax, a.Z, a.Orientation));
            ApplyArea(showSaved: false);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or ArgumentException)
        {
            ErrorLog.Write("Hand work area could not be read", ex);
            AreaState.Text = "Saved work area could not be read. Enter it again.";
        }
    }

    private void ShowArea(HandWorkArea a)
    {
        string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        XMinBox.Text = F(a.XMin); XMaxBox.Text = F(a.XMax);
        YMinBox.Text = F(a.YMin); YMaxBox.Text = F(a.YMax);
        ZBox.Text = F(a.Z);
        OrientationBox.SelectedIndex = (int)a.Orientation;
    }

    private void ApplyArea_Click(object sender, RoutedEventArgs e) => ApplyArea(showSaved: true);

    private void ApplyArea(bool showSaved)
    {
        static bool Num(TextBox box, out double v) =>
            double.TryParse(box.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v);

        if (!Num(XMinBox, out var x0) || !Num(XMaxBox, out var x1) || !Num(YMinBox, out var y0) ||
            !Num(YMaxBox, out var y1) || !Num(ZBox, out var z))
        {
            AreaState.Text = "Enter numbers in mm (use a dot for decimals).";
            return;
        }
        var area = new HandWorkArea(x0, x1, y0, y1, z, (HandOrientation)Math.Max(0, OrientationBox.SelectedIndex));
        try
        {
            area.Validate();
        }
        catch (ArgumentException ex)
        {
            AreaState.Text = ex.Message;
            return;
        }

        if (_movesAllowed) DisallowMoves("work area changed — allow again");
        _tracker = new HandTargetTracker(area);
        DrawAreaLabels(area);
        AreaState.Text = string.Create(CultureInfo.InvariantCulture,
            $"Active: X {area.XMin:0.#}…{area.XMax:0.#}, Y {area.YMin:0.#}…{area.YMax:0.#}, Z {area.Z:0.#} mm");
        MapHint.Visibility = Visibility.Collapsed;

        if (!showSaved) return;
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(AreaFile)!);
            File.WriteAllText(AreaFile, JsonSerializer.Serialize(
                new AreaFileContent(area.XMin, area.XMax, area.YMin, area.YMax, area.Z, area.Orientation), MainWindow.IndentedJson));
            Log("Work area applied and saved");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ErrorLog.Write("Hand work area could not be saved", ex);
            AreaState.Text += " (not saved: " + ex.Message + ")";
        }
    }

    private void DrawAreaLabels(HandWorkArea a)
    {
        (string right, string up) = a.Orientation switch
        {
            HandOrientation.RightPlusX => ("+X →", "↑ +Y"),
            HandOrientation.RightPlusY => ("+Y →", "↑ −X"),
            HandOrientation.RightMinusX => ("−X →", "↑ −Y"),
            _ => ("−Y →", "↑ +X"),
        };
        MapAxisRight.Text = right;
        MapAxisUp.Text = up;
    }

    // ------------------------------------------------------------------
    // Receiver
    // ------------------------------------------------------------------

    private void Start_Click(object sender, RoutedEventArgs e)
    {
        if (_receiver != null) return;
        if (!int.TryParse(PortBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int port) || port < 1024 || port > 65535)
        {
            ReceiverState.Text = "Port must be 1024–65535.";
            return;
        }
        var receiver = new GestureReceiver(port);
        try
        {
            receiver.Start();
        }
        catch (SocketException ex)
        {
            receiver.Dispose();
            ReceiverState.Text = $"Cannot listen on port {port}: {ex.Message}";
            return;
        }
        receiver.FrameReceived += OnFrame;
        _receiver = receiver;
        _timer.Start();
        StartButton.IsEnabled = false;
        PortBox.IsEnabled = false;
        StopButton.IsEnabled = true;
        RefreshStatus();
    }

    private void Stop_Click(object sender, RoutedEventArgs e) => StopReceiver();

    private void StopReceiver()
    {
        var receiver = _receiver;
        _receiver = null;
        if (receiver != null)
        {
            receiver.FrameReceived -= OnFrame;
            receiver.Dispose();
        }
        _timer.Stop();
        Volatile.Write(ref _pending, null);
        if (_moveActive) SendStop("tracker stopped");
        if (!IsLoaded) return;
        StartButton.IsEnabled = PortBox.IsEnabled = true;
        StopButton.IsEnabled = false;
        ReceiverState.Text = "Not listening";
        ShowNoSignal("NO SIGNAL");
    }

    /// <summary>Background thread: keep only the newest frame and process it at most once per UI pass.</summary>
    private void OnFrame(GestureFrame frame)
    {
        Volatile.Write(ref _pending, frame);
        if (Interlocked.Exchange(ref _renderQueued, 1) == 0)
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(Render));
    }

    private void Render()
    {
        Interlocked.Exchange(ref _renderQueued, 0);
        var frame = Volatile.Read(ref _pending);
        if (frame == null || _receiver == null) return;
        var now = DateTime.UtcNow;
        if (!GestureReceiver.IsFresh(frame, now)) return;
        ShowFrame(frame);
        Process(frame, now);
    }

    // ------------------------------------------------------------------
    // Gesture → target → move
    // ------------------------------------------------------------------

    private void Process(GestureFrame? frame, DateTime nowUtc)
    {
        // During a hand move: fist, lost hand or a stopped tracker stops the robot.
        if (_moveActive)
        {
            if (!GestureReceiver.IsFresh(frame, nowUtc)) SendStop("hand tracker stopped");
            else if (!frame!.HandPresent) SendStop("hand out of view");
            else if (frame.Gesture == HandGesture.Fist) SendStop("fist");
        }

        if (_tracker == null) { DrawMap(); return; }
        var ev = _tracker.Update(frame, nowUtc);
        switch (ev)
        {
            case HandTargetEvent.Locked:
                Log($"Target locked: {_tracker.Target}");
                break;
            case HandTargetEvent.Cleared:
                Log("Target cleared");
                break;
            case HandTargetEvent.MoveRequested when _tracker.Target is { } target:
                if (!_movesAllowed) Log("Thumbs-up ignored: hand moves are off");
                else if (_moveActive) Log("Thumbs-up ignored: a move is running");
                else
                {
                    Log($"Thumbs-up: move to {target}");
                    _host.RequestHandMove(target, _tracker.Area);
                }
                break;
        }
        DrawMap();
    }

    private void SendStop(string reason)
    {
        if (_stopSent) return;
        _stopSent = true;
        Log("STOP: " + reason);
        _host.RequestStop("Hand control (" + reason + ")");
    }

    // ------------------------------------------------------------------
    // Display
    // ------------------------------------------------------------------

    private void DrawMap()
    {
        var t = _tracker;
        Place(_cursorDot, t?.Cursor, t);
        if (t?.Cursor is { } c && t.DwellProgress > 0 && t.DwellProgress < 1)
        {
            double d = 60 - 40 * t.DwellProgress;
            _dwellRing.Width = _dwellRing.Height = d;
            Place(_dwellRing, c, t);
        }
        else _dwellRing.Visibility = Visibility.Hidden;

        if (t?.Target is { } target)
        {
            var f = t.Area.ToScreenFraction(target);
            Canvas.SetLeft(_targetMark, f.X * MapWidth);
            Canvas.SetTop(_targetMark, (1 - f.Y) * MapHeight);
            _targetMark.Visibility = Visibility.Visible;
            TargetText.Text = string.Create(CultureInfo.InvariantCulture,
                $"Target  X {target.X:F1}  Y {target.Y:F1}  Z {t.Area.Z:F1} mm") +
                (_movesAllowed ? "  —  👍 to move" : "  —  hand moves off");
            TargetText.Foreground = OrangeBrush;
        }
        else
        {
            _targetMark.Visibility = Visibility.Hidden;
            TargetText.Text = t == null ? "No work area" : t.Cursor is { } cur
                ? $"Aiming  {cur}  — hold still to lock"
                : "No target — point with the index finger";
            TargetText.Foreground = Brushes.White;
        }
    }

    private static void Place(FrameworkElement e, RobotXy? p, HandTargetTracker? t)
    {
        if (p is not { } point || t == null) { e.Visibility = Visibility.Hidden; return; }
        var f = t.Area.ToScreenFraction(point);
        Canvas.SetLeft(e, f.X * MapWidth - e.Width / 2);
        Canvas.SetTop(e, (1 - f.Y) * MapHeight - e.Height / 2);
        e.Visibility = Visibility.Visible;
    }

    private void ShowFrame(GestureFrame f)
    {
        CanvasHint.Visibility = Visibility.Collapsed;
        bool drawHand = f.HandPresent && f.Landmarks.Count == 21;
        for (int i = 0; i < _lines.Length; i++)
        {
            var line = _lines[i];
            line.Visibility = drawHand ? Visibility.Visible : Visibility.Hidden;
            if (!drawHand) continue;
            var (a, b) = Bones[i];
            line.X1 = f.Landmarks[a].X * CanvasWidth; line.Y1 = f.Landmarks[a].Y * CanvasHeight;
            line.X2 = f.Landmarks[b].X * CanvasWidth; line.Y2 = f.Landmarks[b].Y * CanvasHeight;
        }
        for (int i = 0; i < _dots.Length; i++)
        {
            var dot = _dots[i];
            dot.Visibility = drawHand ? Visibility.Visible : Visibility.Hidden;
            if (!drawHand) continue;
            Canvas.SetLeft(dot, f.Landmarks[i].X * CanvasWidth - dot.Width / 2);
            Canvas.SetTop(dot, f.Landmarks[i].Y * CanvasHeight - dot.Height / 2);
        }

        GestureText.Text = GestureLabel(f.Gesture);
        GestureText.Foreground = GestureBrush(f.Gesture);
        RawText.Text = $"raw (this frame): {GestureLabel(f.RawGesture)}";
        Details.Text = f.HandPresent
            ? string.Create(CultureInfo.InvariantCulture,
                $"hand {f.Handedness} ({f.Score:P0}) · index tip {f.IndexTip.X:F3}, {f.IndexTip.Y:F3}\nframe #{f.Sequence} · {f.Fps:F1} fps")
            : string.Create(CultureInfo.InvariantCulture, $"no hand in view\nframe #{f.Sequence} · {f.Fps:F1} fps");

        if (_lastShownGesture != f.Gesture)
        {
            _lastShownGesture = f.Gesture;
            Log(GestureLabel(f.Gesture));
        }
    }

    private void ShowNoSignal(string label)
    {
        foreach (var line in _lines) line.Visibility = Visibility.Hidden;
        foreach (var dot in _dots) dot.Visibility = Visibility.Hidden;
        CanvasHint.Visibility = Visibility.Visible;
        GestureText.Text = label;
        GestureText.Foreground = DimBrush;
        RawText.Text = "raw: —";
        Details.Text = "—";
        if (_lastShownGesture != null)
        {
            _lastShownGesture = null;
            Log(label);
        }
    }

    /// <summary>Timer: detects a stopped tracker (no frame for 300 ms) and updates the counters.</summary>
    private void RefreshStatus()
    {
        var receiver = _receiver;
        if (receiver == null) return;
        var latest = receiver.Latest;
        var now = DateTime.UtcNow;
        string age = latest == null ? "no frames yet" : $"last frame {(now - latest.ReceivedUtc).TotalMilliseconds:F0} ms ago";
        ReceiverState.Text = $"Listening on 127.0.0.1:{receiver.BoundPort} • {receiver.Received} frames • {receiver.Rejected} rejected • {age}";
        if (!GestureReceiver.IsFresh(latest, now))
        {
            CanvasHint.Text = latest == null ? "Waiting for the hand tracker…" : "Tracker stopped — no frames";
            ShowNoSignal("NO SIGNAL");
            Process(null, now);
        }
    }
}
