using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Pulse.Core.Pads;
using Pulse.Ui;

namespace Pulse.Pages;

/// <summary>
/// The Buttons card: a drawing of the controller. Each button shows the Xbox button games get from it; clicking one
/// opens the picker beside it.
/// </summary>
public sealed partial class ControllerPage
{
    const double CW = 600, CH = 330;
    /// <summary>The button being changed (its name from <see cref="PadMapper.Buttons"/>), or null.</summary>
    string _pick;

    /// <summary>Where each button sits on the drawing: centre, size, round or not.</summary>
    static readonly Dictionary<string, (double X, double Y, double W, double H, bool Round)> Spots = new()
    {
        ["L1"] = (128, 40, 74, 18, false), ["R1"] = (472, 40, 74, 18, false),
        ["Share"] = (196, 84, 16, 26, false), ["Options"] = (404, 84, 16, 26, false),
        ["Touchpad"] = (300, 104, 160, 64, false),
        ["Up"] = (134, 110, 24, 24, false), ["Down"] = (134, 162, 24, 24, false),
        ["Left"] = (108, 136, 24, 24, false), ["Right"] = (160, 136, 24, 24, false),
        ["Triangle"] = (466, 108, 30, 30, true), ["Cross"] = (466, 164, 30, 30, true),
        ["Square"] = (438, 136, 30, 30, true), ["Circle"] = (494, 136, 30, 30, true),
        ["L3"] = (214, 194, 48, 48, true), ["R3"] = (386, 194, 48, 48, true),
        ["PS"] = (300, 168, 26, 26, true), ["Mute"] = (300, 196, 26, 10, false),
    };

    static readonly string[] EdgeOnly = { "Fn left", "Fn right", "Left paddle", "Right paddle" };

    static string Glyph(string name) => name switch
    {
        "Cross" => "✕", "Circle" => "○", "Square" => "□", "Triangle" => "△",
        "Up" => "↑", "Down" => "↓", "Left" => "←", "Right" => "→",
        _ => name,
    };

    /// <summary>Xbox's own colours for its face buttons; everything else stays plain.</summary>
    static Color? XboxColor(string target) => target switch
    {
        "A" => Color.FromRgb(0x4C, 0xC2, 0x3F),
        "B" => Color.FromRgb(0xF0, 0x47, 0x4A),
        "X" => Color.FromRgb(0x3A, 0x8D, 0xFF),
        "Y" => Color.FromRgb(0xF5, 0xC5, 0x1C),
        _ => null,
    };

    static string ShortTarget(string t) => t switch
    {
        "Up" => "↑", "Down" => "↓", "Left" => "←", "Right" => "→",
        "Back" => "⧉", "Start" => "≡", "Guide" => "⊗", "None" => "–",
        _ => t,
    };

    static XButton Usual(string name) => PadMapper.Buttons.First(b => b.Name == name).Usual;

    void BuildButtons(PadProfile p)
    {
        _buttons.Children.Clear();
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var title = new StackPanel();
        title.Children.Add(new TextBlock { Style = Res<Style>("CardTitle"), Text = Loc.T("Buttons") });
        title.Children.Add(new TextBlock { Style = Res<Style>("Body"), FontSize = 12.5, Foreground = B("TextDimBrush"), Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap,
            Text = Loc.T("Each button shows what games get from it. Click one to change it (in this profile).") });
        head.Children.Add(title);
        if (p.Remap.Count > 0)
        {
            var reset = Ghost("Put every button back", () => { p.Remap.Clear(); Changed(); BuildButtons(p); });
            reset.Margin = new Thickness(12, 0, 0, 0);
            reset.VerticalAlignment = VerticalAlignment.Top;
            Grid.SetColumn(reset, 1);
            head.Children.Add(reset);
        }
        _buttons.Children.Add(head);

        var row = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(CW) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 240 });
        var left = new StackPanel();
        left.Children.Add(Drawing(p));
        left.Children.Add(BackButtons(p));
        row.Children.Add(left);
        var picker = Picker(p);
        Grid.SetColumn(picker, 2);
        row.Children.Add(picker);
        _buttons.Children.Add(row);
    }

    FrameworkElement Drawing(PadProfile p)
    {
        var c = new Canvas { Width = CW, Height = CH };
        // The body: two grips and the middle, like a DualShock 4 or DualSense from the front.
        c.Children.Add(new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 170 58 C 210 46 390 46 430 58 L 472 66 C 522 76 548 128 562 196 C 576 262 570 306 532 310 C 502 313 478 288 454 252 L 428 222 L 172 222 L 146 252 C 122 288 98 313 68 310 C 30 306 24 262 38 196 C 52 128 78 76 128 66 Z"),
            Fill = B("Surface2Brush"), Stroke = B("BorderBrush"), StrokeThickness = 1.5,
        });
        // Triggers stay triggers (their pull is passed through as it is): drawn for reference, not clickable.
        foreach (var (x, label) in new[] { (128.0, "L2 → LT"), (472.0, "R2 → RT") })
        {
            var t = new Border { Width = 74, Height = 18, CornerRadius = new CornerRadius(9, 9, 4, 4), Background = B("SurfaceBrush"), BorderBrush = B("BorderBrush"), BorderThickness = new Thickness(1), Opacity = 0.7,
                ToolTip = Loc.T("Triggers stay triggers"), Child = new TextBlock { Text = label, FontSize = 10, Foreground = B("TextFaintBrush"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            Canvas.SetLeft(t, x - 37); Canvas.SetTop(t, 10);
            c.Children.Add(t);
        }
        // Thumbstick wells under the sticks.
        foreach (var x in new[] { 214.0, 386.0 })
        {
            var well = new Ellipse { Width = 62, Height = 62, Fill = B("SurfaceBrush"), Opacity = 0.6 };
            Canvas.SetLeft(well, x - 31); Canvas.SetTop(well, 194 - 31);
            c.Children.Add(well);
        }
        foreach (var (name, spot) in Spots) c.Children.Add(Spot(p, name, spot));
        return c;
    }

    /// <summary>One clickable button on the drawing, showing what games get from it.</summary>
    FrameworkElement Spot(PadProfile p, string name, (double X, double Y, double W, double H, bool Round) s)
    {
        string target = PadMapper.TargetOf(p, name, Usual(name));
        bool changed = p.Remap.ContainsKey(name);
        bool picked = _pick == name;
        var color = XboxColor(target);
        var label = new TextBlock
        {
            Text = name == "Touchpad" ? Loc.T("Touchpad") + "  →  " + ShortTarget(target) : ShortTarget(target),
            FontSize = name == "Touchpad" ? 12 : s.W < 20 || s.H < 14 ? 9 : 12.5, FontWeight = FontWeights.Bold,
            Foreground = color is { } col ? new SolidColorBrush(col) : B(target == "None" ? "TextFaintBrush" : "TextBrush"),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        // Share and Options are thin: their label sits above them instead.
        bool outside = name is "Share" or "Options" or "Mute";
        var b = new Border
        {
            Width = s.W, Height = s.H,
            CornerRadius = new CornerRadius(s.Round ? s.W / 2 : name is "L1" or "R1" ? 9 : name == "Touchpad" ? 10 : 5),
            Background = B(picked ? "AccentSoftBrush" : "SurfaceBrush"),
            BorderBrush = B(picked ? "AccentBrush" : changed ? "AccentLineBrush" : "BorderBrush"),
            BorderThickness = new Thickness(picked ? 2 : changed ? 1.5 : 1),
            Cursor = Cursors.Hand,
            ToolTip = Loc.F("{0}: games get {1}", Loc.T(name), Loc.T(target)),
            Child = outside ? null : label,
        };
        b.MouseEnter += (_, _) => { if (_pick != name) b.Background = B("SurfaceHoverBrush"); };
        b.MouseLeave += (_, _) => { if (_pick != name) b.Background = B("SurfaceBrush"); };
        b.MouseLeftButtonUp += (_, _) => { _pick = _pick == name ? null : name; BuildButtons(p); };
        Canvas.SetLeft(b, s.X - s.W / 2);
        Canvas.SetTop(b, s.Y - s.H / 2);
        if (!outside) return b;

        var wrap = new Canvas();
        wrap.Children.Add(b);
        label.FontSize = 10.5;
        var tag = new Border { Child = label, Width = 40, Cursor = Cursors.Hand };
        tag.MouseLeftButtonUp += (_, _) => { _pick = _pick == name ? null : name; BuildButtons(p); };
        Canvas.SetLeft(tag, s.X - 20);
        Canvas.SetTop(tag, name == "Mute" ? s.Y + 7 : s.Y - s.H / 2 - 17);
        wrap.Children.Add(tag);
        return wrap;
    }

    /// <summary>The DualSense Edge's Fn buttons and back paddles (on its back, so as a row under the drawing).</summary>
    FrameworkElement BackButtons(PadProfile p)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        sp.Children.Add(new TextBlock { Text = Loc.T("DualSense Edge: Fn buttons and back paddles"), FontSize = 11.5, Foreground = B("TextFaintBrush"), Margin = new Thickness(0, 0, 0, 6) });
        var wp = new WrapPanel();
        foreach (var name in EdgeOnly)
        {
            string target = PadMapper.TargetOf(p, name, XButton.None);
            bool picked = _pick == name;
            var chip = new Border
            {
                CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 8, 6), Cursor = Cursors.Hand,
                Background = B(picked ? "AccentSoftBrush" : "SurfaceBrush"), BorderBrush = B(picked ? "AccentBrush" : p.Remap.ContainsKey(name) ? "AccentLineBrush" : "BorderBrush"),
                BorderThickness = new Thickness(picked ? 2 : 1),
            };
            var t = new StackPanel { Orientation = Orientation.Horizontal };
            t.Children.Add(new TextBlock { Text = Loc.T(name), FontSize = 12, Foreground = B("TextDimBrush") });
            t.Children.Add(new TextBlock { Text = "  →  " + ShortTarget(target), FontSize = 12, FontWeight = FontWeights.Bold,
                Foreground = XboxColor(target) is { } col ? new SolidColorBrush(col) : B(target == "None" ? "TextFaintBrush" : "TextBrush") });
            chip.Child = t;
            var n = name;
            chip.MouseLeftButtonUp += (_, _) => { _pick = _pick == n ? null : n; BuildButtons(p); };
            wp.Children.Add(chip);
        }
        sp.Children.Add(wp);
        return sp;
    }

    /// <summary>Beside the drawing: what the picked button sends, as Xbox buttons to choose from.</summary>
    FrameworkElement Picker(PadProfile p)
    {
        var box = new Border { Background = B("Surface2Brush"), CornerRadius = new CornerRadius(12), Padding = new Thickness(16), VerticalAlignment = VerticalAlignment.Top };
        var sp = new StackPanel();
        box.Child = sp;
        if (_pick == null)
        {
            sp.Children.Add(new TextBlock { Text = Loc.T("Pick a button"), FontSize = 14.5, FontWeight = FontWeights.SemiBold, Foreground = B("TextBrush") });
            sp.Children.Add(new TextBlock { Text = Loc.T("Click any button on the controller to choose what it does in games. Changed buttons get a purple edge."),
                FontSize = 12.5, Foreground = B("TextDimBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
            return box;
        }
        string name = _pick;
        var usual = PadMapper.Buttons.First(b => b.Name == name).Usual;
        string def = usual == XButton.None ? "None" : usual.ToString();
        string current = PadMapper.TargetOf(p, name, usual);

        var head = new StackPanel { Orientation = Orientation.Horizontal };
        head.Children.Add(new TextBlock { Text = Glyph(name), FontSize = 18, FontWeight = FontWeights.Bold, Foreground = B("TextBrush"), VerticalAlignment = VerticalAlignment.Center });
        if (Glyph(name) != name) head.Children.Add(new TextBlock { Text = "  " + Loc.T(name), FontSize = 14.5, FontWeight = FontWeights.SemiBold, Foreground = B("TextBrush"), VerticalAlignment = VerticalAlignment.Center });
        sp.Children.Add(head);
        sp.Children.Add(new TextBlock { Text = Loc.T("Games get:"), FontSize = 12, Foreground = B("TextDimBrush"), Margin = new Thickness(0, 10, 0, 8) });

        // Laid out like an Xbox controller's buttons: face, shoulders and triggers, sticks, menu buttons, d-pad.
        foreach (var group in new[] { new[] { "A", "B", "X", "Y" }, new[] { "LB", "RB", "LT", "RT" }, new[] { "LS", "RS", "Back", "Start", "Guide" }, new[] { "Up", "Down", "Left", "Right", "None" } })
        {
            var wp = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
            foreach (var t in group) wp.Children.Add(Target(p, name, def, t, current == t));
            sp.Children.Add(wp);
        }
        if (name == "Touchpad" && p.Touchpad != "click")
            sp.Children.Add(new TextBlock { Text = Loc.T("The touchpad is set to move the mouse or be off (under Touchpad above), so its press isn't sent to games."), FontSize = 11.5, Foreground = B("WarnBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
        var foot = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        foot.Children.Add(new TextBlock { Text = Loc.F("Usually: {0}", Loc.T(def)), FontSize = 11.5, Foreground = B("TextFaintBrush"), VerticalAlignment = VerticalAlignment.Center });
        if (current != def)
        {
            var back = Ghost("Put back", () => { p.Remap.Remove(name); Changed(); BuildButtons(p); });
            back.Margin = new Thickness(12, 0, 0, 0);
            foot.Children.Add(back);
        }
        sp.Children.Add(foot);
        return box;
    }

    FrameworkElement Target(PadProfile p, string name, string def, string t, bool on)
    {
        var color = XboxColor(t);
        bool face = color != null;
        var b = new Border
        {
            Width = face ? 38 : double.NaN, Height = face ? 38 : 30, MinWidth = 38,
            CornerRadius = new CornerRadius(face ? 19 : 8), Margin = new Thickness(0, 0, 6, 6), Padding = face ? new Thickness(0) : new Thickness(9, 0, 9, 0), Cursor = Cursors.Hand,
            Background = on ? (color is { } c1 ? new SolidColorBrush(c1) : B("AccentBrush")) : B("SurfaceBrush"),
            BorderBrush = color is { } c2 ? new SolidColorBrush(c2) : B(on ? "AccentBrush" : "BorderBrush"),
            BorderThickness = new Thickness(face ? 2 : 1),
            ToolTip = Loc.T(t),
            Child = new TextBlock
            {
                Text = t is "Back" or "Start" or "Guide" or "None" ? Loc.T(t) : ShortTarget(t), FontSize = face ? 15 : 12.5, FontWeight = FontWeights.Bold,
                Foreground = on ? (face ? Brushes.Black : B("OnAccentBrush")) : color is { } c3 ? new SolidColorBrush(c3) : B("TextBrush"),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            },
        };
        b.MouseEnter += (_, _) => { if (!on) b.Background = B("SurfaceHoverBrush"); };
        b.MouseLeave += (_, _) => { if (!on) b.Background = B("SurfaceBrush"); };
        b.MouseLeftButtonUp += (_, _) =>
        {
            if (t == def) p.Remap.Remove(name); else p.Remap[name] = t;
            Changed();
            BuildButtons(p);
        };
        return b;
    }
}
