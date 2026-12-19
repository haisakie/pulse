using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Pulse.Pages;

namespace Pulse.Ui;

/// <summary>
/// The standard states every page uses (the redesign): loading is a skeleton in the shape of what's coming plus one
/// line saying what's happening; empty is one sentence and one useful action; an error says what went wrong and offers
/// to try again; a status always has a word and an icon, never colour alone.
/// </summary>
public static class States
{
    static Brush B(string key) => (Brush)Application.Current.FindResource(key);

    /// <summary>A grey block in the shape of content that's still loading. It breathes gently (at a low frame rate)
    /// while motion is on; it's removed when the content arrives.</summary>
    public static Border Skeleton(double height, double width = double.NaN, double radius = 10)
    {
        var b = new Border { Height = height, Width = width, CornerRadius = new CornerRadius(radius), Background = B("Surface2Brush"), HorizontalAlignment = double.IsNaN(width) ? HorizontalAlignment.Stretch : HorizontalAlignment.Left };
        if (Motion.Enabled)
            b.BeginAnimation(UIElement.OpacityProperty, Motion.Idle(new DoubleAnimation(0.55, 1, TimeSpan.FromSeconds(0.9)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase() }, 15));
        return b;
    }

    /// <summary>Skeleton lines plus one line saying what's happening.</summary>
    public static FrameworkElement Loading(string what, params double[] heights)
    {
        var sp = new StackPanel();
        foreach (var h in heights.Length == 0 ? new[] { 20.0, 14, 14 } : heights)
            sp.Children.Add(Skeleton(h).Also(x => x.Margin = new Thickness(0, 0, 0, 8)));
        sp.Children.Add(new TextBlock { Text = what, FontSize = 13, Foreground = B("TextDimBrush"), Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap });
        return sp;
    }

    /// <summary>One sentence and one useful action.</summary>
    public static FrameworkElement Empty(string sentence, string action = null, Action onClick = null, bool primary = true)
    {
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = sentence, FontSize = 15, Foreground = B("TextDimBrush"), TextWrapping = TextWrapping.Wrap, LineHeight = 22 });
        if (action != null && onClick != null)
        {
            var btn = new Button { Style = (Style)Application.Current.FindResource(primary ? "PrimaryButton" : "GhostButton"), Content = action, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) };
            btn.Click += (_, _) => onClick();
            sp.Children.Add(btn);
        }
        return sp;
    }

    /// <summary>What went wrong, in one line, and a way to try again.</summary>
    public static FrameworkElement Error(string sentence, Action retry = null)
    {
        var sp = new StackPanel();
        sp.Children.Add(Status(StatusKind.Bad, sentence));
        if (retry != null)
        {
            var btn = new Button { Style = (Style)Application.Current.FindResource("GhostButton"), Content = Loc.T("Try again"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) };
            btn.Click += (_, _) => retry();
            sp.Children.Add(btn);
        }
        return sp;
    }

    public enum StatusKind { Good, Warn, Bad, Info }

    /// <summary>A status as an icon and words in its colour: green good, amber warning, red problem.</summary>
    public static FrameworkElement Status(StatusKind kind, string words, double size = 13)
    {
        var (brush, glyph) = kind switch
        {
            StatusKind.Good => ("GoodBrush", "\uE73E"),    // check
            StatusKind.Warn => ("WarnBrush", "\uE7BA"),    // warning
            StatusKind.Bad => ("BadBrush", "\uE711"),      // cross
            _ => ("InfoBrush", "\uE946"),                  // info
        };
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        sp.Children.Add(new TextBlock { Text = glyph, FontFamily = (FontFamily)Application.Current.FindResource("IconFont"), FontSize = size, Foreground = B(brush), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 8, 0) });
        sp.Children.Add(new TextBlock { Text = words, FontSize = size, FontWeight = FontWeights.SemiBold, Foreground = B(brush), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
        return sp;
    }
}
