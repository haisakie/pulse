using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Pulse.Core;
using Pulse.Ui;
using Pulse.Core.Measurement;
using Path = System.Windows.Shapes.Path;

namespace Pulse.Pages;

/// <summary>
/// PC (the target design): your real hardware names in huge type, one row each (processor, graphics card, memory,
/// system drive), each with its live line or bar and one number. Choosing a row opens it in place with a sentence
/// about it and the page that does more. Above: what to fix, in one line, with Show the steps and Run checkup. Below:
/// the PC's groups (Overview, Boost, Test, Clean up, Protect, Guides), each with one fact. Nothing is drawn: no
/// picture of a PC, and a reading Windows doesn't give is left out, not guessed.
/// </summary>
public sealed class PcPage : UserControl, IPage
{
    static MainWindow W => MainWindow.Instance;
    static double WinW => Math.Max(MainWindow.WindowSize.Width, 800);
    static double WinH => Math.Max(MainWindow.WindowSize.Height, 600);

    readonly Grid _root = new();
    readonly TextBlock _fixText = new() { FontSize = 18, Foreground = new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF)), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    readonly StackPanel _fixButtons = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    readonly Grid _fix = new();
    readonly Grid _rows = new();
    readonly Grid _groups = new();
    readonly List<Row> _all = new();
    readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
    GpuSensors _sensors;
    PdhSum _zone, _zoneLow;
    double? _cpuTemp, _gpuTemp;
    bool _reading;
    readonly Core.Monitor.TopTasks _top = new();
    DateTime _topAt;
    Row _open;
    string _fixPage = "lag";
    (int Speed, string Ddr, string Part)? _ramSlow;

    sealed class Row
    {
        public string Key;
        public Grid Root;
        public TextBlock Name, Value, Unit, Value2, Unit2, More, BarLabel;
        public StackPanel Tasks;
        public Core.Monitor.TopTasks.Kind Kind;
        public Button Link;
        public string Page;
        public Path Line;
        public Grid Bar;
        public Border BarFill;
        public RowDefinition Def;
    }

    public PcPage()
    {
        Content = _root;
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition());
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // ── What to fix, in one line ──
        _fix.ColumnDefinitions.Add(new ColumnDefinition());
        _fix.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _fix.Children.Add(_fixText);
        Grid.SetColumn(_fixButtons, 1);
        _fix.Children.Add(_fixButtons);
        _root.Children.Add(_fix);

        // ── The hardware rows ──
        Grid.SetRow(_rows, 1);
        _root.Children.Add(_rows);
        AddRow("cpu", HardwareNames.Cpu(SystemInfo.Cpu), "%", true);
        AddRow("gpu", HardwareNames.Gpu(SystemInfo.Gpus.Select(g => g.Name).FirstOrDefault(n => Core.PcDiagnostics.IsDiscrete(n)) ?? SystemInfo.Gpus.FirstOrDefault()?.Name ?? "Graphics"), "%", true);
        AddRow("ram", $"{Math.Round(SystemInfo.TotalRam / 1073741824.0):0} GB RAM", "% in use", false);
        AddRow("drive", Loc.F("Drive {0}", SystemInfo.SystemDrive.Name.TrimEnd('\\', ':')), Loc.T("GB free"), false);

        // ── The PC's groups, one fact each ──
        Grid.SetRow(_groups, 2);
        _root.Children.Add(_groups);
        foreach (var (name, key, fact) in new[]
        {
            ("Overview", "monitor", "Health, checkup, your week"),
            ("Boost", "tweaks", "Tweaks, input lag, graphics card"),
            ("Test", "measure", "Measure a change, speed test"),
            ("Clean up", "cleanup", "Free space, startup apps"),
            ("Protect", "security", "Security, undo and restore"),
            ("Guides", "guide", "Fix stutter, build and upgrade"),
        })
            AddGroup(name, key, fact);

        _tick.Tick += (_, _) => Tick();
        Action fit = () => Dispatcher.BeginInvoke(new Action(Fit));
        Action stats = () => Dispatcher.BeginInvoke(new Action(Tick));
        Loaded += (_, _) => { MainWindow.PadsChanged += fit; LiveStats.Updated += stats; Fit(); };
        Unloaded += (_, _) => { MainWindow.PadsChanged -= fit; LiveStats.Updated -= stats; };
        IsVisibleChanged += (_, _) => { if (IsVisible) _tick.Start(); else _tick.Stop(); };
        SizeChanged += (_, _) => Fit();
    }

    public void OnShown(object parameter)
    {
        Fit();
        Tick();
        _ = CheckAsync();
    }

    // ───────── Rows ─────────

    void AddRow(string key, string name, string unit, bool line)
    {
        var r = new Row { Key = key, Def = new RowDefinition { Height = new GridLength(1, GridUnitType.Star) } };
        _rows.RowDefinitions.Add(r.Def);
        var g = new Grid { Background = Brushes.Transparent, Cursor = Cursors.Hand, ClipToBounds = true, Focusable = true, FocusVisualStyle = null };
        System.Windows.Automation.AutomationProperties.SetName(g, name);
        Grid.SetRow(g, _rows.RowDefinitions.Count - 1);
        g.Children.Add(new Border { BorderBrush = new SolidColorBrush(Color.FromArgb(0x29, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(0, 1, 0, 0), IsHitTestVisible = false });
        // The name, the same size on every row; a long one shrinks to fit instead of being cut off.
        r.Name = new TextBlock { Text = name, FontFamily = (FontFamily)FindResource("DisplayFont"), FontWeight = FontWeights.ExtraBold, Foreground = Brushes.White };
        g.Children.Add(new Viewbox { Child = r.Name, StretchDirection = StretchDirection.DownOnly, Stretch = Stretch.Uniform, Margin = new Thickness(-3, 16, 0, 0), VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left });
        var value = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 16, 0, 0) };
        r.Value = new TextBlock { FontWeight = FontWeights.Medium, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Bottom };
        r.Unit = new TextBlock { Text = unit, FontSize = 16, Foreground = (Brush)FindResource("TextDimBrush"), Margin = new Thickness(8, 0, 0, 8), VerticalAlignment = VerticalAlignment.Bottom, MinWidth = 60 };
        value.Children.Add(r.Value);
        value.Children.Add(r.Unit);
        // Processor and graphics card: their temperature beside their load, when Windows reports it.
        r.Value2 = new TextBlock { FontWeight = FontWeights.Medium, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(28, 0, 0, 0), Visibility = Visibility.Collapsed };
        r.Unit2 = new TextBlock { Text = "°C", FontSize = 16, Foreground = (Brush)FindResource("TextDimBrush"), Margin = new Thickness(8, 0, 0, 8), VerticalAlignment = VerticalAlignment.Bottom, Visibility = Visibility.Collapsed };
        value.Children.Add(r.Value2);
        value.Children.Add(r.Unit2);
        g.Children.Add(value);
        if (line)
        {
            r.Line = new Path { Stroke = new SolidColorBrush(Color.FromArgb(0x9E, 0xFF, 0xFF, 0xFF)), StrokeThickness = 1.5, Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 8), IsHitTestVisible = false, StrokeLineJoin = PenLineJoin.Round };
            g.Children.Add(r.Line);
        }
        else
        {
            r.Bar = new Grid { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 22), IsHitTestVisible = false };
            r.Bar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            r.Bar.RowDefinitions.Add(new RowDefinition { Height = new GridLength(6) });
            r.BarLabel = new TextBlock { FontSize = 14, Foreground = new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF)), Margin = new Thickness(0, 0, 0, 12) };
            r.Bar.Children.Add(r.BarLabel);
            var track = new Border { Background = new SolidColorBrush(Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF)) };
            r.BarFill = new Border { Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left };
            Grid.SetRow(track, 1); Grid.SetRow(r.BarFill, 1);
            r.Bar.Children.Add(track); r.Bar.Children.Add(r.BarFill);
            g.Children.Add(r.Bar);
        }
        // Opened: a sentence about it and the page that does more, under the name.
        var more = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Opacity = 0, IsHitTestVisible = false };
        r.More = new TextBlock { FontSize = 16, Foreground = new SolidColorBrush(Color.FromArgb(0xD6, 0xFF, 0xFF, 0xFF)), TextWrapping = TextWrapping.Wrap, LineHeight = 24 };
        more.Children.Add(r.More);
        // What uses the most of it right now, one program a line.
        r.Tasks = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        more.Children.Add(r.Tasks);
        r.Kind = key switch { "cpu" => Core.Monitor.TopTasks.Kind.Cpu, "gpu" => Core.Monitor.TopTasks.Kind.Gpu, "ram" => Core.Monitor.TopTasks.Kind.Memory, _ => Core.Monitor.TopTasks.Kind.Disk };
        r.Link = new Button { Style = (Style)FindResource("LinkButton"), Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
        more.Children.Add(r.Link);
        g.Children.Add(more);
        r.Root = g;
        g.Tag = more;
        g.MouseLeftButtonUp += (_, e) => { if (e.OriginalSource is DependencyObject d && IsInside(d, r.Link)) return; Toggle(r); };
        g.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { Toggle(r); e.Handled = true; } };
        _rows.Children.Add(g);
        _all.Add(r);
        var (text, link, page) = RowMore(key);
        r.More.Text = text;
        r.Link.Content = link;
        r.Page = page;
        r.Link.Click += (_, _) => W.Navigate(r.Page);
    }

    static bool IsInside(DependencyObject d, DependencyObject parent)
    {
        for (; d != null; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d)) if (d == parent) return true;
        return false;
    }

    /// <summary>One row opens (about 450 ms), the open one closes; choosing the open one again closes it.</summary>
    void Toggle(Row r)
    {
        _open = _open == r ? null : r;
        foreach (var x in _all)
        {
            bool on = x == _open;
            x.Def.Height = new GridLength(on ? 1.9 : 1, GridUnitType.Star);
            var more = (FrameworkElement)x.Root.Tag;
            more.IsHitTestVisible = on;
            if (Motion.Enabled) more.BeginAnimation(OpacityProperty, Motion.To(on ? 1 : 0, on ? 300 : 150, Motion.Out, on ? 200 : 0));
            else more.Opacity = on ? 1 : 0;
        }
        if (_open != null)
        {
            RefreshMore(_open);
            _top.Reset();
            _open.Tasks.Children.Clear();
            _open.Tasks.Children.Add(new TextBlock { Text = Loc.T("Looking at what's using it…"), FontSize = 15, Foreground = (Brush)FindResource("TextDimBrush") });
            _topAt = default;
            _ = ReadTopAsync(first: true);
        }
    }

    /// <summary>The programs using the most of the open row's part, read off the screen's thread every two seconds while it's open.</summary>
    async Task ReadTopAsync(bool first = false)
    {
        var row = _open;
        // Right after a click it always looks (twice for processor and disk, which count over time); after that
        // every two seconds, only while Vanta is the window in use.
        if (row == null || (!first && (MainWindow.Resting || !IsVisible || DateTime.UtcNow - _topAt < TimeSpan.FromSeconds(1.8)))) return;
        _topAt = DateTime.UtcNow;
        int n = WinH < 900 ? 3 : 5;
        List<Core.Monitor.TopTasks.Item> list;
        try
        {
            list = await Task.Run(() => { lock (_top) return _top.Read(row.Kind, n); });
            if (first && list.Count == 0 && row.Kind is Core.Monitor.TopTasks.Kind.Cpu or Core.Monitor.TopTasks.Kind.Disk)
            {
                await Task.Delay(1500);
                if (_open != row) return;
                _topAt = DateTime.UtcNow;
                list = await Task.Run(() => { lock (_top) return _top.Read(row.Kind, n); });
            }
        }
        catch { return; }
        if (_open != row) return;
        if (list.Count == 0 && row.Kind is Core.Monitor.TopTasks.Kind.Cpu or Core.Monitor.TopTasks.Kind.Disk && row.Tasks.Children.Count == 1) return; // first look: needs a second one
        row.Tasks.Children.Clear();
        if (list.Count == 0)
        {
            row.Tasks.Children.Add(new TextBlock { Text = row.Kind == Core.Monitor.TopTasks.Kind.Gpu ? Loc.T("Nothing is using the graphics card right now, or Windows doesn't report it.") : Loc.T("Nothing busy right now."), FontSize = 15, Foreground = (Brush)FindResource("TextDimBrush"), TextWrapping = TextWrapping.Wrap });
            return;
        }
        foreach (var t in list)
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 2) };
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            g.Children.Add(new TextBlock { Text = t.Name, FontSize = 16, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis });
            var v = new TextBlock { FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, TextAlignment = TextAlignment.Right,
                Text = row.Kind switch
                {
                    Core.Monitor.TopTasks.Kind.Memory => Format.Bytes(t.Value),
                    Core.Monitor.TopTasks.Kind.Disk => Format.Bytes(t.Value) + "/s",
                    _ => $"{t.Value * 100:0.#}%",
                } };
            Grid.SetColumn(v, 1);
            g.Children.Add(v);
            row.Tasks.Children.Add(g);
        }
    }

    (string Text, string Link, string Page) RowMore(string key) => key switch
    {
        "cpu" => (Loc.F("{0} threads.", SystemInfo.Threads), Loc.T("Open Health"), "monitor"),
        "gpu" => (SystemInfo.GpuText, Loc.T("Open GPU tuning"), "gpu"),
        "ram" => (Loc.T("Memory in use right now."), Loc.T("Open Health"), "monitor"),
        _ => (Loc.T("Space on the drive Windows is on."), Loc.T("Review files"), "cleanup"),
    };

    void RefreshMore(Row r)
    {
        try
        {
            switch (r.Key)
            {
                case "cpu":
                    r.More.Text = Loc.F("{0} threads.", SystemInfo.Threads) + (LiveStats.Cpu.Count > 0 ? " " + Loc.F("{0:0}% busy over the last {1} seconds on average.", LiveStats.Cpu.Average() * 100, LiveStats.Cpu.Count) : "") + " " + Loc.T("Using the most:");
                    break;
                case "gpu":
                    r.More.Text = SystemInfo.GpuText + ". " + Loc.T("Using the most:");
                    break;
                case "ram":
                    r.More.Text = _ramSlow is { } slow
                        ? Loc.F("Runs at {0} MHz, the base speed for {1}. If your sticks are rated faster, turning on XMP or EXPO in the BIOS gets it.", slow.Speed, slow.Ddr)
                        : Loc.F("{0} of {1} in use. Using the most:", Format.Bytes(LiveStats.RamUsedBytes), Format.Bytes(LiveStats.RamTotalBytes, 0));
                    if (_ramSlow != null) { r.Link.Content = Loc.T("Show the steps"); r.Page = "diagnose"; }
                    break;
                case "drive":
                    var d = SystemInfo.SystemDrive;
                    r.More.Text = Loc.F("{0} free of {1}. Reading and writing the most:", Format.Bytes(d.AvailableFreeSpace), Format.Bytes(d.TotalSize, 0));
                    break;
            }
        }
        catch { }
    }

    // ───────── Live readings ─────────

    void Tick()
    {
        if (MainWindow.Resting && _all[0].Value.Text.Length > 0) return;
        try
        {
            var cpu = _all[0];
            if (LiveStats.Cpu.Count > 0) { cpu.Value.Text = $"{LiveStats.CpuNow * 100:0}"; Draw(cpu.Line, LiveStats.Cpu, 0, 1); }

            // Graphics: its load and, when Windows or the NVIDIA driver reports it, its temperature.
            var gpu = _all[1];
            if (LiveStats.GpuNow is double g) { gpu.Value.Text = $"{g * 100:0}"; gpu.Unit.Text = "%"; Draw(gpu.Line, LiveStats.Gpu, 0, 1); }
            else { gpu.Value.Text = ""; gpu.Unit.Text = ""; }
            ShowTemp(gpu, _gpuTemp);
            ShowTemp(cpu, _cpuTemp);
            if (cpu.Value2.Visibility == Visibility.Visible)
                cpu.Value2.ToolTip = cpu.Unit2.ToolTip = Loc.T("From Windows' thermal zone: close to the processor's temperature on most PCs, not exact.");
            _ = ReadTempsAsync();

            var ram = _all[2];
            if (_ramSlow is { } slow)
            {
                ram.Value.Text = $"{slow.Speed}"; ram.Unit.Text = "MHz";
                ram.Value.Foreground = (Brush)FindResource("WarnBrush");
            }
            else if (LiveStats.RamTotalBytes > 0) { ram.Value.Text = $"{LiveStats.RamNow * 100:0}"; ram.Unit.Text = Loc.T("% in use"); }
            if (LiveStats.RamTotalBytes > 0)
                SetBar(ram, LiveStats.RamNow, Loc.F("{0} of {1} in use", Format.Bytes(LiveStats.RamUsedBytes), Format.Bytes(LiveStats.RamTotalBytes, 0)));

            var drive = _all[3];
            var d = SystemInfo.SystemDrive;
            if (d.TotalSize > 0)
            {
                drive.Value.Text = $"{d.AvailableFreeSpace / 1e9:0}";
                double used = d.TotalSize - d.AvailableFreeSpace;
                SetBar(drive, used / d.TotalSize, Loc.F("{0} of {1} used", Format.Bytes(used, 0), Format.Bytes(d.TotalSize, 0)));
            }
            if (_open != null) { RefreshMore(_open); _ = ReadTopAsync(); }
        }
        catch { }
    }

    static void ShowTemp(Row r, double? c)
    {
        var v = c is double t && t > 0 ? Visibility.Visible : Visibility.Collapsed;
        r.Value2.Visibility = r.Unit2.Visibility = v;
        if (c is double x) r.Value2.Text = $"{x:0}";
    }

    /// <summary>Processor (Windows' thermal zone) and graphics card temperatures, read off the screen's thread.</summary>
    async Task ReadTempsAsync()
    {
        if (_reading) return;
        _reading = true;
        try
        {
            (_cpuTemp, _gpuTemp) = await Task.Run(() =>
            {
                double? cpu = null, gpu = null;
                try
                {
                    _zone ??= new PdhSum(@"\Thermal Zone Information(*)\High Precision Temperature");
                    _zoneLow ??= new PdhSum(@"\Thermal Zone Information(*)\Temperature");
                    cpu = Core.Monitor.SystemMonitor.Kelvin(_zone.Sample(max: true), 10) ?? Core.Monitor.SystemMonitor.Kelvin(_zoneLow.Sample(max: true), 1);
                }
                catch { }
                try { _sensors ??= new GpuSensors(); gpu = _sensors.TemperatureC(); } catch { }
                try { if (Core.Gpu.Nvml.Device is IntPtr d && Core.Gpu.Nvml.Temperature(d, 0, out var t) == 0) gpu = t; } catch { }
                return (cpu, gpu);
            });
        }
        catch { }
        finally { _reading = false; }
    }

    static void Draw(Path p, IReadOnlyList<double> values, double lo, double hi)
    {
        if (p == null || values.Count < 2) return;
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            // Two invisible corner points fix the scale, so the line isn't stretched to its own range.
            c.BeginFigure(new Point(0, 0), false, false);
            c.LineTo(new Point(LiveStats.HistoryLength - 1, 100), false, false);
            int off = LiveStats.HistoryLength - values.Count;
            c.LineTo(new Point(off, 100 - Math.Clamp((values[0] - lo) / (hi - lo), 0, 1) * 96 - 2), false, false);
            for (int i = 1; i < values.Count; i++) c.LineTo(new Point(off + i, 100 - Math.Clamp((values[i] - lo) / (hi - lo), 0, 1) * 96 - 2), true, true);
        }
        g.Freeze();
        p.Data = g;
    }

    static void SetBar(Row r, double share, string label)
    {
        r.BarLabel.Text = label;
        double w = double.IsNaN(r.Bar.Width) ? r.Bar.ActualWidth : r.Bar.Width;
        if (w > 0) r.BarFill.Width = Math.Clamp(share, 0, 1) * w;
        r.BarFill.Tag = share;
    }

    // ───────── What to fix ─────────

    async Task CheckAsync()
    {
        List<Core.Input.LagFinding> lag;
        (int, string, string)? ram = null;
        try
        {
            (lag, ram) = await Task.Run(() =>
            {
                var l = Core.Input.LagCheck.Run().Where(f => f.State == Core.Input.LagState.Fix).ToList();
                (int, string, string)? r = null;
                try { r = Core.PcDiagnostics.RamAtBaseSpeed(); } catch { }
                return (l, r);
            });
        }
        catch { lag = new(); }
        _ramSlow = ram;
        int n = lag.Count + (ram != null ? 1 : 0);
        _fixText.Inlines.Clear();
        _fixButtons.Children.Clear();
        if (n == 0)
        {
            _fixText.Inlines.Add(new System.Windows.Documents.Run(Loc.T("Nothing to fix.")) { FontWeight = FontWeights.Bold, Foreground = Brushes.White });
            _fixText.Inlines.Add(new System.Windows.Documents.Run(" " + Loc.T("Input lag checks pass on this PC. A full checkup looks at more.")));
            AddFixButton(Loc.T("Run checkup"), "diagnose", true);
        }
        else
        {
            _fixText.Inlines.Add(new System.Windows.Documents.Run(n == 1 ? Loc.T("1 thing to fix.") : Loc.F("{0} things to fix.", n)) { FontWeight = FontWeights.Bold, Foreground = Brushes.White });
            string first = ram is { } r ? Loc.F("Memory runs at {0} MHz, the base speed for {1}.", r.Item1, r.Item2) : lag[0].Title + ".";
            _fixText.Inlines.Add(new System.Windows.Documents.Run(" " + first));
            _fixPage = ram != null && lag.Count == 0 ? "diagnose" : "lag";
            AddFixButton(Loc.T("Show the steps"), _fixPage, true);
            AddFixButton(Loc.T("Run checkup"), "diagnose", false);
        }
        Tick();
    }

    void AddFixButton(string text, string page, bool main)
    {
        var b = new Button { Style = (Style)FindResource(main ? "CtaButton" : "CtaGlassButton"), Content = text, Margin = new Thickness(12, 0, 0, 0) };
        b.Click += (_, _) => W.Navigate(page);
        _fixButtons.Children.Add(b);
    }

    void AddGroup(string name, string key, string fact)
    {
        _groups.ColumnDefinitions.Add(new ColumnDefinition());
        var b = new Button { Style = (Style)FindResource("BareButton"), HorizontalContentAlignment = HorizontalAlignment.Stretch, ToolTip = Loc.F("Open {0}", Loc.T(name)) };
        var sp = new StackPanel();
        sp.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)), Margin = new Thickness(0, 0, 0, 16) });
        sp.Children.Add(new TextBlock { Text = Loc.T(name), FontSize = 19, FontWeight = FontWeights.Bold, Foreground = Brushes.White });
        sp.Children.Add(new TextBlock { Text = Loc.T(fact), FontSize = 15, Foreground = (Brush)FindResource("TextDimBrush"), Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
        b.Content = sp;
        b.Click += (_, _) => W.Navigate(key);
        Grid.SetColumn(b, _groups.ColumnDefinitions.Count - 1);
        b.Margin = new Thickness(_groups.ColumnDefinitions.Count == 1 ? 0 : 14, 0, 14, 0);
        _groups.Children.Add(b);
    }

    // ───────── Sizes ─────────

    void Fit()
    {
        double l = MainWindow.PadLeft, r = MainWindow.PadRight;
        _fix.Margin = new Thickness(l, Math.Clamp(WinH * 0.09, 64, 112) - 64, r, 0);
        _rows.Margin = new Thickness(l, Math.Clamp(WinH * 0.05, 24, 60), 0, Math.Clamp(WinH * 0.04, 24, 48));
        _groups.Margin = new Thickness(l, 0, r, 30);
        double name = Math.Clamp(WinW * 0.043, 38, 92), value = Math.Clamp(WinW * 0.035, 34, 74);
        double lineW = WinW * 0.49;
        foreach (var x in _all)
        {
            x.Name.FontSize = name;
            ((FrameworkElement)x.Name.Parent).MaxWidth = Math.Max(200, WinW - l - Math.Clamp(WinW * 0.035, 34, 74) * 4 - r - 40);
            x.Value.FontSize = value;
            x.Value2.FontSize = value * 0.8;
            ((FrameworkElement)x.Value.Parent).Margin = new Thickness(0, 16, r, 0);
            if (x.Line != null) { x.Line.Width = lineW; x.Line.Height = Math.Max(30, (_rows.ActualHeight > 0 ? _rows.ActualHeight / 4 : WinH * 0.16) * 0.44); }
            if (x.Bar != null)
            {
                x.Bar.Width = lineW - r;
                x.Bar.Margin = new Thickness(0, 0, r, 22);
                if (x.BarFill.Tag is double s) x.BarFill.Width = Math.Clamp(s, 0, 1) * x.Bar.Width;
            }
            var more = (FrameworkElement)x.Root.Tag;
            more.Margin = new Thickness(0, 16 + name * 1.25, 0, 0);
            more.MaxWidth = WinW * 0.38;
        }
    }
}

/// <summary>Hardware names as people say them: "i5-14400F", "Ryzen 7 7800X3D", "RTX 5060".</summary>
public static class HardwareNames
{
    public static string Cpu(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Processor";
        var s = System.Text.RegularExpressions.Regex.Replace(name, @"\((R|TM|tm|r)\)|®|™|@.*$", "");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"with Radeon.*$|\b(\d+(th|rd|nd|st) Gen|Intel|AMD|Core|Processor|CPU|\d+-Core)\b", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\s+", " ").Trim();
        return s.Length > 0 ? s : name.Trim();
    }

    public static string Gpu(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Graphics";
        var s = System.Text.RegularExpressions.Regex.Replace(name, @"\((R|TM|tm|r)\)|®|™", "");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\b(NVIDIA|GeForce|AMD|Intel\(R\)|Intel)\b", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\s+", " ").Trim();
        return s.Length > 0 ? s : name.Trim();
    }
}
