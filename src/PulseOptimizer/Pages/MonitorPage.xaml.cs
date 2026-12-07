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
/// Vanta's take on NZXT CAM: a live dashboard of the whole PC (rings for load, the numbers that matter under them,
/// a minute of history) and Vanta health, a score with the reasons and the fix for each. Samples once a second, only
/// while this page is open.
/// </summary>
public partial class MonitorPage : UserControl, IPage
{
    static readonly Color Violet = Color.FromRgb(0x8B, 0x5C, 0xF6), Green = Color.FromRgb(0x3D, 0xDC, 0x84), Yellow = Color.FromRgb(0xFA, 0xD6, 0x63),
        Red = Color.FromRgb(0xFF, 0x5A, 0x4E), Blue = Color.FromRgb(0x3B, 0x9B, 0xFF), Cyan = Color.FromRgb(0x22, 0xD3, 0xEE), Pink = Color.FromRgb(0xF4, 0x72, 0xB6);
    const int History = 60;

    SystemMonitor _mon;
    DispatcherTimer _timer;
    bool _busy;
    readonly Dictionary<string, List<double>> _hist = new();
    readonly List<double> _cpuMinute = new();

    // Live parts, updated in place every second.
    Gauge _cpuG, _gpuG, _ramG, _healthG;
    TextBlock _healthWord, _healthSub;
    StackPanel _checks, _cpuRows, _gpuRows, _ramRows, _drives, _net, _apps;
    Spark _cpuS, _gpuS, _ramS, _downS, _upS;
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

    static Color A(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);
    static SolidColorBrush B(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    Brush Res(string k) => (Brush)FindResource(k);

    Border Card(UIElement child, Color accent, Thickness? margin = null)
    {
        var g = new Grid();
        g.Children.Add(new Border
        {
            Height = 1, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(50, 0, 50, 0), IsHitTestVisible = false,
            Background = new LinearGradientBrush(new GradientStopCollection { new(A(accent, 0), 0), new(A(accent, 0xCC), 0.5), new(A(accent, 0), 1) }, 0),
        });
        g.Children.Add(new Border { Padding = new Thickness(18), Child = child });
        return new Border
        {
            CornerRadius = new CornerRadius(14), BorderBrush = B(Color.FromRgb(0x24, 0x26, 0x2C)), BorderThickness = new Thickness(1),
            Background = new LinearGradientBrush(Color.FromRgb(0x17, 0x18, 0x1C), Color.FromRgb(0x12, 0x13, 0x16), 90),
            Margin = margin ?? new Thickness(0, 0, 10, 10), Child = g, ClipToBounds = true,
        };
    }

    TextBlock Caps(string t, Color? c = null) => new()
    {
        Text = Loc.T(t).ToUpper(CultureInfo.CurrentCulture), FontSize = 10.5, FontWeight = FontWeights.SemiBold,
        Foreground = c is { } cc ? B(cc) : B(Color.FromRgb(0x9A, 0x9D, 0xA6)),
    };
    TextBlock Dim(string t, double size = 12.5) => new() { Text = t, FontSize = size, TextWrapping = TextWrapping.Wrap, Foreground = Res("TextDimBrush"), TextTrimming = TextTrimming.CharacterEllipsis };

    /// <summary>The header of a card: what it is, and the part's name.</summary>
    StackPanel Head(string what, string name, Color c)
    {
        var s = new StackPanel();
        s.Children.Add(Caps(what, c));
        var n = Dim(name, 13);
        n.Foreground = Res("TextBrush"); n.FontWeight = FontWeights.SemiBold; n.Margin = new Thickness(0, 3, 0, 0); n.TextWrapping = TextWrapping.NoWrap;
        s.Children.Add(n);
        return s;
    }

    /// <summary>A label and its value, in one row.</summary>
    static void Row(StackPanel into, string label, string value, Color? warn = null)
    {
        var g = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(new TextBlock { Text = Loc.T(label), FontSize = 12.5, Foreground = B(Color.FromRgb(0x9A, 0x9D, 0xA6)) });
        var v = new TextBlock { Text = value, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = warn is { } w ? B(w) : Brushes.White };
        Grid.SetColumn(v, 1);
        g.Children.Add(v);
        into.Children.Add(g);
    }

    /// <summary>A ring gauge with a big number in the middle.</summary>
    sealed class Gauge : Grid
    {
        readonly Path _arc = new() { StrokeThickness = 9, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        readonly TextBlock _big = new() { FontSize = 26, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center };
        readonly TextBlock _small = new() { FontSize = 11, Foreground = B(Color.FromRgb(0x9A, 0x9D, 0xA6)), HorizontalAlignment = HorizontalAlignment.Center };
        readonly double _size;
        double _shown = -1;

        public Gauge(double size, Color color)
        {
            _size = size;
            Width = Height = size;
            Children.Add(new Ellipse { Stroke = B(A(color, 0x26)), StrokeThickness = 9, Margin = new Thickness(4.5) });
            _arc.Stroke = new LinearGradientBrush(color, Color.FromRgb((byte)Math.Min(255, color.R + 40), (byte)Math.Min(255, color.G + 40), (byte)Math.Min(255, color.B + 40)), 45);
            Children.Add(_arc);
            var mid = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            mid.Children.Add(_big);
            mid.Children.Add(_small);
            Children.Add(mid);
        }

        public void Set(double? fraction, string big, string small)
        {
            _big.Text = big;
            _small.Text = small;
            double f = Math.Clamp(fraction ?? 0, 0, 0.9999);
            // Ease toward the new value so the ring moves smoothly from second to second.
            _shown = _shown < 0 ? f : _shown + (f - _shown) * 0.6;
            double r = (_size - 9) / 2, c = _size / 2, a = _shown * 2 * Math.PI;
            var start = new Point(c, c - r);
            var end = new Point(c + r * Math.Sin(a), c - r * Math.Cos(a));
            _arc.Data = fraction == null ? null : new PathGeometry(new[]
            {
                new PathFigure(start, new[] { new ArcSegment(end, new Size(r, r), 0, _shown > 0.5, SweepDirection.Clockwise, true) }, false),
            });
        }
    }

    /// <summary>A minute of history as a soft filled line.</summary>
    sealed class Spark : Grid
    {
        readonly Polyline _line = new() { StrokeThickness = 1.6 };
        readonly Polygon _fill = new();
        public Spark(Color c, double height = 46)
        {
            Height = height;
            Margin = new Thickness(0, 12, 0, 0);
            _line.Stroke = B(c);
            _fill.Fill = new LinearGradientBrush(A(c, 0x40), A(c, 0), 90);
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
                pts.Add(new Point(w - (values.Count - 1 - i) * (w / (History - 1)), h - 2 - Math.Clamp(values[i] / max, 0, 1) * (h - 4)));
            _line.Points = pts;
            var poly = new PointCollection(pts) { new Point(pts[^1].X, h), new Point(pts[0].X, h) };
            _fill.Points = poly;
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

    void Build()
    {
        Root.Children.Clear();

        // Vanta health: the ring and what it found.
        _healthG = new Gauge(150, Violet);
        _healthWord = new TextBlock { FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
        _healthSub = Dim(Loc.T("Checking your PC…"));
        _checks = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(26, 0, 0, 0) };
        left.Children.Add(Caps("Vanta health", Violet));
        left.Children.Add(_healthWord);
        left.Children.Add(_healthSub);
        left.Children.Add(_checks);
        var hg = new Grid();
        hg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        hg.ColumnDefinitions.Add(new ColumnDefinition());
        hg.Children.Add(_healthG);
        Grid.SetColumn(left, 1);
        hg.Children.Add(left);
        Root.Children.Add(Card(hg, Violet));

        _grid = new UniformGrid { Columns = ActualWidth >= 1250 ? 3 : 2 };

        // Processor
        _cpuG = new Gauge(118, Blue);
        _cpuRows = new StackPanel();
        _cpuS = new Spark(Blue);
        _grid.Children.Add(Card(Metric(Head("Processor", SystemMonitor.CpuName, Blue), _cpuG, _cpuRows, _cpuS), Blue));

        // Graphics card
        _gpuG = new Gauge(118, Violet);
        _gpuRows = new StackPanel();
        _gpuS = new Spark(Violet);
        _grid.Children.Add(Card(Metric(Head("Graphics card", SystemMonitor.GpuName, Violet), _gpuG, _gpuRows, _gpuS), Violet));

        // Memory
        _ramG = new Gauge(118, Cyan);
        _ramRows = new StackPanel();
        _ramS = new Spark(Cyan);
        _grid.Children.Add(Card(Metric(Head("Memory", Loc.T("System memory"), Cyan), _ramG, _ramRows, _ramS), Cyan));

        // Storage
        _drives = new StackPanel();
        var st = new StackPanel();
        st.Children.Add(Head("Storage", Loc.T("Your drives"), Yellow));
        st.Children.Add(_drives);
        _grid.Children.Add(Card(st, Yellow));

        // Network
        _net = new StackPanel();
        _downS = new Spark(Green, 40);
        _upS = new Spark(Pink, 40);
        var nt = new StackPanel();
        nt.Children.Add(Head("Network", Loc.T("Download and upload, right now"), Green));
        nt.Children.Add(_net);
        nt.Children.Add(_downS);
        nt.Children.Add(_upS);
        _grid.Children.Add(Card(nt, Green));

        // The apps using the most
        _apps = new StackPanel();
        var ap = new StackPanel();
        ap.Children.Add(Head("Using the most", Loc.T("Apps, by processor use"), Pink));
        ap.Children.Add(_apps);
        _grid.Children.Add(Card(ap, Pink));

        Root.Children.Add(_grid);
        Root.Children.Add(new TextBlock
        {
            Text = Loc.T("Everything comes from Windows and your graphics driver. Vanta installs no driver of its own, so anti-cheats have nothing to flag. Processor temperature is Windows' thermal zone, which sits near the processor on most PCs."),
            FontSize = 11.5, Foreground = Res("TextFaintBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 4, 10, 0),
        });
    }

    static Grid Metric(UIElement head, Gauge gauge, StackPanel rows, Spark spark)
    {
        var g = new Grid();
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.Children.Add(head);
        var mid = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        mid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        mid.ColumnDefinitions.Add(new ColumnDefinition());
        mid.Children.Add(gauge);
        rows.Margin = new Thickness(18, 0, 0, 0);
        rows.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(rows, 1);
        mid.Children.Add(rows);
        Grid.SetRow(mid, 1);
        g.Children.Add(mid);
        Grid.SetRow(spark, 2);
        g.Children.Add(spark);
        return g;
    }

    // ───────── update ─────────

    static string Temp(double? c) => c is double v ? $"{v:0} °C" : "-";
    static Color? TempWarn(double? c, double warn, double bad) => c is double v ? v >= bad ? Red : v >= warn ? Yellow : null : null;

    void Show(Reading r)
    {
        _cpuMinute.Add(r.CpuLoad);
        if (_cpuMinute.Count > 60) _cpuMinute.RemoveAt(0);
        bool gaming = ClipsService.Game != null;

        // Processor
        _cpuG.Set(r.CpuLoad, $"{r.CpuLoad * 100:0}%", Loc.T("load"));
        _cpuRows.Children.Clear();
        Row(_cpuRows, "Speed", r.CpuGhz is double ghz ? $"{ghz:0.00} GHz" : "-");
        Row(_cpuRows, "Temperature", Temp(r.BoardTempC), TempWarn(r.BoardTempC, 85, 95));
        Row(_cpuRows, "Threads", Environment.ProcessorCount.ToString(CultureInfo.InvariantCulture));
        _cpuS.Set(H("cpu", r.CpuLoad), 1);

        // Graphics card
        _gpuG.Set(r.GpuLoad, r.GpuLoad is double gl ? $"{gl * 100:0}%" : "-", Loc.T("load"));
        _gpuRows.Children.Clear();
        Row(_gpuRows, "Temperature", Temp(r.GpuTempC), TempWarn(r.GpuTempC, 80, 87));
        if (r.GpuCoreMhz is double core) Row(_gpuRows, "Core clock", $"{core:0} MHz");
        if (r.GpuPowerW is double pw) Row(_gpuRows, "Power", r.GpuPowerLimitW is double lim ? $"{pw:0} / {lim:0} W" : $"{pw:0} W");
        if (r.GpuFanPercent is double fan) Row(_gpuRows, "Fan", $"{fan:0}%");
        if (r.VramUsed is double vu && vu > 0) Row(_gpuRows, "Video memory", r.VramTotal is double vt ? $"{Format.Bytes(vu)} / {Format.Bytes(vt, 0)}" : Format.Bytes(vu));
        if (r.GpuLimit is { } lim2) Row(_gpuRows, "Held back by", Loc.T(lim2), lim2 == "Power limit" ? Yellow : Red);
        _gpuS.Set(H("gpu", r.GpuLoad ?? 0), 1);

        // Memory
        double ram = r.RamTotal > 0 ? r.RamUsed / r.RamTotal : 0;
        _ramG.Set(ram, $"{ram * 100:0}%", Loc.T("in use"));
        _ramRows.Children.Clear();
        Row(_ramRows, "In use", Format.Bytes(r.RamUsed));
        Row(_ramRows, "Free", Format.Bytes(Math.Max(0, r.RamTotal - r.RamUsed)));
        Row(_ramRows, "Total", Format.Bytes(r.RamTotal, 0));
        _ramS.Set(H("ram", ram), 1);

        // Storage
        _drives.Children.Clear();
        foreach (var d in r.Drives)
        {
            double used = 1 - (double)d.Free / d.Total;
            var bar = new Grid { Height = 7, Margin = new Thickness(0, 6, 0, 0) };
            bar.Children.Add(new Border { CornerRadius = new CornerRadius(4), Background = B(Color.FromRgb(0x24, 0x26, 0x2C)) });
            var fill = new Border { CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Left, Background = B(used > 0.92 ? Red : used > 0.85 ? Yellow : Yellow) };
            bar.SizeChanged += (_, e) => fill.Width = e.NewSize.Width * used;
            fill.Width = Math.Max(0, (bar.ActualWidth > 0 ? bar.ActualWidth : 300) * used);
            bar.Children.Add(fill);
            var head = new Grid { Margin = new Thickness(0, 12, 0, 0) };
            head.ColumnDefinitions.Add(new ColumnDefinition());
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.Children.Add(new TextBlock { Text = $"{d.Name} {d.Label}".Trim() + (d.System && !d.Label.Contains("Windows", StringComparison.OrdinalIgnoreCase) ? " · " + Loc.T("Windows") : ""), FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White });
            var free = new TextBlock { Text = Loc.F("{0} free of {1}", Format.Bytes(d.Free, 0), Format.Bytes(d.Total, 0)), FontSize = 12, Foreground = B(Color.FromRgb(0x9A, 0x9D, 0xA6)) };
            Grid.SetColumn(free, 1);
            head.Children.Add(free);
            _drives.Children.Add(head);
            _drives.Children.Add(bar);
        }
        if (r.DiskBusy is double busy) { var p = new StackPanel { Margin = new Thickness(0, 8, 0, 0) }; Row(p, "Drive activity", $"{busy * 100:0}%"); _drives.Children.Add(p); }

        // Network
        _net.Children.Clear();
        Row(_net, "Download", r.NetDownBps is double dn ? Speed(dn) : "-", Green);
        Row(_net, "Upload", r.NetUpBps is double upv ? Speed(upv) : "-", Pink);
        var down = H("down", r.NetDownBps ?? 0);
        var up = H("up", r.NetUpBps ?? 0);
        _downS.Set(down, Math.Max(down.Max(), 64 * 1024));
        _upS.Set(up, Math.Max(up.Max(), 64 * 1024));

        // Apps
        _apps.Children.Clear();
        foreach (var a in r.TopApps)
        {
            var g = new Grid { Margin = new Thickness(0, 9, 0, 0) };
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(78) });
            g.Children.Add(new TextBlock { Text = a.Name, FontSize = 13, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis });
            var c = new TextBlock { Text = $"{a.Cpu * 100:0.0}%", FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = B(a.Cpu > 0.25 ? Yellow : Blue), HorizontalAlignment = HorizontalAlignment.Right };
            Grid.SetColumn(c, 1);
            var m = new TextBlock { Text = Format.Bytes(a.Memory, 0), FontSize = 12.5, Foreground = B(Color.FromRgb(0x9A, 0x9D, 0xA6)), HorizontalAlignment = HorizontalAlignment.Right };
            Grid.SetColumn(m, 2);
            g.Children.Add(c);
            g.Children.Add(m);
            _apps.Children.Add(g);
        }

        // Health
        var (score, checks) = PcHealth.Rate(r, _cpuMinute.Average(), gaming);
        _healthG.Set(score / 100.0, score.ToString(CultureInfo.InvariantCulture), Loc.T("out of 100"));
        _healthWord.Text = Loc.T(PcHealth.Word(score));
        int issues = checks.Count(c => c.Level != HealthLevel.Good);
        _healthSub.Text = issues == 0 ? Loc.T("Nothing to fix right now.") : Loc.F(issues == 1 ? "{0} thing to look at:" : "{0} things to look at:", issues);
        _checks.Children.Clear();
        foreach (var c in checks.OrderByDescending(c => c.Level).ThenByDescending(c => c.Cost))
        {
            var col = c.Level switch { HealthLevel.Bad => Red, HealthLevel.Warn => Yellow, _ => Green };
            var line = new Grid { Margin = new Thickness(0, 7, 0, 0) };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
            line.ColumnDefinitions.Add(new ColumnDefinition());
            line.Children.Add(new Ellipse { Width = 8, Height = 8, Fill = B(col), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 5, 0, 0) });
            var txt = new StackPanel();
            txt.Children.Add(new TextBlock
            {
                FontSize = 13, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap,
                Inlines = { new System.Windows.Documents.Run(Loc.T(c.Area)) { FontWeight = FontWeights.SemiBold }, new System.Windows.Documents.Run("  " + c.Found) { Foreground = B(Color.FromRgb(0x9A, 0x9D, 0xA6)) } },
            });
            if (c.Level != HealthLevel.Good && c.Fix.Length > 0) txt.Children.Add(new TextBlock { Text = Loc.T(c.Fix), FontSize = 12, Foreground = B(A(col, 0xDD)), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
            Grid.SetColumn(txt, 1);
            line.Children.Add(txt);
            _checks.Children.Add(line);
        }
    }

    static string Speed(double bytesPerSecond)
    {
        double bits = bytesPerSecond * 8;
        return bits >= 1e6 ? $"{bits / 1e6:0.0} Mb/s" : $"{bits / 1e3:0} kb/s";
    }
}
