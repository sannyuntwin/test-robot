using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace SantaRobotStudio.App;

// A separate, non-executing flow editor. Taught joint targets are copied into
// steps so editing or deleting a library point cannot silently change a flow.
public sealed class PointFlowWindow : Window
{
    public sealed record FlowStep(string Kind, string Name, IReadOnlyList<double>? Joints, double Seconds)
    {
        public string Description => Kind == "Wait" ? $"Wait {Seconds:0.###} s" : $"Go (joint) → {Name}";
    }
    public sealed record FlowFile(int Version, string? Model, IReadOnlyList<FlowStep> Steps);
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly ObservableCollection<FlowStep> _steps = new();
    private readonly IReadOnlyList<PointRow> _library;
    private readonly string? _model;
    private readonly ListBox _flow = new() { MinHeight = 200, DisplayMemberPath = "Description" };
    private readonly ListBox _points = new() { DisplayMemberPath = "Name" };
    private readonly TextBox _delay = new() { Text = "0.5", Width = 70 };
    private readonly TextBlock _info = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Action<FlowStep[],string?> _saveDraft;
    public PointFlowWindow(IReadOnlyList<PointRow> library, string? model, FlowStep[] initial, Action<FlowStep[],string?> saveDraft)
    {
        _library = library; _model = model; _saveDraft = saveDraft;
        Title = "Santa Robot Studio — Point Flow"; Width = 900; Height = 650; MinWidth = 700; MinHeight = 450;
        Background = new SolidColorBrush(Color.FromRgb(17,24,39)); Foreground = Brushes.White;
        var root = new DockPanel { Margin = new Thickness(20) }; Content = root;
        var header = new StackPanel();
        header.Children.Add(new TextBlock { Text = "POINT FLOW / SEQUENCE DESIGNER", FontSize = 24, FontWeight = FontWeights.Bold, Foreground = Brushes.Orange });
        header.Children.Add(new TextBlock { Text = $"Model: {model ?? "unverified"} • Close designer to load draft into Run tab. Execution requires local authorization.", Margin = new Thickness(0,8,0,12) });
        DockPanel.SetDock(header,Dock.Top); root.Children.Add(header);
        DockPanel.SetDock(_info,Dock.Bottom); root.Children.Add(_info);
        var bar = new WrapPanel { Margin = new Thickness(0,8,0,8) };
        Add(bar,"Add selected point",AddPoint);
        bar.Children.Add(_delay); Add(bar,"Add wait (s)",AddWait);
        Add(bar,"Duplicate",Duplicate); Add(bar,"↑",()=>Move(-1)); Add(bar,"↓",()=>Move(1)); Add(bar,"Remove",Remove);
        Add(bar,"Validate",ValidateDraft); Add(bar,"Save JSON",Save); Add(bar,"Open JSON",Open); Add(bar,"Apply to Run",()=>{try{Validate(_steps.ToArray());Close();}catch(Exception ex){_info.Text=ex.Message;}});
        DockPanel.SetDock(bar,Dock.Top); root.Children.Add(bar);
        var grid = new Grid(); grid.ColumnDefinitions.Add(new ColumnDefinition()); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.6,GridUnitType.Star) });
        root.Children.Add(grid);
        var left = new DockPanel { Margin = new Thickness(0,0,10,0) };
        var right = new DockPanel();
        void Label(DockPanel panel,string s) { var t = new TextBlock { Text=s,FontWeight=FontWeights.Bold,Margin=new Thickness(0,0,0,6)}; DockPanel.SetDock(t,Dock.Top); panel.Children.Add(t); }
        Label(left,"TAUGHT POINT LIBRARY"); Label(right,"ORDERED FLOW • top to bottom");
        _points.ItemsSource = library; left.Children.Add(_points); _flow.ItemsSource = _steps; right.Children.Add(_flow);
        Grid.SetColumn(right,1); grid.Children.Add(left); grid.Children.Add(right);
        foreach(var step in initial) _steps.Add(step);
        _points.MouseDoubleClick += (_,_)=>AddPoint();
        Closed += (_,_)=>_saveDraft(_steps.ToArray(),_model);
        ShowCount();
    }
    private static void Add(Panel panel,string name,Action action)
    {
        var b=new Button {Content=name,Padding=new Thickness(10,6,10,6),Margin=new Thickness(3)};
        b.Click+=(_,_)=>{action();}; panel.Children.Add(b);
    }
    private void ShowCount()=>_info.Text=$"{_steps.Count} steps • snapshot targets; repeat points by adding them again.";
    private void Insert(FlowStep step)
    {
        if(_steps.Count>=1000){_info.Text="Maximum 1000 steps.";return;}
        int i=_flow.SelectedIndex+1; if(i==0)i=_steps.Count;
        _steps.Insert(i,step); _flow.SelectedIndex=i; ShowCount();
    }
    private void AddPoint()
    {
        if(_points.SelectedItem is PointRow p) Insert(new FlowStep("Go",p.Name,p.JointArray(),0));
        else _info.Text="Select a taught point first.";
    }
    private void AddWait()
    {
        if(!double.TryParse(_delay.Text,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out var s)||!double.IsFinite(s)||s<0.01||s>3600)
        { _info.Text="Wait must be 0.01–3600 seconds.";return; }
        Insert(new FlowStep("Wait","",null,s));
    }
    private void Duplicate(){if(_flow.SelectedItem is FlowStep s)Insert(s with {Joints=s.Joints?.ToArray()});}
    private void Move(int delta){int i=_flow.SelectedIndex,j=i+delta;if(i>=0&&j>=0&&j<_steps.Count){_steps.Move(i,j);_flow.SelectedIndex=j;}}
    private void Remove(){int i=_flow.SelectedIndex;if(i>=0){_steps.RemoveAt(i);_flow.SelectedIndex=Math.Min(i,_steps.Count-1);ShowCount();}}
    internal static void Validate(FlowStep[] steps)
    {
        if(steps.Length==0||steps.Length>1000)throw new FormatException("Flow must contain 1–1000 steps.");
        foreach(var s in steps)
        {
            if(s is null)throw new FormatException("Null step.");
            if(s.Kind=="Go" && !string.IsNullOrWhiteSpace(s.Name) && s.Joints is {Count:6} q && q.All(double.IsFinite) && s.Seconds==0)continue;
            if(s.Kind=="Wait" && s.Joints==null && double.IsFinite(s.Seconds)&&s.Seconds>=0.01&&s.Seconds<=3600)continue;
            throw new FormatException("Invalid flow step.");
        }
    }
    private void ValidateDraft(){try{Validate(_steps.ToArray());_info.Text="Flow structure valid. Physical paths and controller limits are not validated.";}catch(Exception e){_info.Text=e.Message;}}
    private void Save()
    {
        try{var steps=_steps.ToArray();Validate(steps);var d=new SaveFileDialog{Filter="Point flow JSON|*.json",FileName="point-flow.json"};if(d.ShowDialog(this)==true){File.WriteAllText(d.FileName,JsonSerializer.Serialize(new FlowFile(1,_model,steps),JsonOptions));_info.Text="Flow saved.";}}catch(Exception e){_info.Text=e.Message;}
    }
    private void Open()
    {
        try{var d=new OpenFileDialog{Filter="Point flow JSON|*.json"};if(d.ShowDialog(this)!=true)return;if(new FileInfo(d.FileName).Length>2_000_000)throw new FormatException("File too large.");var f=JsonSerializer.Deserialize<FlowFile>(File.ReadAllText(d.FileName))??throw new FormatException("Invalid file.");if(f.Version!=1||!string.Equals(f.Model,_model,StringComparison.OrdinalIgnoreCase))throw new FormatException("Flow model does not match this workspace.");Validate(f.Steps.ToArray());_steps.Clear();foreach(var s in f.Steps)_steps.Add(s);ShowCount();}catch(Exception e){_info.Text=e.Message;}
    }
}
