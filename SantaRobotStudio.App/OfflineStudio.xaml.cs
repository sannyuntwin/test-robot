using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using SantaRobotStudio.Core;

namespace SantaRobotStudio.App;

// _play is disposed in the finally block of the playback that created it; Closed cancels it.
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "Disposed when playback ends.")]
public partial class OfflineStudio : Window
{
    public sealed class Point
    {
        public string Name { get; set; } = "P";
        public double J1 { get; set; }
        public double J2 { get; set; }
        public double J3 { get; set; }
        public double J4 { get; set; }
        public double J5 { get; set; }
        public double J6 { get; set; }
        public double Seconds { get; set; } = 2;
        public double[] Values() => [J1,J2,J3,J4,J5,J6];
    }
    public sealed record Axis(string Name, double Value);
    private readonly ObservableCollection<Point> _points = [];
    private CancellationTokenSource? _play;
    public OfflineStudio()
    {
        InitializeComponent();
        ModelPicker.ItemsSource = C8Profile.Models;
        ModelPicker.SelectedIndex = 0;
        ModelPicker.SelectionChanged += (_, _) => { Preview.SetModel(Profile); if (_play == null) Render(new double[6]); };
        Points.ItemsSource = _points;
        Preview.SetModel(Profile);
        Render(new double[6]);
        Closed += (_, _) => _play?.Cancel();
    }
    private double[] _current = new double[6];
    private void Render(double[] values)
    {
        _current = (double[])values.Clone();
        Axes.ItemsSource = values.Select((v,i) => new Axis($"J{i+1}",v)).ToArray();
        Preview.RenderPose(values);
        var tcp=PreviewKinematics.Forward(values,Profile);
        FkInfo.Text=FormattableString.Invariant($"Standard arm TCP (mm): {tcp.X:F1}, {tcp.Y:F1}, {tcp.Z:F1}")+
            (PreviewKinematics.FloorWarning(values,Profile)?" | FLOOR WARNING":" | floor check only");
    }
    private void CartesianMinus_Click(object s,RoutedEventArgs e)=>CartesianJog(-10);
    private void CartesianPlus_Click(object s,RoutedEventArgs e)=>CartesianJog(10);
    private void CartesianJog(float delta)
    {
        if(_play!=null)return;
        var target=PreviewKinematics.Forward(_current,Profile);
        switch(CartesianAxis.SelectedIndex){case 0:target.X+=delta;break;case 1:target.Y+=delta;break;case 2:target.Z+=delta;break;default:return;}
        if(PreviewKinematics.TryInverse(target,_current,Profile,out var q))
        {Render(q);Info.Text="Position-only IK preview.";}
        else Info.Text="No preview solution found.";
    }
    private void SelectPose_Click(object s,RoutedEventArgs e)
    {
        if(_play!=null || Points.SelectedItem is not Point p)return;
        try{Snapshot();Profile.Validate(p.Values());Render(p.Values());Info.Text="Selected point preview only.";}
        catch(Exception ex){Info.Text=ex.Message;}
    }
    private void JogMinus_Click(object s,RoutedEventArgs e)=>Jog(-5);
    private void JogPlus_Click(object s,RoutedEventArgs e)=>Jog(5);
    private void Jog(double delta)
    {
        if(_play!=null || JogAxis.SelectedIndex<0)return;
        var v=(double[])_current.Clone();
        int i=JogAxis.SelectedIndex;
        var range=Profile.Limits[i];
        v[i]=Math.Clamp(v[i]+delta,range.Minimum,range.Maximum);
        Render(v);
        Info.Text="SIMULATION ONLY — no physical motion.";
    }
    private void Capture_Click(object s,RoutedEventArgs e)
    {
        if(_play!=null)return;
        var v=_current;
        _points.Add(new Point {Name=$"P{_points.Count+1}",J1=v[0],J2=v[1],J3=v[2],J4=v[3],J5=v[4],J6=v[5]});
    }
    private void Add_Click(object s, RoutedEventArgs e) =>
        _points.Add(new Point { Name = $"P{_points.Count+1}" });
    private void Remove_Click(object s, RoutedEventArgs e)
    { if (Points.SelectedItem is Point p) _points.Remove(p); }
    private Point[] Snapshot()
    {
        if (!Points.CommitEdit(DataGridEditingUnit.Cell,true) ||
            !Points.CommitEdit(DataGridEditingUnit.Row,true))
            throw new FormatException("Correct invalid grid values.");
        var json = JsonSerializer.Serialize(_points);
        var result = JsonSerializer.Deserialize<Point[]>(json) ?? [];
        Validate(result);
        return result;
    }
    private C8Profile Profile => (C8Profile)ModelPicker.SelectedItem;
    private void Validate(Point[] items)
    {
        if (items.Length > 1000 || items.Any(p => p == null ||
            string.IsNullOrWhiteSpace(p.Name) ||
            !double.IsFinite(p.Seconds) || p.Seconds < 0.1 || p.Seconds > 60 ||
            p.Values().Any(v => !double.IsFinite(v) || Math.Abs(v) > 720)))
            throw new FormatException("Invalid point, duration, or preview angle.");
        foreach (var p in items) Profile.Validate(p.Values());
    }
    private void Save_Click(object s, RoutedEventArgs e)
    {
        try {
            var items = Snapshot();
            var d = new SaveFileDialog { Filter="JSON workspace|*.json", FileName="robot-workspace.json" };
            if (d.ShowDialog(this)==true) {
                File.WriteAllText(d.FileName,JsonSerializer.Serialize(items,MainWindow.IndentedJson));
                Info.Text="Workspace saved.";
            }
        } catch(Exception ex){ Info.Text=ex.Message; }
    }
    private void Open_Click(object s, RoutedEventArgs e)
    {
        try {
            var d = new OpenFileDialog { Filter="JSON workspace|*.json" };
            if(d.ShowDialog(this)!=true) return;
            if(new FileInfo(d.FileName).Length > 2_000_000) throw new FormatException("File too large.");
            var items=JsonSerializer.Deserialize<Point[]>(File.ReadAllText(d.FileName)) ?? [];
            Validate(items);
            _points.Clear(); foreach(var p in items) _points.Add(p);
            Info.Text="Workspace loaded.";
        } catch(Exception ex){Info.Text=ex.Message;}
    }
    private async void Play_Click(object s, RoutedEventArgs e)
    {
        if(_play!=null) return;
        try {
            var items=Snapshot(); if(items.Length==0) {Info.Text="Add points first."; return;}
            _play=new CancellationTokenSource();
            ModelPicker.IsEnabled=false;
            var from=items[0].Values(); Render(from);
            foreach(var p in items.Skip(1)) {
                var to=p.Values(); var clock=System.Diagnostics.Stopwatch.StartNew();
                while(true) {
                    _play.Token.ThrowIfCancellationRequested();
                    double t=Math.Min(1,clock.Elapsed.TotalSeconds/p.Seconds);
                    Render(from.Zip(to,(a,b)=>a+(b-a)*t).ToArray());
                    Info.Text=$"SIMULATION ONLY: {p.Name} {t:P0}";
                    if(t>=1) break;
                    await Task.Delay(40,_play.Token);
                }
                from=to;
            }
            Info.Text="Offline preview complete.";
        } catch(OperationCanceledException){Info.Text="Preview stopped.";}
          catch(Exception ex){Info.Text=ex.Message;}
        finally {_play?.Dispose();_play=null;ModelPicker.IsEnabled=true;}
    }
    private void Stop_Click(object s,RoutedEventArgs e)=>_play?.Cancel();
}
