using System.Text.Json;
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
    const double CW = 600;
    /// <summary>The button being changed (its name from <see cref="PadMapper.Buttons"/>), or null.</summary>
    string _pick;

    /// <summary>Where each button sits on the drawing: centre, size, round or not.</summary>
    /// <summary>The drawing being shown: "ps5" or "xbox" (null: PS5).</summary>
    string _layout;

    /// <summary>One drawing from <see cref="PadArt"/>: a PS5 or Xbox controller.</summary>
    sealed record Layout(string Key, string Name, bool Edge, bool Xbox, bool HasMute, JsonElement Art, JsonElement Spots);

    static JsonDocument _art;
    static Layout[] _layouts;

    /// <summary>
    /// The drawings, read once from PadArt (made by kit/padart/gen.py; the web preview draws from the same file). On
    /// the Xbox drawing each PlayStation button sits where its Xbox twin is: Cross on A's spot, Share on View.
    /// </summary>
    static Layout[] Layouts => _layouts ??= Load();

    static Layout[] Load()
    {
        _art = JsonDocument.Parse(PadArt.Json);
        return _art.RootElement.GetProperty("layouts").EnumerateArray().Select(l => new Layout(
            l.GetProperty("key").GetString(), l.GetProperty("name").GetString(),
            l.TryGetProperty("edge", out var e) && e.GetBoolean(), l.TryGetProperty("xbox", out var x) && x.GetBoolean(),
            l.GetProperty("spots").TryGetProperty("Mute", out _), l.GetProperty("art"), l.GetProperty("spots"))).ToArray();
    }

    /// <summary>What to call a button on the Xbox drawing.</summary>
    static readonly Dictionary<string, string> XboxNames = new()
    {
        ["Cross"] = "A button", ["Circle"] = "B button", ["Square"] = "X button", ["Triangle"] = "Y button", ["L1"] = "LB", ["R1"] = "RB",
        ["L3"] = "Left stick press", ["R3"] = "Right stick press", ["Share"] = "View", ["Options"] = "Menu", ["PS"] = "Xbox button", ["Touchpad"] = "Share button",
        ["Up"] = "D-pad up", ["Down"] = "D-pad down", ["Left"] = "D-pad left", ["Right"] = "D-pad right",
    };

    Layout Current()
    {
        if (_layout == null)
        {
            // PlayStation controllers (a DualShock 4 too: same buttons) start on the PS5 drawing.
            _layout = "ps5";
        }
        return Layouts.FirstOrDefault(l => l.Key == _layout) ?? Layouts[0];
    }

    static readonly Brush Edge = new SolidColorBrush(Color.FromArgb(41, 255, 255, 255));
    static readonly Brush ChangedEdge = new SolidColorBrush(Color.FromRgb(0xa5, 0x8b, 0xff));
    static readonly Brush PickedEdge = new SolidColorBrush(Color.FromRgb(0xb9, 0xa4, 0xff));
    static readonly Dictionary<string, Brush> Gradients = new();

    /// <summary>"#RRGGBB" or "#RRGGBBAA" (the web's order) → a colour.</summary>
    static Color Hex(string h)
    {
        uint v = Convert.ToUInt32(h[1..], 16);
        return h.Length == 9 ? Color.FromArgb((byte)v, (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8)) : Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
    }

    /// <summary>A paint from the art: a colour, "g:name" for one of its gradients, or "light" for the lightbar's colour.</summary>
    static Brush Paint(string v, Color light)
    {
        if (string.IsNullOrEmpty(v)) return null;
        if (v == "light") return new SolidColorBrush(light);
        if (v == "lightCore") return new SolidColorBrush(Color.FromRgb((byte)((light.R + 255) / 2), (byte)((light.G + 255) / 2), (byte)((light.B + 255) / 2)));
        if (!v.StartsWith("g:")) return new SolidColorBrush(Hex(v));
        string id = v[2..];
        if (Gradients.TryGetValue(id, out var cached)) return cached;
        var g = _art.RootElement.GetProperty("g").GetProperty(id);
        GradientBrush b = g.GetProperty("k").GetString() == "l"
            ? new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) }
            : new RadialGradientBrush
            {
                Center = new Point(g.GetProperty("cx").GetDouble(), g.GetProperty("cy").GetDouble()),
                GradientOrigin = new Point(g.GetProperty("cx").GetDouble(), g.GetProperty("cy").GetDouble()),
                RadiusX = g.GetProperty("r").GetDouble(), RadiusY = g.GetProperty("r").GetDouble(),
            };
        foreach (var stop in g.GetProperty("s").EnumerateArray()) b.GradientStops.Add(new GradientStop(Hex(stop[1].GetString()), stop[0].GetDouble()));
        b.Freeze();
        return Gradients[id] = b;
    }

    static System.Windows.Media.Effects.Effect Fx(string name) => name switch
    {
        "drop" => new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 26, ShadowDepth = 10, Direction = 270, Opacity = 0.55, Color = Colors.Black },
        "lift" => new System.Windows.Media.Effects.DropShadowEffect { ShadowDepth = 1.6, Direction = 270, BlurRadius = 4, Color = Colors.Black, Opacity = 0.7 },
        "glow" => new System.Windows.Media.Effects.BlurEffect { Radius = 7 },
        _ => null,
    };

    static string Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    static double Num(JsonElement e, string name, double fallback) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : fallback;

    /// <summary>One piece of art: a path, a line or a word. Not clickable.</summary>
    static UIElement Piece(JsonElement a, Color light)
    {
        if (a.TryGetProperty("t", out var t))
            return Label(t.GetString(), Num(a, "x", 0), Num(a, "y", 0), Num(a, "size", 10), new SolidColorBrush(Hex(Str(a, "ink"))), FontWeights.SemiBold);
        Shape s;
        if (a.TryGetProperty("line", out var ln))
            s = new Line { X1 = ln[0].GetDouble(), Y1 = ln[1].GetDouble(), X2 = ln[2].GetDouble(), Y2 = ln[3].GetDouble(), Stroke = Paint(Str(a, "f"), light),
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeThickness = Num(a, "sw", 1) };
        else
            s = new System.Windows.Shapes.Path { Data = Geometry.Parse(Str(a, "d")), Fill = Paint(Str(a, "f"), light), Stroke = Paint(Str(a, "st"), light), StrokeThickness = Num(a, "sw", 1) };
        s.Opacity = Num(a, "o", 1);
        if (Str(a, "fx") is { } fx) s.Effect = Fx(fx);
        if (Str(a, "tip") is { } tip) s.ToolTip = Loc.T(tip); else s.IsHitTestVisible = false;
        return s;
    }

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
        var l = Current();
        if (_pick == "Mute" && !l.HasMute || EdgeOnly.Contains(_pick) && !l.Edge) _pick = null;
        var left = new StackPanel();
        // Which controller to draw: PS5 or Xbox (the same buttons, drawn where they are on each).
        var switcher = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        foreach (var each in Layouts)
        {
            var chip = new RadioButton { Style = Res<Style>("Chip"), Content = each.Name, GroupName = "pad-layout", IsChecked = each == l, Margin = new Thickness(0, 0, 6, 0) };
            var key = each.Key;
            chip.Checked += (_, _) => { if (_layout == key) return; _layout = key; Dispatcher.BeginInvoke(() => BuildButtons(p)); };
            switcher.Children.Add(chip);
        }
        left.Children.Add(switcher);
        left.Children.Add(Drawing(p, l));
        if (l.Edge) left.Children.Add(BackButtons(p));
        row.Children.Add(left);
        var picker = Picker(p);
        Grid.SetColumn(picker, 2);
        row.Children.Add(picker);
        _buttons.Children.Add(row);
    }

    FrameworkElement Drawing(PadProfile p, Layout l)
    {
        double w = _art.RootElement.GetProperty("w").GetDouble(), h = _art.RootElement.GetProperty("h").GetDouble();
        var c = new Canvas { Width = w, Height = h };
        // The light strips and lightbar take this profile's lightbar colour (purple when it's off).
        var light = PadProfile.Color(p.Light) is { } lc && (lc.R | lc.G | lc.B) != 0 ? Color.FromRgb(lc.R, lc.G, lc.B) : Color.FromRgb(0x8b, 0x6c, 0xff);
        foreach (var a in l.Art.EnumerateArray()) c.Children.Add(Piece(a, light));
        foreach (var spot in l.Spots.EnumerateObject()) Spot(c, p, l, spot.Name, spot.Value, light);
        // On its own near-black panel, as the drawings were made against.
        return Str(_art.RootElement, "bg") is { } bg
            ? new Border { Background = new SolidColorBrush(Hex(bg)), CornerRadius = new CornerRadius(16), Child = c, HorizontalAlignment = HorizontalAlignment.Left }
            : c;
    }

    static void Put(Canvas c, FrameworkElement e, double cx, double cy)
    {
        Canvas.SetLeft(e, cx - e.Width / 2);
        Canvas.SetTop(e, cy - e.Height / 2);
        c.Children.Add(e);
    }

    static TextBlock Label(string text, double cx, double cy, double size, Brush color, FontWeight? weight = null)
    {
        var t = new TextBlock { Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Bold, Foreground = color, Width = 200, TextAlignment = TextAlignment.Center, IsHitTestVisible = false };
        Canvas.SetLeft(t, cx - 100);
        Canvas.SetTop(t, cy - size * 0.68);
        return t;
    }

    /// <summary>One clickable button on the drawing, showing what games get from it.</summary>
    void Spot(Canvas c, PadProfile p, Layout l, string name, JsonElement s, Color light)
    {
        string target = PadMapper.TargetOf(p, name, Usual(name));
        bool changed = p.Remap.ContainsKey(name), picked = _pick == name;
        var fill = Paint(Str(s, "f"), light);
        var hover = Paint(Str(s, "hv"), light) ?? fill;
        // Its own edge: the button's ("st"), none ("edge": "none"), or the drawing's usual fine edge.
        Brush plain = Str(s, "edge") == "none" ? Brushes.Transparent : Paint(Str(s, "st") ?? Str(_art.RootElement, "edge"), light) ?? Edge;
        var shape = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(Str(s, "d")), Fill = fill, Cursor = Cursors.Hand,
            Stroke = picked ? PickedEdge : changed ? ChangedEdge : plain, StrokeThickness = picked ? 2.6 : changed ? 1.8 : Num(s, "sw", 1.2),
            Effect = picked ? new System.Windows.Media.Effects.DropShadowEffect { ShadowDepth = 0, BlurRadius = 16, Color = Color.FromRgb(0x8b, 0x6c, 0xff), Opacity = 1 } : null,
        };
        string shown = l.Xbox && XboxNames.TryGetValue(name, out var xn) ? xn : name;
        shape.ToolTip = Loc.F("{0}: games get {1}", Loc.T(shown), Loc.T(target));
        shape.MouseEnter += (_, _) => shape.Fill = hover;
        shape.MouseLeave += (_, _) => shape.Fill = fill;
        shape.MouseLeftButtonUp += (_, _) => { _pick = _pick == name ? null : name; BuildButtons(p); };
        c.Children.Add(shape);
        // What games get shows on the button (or beside it for the small ones) once it's changed, or while it's picked;
        // Mute says nothing while it does nothing. The button's own marking (a symbol, a letter) steps aside for it.
        bool quiet = s.TryGetProperty("quiet", out var q) && q.GetBoolean() && target == "None";
        bool label = !quiet && !(Str(_art.RootElement, "labels") == "changed" && !changed && !picked);
        // Buttons with their own marking (a PlayStation symbol, an Xbox letter) keep it; once remapped, a small badge at
        // their corner says what games get instead.
        bool badge = s.TryGetProperty("bx", out _);
        if (badge) label = changed;
        if (s.TryGetProperty("extra", out var extra))
            foreach (var a in extra.EnumerateArray())
                if (badge || !(label && a.TryGetProperty("icon", out var ic) && ic.GetBoolean())) c.Children.Add(Piece(a, light));
        if (!label) return;
        if (badge)
        {
            var ink = XboxColor(target) is { } bc ? new SolidColorBrush(bc) : target == "None" ? new SolidColorBrush(Color.FromRgb(0x8d, 0x87, 0xab)) : new SolidColorBrush(Color.FromRgb(0xf1, 0xee, 0xfc));
            var pill = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0x0d, 0x0d, 0x10)), BorderBrush = ChangedEdge, BorderThickness = new Thickness(1.2),
                CornerRadius = new CornerRadius(8), Padding = new Thickness(5, 0, 5, 1), IsHitTestVisible = false,
                Child = new TextBlock { Text = "→ " + ShortTarget(target), FontSize = 10, FontWeight = FontWeights.Bold, Foreground = ink },
            };
            pill.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(pill, Num(s, "bx", 0) - pill.DesiredSize.Width / 2);
            Canvas.SetTop(pill, Num(s, "by", 0) - pill.DesiredSize.Height / 2);
            c.Children.Add(pill);
            return;
        }
        double lx = Num(s, "lx", 0), ly = Num(s, "ly", 0);
        string text = s.TryGetProperty("touch", out _) ? Loc.T("Touchpad") + "  →  " + ShortTarget(target) : ShortTarget(target);
        Brush color = XboxColor(target) is { } col ? new SolidColorBrush(col)
            : target == "None" ? new SolidColorBrush(Color.FromRgb(0x8d, 0x87, 0xab))
            : new SolidColorBrush(Hex(Str(s, "ink") ?? Str(_art.RootElement, "ink") ?? "#f1eefc"));
        c.Children.Add(Label(text, lx, ly, Num(s, "size", 12.5), color));
        if (s.TryGetProperty("out", out var o) && o.GetBoolean())
        {
            // The label is clickable too (the button itself is small).
            var hit = new Rectangle { Width = 36, Height = 16, Fill = Brushes.Transparent, Cursor = Cursors.Hand };
            hit.MouseLeftButtonUp += (_, _) => { _pick = _pick == name ? null : name; BuildButtons(p); };
            Put(c, hit, lx, ly);
        }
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
        if (Current().Xbox && XboxNames.TryGetValue(name, out var xboxName))
        {
            sp.Children.Add(new TextBlock { Text = Loc.T(xboxName), FontSize = 14.5, FontWeight = FontWeights.SemiBold, Foreground = B("TextBrush") });
            sp.Children.Add(new TextBlock { Text = Loc.F("{0} on a PlayStation controller", Loc.T(name)), FontSize = 12, Foreground = B("TextDimBrush"), Margin = new Thickness(0, 2, 0, 0) });
        }
        else
        {
            head.Children.Add(new TextBlock { Text = Glyph(name), FontSize = 18, FontWeight = FontWeights.Bold, Foreground = B("TextBrush"), VerticalAlignment = VerticalAlignment.Center });
            if (Glyph(name) != name) head.Children.Add(new TextBlock { Text = "  " + Loc.T(name), FontSize = 14.5, FontWeight = FontWeights.SemiBold, Foreground = B("TextBrush"), VerticalAlignment = VerticalAlignment.Center });
            sp.Children.Add(head);
        }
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
