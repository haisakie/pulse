using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Pulse.Ui;

/// <summary>
/// The first time you share a link: the name Discord shows above your clips (like Medal shows who clipped it), or
/// Anonymous. Asked once; it can be changed any time on the Clips page.
/// </summary>
public static class LinkNameDialog
{
    /// <summary>The name chosen ("" for Anonymous), or null when closed without choosing.</summary>
    public static Task<string> Ask(string current = null)
    {
        var done = new TaskCompletionSource<string>();
        var app = Application.Current;
        Brush R(string k) => (Brush)app.FindResource(k);

        var box = new TextBox
        {
            Text = current ?? "", MaxLength = 32, FontSize = 16, Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 18, 0, 0),
            Background = new SolidColorBrush(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF)), Foreground = R("TextBrush"), CaretBrush = R("AccentBrush"),
            BorderBrush = R("AccentLineBrush"), BorderThickness = new Thickness(1.5),
        };
        var use = new Button { Content = Loc.T("Use this name"), Style = (Style)app.FindResource("PrimaryButton"), Margin = new Thickness(0, 0, 10, 0), IsDefault = true };
        var anon = new Button { Content = Loc.T("Stay anonymous"), Style = (Style)app.FindResource("GhostButton") };
        var body = new StackPanel { Margin = new Thickness(28, 24, 28, 26) };
        body.Children.Add(new TextBlock { Text = Loc.T("Your name on links"), FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = R("TextBrush") });
        body.Children.Add(new TextBlock
        {
            Text = Loc.T("Discord shows this above your clips, like Medal shows who clipped it. Pick a username, or stay anonymous. You can change it any time on the Clips page."),
            TextWrapping = TextWrapping.Wrap, FontSize = 13.5, Foreground = R("TextDimBrush"), Margin = new Thickness(0, 8, 0, 0), LineHeight = 20,
        });
        body.Children.Add(box);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 20, 0, 0) };
        row.Children.Add(use); row.Children.Add(anon);
        body.Children.Add(row);

        var win = new Window
        {
            Owner = app.MainWindow, WindowStartupLocation = WindowStartupLocation.CenterOwner, SizeToContent = SizeToContent.Height, Width = 460,
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false,
            FontFamily = (FontFamily)app.FindResource("UiFont"),
            Content = new Border
            {
                CornerRadius = new CornerRadius(16), Background = (Brush)app.FindResource("CardFill"), BorderBrush = R("AccentLineBrush"), BorderThickness = new Thickness(1),
                Child = body,
            },
        };
        string answer = null;
        void Use() { var n = box.Text.Trim(); if (n.Length == 0) { box.Focus(); return; } answer = n; win.Close(); }
        use.Click += (_, _) => Use();
        anon.Click += (_, _) => { answer = ""; win.Close(); };
        win.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) win.Close(); };
        win.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        win.Closed += (_, _) => done.TrySetResult(answer);
        win.Show();
        return done.Task;
    }
}
