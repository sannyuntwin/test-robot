using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace SantaRobotStudio.App;

/// <summary>What a dialog is about; sets the header colour and icon.</summary>
internal enum DialogKind
{
    /// <summary>Robot motion or power: orange.</summary>
    Motion,
    /// <summary>Data change that can be undone or redone: blue.</summary>
    Question,
    /// <summary>Destructive change: red.</summary>
    Danger,
    /// <summary>Error report with a single OK button: red.</summary>
    Error,
}

/// <summary>
/// Themed modal dialog used instead of <see cref="MessageBox"/>. Like the safety confirmations it replaces,
/// the safe answer (Cancel/No) is the default: Enter and Esc both cancel, only a deliberate click or
/// Tab to the confirm button and Space confirms.
/// </summary>
internal sealed partial class AppDialog : Window
{
    private AppDialog(Window? owner, string title, string message, DialogKind kind, string? confirmText, string cancelText)
    {
        InitializeComponent();
        if (owner is { IsLoaded: true }) Owner = owner;
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;

        Title = title;
        TitleText.Text = title;
        AutomationProperties.SetName(this, title);

        var (accent, icon, iconFg) = kind switch
        {
            DialogKind.Motion => ((Brush)FindResource("AccentBrush"), "!", Brushes.Black),
            DialogKind.Question => (Rgb(0x25, 0x63, 0xEB), "?", Brushes.White),
            _ => ((Brush)FindResource("DangerBrush"), kind == DialogKind.Error ? "×" : "!", Brushes.White),
        };
        Header.BorderBrush = accent;
        IconBadge.Background = accent;
        IconText.Text = icon;
        IconText.Foreground = iconFg;

        if (confirmText == null)
        {
            ConfirmButton.Visibility = Visibility.Collapsed;
        }
        else
        {
            ConfirmButton.Content = confirmText;
            if (kind == DialogKind.Danger) ConfirmButton.Style = (Style)FindResource("DangerButton");
        }
        CancelButton.Content = cancelText;

        BuildBody(message);
        Loaded += (_, _) => CancelButton.Focus();
        if (Owner?.Content is UIElement backdrop) DimWhileOpen(backdrop);
    }

    /// <summary>Blurs and darkens the owner window's content until this dialog closes.</summary>
    private void DimWhileOpen(UIElement backdrop)
    {
        var previousEffect = backdrop.Effect;
        backdrop.Effect = new BlurEffect { Radius = 6, RenderingBias = RenderingBias.Performance };

        // The adorner layer sits above the content, so the shade itself stays sharp.
        var layer = AdornerLayer.GetAdornerLayer(backdrop);
        var shade = layer == null ? null : new ShadeAdorner(backdrop);
        if (shade != null) layer!.Add(shade);

        Closed += (_, _) =>
        {
            backdrop.Effect = previousEffect;
            if (shade != null) layer!.Remove(shade);
        };
    }

    /// <summary>Semi-transparent dark layer drawn over the owner window.</summary>
    private sealed class ShadeAdorner(UIElement adorned) : Adorner(adorned)
    {
        private static readonly Brush Shade = Freeze(new SolidColorBrush(Color.FromArgb(0x8C, 0x02, 0x06, 0x17)));

        protected override void OnRender(DrawingContext drawingContext) =>
            drawingContext.DrawRectangle(Shade, null, new Rect(RenderSize));

        private static SolidColorBrush Freeze(SolidColorBrush brush)
        {
            brush.Freeze();
            return brush;
        }
    }

    /// <summary>Asks a yes/no question. Returns true only when the operator clicks <paramref name="confirmText"/>.</summary>
    public static bool Confirm(Window owner, string title, string message, string confirmText,
        DialogKind kind = DialogKind.Motion) =>
        new AppDialog(owner, title, message, kind, confirmText, "Cancel").ShowDialog() == true;

    /// <summary>Shows a message with a single OK button.</summary>
    public static void Show(Window? owner, string title, string message, DialogKind kind = DialogKind.Error) =>
        new AppDialog(owner, title, message, kind, null, "OK").ShowDialog();

    private void BuildBody(string message)
    {
        var lines = message.Replace("\r", "", StringComparison.Ordinal).Split('\n');
        var bullet = (Brush)FindResource("AccentTextBrush");
        var dim = (Brush)FindResource("DimBrush");
        bool first = true, gap = false;

        foreach (var raw in lines)
        {
            var line = raw.TrimEnd();
            if (line.Length == 0) { gap = !first; continue; }
            var top = first ? 0 : gap ? 10 : 3;
            gap = false;

            if (first)
            {
                Body.Children.Add(new TextBlock
                {
                    Text = line, FontSize = 15, FontWeight = FontWeights.SemiBold,
                    TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6),
                });
                first = false;
            }
            else if (line.StartsWith("• ", StringComparison.Ordinal))
            {
                var row = new DockPanel { Margin = new Thickness(4, top, 0, 0) };
                var dot = new TextBlock { Text = "•", Foreground = bullet, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 8, 0) };
                DockPanel.SetDock(dot, Dock.Left);
                row.Children.Add(dot);
                row.Children.Add(new TextBlock { Text = line[2..], TextWrapping = TextWrapping.Wrap });
                Body.Children.Add(row);
            }
            else
            {
                Body.Children.Add(new TextBlock
                {
                    Text = line, Foreground = dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 0),
                });
            }
        }
    }

    private static SolidColorBrush Rgb(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private void Confirm_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => DragMove();
}
