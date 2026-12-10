using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Pulse.Core;
using Pulse.Core.Pads;
using Pulse.Ui;

namespace Pulse.Pages;

/// <summary>
/// The Controller page: Vanta's own DS4Windows. PlayStation controllers as Xbox controllers, a live view of each one,
/// and profiles (sticks, triggers, buttons, touchpad, lightbar, rumble) that switch with the game.
/// </summary>
public sealed class ControllerPage : UserControl, IPage
{
    const string ViGEmPage = "https://github.com/nefarius/ViGEmBus/releases/latest";
    const string HidHidePage = "https://github.com/nefarius/HidHide/releases/latest";

    static PadSettings S => TweakEngine.State.Pads ??= new PadSettings();

    readonly StackPanel _root = new() { Margin = new Thickness(0, 6, 0, 40) };
    readonly StackPanel _driver = new(), _pads = new(), _profile = new(), _buttons = new();
    readonly CheckBox _xbox, _hide, _lowBattery;
    readonly DispatcherTimer _live;
    readonly Dictionary<string, LiveView> _views = new();
    string _padKeys = "";
    bool _loading;
    PadProfile _editing;

    public ControllerPage()
    {
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _root };
        _root.Children.Add(new TextBlock { Style = Res<Style>("H1"), Text = Loc.T("Controller") });
        _root.Children.Add(new TextBlock
        {
            Style = Res<Style>("Sub"), Margin = new Thickness(0, 6, 0, 0), MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left, TextWrapping = TextWrapping.Wrap,
            Text = Loc.T("Play any PC game with a PlayStation controller: Vanta shows it to games as an Xbox controller, with your own deadzones, buttons, lightbar and rumble, switched per game. Like DS4Windows, built in."),
        });

        // ── Xbox controller mode ──
        var mode = Card(out var modeSp);
        _xbox = Toggle(modeSp, "Play as an Xbox controller",
            "Games see an Xbox controller and show Xbox buttons. Works with DualShock 4, DualSense and DualSense Edge, over USB or Bluetooth.",
            () => S.XboxMode, v => { S.XboxMode = v; Save(); PadService.Sync(); ShowDriver(); });
        _hide = Toggle(modeSp, "Hide the real controller from games",
            "Stops games seeing it twice (as both a PlayStation and an Xbox controller). Only works while no other app, like Steam, has it open.",
            () => S.HideReal, v => { S.HideReal = v; Save(); PadService.Sync(); });
        _lowBattery = Toggle(modeSp, "Warn me when the battery is low",
            "A popup at 15%, once per charge.",
            () => S.LowBattery > 0, v => { S.LowBattery = v ? 15 : 0; Save(); });
        modeSp.Children.Add(_driver);
        _root.Children.Add(mode);

        // ── controllers ──
        var padsCard = Card(out var padsSp);
        padsSp.Children.Add(new TextBlock { Style = Res<Style>("CardTitle"), Text = Loc.T("Your controllers") });
        padsSp.Children.Add(_pads);
        _root.Children.Add(padsCard);

        // ── profile ──
        var prof = Card(out var profSp);
        profSp.Children.Add(_profile);
        _root.Children.Add(prof);

        var btn = Card(out var btnSp);
        btnSp.Children.Add(_buttons);
        _root.Children.Add(btn);

        _live = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
        _live.Tick += (_, _) => Tick();
        Loaded += (_, _) => { PadService.Changed += OnChanged; PadService.Hold(); _live.Start(); };
        Unloaded += (_, _) => { PadService.Changed -= OnChanged; _live.Stop(); PadService.Release(); };
    }

    T Res<T>(string key) where T : class => (T)FindResource(key);
    Brush B(string key) => Res<Brush>(key);
    static void Save() => TweakEngine.Save();

    public void OnShown(object parameter)
    {
        S.Normalize();
        _editing ??= PadService.Active ?? S.Default;
        _loading = true;
        _xbox.IsChecked = S.XboxMode;
        _hide.IsChecked = S.HideReal;
        _lowBattery.IsChecked = S.LowBattery > 0;
        _loading = false;
        ShowDriver();
        BuildProfile();
        _padKeys = null;
        Tick();
    }

    void OnChanged() => Dispatcher.BeginInvoke(() => { ShowDriver(); _padKeys = null; Tick(); });

    // ───────── pieces ─────────

    Border Card(out StackPanel sp)
    {
        sp = new StackPanel();
        return new Border { Style = Res<Style>("Card"), Margin = new Thickness(0, 16, 0, 0), Child = sp };
    }

    CheckBox Toggle(Panel into, string title, string detail, Func<bool> get, Action<bool> set)
    {
        var g = new Grid { Margin = new Thickness(0, into.Children.Count == 0 ? 0 : 14, 0, 0) };
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Style = Res<Style>("CardTitle"), FontSize = 14.5, Text = Loc.T(title) });
        if (detail != null) text.Children.Add(new TextBlock { Style = Res<Style>("Body"), FontSize = 12.5, Foreground = B("TextDimBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0), MaxWidth = 640, HorizontalAlignment = HorizontalAlignment.Left, Text = Loc.T(detail) });
        g.Children.Add(text);
        var sw = new CheckBox { Style = Res<Style>("Switch"), IsChecked = get(), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(16, 2, 0, 0) };
        sw.Click += (_, _) => { if (!_loading) set(sw.IsChecked == true); };
        Grid.SetColumn(sw, 1);
        g.Children.Add(sw);
        into.Children.Add(g);
        return sw;
    }

    TextBlock Note(string text, string brush = "TextFaintBrush") =>
        new() { Text = Loc.T(text), FontSize = 12, Foreground = B(brush), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), MaxWidth = 700, HorizontalAlignment = HorizontalAlignment.Left };

    Button Ghost(string text, Action click)
    {
        var b = new Button { Style = Res<Style>("GhostButton"), Content = Loc.T(text), Margin = new Thickness(0, 0, 8, 0) };
        b.Click += (_, _) => click();
        return b;
    }

    static void Open(string url) { try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { } }

    // ───────── driver ─────────

    async void ShowDriver()
    {
        _driver.Children.Clear();
        if (!S.XboxMode) return;
        string problem = PadService.DriverProblem;
        if (problem == null)
        {
            bool ok = await Task.Run(() => VirtualXbox.DriverReady(out problem));
            if (ok) problem = null;
        }
        _driver.Children.Clear();
        if (problem == null)
        {
            _driver.Children.Add(Note("The ViGEmBus driver is ready.", "GoodBrush"));
            _driver.Children.Add(Note("Steam: if Steam Input is on for PlayStation controllers, turn it off for games you play this way, or both will send your presses. For an even stronger hide than the switch above, HidHide (by the same author as ViGEmBus) can hide the controller from every app but Vanta."));
            var row0 = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            row0.Children.Add(Ghost("Get HidHide", () => Open(HidHidePage)));
            _driver.Children.Add(row0);
            return;
        }
        var box = new Border { Background = B("WarnSoftBrush"), CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 12, 14, 12), Margin = new Thickness(0, 14, 0, 0) };
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = Loc.T(problem), FontWeight = FontWeights.SemiBold, Foreground = B("TextBrush"), TextWrapping = TextWrapping.Wrap });
        sp.Children.Add(Note("Xbox controller mode needs ViGEmBus, the free driver DS4Windows also uses (by Nefarius). Vanta doesn't install drivers itself: get the installer from its official GitHub page, run it, then come back here. Its author no longer updates it, but it still works on Windows 10 and 11.", "TextDimBrush"));
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        var get = new Button { Style = Res<Style>("PrimaryButton"), Content = Loc.T("Get ViGEmBus"), Margin = new Thickness(0, 0, 8, 0) };
        get.Click += (_, _) => Open(ViGEmPage);
        row.Children.Add(get);
        row.Children.Add(Ghost("Check again", () => { PadService.Sync(); ShowDriver(); }));
        sp.Children.Add(row);
        box.Child = sp;
        _driver.Children.Add(box);
    }

    // ───────── live controllers ─────────

    void Tick()
    {
        var pads = PadService.Snapshot();
        string keys = string.Join("|", pads.Select(p => p.Info.Path + p.Exclusive + p.Xbox + p.Player));
        if (keys != _padKeys)
        {
            _padKeys = keys;
            _pads.Children.Clear();
            _views.Clear();
            if (pads.Count == 0)
            {
                _pads.Children.Add(Note("No PlayStation controller found. Plug one in with a USB cable, or pair it in Windows' Bluetooth settings (hold PS and Share, or PS and Create on a DualSense, until the light flashes).", "TextDimBrush"));
            }
            foreach (var p in pads)
            {
                var v = new LiveView(this, p);
                _views[p.Info.Path] = v;
                _pads.Children.Add(v.Root);
            }
        }
        foreach (var p in pads) if (_views.TryGetValue(p.Info.Path, out var v)) v.Update(p);
    }

    /// <summary>One controller: its name, how it's connected, and its sticks, triggers, buttons and touchpad as they move.</summary>
    sealed class LiveView
    {
        public readonly Border Root;
        readonly ControllerPage _page;
        readonly TextBlock _status;
        readonly Ellipse _lDot, _rDot;
        readonly Rectangle _l2, _r2;
        readonly Ellipse _t0, _t1;
        readonly Dictionary<PadButton, Border> _chips = new();
        readonly TextBlock _xbox;
        const double Ring = 64, Bar = 64, PadW = 150, PadH = 72;

        public LiveView(ControllerPage page, PadService.Pad p)
        {
            _page = page;
            var sp = new StackPanel();
            Root = new Border { Background = page.B("Surface2Brush"), CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 14, 16, 14), Margin = new Thickness(0, 12, 0, 0), Child = sp };
            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition());
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var name = new StackPanel();
            name.Children.Add(new TextBlock { Text = p.Info.Name, FontSize = 15, FontWeight = FontWeights.Bold, Foreground = page.B("TextBrush") });
            _status = new TextBlock { FontSize = 12, Foreground = page.B("TextDimBrush"), Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap };
            name.Children.Add(_status);
            head.Children.Add(name);
            _xbox = new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Top };
            Grid.SetColumn(_xbox, 1);
            head.Children.Add(_xbox);
            sp.Children.Add(head);

            var row = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
            row.Children.Add(Trigger("L2", out _l2));
            row.Children.Add(Stick("Left stick", out _lDot));
            row.Children.Add(Touchpad(out _t0, out _t1));
            row.Children.Add(Stick("Right stick", out _rDot));
            row.Children.Add(Trigger("R2", out _r2));
            sp.Children.Add(row);

            var chips = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            foreach (var (button, label, _) in PadMapper.Buttons)
            {
                if (button is PadButton.FnLeft or PadButton.FnRight or PadButton.PaddleLeft or PadButton.PaddleRight && p.Info.Kind != PadKind.DualSenseEdge) continue;
                if (button == PadButton.Mute && p.Info.Kind == PadKind.DualShock4) continue;
                var c = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 6, 6), Background = page.B("SurfaceBrush"),
                    Child = new TextBlock { Text = Show(label), FontSize = 11.5, Foreground = page.B("TextDimBrush") } };
                _chips[button] = c;
                chips.Children.Add(c);
            }
            sp.Children.Add(chips);
        }

        static string Show(string label) => label switch { "Cross" => "✕", "Circle" => "○", "Square" => "□", "Triangle" => "△", "Up" => "↑", "Down" => "↓", "Left" => "←", "Right" => "→", _ => Loc.T(label) };

        FrameworkElement Stick(string label, out Ellipse dot)
        {
            var c = new Canvas { Width = Ring, Height = Ring };
            c.Children.Add(new Ellipse { Width = Ring, Height = Ring, Stroke = _page.B("BorderBrush"), StrokeThickness = 1.5 });
            c.Children.Add(new Line { X1 = Ring / 2, X2 = Ring / 2, Y1 = 6, Y2 = Ring - 6, Stroke = _page.B("BorderBrush"), StrokeThickness = 1, Opacity = 0.5 });
            c.Children.Add(new Line { Y1 = Ring / 2, Y2 = Ring / 2, X1 = 6, X2 = Ring - 6, Stroke = _page.B("BorderBrush"), StrokeThickness = 1, Opacity = 0.5 });
            dot = new Ellipse { Width = 12, Height = 12, Fill = _page.B("AccentBrush") };
            c.Children.Add(dot);
            return Labeled(label, c);
        }

        FrameworkElement Trigger(string label, out Rectangle fill)
        {
            var g = new Grid { Width = 14, Height = Bar };
            g.Children.Add(new Border { CornerRadius = new CornerRadius(4), Background = _page.B("SurfaceBrush") });
            fill = new Rectangle { RadiusX = 4, RadiusY = 4, Fill = _page.B("AccentBrush"), VerticalAlignment = VerticalAlignment.Bottom, Height = 0 };
            g.Children.Add(fill);
            return Labeled(label, g);
        }

        FrameworkElement Touchpad(out Ellipse a, out Ellipse b)
        {
            var c = new Canvas { Width = PadW, Height = PadH, ClipToBounds = true };
            c.Children.Add(new Border { Width = PadW, Height = PadH, CornerRadius = new CornerRadius(8), BorderBrush = _page.B("BorderBrush"), BorderThickness = new Thickness(1.5) });
            a = new Ellipse { Width = 12, Height = 12, Fill = _page.B("AccentBrush"), Visibility = Visibility.Hidden };
            b = new Ellipse { Width = 12, Height = 12, Fill = _page.B("AccentBrush"), Visibility = Visibility.Hidden };
            c.Children.Add(a); c.Children.Add(b);
            return Labeled("Touchpad", c);
        }

        FrameworkElement Labeled(string label, FrameworkElement e)
        {
            var sp = new StackPanel { Margin = new Thickness(0, 0, 22, 0), VerticalAlignment = VerticalAlignment.Bottom };
            sp.Children.Add(e);
            sp.Children.Add(new TextBlock { Text = Loc.T(label), FontSize = 11, Foreground = _page.B("TextFaintBrush"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) });
            return sp;
        }

        public void Update(PadService.Pad p)
        {
            var s = p.State;
            string link = p.Info.Bluetooth ? Loc.T("Bluetooth") : Loc.T("USB");
            string battery = s.Battery < 0 ? "" : " · " + (s.Charging ? Loc.F("{0}%, charging", s.Battery) : Loc.F("{0}% battery", s.Battery));
            string hidden = p.Xbox ? (p.Exclusive ? " · " + Loc.T("hidden from games") : " · " + Loc.T("games may also see it as a PlayStation controller")) : "";
            _status.Text = link + battery + hidden;
            _xbox.Text = p.Xbox ? Loc.F("Xbox controller {0}", Math.Max(p.Player, 1)) : (S.XboxMode ? Loc.T("Not an Xbox controller yet") : Loc.T("Seen as it is"));
            _xbox.Foreground = _page.B(p.Xbox ? "GoodBrush" : "TextFaintBrush");

            // What games get: after the profile's deadzones and curve.
            var x = PadMapper.Map(s, PadService.Active);
            Place(_lDot, x.LX, x.LY);
            Place(_rDot, x.RX, x.RY);
            _l2.Height = Bar * x.LT / 255.0;
            _r2.Height = Bar * x.RT / 255.0;
            Touch(_t0, s.Touch0);
            Touch(_t1, s.Touch1);
            foreach (var (button, chip) in _chips)
            {
                bool on = s.Has(button);
                chip.Background = _page.B(on ? "AccentBrush" : "SurfaceBrush");
                ((TextBlock)chip.Child).Foreground = _page.B(on ? "OnAccentBrush" : "TextDimBrush");
            }
        }

        static void Place(Ellipse dot, short x, short y)
        {
            Canvas.SetLeft(dot, Ring / 2 - 6 + x / 32767.0 * (Ring / 2 - 6));
            Canvas.SetTop(dot, Ring / 2 - 6 - y / 32767.0 * (Ring / 2 - 6));
        }

        static void Touch(Ellipse dot, PadTouch t)
        {
            dot.Visibility = t.Down ? Visibility.Visible : Visibility.Hidden;
            if (!t.Down) return;
            Canvas.SetLeft(dot, Math.Clamp(t.X / 1920.0, 0, 1) * PadW - 6);
            Canvas.SetTop(dot, Math.Clamp(t.Y / 1080.0, 0, 1) * PadH - 6);
        }
    }

    // ───────── profile ─────────

    void Changed(bool rebuild = false)
    {
        if (_loading) return;
        _editing.Clamp();
        Save();
        PadService.Refresh();
        if (rebuild) BuildProfile();
    }

    void BuildProfile()
    {
        _loading = true;
        _profile.Children.Clear();
        _buttons.Children.Clear();
        var p = _editing = S.Profiles.Contains(_editing) ? _editing : S.Default;

        _profile.Children.Add(new TextBlock { Style = Res<Style>("CardTitle"), Text = Loc.T("Profile") });
        _profile.Children.Add(new TextBlock { Style = Res<Style>("Body"), FontSize = 12.5, Foreground = B("TextDimBrush"), Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap,
            Text = Loc.T("How the controller feels. Link a profile to a game and it switches on by itself while that game runs.") });

        // Which profile, and its name.
        var pick = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        foreach (var each in S.Profiles)
        {
            var chip = new RadioButton { Style = Res<Style>("Chip"), Content = each.Name + (each == PadService.Active ? "  ●" : ""), GroupName = "pad-profile", IsChecked = each == p, Margin = new Thickness(0, 0, 6, 6) };
            var it = each;
            chip.Checked += (_, _) => { if (_loading) return; _editing = it; if (it.Games.Count == 0) PadService.Activate(it); BuildProfile(); };
            pick.Children.Add(chip);
        }
        var add = new Button { Style = Res<Style>("GhostButton"), Content = "+ " + Loc.T("New profile"), Margin = new Thickness(0, 0, 6, 6) };
        add.Click += (_, _) => { var n = p.Clone(Loc.F("Profile {0}", S.Profiles.Count + 1)); S.Profiles.Add(n); _editing = n; Changed(rebuild: true); };
        pick.Children.Add(add);
        _profile.Children.Add(pick);

        var nameRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        var nameBox = new TextBox { Style = Res<Style>("SearchBox"), Text = p.Name, Width = 220, MaxLength = 32 };
        nameBox.LostFocus += (_, _) => { var t = nameBox.Text.Trim(); if (t.Length > 0 && t != p.Name) { p.Name = t; Changed(rebuild: true); } };
        nameBox.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) NextFocus(nameBox); };
        nameRow.Children.Add(nameBox);
        if (S.Profiles.Count > 1)
        {
            var del = Ghost("Delete", async () =>
            {
                if (!await MainWindow.Instance.Confirm(Loc.F("Delete {0}?", p.Name), Loc.T("Its settings and game links go. Your other profiles stay."), Loc.T("Delete"))) return;
                S.Profiles.Remove(p);
                S.Normalize();
                _editing = S.Default;
                Changed(rebuild: true);
            });
            del.Margin = new Thickness(8, 0, 0, 0);
            nameRow.Children.Add(del);
        }
        _profile.Children.Add(nameRow);

        // Games that switch it on.
        var games = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        foreach (var g in p.Games.ToList())
        {
            var chip = new Button { Style = Res<Style>("GhostButton"), Content = g + "  ✕", Margin = new Thickness(0, 0, 6, 6), ToolTip = Loc.T("Unlink") };
            var game = g;
            chip.Click += (_, _) => { p.Games.Remove(game); Changed(rebuild: true); };
            games.Children.Add(chip);
        }
        string running = GameSessionService.GameRunning ? GameSessionService.CurrentGame : null;
        if (running != null && !p.Games.Contains(running, StringComparer.OrdinalIgnoreCase))
        {
            var link = new Button { Style = Res<Style>("GhostButton"), Content = "+ " + Loc.F("Use for {0}", running), Margin = new Thickness(0, 0, 6, 6) };
            link.Click += (_, _) => { S.Link(p, running); Changed(rebuild: true); };
            games.Children.Add(link);
        }
        if (games.Children.Count == 0)
            games.Children.Add(new TextBlock { Text = Loc.T("Not linked to a game. Start a game, then come back here to link it."), FontSize = 12, Foreground = B("TextFaintBrush"), Margin = new Thickness(0, 0, 0, 6) });
        _profile.Children.Add(Section("Games"));
        _profile.Children.Add(games);

        // Sticks and triggers.
        _profile.Children.Add(Section("Sticks and triggers"));
        Slider("Left stick deadzone", 0, 0.3, 0.01, () => p.LeftDeadzone, v => p.LeftDeadzone = v, Pct);
        Slider("Right stick deadzone", 0, 0.3, 0.01, () => p.RightDeadzone, v => p.RightDeadzone = v, Pct);
        Slider("Anti-deadzone", 0, 0.4, 0.01, () => p.AntiDeadzone, v => p.AntiDeadzone = v, Pct);
        Slider("Response curve", 0.4, 3, 0.05, () => p.Curve, v => p.Curve = v, v => Math.Abs(v - 1) < 0.001 ? Loc.T("Straight") : v.ToString("0.00"));
        Slider("Trigger deadzone", 0, 60, 1, () => p.TriggerDeadzone, v => p.TriggerDeadzone = (int)v, v => Math.Round(v / 2.55) + "%");
        _profile.Children.Add(Note("Deadzone ignores small movement near the middle (raise it if the stick drifts). Anti-deadzone starts the stick a little way out, for games with a big deadzone of their own. A curve above 1 is finer near the middle for precise aim. The live view above shows what games get."));
        Toggle(_profile, "Invert right stick up and down", null, () => p.InvertRightY, v => { p.InvertRightY = v; Changed(); });

        // Touchpad.
        _profile.Children.Add(Section("Touchpad"));
        var tp = new WrapPanel();
        foreach (var (label, value) in new[] { ("Press is Back", "click"), ("Moves the mouse", "mouse"), ("Off", "off") })
        {
            var rb = new RadioButton { Style = Res<Style>("Chip"), Content = Loc.T(label), GroupName = "pad-touch", IsChecked = p.Touchpad == value, Margin = new Thickness(0, 0, 6, 6) };
            rb.Checked += (_, _) => { p.Touchpad = value; Changed(rebuild: true); };
            tp.Children.Add(rb);
        }
        _profile.Children.Add(tp);
        if (p.Touchpad == "mouse")
        {
            Slider("Mouse speed", 0.2, 4, 0.1, () => p.TouchSpeed, v => p.TouchSpeed = v, v => v.ToString("0.0") + "×");
            _profile.Children.Add(Note("One finger moves the pointer, pressing clicks (right half: right click), two fingers scroll."));
        }

        // Lightbar and rumble.
        _profile.Children.Add(Section("Lightbar and rumble"));
        var colors = new WrapPanel();
        foreach (var hex in new[] { "#7B5CFF", "#2E6BFF", "#00C8FF", "#20E040", "#FFD000", "#FF7A00", "#FF2050", "#FF40C0", "#FFFFFF", "#000000" })
        {
            var c = PadProfile.Color(hex).Value;
            var sw = new Button
            {
                Width = 28, Height = 28, Margin = new Thickness(0, 0, 8, 8), Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = hex == "#000000" ? Loc.T("Off") : hex,
                Template = SwatchTemplate(Color.FromRgb(c.R, c.G, c.B), !p.LightShowsBattery && string.Equals(p.Light, hex, StringComparison.OrdinalIgnoreCase)),
            };
            sw.Click += (_, _) => { p.Light = hex; p.LightShowsBattery = false; Changed(rebuild: true); };
            colors.Children.Add(sw);
        }
        _profile.Children.Add(colors);
        Toggle(_profile, "Lightbar shows the battery", "Green, then amber below half, then red below a fifth.", () => p.LightShowsBattery, v => { p.LightShowsBattery = v; Changed(rebuild: true); });
        Slider("Rumble", 0, 1, 0.05, () => p.Rumble, v => p.Rumble = v, Pct);

        // Buttons.
        _buttons.Children.Add(new TextBlock { Style = Res<Style>("CardTitle"), Text = Loc.T("Buttons") });
        _buttons.Children.Add(new TextBlock { Style = Res<Style>("Body"), FontSize = 12.5, Foreground = B("TextDimBrush"), Margin = new Thickness(0, 3, 0, 10), TextWrapping = TextWrapping.Wrap,
            Text = Loc.T("What each button is to games (in this profile). The extra ones only show up on a DualSense Edge.") });
        var grid = new UniformGrid { Columns = 3 };
        foreach (var (_, name, usual) in PadMapper.Buttons)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 18, 8) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.Children.Add(new TextBlock { Text = Loc.T(name), FontSize = 12.5, Foreground = B("TextBrush"), VerticalAlignment = VerticalAlignment.Center });
            var box = new ComboBox { VerticalAlignment = VerticalAlignment.Center };
            foreach (var t in PadMapper.Targets) box.Items.Add(new ComboBoxItem { Content = Loc.T(t), Tag = t });
            string current = PadMapper.TargetOf(p, name, usual);
            box.SelectedIndex = Array.IndexOf(PadMapper.Targets, current);
            string key = name, def = usual == XButton.None ? "None" : usual.ToString();
            box.SelectionChanged += (_, _) =>
            {
                if (_loading || box.SelectedItem is not ComboBoxItem { Tag: string t }) return;
                if (t == def) p.Remap.Remove(key); else p.Remap[key] = t;
                Changed();
            };
            Grid.SetColumn(box, 1);
            row.Children.Add(box);
            grid.Children.Add(row);
        }
        _buttons.Children.Add(grid);
        if (p.Remap.Count > 0)
        {
            var reset = Ghost("Put every button back", () => { p.Remap.Clear(); Changed(rebuild: true); });
            reset.HorizontalAlignment = HorizontalAlignment.Left;
            reset.Margin = new Thickness(0, 6, 0, 0);
            _buttons.Children.Add(reset);
        }
        _loading = false;
    }

    static void NextFocus(UIElement from) => from.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.Next));

    static string Pct(double v) => Math.Round(v * 100) + "%";

    TextBlock Section(string text) => new()
    {
        Text = Loc.T(text).ToUpperInvariant(), FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = B("TextFaintBrush"), Margin = new Thickness(0, 20, 0, 8),
    };

    void Slider(string label, double min, double max, double step, Func<double> get, Action<double> set, Func<double, string> fmt)
    {
        var row = new Grid { Margin = new Thickness(0, 4, 0, 4), MaxWidth = 620, HorizontalAlignment = HorizontalAlignment.Left };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(380) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
        row.Children.Add(new TextBlock { Text = Loc.T(label), FontSize = 12.5, Foreground = B("TextBrush"), VerticalAlignment = VerticalAlignment.Center });
        var val = new TextBlock { Text = fmt(get()), FontSize = 12, Foreground = B("TextDimBrush"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        var sl = new Slider { Style = Res<Style>("Seek"), Minimum = min, Maximum = max, TickFrequency = step, IsSnapToTickEnabled = true, Value = get(), VerticalAlignment = VerticalAlignment.Center };
        sl.ValueChanged += (_, e) => { if (_loading) return; set(e.NewValue); val.Text = fmt(e.NewValue); Changed(); };
        Grid.SetColumn(sl, 1); Grid.SetColumn(val, 2);
        row.Children.Add(sl); row.Children.Add(val);
        _profile.Children.Add(row);
    }

    ControlTemplate SwatchTemplate(Color c, bool picked)
    {
        var t = new ControlTemplate(typeof(Button));
        var f = new FrameworkElementFactory(typeof(Border));
        f.SetValue(Border.CornerRadiusProperty, new CornerRadius(14));
        f.SetValue(Border.BackgroundProperty, new SolidColorBrush(c));
        f.SetValue(Border.BorderThicknessProperty, new Thickness(picked ? 3 : 1));
        f.SetValue(Border.BorderBrushProperty, picked ? B("TextBrush") : B("BorderBrush"));
        t.VisualTree = f;
        return t;
    }
}
