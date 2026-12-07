using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Pulse.Core;
using Pulse.Core.Games;
using Pulse.Core.Reports;

namespace Pulse.Ui;

/// <summary>
/// A game's banner: its own art (Steam's wide picture when this PC has it, otherwise its colors with the cover standing
/// on the right), how your last game of it ran, a small trend of your recent games, and up to two buttons. Home shows
/// it for the game you played last; the Games page shows it at the top of every game.
/// </summary>
public sealed class GameBanner : Grid
{
    readonly Border _base = new() { CornerRadius = new CornerRadius(22) };
    readonly Border _art = new() { CornerRadius = new CornerRadius(22), Opacity = 0, RenderTransformOrigin = new Point(0.7, 0.5) };
    readonly Border _cover = new() { Width = 150, Height = 225, CornerRadius = new CornerRadius(12), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 56, 0), Visibility = Visibility.Collapsed, BorderBrush = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1) };
    readonly TextBlock _kicker = new() { FontSize = 13.5, FontWeight = FontWeights.Normal };
    readonly TextBlock _title = new() { FontSize = 44, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Left };
    readonly TextBlock _meta = new() { FontSize = 14, Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap, MaxWidth = 560, HorizontalAlignment = HorizontalAlignment.Left };
    readonly StackPanel _stats = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 18, 0, 0) };
    readonly StackPanel _buttons = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 22, 0, 0) };

    public GameBanner(double height = 320)
    {
        Height = height;
        Effect = (System.Windows.Media.Effects.Effect)Application.Current.TryFindResource("LiftShadow");
        Children.Add(_base);
        Children.Add(_art);
        _cover.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 40, ShadowDepth = 10, Direction = 270, Opacity = 0.6, Color = Colors.Black };
        Children.Add(_cover);
        // Readable text on any art: dark from the left, and a little from the bottom where the numbers sit.
        Children.Add(new Border
        {
            CornerRadius = new CornerRadius(22), IsHitTestVisible = false,
            Background = new LinearGradientBrush(new GradientStopCollection
            {
                new(Color.FromArgb(0xF5, 0x0B, 0x0B, 0x0E), 0), new(Color.FromArgb(0xD9, 0x0B, 0x0B, 0x0E), 0.34),
                new(Color.FromArgb(0x55, 0x0B, 0x0B, 0x0E), 0.62), new(Color.FromArgb(0x00, 0x0B, 0x0B, 0x0E), 0.9),
            }, new Point(0, 0), new Point(1, 0)),
        });
        Children.Add(new Border
        {
            CornerRadius = new CornerRadius(22), IsHitTestVisible = false,
            Background = new LinearGradientBrush(new GradientStopCollection { new(Color.FromArgb(0x00, 0x0B, 0x0B, 0x0E), 0.45), new(Color.FromArgb(0xB3, 0x0B, 0x0B, 0x0E), 1) }, new Point(0, 0), new Point(0, 1)),
        });
        Children.Add(new Border { CornerRadius = new CornerRadius(22), IsHitTestVisible = false, BorderThickness = new Thickness(1), BorderBrush = Res("EdgeBrush") });

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(44, 0, 44, 36) };
        _kicker.Foreground = Res("TextDimBrush");
        _title.Foreground = Res("TextBrush");
        _title.FontFamily = (FontFamily)Application.Current.TryFindResource("DisplayFont");
        _meta.Foreground = Res("TextDimBrush");
        text.Children.Add(_kicker);
        text.Children.Add(_title);
        text.Children.Add(_meta);
        text.Children.Add(_stats);
        text.Children.Add(_buttons);
        Children.Add(text);
    }

    static Brush Res(string key) => (Brush)Application.Current.TryFindResource(key) ?? Brushes.Gray;

    /// <summary>Your sessions of this game, newest first.</summary>
    public static List<PlaySession> SessionsOf(KnownGame g, string name) =>
        (TweakEngine.State.Report?.Sessions ?? new()).Where(s => s.Minutes >= 2 && (string.Equals(s.Game, name, StringComparison.OrdinalIgnoreCase) || (g != null && g.IsNamed(s.Game))))
            .OrderByDescending(s => s.End).ToList();

    /// <summary>Fills the banner for a game. <paramref name="kicker"/> is the small line above the name.</summary>
    public void Show(GameItem item, string name, string kicker, IList<PlaySession> sessions)
    {
        _kicker.Text = kicker;
        _title.Text = name;
        var last = sessions.FirstOrDefault();
        var week = sessions.Where(s => s.Start >= DateTime.Now.AddDays(-7)).Sum(s => s.Minutes);
        _meta.Text = last == null
            ? Loc.T("Play it with Vanta running and how it ran shows up here: frame rate, 1% lows and hitches.")
            : Loc.F("Last played {0}, for {1}.", Ago(last.End), Duration(last.Minutes)) + (week >= 30 ? " " + Loc.F("{0} this week.", Duration(week)) : "");

        _stats.Children.Clear();
        if (last != null && last.HasFps)
        {
            _stats.Children.Add(Chip(Count(last.AvgFps, 0), Loc.T("average FPS")));
            _stats.Children.Add(Chip(Count(last.Low1, 90), Loc.T("1% low")));
            var (word, brush) = Feel(last);
            var feel = new StackPanel { Orientation = Orientation.Horizontal };
            feel.Children.Add(new Ellipse { Width = 9, Height = 9, Fill = Res(brush), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 8, 0) });
            feel.Children.Add(Value(Loc.T(word)));
            _stats.Children.Add(Chip(feel, Loc.T("how it felt")));
            var trend = sessions.Where(s => s.HasFps).Take(10).Reverse().ToList();
            if (trend.Count >= 3) _stats.Children.Add(Chip(Trend(trend), Loc.F("your last {0} games", trend.Count)));
            _stats.Visibility = Visibility.Visible;
        }
        else if (last != null) { _stats.Children.Add(Chip(Value(Duration(last.Minutes)), Loc.T("played"))); _stats.Visibility = Visibility.Visible; }
        else _stats.Visibility = Visibility.Collapsed;

        // Art
        _base.Background = item?.Tint ?? Res("CardFill");
        _cover.Visibility = Visibility.Collapsed;
        var wide = item == null ? null : GameArt.Hero(item.Game);
        if (wide != null)
        {
            _art.Background = new ImageBrush(wide) { Stretch = Stretch.UniformToFill, AlignmentX = AlignmentX.Right, AlignmentY = AlignmentY.Top };
            var zoom = new ScaleTransform(1.06, 1.06);
            _art.RenderTransform = zoom;
            _art.BeginAnimation(OpacityProperty, Motion.FromTo(0, 1, 700, Motion.Out));
            zoom.BeginAnimation(ScaleTransform.ScaleXProperty, Motion.FromTo(1.06, 1, 1600));
            zoom.BeginAnimation(ScaleTransform.ScaleYProperty, Motion.FromTo(1.06, 1, 1600));
        }
        else
        {
            _art.Background = null;
            var cover = item?.CoverImage ?? GameArt.Bundled(name);
            if (cover != null)
            {
                // The cover, large and soft behind everything, and standing sharp on the right.
                _art.Background = new ImageBrush(cover) { Stretch = Stretch.UniformToFill, Opacity = 0.35, AlignmentY = AlignmentY.Center };
                _art.BeginAnimation(OpacityProperty, Motion.FromTo(0, 1, 500, Motion.Out));
                _cover.Background = new ImageBrush(cover) { Stretch = Stretch.UniformToFill };
                _cover.Visibility = Visibility.Visible;
                var lift = new TranslateTransform();
                _cover.RenderTransform = new TransformGroup { Children = { new RotateTransform(4), lift } };
                _cover.BeginAnimation(OpacityProperty, Motion.FromTo(0, 1, 400, Motion.Out, 120));
                lift.BeginAnimation(TranslateTransform.YProperty, Motion.FromTo(40, 0, 900, Motion.Snap, 120));
            }
        }
    }

    /// <summary>Removes the buttons; add them again with <see cref="AddButton"/>.</summary>
    public void ClearButtons() => _buttons.Children.Clear();

    public Button AddButton(string text, bool primary, Action click)
    {
        var b = new Button
        {
            Style = (Style)Application.Current.TryFindResource(primary ? "PrimaryButton" : "GhostButton"),
            Content = text, Padding = new Thickness(primary ? 22 : 18, 11, primary ? 22 : 18, 11), FontSize = 14,
            Margin = new Thickness(_buttons.Children.Count > 0 ? 10 : 0, 0, 0, 0),
        };
        b.Click += (_, _) => click();
        _buttons.Children.Add(b);
        return b;
    }

    /// <summary>A plain word for how smooth a game was: from its hitches when they were counted, else its 1% low.</summary>
    public static (string Word, string Brush) Feel(PlaySession s)
    {
        // One rule everywhere: the word never disagrees with the stutter count shown next to it.
        if (s.HitchesCounted && s.Stutters == 0) return ("Smooth", "GoodBrush");
        if (s.HitchesCounted && s.FrameSeconds <= 120) return s.Stutters <= 2 ? ("Smooth", "GoodBrush") : ("Some stutter", "WarnBrush");
        if (s.HitchesCounted && s.FrameSeconds > 120)
        {
            double per10 = s.StuttersPer10;
            // A hitch every minute or so goes unnoticed in play; several a minute is what feels choppy.
            return per10 < 12 ? ("Smooth", "GoodBrush") : per10 < 40 ? ("Some stutter", "WarnBrush") : ("Choppy", "BadBrush");
        }
        // Older sessions (their 1% low included loading screens): only call it choppy when even that is very low.
        double ratio = s.AvgFps > 0 ? s.Low1 / s.AvgFps : 0;
        return ratio >= 0.4 || s.Low1 >= 60 ? ("Smooth", "GoodBrush") : ratio >= 0.2 || s.Low1 >= 30 ? ("Some stutter", "WarnBrush") : ("Choppy", "BadBrush");
    }

    UIElement Chip(UIElement value, string label)
    {
        var sp = new StackPanel();
        sp.Children.Add(value);
        sp.Children.Add(new TextBlock { Text = label, FontSize = 11.5, Foreground = Res("TextDimBrush"), Margin = new Thickness(0, 3, 0, 0) });
        return new Border
        {
            Child = sp, Padding = new Thickness(14, 9, 16, 9), Margin = new Thickness(0, 0, 8, 0), CornerRadius = new CornerRadius(12),
            Background = new SolidColorBrush(Color.FromArgb(0x8C, 0x0B, 0x0B, 0x0E)), BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF)),
        };
    }

    TextBlock Value(string text) => new()
    {
        Text = text, FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = Res("TextBrush"),
        FontFamily = (FontFamily)Application.Current.TryFindResource("DisplayFont"),
    };

    TextBlock Count(double value, double delay)
    {
        var t = Value("0");
        Motion.CountUp(t, value, "0", 1100, 250 + delay);
        return t;
    }

    /// <summary>Average FPS of the last games as a line, with the 1% lows as a fainter line under it.</summary>
    UIElement Trend(List<PlaySession> s)
    {
        const double w = 110, h = 26;
        double max = s.Max(x => x.AvgFps), min = Math.Min(s.Min(x => x.Low1), max * 0.5);
        double Y(double v) => h - 2 - (v - min) / Math.Max(1, max - min) * (h - 4);
        Polyline Line(Func<PlaySession, double> pick, string brush, double opacity)
        {
            var pl = new Polyline { Stroke = Res(brush), StrokeThickness = 2, Opacity = opacity, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            for (int i = 0; i < s.Count; i++) pl.Points.Add(new Point(i * (w / (s.Count - 1)), Y(pick(s[i]))));
            return pl;
        }
        var c = new Canvas { Width = w, Height = h, Margin = new Thickness(0, 3, 0, 0) };
        c.Children.Add(Line(x => x.Low1, "TextDimBrush", 0.6));
        c.Children.Add(Line(x => x.AvgFps, "AccentBrush", 1));
        return c;
    }

    public static string Ago(DateTime when)
    {
        var d = DateTime.Now - when;
        if (d.TotalMinutes < 60) return Loc.T("just now");
        if (d.TotalHours < 24) return Loc.F("{0} h ago", (int)d.TotalHours);
        if (d.TotalDays < 2) return Loc.T("yesterday");
        return Loc.F("{0} days ago", (int)d.TotalDays);
    }

    public static string Duration(double minutes) => minutes < 60 ? Loc.F("{0} min", (int)Math.Round(minutes)) : Loc.F("{0} h {1} min", (int)(minutes / 60), (int)Math.Round(minutes % 60));
}
