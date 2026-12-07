using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;
using System.Windows.Threading;
using Pulse.Core;
using Pulse.Core.Monitor;
using Pulse.Ui;

namespace Pulse.Pages;

/// <summary>
/// Health: a live dashboard of the whole PC (each part's number that matters, with a minute of history), what Vanta
/// itself uses, a health check that lists what needs you first, and the parts list. Samples once a second, only while
/// this page is open.
/// </summary>
public partial class MonitorPage : UserControl, IPage
{
    const int History = 60;

    SystemMonitor _mon;
    DispatcherTimer _timer;
    bool _busy;
    readonly Dictionary<string, List<double>> _hist = new();
    readonly List<double> _cpuMinute = new();

    // Live parts, updated in place every second.
    StackPanel _checks, _drives, _apps;
    Spark _upS;
    UniformGrid _grid;

    public MonitorPage()
    {
        InitializeComponent();
        Loaded += (_, _) => StartSampling();
        Unloaded += (_, _) => StopSampling();
        SizeChanged += (_, e) => { if (_grid != null) _grid.Columns = e.NewSize.Width >= 1250 ? 3 : 2; };
    }

    public void OnShown(object parameter)
    {
        if (Root.Children.Count == 0) Build();
    }

    void StartSampling()
    {
        if (Root.Children.Count == 0) Build();
        _mon ??= new SystemMonitor();
        _timer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick -= Tick;
        _timer.Tick += Tick;
        _timer.Start();
        Tick(null, EventArgs.Empty);
    }

    void StopSampling()
    {
        _timer?.Stop();
        _mon?.Dispose();
        _mon = null;
    }

    async void Tick(object sender, EventArgs e)
    {
        if (_busy || _mon == null || !IsVisible) return;
        _busy = true;
        try
        {
            var mon = _mon;
            var r = await Task.Run(() => mon.Sample());
            Show(r);
        }
        catch { }
        finally { _busy = false; }
    }

    // ───────── look ─────────

    static SolidColorBrush B(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    Brush Res(string k) => (Brush)FindResource(k);
    // Status colours: only when a threshold is crossed.
    static readonly Color Good = Color.FromRgb(0x3D, 0xD6, 0x8C), Warn = Color.FromRgb(0xF5, 0xB8, 0x3D), Bad = Color.FromRgb(0xFF, 0x6B, 0x6B);

    Border Card(UIElement child, Thickness? margin = null) => new()
    {
        Style = (Style)FindResource("Card"), Margin = margin ?? new Thickness(0, 0, 12, 12), Child = child,
    };

    TextBlock Overline(string t) => new()
    {
        Text = Loc.T(t).ToUpper(CultureInfo.CurrentCulture), FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Res("TextFaintBrush"),
    };
    TextBlock Caption(string t) => new() { Text = t, FontSize = 12, Foreground = Res("TextDimBrush"), TextTrimming = TextTrimming.CharacterEllipsis };

    /// <summary>A label and its value, in one row.</summary>
    void Row(StackPanel into, string label, string value, Color? state = null)
    {
        var g = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(new TextBlock { Text = Loc.T(label), FontSize = 12, Foreground = Res("TextDimBrush") });
        var v = new TextBlock { Text = value, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = state is { } w ? B(w) : Res("TextBrush") };
        Grid.SetColumn(v, 1);
        g.Children.Add(v);
        into.Children.Add(g);
    }

    /// <summary>
    /// One live tile: what it is and the part's name, the number that matters (big, steady digits), a second line, a
    /// few detail rows and a minute of history.
    /// </summary>
    sealed class Tile
    {
        public TextBlock Value, Unit, Second;
        public StackPanel Rows;
        public Spark Spark;
    }

    Tile NewTile(out Border card, string what, string name, bool spark = true)
    {
        var t = new Tile
        {
            Value = new TextBlock { FontSize = 28, FontWeight = FontWeights.SemiBold, Foreground = Res("TextBrush"), Text = "-" },
            Unit = new TextBlock { FontSize = 13, Foreground = Res("TextDimBrush"), Margin = new Thickness(4, 0, 0, 5), VerticalAlignment = VerticalAlignment.Bottom },
            Second = Caption(""),
            Rows = new StackPanel { Margin = new Thickness(0, 6, 0, 0) },
            Spark = spark ? new Spark((Brush)FindResource("AccentBrush")) : null,
        };
        var sp = new StackPanel();
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.Children.Add(Overline(what));
        var n = Caption(name); n.Margin = new Thickness(10, 0, 0, 0); n.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(n, 1);
        head.Children.Add(n);
        sp.Children.Add(head);
        var big = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        big.Children.Add(t.Value);
        big.Children.Add(t.Unit);
        sp.Children.Add(big);
        sp.Children.Add(t.Second);
        sp.Children.Add(t.Rows);
        if (t.Spark != null) sp.Children.Add(t.Spark);
        card = Card(sp);
        return t;
    }

    /// <summary>A minute of history: one thin line, a faint fill, no axes. Fixed scale, so it never jumps.</summary>
    sealed class Spark : Grid
    {
        // Left/top aligned, so the points sit where they're drawn (a shape left to the grid would be centred).
        readonly Polyline _line = new() { StrokeThickness = 1.5, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        readonly Polygon _fill = new() { Opacity = 0.12, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        public Spark(Brush stroke, double height = 40)
        {
            Height = height;
            Margin = new Thickness(0, 12, 0, 0);
            _line.Stroke = stroke;
            _fill.Fill = stroke;
            Children.Add(_fill);
            Children.Add(_line);
        }
        public void Set(IReadOnlyList<double> values, double max)
        {
            double w = ActualWidth, h = Height;
            if (w <= 0 || values.Count < 2) return;
            max = Math.Max(max, 1e-9);
            var pts = new PointCollection();
            for (int i = 0; i < values.Count; i++)
                pts.Add(new Point(w - (values.Count - 1 - i) * (w / (History - 1)), h - 1 - Math.Clamp(values[i] / max, 0, 1) * (h - 2)));
            _line.Points = pts;
            _fill.Points = new PointCollection(pts) { new Point(pts[^1].X, h), new Point(pts[0].X, h) };
        }
    }

    List<double> H(string key, double v)
    {
        if (!_hist.TryGetValue(key, out var l)) _hist[key] = l = new();
        l.Add(v);
        if (l.Count > History) l.RemoveAt(0);
        return l;
    }

    // ───────── build ─────────

    Tile _cpuT, _gpuT, _ramT, _netT, _vantaT;
    StackPanel _specs;
    TextBlock _scoreText;

    void Build()
    {
        Root.Children.Clear();

        // Live tiles.
        _grid = new UniformGrid { Columns = ActualWidth >= 1250 ? 3 : 2 };
        _cpuT = NewTile(out var c1, "Processor", SystemMonitor.CpuName); _grid.Children.Add(c1);
        _gpuT = NewTile(out var c2, "Graphics card", SystemMonitor.GpuName); _grid.Children.Add(c2);
        _ramT = NewTile(out var c3, "Memory", Loc.T("System memory")); _grid.Children.Add(c3);
        _drives = new StackPanel();
        var st = new StackPanel();
        st.Children.Add(Overline("Storage"));
        st.Children.Add(_drives);
        _grid.Children.Add(Card(st));
        _netT = NewTile(out var c5, "Network", Loc.T("Down and up, right now")); _grid.Children.Add(c5);
        _upS = new Spark((Brush)FindResource("TextDimBrush"), 24) { Margin = new Thickness(0, 4, 0, 0) };
        ((StackPanel)c5.Child).Children.Add(_upS);
        _vantaT = NewTile(out var c6, "Vanta itself", Loc.T("The app and its recorder")); _grid.Children.Add(c6);
        Root.Children.Add(_grid);

        // Health check (sorted: what needs you first) and specs, side by side.
        var lower = new Grid();
        lower.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
        lower.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
        var hc = new StackPanel();
        var hh = new Grid();
        hh.ColumnDefinitions.Add(new ColumnDefinition());
        hh.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        hh.Children.Add(Overline("Health check"));
        _scoreText = new TextBlock { FontSize = 12, Foreground = Res("TextDimBrush") };
        Grid.SetColumn(_scoreText, 1);
        hh.Children.Add(_scoreText);
        hc.Children.Add(hh);
        _checks = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        hc.Children.Add(_checks);
        lower.Children.Add(Card(hc));
        _specs = new StackPanel();
        var sc = Card(_specs);
        Grid.SetColumn(sc, 1);
        lower.Children.Add(sc);
        Root.Children.Add(lower);
        _ = FillSpecs();

        // What uses the most right now.
        _apps = new StackPanel();
        var ap = new StackPanel();
        ap.Children.Add(Overline("Using the most right now"));
        ap.Children.Add(_apps);
        Root.Children.Add(Card(ap));

        Root.Children.Add(new TextBlock
        {
            Text = Loc.T("Everything comes from Windows and your graphics driver. Vanta installs no driver of its own, so anti-cheats have nothing to flag. Processor temperature is Windows' thermal zone, which sits near the processor on most PCs."),
            FontSize = 12, Foreground = Res("TextFaintBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 4, 12, 0),
        });
    }

    /// <summary>The parts list: what's in this PC, with a button to copy it (for support or a forum post).</summary>
    async Task FillSpecs()
    {
        var rows = await Task.Run(() =>
        {
            var list = new List<(string, string)>
            {
                ("Processor", $"{SystemInfo.Cpu} · {Environment.ProcessorCount} threads"),
                ("Graphics", SystemInfo.GpuText),
                ("Memory", Format.Bytes(SystemInfo.TotalRam, 0)),
            };
            try { var hw = HardwareFacts.Get(); if (hw.BoardText.Length > 0) list.Add(("Motherboard", hw.BoardText)); } catch { }
            try { var m = Displays.Enumerate().FirstOrDefault(); if (m != null) list.Add(("Monitor", $"{m.Current.Width}×{m.Current.Height} @ {m.Current.Hz} Hz")); } catch { }
            list.Add(("Windows", $"{SystemInfo.OsName} · {SystemInfo.Build}.{SystemInfo.Ubr}"));
            list.Add(("On for", SystemInfo.Uptime.TotalDays >= 1 ? Loc.F("{0} days", (int)SystemInfo.Uptime.TotalDays) : Loc.F("{0} h", (int)SystemInfo.Uptime.TotalHours)));
            return list;
        });
        _specs.Children.Clear();
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(Overline("This PC"));
        var copy = new Button { Style = (Style)FindResource("GhostButton"), Content = Loc.T("Copy specs"), Padding = new Thickness(8, 2, 8, 2), FontSize = 12 };
        copy.Click += (_, _) => { try { Clipboard.SetText(string.Join("\n", rows.Select(r => $"{r.Item1}: {r.Item2}"))); MainWindow.Instance.Toast(Loc.T("Specs copied")); } catch { } };
        Grid.SetColumn(copy, 1);
        head.Children.Add(copy);
        _specs.Children.Add(head);
        foreach (var (label, value) in rows)
        {
            var g = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.Children.Add(new TextBlock { Text = Loc.T(label), FontSize = 12, Foreground = Res("TextDimBrush") });
            var v = new TextBlock { Text = value, FontSize = 12, Foreground = Res("TextBrush"), TextWrapping = TextWrapping.Wrap };
            Grid.SetColumn(v, 1);
            g.Children.Add(v);
            _specs.Children.Add(g);
        }
    }

    // ───────── update ─────────

    static string Temp(double? c) => c is double v ? $"{v:0} °C" : "-";
    static Color? TempState(double? c, double warn, double bad) => c is double v ? v >= bad ? Bad : v >= warn ? Warn : null : null;

    static void Big(Tile t, string value, string unit, Color? state = null)
    {
        t.Value.Text = value;
        t.Unit.Text = unit;
        if (state is { } s) t.Value.Foreground = B(s); else t.Value.ClearValue(TextBlock.ForegroundProperty);
    }

    void Show(Reading r)
    {
        _cpuMinute.Add(r.CpuLoad);
        if (_cpuMinute.Count > 60) _cpuMinute.RemoveAt(0);
        bool gaming = ClipsService.Game != null;

        // Processor
        Big(_cpuT, $"{r.CpuLoad * 100:0}", "%");
        _cpuT.Second.Text = $"{(r.CpuGhz is double ghz ? $"{ghz:0.00} GHz" : "")}{(r.BoardTempC is double bt ? $" · {bt:0} °C" : "")}".Trim(' ', '·');
        _cpuT.Rows.Children.Clear();
        if (TempState(r.BoardTempC, 85, 95) is { } ct) Row(_cpuT.Rows, "Temperature", Temp(r.BoardTempC), ct);
        _cpuT.Spark.Set(H("cpu", r.CpuLoad), 1);

        // Graphics card
        Big(_gpuT, r.GpuLoad is double gl ? $"{gl * 100:0}" : "-", r.GpuLoad != null ? "%" : "");
        _gpuT.Second.Text = string.Join(" · ", new[] { r.GpuTempC is double gt ? $"{gt:0} °C" : null, r.GpuCoreMhz is double core ? $"{core:0} MHz" : null, r.VramUsed is double vu && vu > 0 ? (r.VramTotal is double vt ? $"{Format.Bytes(vu)} / {Format.Bytes(vt, 0)}" : Format.Bytes(vu)) : null }.Where(x => x != null));
        _gpuT.Rows.Children.Clear();
        if (TempState(r.GpuTempC, 80, 87) is { } gs) Row(_gpuT.Rows, "Temperature", Temp(r.GpuTempC), gs);
        if (r.GpuPowerW is double pw) Row(_gpuT.Rows, "Power", r.GpuPowerLimitW is double lim ? $"{pw:0} / {lim:0} W" : $"{pw:0} W");
        if (r.GpuFanPercent is double fan) Row(_gpuT.Rows, "Fan", $"{fan:0}%");
        if (r.GpuLimit is { } lim2) Row(_gpuT.Rows, "Held back by", Loc.T(lim2), lim2 == "Power limit" ? Warn : Bad);
        _gpuT.Spark.Set(H("gpu", r.GpuLoad ?? 0), 1);

        // Memory
        double ram = r.RamTotal > 0 ? r.RamUsed / r.RamTotal : 0;
        Big(_ramT, $"{r.RamUsed / 1073741824.0:0.0}", Loc.F("/ {0} GB", Math.Round(r.RamTotal / 1073741824.0)), ram >= 0.92 ? Bad : ram >= 0.82 ? Warn : null);
        _ramT.Second.Text = Loc.F("{0:0}% in use", ram * 100);
        _ramT.Spark.Set(H("ram", ram), 1);

        // Storage
        _drives.Children.Clear();
        foreach (var d in r.Drives)
        {
            double used = 1 - (double)d.Free / d.Total;
            var head = new Grid { Margin = new Thickness(0, 12, 0, 0) };
            head.ColumnDefinitions.Add(new ColumnDefinition());
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.Children.Add(new TextBlock { Text = $"{d.Name} {d.Label}".Trim(), FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Res("TextBrush"), TextTrimming = TextTrimming.CharacterEllipsis });
            var free = Caption(Loc.F("{0} free of {1}", Format.Bytes(d.Free, 0), Format.Bytes(d.Total, 0)));
            Grid.SetColumn(free, 1);
            head.Children.Add(free);
            var bar = new Grid { Height = 4, Margin = new Thickness(0, 6, 0, 0) };
            bar.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = Res("Surface2Brush") });
            var fill = new Border { CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Background = used > 0.92 ? B(Bad) : used > 0.85 ? B(Warn) : Res("TextDimBrush") };
            bar.SizeChanged += (_, e) => fill.Width = e.NewSize.Width * used;
            fill.Width = Math.Max(0, (bar.ActualWidth > 0 ? bar.ActualWidth : 300) * used);
            bar.Children.Add(fill);
            _drives.Children.Add(head);
            _drives.Children.Add(bar);
        }
        if (r.DiskBusy is double busy) { var p = new StackPanel { Margin = new Thickness(0, 8, 0, 0) }; Row(p, "Drive activity", $"{busy * 100:0}%"); _drives.Children.Add(p); }

        // Network: download big, upload under it.
        Big(_netT, r.NetDownBps is double dn ? SpeedNumber(dn) : "-", r.NetDownBps is double dn2 ? SpeedUnit(dn2) : "");
        _netT.Second.Text = Loc.F("Up {0}", r.NetUpBps is double upv ? Speed(upv) : "-");
        var down = H("down", r.NetDownBps ?? 0);
        var up = H("up", r.NetUpBps ?? 0);
        _netT.Spark.Set(down, Math.Max(down.Max(), 64 * 1024));
        _upS.Set(up, Math.Max(up.Max(), 64 * 1024));

        // Vanta itself: the proof it stays light.
        if (LiveStats.App is { } a)
        {
            Big(_vantaT, $"{a.Memory / 1048576.0:0}", "MB");
            _vantaT.Second.Text = Loc.F("{0} CPU · {1} GPU", a.Cpu < 0.1 ? $"{a.Cpu * 100:0.0}%" : $"{a.Cpu * 100:0}%", a.Gpu is double g ? $"{g * 100:0}%" : "-");
            _vantaT.Spark.Set(H("vanta", a.Cpu), Math.Max(0.05, _hist["vanta"].Max()));
        }
        else LiveStats.Start();

        // Apps
        _apps.Children.Clear();
        foreach (var app in r.TopApps)
        {
            var g = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(84) });
            g.Children.Add(new TextBlock { Text = app.Name, FontSize = 13, Foreground = Res("TextBrush"), TextTrimming = TextTrimming.CharacterEllipsis });
            var c = new TextBlock { Text = $"{app.Cpu * 100:0.0}%", FontSize = 12, Foreground = app.Cpu > 0.25 ? B(Warn) : Res("TextDimBrush"), HorizontalAlignment = HorizontalAlignment.Right };
            Grid.SetColumn(c, 1);
            var m = new TextBlock { Text = Format.Bytes(app.Memory, 0), FontSize = 12, Foreground = Res("TextDimBrush"), HorizontalAlignment = HorizontalAlignment.Right };
            Grid.SetColumn(m, 2);
            g.Children.Add(c);
            g.Children.Add(m);
            _apps.Children.Add(g);
        }

        // Health check: what needs you first; passed ones collapse to one line.
        var (score, checks) = PcHealth.Rate(r, _cpuMinute.Average(), gaming);
        _scoreText.Text = Loc.F("{0} of 100 · {1}", score, Loc.T(PcHealth.Word(score)));
        _checks.Children.Clear();
        foreach (var c in checks.Where(c => c.Level != HealthLevel.Good).OrderByDescending(c => c.Level).ThenByDescending(c => c.Cost))
            _checks.Children.Add(CheckRow(c));
        int passed = checks.Count(c => c.Level == HealthLevel.Good);
        if (passed > 0)
            _checks.Children.Add(new TextBlock
            {
                Text = Loc.F(passed == 1 ? "✓  {0} check passed: {1}" : "✓  {0} checks passed: {1}", passed, string.Join(", ", checks.Where(c => c.Level == HealthLevel.Good).Select(c => Loc.T(c.Area)))),
                FontSize = 12, Foreground = B(Good), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0),
            });
    }

    UIElement CheckRow(HealthCheck c)
    {
        var col = c.Level == HealthLevel.Bad ? Bad : Warn;
        var line = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
        line.ColumnDefinitions.Add(new ColumnDefinition());
        line.Children.Add(new TextBlock { Text = c.Level == HealthLevel.Bad ? "●" : "▲", FontSize = 10, Foreground = B(col), Margin = new Thickness(0, 3, 0, 0) });
        var txt = new StackPanel();
        txt.Children.Add(new TextBlock
        {
            FontSize = 13, Foreground = Res("TextBrush"), TextWrapping = TextWrapping.Wrap,
            Inlines = { new System.Windows.Documents.Run(Loc.T(c.Area)) { FontWeight = FontWeights.SemiBold }, new System.Windows.Documents.Run("  " + c.Found) { Foreground = Res("TextDimBrush") } },
        });
        if (c.Fix.Length > 0) txt.Children.Add(new TextBlock { Text = Loc.T(c.Fix), FontSize = 12, Foreground = Res("TextDimBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        Grid.SetColumn(txt, 1);
        line.Children.Add(txt);
        return line;
    }

    static string SpeedNumber(double bytesPerSecond) { double bits = bytesPerSecond * 8; return bits >= 1e6 ? $"{bits / 1e6:0.0}" : $"{bits / 1e3:0}"; }
    static string SpeedUnit(double bytesPerSecond) => bytesPerSecond * 8 >= 1e6 ? "Mb/s" : "kb/s";

    static string Speed(double bytesPerSecond)
    {
        double bits = bytesPerSecond * 8;
        return bits >= 1e6 ? $"{bits / 1e6:0.0} Mb/s" : $"{bits / 1e3:0} kb/s";
    }
}
