using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;
using SantaRobotStudio.Epson;

namespace SantaRobotStudio.App;

public partial class CommissioningWindow : Window
{
    private readonly Func<Task<(EpsonStatus Status,EpsonPose Pose,bool? Motor)>> _read;
    private EpsonPose? _last;
    private readonly List<EpsonPose> _points=[];
    private readonly List<string> _plan=[];
    private bool _busy;
    public CommissioningWindow(Func<Task<(EpsonStatus,EpsonPose,bool?)>> read)
    {InitializeComponent();_read=read;}
    private async void Read_Click(object s,RoutedEventArgs e)
    {
        if(_busy)return;_busy=true;_last=null;
        State.Text="Reading...";Pose.Text="No current snapshot";
        try{
            var (status,pose,motor)=await _read();
            _last=pose;
            State.Text=$"Ready {status.Ready} | Auto {status.Auto} | Error {status.ErrorCode:D4} | Motor {(motor.HasValue?(motor.Value?"ON":"OFF"):"unknown")}";
            Pose.Text=FormattableString.Invariant($"XYZ {pose.X:F3}, {pose.Y:F3}, {pose.Z:F3} | UVW {pose.U:F3}, {pose.V:F3}, {pose.W:F3}\nJoints {pose.J1:F3}, {pose.J2:F3}, {pose.J3:F3}, {pose.J4:F3}, {pose.J5:F3}, {pose.J6:F3}");
            Info.Text="Actual snapshot received at "+DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        }catch(Exception ex){State.Text="Unavailable: "+ex.Message;}
        finally{_busy=false;}
    }
    private void Plan_Click(object s,RoutedEventArgs e)
    {var action=((Button)s).Tag.ToString()!;_plan.Add(action);Info.Text="Planned only: "+action;}
    private void Jog_Click(object s,RoutedEventArgs e)
    {var axis=((ComboBoxItem)Axis.SelectedItem).Content.ToString();var sign=((Button)s).Tag;var action=$"Review incremental {axis} {sign} step";_plan.Add(action);Info.Text=action+" (no motion)";}
    private void Capture_Click(object s,RoutedEventArgs e)
    {if(_last==null){Info.Text="Read actual pose first.";return;}_points.Add(_last);Points.Items.Add(FormattableString.Invariant($"P{_points.Count}: {_last.X:F3}, {_last.Y:F3}, {_last.Z:F3}"));_last=null;Info.Text="Snapshot recorded; read again for another point.";}
    private void Sequence_Click(object s,RoutedEventArgs e)
    {if(_points.Count==0){Info.Text="Capture points first.";return;}_plan.Add($"Review sequence of {_points.Count} snapshots");Info.Text="Sequence review plan prepared; not executable.";}
    private void Clear_Click(object s,RoutedEventArgs e)
    {_plan.Clear();_points.Clear();Points.Items.Clear();_last=null;Info.Text="Plan cleared.";}
    private void Export_Click(object s,RoutedEventArgs e)
    {try{var d=new SaveFileDialog{Filter="Review JSON|*.json",FileName="commissioning-review.json"};if(d.ShowDialog(this)==true){File.WriteAllText(d.FileName,JsonSerializer.Serialize(new{Purpose="Review only - not executable",Created=DateTimeOffset.Now,Actions=_plan,Points=_points},MainWindow.IndentedJson));Info.Text="Review plan exported.";}}catch(Exception ex){Info.Text=ex.Message;}}
}
