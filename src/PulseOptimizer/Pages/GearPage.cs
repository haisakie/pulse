using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Pulse.Core;
using Pulse.Core.Crosshair;
using Pulse.Core.Input;
using Pulse.Ui;

namespace Pulse.Pages;

/// <summary>
/// Gear (the target design): a live test fills the screen, with one big number. Mouse draws every raw report from your
/// mouse as a dot (the reports a second are the number). Keyboard is a flat map that lights up as you type, with the
/// delay before a held key repeats. Crosshair is your crosshair over your game's art, with its length, thickness, gap
/// and colour. A segmented control switches between them; every other Gear page (mouse settings and profiles, the
/// keyboard's full settings, controller, crosshair library, reaction, aim, macros) is one click away along the bottom.
/// No hardware is drawn: a device shows by its name.
/// </summary>
public sealed class GearPage : UserControl, IPage
{
    static MainWindow W => MainWindow.Instance;
    static double WinW => Math.Max(MainWindow.WindowSize.Width, 800);
    static double WinH => Math.Max(MainWindow.WindowSize.Height, 600);

    readonly Grid _root = new();
    readonly Grid _mouse = new(), _keys = new(), _cross = new();
    readonly StackPanel _seg = new() { Orientation = Orientation.Horizontal };
    readonly StackPanel _links = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left };
    readonly List<FrameworkElement> _lefts = new();
    readonly List<TextBlock> _titles = new(), _numbers = new();
    string _view = "mouse";

    public GearPage()
    {
        Content = _root;
        _root.Background = new SolidColorBrush(Color.FromRgb(0x0B, 0x0B, 0x0D));
        _root.Children.Add(_cross);
        _root.Children.Add(_mouse);
        _root.Children.Add(_keys);
        BuildMouse();
        BuildKeys();
        BuildCross();

        // Mouse / Keyboard / Crosshair, centred at the bottom.
        var track = new Border { Style = (Style)FindResource("SegTrack"), Child = _seg, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 34) };
        foreach (var (key, name) in new[] { ("mouse", "Mouse"), ("keys", "Keyboard"), ("cross", "Crosshair") })
        {
            var rb = new RadioButton { Style = (Style)FindResource("SegButton"), Content = Loc.T(name), GroupName = "GearView", IsChecked = key == _view, MinWidth = 104 };
            rb.Checked += (_, _) => Show(key);
            _seg.Children.Add(rb);
        }
        _root.Children.Add(track);

        // Everything else in Gear, one click away.
        foreach (var (key, name) in new[] { ("mouse", "Mouse settings"), ("keyboard", "Keyboard settings"), ("controller", "Controller"), ("crosshair", "Crosshair library"), ("reaction", "Reaction"), ("aim", "Aim"), ("macros", "Macros") })
        {
            var b = new Button { Style = (Style)FindResource("LinkButton"), Content = Loc.T(name), Foreground = (Brush)FindResource("TextDimBrush"), Margin = new Thickness(0, 0, 22, 0) };
            b.Click += (_, _) => W.Navigate(key);
            _links.Children.Add(b);
        }
        _root.Children.Add(_links);

        Action fit = () => Dispatcher.BeginInvoke(new Action(Fit));
        Loaded += (_, _) => { MainWindow.PadsChanged += fit; Fit(); Show(_view); };
        Unloaded += (_, _) => { MainWindow.PadsChanged -= fit; StopMouse(); };
        IsVisibleChanged += (_, _) => Show(_view);
        SizeChanged += (_, _) => Fit();
    }

    public void OnShown(object parameter)
    {
        if (parameter is string v && v is "mouse" or "keys" or "cross") { _view = v; foreach (RadioButton rb in _seg.Children) rb.IsChecked = (string)rb.Content == Loc.T(v == "keys" ? "Keyboard" : v == "cross" ? "Crosshair" : "Mouse"); }
        ShowDevice();
        ShowRepeat();
        _ = CrossArt();
        Fit();
        Show(_view);
    }

    void Show(string view)
    {
        _view = view;
        _mouse.Visibility = view == "mouse" ? Visibility.Visible : Visibility.Collapsed;
        _keys.Visibility = view == "keys" ? Visibility.Visible : Visibility.Collapsed;
        _cross.Visibility = view == "cross" ? Visibility.Visible : Visibility.Collapsed;
        var shown = view == "mouse" ? _mouse : view == "keys" ? _keys : _cross;
        if (IsVisible && Motion.Enabled) shown.BeginAnimation(OpacityProperty, Motion.FromTo(0, 1, 450, Motion.Out));
        // The mouse test listens to raw input only while it's on screen.
        if (view == "mouse" && IsVisible) StartMouse(); else StopMouse();
        if (view == "keys" && IsVisible) Keyboard.Focus(this);
    }

    TextBlock Lead(string text) => new() { Text = text, FontSize = 20, Foreground = new SolidColorBrush(Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF)), TextWrapping = TextWrapping.Wrap };

    TextBlock Title(string text)
    {
        var t = new TextBlock { Text = text, FontFamily = (FontFamily)FindResource("DisplayFont"), FontWeight = FontWeights.ExtraBold, Foreground = Brushes.White, Margin = new Thickness(-4, 0, 0, 0) };
        _titles.Add(t);
        return t;
    }

    (StackPanel Row, TextBlock Number, TextBlock Unit) BigNumber(string unit)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        var n = new TextBlock { FontFamily = (FontFamily)FindResource("DisplayFont"), FontWeight = FontWeights.ExtraBold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(-4, 0, 0, 0) };
        var u = new TextBlock { Text = unit, FontSize = 30, Foreground = (Brush)FindResource("TextDimBrush"), VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(14, 0, 0, 18) };
        _numbers.Add(n);
        row.Children.Add(n); row.Children.Add(u);
        return (row, n, u);
    }

    // ───────── Mouse ─────────

    DotTrail _dots;
    RawMouse _raw;
    TextBlock _rate, _deviceName, _deviceLine;
    readonly Queue<DateTime> _reports = new();
    readonly DispatcherTimer _rateTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };

    void BuildMouse()
    {
        _dots = new DotTrail();
        _mouse.Children.Add(_dots);
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
        _deviceName = new TextBlock { FontSize = 30, FontWeight = FontWeights.Bold, Foreground = Brushes.White, Text = Loc.T("Your mouse") };
        _deviceLine = new TextBlock { FontSize = 16, Foreground = (Brush)FindResource("TextDimBrush"), Margin = new Thickness(0, 4, 0, 0) };
        left.Children.Add(_deviceName);
        left.Children.Add(_deviceLine);
        var (row, n, _) = BigNumber(Loc.T("reports a second"));
        row.Margin = new Thickness(0, 28, 0, 0);
        _rate = n; _rate.Text = "0";
        left.Children.Add(row);
        left.Children.Add(new TextBlock { Text = Loc.T("Measured from your mouse's raw reports while you move it: its real polling rate."), FontSize = 15, Foreground = (Brush)FindResource("TextDimBrush"), TextWrapping = TextWrapping.Wrap, MaxWidth = 460, Margin = new Thickness(0, 6, 0, 0) });
        var open = new Button { Style = (Style)FindResource("CtaGlassButton"), Content = Loc.T("DPI, polling and buttons"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 24, 0, 0), ToolTip = Loc.T("Your mouse's settings without its brand's app, profiles and the sensitivity converter") };
        open.Click += (_, _) => W.Navigate("mouse");
        left.Children.Add(open);
        _lefts.Add(left);
        _mouse.Children.Add(left);

        var say = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 110), IsHitTestVisible = false };
        var t = new TextBlock { Text = Loc.T("Move your mouse"), FontFamily = (FontFamily)FindResource("DisplayFont"), FontWeight = FontWeights.ExtraBold, FontSize = 44, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Right };
        say.Children.Add(t);
        say.Children.Add(new TextBlock { Text = Loc.T("Each dot is one report from your mouse. Wider gaps mean a faster flick."), FontSize = 16, Foreground = (Brush)FindResource("TextDimBrush"), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 0, 0) });
        _say = say;
        _mouse.Children.Add(say);

        _rateTimer.Tick += (_, _) =>
        {
            var cut = DateTime.UtcNow.AddSeconds(-1);
            while (_reports.Count > 0 && _reports.Peek() < cut) _reports.Dequeue();
            _rate.Text = $"{_reports.Count}";
        };
    }
    StackPanel _say;

    void ShowDevice()
    {
        try
        {
            var mouse = Core.Devices.InputDevices.List().FirstOrDefault(d => d.Kind == Core.Devices.DeviceKind.Mouse && !string.IsNullOrWhiteSpace(d.Name));
            if (mouse == null) { _deviceName.Text = Loc.T("Your mouse"); _deviceLine.Text = ""; return; }
            _deviceName.Text = string.IsNullOrEmpty(mouse.Maker) || mouse.Name.StartsWith(mouse.Maker, StringComparison.OrdinalIgnoreCase) ? mouse.Name : mouse.Maker + " " + mouse.Name;
            var parts = new List<string> { Loc.T(mouse.Wireless ? "Wireless" : "Wired") };
            if (mouse.Battery is int b) parts.Add(mouse.Charging ? Loc.F("{0}%, charging", b) : $"{b}%");
            _deviceLine.Text = string.Join(", ", parts);
        }
        catch { }
    }

    void StartMouse()
    {
        if (_raw != null) return;
        try
        {
            _raw = new RawMouse();
            _raw.Moved += (dx, dy) =>
            {
                if (MainWindow.Resting) return;
                _reports.Enqueue(DateTime.UtcNow);
                _dots.Add(dx, dy);
            };
            _rateTimer.Start();
        }
        catch (Exception ex) { _raw = null; _deviceLine.Text = ex.Message; }
    }

    void StopMouse()
    {
        _rateTimer.Stop();
        try { _raw?.Dispose(); } catch { }
        _raw = null;
        _reports.Clear();
        if (_rate != null) _rate.Text = "0";
    }

    /// <summary>
    /// Every raw report as a dot, joined by a faint line, newest brightest: wider gaps are faster movement. Drawn only
    /// when a report arrives (nothing animates on its own). Starts from a sample path so the screen isn't empty.
    /// </summary>
    sealed class DotTrail : FrameworkElement
    {
        readonly List<Point> _pts = new();
        Point _at;
        bool _live, _queued;

        public DotTrail() { IsHitTestVisible = false; Loaded += (_, _) => Sample(); }

        void Sample()
        {
            // A drawn sample of a few flicks, clearly replaced by your own as soon as you move.
            _pts.Clear();
            var rnd = new Random(12);
            double w = Math.Max(ActualWidth, 800), h = Math.Max(ActualHeight, 600);
            var a = new Point(w * 0.62, h * 0.55);
            foreach (var (u, v) in new[] { (0.83, 0.2), (0.66, 0.4), (0.92, 0.48), (0.74, 0.16), (0.6, 0.3), (0.88, 0.66) })
            {
                var b = new Point(w * u, h * v);
                int n = 24 + rnd.Next(12);
                double c = (rnd.NextDouble() - 0.5) * h * 0.16;
                for (int i = 0; i <= n; i++)
                {
                    double t = (double)i / n, e = t * t * t * (10 - 15 * t + 6 * t * t), bend = Math.Sin(Math.PI * e) * c;
                    _pts.Add(new Point(a.X + (b.X - a.X) * e + bend * 0.35, a.Y + (b.Y - a.Y) * e + bend));
                }
                a = b;
            }
            InvalidateVisual();
        }

        public void Add(int dx, int dy)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0) return;
            if (!_live) { _live = true; _pts.Clear(); _at = new Point(w * 0.72, h * 0.45); }
            // Raw counts, scaled down so a normal flick stays on screen; off the edge starts again in the middle.
            _at = new Point(_at.X + dx * 0.5, _at.Y + dy * 0.5);
            if (_at.X < w * 0.4 || _at.X > w - 20 || _at.Y < 20 || _at.Y > h - 140) { _at = new Point(w * 0.72, h * 0.45); _pts.Add(new Point(double.NaN, double.NaN)); }
            _pts.Add(_at);
            if (_pts.Count > 600) _pts.RemoveRange(0, _pts.Count - 600);
            if (_queued) return;
            _queued = true;
            Dispatcher.BeginInvoke(new Action(() => { _queued = false; InvalidateVisual(); }), DispatcherPriority.Render);
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (_pts.Count < 2) return;
            var line = new Pen(new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)), 1);
            line.Freeze();
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                bool open = false;
                foreach (var p in _pts)
                {
                    if (double.IsNaN(p.X)) { open = false; continue; }
                    if (!open) { c.BeginFigure(p, false, false); open = true; }
                    else c.LineTo(p, true, false);
                }
            }
            g.Freeze();
            dc.DrawGeometry(null, line, g);
            for (int i = 0; i < _pts.Count; i++)
            {
                var p = _pts[i];
                if (double.IsNaN(p.X)) continue;
                byte a = (byte)(64 + 191 * i / _pts.Count);
                dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(a, 0xFF, 0xFF, 0xFF)), null, new Rect(p.X - 2, p.Y - 2, 4, 4));
            }
        }
    }

    // ───────── Keyboard ─────────

    readonly Dictionary<Key, Border> _keyOf = new();
    TextBlock _delay, _delayNote;
    Slider _delaySlider;
    bool _settingSlider;
    static readonly Brush KeyFill = new SolidColorBrush(Color.FromRgb(0x23, 0x24, 0x2B)), KeyLit = new SolidColorBrush(Color.FromRgb(0xFF, 0xB3, 0x5C));

    void BuildKeys()
    {
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
        left.Children.Add(Lead(Loc.T("Press a key to test it")));
        left.Children.Add(Title(Loc.T("Keyboard")));
        var (row, n, _) = BigNumber(Loc.T("ms before a held key repeats"));
        _delay = n;
        left.Children.Add(row);
        _delaySlider = new Slider { Style = (Style)FindResource("WhiteSlider"), Minimum = KeyRepeat.MinDelay, Maximum = KeyRepeat.MaxDelay, SmallChange = 10, LargeChange = 50, IsSnapToTickEnabled = true, TickFrequency = 10, Width = 430, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) };
        System.Windows.Automation.AutomationProperties.SetName(_delaySlider, Loc.T("Delay before a held key repeats"));
        _delaySlider.ValueChanged += (_, e) => { if (!_settingSlider) _delay.Text = $"{e.NewValue:0}"; };
        // Applied when you let go (one change to Windows, not one per pixel), through the Keyboard page's own code.
        _delaySlider.PreviewMouseLeftButtonUp += (_, _) => ApplyDelay();
        _delaySlider.KeyUp += (_, e) => { if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down or Key.PageUp or Key.PageDown) ApplyDelay(); };
        left.Children.Add(_delaySlider);
        _delayNote = new TextBlock { FontSize = 14, Foreground = (Brush)FindResource("TextDimBrush"), TextWrapping = TextWrapping.Wrap, MaxWidth = 460, Margin = new Thickness(0, 8, 0, 0) };
        left.Children.Add(_delayNote);
        _lefts.Add(left);
        _keys.Children.Add(left);

        // A flat 60% map: rows of keys as they sit, each lit while held.
        var map = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        var rows = new (string Label, Key Key, double W)[][]
        {
            new[] { ("Esc", Key.Escape, 1.0), ("1", Key.D1, 1), ("2", Key.D2, 1), ("3", Key.D3, 1), ("4", Key.D4, 1), ("5", Key.D5, 1), ("6", Key.D6, 1), ("7", Key.D7, 1), ("8", Key.D8, 1), ("9", Key.D9, 1), ("0", Key.D0, 1), ("-", Key.OemMinus, 1), ("=", Key.OemPlus, 1), ("Back", Key.Back, 2) },
            new[] { ("Tab", Key.Tab, 1.5), ("Q", Key.Q, 1), ("W", Key.W, 1), ("E", Key.E, 1), ("R", Key.R, 1), ("T", Key.T, 1), ("Y", Key.Y, 1), ("U", Key.U, 1), ("I", Key.I, 1), ("O", Key.O, 1), ("P", Key.P, 1), ("[", Key.OemOpenBrackets, 1), ("]", Key.OemCloseBrackets, 1), ("\\", Key.OemPipe, 1.5) },
            new[] { ("Caps", Key.CapsLock, 1.75), ("A", Key.A, 1), ("S", Key.S, 1), ("D", Key.D, 1), ("F", Key.F, 1), ("G", Key.G, 1), ("H", Key.H, 1), ("J", Key.J, 1), ("K", Key.K, 1), ("L", Key.L, 1), (";", Key.OemSemicolon, 1), ("'", Key.OemQuotes, 1), ("Enter", Key.Enter, 2.25) },
            new[] { ("Shift", Key.LeftShift, 2.25), ("Z", Key.Z, 1), ("X", Key.X, 1), ("C", Key.C, 1), ("V", Key.V, 1), ("B", Key.B, 1), ("N", Key.N, 1), ("M", Key.M, 1), (",", Key.OemComma, 1), (".", Key.OemPeriod, 1), ("/", Key.OemQuestion, 1), ("Shift", Key.RightShift, 2.75) },
            new[] { ("Ctrl", Key.LeftCtrl, 1.25), ("Win", Key.LWin, 1.25), ("Alt", Key.LeftAlt, 1.25), ("", Key.Space, 6.25), ("Alt", Key.RightAlt, 1.25), ("Menu", Key.Apps, 1.25), ("Ctrl", Key.RightCtrl, 1.25), ("", Key.None, 1.25) },
        };
        foreach (var r in rows)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            foreach (var (label, key, w) in r)
            {
                var k = new Border { Background = key == Key.None ? Brushes.Transparent : KeyFill, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 6, 0), Tag = w,
                    Child = new TextBlock { Text = label, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
                if (key != Key.None) _keyOf[key] = k;
                line.Children.Add(k);
            }
            map.Children.Add(line);
        }
        _map = new Border { Child = map, Padding = new Thickness(12, 12, 6, 6), CornerRadius = new CornerRadius(14), BorderBrush = new SolidColorBrush(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        _keys.Children.Add(_map);

        Focusable = true;
        FocusVisualStyle = null;
        PreviewKeyDown += (_, e) => Light(e, true);
        PreviewKeyUp += (_, e) => Light(e, false);
    }
    Border _map;

    void Light(KeyEventArgs e, bool down)
    {
        if (_view != "keys" || e.OriginalSource is TextBox) return;
        var k = e.Key == Key.System ? e.SystemKey : e.Key;
        if (k == Key.Return) k = Key.Enter;
        if (_keyOf.TryGetValue(k, out var b)) b.Background = down ? KeyLit : KeyFill;
    }

    /// <summary>The delay Windows uses now: Vanta's key repeat (Filter Keys) when it's on, else Windows' own keyboard setting.</summary>
    void ShowRepeat()
    {
        int delay;
        try
        {
            var fk = KeyRepeat.Read();
            if (KeyRepeat.IsVantaStyle(fk)) { delay = (int)fk.iDelayMSec; _delayNote.Text = Loc.F("Set by Vanta through Windows' Filter Keys, repeating every {0} ms. Put it back in Keyboard settings.", fk.iRepeatMSec); }
            else { delay = (SystemParameters.KeyboardDelay + 1) * 250; _delayNote.Text = Loc.T("Windows' own setting. Moving the slider sets a shorter delay through Filter Keys, like the Keyboard page does; you can put it back there."); }
        }
        catch { delay = (SystemParameters.KeyboardDelay + 1) * 250; }
        _settingSlider = true;
        _delaySlider.Value = Math.Clamp(delay, KeyRepeat.MinDelay, KeyRepeat.MaxDelay);
        _settingSlider = false;
        _delay.Text = $"{delay}";
    }

    void ApplyDelay()
    {
        int delay = (int)Math.Round(_delaySlider.Value);
        int repeat = 30;
        try { var fk = KeyRepeat.Read(); if (KeyRepeat.IsVantaStyle(fk)) repeat = (int)fk.iRepeatMSec; } catch { }
        var error = KeyboardPage.SetRepeat(delay, repeat);
        if (error != null) W.Toast(error, ToastKind.Warning);
        ShowRepeat();
    }

    // ───────── Crosshair ─────────

    CrosshairVisual _preview;
    Border _art;
    TextBlock _artLead;
    readonly DispatcherTimer _save = new() { Interval = TimeSpan.FromSeconds(1) };
    static CrosshairSettings CS => CrosshairService.S;

    void BuildCross()
    {
        _art = new Border { IsHitTestVisible = false };
        _cross.Children.Add(_art);
        var bg = Color.FromRgb(0x0B, 0x0B, 0x0D);
        _cross.Children.Add(new Border { IsHitTestVisible = false, Background = new LinearGradientBrush(new GradientStopCollection { new(Color.FromArgb(0xE6, bg.R, bg.G, bg.B), 0), new(Color.FromArgb(0x40, bg.R, bg.G, bg.B), 0.55), new(Color.FromArgb(0, bg.R, bg.G, bg.B), 1) }, 0) });
        _preview = new CrosshairVisual { Zoom = 3, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Width = 300, Height = 300, IsHitTestVisible = false };
        _cross.Children.Add(_preview);

        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
        _artLead = Lead(Loc.T("Preview"));
        left.Children.Add(_artLead);
        left.Children.Add(Title(Loc.T("Crosshair")));
        var grid = new Grid { Margin = new Thickness(0, 14, 0, 0), Width = 500, HorizontalAlignment = HorizontalAlignment.Left };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(104) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
        void Row(string name, double min, double max, Func<double> get, Action<double> set)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            int r = grid.RowDefinitions.Count - 1;
            var label = new TextBlock { Text = Loc.T(name), FontSize = 16, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
            var s = new Slider { Style = (Style)FindResource("WhiteSlider"), Minimum = min, Maximum = max, Value = get(), IsSnapToTickEnabled = true, TickFrequency = 1 };
            System.Windows.Automation.AutomationProperties.SetName(s, Loc.T(name));
            var v = new TextBlock { Text = $"{get():0}", FontSize = 16, FontWeight = FontWeights.Bold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right };
            s.ValueChanged += (_, e) => { set(e.NewValue); v.Text = $"{e.NewValue:0}"; CrossChanged(); };
            Grid.SetRow(label, r); Grid.SetRow(s, r); Grid.SetRow(v, r); Grid.SetColumn(s, 1); Grid.SetColumn(v, 2);
            grid.Children.Add(label); grid.Children.Add(s); grid.Children.Add(v);
            _crossSliders.Add((s, get));
        }
        Row("Length", 0, 20, () => CS.Style.Inner.Length, x => CS.Style.Inner.Length = x);
        Row("Thickness", 1, 10, () => CS.Style.Inner.Thickness, x => CS.Style.Inner.Thickness = x);
        Row("Gap", 0, 20, () => CS.Style.Inner.Offset, x => CS.Style.Inner.Offset = x);
        left.Children.Add(grid);

        var swatches = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 18, 0, 0) };
        foreach (var hex in new[] { "#3DDC97", "#FFFFFF", "#00E5FF", "#FFE14D", "#FF4DD8" })
        {
            var sw = new RadioButton { GroupName = "CrossColour", Width = 36, Height = 36, Margin = new Thickness(0, 0, 12, 0), Cursor = Cursors.Hand, Tag = hex, ToolTip = hex, FocusVisualStyle = null };
            sw.Template = Swatch(hex);
            sw.Checked += (_, _) => { if (_settingSlider) return; CS.Style.Color = hex; CrossChanged(); };
            swatches.Children.Add(sw);
        }
        _swatches = swatches;
        left.Children.Add(swatches);

        var on = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 24, 0, 0) };
        _crossOn = new CheckBox { Style = (Style)FindResource("Switch"), VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(_crossOn, Loc.T("Show it over games"));
        _crossOn.Click += (_, _) => { CS.Enabled = _crossOn.IsChecked == true; CrossChanged(); };
        on.Children.Add(_crossOn);
        on.Children.Add(new TextBlock { Text = Loc.T("Show it over games"), FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) });
        left.Children.Add(on);
        _lefts.Add(left);
        _cross.Children.Add(left);

        _save.Tick += (_, _) => { _save.Stop(); TweakEngine.Save(); };
        Unloaded += (_, _) => { if (_save.IsEnabled) { _save.Stop(); TweakEngine.Save(); } };
        IsVisibleChanged += (_, _) => { if (IsVisible) SyncCross(); };
    }
    readonly List<(Slider S, Func<double> Get)> _crossSliders = new();
    StackPanel _swatches;
    CheckBox _crossOn;

    static ControlTemplate Swatch(string hex)
    {
        var t = new ControlTemplate(typeof(RadioButton));
        var grid = new FrameworkElementFactory(typeof(Grid));
        var ring = new FrameworkElementFactory(typeof(System.Windows.Shapes.Ellipse), "Ring");
        ring.SetValue(System.Windows.Shapes.Shape.StrokeProperty, Brushes.Transparent);
        ring.SetValue(System.Windows.Shapes.Shape.StrokeThicknessProperty, 2.0);
        var dot = new FrameworkElementFactory(typeof(System.Windows.Shapes.Ellipse));
        dot.SetValue(System.Windows.Shapes.Shape.FillProperty, new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)));
        dot.SetValue(MarginProperty, new Thickness(5));
        grid.AppendChild(ring);
        grid.AppendChild(dot);
        t.VisualTree = grid;
        var trig = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
        trig.Setters.Add(new Setter(System.Windows.Shapes.Shape.StrokeProperty, Brushes.White, "Ring"));
        t.Triggers.Add(trig);
        return t;
    }

    /// <summary>Shows the crosshair as it's saved (it may have changed on the Crosshair page).</summary>
    void SyncCross()
    {
        _settingSlider = true;
        try
        {
            foreach (var (s, get) in _crossSliders) s.Value = get();
            foreach (RadioButton sw in _swatches.Children) sw.IsChecked = string.Equals((string)sw.Tag, CS.Style.Color, StringComparison.OrdinalIgnoreCase);
            _crossOn.IsChecked = CS.Enabled;
            _preview.Crosshair = CS.Style;
        }
        finally { _settingSlider = false; }
    }

    /// <summary>Like the Crosshair page: redraw the preview and the overlay, save a moment later.</summary>
    void CrossChanged()
    {
        if (_settingSlider) return;
        _preview.Crosshair = CS.Style;
        _preview.InvalidateVisual();
        CrosshairService.Refresh();
        _save.Stop(); _save.Start();
    }

    /// <summary>The game you play most lately, in its own wide art, behind the crosshair (no art: plain dark).</summary>
    async Task CrossArt()
    {
        var game = TweakEngine.State.Report?.Sessions?.OrderByDescending(s => s.End).FirstOrDefault()?.Game;
        if (game == null) { _artLead.Text = Loc.T("Preview"); return; }
        ImageSource art = null;
        try { art = Core.Games.GameArt.HeroByName(game) ?? await GameAura.ArtFor(game); } catch { }
        _artLead.Text = Loc.F("Preview on {0}", game);
        if (art is System.Windows.Media.Imaging.BitmapSource bs && bs.PixelWidth >= bs.PixelHeight * 1.3 && bs.PixelWidth >= 1200)
            _art.Background = new ImageBrush(art) { Stretch = Stretch.UniformToFill };
        else _art.Background = null;
    }

    // ───────── Sizes ─────────

    void Fit()
    {
        double l = MainWindow.PadLeft, r = MainWindow.PadRight;
        foreach (var x in _lefts) x.Margin = new Thickness(l, 0, 0, 60);
        double title = Math.Clamp(WinW * 0.05, 52, 110), number = Math.Clamp(WinW * 0.06, 64, 140);
        foreach (var t in _titles) t.FontSize = title;
        foreach (var n in _numbers) n.FontSize = number;
        _links.Margin = new Thickness(l, 0, 0, 44);
        _say.Margin = new Thickness(0, 0, r, 120);
        _preview.Margin = new Thickness(0, 0, Math.Max(r, WinW * 0.2), 60);
        // Keys: sized so the map takes about the right half.
        double unit = Math.Clamp((WinW * 0.46) / 15.5, 34, 72);
        foreach (StackPanel line in ((StackPanel)_map.Child).Children)
            foreach (Border k in line.Children) { k.Width = unit * (double)k.Tag - 6; k.Height = unit - 6; ((TextBlock)k.Child).FontSize = Math.Clamp(unit * 0.26, 12, 18); }
        _map.Margin = new Thickness(0, 0, r, 60);
    }
}
