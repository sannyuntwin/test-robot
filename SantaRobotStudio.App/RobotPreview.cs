using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using SantaRobotStudio.Core;

namespace SantaRobotStudio.App;

/// <summary>
/// Standard 6-axis view driven by <see cref="PreviewKinematics"/>.
/// Link lengths follow the selected model. Not a calibrated C8.
/// </summary>
public sealed class RobotPreview : UserControl
{
    private static readonly Color[] JointColors =
    [
        Color.FromRgb(0xFB, 0x92, 0x3C),
        Color.FromRgb(0x38, 0xBD, 0xF8),
        Color.FromRgb(0xA7, 0x8B, 0xFA),
        Color.FromRgb(0x34, 0xD3, 0x99),
        Color.FromRgb(0xFB, 0xBF, 0x24),
        Color.FromRgb(0xF4, 0x72, 0xB6)
    ];

    private readonly Model3DGroup _robot = new();
    private readonly Model3DGroup _trail = new();
    private readonly PerspectiveCamera _camera;
    private readonly TextBlock _readout;
    private readonly Border _hud;
    private bool _showReadout = true;
    private readonly Border _frame;
    private readonly List<Point3D> _trailPoints = [];
    private C8Profile? _profile;
    private bool IsCx7 => string.Equals(_profile?.Name, "CX7-A901", StringComparison.OrdinalIgnoreCase);
    private double[] _pose = new double[6];
    private string? _caption;
    private Point3D _tcp = new(0, 0, 1.2);
    private Point _lastMouse;
    private bool _orbiting;
    private bool _panning;
    private double _yaw = 0.85;
    private double _pitch = 0.42;
    private double _distance = 5.2;
    private Vector3D _target = new(0.7, 0, 0.4);

    public RobotPreview()
    {
        _camera = new PerspectiveCamera
        {
            FieldOfView = 34,
            NearPlaneDistance = 0.05,
            FarPlaneDistance = 80,
            UpDirection = new Vector3D(0, 0, 1)
        };

        var scene = new Model3DGroup();
        scene.Children.Add(new AmbientLight(Color.FromRgb(0x5B, 0x6B, 0x80)));
        scene.Children.Add(new DirectionalLight(Colors.White, new Vector3D(-0.6, 0.8, -1)));
        scene.Children.Add(new DirectionalLight(Color.FromRgb(0x93, 0xC5, 0xFD), new Vector3D(1, -0.4, -0.3)));
        scene.Children.Add(new DirectionalLight(Color.FromRgb(0xFB, 0x92, 0x3C), new Vector3D(-0.2, -1, -0.4)));
        scene.Children.Add(_robot);
        scene.Children.Add(_trail);
        AddStage(scene);

        var viewport = new Viewport3D { Camera = _camera, ClipToBounds = true };
        viewport.Children.Add(new ModelVisual3D { Content = scene });

        _readout = new TextBlock
        {
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.FromRgb(0xE2, 0xE8, 0xF0)),
            LineHeight = 16
        };

        _hud = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xC0, 0x0B, 0x12, 0x20)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x33, 0x41, 0x55)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 8, 10, 8),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(10),
            IsHitTestVisible = false,
            Child = _readout
        };

        var views = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(10)
        };
        views.Children.Add(ViewButton("Iso", () => SetView(0.85, 0.42, _distance)));
        views.Children.Add(ViewButton("Front", () => SetView(0, 0.16, _distance)));
        views.Children.Add(ViewButton("Side", () => SetView(Math.PI / 2, 0.2, _distance)));
        views.Children.Add(ViewButton("Top", () => SetView(0.4, 1.25, _distance * 1.15)));
        views.Children.Add(ViewButton("Frame", FrameArm));

        var hint = new TextBlock
        {
            Text = "Drag to orbit   ·   right-drag to pan   ·   wheel to zoom",
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromRgb(0x64, 0x74, 0x8B)),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(12, 0, 0, 10),
            IsHitTestVisible = false
        };

        var root = new Grid();
        root.Children.Add(viewport);
        root.Children.Add(_hud);
        root.Children.Add(hint);
        root.Children.Add(views);

        _frame = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0x07, 0x0D, 0x18)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x33, 0x41, 0x55)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            ClipToBounds = true,
            Child = root
        };
        Content = _frame;

        MouseLeftButtonDown += (_, e) => BeginDrag(e, orbit: true);
        MouseRightButtonDown += (_, e) => BeginDrag(e, orbit: false);
        MouseLeftButtonUp += (_, _) => EndDrag();
        MouseRightButtonUp += (_, _) => EndDrag();
        MouseMove += OnMouseMove;
        LostMouseCapture += (_, _) => { _orbiting = false; _panning = false; };
        MouseWheel += OnWheel;
        MouseDoubleClick += (_, _) => SetView(0.85, 0.42, _distance);

        ApplyCamera();
        ShowStandby();
    }

    /// <summary>
    /// Show the position/joint box over the 3D view. Turn off where the same numbers are already
    /// shown next to the view; a floor warning is still shown.
    /// </summary>
    public bool ShowReadout
    {
        get => _showReadout;
        set { _showReadout = value; RenderPose(_pose, _caption); }
    }

    /// <summary>Scales the arm to <paramref name="profile"/> (null: generic arm) and redraws the last pose.</summary>
    public void SetModel(C8Profile? profile)
    {
        _profile = profile;
        double reach = PreviewKinematics.LinkLengths(profile).Skip(1).Sum() / 1000.0;
        if (IsCx7)
        {
            _target = new Vector3D(reach * 0.22, 0, 0.55);
            _distance = Math.Clamp(reach * 2.35, 2.5, 5.5);
            _yaw = -0.65;
            _pitch = 0.22;
        }
        else
        {
            _target = new Vector3D(reach * 0.3, 0, 0.6);
            _distance = Math.Clamp(reach * 3.15, 3.4, 8);
            _yaw = 0.85;
            _pitch = 0.42;
        }
        ApplyCamera();
        RenderPose(_pose, _caption);
    }

    public void ShowStandby()
    {
        _trailPoints.Clear();
        RenderPose(new double[6], "Standby — waiting for a live position");
    }

    public void RenderPose(double[] q, string? worldLine = null)
    {
        if (q.Length != 6 || q.Any(v => !double.IsFinite(v))) return;
        _pose = (double[])q.Clone();
        _caption = worldLine;

        _robot.Children.Clear();

        var frames = PreviewKinematics.Frames(q, _profile);
        var points = new Point3D[7];
        for (int i = 0; i < 6; i++) points[i] = ToPoint(frames[i].Translation);
        points[6] = ToPoint(frames[6].Translation);
        double scale = Math.Clamp(PreviewKinematics.LinkLengths(_profile).Skip(1).Sum() / 1680.0, 0.5, 1.35);

        if (IsCx7)
            RenderCx7(points, frames);
        else
            RenderGeneric(points, frames, scale);

        var tcp = points[6];
        _tcp = tcp;
        if (!IsCx7)
            Add(SphereMesh(0.028 * scale), Translate(tcp), Metal(Colors.White, 40));
        RememberTrail(tcp);

        bool floor = false;
        try { floor = PreviewKinematics.FloorWarning(q, _profile); }
        catch (ArgumentException) { }

        var tcpPreview = PreviewKinematics.Forward(q, _profile);
        var joints = string.Join("\n", Enumerable.Range(0, 6).Select(i =>
            FormattableString.Invariant($"J{i + 1}  {q[i],7:F2}°")));
        var position = worldLine ?? FormattableString.Invariant(
            $"Preview TCP  {tcpPreview.X:F0}  {tcpPreview.Y:F0}  {tcpPreview.Z:F0} mm");
        _readout.Text = _showReadout
            ? position + "\n" + joints + (floor ? "\nFloor warning" : "")
            : "Floor warning";
        _hud.Visibility = _showReadout || floor ? Visibility.Visible : Visibility.Collapsed;
        _readout.Foreground = new SolidColorBrush(floor
            ? Color.FromRgb(0xFB, 0xBF, 0x24)
            : Color.FromRgb(0xE2, 0xE8, 0xF0));
        _frame.BorderBrush = new SolidColorBrush(floor
            ? Color.FromRgb(0xF5, 0x9E, 0x0B)
            : Color.FromRgb(0x33, 0x41, 0x55));
    }

    private void RenderGeneric(Point3D[] points, System.Numerics.Matrix4x4[] frames, double scale)
    {
        AddBase();
        for (int i = 0; i < 6; i++)
        {
            var color = JointColors[i];
            double radius = (0.058 - i * 0.005) * scale;
            var axis = System.Numerics.Vector3.TransformNormal(PreviewKinematics.JointAxes[i], frames[i]);
            var span = points[i + 1] - points[i];
            Add(AnnulusMesh(scale), AlignZ(new Vector3D(axis.X, axis.Y, axis.Z), points[i]), Metal(color, 18));
            Add(SphereMesh(radius + 0.012), Translate(points[i]), Metal(color, 28));
            double collar = Math.Min(0.045 * scale, Math.Max(0.01, span.Length * 0.22));
            Add(CylinderMesh(radius * 1.25, radius * 1.25, 0, collar), AlignZ(span, points[i]), Metal(color, 24));
            AddLink(points[i], points[i + 1], radius, scale, Metal(Color.FromRgb(0xCB, 0xD5, 0xE1), 55));
        }

        var approach = points[6] - points[5];
        var tool = AlignZ(approach, points[6]);
        Add(CylinderMesh(0.078 * scale, 0.078 * scale, -0.055 * scale, -0.02 * scale), tool, Metal(Color.FromRgb(0xE2, 0xE8, 0xF0), 70));
        Add(CylinderMesh(0.028 * scale, 0.012 * scale, -0.02 * scale, 0.045 * scale), tool, Metal(Color.FromRgb(0xF8, 0xFA, 0xFC), 80));
        AddAxes(tool, 0.22 * scale, 0.012 * scale);
    }

    /// <summary>
    /// Likeness of the CX7-A901 product shape. Joints still follow the illustrative chain.
    /// </summary>
    private void RenderCx7(Point3D[] points, System.Numerics.Matrix4x4[] frames)
    {
        var white = Metal(Color.FromRgb(0xF7, 0xF8, 0xFA), 80);
        var panel = Metal(Color.FromRgb(0xE2, 0xE8, 0xEE), 40);
        var blue = Metal(Color.FromRgb(0x2F, 0x6B, 0xFF), 55);
        var silver = Metal(Color.FromRgb(0xC5, 0xCD, 0xD6), 90);
        var dark = Metal(Color.FromRgb(0x2A, 0x31, 0x3C), 20);
        var yellow = Metal(Color.FromRgb(0xF6, 0xC1, 0x3A), 30);

        Add(CylinderMesh(0.19, 0.19, -0.03, 0.02), Matrix3D.Identity, white);
        Add(CylinderMesh(0.148, 0.142, 0.02, 0.27), Matrix3D.Identity, white);
        Add(CylinderMesh(0.132, 0.132, 0.27, 0.285), Matrix3D.Identity, panel);
        Add(CylinderMesh(0.108, 0.10, 0.285, Math.Max(0.34, points[1].Z - 0.04)), Matrix3D.Identity, white);
        Add(BoxMesh(0.055, 0.01, 0.012), Translate(new Point3D(0, -0.146, 0.145)), yellow);
        foreach (var (x, z) in new (double X, double Z)[] { (-0.055, 0.20), (0.055, 0.20), (-0.055, 0.09), (0.055, 0.09) })
            Add(SphereMesh(0.011), Translate(new Point3D(x, -0.148, z)), dark);

        double upper = Math.Max(0.12, (points[2] - points[1]).Length);
        double fore = Math.Max(0.10, (points[3] - points[2]).Length);
        AddHub(frames[1], 0.118, 0.07, white);
        // Upper arm runs along the J2 frame's local Z (upright at zero).
        AddBeam(frames[1], 0.07, upper - 0.12, 0.048, 0.072, white, alongZ: true);
        AddBeam(frames[1], 0.10, upper * 0.45, 0.05, 0.018, panel, 0, 0.056, alongZ: true);

        AddHub(frames[2], 0.105, 0.062, white);
        AddBeam(frames[2], 0.08, Math.Max(0.06, fore - 0.16), 0.04, 0.055, white);
        AddBeam(frames[2], 0.10, Math.Max(0.04, fore * 0.35), 0.042, 0.012, panel, 0, 0.046);

        Add(SphereMesh(0.062), Translate(points[3]), blue);
        double wrist = Math.Max(0.08, (points[6] - points[3]).Length);
        AddBeam(frames[3], -0.02, Math.Min(0.16, wrist * 0.72), 0.058, 0.064, blue);
        AddBeam(frames[3], 0.02, 0.055, 0.060, 0.008, white, 0.066, 0);
        AddBeam(frames[3], 0.085, 0.028, 0.018, 0.012, dark, 0.066, 0);

        var face = Matrix3D.Identity;
        face.Rotate(new Quaternion(new Vector3D(0, 1, 0), 90));
        face.Append(ToView(frames[6]));
        Add(CylinderMesh(0.058, 0.066, -0.012, 0.006), face, blue);
        Add(CylinderMesh(0.058, 0.058, 0.006, 0.02), face, silver);
        Add(CylinderMesh(0.016, 0.016, 0.016, 0.03), face, dark);
        for (int k = 0; k < 8; k++)
        {
            double a = k * Math.PI / 4;
            Add(SphereMesh(0.007), Translate(FramePoint(frames[6], 22, Math.Cos(a) * 40, Math.Sin(a) * 40)), dark);
        }

        var corner = Matrix3D.Identity;
        corner.Translate(new Vector3D(-1.45, -1.45, -0.15));
        AddAxes(corner, 0.32, 0.012);
    }

    private void AddHub(System.Numerics.Matrix4x4 frame, double radius, double halfWidth, MaterialGroup material)
    {
        var hub = Matrix3D.Identity;
        hub.Rotate(new Quaternion(new Vector3D(1, 0, 0), -90));
        hub.Append(ToView(frame));
        Add(CylinderMesh(radius, radius, -halfWidth, halfWidth), hub, material);
        Add(CylinderMesh(radius * 0.72, radius * 0.72, -halfWidth - 0.004, halfWidth + 0.004), hub, material);
    }

    private void AddBeam(System.Numerics.Matrix4x4 frame, double x0, double length, double halfY, double halfZ, MaterialGroup material, double yOffset = 0, double zOffset = 0, bool alongZ = false)
    {
        if (length <= 0.01) return;
        var local = Matrix3D.Identity;
        if (alongZ)
        {
            // Box already runs along +Z; the side offset goes to the back of the arm (-X).
            local.Translate(new Vector3D(-zOffset, yOffset, x0));
        }
        else
        {
            local.Rotate(new Quaternion(new Vector3D(0, 1, 0), 90));
            local.Translate(new Vector3D(x0, yOffset, zOffset));
        }
        local.Append(ToView(frame));
        Add(BoxMesh(halfZ, halfY, length), local, material);
    }

    private static Point3D FramePoint(System.Numerics.Matrix4x4 frame, double xMm, double yMm, double zMm)
    {
        var p = System.Numerics.Vector3.Transform(new System.Numerics.Vector3((float)xMm, (float)yMm, (float)zMm), frame);
        return new Point3D(p.X * 0.001, p.Y * 0.001, p.Z * 0.001);
    }

    private static Matrix3D ToView(System.Numerics.Matrix4x4 m) => new(
        m.M11, m.M12, m.M13, m.M14,
        m.M21, m.M22, m.M23, m.M24,
        m.M31, m.M32, m.M33, m.M34,
        m.M41 * 0.001, m.M42 * 0.001, m.M43 * 0.001, m.M44);

    private void AddBase()
    {
        var plate = Metal(Color.FromRgb(0x33, 0x41, 0x55), 12);
        var pedestal = Metal(Color.FromRgb(0x47, 0x55, 0x69), 30);
        Add(CylinderMesh(0.34, 0.36, -0.16, -0.1), Matrix3D.Identity, plate);
        Add(CylinderMesh(0.16, 0.18, -0.1, 0.02), Matrix3D.Identity, pedestal);
        var corner = Matrix3D.Identity;
        corner.Translate(new Vector3D(-1.45, -1.45, -0.15));
        AddAxes(corner, 0.32, 0.012);
    }

    private void AddStage(Model3DGroup scene)
    {
        var floor = new GeometryModel3D(CylinderMesh(2.15, 2.15, -0.17, -0.155),
            new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x11, 0x18, 0x28))))
        { BackMaterial = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x11, 0x18, 0x28))) };
        scene.Children.Add(floor);

        var minor = Metal(Color.FromRgb(0x1E, 0x29, 0x3B), 4);
        var major = Metal(Color.FromRgb(0x33, 0x41, 0x55), 6);
        for (int i = -8; i <= 8; i++)
        {
            double p = i * 0.25;
            var mat = i % 4 == 0 ? major : minor;
            double h = i % 4 == 0 ? 0.008 : 0.004;
            Add(BoxMesh(2.0, h, 0.004), Translate(new Point3D(0, p, -0.15)), mat, scene);
            Add(BoxMesh(h, 2.0, 0.004), Translate(new Point3D(p, 0, -0.15)), mat, scene);
        }
    }

    private void RememberTrail(Point3D tcp)
    {
        if (_trailPoints.Count > 0)
        {
            var last = _trailPoints[^1];
            var jump = (tcp - last).Length;
            if (jump < 0.015) return;
            if (jump > 0.85) _trailPoints.Clear();
        }
        _trailPoints.Add(tcp);
        if (_trailPoints.Count > 36) _trailPoints.RemoveAt(0);

        _trail.Children.Clear();
        var dot = SphereMesh(0.018);
        for (int i = 0; i < _trailPoints.Count; i++)
        {
            byte alpha = (byte)(70 + 180 * i / _trailPoints.Count);
            Add(dot, Translate(_trailPoints[i]),
                new DiffuseMaterial(new SolidColorBrush(Color.FromArgb(alpha, 0xFB, 0x92, 0x3C))), _trail);
        }
    }

    private void AddAxes(Matrix3D frame, double length, double radius)
    {
        var x = Matrix3D.Identity;
        x.Rotate(new Quaternion(new Vector3D(0, 1, 0), 90));
        x.Append(frame);
        Add(CylinderMesh(radius, radius * 0.2, 0, length), x, Metal(Color.FromRgb(0xF8, 0x71, 0x71), 30));
        var y = Matrix3D.Identity;
        y.Rotate(new Quaternion(new Vector3D(1, 0, 0), -90));
        y.Append(frame);
        Add(CylinderMesh(radius, radius * 0.2, 0, length), y, Metal(Color.FromRgb(0x4A, 0xDE, 0x80), 30));
        Add(CylinderMesh(radius, radius * 0.2, 0, length), frame, Metal(Color.FromRgb(0x60, 0xA5, 0xFA), 30));
    }

    private void FrameArm()
    {
        _target = new Vector3D(_tcp.X, _tcp.Y, Math.Max(0.35, _tcp.Z));
        ApplyCamera();
    }

    private void SetView(double yaw, double pitch, double distance)
    {
        _yaw = yaw;
        _pitch = pitch;
        _distance = distance;
        ApplyCamera();
    }

    private void BeginDrag(MouseButtonEventArgs e, bool orbit)
    {
        _lastMouse = e.GetPosition(this);
        _orbiting = orbit;
        _panning = !orbit;
        CaptureMouse();
        Cursor = orbit ? Cursors.SizeAll : Cursors.ScrollAll;
    }

    private void EndDrag()
    {
        _orbiting = false;
        _panning = false;
        ReleaseMouseCapture();
        Cursor = Cursors.Arrow;
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (!_orbiting && !_panning) return;
        var p = e.GetPosition(this);
        var dx = p.X - _lastMouse.X;
        var dy = p.Y - _lastMouse.Y;
        _lastMouse = p;
        if (_orbiting)
        {
            _yaw -= dx * 0.008;
            _pitch = Math.Clamp(_pitch - dy * 0.006, -0.2, 1.35);
        }
        else
        {
            var look = _camera.LookDirection;
            look.Normalize();
            var up = _camera.UpDirection;
            up.Normalize();
            var right = Vector3D.CrossProduct(look, up);
            right.Normalize();
            double pan = _distance * 0.0022;
            _target += right * (-dx * pan) + up * (dy * pan);
        }
        ApplyCamera();
    }

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        _distance = Math.Clamp(_distance * (e.Delta > 0 ? 0.9 : 1.1), 1.6, 22);
        ApplyCamera();
        e.Handled = true;
    }

    private void ApplyCamera()
    {
        double cp = Math.Cos(_pitch);
        var eye = new Point3D(
            _target.X + _distance * cp * Math.Sin(_yaw),
            _target.Y - _distance * cp * Math.Cos(_yaw),
            _target.Z + _distance * Math.Sin(_pitch));
        _camera.Position = eye;
        _camera.LookDirection = new Vector3D(_target.X - eye.X, _target.Y - eye.Y, _target.Z - eye.Z);
        _camera.UpDirection = new Vector3D(0, 0, 1);
    }

    private void Add(MeshGeometry3D mesh, Matrix3D transform, Material material, Model3DGroup? group = null)
    {
        var moved = new MeshGeometry3D();
        foreach (var p in mesh.Positions) moved.Positions.Add(transform.Transform(p));
        foreach (var i in mesh.TriangleIndices) moved.TriangleIndices.Add(i);
        (group ?? _robot).Children.Add(new GeometryModel3D(moved, material) { BackMaterial = material });
    }

    private static MaterialGroup Metal(Color color, double shine)
    {
        var group = new MaterialGroup();
        group.Children.Add(new DiffuseMaterial(new SolidColorBrush(color)));
        group.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromArgb(210, 255, 255, 255)), shine));
        return group;
    }

    private static Matrix3D Translate(Point3D p)
    {
        var m = Matrix3D.Identity;
        m.Translate(new Vector3D(p.X, p.Y, p.Z));
        return m;
    }

    private void AddLink(Point3D from, Point3D to, double radius, double scale, Material material)
    {
        var span = to - from;
        double len = span.Length;
        if (len < 0.03) return;
        double z0 = Math.Min(0.04 * scale, len * 0.2);
        double z1 = Math.Max(z0 + 0.01, len - 0.02 * scale);
        Add(CylinderMesh(radius, radius * 0.86, z0, z1), AlignZ(span, from), material);
    }

    private static Point3D ToPoint(System.Numerics.Vector3 p) => new(p.X * 0.001, p.Y * 0.001, p.Z * 0.001);

    private static Matrix3D AlignZ(Vector3D direction, Point3D origin)
    {
        var m = Matrix3D.Identity;
        if (direction.LengthSquared < 1e-8) direction = new Vector3D(0, 0, 1);
        direction.Normalize();
        var axis = Vector3D.CrossProduct(new Vector3D(0, 0, 1), direction);
        double dot = Math.Clamp(direction.Z, -1, 1);
        if (axis.LengthSquared < 1e-8)
        {
            if (dot < 0) m.Rotate(new Quaternion(new Vector3D(0, 1, 0), 180));
        }
        else
        {
            axis.Normalize();
            m.Rotate(new Quaternion(axis, Math.Acos(dot) * 180 / Math.PI));
        }
        m.Translate(new Vector3D(origin.X, origin.Y, origin.Z));
        return m;
    }

    private static MeshGeometry3D BoxMesh(double x, double y, double z)
    {
        var m = new MeshGeometry3D();
        Point3D[] p =
        [
            new(-x, -y, 0), new(x, -y, 0), new(x, y, 0), new(-x, y, 0),
            new(-x, -y, z), new(x, -y, z), new(x, y, z), new(-x, y, z)
        ];
        foreach (var v in p) m.Positions.Add(v);
        foreach (int n in new[] { 0, 2, 1, 0, 3, 2, 4, 5, 6, 4, 6, 7, 0, 1, 5, 0, 5, 4, 1, 2, 6, 1, 6, 5, 2, 3, 7, 2, 7, 6, 3, 0, 4, 3, 4, 7 })
            m.TriangleIndices.Add(n);
        return m;
    }

    private static MeshGeometry3D CylinderMesh(double r0, double r1, double z0, double z1, int n = 28)
    {
        var m = new MeshGeometry3D();
        for (int i = 0; i <= n; i++)
        {
            double a = i * Math.PI * 2 / n;
            double c = Math.Cos(a), s = Math.Sin(a);
            m.Positions.Add(new Point3D(c * r0, s * r0, z0));
            m.Positions.Add(new Point3D(c * r1, s * r1, z1));
        }
        for (int i = 0; i < n; i++)
        {
            int b = i * 2;
            m.TriangleIndices.Add(b); m.TriangleIndices.Add(b + 1); m.TriangleIndices.Add(b + 2);
            m.TriangleIndices.Add(b + 1); m.TriangleIndices.Add(b + 3); m.TriangleIndices.Add(b + 2);
        }
        int bottom = m.Positions.Count;
        m.Positions.Add(new Point3D(0, 0, z0));
        int top = m.Positions.Count;
        m.Positions.Add(new Point3D(0, 0, z1));
        for (int i = 0; i < n; i++)
        {
            int a = i * 2;
            int b = (i + 1) * 2;
            m.TriangleIndices.Add(bottom); m.TriangleIndices.Add(b); m.TriangleIndices.Add(a);
            m.TriangleIndices.Add(top); m.TriangleIndices.Add(a + 1); m.TriangleIndices.Add(b + 1);
        }
        return m;
    }

    private static MeshGeometry3D SphereMesh(double r, int lat = 12, int lon = 18)
    {
        var m = new MeshGeometry3D();
        for (int y = 0; y <= lat; y++)
        {
            double v = Math.PI * y / lat;
            for (int x = 0; x <= lon; x++)
            {
                double u = Math.PI * 2 * x / lon;
                m.Positions.Add(new Point3D(r * Math.Sin(v) * Math.Cos(u), r * Math.Sin(v) * Math.Sin(u), r * Math.Cos(v)));
            }
        }
        for (int y = 0; y < lat; y++)
        for (int x = 0; x < lon; x++)
        {
            int a = y * (lon + 1) + x;
            int b = a + lon + 1;
            m.TriangleIndices.Add(a); m.TriangleIndices.Add(a + 1); m.TriangleIndices.Add(b);
            m.TriangleIndices.Add(a + 1); m.TriangleIndices.Add(b + 1); m.TriangleIndices.Add(b);
        }
        return m;
    }

    private static MeshGeometry3D AnnulusMesh(double scale, int n = 32)
    {
        var m = new MeshGeometry3D();
        double inner = 0.09 * scale, outer = 0.125 * scale, half = 0.008 * scale;
        for (int i = 0; i <= n; i++)
        {
            double a = i * Math.PI * 2 / n;
            double c = Math.Cos(a), s = Math.Sin(a);
            m.Positions.Add(new Point3D(c * inner, s * inner, -half));
            m.Positions.Add(new Point3D(c * outer, s * outer, -half));
            m.Positions.Add(new Point3D(c * inner, s * inner, half));
            m.Positions.Add(new Point3D(c * outer, s * outer, half));
        }
        for (int i = 0; i < n; i++)
        {
            int a = i * 4;
            int b = a + 4;
            void Quad(int i0, int i1, int i2, int i3)
            {
                m.TriangleIndices.Add(i0); m.TriangleIndices.Add(i1); m.TriangleIndices.Add(i2);
                m.TriangleIndices.Add(i1); m.TriangleIndices.Add(i3); m.TriangleIndices.Add(i2);
            }
            Quad(a, a + 1, b, b + 1);
            Quad(a + 2, b + 2, a + 3, b + 3);
            Quad(a, b, a + 2, b + 2);
            Quad(a + 1, a + 3, b + 1, b + 3);
        }
        return m;
    }

    private static Button ViewButton(string label, Action click)
    {
        var button = new Button
        {
            Content = label,
            Margin = new Thickness(3, 0, 0, 0),
            Padding = new Thickness(8, 3, 8, 3),
            FontSize = 11,
            Background = new SolidColorBrush(Color.FromRgb(0x0F, 0x17, 0x2A)),
            Foreground = new SolidColorBrush(Color.FromRgb(0xE2, 0xE8, 0xF0)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x33, 0x41, 0x55))
        };
        button.Click += (_, _) => click();
        return button;
    }
}
