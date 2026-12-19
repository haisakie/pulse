using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Pulse.Core;
using Pulse.Core.Clips;
using Pulse.Core.Measurement;
using Pulse.Ui;

namespace Pulse.Pages;

/// <summary>One card in the clip library.</summary>
public class ClipVm : Observable
{
    public ClipFile Clip { get; init; }
    ImageSource _image;
    bool _imageTried;
    /// <summary>The card picture, loaded the first time a card shows it (not for every clip up front).</summary>
    public ImageSource Image
    {
        get
        {
            if (_image == null && !_imageTried && Clip?.Thumbnail != null) { _imageTried = true; _image = ClipsPage.LoadImage(Clip.Thumbnail); }
            return _image;
        }
        set { _image = value; _imageTried = true; Raise(); }
    }
    public string Info { get; init; }

    string _linkLabel;
    /// <summary>"Copy link", or how far making one has got ("Uploading 40%").</summary>
    public string LinkLabel { get => _linkLabel ?? Loc.T("Copy link"); set { _linkLabel = value; Raise(); } }
    /// <summary>A link for this card is being made.</summary>
    public bool Busy => _linkLabel != null;

    /// <summary>The day heading the card sits under: "Today", "Yesterday", "Monday", or "November 28".</summary>
    public string Day
    {
        get
        {
            var d = Clip.Created.Date; var today = DateTime.Today;
            if (d == today) return Loc.T("Today");
            if (d == today.AddDays(-1)) return Loc.T("Yesterday");
            if (d > today.AddDays(-7)) return CultureInfo.CurrentCulture.DateTimeFormat.GetDayName(d.DayOfWeek);
            if (d > today.AddDays(-14)) return Loc.T("Last week");
            return d.ToString("MMMM yyyy", CultureInfo.CurrentCulture);   // older: by month
        }
    }

    ImageSource _gameIcon;
    bool _gameIconAsked;
    /// <summary>The game's own icon, found in the background the first time a card shows it.</summary>
    public ImageSource GameIcon
    {
        get
        {
            if (!_gameIconAsked && Clip != null)
            {
                _gameIconAsked = true;
                var game = Clip.Game;
                _ = Task.Run(() => Pulse.Core.Games.GameIcons.For(game)).ContinueWith(t =>
                {
                    if (t.Result == null) return;
                    _gameIcon = t.Result;
                    Raise(nameof(GameIcon)); Raise(nameof(HasGameIcon)); Raise(nameof(NoGameIcon));
                }, TaskScheduler.FromCurrentSynchronizationContext());
            }
            return _gameIcon;
        }
    }
    public Visibility HasGameIcon => _gameIcon != null ? Visibility.Visible : Visibility.Collapsed;
    public Visibility NoGameIcon => _gameIcon == null ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>"0:30", "1:24" for the corner of the card (empty when the length can't be read).</summary>
    public string Duration => Clip.Seconds <= 0 ? "" : TimeSpan.FromSeconds(Math.Round(Clip.Seconds)) is var t && t.TotalHours >= 1
        ? t.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture) : t.ToString(@"m\:ss", CultureInfo.InvariantCulture);
    public bool HasDuration => Clip.Seconds > 0;
    public string FavGlyph => Clip.Favorite ? "\uE735" : "\uE734";
    /// <summary>Still only in Vanta: the card shows "Not saved" and a Save button.</summary>
    public Visibility UnsavedVisibility => Clip.Saved ? Visibility.Collapsed : Visibility.Visible;
    string _saveLabel;
    /// <summary>"Save", or how far saving has got.</summary>
    public string SaveLabel { get => _saveLabel ?? Loc.T("Save"); set { _saveLabel = value; Raise(); } }
    public Brush FavBrush => Clip.Favorite ? new SolidColorBrush(Color.FromRgb(0xFB, 0xBF, 0x24)) : null;
    /// <summary>The bottom bar's star: gold when a favorite, else dim.</summary>
    public Brush FavBrushOrDim => Clip.Favorite ? new SolidColorBrush(Color.FromRgb(0xFB, 0xBF, 0x24)) : (Brush)Application.Current.TryFindResource("TextDimBrush") ?? Brushes.Gray;

    bool _selecting, _selected;
    /// <summary>The library is in "select" mode (cards show a check circle).</summary>
    public bool Selecting { get => _selecting; set { if (Set(ref _selecting, value)) { Raise(nameof(SelectVisibility)); Raise(nameof(DeleteVisibility)); } } }
    public bool Selected
    {
        get => _selected;
        set { if (Set(ref _selected, value)) { Raise(nameof(CheckVisibility)); Raise(nameof(CheckBrush)); } }
    }
    public Visibility SelectVisibility => _selecting ? Visibility.Visible : Visibility.Collapsed;
    public Visibility DeleteVisibility => _selecting ? Visibility.Collapsed : Visibility.Visible;
    public Visibility CheckVisibility => _selected ? Visibility.Visible : Visibility.Collapsed;
    public Brush CheckBrush => _selected ? new SolidColorBrush(Color.FromRgb(0xF2, 0xEF, 0xE8)) : new SolidColorBrush(Color.FromArgb(0x66, 0, 0, 0));
}

public partial class ClipsPage : UserControl, IPage, IReleasable, IKeepAlive
{
    static ClipSettings S => TweakEngine.State.Clips ??= new ClipSettings();

    readonly DispatcherTimer _usage = new() { Interval = TimeSpan.FromSeconds(2) };
    readonly DispatcherTimer _playerTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    bool _loading, _capturingHotkey, _dragging, _playing;
    List<Core.Clips.Encoder> _encoders = new();
    ClipVm _open;

    public ClipsPage()
    {
        InitializeComponent();
        LibraryPanel.SizeChanged += (_, e) => FitCards(e.NewSize.Width + 16);
        Scroll.ScrollChanged += (_, _) => FitCards(LibraryPanel.ActualWidth + 16);
        _usage.Tick += (_, _) => UpdateUsage();
        _playerTimer.Tick += (_, _) => PlayerTick();
        ClipsService.Changed += OnClipsChanged;
        ClipsService.Saved += OnClipSaved;
        Core.Games.MomentLog.Added += OnMoments;
        MatchService.MatchAdded += _ => Dispatcher.InvokeAsync(LoadLibrary);
        // Leaving the page stops the player too (it used to keep ticking, and playing, in the background).
        Unloaded += (_, _) => { StopPreview(fade: false); OnLeft(); };
        _reload.Tick += (_, _) => { _reload.Stop(); LoadLibrary(); };
        _playerTimer.Interval = TimeSpan.FromMilliseconds(33);
        Timeline.Seek += Timeline_Seek;
        Timeline.SelectionChanged += UpdateTimes;
        Timeline.SelectionChanged += SchedulePrep;
        Timeline.SelectionChanged += () => { if (Timeline.Start > 0.05 || Timeline.End < Timeline.Duration - 0.05) _thumbDirty = true; };
        Timeline.PreviewMouseLeftButtonUp += Timeline_MouseUp;
        PlayerLayer.PreviewKeyDown += Player_KeyDown;
        InitClipScreen();
    }

    /// <summary>Leaving the page stops the player too (it used to keep ticking, and playing, in the background).</summary>
    public void OnLeft() { _usage.Stop(); if (PlayerLayer.Visibility == Visibility.Visible && _fs == null) ClosePlayer(); }

    void OnClipsChanged() => Dispatcher.InvokeAsync(UpdateStatus);
    void OnClipSaved(string _) => Dispatcher.InvokeAsync(LoadLibrary);

    /// <summary>A match's kills arrived while a clip from it is open: mark them now instead of on the next open.</summary>
    void OnMoments() => Dispatcher.InvokeAsync(() =>
    {
        if (_open == null || Timeline.Duration <= 0.1) return;
        if (ClipLibrary.LoadEnd(_open.Clip.Path) is not DateTime end) return;
        Timeline.Moments = Core.Games.MomentLog.ForClip(end, Timeline.Duration);
        MomentsLegend.Visibility = Timeline.Moments.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    });

    /// <summary>Pulse dropped this screen (hidden in the tray): let go of everything that would keep it alive.</summary>
    public void Release()
    {
        ClipsService.Changed -= OnClipsChanged;
        ClipsService.Saved -= OnClipSaved;
        Core.Games.MomentLog.Added -= OnMoments;
        CloseViewer();
        try { ClosePlayer(); } catch { }
        _usage.Stop(); _reload.Stop(); _fsIdle.Stop();
        _watcher?.Dispose(); _watcher = null; _waitingWatcher?.Dispose(); _waitingWatcher = null;
        _allClips = new();
        ClipGrid.ItemsSource = null;
        _shown = new(); _cards = null; _visible = PageSize;
    }

    public async void OnShown(object parameter)
    {
        _usage.Start();
        if (parameter as string == "newest") { _view = "all"; _settingsOpen = false; Scroll?.ScrollToTop(); }
        if (parameter as string == "matches") { _view = "matches"; _matchFilter = null; _settingsOpen = false; Scroll?.ScrollToTop(); }
        // From the clip popup: open that clip in the player as soon as the library has it.
        if (parameter is string open && open.StartsWith("open:", StringComparison.Ordinal))
        {
            _view = "all"; _settingsOpen = false;
            _openWhenLoaded = open[5..];
            if (OpenWaiting()) _openWhenLoaded = null;
        }
        // Clips from the sidebar: the clip screen with your newest clip (paused), when there is one and nothing is open.
        if (parameter == null && PlayerLayer.Visibility != Visibility.Visible && !_settingsOpen && S.Enabled)
        {
            _openWhenLoaded = Newest; _startPaused = true;
            if (OpenWaiting()) _openWhenLoaded = null;
        }
        UpdateStatus();
        LoadLibrary(); // your clips first; the encoder check below can take a moment
        WatchFolder();
        // The settings (dozens of rows of choices) are only built when they're on screen: building them on every visit
        // held the window up for about 0.2 s right as the page arrived.
        _settingsStale = true;
        if (_settingsOpen) await BuildSettings();
        else _ = LoadEncoders();
        UpdateStatus();
    }

    bool _settingsStale = true;

    async Task BuildSettings()
    {
        _settingsStale = false;
        BuildChips();
        await LoadEncoders();
        ShowSettings();
    }

    // Clips saved while the page is open, by a second copy, or moved into the folder by hand show up on their own.
    FileSystemWatcher _watcher, _waitingWatcher;
    readonly System.Windows.Threading.DispatcherTimer _reload = new() { Interval = TimeSpan.FromMilliseconds(700) };

    /// <summary>Your clips folder (and its game folders), and where new clips wait until you save them.</summary>
    void WatchFolder()
    {
        _watcher = Watch(_watcher, S.ClipsFolder, sub: true);
        _waitingWatcher = Watch(_waitingWatcher, ClipSettings.UnsavedFolder, sub: false);
    }

    FileSystemWatcher Watch(FileSystemWatcher had, string folder, bool sub)
    {
        if (had?.Path == folder) return had;
        had?.Dispose();
        if (string.IsNullOrEmpty(folder)) return null;
        try
        {
            Directory.CreateDirectory(folder);
            var w = new FileSystemWatcher(folder, "*.mp4") { NotifyFilter = NotifyFilters.FileName, IncludeSubdirectories = sub, EnableRaisingEvents = true };
            FileSystemEventHandler h = (_, _) => Dispatcher.InvokeAsync(() => { _reload.Stop(); _reload.Start(); });
            w.Created += h;
            w.Deleted += h;
            w.Renamed += (s, e) => h(s, e);
            return w;
        }
        catch { return null; }
    }

    async Task LoadEncoders()
    {
        if (!Ffmpeg.Installed) return;
        try { _encoders = await Encoders.Available(); } catch { _encoders = new(); }
        BuildCodecChips();
    }

    // ───────── Turning Clips on and off ─────────

    async void Enable_Click(object sender, RoutedEventArgs e)
    {
        EnableBtn.IsEnabled = false;
        SetupPanel.Visibility = Visibility.Visible;
        try
        {
            if (!Ffmpeg.Installed)
            {
                SetupText.Text = Loc.T("Downloading FFmpeg from Vanta's GitHub release…");
                var progress = new Progress<double>(p =>
                {
                    SetupBar.Width = Math.Max(0, ((FrameworkElement)SetupBar.Parent).ActualWidth * p);
                    SetupText.Text = Loc.F("Downloading FFmpeg… {0}%", (int)(p * 100));
                });
                await Ffmpeg.Install(progress, CancellationToken.None);
            }
            SetupText.Text = Loc.T("Checking which video encoders your graphics card has…");
            Encoders.Forget();
            await LoadEncoders();
            if (_encoders.Count == 0) throw new InvalidOperationException(Loc.T("FFmpeg didn't find a video encoder that works on this PC."));
            // Pick the best format this card can do well: H.264 stays the default because it plays everywhere.
            if (!_encoders.Any(x => x.Codec == S.Codec)) S.Codec = "h264";
            S.Enabled = true;
            TweakEngine.Save();
            TweakEngine.AddLog("clips", "Turned on Clips");
            ClipsService.Restart();
            SetupPanel.Visibility = Visibility.Collapsed;
            ShowSettings();
            UpdateStatus();
            LoadLibrary();
            var gpu = Encoders.Pick(_encoders, S.Codec);
            MainWindow.Instance.Toast(gpu is { Hardware: true }
                ? Loc.F("Clips is on. Recording uses your {0} graphics card's encoder.", gpu.Vendor)
                : Loc.T("Clips is on. Your graphics card's encoder wasn't found, so recording uses the processor."));
        }
        catch (Exception ex)
        {
            SetupText.Text = ex.Message;
            await MainWindow.Instance.Alert("Clips couldn't be set up", ex.Message);
        }
        finally { EnableBtn.IsEnabled = true; }
    }

    async void Disable_Click(object sender, RoutedEventArgs e)
    {
        S.Enabled = false;
        TweakEngine.Save();
        ClipsService.Restart();
        if (S.StartWithWindows) { S.StartWithWindows = false; ClipsService.SetStartWithWindows(false); TweakEngine.Save(); }
        TweakEngine.AddLog("clips", "Turned off Clips");
        UpdateStatus();
        if (await MainWindow.Instance.Confirm("Remove the recording engine too?",
                "Clips is off. Your clips stay where they are. You can also delete the FFmpeg download (about 65 MB); Vanta downloads it again if you turn Clips back on.",
                "Remove it", "Keep it"))
        {
            Ffmpeg.Uninstall();
            Encoders.Forget();
            UpdateStatus();
        }
    }

    // ───────── Status ─────────

    void UpdateStatus()
    {
        bool on = S.Enabled && Ffmpeg.Installed;
        PitchCard.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        StatusCard.Visibility = on && _settingsOpen ? Visibility.Visible : Visibility.Collapsed;
        NowBar.Visibility = on && !_settingsOpen ? Visibility.Visible : Visibility.Collapsed;
        // Your clips come first; settings open from the Settings button.
        SettingsCard.Visibility = on && _settingsOpen ? Visibility.Visible : Visibility.Collapsed;
        LibraryPanel.Visibility = on && _settingsOpen ? Visibility.Collapsed : Visibility.Visible;
        if (!on) return;

        var hk = ClipsService.HotkeyText(S.HotkeyModifiers, S.HotkeyKey);
        HotkeyBig.Text = hk;
        HotkeyHint.Text = Loc.F("saves the last {0}", LengthText(S.ReplaySeconds));
        Brush dot;
        switch (ClipsService.State)
        {
            case ClipsState.Recording:
                dot = (Brush)FindResource("GoodBrush");
                StatusTitle.Text = ClipsService.Game != null ? Loc.F("Recording {0}", ClipsService.Game) : Loc.T("Recording");
                StatusText.Text = Loc.T("The replay is ready. Press the hotkey any time to save it.");
                break;
            case ClipsState.WaitingForGame:
                dot = (Brush)FindResource("InfoBrush");
                StatusTitle.Text = Loc.T("Ready: waiting for a game");
                StatusText.Text = Loc.T("Recording starts by itself when you play, and stops when the game closes. Nothing runs until then.");
                break;
            case ClipsState.Problem:
                dot = (Brush)FindResource("WarnBrush");
                StatusTitle.Text = Loc.T("Clips needs attention");
                StatusText.Text = Loc.T(ClipsService.Problem);
                break;
            default:
                dot = (Brush)FindResource("TextFaintBrush");
                StatusTitle.Text = Loc.T("Starting…");
                StatusText.Text = "";
                break;
        }
        StatusDot.Fill = dot;
        NowDot.Fill = dot;
        NowTitle.Text = StatusTitle.Text;
        NowHotkey.Text = hk;
        NowHint.Text = HotkeyHint.Text;
        NowSaveBtn.Visibility = ClipsService.State == ClipsState.Recording ? Visibility.Visible : Visibility.Collapsed;
        SaveNowBtn.IsEnabled = ClipsService.State == ClipsState.Recording;
        HotkeyWarn.Text = ClipsService.HotkeyWorks ? "" : Loc.T("Another app already uses this hotkey (often NVIDIA's overlay or Medal). Pick a different one.");
        if (ClipsService.VoiceError != null) VoiceText.Text = Loc.T(ClipsService.VoiceError);
        // Name the exact hotkey another app already has, so it's clear which one to change.
        var taken = new List<string>();
        if (!ClipsService.QuickOk) taken.Add(ClipsService.HotkeyText(S.QuickModifiers, S.QuickKey));
        if (!ClipsService.ShotOk) taken.Add(ClipsService.HotkeyText(S.ScreenshotModifiers, S.ScreenshotKey));
        if (!ClipsService.SessionOk) taken.Add(ClipsService.HotkeyText(S.SessionModifiers, S.SessionKey));
        if (!ClipsService.MarkOk) taken.Add(ClipsService.HotkeyText(S.BookmarkModifiers, S.BookmarkKey));
        ExtraWarn.Text = taken.Count == 0 ? "" : Loc.F("Another app already uses {0}. Click it and pick a different key.", string.Join(", ", taken));
        UpdateUsage();
    }

    void UpdateUsage()
    {
        if (MainWindow.Instance?.Quiet == true) return; // Pulse is behind a game or minimized
        if (StatusCard.Visibility != Visibility.Visible) return;
        SessionNowText.Text = ClipsService.SessionActive
            ? Loc.F("Stop recording ({0})", TimeSpan.FromSeconds(ClipsService.SessionSeconds).ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture))
            : Loc.T("Start recording");
        SessionNowBtn.IsEnabled = ClipsService.State == ClipsState.Recording;
        CostBtn.IsEnabled = ClipsService.State == ClipsState.Recording && !_costRunning;
        if (ClipsService.State != ClipsState.Recording) { UsageText.Text = Loc.T("Using nothing right now."); return; }
        var enc = ClipsService.Encoder;
        string encText = enc == null ? "" : enc.Hardware ? Loc.F("{0} graphics card encoder ({1})", enc.Vendor, CodecName(enc.Codec)) : Loc.T("processor encoder (no graphics card encoder found)");
        // The whole cost, as Task Manager counts it (Pulse + its recorder), so it can be compared with other clippers.
        UsageText.Text = Loc.F(ClipsService.OnDisk
                ? "{0} s of replay on your drive · Vanta + recorder use {1} of memory · recorder CPU {2}% · {3}"
                : "{0} s of replay in memory · Vanta + recorder use {1} of memory · recorder CPU {2}% · {3}",
            (int)ClipsService.BufferSeconds, Format.Bytes(ClipsService.TotalMemory), ClipsService.CpuPercent.ToString("0.0", CultureInfo.CurrentCulture), encText);
    }

    static string CodecName(string c) => c switch { "hevc" => "HEVC", "av1" => "AV1", _ => "H.264" };
    static string LengthText(int s) => s >= 60 ? Loc.F("{0} min", s / 60) : Loc.F("{0} s", s);

    async void SaveNow_Click(object sender, RoutedEventArgs e)
    {
        SaveNowBtn.IsEnabled = false;
        var path = await ClipsService.SaveClip();
        SaveNowBtn.IsEnabled = ClipsService.State == ClipsState.Recording;
        if (path != null) LoadLibrary();
    }

    // ───────── Settings ─────────

    static readonly (string Label, int Res, int Fps, int Mbps)[] Presets =
    {
        ("Light", 1080, 60, 20), ("Balanced", 0, 60, 40), ("High", 0, 60, 70),
    };

    void BuildChips()
    {
        Fill(LengthChips, "len", new[] { ("15 s", "15"), ("30 s", "30"), ("1 min", "60"), ("2 min", "120"), ("5 min", "300") });
        Fill(QualityChips, "q", Presets.Select(p => (p.Label, p.Label)).ToArray());
        Fill(GameVolChips, "gv", new[] { ("50%", "50"), ("75%", "75"), ("100%", "100"), ("150%", "150") });
        Fill(MicVolChips, "mv", new[] { ("50%", "50"), ("75%", "75"), ("100%", "100"), ("150%", "150") });
        // Microphones plugged in now; a chosen one that's unplugged stays listed so the choice isn't lost.
        var mics = AudioCapture.Microphones();
        var micChips = new List<(string, string)> { ("Windows default", "") };
        micChips.AddRange(mics.Select(m => (m.Name, m.Id)));
        if (!string.IsNullOrEmpty(S.MicDevice) && !mics.Any(m => m.Id == S.MicDevice)) micChips.Add(("Chosen microphone (unplugged)", S.MicDevice));
        Fill(MicDeviceChips, "micdev", micChips.ToArray());
        Fill(ResChips, "res", new[] { ("Native", "native"), ("1440p", "1440"), ("1080p", "1080"), ("720p", "720") });
        Fill(FpsChips, "fps", new[] { ("30", "30"), ("60", "60"), ("120", "120"), ("144", "144") });
        Fill(BitrateChips, "br", new[] { ("15 Mbps", "15"), ("25 Mbps", "25"), ("40 Mbps", "40"), ("60 Mbps", "60"), ("80 Mbps", "80"), ("120 Mbps", "120") });
        Fill(QuickLenChips, "qlen", new[] { ("10 s", "10"), ("15 s", "15"), ("30 s", "30") });
        Fill(SyncChips, "sync", new[] { ("100 ms earlier", "-100"), ("50 ms earlier", "-50"), ("In sync", "0"), ("50 ms later", "50"), ("100 ms later", "100") });
        Fill(LimitChips, "lim", new[] { ("10 GB", "10"), ("30 GB", "30"), ("100 GB", "100"), ("No limit", "0") });
        ThemePreview.Frame = new InputFrame { Keys = new[] { 0x57, 0x10 }, Mouse = (int)Pulse.Core.Clips.MouseButton.Left };
        InputOverlayView.Layout = S.InputLayout ?? "compact";
        InputOverlayView.OverlaySize = S.InputSize ?? "M";
        Fill(InputCornerChips, "icorner", new[] { ("Top right", "TopRight"), ("Top left", "TopLeft"), ("Bottom right", "BottomRight"), ("Bottom left", "BottomLeft") });
        Fill(InputThemeChips, "itheme", InputOverlayView.Themes.Select(t => (t.Name, t.Id)).ToArray());
        Fill(InputLayoutChips, "ilayout", new[] { ("Shooter keys", "compact"), ("Left of keyboard", "full"), ("WASD only", "minimal") });
        Fill(InputSizeChips, "isize", new[] { ("Small", "S"), ("Medium", "M"), ("Large", "L") });
        Fill(CornerChips, "corner", new[] { ("Top right", "TopRight"), ("Top left", "TopLeft"), ("Bottom right", "BottomRight"), ("Bottom left", "BottomLeft") });
        Fill(CaptureChips, "cap", new[] { ("The game", "game"), ("Whole screen", "screen") });
        int monitors = Math.Max(1, MonitorCount());
        Fill(MonitorChips, "mon", Enumerable.Range(0, monitors).Select(i => (Loc.F("Display {0}", i + 1), i.ToString(CultureInfo.InvariantCulture))).ToArray());
        BuildCodecChips();
    }

    void BuildCodecChips()
    {
        var codecs = new List<(string, string)> { ("H.264", "h264") };
        if (_encoders.Any(e => e.Hardware && e.Codec == "hevc")) codecs.Add(("HEVC", "hevc"));
        if (_encoders.Any(e => e.Hardware && e.Codec == "av1")) codecs.Add(("AV1", "av1"));
        Fill(CodecChips, "codec", codecs.ToArray());
        Mark(CodecChips, S.Codec);
    }

    void Fill(WrapPanel panel, string group, (string Label, string Value)[] items)
    {
        panel.Children.Clear();
        foreach (var (label, value) in items)
        {
            var rb = new RadioButton { Style = (Style)FindResource("Chip"), Content = Loc.T(label), GroupName = "clips-" + group, Tag = value, Margin = new Thickness(0, 3, 6, 3) };
            rb.Checked += (s, _) => { if (!_loading) Chip(group, (string)((FrameworkElement)s).Tag); };
            panel.Children.Add(rb);
        }
    }

    static void Mark(WrapPanel panel, string value)
    {
        foreach (var rb in panel.Children.OfType<RadioButton>()) rb.IsChecked = (string)rb.Tag == value;
    }

    void ShowSettings()
    {
        _loading = true;
        Mark(LengthChips, S.ReplaySeconds.ToString(CultureInfo.InvariantCulture));
        Mark(CornerChips, S.PopupCorner);
        Mark(InputCornerChips, S.InputCorner);
        Mark(InputThemeChips, S.InputTheme);
        Mark(InputLayoutChips, S.InputLayout ?? "compact");
        Mark(InputSizeChips, S.InputSize ?? "M");
        ThemePreview.Theme = S.InputTheme;
        Mark(GameVolChips, S.GameVolume.ToString(CultureInfo.InvariantCulture));
        Mark(MicVolChips, S.MicVolume.ToString(CultureInfo.InvariantCulture));
        Mark(MicDeviceChips, S.MicDevice ?? "");
        MicDeviceRow.Visibility = S.Microphone ? Visibility.Visible : Visibility.Collapsed;
        Mark(ResChips, S.Resolution);
        Mark(FpsChips, S.Fps.ToString(CultureInfo.InvariantCulture));
        Mark(BitrateChips, S.BitrateMbps.ToString(CultureInfo.InvariantCulture));
        Mark(LimitChips, S.StorageLimitGb.ToString(CultureInfo.InvariantCulture));
        Mark(SyncChips, S.AudioOffsetMs.ToString(CultureInfo.InvariantCulture));
        Mark(MonitorChips, S.Monitor.ToString(CultureInfo.InvariantCulture));
        Mark(CaptureChips, S.Capture);
        CaptureHint.Text = Environment.OSVersion.Version.Build < 22000
            ? Loc.T("Recording just the game's window needs Windows 11. On Windows 10, Vanta records the whole screen.")
            : S.Capture == "game"
                ? Loc.T("Records only the game's window, on whichever screen it's on. Discord and other windows on top stay out of your clips. If a game can't be recorded this way, Vanta records the whole screen instead.")
                : Loc.T("Records everything on the display picked below, including windows on top of the game.");
        Mark(CodecChips, S.Codec);
        var preset = Presets.FirstOrDefault(p => (p.Res == 0 ? "native" : p.Res.ToString(CultureInfo.InvariantCulture)) == S.Resolution && p.Fps == S.Fps && p.Mbps == S.BitrateMbps);
        Mark(QualityChips, preset.Label ?? "");
        // Memory: the replay is kept in RAM, so say what the chosen length actually uses, and warn on small-memory PCs.
        double replayBytes = S.BitrateMbps * 1_000_000.0 / 8 * (S.ReplaySeconds + 2);
        double ramGb = SystemInfo.TotalRam / 1073741824.0;
        QualityText.Text = Loc.F("{0} · {1} FPS · {2} Mbps", S.Resolution == "native" ? Loc.T("Native resolution") : S.Resolution + "p", S.Fps, S.BitrateMbps) + "\n" +
            (S.ReplayOnDisk
                ? Loc.F("Your {1} replay takes about {0} on your drive, so Vanta uses almost no memory for it.", Format.Bytes(replayBytes), LengthText(S.ReplaySeconds))
                : Loc.F("Uses about {0} of memory for your {1} replay. It doesn't cost FPS unless your PC runs low on memory.", Format.Bytes(replayBytes), LengthText(S.ReplaySeconds)));
        bool heavy = !S.ReplayOnDisk && ramGb > 0 && replayBytes > ramGb * 1073741824.0 * (ramGb <= 8.5 ? 0.08 : 0.15);
        QualityText.Foreground = (Brush)FindResource(heavy ? "WarnBrush" : "TextDimBrush");
        if (ClipsService.FitNote is string fit) QualityText.Text += "\n" + fit;
        if (heavy) QualityText.Text += "\n" + Loc.F("That's a lot for a PC with {0} GB. A shorter replay or Light quality keeps games from running short on memory.", Math.Round(ramGb));
        GameAudioSwitch.IsChecked = S.GameAudio;
        MicSwitch.IsChecked = S.Microphone;
        OnlyGamingSwitch.IsChecked = !S.OnlyWhileGaming; // the switch reads "clip the desktop too"
        DiskSwitch.IsChecked = S.ReplayOnDisk;
        TraySwitch.IsChecked = S.KeepRunningInTray;
        StartupSwitch.IsChecked = S.StartWithWindows;
        SeparateMicSwitch.IsChecked = S.SeparateMicTrack;
        AppTracksSwitch.IsChecked = S.AppTracks;
        InputSwitch.IsChecked = S.InputOverlay;
        VoiceSwitch.IsChecked = S.VoiceClip;
        VoicePhraseBox.Text = string.IsNullOrWhiteSpace(S.VoicePhrase) ? VoiceClip.DefaultPhrase : S.VoicePhrase;
        AppTracksRow.Visibility = AudioCapture.AppCaptureSupported ? Visibility.Visible : Visibility.Collapsed;
        CursorSwitch.IsChecked = S.RecordCursor;
        SoundSwitch.IsChecked = S.PlaySound;
        PopupSwitch.IsChecked = S.ShowSavedPopup;
        AutoClipSwitch.IsChecked = S.AutoClip;
        HighlightsSwitch.IsChecked = S.ValorantHighlights;
        PadViewerBox.Text = S.PadViewerUrl ?? "";
        InstantLinksSwitch.IsChecked = S.InstantLinks;
        LinkNameBox.Text = S.LinkName ?? "";
        ShowAccount();
        Account.Changed -= AccountChanged;
        Account.Changed += AccountChanged;
        _ = Account.Refresh();
        RecapSwitch.IsChecked = S.MatchRecaps;
        OpenAfterSwitch.IsChecked = S.OpenClipsAfterClip;
        SaveAutoSwitch.IsChecked = S.SaveAutomatically;
        FolderText.Text = S.ClipsFolder;
        HotkeyBtn.Content = ClipsService.HotkeyText(S.HotkeyModifiers, S.HotkeyKey);
        QuickBtn.Content = ClipsService.HotkeyText(S.QuickModifiers, S.QuickKey);
        ShotBtn.Content = ClipsService.HotkeyText(S.ScreenshotModifiers, S.ScreenshotKey);
        SessionBtn.Content = ClipsService.HotkeyText(S.SessionModifiers, S.SessionKey);
        MarkBtn.Content = ClipsService.HotkeyText(S.BookmarkModifiers, S.BookmarkKey);
        LinkKeyBtn.Content = ClipsService.HotkeyText(S.LinkModifiers, S.LinkKey);
        LinkKeySwitch.IsChecked = S.LinkHotkey;
        SessionSwitch.IsChecked = S.SessionHotkey;
        MarkSwitch.IsChecked = S.BookmarkHotkey;
        QuickSwitch.IsChecked = S.QuickClip;
        ShotSwitch.IsChecked = S.Screenshot;
        Mark(QuickLenChips, S.QuickSeconds.ToString(CultureInfo.InvariantCulture));
        _loading = false;
    }

    void Chip(string group, string v)
    {
        int n = int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var x) ? x : 0;
        switch (group)
        {
            case "len": S.ReplaySeconds = n; break;
            case "q":
                S.FitHeight = S.FitFps = 0; // a fresh pick: try it on this PC again
                var preset = Presets.First(x => x.Label == v);
                S.Resolution = preset.Res == 0 ? "native" : preset.Res.ToString(CultureInfo.InvariantCulture);
                S.Fps = preset.Fps; S.BitrateMbps = preset.Mbps;
                break;
            case "gv": S.GameVolume = n; break;
            case "mv": S.MicVolume = n; break;
            case "micdev": S.MicDevice = v; break;
            case "res": S.Resolution = v; S.FitHeight = S.FitFps = 0; break;
            case "fps": S.Fps = n; S.FitHeight = S.FitFps = 0; break;
            case "br": S.BitrateMbps = n; break;
            case "lim": S.StorageLimitGb = n; break;
            case "sync": S.AudioOffsetMs = n; break;
            case "qlen": S.QuickSeconds = n; break;
            case "mon": S.Monitor = n; break;
            case "cap": S.Capture = v; ShowSettings(); break;
            case "codec": S.Codec = v; break;
            case "icorner": S.InputCorner = v; VideoGrid_SizeChanged(null, null); break;
            case "itheme": S.InputTheme = v; ThemePreview.Theme = v; VideoGrid_SizeChanged(null, null); break;
            case "ilayout": S.InputLayout = v; InputOverlayView.Layout = v; RedrawOverlays(); break;
            case "isize": S.InputSize = v; InputOverlayView.OverlaySize = v; VideoGrid_SizeChanged(null, null); break;
            case "corner":
                S.PopupCorner = v; ClipToast.Corner = v;
                ClipToast.Show(Loc.T("Clip saved"), Loc.T("Your clip popup shows here"), true); // a preview
                break;
        }
        Changed(restart: group is not ("lim" or "qlen" or "corner" or "icorner" or "itheme"));
    }

    void Setting_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        S.GameAudio = GameAudioSwitch.IsChecked == true;
        S.Microphone = MicSwitch.IsChecked == true;
        S.OnlyWhileGaming = OnlyGamingSwitch.IsChecked != true;
        S.ReplayOnDisk = DiskSwitch.IsChecked == true;
        S.KeepRunningInTray = TraySwitch.IsChecked == true;
        S.SeparateMicTrack = SeparateMicSwitch.IsChecked == true;
        S.AppTracks = AppTracksSwitch.IsChecked == true;
        S.InputOverlay = InputSwitch.IsChecked == true;
        S.VoiceClip = VoiceSwitch.IsChecked == true;
        S.RecordCursor = CursorSwitch.IsChecked == true;
        S.PlaySound = SoundSwitch.IsChecked == true;
        S.ShowSavedPopup = PopupSwitch.IsChecked == true;
        S.AutoClip = AutoClipSwitch.IsChecked == true;
        S.ValorantHighlights = HighlightsSwitch.IsChecked == true;
        if (sender == InstantLinksSwitch && InstantLinksSwitch.IsChecked == true) S.LinksNoteSeen = true;   // its text says what's uploaded
        S.InstantLinks = InstantLinksSwitch.IsChecked == true;
        if (!S.ValorantHighlights) ClipsService.DropMatchTape();
        S.MatchRecaps = RecapSwitch.IsChecked == true;
        S.OpenClipsAfterClip = OpenAfterSwitch.IsChecked == true;
        if (S.SaveAutomatically != (SaveAutoSwitch.IsChecked == true)) { S.SaveAutomatically = SaveAutoSwitch.IsChecked == true; BuildNav(); }
        S.QuickClip = QuickSwitch.IsChecked == true;
        S.Screenshot = ShotSwitch.IsChecked == true;
        S.SessionHotkey = SessionSwitch.IsChecked == true;
        S.BookmarkHotkey = MarkSwitch.IsChecked == true;
        S.LinkHotkey = LinkKeySwitch.IsChecked == true;
        Changed(restart: sender != TraySwitch && sender != SoundSwitch && sender != PopupSwitch && sender != AutoClipSwitch && sender != HighlightsSwitch && sender != InstantLinksSwitch && sender != RecapSwitch);
    }

    void Changed(bool restart)
    {
        TweakEngine.Save();
        if (restart) ClipsService.Restart();
        ShowSettings();
        UpdateStatus();
    }

    void Startup_Click(object sender, RoutedEventArgs e)
    {
        bool on = StartupSwitch.IsChecked == true;
        if (!on) S.StartWithWindows = false; // so the shared startup entry knows Clips no longer wants it
        if (!ClipsService.SetStartWithWindows(on))
        {
            StartupSwitch.IsChecked = !on;
            MainWindow.Instance.Toast("Windows didn't allow adding Vanta to startup.", ToastKind.Warning);
            return;
        }
        S.StartWithWindows = on;
        if (on) S.KeepRunningInTray = true;
        Changed(restart: false);
    }

    void More_Click(object sender, RoutedEventArgs e)
    {
        bool show = MoreToggle.IsChecked == true;
        MorePanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        MoreToggle.Content = Loc.T(show ? "Fewer settings" : "More settings");
    }

    void Folder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = Loc.T("Pick where clips are saved"), InitialDirectory = S.ClipsFolder };
        if (dlg.ShowDialog() != true) return;
        S.Folder = dlg.FolderName;
        Changed(restart: false);
        LoadLibrary();
    }

    /// <summary>"Videos › Pulse Clips" for a folder in Videos, else the last two parts of the path.</summary>
    internal static string ShortFolder(string path)
    {
        var videos = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos).TrimEnd('\\');
        var p = path.TrimEnd('\\');
        if (p.StartsWith(videos + "\\", StringComparison.OrdinalIgnoreCase)) return "Videos › " + p[(videos.Length + 1)..].Replace("\\", " › ");
        var parts = p.Split('\\');
        return parts.Length <= 2 ? p : parts[0] + " › … › " + parts[^1];
    }

    void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(S.ClipsFolder);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{S.ClipsFolder}\"") { UseShellExecute = true });
    }

    // Hotkeys: click a button, then press the keys.
    string _hotkeyTarget;

    Button HotkeyButton(string target) => target switch { "quick" => QuickBtn, "shot" => ShotBtn, "session" => SessionBtn, "mark" => MarkBtn, "link" => LinkKeyBtn, _ => HotkeyBtn };

    void Hotkey_Click(object sender, RoutedEventArgs e)
    {
        _capturingHotkey = true;
        _hotkeyTarget = (string)((FrameworkElement)sender).Tag;
        var b = HotkeyButton(_hotkeyTarget);
        b.Content = Loc.T("Press the keys…");
        b.Focus();
    }

    void Hotkey_KeyDown(object sender, KeyEventArgs e)
    {
        if (!_capturingHotkey) return;
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
        if (key == Key.Escape) { _capturingHotkey = false; ShowSettings(); return; }
        int mods = 0;
        if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0) mods |= 1;
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) mods |= 2;
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) mods |= 4;
        // Print Screen (alone or with Alt/Ctrl/Shift) belongs to Windows' Snipping Tool; taking it would break Win's screenshots.
        if (key == Key.PrintScreen) { HotkeyButton(_hotkeyTarget).Content = Loc.T("Print Screen is kept for Windows' Snipping Tool"); return; }
        bool fKey = key >= Key.F1 && key <= Key.F24;
        if (mods == 0 && !fKey) { HotkeyButton(_hotkeyTarget).Content = Loc.T("Add Ctrl, Alt or Shift (or use an F key)"); return; }
        int vk = KeyInterop.VirtualKeyFromKey(key);
        // One key combination does one thing.
        // One key combination does one thing.
        var others = new List<(string Target, int Mods, int Key, bool On)>
        {
            ("main", S.HotkeyModifiers, S.HotkeyKey, true), ("quick", S.QuickModifiers, S.QuickKey, S.QuickClip),
            ("shot", S.ScreenshotModifiers, S.ScreenshotKey, S.Screenshot), ("session", S.SessionModifiers, S.SessionKey, S.SessionHotkey),
            ("mark", S.BookmarkModifiers, S.BookmarkKey, S.BookmarkHotkey), ("link", S.LinkModifiers, S.LinkKey, S.LinkHotkey),
        };
        bool taken = others.Any(o => o.Target != _hotkeyTarget && o.On && o.Mods == mods && o.Key == vk);
        if (taken) { HotkeyButton(_hotkeyTarget).Content = Loc.T("Already used by another Vanta hotkey"); return; }
        _capturingHotkey = false;
        switch (_hotkeyTarget)
        {
            case "quick": S.QuickModifiers = mods; S.QuickKey = vk; S.QuickClip = true; break;
            case "shot": S.ScreenshotModifiers = mods; S.ScreenshotKey = vk; S.Screenshot = true; break;
            case "session": S.SessionModifiers = mods; S.SessionKey = vk; S.SessionHotkey = true; break;
            case "mark": S.BookmarkModifiers = mods; S.BookmarkKey = vk; S.BookmarkHotkey = true; break;
            case "link": S.LinkModifiers = mods; S.LinkKey = vk; S.LinkHotkey = true; break;
            default: S.HotkeyModifiers = mods; S.HotkeyKey = vk; break;
        }
        Changed(restart: true);
    }

    static int MonitorCount()
    {
        int n = 0;
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr m, IntPtr dc, IntPtr r, IntPtr d) => { n++; return true; }, IntPtr.Zero);
        return n;
    }
    delegate bool MonitorEnum(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorEnum callback, IntPtr data);

    // ───────── Library ─────────

    int _libraryVersion;
    string _librarySignature;

    async void LoadLibrary()
    {
        StopPreview(fade: false);
        bool on = S.Enabled && Ffmpeg.Installed;
        int version = ++_libraryVersion;
        List<ClipFile> clips;
        try { clips = await Task.Run(() => ClipLibrary.List(S)); }
        catch { return; }
        if (version != _libraryVersion) return; // a newer load started meanwhile (e.g. another clip was saved)
        // Nothing changed since the last visit: keep the cards as they are (making them again lays out every card).
        var signature = string.Join("|", clips.Select(c => $"{c.Path}:{c.Size}:{c.Favorite}:{c.Title}:{c.Thumbnail != null}"));
        if (signature == _librarySignature && _allClips.Count == clips.Count) { UpdateStorage(); return; }
        _librarySignature = signature;
        LibraryHeader.Visibility = on || clips.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        // With clips to show, the library is the page: no big title and blurb above it.
        PageHead.Visibility = PageSub.Visibility = clips.Count > 0 && !_settingsOpen ? Visibility.Collapsed : Visibility.Visible;
        LibraryEmpty.Visibility = on && clips.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ClipGrid.Visibility = clips.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        LibrarySummary.Text = clips.Count == 0 ? "" : Loc.F("{0} clips · {1}", clips.Count, Format.Bytes(clips.Sum(c => c.Size)));
        var vms = clips.Select(c => new ClipVm
        {
            Clip = c,
            Info = string.Join(" · ", new[] { c.Auto ? c.Game : null, Format.Bytes(c.Size), Format.Ago(c.Created) }.Where(x => !string.IsNullOrEmpty(x))),
        }).ToList();
        bool selecting = SelectToggle.IsChecked == true;
        foreach (var v in vms) v.Selecting = selecting;
        _allClips = vms;
        _libraryLoadedOnce = true;
        ShowShelf();
        ShowMatches();
        LibraryTools.Visibility = clips.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        BuildLibraryFilters();
        BuildNav();
        ApplyLibraryFilter();
        if (_openWhenLoaded != null && OpenWaiting()) _openWhenLoaded = null;

        // Pictures for clips saved by another copy or before thumbnails existed.
        // Also older pictures (taken at the first second) are remade at the play, newest clips first, a few at a
        // time and off the UI thread; each card updates as its picture arrives.
        static bool Stale(ClipVm v) => v.Clip.Thumbnail == null || !v.Clip.Thumbnail.EndsWith(".t2.jpg", StringComparison.OrdinalIgnoreCase);
        if (Ffmpeg.Installed && !_thumbsBusy && vms.Any(Stale))
        {
            _thumbsBusy = true;
            try
            {
                foreach (var v in vms.Where(Stale).Take(40).ToList())
                {
                    if (GameSessionService.GameFrameMs > 0) break; // never while a game runs
                    string made = null;
                    try { made = await Task.Run(() => ClipLibrary.MakeThumbnail(v.Clip.Path)); } catch { }
                    if (made == null) continue;
                    v.Clip.Thumbnail = made;
                    v.Image = LoadImage(made);
                }
            }
            finally { _thumbsBusy = false; }
        }
    }

    bool _thumbsBusy;

    // ───────── Match recaps ─────────

    Core.Games.MatchRecord _matchFilter;

    void ShowMatches()
    {
        var matches = Core.Games.MatchStore.All.Take(20).ToList();
        MatchesPanel.Visibility = _view == "matches" && matches.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        MatchCards.Children.Clear();
        foreach (var m in matches) MatchCards.Children.Add(MatchCard(m));
        MatchFilterClear.Visibility = _matchFilter != null ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// A recap card like Medal's: the agent's portrait in their color, the result and real rank badge over the map,
    /// MAP score / KDA / HS%, one row per big play, a picture of the match's first clip, and the clip count.
    /// </summary>
    UIElement MatchCard(Core.Games.MatchRecord m)
    {
        var matchClips = _allClips.Where(v => v.Clip.Created >= m.Start.AddMinutes(-1) && v.Clip.Created <= m.End.AddMinutes(2))
            .OrderBy(v => v.Clip.Created).ToList();
        // A session's clips are that game's (a clip of another game saved meanwhile isn't part of it).
        if (m.Session) return SessionCard(m, matchClips.Where(v => string.Equals(v.Clip.Game, m.Game, StringComparison.OrdinalIgnoreCase)).ToList());
        bool selected = _matchFilter?.Id == m.Id;
        Brush Res(string k) => (Brush)FindResource(k);
        TextBlock Text(string t, double size, FontWeight w, Brush fg = null, HorizontalAlignment h = HorizontalAlignment.Left) =>
            new() { Text = t, FontSize = size, FontWeight = w, Foreground = fg ?? Res("TextBrush"), HorizontalAlignment = h, TextTrimming = TextTrimming.CharacterEllipsis };

        var card = new Border
        {
            Width = 280, Margin = new Thickness(0, 0, 12, 0), CornerRadius = new CornerRadius(14), Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Top,
            Background = Res("SurfaceBrush"), BorderThickness = new Thickness(selected ? 2 : 1),
            BorderBrush = selected ? Res("AccentGradient") : Res("BorderBrush"), ClipToBounds = true,
        };
        var layers = new Grid();

        // The map, faded, behind everything.
        if (Core.Games.MatchArt.Map(m) is ImageSource mapArt)
        {
            layers.Children.Add(new Image { Source = mapArt, Stretch = Stretch.UniformToFill, Opacity = 0.32, VerticalAlignment = VerticalAlignment.Top });
            var fade = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            var bg = ((SolidColorBrush)Res("SurfaceBrush")).Color;
            fade.GradientStops.Add(new GradientStop(Color.FromArgb(0x40, bg.R, bg.G, bg.B), 0));
            fade.GradientStops.Add(new GradientStop(Color.FromArgb(0xE6, bg.R, bg.G, bg.B), 0.45));
            fade.GradientStops.Add(new GradientStop(bg, 0.8));
            layers.Children.Add(new Border { Background = fade });
        }

        var sp = new StackPanel { Margin = new Thickness(14) };

        // Header: portrait on the agent's color, name and result, rank badge.
        var tint = Core.Games.MatchArt.AgentColor(m) ?? (m.Result == "Win" ? Color.FromRgb(0x10, 0x8A, 0x6A) : m.Result == "Loss" ? Color.FromRgb(0x8A, 0x2A, 0x33) : Color.FromRgb(0x2A, 0x2A, 0x33));
        var headBg = new LinearGradientBrush(Color.FromArgb(0xB0, tint.R, tint.G, tint.B), Color.FromArgb(0x30, tint.R, tint.G, tint.B), new Point(0, 0), new Point(1, 1));
        var head = new Border { CornerRadius = new CornerRadius(9), Background = headBg, Height = 72, ClipToBounds = true };
        var hg = new Grid();
        hg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        hg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        hg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (Core.Games.MatchArt.Agent(m) is ImageSource face)
            hg.Children.Add(new Image { Source = face, Width = 72, Height = 72, Stretch = Stretch.UniformToFill, VerticalAlignment = VerticalAlignment.Bottom });
        else
            hg.Children.Add(new Border { Width = 14 });
        var who = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 6, 0) };
        who.Children.Add(Text(string.IsNullOrEmpty(m.Character) ? m.Game : m.Character.ToUpperInvariant(), 16, FontWeights.Bold));
        string resultKey = m.Result switch { "Win" => "GoodBrush", "Loss" => "BadBrush", _ => "TextDimBrush" };
        who.Children.Add(Text(Loc.T(string.IsNullOrEmpty(m.Result) ? "Finished" : m.Result), 12.5, FontWeights.SemiBold, Res(resultKey)));
        Grid.SetColumn(who, 1);
        hg.Children.Add(who);
        FrameworkElement rankEl = null;
        if (Core.Games.MatchArt.Rank(m) is ImageSource badge)
            rankEl = new Image { Source = badge, Width = 40, Height = 40, Margin = new Thickness(0, 0, 14, 0), ToolTip = m.Rank };
        else if (!string.IsNullOrEmpty(m.Rank))
            rankEl = new Border
            {
                CornerRadius = new CornerRadius(6), Background = new SolidColorBrush(Color.FromArgb(0x55, 0, 0, 0)), Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 12, 0),
                Child = Text(m.Rank, 11, FontWeights.SemiBold),
            };
        if (rankEl != null)
        {
            rankEl.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(rankEl, 2);
            hg.Children.Add(rankEl);
        }
        head.Child = hg;
        sp.Children.Add(head);

        // MAP score / KDA / HS%
        var stats = new Grid { Margin = new Thickness(2, 16, 2, 4) };
        for (int i = 0; i < 3; i++) stats.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        void Stat(int col, string label, UIElement value, HorizontalAlignment h)
        {
            var s = new StackPanel { HorizontalAlignment = h };
            var l = Text(label, 11, FontWeights.SemiBold, Res("TextFaintBrush"), h);
            l.Margin = new Thickness(0, 0, 0, 3);
            s.Children.Add(l);
            s.Children.Add(value);
            Grid.SetColumn(s, col);
            stats.Children.Add(s);
        }
        var score = new TextBlock { FontSize = 18, FontWeight = FontWeights.Bold };
        var sc = (m.Score ?? "").Split(':');
        if (sc.Length == 2)
        {
            score.Inlines.Add(new System.Windows.Documents.Run(sc[0].Trim()) { Foreground = Res("GoodBrush") });
            score.Inlines.Add(new System.Windows.Documents.Run(" : ") { Foreground = Res("TextDimBrush") });
            score.Inlines.Add(new System.Windows.Documents.Run(sc[1].Trim()) { Foreground = Res("BadBrush") });
        }
        if (m.Session)
        {
            Stat(0, Loc.T("Played").ToUpperInvariant(), Text(m.Played, 18, FontWeights.Bold), HorizontalAlignment.Left);
            Stat(1, Loc.T("Clips").ToUpperInvariant(), Text(matchClips.Count.ToString(CultureInfo.InvariantCulture), 18, FontWeights.Bold, null, HorizontalAlignment.Center), HorizontalAlignment.Center);
            Stat(2, Loc.T("Started").ToUpperInvariant(), Text(m.Start.ToString("t", CultureInfo.CurrentCulture), 18, FontWeights.Bold, null, HorizontalAlignment.Right), HorizontalAlignment.Right);
        }
        else
        {
        Stat(0, string.IsNullOrEmpty(m.Map) ? Loc.T("Score") : m.Map, score, HorizontalAlignment.Left);
        Stat(1, "KDA", Text(m.Kda, 18, FontWeights.Bold, null, HorizontalAlignment.Center), HorizontalAlignment.Center);
        Stat(2, m.HeadshotPercent >= 0 ? "HS%" : Loc.T("Mode"),
            m.HeadshotPercent >= 0 ? Text(m.HeadshotPercent + "%", 18, FontWeights.Bold, null, HorizontalAlignment.Right) : Text(m.Mode, 13, FontWeights.Bold, null, HorizontalAlignment.Right),
            HorizontalAlignment.Right);
        }
        sp.Children.Add(stats);

        // One row per big play, with how many: "3K ........ 2"
        Border Row(string label, string value)
        {
            var g = new Grid();
            g.Children.Add(Text(label, 13, FontWeights.Bold));
            g.Children.Add(Text(value, 13, FontWeights.Bold, null, HorizontalAlignment.Right));
            return new Border { Background = new SolidColorBrush(Color.FromArgb(0x55, 0, 0, 0)), CornerRadius = new CornerRadius(7), Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 8, 0, 0), Child = g };
        }
        foreach (var h in m.Highlights.GroupBy(x => x).OrderByDescending(g => g.Key == "ACE" ? 9 : g.Key.Length > 0 && char.IsDigit(g.Key[0]) ? g.Key[0] - '0' : 5))
            sp.Children.Add(Row(Loc.T(h.Key), h.Count().ToString(CultureInfo.InvariantCulture)));

        // The match's first clip: click to play it.
        var first = matchClips.FirstOrDefault(v => !string.IsNullOrEmpty(v.Clip.Thumbnail)) ?? matchClips.FirstOrDefault();
        if (first != null && (first.Image ?? Core.Games.MatchArt.Thumb(first.Clip.Thumbnail)) is ImageSource pic)
        {
            var shot = new Border { CornerRadius = new CornerRadius(8), ClipToBounds = true, Margin = new Thickness(0, 10, 0, 0), Height = 140, Tag = first, ToolTip = Loc.T("Play") };
            var sg = new Grid();
            sg.Children.Add(new Image { Source = pic, Stretch = Stretch.UniformToFill });
            sg.Children.Add(new Border
            {
                Width = 40, Height = 40, CornerRadius = new CornerRadius(20), Background = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = "", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 16, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0) },
            });
            shot.Child = sg;
            shot.MouseLeftButtonUp += (s, e) => { e.Handled = true; Clip_Click(s, e); };
            sp.Children.Add(shot);
        }

        sp.Children.Add(Row(Loc.T("Clips"), matchClips.Count.ToString(CultureInfo.InvariantCulture)));
        var when = Text(Format.Ago(m.End), 11.5, FontWeights.Normal, Res("TextFaintBrush"), HorizontalAlignment.Right);
        when.Margin = new Thickness(0, 8, 2, 0);
        sp.Children.Add(when);

        layers.Children.Add(sp);
        card.Child = layers;
        card.ToolTip = string.Join(" · ", new[] { m.Game, m.Mode }.Concat(m.Extras).Where(x => !string.IsNullOrEmpty(x)));
        card.MouseLeftButtonUp += (_, e) =>
        {
            if (e.Handled) return;
            _matchFilter = selected ? null : m;
            ShowMatches();
            ApplyLibraryFilter();
        };
        return card;
    }

    /// <summary>
    /// A play session (games that don't share match data): the game's icon, when you played, how long, your clips with
    /// a picture of the first, their names, and FPS / 1% low / hitches when they were counted. Sized to what it holds:
    /// no all-caps labels, no repeated clip count, no empty space under it.
    /// </summary>
    UIElement SessionCard(Core.Games.MatchRecord m, List<ClipVm> clips)
    {
        bool selected = _matchFilter?.Id == m.Id;
        Brush Res(string k) => (Brush)FindResource(k);
        TextBlock Text(string t, double size, FontWeight w, string brush = "TextBrush") =>
            new() { Text = t, FontSize = size, FontWeight = w, Foreground = Res(brush), TextTrimming = TextTrimming.CharacterEllipsis };

        var card = new Border
        {
            Width = 264, Margin = new Thickness(0, 0, 12, 0), CornerRadius = new CornerRadius(14), Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Top, Padding = new Thickness(16, 14, 16, 16),
            Background = Res("CardFill"), BorderThickness = new Thickness(selected ? 1.5 : 1),
            BorderBrush = selected ? Res("AccentBrush") : Res("EdgeBrush"),
        };
        var sp = new StackPanel();

        // The game and when.
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var icon = Core.Games.GameIcons.For(m.Game);
        head.Children.Add(new Border
        {
            Width = 34, Height = 34, CornerRadius = new CornerRadius(9), ClipToBounds = true, VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF)),
            Child = icon != null ? new Image { Source = icon, Stretch = Stretch.UniformToFill }
                : new TextBlock { Text = string.IsNullOrEmpty(m.Game) ? "?" : m.Game[..1].ToUpperInvariant(), FontWeight = FontWeights.SemiBold, FontSize = 15, Foreground = Res("TextDimBrush"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        });
        var who = new StackPanel { Margin = new Thickness(11, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        who.Children.Add(Text(m.Game, 14.5, FontWeights.SemiBold));
        string day = m.Start.Date == DateTime.Today ? Loc.T("Today") : m.Start.Date == DateTime.Today.AddDays(-1) ? Loc.T("Yesterday") : m.Start.ToString("ddd, MMM d", CultureInfo.CurrentCulture);
        var when = Text($"{day} · {m.Start.ToString("t", CultureInfo.CurrentCulture)} – {m.End.ToString("t", CultureInfo.CurrentCulture)}", 12, FontWeights.Normal, "TextDimBrush");
        when.Margin = new Thickness(0, 2, 0, 0);
        who.Children.Add(when);
        Grid.SetColumn(who, 1);
        head.Children.Add(who);
        sp.Children.Add(head);

        // The first clip, to play; or a quiet line when none was saved.
        var first = clips.FirstOrDefault(v => !string.IsNullOrEmpty(v.Clip.Thumbnail)) ?? clips.FirstOrDefault();
        if (first != null && (first.Image ?? Core.Games.MatchArt.Thumb(first.Clip.Thumbnail)) is ImageSource pic)
        {
            var shot = new Border { CornerRadius = new CornerRadius(10), ClipToBounds = true, Margin = new Thickness(0, 14, 0, 0), Height = 128, Tag = first, ToolTip = Loc.T("Play") };
            var sg = new Grid();
            sg.Children.Add(new Image { Source = pic, Stretch = Stretch.UniformToFill });
            sg.Children.Add(new Border
            {
                Width = 38, Height = 38, CornerRadius = new CornerRadius(19), Background = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = "\uE768", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 15, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0) },
            });
            if (clips.Count > 1)
                sg.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(7), Background = new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0)), Padding = new Thickness(8, 3, 8, 4),
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(8),
                    Child = new TextBlock { Text = string.Format(CultureInfo.CurrentCulture, Loc.T("+{0} more"), clips.Count - 1), FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White },
                });
            shot.Child = sg;
            shot.MouseLeftButtonUp += (s, e) => { e.Handled = true; Clip_Click(s, e); };
            sp.Children.Add(shot);
        }

        // Played · Clips · FPS (or when it ended)
        var play = TweakEngine.State.Report?.Sessions?
            .Where(p => p.Game == m.Game && p.Start <= m.End && p.End >= m.Start)
            .OrderByDescending(p => (Min(p.End, m.End) - Max(p.Start, m.Start)).TotalSeconds).FirstOrDefault();
        static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;
        static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;
        var stats = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        for (int i = 0; i < 3; i++) stats.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        void Stat(int col, string label, string value, string tip = null)
        {
            var s = new StackPanel { ToolTip = tip };
            s.Children.Add(Text(label, 11.5, FontWeights.Normal, "TextFaintBrush"));
            var v = Text(value, 17, FontWeights.SemiBold);
            v.Margin = new Thickness(0, 2, 0, 0);
            s.Children.Add(v);
            Grid.SetColumn(s, col);
            stats.Children.Add(s);
        }
        Stat(0, Loc.T("Played"), m.Played);
        Stat(1, Loc.T("Clips"), clips.Count.ToString(CultureInfo.CurrentCulture));
        // The time is in the header already; the third column is for FPS when it was counted.
        if (play is { HasFps: true })
            Stat(2, Loc.T("Avg FPS"), Math.Round(play.AvgFps).ToString(CultureInfo.CurrentCulture));
        sp.Children.Add(stats);
        if (play is { HasFps: true })
        {
            var more = Loc.T("1% low") + " " + Math.Round(play.Low1).ToString(CultureInfo.CurrentCulture)
                + (play.HitchesCounted ? " · " + string.Format(CultureInfo.CurrentCulture, Loc.T(play.Stutters == 1 ? "{0} hitch" : "{0} hitches"), play.Stutters) : "");
            var line = Text(more, 12, FontWeights.Normal, "TextDimBrush");
            line.Margin = new Thickness(0, 8, 0, 0);
            sp.Children.Add(line);
        }

        // What else the game told Vanta ("Level 12 → 23 · 3 deaths · 14 areas").
        if (m.Extras.Count > 0)
        {
            var line = Text(string.Join("  ·  ", m.Extras), 12, FontWeights.Normal, "TextDimBrush");
            line.Margin = new Thickness(0, 8, 0, 0);
            sp.Children.Add(line);
        }

        // What the clips are called (the moments you named or Vanta caught).
        var names = m.Highlights.Where(h => !string.IsNullOrWhiteSpace(h)).Distinct().Take(3).ToList();
        if (names.Count > 0)
        {
            var wrap = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            foreach (var n in names)
                wrap.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(7), Background = new SolidColorBrush(Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF)),
                    Padding = new Thickness(8, 3, 8, 4), Margin = new Thickness(0, 6, 6, 0), MaxWidth = 220,
                    Child = Text(n, 11.5, FontWeights.Medium, "TextDimBrush"),
                });
            sp.Children.Add(wrap);
        }
        else if (clips.Count == 0)
        {
            var none = Text(Loc.T("No clips saved this session"), 12, FontWeights.Normal, "TextFaintBrush");
            none.Margin = new Thickness(0, 10, 0, 0);
            sp.Children.Add(none);
        }

        card.Child = sp;
        card.MouseEnter += (_, _) => { if (!selected) card.BorderBrush = Res("EdgeHoverBrush"); };
        card.MouseLeave += (_, _) => { if (!selected) card.BorderBrush = Res("EdgeBrush"); };
        card.MouseLeftButtonUp += (_, e) =>
        {
            if (e.Handled) return;
            _matchFilter = selected ? null : m;
            ShowMatches();
            ApplyLibraryFilter();
        };
        return card;
    }

    void MatchFilterClear_Click(object sender, RoutedEventArgs e)
    {
        _matchFilter = null;
        ShowMatches();
        ApplyLibraryFilter();
    }

    // ───────── Library filters ─────────

    List<ClipVm> _allClips = new();
    string _gameFilter = "", _sort = "new";
    bool _buildingFilters;

    void BuildLibraryFilters()
    {
        _buildingFilters = true;
        var games = _allClips.GroupBy(v => v.Clip.Game).OrderByDescending(g => g.Count()).Select(g => g.Key).Where(g => g.Length > 0).Take(8).ToList();
        if (_gameFilter.Length > 0 && _gameFilter != "\u2605" && !games.Contains(_gameFilter)) _gameFilter = "";
        var items = new List<(string, string)> { (Loc.T("All"), "") };
        if (_allClips.Any(v => v.Clip.Favorite)) items.Add((Loc.T("Favorites"), "\u2605"));
        items.AddRange(games.Select(g => (g, g)));
        GameFilterChips.Children.Clear();
        foreach (var (label, value) in items)
        {
            var rb = new RadioButton { Style = (Style)FindResource("Chip"), Content = label, GroupName = "clips-libgame", Tag = value, Margin = new Thickness(0, 3, 6, 3), IsChecked = value == _gameFilter };
            rb.Checked += (s, _) => { if (_buildingFilters) return; _gameFilter = (string)((FrameworkElement)s).Tag; ApplyLibraryFilter(); };
            GameFilterChips.Children.Add(rb);
        }
        SortChips.Children.Clear();
        foreach (var (label, value) in new[] { ("Newest", "new"), ("Oldest", "old"), ("Largest", "big") })
        {
            var rb = new RadioButton { Style = (Style)FindResource("Chip"), Content = Loc.T(label), GroupName = "clips-libsort", Tag = value, Margin = new Thickness(6, 3, 0, 3), IsChecked = value == _sort };
            rb.Checked += (s, _) => { if (_buildingFilters) return; _sort = (string)((FrameworkElement)s).Tag; ApplyLibraryFilter(); };
            SortChips.Children.Add(rb);
        }
        _buildingFilters = false;
    }

    void ClipFilter_Changed(object sender, TextChangedEventArgs e) => ApplyLibraryFilter();

    void ApplyLibraryFilter()
    {
        var q = ClipSearch.Text?.Trim() ?? "";
        IEnumerable<ClipVm> list = _allClips;
        if (_view == "fav") list = list.Where(v => v.Clip.Favorite);
        else if (_view == "auto") list = list.Where(v => v.Clip.Auto);
        else if (_view == "unsaved") list = list.Where(v => !v.Clip.Saved);
        else if (_view == "saved") list = list.Where(v => v.Clip.Saved);
        else if (_view.StartsWith("game:", StringComparison.Ordinal)) list = list.Where(v => v.Clip.Game == _view[5..]);
        else if (_view == "matches" && _matchFilter == null) list = list.Where(v => Core.Games.MatchStore.All.Any(m => v.Clip.Created >= m.Start.AddMinutes(-1) && v.Clip.Created <= m.End.AddMinutes(2)));
        if (q.Length > 0) list = list.Where(v => v.Clip.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase) || (v.Clip.Title ?? "").Contains(q, StringComparison.CurrentCultureIgnoreCase));
        if (_matchFilter != null) list = list.Where(v => v.Clip.Created >= _matchFilter.Start.AddMinutes(-1) && v.Clip.Created <= _matchFilter.End.AddMinutes(2));
        list = _sort switch
        {
            "old" => list.OrderBy(v => v.Clip.Created),
            "big" => list.OrderByDescending(v => v.Clip.Size),
            _ => list.OrderByDescending(v => v.Clip.Created),
        };
        var shown = list.ToList();
        _shown = shown;
        _visible = Math.Max(PageSize, Math.Min(_visible, shown.Count));
        _cards = new System.Collections.ObjectModel.ObservableCollection<ClipVm>(shown.Take(_visible));
        // Newest or oldest first: under day headings. Largest first: one grid.
        bool byDay = _sort != "big";
        if (byDay)
        {
            var cv = new System.Windows.Data.CollectionViewSource { Source = _cards };
            cv.GroupDescriptions.Add(new System.Windows.Data.PropertyGroupDescription(nameof(ClipVm.Day)));
            ClipGrid.ItemsSource = cv.View;
        }
        else ClipGrid.ItemsSource = _cards;
        ClipGrid.Visibility = shown.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        LibraryNoMatch.Visibility = _allClips.Count > 0 && shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // Cards are shown 48 at a time, and more appear as you scroll down, so a big library doesn't load every picture.
    const int PageSize = 48;
    List<ClipVm> _shown = new();
    System.Collections.ObjectModel.ObservableCollection<ClipVm> _cards;
    int _visible = PageSize;

    void Scroll_Changed(object sender, ScrollChangedEventArgs e)
    {
        if (_cards == null || _cards.Count >= _shown.Count || ClipGrid.Visibility != Visibility.Visible) return;
        if (Scroll.VerticalOffset + Scroll.ViewportHeight < Scroll.ExtentHeight - 600) return;
        foreach (var v in _shown.Skip(_cards.Count).Take(PageSize)) _cards.Add(v);
        _visible = _cards.Count;
    }

    internal static ImageSource LoadImage(string path)
    {
        if (path == null || !File.Exists(path)) return null;
        try
        {
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad; // don't keep the file locked
            img.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            img.DecodePixelWidth = 400; // cards are 260–400 px wide
            img.UriSource = new Uri(path);
            img.EndInit();
            img.Freeze();
            return img;
        }
        catch { return null; }
    }

    // ───────── Player and trimmer ─────────

    List<string> _trackNames = new();
    double _pendingSeek = -1;
    bool _resumeAfterScrub;

    string _openWhenLoaded;

    /// <summary>Opens the clip the popup was clicked for, if the library has loaded it. True when opened.</summary>
    bool OpenWaiting()
    {
        var vm = _openWhenLoaded == Newest ? _allClips.OrderByDescending(v => v.Clip.Created).FirstOrDefault()
            : _allClips.FirstOrDefault(v => string.Equals(v.Clip.Path, _openWhenLoaded, StringComparison.OrdinalIgnoreCase));
        if (vm == null && _openWhenLoaded == Newest && _libraryLoadedOnce) { _openWhenLoaded = null; _startPaused = false; }
        if (vm == null) return false;
        if (SelectToggle.IsChecked == true) SelectToggle.IsChecked = false;
        Clip_Click(new FrameworkElement { Tag = vm }, null);
        return true;
    }

    async void Clip_Click(object sender, MouseButtonEventArgs e)
    {
        StopPreview(fade: false);   // let go of the clip's file
        if ((sender as FrameworkElement)?.Tag is not ClipVm vm) return;
        if (SelectToggle.IsChecked == true) { vm.Selected = !vm.Selected; UpdateSelection(); return; }
        _open = vm;
        // Not saved yet: "Save". Saved: "Show in folder".
        SaveBtnText.Text = Loc.T(vm.Clip.Saved ? "Show in folder" : "Save");
        SaveBtnIcon.Text = vm.Clip.Saved ? "\uE838" : "\uE74E";
        Timeline.Markers = ClipLibrary.LoadMarks(vm.Clip.Path);
        Timeline.Moments = new();
        MomentsLegend.Visibility = Visibility.Collapsed;
        LoadInputs(vm.Clip.Path);
        ShowTitle();
        _thumbDirty = false;
        ShowFavorite(vm.Clip.Favorite);
        Timeline.Strip = null;
        Timeline.Position = 0;
        PlayerLayer.Visibility = Visibility.Visible;
        PlayerLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
        LibraryBehind(false);
        // A fresh clip starts with its own sound on (the last clip's muted parts don't carry over).
        _trackOn = new List<bool>();
        _lastPos = -1;
        Player.IsMuted = false;
        Player.Source = new Uri(vm.Clip.Path);
        Player.Play();
        _playing = true;
        PlayGlyph.Text = "";
        if (_startPaused) { _startPaused = false; Player.Pause(); _playing = false; PlayGlyph.Text = "\uE768"; }
        ShowShelf();
        ShowMeta();
        _playerTimer.Start();
        OverlayEveryFrame(true);
        PlayerLayer.Focusable = true;
        Keyboard.Focus(PlayerLayer);

        // Which sounds can be chosen, and the filmstrip, load while the clip starts playing.
        _trackNames = await ClipLibrary.AudioTrackNames(vm.Clip.Path);
        BuildTrackToggles();
        _ = LoadParts(vm.Clip.Path);
    }

    string _openedPath;

    async void Player_Opened(object sender, RoutedEventArgs e)
    {
        var d = Player.NaturalDuration.HasTimeSpan ? Player.NaturalDuration.TimeSpan.TotalSeconds : 0;
        // The same clip opened again (the player moved in or out of full screen, which reopens it): keep the trim
        // and the place you were at. Before, leaving full screen with Escape reset the trim you'd just made.
        bool again = _open != null && _openedPath == _open.Clip.Path && Math.Abs(Timeline.Duration - Math.Max(d, 0.1)) < 0.05;
        if (again)
        {
            var (keepStart, keepEnd) = (Timeline.Start, Timeline.End);
            Timeline.Start = keepStart; Timeline.End = keepEnd;
            ResumePlace();
            return;
        }
        _openedPath = _open?.Clip.Path;
        Timeline.Duration = Math.Max(d, 0.1);
        Timeline.Start = 0;
        Timeline.End = Timeline.Duration;
        UpdateTimes();
        if (_open == null) return;
        SchedulePrep();
        var path = _open.Clip.Path;
        // Kills and deaths (games that share them), placed by when the clip's last frame was recorded.
        var end = ClipLibrary.LoadEnd(path);
        Timeline.Moments = end is DateTime e2 ? Core.Games.MomentLog.ForClip(e2, d) : new();
        MomentsLegend.Visibility = Timeline.Moments.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        // Stretched resolutions (like 1440×1080 on a 16:9 screen): show the clip as wide as it was played.
        _displayAspect = 0;
        FitVideo();
        var dar = await ClipLibrary.ShowAspect(path);
        if (_open?.Clip.Path == path && dar > 0 && Player.NaturalVideoHeight > 0
            && Math.Abs(dar - Player.NaturalVideoWidth / (double)Player.NaturalVideoHeight) > dar * 0.03)
        {
            _displayAspect = dar;
            FitVideo();
        }
        var strip = await ClipLibrary.Filmstrip(path, d);
        if (_open?.Clip.Path == path && strip != null) Timeline.Strip = LoadImage(strip);
    }

    void Player_Ended(object sender, RoutedEventArgs e)
    {
        // Loop the kept part, like a preview of the trimmed clip.
        Player.Position = TimeSpan.FromSeconds(Timeline.Start);
        if (_playing) Player.Play();
    }

    void PlayPause_Click(object sender, RoutedEventArgs e) => TogglePlay();

    void TogglePlay()
    {
        if (_playing) { Player.Pause(); PlayGlyph.Text = ""; }
        else
        {
            var p = Player.Position.TotalSeconds;
            if (p < Timeline.Start || p >= Timeline.End - 0.05) Player.Position = TimeSpan.FromSeconds(Timeline.Start);
            Player.Play(); PlayGlyph.Text = "";
        }
        _playing = !_playing;
    }

    bool _overlayEveryFrame;

    /// <summary>
    /// The keys and clicks overlay follows the picture itself, redrawn with every frame the screen shows (it used to
    /// update ten times a second, so presses showed up to a tenth of a second late and stayed lit too long). Anything
    /// pressed since the last frame is shown, so a tap shorter than a frame still appears.
    /// </summary>
    void UpdateInputOverlay()
    {
        if (_inputs == null || _inputMode == "off" || PlayerLayer.Visibility != Visibility.Visible) return;
        double now = _pendingSeek >= 0 ? _pendingSeek : PlayerClock();
        if (Math.Abs(now - _inputShownAt) < 0.0005 && _playing) return; // the picture hasn't moved since the last frame
        // Anything pressed since the last picture is shown, so a tap shorter than a frame still appears, but never more
        // than one video frame's worth: a longer window (it was up to a quarter second) kept keys lit after they were let go.
        double window = _playing && now > _inputShownAt ? Math.Min(now - _inputShownAt, 1 / 30.0) : 0;
        var frame = _inputs.Held(now, window);
        if (!ReferenceEquals(frame, InputView.Frame) && !(frame != null && frame.SameAs(InputView.Frame))) InputView.Frame = frame;
        if (UseViewer && InputView.Frame != null && !InputView.Frame.SameAs(_viewerWant)) ShowViewer(InputView.Frame);
        _inputShownAt = now;
    }

    void OverlayFrame(object sender, EventArgs e) => UpdateInputOverlay();

    double _clockPos = -1;
    readonly System.Diagnostics.Stopwatch _clockAt = new();

    /// <summary>
    /// Where playback is, for the overlay. The player's position can stay the same for a few screen refreshes and then
    /// jump; between its updates the time is carried forward on a stopwatch (at the playback speed, never more than a
    /// tenth of a second), so the keys move with the picture instead of in steps.
    /// </summary>
    double PlayerClock()
    {
        double p = Player.Position.TotalSeconds;
        if (!_playing || p != _clockPos) { _clockPos = p; _clockAt.Restart(); return p; }
        double speed = Player.SpeedRatio > 0 ? Player.SpeedRatio : 1;
        return p + Math.Min(_clockAt.Elapsed.TotalSeconds * speed, 0.1);
    }

    /// <summary>The keys layout changed: both overlays measure again (their size depends on it) and redraw.</summary>
    void RedrawOverlays()
    {
        foreach (var v in new[] { ThemePreview, InputView }) { v.InvalidateMeasure(); v.InvalidateVisual(); }
        VideoGrid_SizeChanged(null, null);
    }

    /// <summary>Per-frame overlay updates while the player is open (and only then).</summary>
    void OverlayEveryFrame(bool on)
    {
        if (on == _overlayEveryFrame) return;
        _overlayEveryFrame = on;
        if (on) CompositionTarget.Rendering += OverlayFrame; else CompositionTarget.Rendering -= OverlayFrame;
    }

    void PlayerTick()
    {
        if (PlayerLayer.Visibility != Visibility.Visible) return;
        if (!_overlayEveryFrame) UpdateInputOverlay();
        SyncParts();
        // Scrubbing: seek at most once per tick, to where the pointer is now, so the picture keeps up smoothly.
        if (_pendingSeek >= 0)
        {
            Player.Position = TimeSpan.FromSeconds(_pendingSeek);
            _pendingSeek = -1;
        }
        else if (!_scrubbing && _resumeAt < 0)
        {
            var p = Player.Position.TotalSeconds;
            if (_playing && p >= Timeline.End) { Player.Position = TimeSpan.FromSeconds(Timeline.Start); p = Timeline.Start; }
            Timeline.Position = Math.Min(p, Timeline.Duration);
        }
        UpdateTimes();
    }

    bool _scrubbing;
    double _inputShownAt;

    void Timeline_Seek(double t)
    {
        if (!_scrubbing)
        {
            _scrubbing = true;
            _resumeAfterScrub = _playing;
            if (_playing) Player.Pause();
            Mouse.Capture(Timeline);
        }
        _pendingSeek = t;
    }

    void Timeline_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_scrubbing) return;
        _scrubbing = false;
        Player.Position = TimeSpan.FromSeconds(Timeline.Position);
        _pendingSeek = -1;
        if (_resumeAfterScrub) Player.Play();
    }

    void UpdateTimes()
    {
        TimeText.Text = $"{Clock(Timeline.Position)} / {Clock(Timeline.Duration)}";
        SelText.Text = Loc.F("Keeping {0} to {1}", Clock(Timeline.Start), Clock(Timeline.End));
        ShowMeta();
        UpdateSaveLabel();
    }

    // ───────── link copy made ahead ─────────
    // Making the link copy is half the wait. While a clip is open (and you've stopped trimming for a moment), Pulse
    // makes it on this PC, so Get link only has to upload. Nothing leaves the PC until you press Get link.
    string _prepKey, _prepFile;
    Task<string> _prepTask;
    CancellationTokenSource _prepCancel;
    System.Windows.Threading.DispatcherTimer _prepTimer;

    /// <summary>What a link copy depends on: the clip, the part kept, the sound and the inputs shown.</summary>
    string LinkKey()
    {
        if (_open == null || Timeline.Duration <= 0) return null;
        bool whole = Timeline.Start <= 0.01 && Timeline.End >= Timeline.Duration - 0.05;
        var tracks = ChosenTracks();
        return string.Join("|", _open.Clip.Path, whole ? "all" : $"{Timeline.Start:0.00}-{Timeline.End:0.00}",
            tracks == null ? "-" : string.Join(",", tracks), _inputMode);
    }

    void SchedulePrep()
    {
        if (_prepTimer == null)
        {
            _prepTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
            _prepTimer.Tick += (_, _) => { _prepTimer.Stop(); PrepNow(); };
        }
        _prepTimer.Stop();
        _prepTimer.Start();
    }

    async void PrepNow()
    {
        var key = LinkKey();
        if (key == null || key == _prepKey || GameSessionService.GameFrameMs > 0) return; // never while a game runs
        var clip = _open.Clip;
        bool whole = Timeline.Start <= 0.01 && Timeline.End >= Timeline.Duration - 0.05;
        double from = whole ? 0 : Timeline.Start, to = whole ? 0 : Timeline.End;
        double seconds = whole ? Timeline.Duration : to - from;
        var name = Path.GetFileName(clip.Path);
        if (S.Links.TryGetValue(name, out var had) && !had.Expired && Math.Abs(had.From - from) < 0.05 && Math.Abs(had.To - to) < 0.05) return; // already shared
        var h264 = Encoders.Pick(_encoders, "h264");
        if (h264 == null) return;
        DropPrep();
        var cts = new CancellationTokenSource();
        var task = PrepFile(clip.Path, from, to, seconds, whole, h264, ChosenTracks(), cts.Token);
        _prepKey = key; _prepCancel = cts; _prepTask = task;
        string file = null;
        try { file = await task; } catch { }
        // Still in the slot: keep the file (or clear the slot if it didn't work). Otherwise Get link took it, or it was
        // dropped and DropPrep deletes it.
        if (_prepTask != task) return;
        if (file != null) _prepFile = file;
        else { _prepKey = null; _prepTask = null; _prepCancel = null; return; }
        // Like Medal: with "Have links ready" on, the copy goes up right away, so Share link only has to copy it.
        // Nothing is public until you share it: a link nobody copied is taken down after 3 hours.
        if (S.InstantLinks && GameSessionService.GameFrameMs <= 0 && (_inputs == null || _inputMode == "off") && _trackOn.All(x => x) && AudioUntouched)
            StartUploadAhead(key, clip, from, to, seconds);
    }

    // ───────── upload made ahead ─────────
    string _upKey;
    Task<SharedLink> _upTask;
    CancellationTokenSource _upCancel;
    double _upProgress;

    void StartUploadAhead(string key, ClipFile clip, double from, double to, double seconds)
    {
        if (_upKey == key && _upTask != null) return;
        if (!S.LinkNameChosen) return; // the name on the link isn't picked yet: asked when you press Share link
        CancelUploadAhead();
        // The upload takes the file made ahead (and deletes it when done).
        var file = _prepFile;
        _prepKey = null; _prepTask = null; _prepFile = null; _prepCancel = null;
        var cts = new CancellationTokenSource();
        _upKey = key; _upCancel = cts; _upProgress = 0;
        var name = Path.GetFileName(clip.Path);
        var title = LinkTitle(clip, from, to);
        var game = clip.Game ?? "";
        var thumb = ClipLibrary.ThumbFor(clip.Path);
        var clipPath = clip.Path;
        var author = S.LinkAuthor;
        _upTask = Task.Run(async () =>
        {
            try
            {
                var (w, h) = await ClipLibrary.VideoSize(file);
                var link = await ClipLinks.Share(file, thumb, title, game, w, h, seconds, new Progress<double>(p => _upProgress = p), cts.Token, null, author, clipPath);
                link.From = from; link.To = to; link.Unshared = true; link.MadeUtc = DateTime.UtcNow;
                await Dispatcher.InvokeAsync(() => { S.Links[name] = link; TweakEngine.Save(); });
                return link;
            }
            catch { return null; }
            finally { ClipLibrary.DropLinkFile(file); }
        });
    }

    void CancelUploadAhead()
    {
        // A different part chosen, or the clip closed before it finished: stop it (a finished one stays until the
        // 3-hour sweep, in case you share it later).
        if (_upTask is { IsCompleted: false }) _upCancel?.Cancel();
        _upKey = null; _upTask = null; _upCancel = null;
    }

    async Task<string> PrepFile(string clip, double from, double to, double seconds, bool whole, Encoder h264, List<int> tracks, CancellationToken ct)
    {
        var burn = await PrepareInputBurn(clip, from, whole ? Timeline.Duration : to);
        return await ClipLibrary.ForLink(clip, from, to, seconds, h264, Math.Max(S.BitrateMbps, 20), ClipLinks.MaxBytes, tracks, burn, ct, background: true);
    }

    /// <summary>Throws away the copy made ahead (another part chosen, clip closed, or used by Get link).</summary>
    void DropPrep()
    {
        if (_upKey != null && _upKey != LinkKey()) CancelUploadAhead();
        _prepCancel?.Cancel();
        var file = _prepFile;
        var task = _prepTask;
        _prepKey = null; _prepTask = null; _prepFile = null; _prepCancel = null;
        if (file != null) ClipLibrary.DropLinkFile(file);
        else if (task != null) _ = task.ContinueWith(t => { if (t.Status == TaskStatus.RanToCompletion) ClipLibrary.DropLinkFile(t.Result); });
    }

    /// <summary>Takes the copy made ahead if it fits what's chosen now (waiting if it's nearly done); the caller owns the file.</summary>
    async Task<string> TakePrep(CancellationToken ct)
    {
        if (_prepTask == null || _prepKey != LinkKey()) { DropPrep(); return null; }
        var task = _prepTask;
        var prepCancel = _prepCancel;
        _prepKey = null; _prepTask = null; _prepFile = null; _prepCancel = null;
        using var reg = ct.Register(() => prepCancel?.Cancel());
        try { return await task; }
        catch when (!ct.IsCancellationRequested) { return null; } // didn't work ahead: make it now
    }

    /// <summary>The save button says what it will make: a shorter copy, a copy without the muted sounds, or both.</summary>
    void UpdateSaveLabel()
    {
        if (SaveCopyBtn == null) return;
        bool trimmed = Timeline.Start > 0.05 || Timeline.End < Timeline.Duration - 0.05;
        bool muted = _trackOn.Any(x => !x) || !AudioUntouched;
        SaveCopyBtn.Content = Loc.T(trimmed ? "Save trimmed copy" : muted ? "Save copy with your sound mix" : "Save a copy");
    }

    static string Clock(double s) => TimeSpan.FromSeconds(Math.Max(0, s)).ToString(s >= 3600 ? @"h\:mm\:ss" : @"m\:ss\.f", CultureInfo.InvariantCulture);

    /// <summary>Keyboard: Space play/pause, arrows step one frame (Shift: one second), I and O set start and end, Delete deletes.</summary>
    void Player_KeyDown(object sender, KeyEventArgs e)
    {
        if (PlayerLayer.Visibility != Visibility.Visible) return;
        if (e.OriginalSource is TextBox) return; // typing a title: Space, F, I, O and Delete are letters, not shortcuts
        double frame = 1.0 / 60;
        void Step(double by)
        {
            if (_playing) TogglePlay();
            var t = Math.Clamp(Timeline.Position + by, 0, Timeline.Duration);
            Timeline.Position = t;
            Player.Position = TimeSpan.FromSeconds(t);
            UpdateTimes();
        }
        switch (e.Key)
        {
            case Key.Space: TogglePlay(); break;
            case Key.Left: Step(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : -frame); break;
            case Key.Right: Step(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 1 : frame); break;
            case Key.I: Timeline.Start = Math.Min(Timeline.Position, Timeline.End - Timeline.MinLength); UpdateTimes(); Timeline.InvalidateVisual(); break;
            case Key.O: Timeline.End = Math.Max(Timeline.Position, Timeline.Start + Timeline.MinLength); UpdateTimes(); Timeline.InvalidateVisual(); break;
            case Key.Delete: Delete_Click(sender, e); break;
            case Key.F: ToggleFullscreen(); break;
            case Key.Escape: if (_fs != null) ExitFullscreen(); else ClosePlayer(); break;
            default: return;
        }
        e.Handled = true;
    }

    // ───────── Audio mixer ─────────
    // Track 1 is everything mixed; the others are its parts (Game, Discord, Spotify, Microphone...). With every part
    // on you hear (and copies keep) the original mix; with some muted, the parts left on are played (and mixed) instead.

    List<bool> _trackOn = new();
    ClipMixer _mixer;   // plays every source itself, so each can be muted live (null until loaded, or for one-track clips)
    string _partsDir;
    double _lastPos = -1;

    /// <summary>Each source's volume in this clip (0 = muted, 1 = as recorded, up to 1.5), in the order of the rows.</summary>
    List<double> _trackVol = new();
    bool AudioUntouched => _trackVol.All(v => Math.Abs(v - 1) < 0.01);

    /// <summary>
    /// The mixer: one row per source (game, Discord, music, microphone…) with a mute button and a volume slider.
    /// What you set is what you hear while you watch, and what copies, links and Discord copies keep.
    /// </summary>
    void BuildTrackToggles()
    {
        var parts = _trackNames.Count >= 2 ? ClipLibrary.SwitchTracks(_trackNames).Select(i => _trackNames[i]).ToList() : _trackNames.Select(_ => "Sound").ToList();
        _trackOn = parts.Select(_ => true).ToList();
        _trackVol = parts.Select(_ => 1.0).ToList();
        AudioPanel.Visibility = parts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        AudioRows.Children.Clear();
        for (int i = 0; i < parts.Count; i++)
        {
            int index = i;
            var icon = new TextBlock { Style = (Style)FindResource("IconText"), FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var mute = new Button { Style = (Style)FindResource("GhostButton"), Width = 34, Height = 30, Padding = new Thickness(0), BorderThickness = new Thickness(0), Content = icon, ToolTip = Loc.T("Mute") };
            var label = new TextBlock { Text = Loc.T(parts[i]), FontWeight = FontWeights.SemiBold, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Width = 92, TextTrimming = TextTrimming.CharacterEllipsis };
            var slider = new Slider { Minimum = 0, Maximum = 1.5, Value = 1, Width = 130, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0), IsMoveToPointEnabled = true, SmallChange = 0.05, LargeChange = 0.1 };
            var pct = new TextBlock { Width = 40, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, FontSize = 12, Foreground = (Brush)FindResource("TextDimBrush") };
            double before = 1;
            void Show()
            {
                bool on = _trackVol[index] > 0.005;
                icon.Text = on ? "\uE767" : "\uE74F";
                icon.Foreground = on ? (Brush)FindResource("TextBrush") : (Brush)FindResource("BadBrush");
                label.Foreground = on ? (Brush)FindResource("TextBrush") : (Brush)FindResource("TextDimBrush");
                pct.Text = on ? $"{Math.Round(_trackVol[index] * 100)}%" : Loc.T("Off");
            }
            void Set(double v)
            {
                _trackVol[index] = Math.Round(v * 20) / 20;   // 5% steps
                _trackOn[index] = _trackVol[index] > 0.005;
                Show();
                ApplyAudio();
            }
            slider.ValueChanged += (_, e) => { if (Math.Abs(e.NewValue - _trackVol[index]) > 0.001) Set(e.NewValue); };
            mute.Click += (_, _) =>
            {
                if (_trackVol[index] > 0.005) { before = _trackVol[index]; slider.Value = 0; }
                else slider.Value = before > 0.005 ? before : 1;
            };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2), Children = { mute, label, slider, pct } };
            Show();
            AudioRows.Children.Add(row);
        }
        ApplyAudio();
    }

    /// <summary>Which tracks the exported copy keeps: all of them (track 1, the full mix), some parts mixed, or none.</summary>
    /// <summary>Null (keep the original sound) until the clip's sound tracks are known, so a quick trim is never silent.</summary>
    List<int> ChosenTracks()
    {
        if (_trackOn.Count == 0) return null;
        var basic = _trackNames.Count >= 2 ? ClipLibrary.ChooseTracks(_trackNames, _trackOn) : ClipLibrary.ChooseTracks(_trackNames.Count, _trackOn);
        // Only mutes (everything left on at 100%): the plain tracks, so nothing is re-mixed that doesn't need to be.
        if (_trackVol.Where((v, k) => _trackOn[k]).All(v => Math.Abs(v - 1) < 0.01)) return basic;
        // Volumes changed: the separate sources, each at its own volume.
        if (_trackNames.Count < 2) return _trackVol[0] > 0.005 ? new List<int> { ClipLibrary.WithGain(0, _trackVol[0]) } : new List<int>();
        var parts = ClipLibrary.SwitchTracks(_trackNames);
        return parts.Select((t, k) => (t, k)).Where(x => x.k < _trackVol.Count && _trackVol[x.k] > 0.005)
            .Select(x => ClipLibrary.WithGain(x.t, _trackVol[x.k])).ToList();
    }

    void AudioBtn_Click(object sender, RoutedEventArgs e) => AudioPopup.IsOpen = !AudioPopup.IsOpen;

    /// <summary>Plays what the copy will keep: everything as recorded, only the sources left on, or nothing.</summary>
    void ApplyAudio()
    {
        var chosen = ChosenTracks() ?? new List<int> { 0 };
        int muted = _trackOn.Count(x => !x);
        AudioBtnText.Text = muted > 0 ? Loc.F("Audio ({0} muted)", muted) : !AudioUntouched ? Loc.T("Audio (mixed)") : Loc.T("Audio");
        AudioGlyph.Text = chosen.Count == 0 ? "\uE74F" : "\uE767";
        UpdateSaveLabel();
        if (_mixer != null)
        {
            // Pulse's mixer plays the sound; the video player stays silent.
            _mixer.SetChosen(chosen);
            Player.IsMuted = true;
            return;
        }
        // Before the mixer is ready (a second or so) only "everything" can be played as it is.
        bool everything = chosen.Count == 1 && chosen[0] == 0;
        Player.IsMuted = !everything;
    }

    /// <summary>Loads every source into Pulse's mixer in the background (a second or so), then switches to it.</summary>
    async Task LoadParts(string clip)
    {
        StopParts();
        if (_trackNames.Count < 2) return; // one track: the video player's own sound is all there is
        var (dir, files) = await ClipLibrary.ExtractTracks(clip, _trackNames.Count);
        if (_open?.Clip.Path != clip || files.Count == 0) { ClipLibrary.CleanParts(dir); return; }
        ClipMixer mixer = null;
        try { mixer = new ClipMixer(files); } catch { }
        if (mixer is not { Ready: true }) { mixer?.Dispose(); ClipLibrary.CleanParts(dir); return; }
        _partsDir = dir;
        _mixer = mixer;
        _mixer.Sync(Player.Position.TotalSeconds, _playing && !_scrubbing);
        ApplyAudio();
    }

    void StopParts()
    {
        var m = _mixer;
        _mixer = null;
        m?.Dispose();
        if (_partsDir != null) { var d = _partsDir; _partsDir = null; _ = Task.Delay(300).ContinueWith(_ => ClipLibrary.CleanParts(d)); }
    }

    /// <summary>Tells the mixer where the picture is (called by the player's timer); it follows seeks and loops by itself.</summary>
    void SyncParts() => _mixer?.Sync(Player.Position.TotalSeconds, _playing && !_scrubbing);

    void ShowFavorite(bool on)
    {
        FavBtnGlyph.Text = on ? "\uE735" : "\uE734"; // filled or outlined star
        FavBtnGlyph.Foreground = on ? new SolidColorBrush(Color.FromRgb(0xFB, 0xBF, 0x24)) : (Brush)FindResource("TextBrush");
        FavBtn.ToolTip = Loc.T(on ? "Unfavorite" : "Favorite (kept when the storage limit is reached)");
    }

    void PlayerClose_Click(object sender, RoutedEventArgs e) => ClosePlayer();

    // ───────── Full screen ─────────
    // A borderless window on the same monitor borrows the video and the controls; the controls fade out while
    // the clip plays and come back when the mouse moves.

    Window _fs;
    Panel _cardGrid;
    int _timelineAt, _controlsAt;
    Border _fsOverlay;
    readonly DispatcherTimer _fsIdle = new() { Interval = TimeSpan.FromSeconds(2.5) };

    void Full_Click(object sender, RoutedEventArgs e) => ToggleFullscreen();

    void Video_MouseDown(object sender, MouseButtonEventArgs e)
    {
        // Double-click: full screen. (Each click's release also toggles play, so two clicks leave it as it was.)
        if (e.ClickCount == 2) ToggleFullscreen();
    }

    void ToggleFullscreen() { if (_fs == null) EnterFullscreen(); else ExitFullscreen(); }

    // Where the video was when it moved in or out of full screen (moving reopens it at 0:00), and whether it played.
    double _resumeAt = -1;
    bool _resumePlaying;

    void RememberPlace()
    {
        _resumeAt = _pendingSeek >= 0 ? _pendingSeek : Math.Max(Player.Position.TotalSeconds, Timeline.Position);
        _resumePlaying = _playing;
    }

    /// <summary>Back to the remembered place (called when the moved video is ready, and once more when it reopens).</summary>
    void ResumePlace()
    {
        if (_resumeAt < 0) return;
        var at = Math.Clamp(_resumeAt, 0, Math.Max(0, Timeline.Duration - 0.05));
        Player.Position = TimeSpan.FromSeconds(at);
        Timeline.Position = at;
        if (_resumePlaying) Player.Play(); else Player.Pause();
        UpdateTimes();
        // Keep it a moment longer in case the player reopens after this (then it's applied again), then let go.
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        t.Tick += (_, _) => { t.Stop(); _resumeAt = -1; };
        t.Start();
    }

    void EnterFullscreen()
    {
        if (_fs != null || PlayerLayer.Visibility != Visibility.Visible) return;
        RememberPlace();
        var owner = Window.GetWindow(this);
        // The trim strip and controls sit in the clip's dock (a StackPanel since the redesign): remember where, so they go back in order.
        _cardGrid ??= (Panel)PlayerControls.Parent;
        _timelineAt = _cardGrid.Children.IndexOf(Timeline);
        _controlsAt = _cardGrid.Children.IndexOf(PlayerControls);

        Player.UnloadedBehavior = MediaState.Manual; // keep playing while it moves windows
        VideoBox.Child = null;
        _cardGrid.Children.Remove(Timeline);
        _cardGrid.Children.Remove(PlayerControls);

        var stack = new StackPanel { MaxWidth = 1400 };
        stack.Children.Add(Timeline);
        stack.Children.Add(PlayerControls);
        _fsOverlay = new Border
        {
            VerticalAlignment = VerticalAlignment.Bottom,
            Padding = new Thickness(32, 60, 32, 24),
            Background = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(0xD9, 0x08, 0x0A, 0x0F), 90),
            Child = stack,
        };
        var root = new Grid { Background = Brushes.Black };
        root.Children.Add(VideoGrid);
        root.Children.Add(_fsOverlay);

        _fs = new Window
        {
            Title = PlayerTitle.Text, Content = root, Background = Brushes.Black,
            // A new window starts with black text and the system font: use Vanta's, so the time and labels show.
            Foreground = (Brush)FindResource("TextBrush"), FontFamily = (FontFamily)FindResource("UiFont"), UseLayoutRounding = true,
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, Owner = owner,
            WindowStartupLocation = WindowStartupLocation.Manual,
            // Start inside the Pulse window so maximizing fills the monitor Pulse is on.
            Left = (owner?.Left ?? 0) + 40, Top = (owner?.Top ?? 0) + 40, Width = 640, Height = 360,
        };
        _fs.SourceInitialized += (_, _) => _fs.WindowState = WindowState.Maximized;
        _fs.PreviewKeyDown += (s, e) =>
        {
            if (e.Key is Key.Escape or Key.F) { ExitFullscreen(); e.Handled = true; return; }
            Player_KeyDown(s, e);
            ShowFsControls();
        };
        _fs.MouseMove += (_, _) => ShowFsControls();
        _fs.Closed += (_, _) => ExitFullscreen();
        _fsIdle.Tick -= FsIdle_Tick;
        _fsIdle.Tick += FsIdle_Tick;

        FullGlyph.Text = "\uE73F";
        FullBtn.ToolTip = Loc.T("Exit full screen (Esc)");
        _fs.Show();
        _fs.Activate();
        Dispatcher.BeginInvoke(ResumePlace, System.Windows.Threading.DispatcherPriority.Loaded);
        Keyboard.Focus(_fs);
        ShowFsControls();
    }

    void ShowFsControls()
    {
        if (_fs == null) return;
        _fs.Cursor = null;
        _fsOverlay.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(120)));
        _fsIdle.Stop();
        _fsIdle.Start();
    }

    void FsIdle_Tick(object sender, EventArgs e)
    {
        _fsIdle.Stop();
        if (_fs == null || !_playing || _scrubbing || _fsOverlay.IsMouseOver) return;
        _fsOverlay.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(320)));
        _fs.Cursor = Cursors.None;
    }

    void ExitFullscreen()
    {
        if (_fs == null) return;
        RememberPlace();
        var fs = _fs;
        _fs = null;
        _fsIdle.Stop();
        if (fs.Content is Grid root) root.Children.Clear();
        if (_fsOverlay?.Child is StackPanel stack) stack.Children.Clear();
        VideoBox.Child = VideoGrid;
        _cardGrid.Children.Insert(Math.Clamp(_timelineAt, 0, _cardGrid.Children.Count), Timeline);
        _cardGrid.Children.Insert(Math.Clamp(_controlsAt, 0, _cardGrid.Children.Count), PlayerControls);
        Player.UnloadedBehavior = MediaState.Close;
        FullGlyph.Text = "\uE740";
        FullBtn.ToolTip = Loc.T("Full screen (F)");
        try { fs.Close(); } catch (InvalidOperationException) { /* already closing */ }
        Window.GetWindow(this)?.Activate();
        Keyboard.Focus(PlayerLayer);
        Dispatcher.BeginInvoke(ResumePlace, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    bool _thumbDirty;

    /// <summary>The picture of the part you kept: its last kill, else three quarters into the kept part.</summary>
    double KeptMoment(double start, double end)
    {
        var inside = (Timeline.Moments ?? new()).Where(m => m.T >= start && m.T <= end).Select(m => (m.T - start, m.Kind)).ToList();
        return start + ClipLibrary.ThumbMoment(end - start, inside);
    }

    /// <summary>
    /// The library under the player is hidden while a clip is open (after the player has faded in). It sat under the
    /// see-through player background, and Windows redrew every card and thumbnail there along with each video frame,
    /// which made playback laggy.
    /// </summary>
    void LibraryBehind(bool show)
    {
        if (show) { ClipNav.Visibility = Visibility.Visible; Scroll.Visibility = Visibility.Visible; PlayerLayer.Background = _playerBg; return; }
        _playerBg ??= PlayerLayer.Background;
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) }; // once the fade-in is done
        t.Tick += (_, _) =>
        {
            t.Stop();
            if (PlayerLayer.Visibility != Visibility.Visible) return;
            ClipNav.Visibility = Visibility.Hidden; Scroll.Visibility = Visibility.Hidden;
            PlayerLayer.Background = new SolidColorBrush(Color.FromRgb(0x08, 0x0A, 0x0F)); // solid: nothing to blend with
        };
        t.Start();
    }

    Brush _playerBg;

    void ClosePlayer()
    {
        // Trimmed in the editor: the card shows the part you kept, not the start of the recording.
        if (_thumbDirty && _open != null && Timeline.Duration > 0.5)
        {
            _thumbDirty = false;
            var path = _open.Clip.Path;
            var at = KeptMoment(Timeline.Start, Timeline.End);
            _ = Task.Run(async () =>
            {
                try { await ClipLibrary.MakeThumbnail(path, at); } catch { }
                Dispatcher.BeginInvoke(LoadLibrary);
            });
        }
        _prepTimer?.Stop();
        DropPrep();
        CancelUploadAhead();
        ExitFullscreen();
        _openedPath = null;
        _playerTimer.Stop();
        OverlayEveryFrame(false);
        Player.Stop();
        Player.Close();
        Player.Source = null;
        StopParts();
        _inputs = null;
        InputBox.Visibility = Visibility.Collapsed;
        _playing = false;
        _scrubbing = false;
        PlayerLayer.Visibility = Visibility.Collapsed;
        LibraryBehind(true);
    }

    Core.Clips.Encoder BestEncoder() => Encoders.Pick(_encoders, S.Codec) ?? Encoders.Pick(_encoders, "h264");

    async void Trim_Click(object sender, RoutedEventArgs e)
    {
        if (_open == null) return;
        var enc = BestEncoder();
        if (enc == null) return;
        Player.Pause(); _playing = false; PlayGlyph.Text = "";
        var steps = new List<ProgressStep> { new("Cutting the clip") };
        MainWindow.Instance.ShowSteps("Saving the trimmed copy", "", steps, "");
        steps[0].Start();
        try
        {
            var burn = await PrepareInputBurn(_open.Clip.Path, Timeline.Start, Timeline.End);
            bool asRecorded = _trackOn.All(x => x) && AudioUntouched; // every sound track kept as it was
            var path = await ClipLibrary.Trim(_open.Clip.Path, Timeline.Start, Timeline.End, enc, Math.Max(S.BitrateMbps, 20), ChosenTracks(), burn,
                audioAsRecorded: asRecorded, progress: p => Dispatcher.BeginInvoke(() => { steps[0].Fraction = p; steps[0].Detail = $"{p:0%}"; }));
            await ClipLibrary.MakeThumbnail(path, KeptMoment(Timeline.Start, Timeline.End) - Timeline.Start);
            // The copy keeps your name for the clip.
            if (_open.Clip.CustomName is { } nm) { S.Names[Path.GetFileNameWithoutExtension(path)] = nm; TweakEngine.Save(); }
            steps[0].Finish(Format.Bytes(new FileInfo(path).Length));
            await MainWindow.Instance.FinishSteps("Trimmed copy saved", Loc.F("Saved as {0}. The original is untouched.", Path.GetFileName(path)));
            LoadLibrary();
        }
        catch (Exception ex)
        {
            steps[0].Skip(Loc.T("Didn't finish"));
            await MainWindow.Instance.FinishSteps("Trimming didn't work", ex.Message, ok: false);
        }
    }

    /// <summary>
    /// Uploads the clip (or the part kept on the timeline) at full quality and copies a link that plays inside Discord.
    /// Sharing the same clip again copies the same link instead of uploading it twice.
    /// </summary>
    async void Link_Click(object sender, RoutedEventArgs e)
    {
        if (_open == null) return;
        // The first link: which name Discord shows above it (a username, or Anonymous). Asked once.
        if (!S.LinkNameChosen)
        {
            var picked = await LinkNameDialog.Ask(S.LinkName);
            if (picked == null || _open == null) return;
            S.LinkName = picked;
            S.LinkNameChosen = true;
            LinkNameBox.Text = picked;
            TweakEngine.Save();
        }
        var clip = _open.Clip;
        bool whole = Timeline.Start <= 0.01 && Timeline.End >= Timeline.Duration - 0.05;
        double from = whole ? 0 : Timeline.Start, to = whole ? 0 : Timeline.End;
        double seconds = whole ? Timeline.Duration : to - from;
        var key = Path.GetFileName(clip.Path);
        // Already going up (started when you opened the clip): copy the link now, it plays once the last bytes land.
        if (_upTask != null && _upKey == LinkKey())
        {
            var up = _upTask;
            if (!up.IsCompleted)
            {
                var steps0 = new List<ProgressStep> { new("Uploading") };
                MainWindow.Instance.ShowSteps("Sharing a link", "It started uploading when you opened the clip. Links look slightly below the original clip.", steps0, "");
                steps0[0].Start();
                var tick = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
                tick.Tick += (_, _) => steps0[0].Detail = $"{_upProgress:0%}";
                tick.Start();
                var done = await up;
                tick.Stop();
                if (done != null) steps0[0].Finish(Loc.T("Done")); else steps0[0].Skip(Loc.T("Didn't finish"));
                if (done != null)
                {
                    done.Unshared = false; TweakEngine.Save();
                    CopyLink(done.Url);
                    await MainWindow.Instance.FinishSteps("Link copied", Loc.F("{0} is on your clipboard. Paste it in Discord or anywhere else. It works for 7 days.", done.Url));
                    return;
                }
                MainWindow.Instance.CloseSteps();
            }
        }
        if (S.Links.TryGetValue(key, out var had) && !had.Expired && !string.IsNullOrEmpty(had.Id) && Math.Abs(had.From - from) < 0.05 && Math.Abs(had.To - to) < 0.05
            // A link made ahead has every sound track and no inputs drawn on: use it only when that's what's asked for.
            && (!had.Unshared || ((_inputs == null || _inputMode == "off") && _trackOn.All(x => x) && AudioUntouched)))
        {
            if (had.Unshared) { had.Unshared = false; TweakEngine.Save(); }
            CopyLink(had.Url);
            MainWindow.Instance.Toast(Loc.T("Link copied. Paste it anywhere: it plays right in Discord."), ToastKind.Success);
            return;
        }
        // Once: what sharing means. The host is public and anonymous, so a shared clip can't be taken back.
        if (!S.LinksNoteSeen)
        {
            if (!await MainWindow.Instance.Confirm(Loc.T("Share clips as links?"),
                    Loc.T("The clip is uploaded to Vanta's clip server, and anyone with the link can watch it, right inside Discord. Links last 7 days, then the clip is deleted."),
                    Loc.T("Share"), Loc.T("Cancel"))) return;
            S.LinksNoteSeen = true;
            TweakEngine.Save();
        }

        var h264 = Encoders.Pick(_encoders, "h264");
        if (h264 == null) return;
        Player.Pause(); _playing = false; PlayGlyph.Text = "";
        var steps = new List<ProgressStep> { new("Getting the clip ready"), new("Uploading") { Weight = 3 } };
        MainWindow.Instance.ShowSteps("Sharing a link", "Anyone with the link can watch it, right inside Discord. No Nitro needed. Links look slightly below the original clip.", steps, "");
        using var cancel = new CancellationTokenSource();
        MainWindow.Instance.AllowStepStop(() => cancel.Cancel(), "Cancel", "Cancelling…");
        steps[0].Start();
        string file = null;
        try
        {
            _prepTimer?.Stop();
            file = await TakePrep(cancel.Token);
            if (file == null || !File.Exists(file))
            {
                var burn = await PrepareInputBurn(clip.Path, from, whole ? Timeline.Duration : to);
                file = await ClipLibrary.ForLink(clip.Path, from, to, seconds, h264, Math.Max(S.BitrateMbps, 20), ClipLinks.MaxBytes, ChosenTracks(), burn, cancel.Token);
            }
            var (w, h) = await ClipLibrary.VideoSize(file);
            steps[0].Finish(Format.Bytes(new FileInfo(file).Length));
            steps[1].Start();
            var progress = new Progress<double>(p => steps[1].Detail = $"{p:0%}");
            var title = LinkTitle(clip, from, to);   // your name for it, else the play ("3K"), else the game
            bool early = false;
            void Ready(string url) => Dispatcher.BeginInvoke(() =>
            {
                // On the clipboard while it uploads (like Medal): paste it now, it turns into the player when it's done.
                early = true;
                CopyLink(url);
                steps[1].Detail = Loc.T("Link copied");
                MainWindow.Instance.Toast(Loc.T("Link copied. It plays as soon as the upload finishes."), ToastKind.Success);
            });
            var link = await ClipLinks.Share(file, ClipLibrary.ThumbFor(clip.Path), title, clip.Game ?? "", w, h, seconds, progress, cancel.Token, Ready, S.LinkAuthor, clip.Path);
            MainWindow.Instance.AllowStepStop(null); // the link exists now
            link.From = from; link.To = to;
            S.Links[key] = link;
            TweakEngine.Save();
            steps[1].Finish(Loc.T("Done"));
            if (!early) CopyLink(link.Url);
            TweakEngine.AddLog("clips", $"Shared a link to {key}");
            await MainWindow.Instance.FinishSteps("Link copied", Loc.F("{0} is on your clipboard. Paste it in Discord or anywhere else. It works for 7 days.", link.Url));
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            // Nothing is left behind: the half-made copy is deleted below and a half upload is taken off the server.
            MainWindow.Instance.CloseSteps();
            MainWindow.Instance.Toast(Loc.T("Link cancelled."), ToastKind.Info);
        }
        catch (Exception ex)
        {
            foreach (var st in steps) if (!st.IsDone) st.Skip(Loc.T("Didn't finish"));
            TweakEngine.AddLog("clips", "Share link failed: " + ex.Message);
            await MainWindow.Instance.FinishSteps("The link didn't work", Loc.T(ex.Message), ok: false);
        }
        finally { ClipLibrary.DropLinkFile(file); }
    }

    static void CopyLink(string url) { try { Clipboard.SetText(url); } catch { } }

    /// <summary>
    /// A card's Copy link: copies the whole clip's link if it has one, else makes one (like Share link in the editor,
    /// with every sound track and nothing drawn on) and copies it, the card showing how far it's got.
    /// </summary>
    async void CardLink_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if ((sender as FrameworkElement)?.Tag is not ClipVm vm || vm.Clip == null) return;
        if (vm.Busy) return;   // already making it
        var clip = vm.Clip;
        var key = Path.GetFileName(clip.Path);
        if (S.Links.TryGetValue(key, out var had) && !had.Expired && !string.IsNullOrEmpty(had.Id) && had.From < 0.05 && had.To < 0.05)
        {
            if (had.Unshared) { had.Unshared = false; TweakEngine.Save(); }
            CopyLink(had.Url);
            MainWindow.Instance.Toast(Loc.T("Link copied. Paste it anywhere: it plays right in Discord."), ToastKind.Success);
            return;
        }
        if (!S.LinkNameChosen)
        {
            var picked = await LinkNameDialog.Ask(S.LinkName);
            if (picked == null) return;
            S.LinkName = picked; S.LinkNameChosen = true;
            LinkNameBox.Text = picked;
            TweakEngine.Save();
        }
        if (!S.LinksNoteSeen)
        {
            if (!await MainWindow.Instance.Confirm(Loc.T("Share clips as links?"),
                    Loc.T("The clip is uploaded to Vanta's clip server, and anyone with the link can watch it, right inside Discord. Links last 7 days, then the clip is deleted."),
                    Loc.T("Share"), Loc.T("Cancel"))) return;
            S.LinksNoteSeen = true;
            TweakEngine.Save();
        }
        var h264 = Encoders.Pick(_encoders, "h264");
        if (h264 == null) { MainWindow.Instance.Toast(Loc.T("Clips isn't set up yet, so links can't be made."), ToastKind.Info); return; }
        string file = null;
        try
        {
            vm.LinkLabel = Loc.T("Getting ready…");
            double seconds = clip.Seconds > 0 ? clip.Seconds : await ClipLibrary.Duration(clip.Path);
            file = await ClipLibrary.ForLink(clip.Path, 0, 0, seconds, h264, Math.Max(S.BitrateMbps, 20), ClipLinks.MaxBytes, null, null, default);
            var (w, h) = await ClipLibrary.VideoSize(file);
            vm.LinkLabel = Loc.T("Uploading…");
            var progress = new Progress<double>(p => vm.LinkLabel = Loc.F("Uploading {0}", p.ToString("0%", CultureInfo.CurrentCulture)));
            bool early = false;
            void Ready(string url) => Dispatcher.BeginInvoke(() =>
            {
                early = true;
                CopyLink(url);
                MainWindow.Instance.Toast(Loc.T("Link copied. It plays as soon as the upload finishes."), ToastKind.Success);
            });
            var link = await ClipLinks.Share(file, ClipLibrary.ThumbFor(clip.Path), LinkTitle(clip, 0, 0), clip.Game ?? "", w, h, seconds, progress, default, Ready, S.LinkAuthor, clip.Path);
            link.From = 0; link.To = 0;
            S.Links[key] = link;
            TweakEngine.Save();
            if (!early) { CopyLink(link.Url); MainWindow.Instance.Toast(Loc.T("Link copied. Paste it anywhere: it plays right in Discord."), ToastKind.Success); }
            TweakEngine.AddLog("clips", $"Shared a link to {key}");
        }
        catch (Exception ex)
        {
            TweakEngine.AddLog("clips", "Copy link failed: " + ex.Message);
            MainWindow.Instance.Toast(Loc.T("The link didn't work. Try again in a moment."), ToastKind.Warning);
        }
        finally
        {
            ClipLibrary.DropLinkFile(file);
            vm.LinkLabel = null;
        }
    }

    // ───────── Vanta account ─────────

    CancellationTokenSource _signIn;

    void AccountChanged() => Dispatcher.BeginInvoke(ShowAccount);

    void ShowAccount()
    {
        var u = Account.User;
        bool on = Account.SignedIn;
        AccountBtn.IsEnabled = true;
        AccountBtn.Content = Loc.T(on ? "Sign out" : "Sign in with Discord");
        AccountBtn.Style = (Style)FindResource(on ? "GhostButton" : "PrimaryButton");
        ProfileBtn.Visibility = on && u != null ? Visibility.Visible : Visibility.Collapsed;
        DeleteAccountLink.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        AccountPic.Visibility = on && u != null ? Visibility.Visible : Visibility.Collapsed;
        if (on && u != null)
        {
            AccountText.Text = Loc.F("Signed in as {0} (@{1}). Links you share go on your profile.", u.Name, u.Username);
            try
            {
                var img = new System.Windows.Media.Imaging.BitmapImage();
                img.BeginInit(); img.UriSource = new Uri(u.Avatar); img.DecodePixelWidth = 60; img.EndInit();
                AccountPic.Background = new System.Windows.Media.ImageBrush(img) { Stretch = System.Windows.Media.Stretch.UniformToFill };
            }
            catch { }
        }
        else if (on) AccountText.Text = Loc.T("Signed in.");
        else AccountText.Text = Loc.T("Sign in with Discord: every link you share goes on your Vanta profile, a page with your clips that anyone can open.");
    }

    async void Account_Click(object sender, RoutedEventArgs e)
    {
        if (Account.SignedIn) { await Account.SignOut(); MainWindow.Instance.Toast(Loc.T("Signed out")); return; }
        if (_signIn != null) { _signIn.Cancel(); return; }   // pressed again while waiting: stop waiting
        _signIn = new CancellationTokenSource();
        AccountBtn.Content = Loc.T("Waiting for Discord… (cancel)");
        AccountText.Text = Loc.T("Approve Vanta in the browser window that opened, then come back here.");
        string error;
        try { error = await Account.SignIn(_signIn.Token); }
        catch (OperationCanceledException) { error = null; }
        finally { _signIn = null; }
        ShowAccount();
        if (error != null) MainWindow.Instance.Toast(Loc.T(error), ToastKind.Warning);
        else if (Account.User is { } u)
        {
            MainWindow.Instance.Toast(Loc.F("Signed in as {0}", u.Name), ToastKind.Success);
            // Your Discord name on links, unless you already picked one.
            if (!S.LinkNameChosen || string.IsNullOrWhiteSpace(S.LinkName)) { S.LinkName = u.Name; S.LinkNameChosen = true; LinkNameBox.Text = u.Name; TweakEngine.Save(); }
        }
    }

    void Profile_Click(object sender, RoutedEventArgs e)
    {
        if (Account.User?.Profile is { } url) try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }

    async void DeleteAccount_Click(object sender, MouseButtonEventArgs e)
    {
        if (!await MainWindow.Instance.Confirm(Loc.T("Delete your Vanta account?"),
            Loc.T("Your profile and the list of clips you shared are deleted from Vanta's server. Links you already shared keep working until they expire. Your clips on this PC aren't touched."),
            Loc.T("Delete account"))) return;
        var error = await Account.DeleteAccount();
        ShowAccount();
        MainWindow.Instance.Toast(error == null ? Loc.T("Account deleted") : Loc.T(error), error == null ? ToastKind.Success : ToastKind.Warning);
    }

    void LinkName_Changed(object sender, KeyboardFocusChangedEventArgs e)
    {
        var name = LinkNameBox.Text.Trim();
        if (name == (S.LinkName ?? "") && S.LinkNameChosen) return;
        S.LinkName = name;
        S.LinkNameChosen = true; // typed here: that's the choice (empty = Anonymous)
        TweakEngine.Save();
    }

    async void Discord_Click(object sender, RoutedEventArgs e)
    {
        if (_open == null) return;
        var enc = BestEncoder();
        if (enc == null) return;
        Player.Pause(); _playing = false; PlayGlyph.Text = "";
        var steps = new List<ProgressStep> { new("Shrinking to fit Discord") };
        MainWindow.Instance.ShowSteps("Making a Discord copy", "1080p, as sharp as fits in 10 MB, made on your graphics card. Clips up to about 20 seconds stay at 60 FPS; longer ones use 30 FPS so they stay 1080p. It looks slightly below the original clip.", steps, "");
        steps[0].Start();
        try
        {
            bool whole = Timeline.Start <= 0.01 && Timeline.End >= Timeline.Duration - 0.05;
            var burn = await PrepareInputBurn(_open.Clip.Path, whole ? 0 : Timeline.Start, whole ? Timeline.Duration : Timeline.End);
            var path = await ClipLibrary.ForDiscord(_open.Clip.Path, enc, whole ? 0 : Timeline.Start, whole ? 0 : Timeline.End, ChosenTracks(), burn,
                progress: p => Dispatcher.BeginInvoke(() => { steps[0].Fraction = p; steps[0].Detail = $"{p:0%}"; }));
            if (!ClipLibrary.LastDiscordReused) await ClipLibrary.MakeThumbnail(path);
            steps[0].Finish(Format.Bytes(new FileInfo(path).Length));
            // Put the file on the clipboard so it can be pasted straight into Discord.
            try { Clipboard.SetFileDropList(new System.Collections.Specialized.StringCollection { path }); } catch { }
            await MainWindow.Instance.FinishSteps("Ready for Discord",
                ClipLibrary.LastDiscordReused
                    ? Loc.F("Using the Discord copy you already made ({0}). It's copied: paste it into a Discord chat with Ctrl+V.", Path.GetFileName(path))
                    : Loc.F("{0} is copied: paste it into a Discord chat with Ctrl+V.", Path.GetFileName(path)));
            if (!ClipLibrary.LastDiscordReused) LoadLibrary();
        }
        catch (Exception ex)
        {
            steps[0].Skip(Loc.T("Didn't finish"));
            await MainWindow.Instance.FinishSteps("The Discord copy didn't work", ex.Message, ok: false);
        }
    }

    /// <summary>Bring clips in from Medal or another clipping app (or any folder).</summary>
    async void Import_Click(object sender, RoutedEventArgs e)
    {
        ImportBtn.IsEnabled = false;
        List<ImportSource> sources;
        try { sources = await Task.Run(() => ClipImport.FindSources(S)); }
        finally { ImportBtn.IsEnabled = true; }
        var menu = new ContextMenu { PlacementTarget = ImportBtn, Placement = System.Windows.Controls.Primitives.PlacementMode.Top };
        foreach (var src in sources)
        {
            var mi = new MenuItem { Header = Loc.F("{0}: {1} clips", src.App, src.Count), ToolTip = src.Folder };
            mi.Click += async (_, _) => await ImportFrom(src.Folder, src.App);
            menu.Items.Add(mi);
        }
        if (sources.Count == 0) menu.Items.Add(new MenuItem { Header = Loc.T("No Medal, NVIDIA or Game Bar clips found"), IsEnabled = false });
        menu.Items.Add(new Separator());
        var pick = new MenuItem { Header = Loc.T("Choose a folder…") };
        pick.Click += async (_, _) =>
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog { Title = Loc.T("Choose a folder with clips") };
            if (dlg.ShowDialog() == true) await ImportFrom(dlg.FolderName, Path.GetFileName(dlg.FolderName.TrimEnd('\\')));
        };
        menu.Items.Add(pick);
        menu.IsOpen = true;
    }

    async Task ImportFrom(string folder, string app)
    {
        var clips = await Task.Run(() => ClipImport.Scan(folder, app, S));
        if (clips.Count == 0) { MainWindow.Instance.Toast(Loc.T("Every clip there is already in Vanta."), ToastKind.Info); return; }
        var size = Format.Bytes(clips.Sum(c => c.Size));
        if (!await MainWindow.Instance.Confirm(Loc.F("Import {0} clips from {1}?", clips.Count, app),
                Loc.F("{0} clips ({1}) from {2}. On the same drive they're added without using extra space; the originals stay where they are, untouched.", clips.Count, size, folder),
                Loc.T("Import"), Loc.T("Cancel"))) return;
        var steps = new List<ProgressStep> { new("Bringing in your clips") };
        MainWindow.Instance.ShowSteps("Importing clips", "", steps, "");
        steps[0].Start();
        try
        {
            var progress = new Progress<double>(f => steps[0].Fraction = f);
            var (added, linked, copied) = await Task.Run(() => ClipImport.Import(clips, S, progress));
            TweakEngine.Save();
            steps[0].Finish(Loc.F("{0} clips", added));
            await MainWindow.Instance.FinishSteps("Clips imported", linked == added
                ? Loc.F("{0} clips from {1} are in your library, using no extra space.", added, app)
                : Loc.F("{0} clips from {1} are in your library ({2} copied from another drive).", added, app, Format.Bytes(copied)));
            LoadLibrary();
        }
        catch (Exception ex)
        {
            steps[0].Skip(Loc.T("Didn't finish"));
            await MainWindow.Instance.FinishSteps("The import didn't finish", ex.Message, ok: false);
        }
    }

    /// <summary>Medal-style extras: a vertical copy for TikTok / Shorts, slow motion, a GIF, or the current frame as a picture.</summary>
    void ExportMore_Click(object sender, RoutedEventArgs e)
    {
        if (_open == null) return;
        var menu = new ContextMenu { PlacementTarget = ExportMoreBtn, Placement = System.Windows.Controls.Primitives.PlacementMode.Top };
        void Item(string glyph, string title, string note, Func<Task<string>> make, bool copyFile = false)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(new TextBlock { Text = glyph, FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
            var tx = new StackPanel();
            tx.Children.Add(new TextBlock { Text = Loc.T(title), FontWeight = FontWeights.SemiBold });
            tx.Children.Add(new TextBlock { Text = Loc.T(note), FontSize = 11.5, Opacity = 0.7 });
            sp.Children.Add(tx);
            var mi = new MenuItem { Header = sp };
            mi.Click += async (_, _) => await Export(title, make, copyFile);
            menu.Items.Add(mi);
        }
        double from = Timeline.Start, to = Timeline.End;
        var enc = BestEncoder();
        if (enc != null)
        {
            Item("\uE8C4", "Vertical for TikTok / Shorts", "9:16, the middle of the screen", () => ClipLibrary.Vertical(_open.Clip.Path, from, to, enc));
            Item("\uE916", "Slow motion (0.5×)", "The selected part at half speed", () => ClipLibrary.SlowMotion(_open.Clip.Path, from, to, enc, 0.5));
            Item("\uE916", "Super slow (0.25×)", "Best from clips recorded at 120 fps or more", () => ClipLibrary.SlowMotion(_open.Clip.Path, from, to, enc, 0.25));
        }
        Item("\uE8B9", "GIF", "Up to 15 seconds, small enough to post anywhere", () => ClipLibrary.Gif(_open.Clip.Path, from, to), copyFile: true);
        double at = Player.Position.TotalSeconds;
        Item("\uE722", "Save this frame as a picture", "Full size PNG of where the video is paused", () => ClipLibrary.Frame(_open.Clip.Path, at), copyFile: true);
        menu.IsOpen = true;
    }

    async Task Export(string title, Func<Task<string>> make, bool copyFile)
    {
        Player.Pause(); _playing = false; PlayGlyph.Text = "\uE768";
        var steps = new List<ProgressStep> { new(title) };
        MainWindow.Instance.ShowSteps(title, "", steps, "");
        steps[0].Start();
        try
        {
            var path = await make();
            steps[0].Finish(Format.Bytes(new FileInfo(path).Length));
            if (path.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)) { await ClipLibrary.MakeThumbnail(path); LoadLibrary(); }
            if (copyFile) try { Clipboard.SetFileDropList(new System.Collections.Specialized.StringCollection { path }); } catch { }
            await MainWindow.Instance.FinishSteps("Saved", copyFile ? Loc.F("{0} is copied: paste it into a chat with Ctrl+V.", Path.GetFileName(path)) : Loc.F("Saved as {0}. The original is untouched.", Path.GetFileName(path)));
        }
        catch (Exception ex)
        {
            steps[0].Skip(Loc.T("Didn't finish"));
            await MainWindow.Instance.FinishSteps("That didn't work", ex.Message, ok: false);
        }
    }

    // ───────── Input overlay ─────────

    InputTimeline _inputs;
    string _inputMode = "off"; // "off", "kbm", "xbox", "ps"

    void LoadInputs(string clip)
    {
        _inputs = InputTimeline.Load(clip);
        InputPanel.Visibility = _inputs?.HasInput == true ? Visibility.Visible : Visibility.Collapsed;
        InputChips.Children.Clear();
        if (_inputs?.HasInput != true) { _inputMode = "off"; InputBox.Visibility = Visibility.Collapsed; return; }
        _inputMode = _inputs.MostUsed();
        var pad = _inputs.PadKind == "ps" ? ("PlayStation", "ps") : ("Xbox", "xbox");
        foreach (var (label, value) in new[] { ("Off", "off"), ("Keyboard and mouse", "kbm"), pad })
        {
            var rb = new RadioButton { Style = (Style)FindResource("Chip"), Content = Loc.T(label), GroupName = "clips-input", Tag = value, Margin = new Thickness(0, 0, 6, 0), IsChecked = value == _inputMode };
            rb.Checked += (s, _) => { _inputMode = (string)((FrameworkElement)s).Tag; ShowInputMode(); };
            InputChips.Children.Add(rb);
        }
        ShowInputMode();
    }

    void ShowInputMode()
    {
        InputBox.Visibility = _inputMode == "off" ? Visibility.Collapsed : Visibility.Visible;
        if (_inputMode != "off") { InputView.Kind = _inputMode; InputView.Frame = _inputs?.At(Timeline.Position); }
        bool viewer = UseViewer;
        InputView.Visibility = viewer ? Visibility.Collapsed : Visibility.Visible;
        ViewerImage.Visibility = viewer ? Visibility.Visible : Visibility.Collapsed;
        if (viewer) { _viewerWant = null; ShowViewer(InputView.Frame); }
        VideoGrid_SizeChanged(null, null);
    }

    double _displayAspect;

    /// <summary>A stretched clip is drawn at the screen's shape; every other clip keeps its own.</summary>
    void FitVideo()
    {
        if (_displayAspect <= 0) { Player.Stretch = Stretch.Uniform; Player.Width = Player.Height = double.NaN; return; }
        double w = VideoGrid.ActualWidth, h = VideoGrid.ActualHeight;
        if (w <= 0 || h <= 0) return;
        // On the clip screen the clip fills the window (cut at the edges by a few per cent at most); a clip of another
        // shape, and full screen, show whole.
        bool cover = _fs == null && Math.Abs(w / h / _displayAspect - 1) < 0.15;
        if ((w / h > _displayAspect) != cover) w = h * _displayAspect; else h = w / _displayAspect;
        Player.Stretch = Stretch.Fill;
        Player.Width = w;
        Player.Height = h;
    }

    void VideoGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        FitVideo();
        // A compact overlay: about a sixth of the picture's height, like the burned-in copy.
        double picture = double.IsNaN(Player.Height) || Player.Height <= 0
            ? Math.Min(VideoGrid.ActualHeight, Player.NaturalVideoHeight > 0 ? VideoGrid.ActualWidth * Player.NaturalVideoHeight / Player.NaturalVideoWidth : VideoGrid.ActualHeight)
            : Player.Height;
        InputBox.Height = Math.Max(48, picture * InputOverlayView.Share);
        // Top right of the picture itself (not of the black bars around it).
        double barX = Math.Max(0, (VideoGrid.ActualWidth - (double.IsNaN(Player.Width) ? VideoGrid.ActualWidth : Player.Width)) / 2);
        double barY = Math.Max(0, (VideoGrid.ActualHeight - picture) / 2);
        double pad = Math.Max(8, picture * 0.025);
        bool left = S.InputCorner.EndsWith("Left"), bottom = S.InputCorner.StartsWith("Bottom");
        InputBox.HorizontalAlignment = left ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        InputBox.VerticalAlignment = bottom ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        // When there's a black bar above or below the picture with room for it (a stretched or tall clip, full screen
        // on a 16:10 screen), the overlay sits in the bar and covers nothing of the game (like the minimap).
        double inBar = barY >= InputBox.Height + 2 * 6 ? Math.Max(6, (barY - InputBox.Height) / 2) : -1;
        double y = inBar >= 0 ? inBar : barY + pad;
        InputBox.Margin = new Thickness(left ? barX + pad : 0, bottom ? 0 : y, left ? 0 : barX + pad, bottom ? y : 0);
        InputView.Theme = S.InputTheme;
    }

    /// <summary>
    /// Pictures of the overlay for each change between <paramref name="from"/> and <paramref name="to"/>, and an
    /// FFmpeg concat list that shows each for as long as it was held. Null when the overlay is off.
    /// </summary>
    async Task<InputBurn> PrepareInputBurn(string clip, double from, double to)
    {
        if (_inputs == null || _inputMode == "off") return null;
        var (_, height) = await ClipLibrary.VideoSize(clip);
        if (height <= 0) height = 1080;
        var part = _inputs.Slice(from, to);
        if (part.Frames.Count == 0) return null;
        // Changes closer than 1/30 s apart share one picture (a quick tap still shows for a frame), then the pictures
        // go back to the real times.
        var frames = part.ForPictures(1 / 30.0);
        double scale = height * InputOverlayView.Share / InputOverlayView.BaseSize(_inputMode).Height;
        var dir = Path.Combine(Path.GetTempPath(), "pulse-input-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        // gamepadviewer: photograph the page at each moment, then cut every picture to the same box.
        List<(byte[] Px, int W, int H)> viewerShots = null;
        var viewerBox = Int32Rect.Empty;
        if (UseViewer)
        {
            try
            {
                var page = await Viewer();
                viewerShots = new List<(byte[], int, int)>();
                InputFrame last = null;
                foreach (var f in frames)
                {
                    if (last != null && f.SameAs(last)) { viewerShots.Add(viewerShots[^1]); continue; }
                    var pic = PadViewer.Cut(await page.Shot(f));
                    viewerBox = PadViewer.Union(viewerBox, PadViewer.Bounds(pic.Px, pic.W, pic.H));
                    viewerShots.Add(pic);
                    last = f;
                }
                if (viewerBox.IsEmpty) viewerShots = null;
            }
            catch (Exception ex) { TweakEngine.AddLog("clips", "gamepadviewer overlay: " + ex.Message); viewerShots = null; }
        }
        var list = new System.Text.StringBuilder("ffconcat version 1.0\n");
        double length = to - from;
        // Each picture is drawn on the window thread (WPF needs that), then handed off to be saved as PNG. Between pictures
        // the window gets a turn at a lower priority than drawing and playback, so a playing clip never stutters.
        var saves = new List<Task>();
        for (int i = 0; i < frames.Count; i++)
        {
            var png = Path.Combine(dir, $"{i:D5}.png");
            var bmp = viewerShots != null
                ? PadViewer.Crop(viewerShots[i], viewerBox, height * InputOverlayView.Share * 1.15)
                : InputOverlayView.Render(frames[i], _inputMode, scale, S.InputTheme);
            bmp.Freeze();
            saves.Add(Task.Run(() => { using var fs = File.Create(png); var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp)); enc.Save(fs); }));
            double next = i + 1 < frames.Count ? frames[i + 1].T : length;
            list.Append($"file '{png.Replace("\\", "/")}'\nduration {Math.Max(0.001, next - frames[i].T).ToString("0.###", CultureInfo.InvariantCulture)}\n");
            if (i % 4 == 3) await Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
        }
        await Task.WhenAll(saves);
        // The concat format needs the last picture listed once more.
        list.Append($"file '{Path.Combine(dir, $"{frames.Count - 1:D5}.png").Replace("\\", "/")}'\n");
        var listFile = Path.Combine(dir, "list.txt");
        File.WriteAllText(listFile, list.ToString());
        return new InputBurn(dir, listFile, S.InputCorner);
    }

    void PadViewer_LostFocus(object sender, RoutedEventArgs e)
    {
        var url = PadViewerBox.Text.Trim();
        if (url.Length > 0 && !PadViewer.Valid(url))
        {
            PadViewerNote.Text = Loc.T("That isn't a gamepadviewer.com link. Copy the whole link from gamepadviewer, starting with https://gamepadviewer.com/");
            return;
        }
        PadViewerNote.Text = Loc.T("Paste your gamepadviewer.com link, the same one you'd add to OBS. Clips with a controller then show that overlay instead of Vanta's, in the player and in copies. Leave it empty to use Vanta's.");
        if (url == (S.PadViewerUrl ?? "")) return;
        S.PadViewerUrl = url;
        TweakEngine.Save();
        CloseViewer();
        if (_open != null) ShowInputMode();
    }

    // ───────── gamepadviewer overlay ─────────

    bool UseViewer => _inputMode is "xbox" or "ps" && PadViewer.Valid(S.PadViewerUrl);
    PadViewerPage _viewer;
    string _viewerFor;
    Task<PadViewerPage> _viewerOpening;
    Int32Rect _viewerBox = Int32Rect.Empty;
    InputFrame _viewerWant;
    bool _viewerBusy;

    async Task<PadViewerPage> Viewer()
    {
        string key = S.PadViewerUrl + "|" + _inputMode;
        if (_viewer != null && _viewerFor == key) return _viewer;
        CloseViewer();
        _viewerFor = key;
        _viewerOpening ??= PadViewerPage.Open(S.PadViewerUrl, _inputMode);
        try { _viewer = await _viewerOpening; }
        finally { _viewerOpening = null; }
        return _viewer;
    }

    void CloseViewer()
    {
        _viewer?.Dispose();
        _viewer = null;
        _viewerFor = null;
        _viewerBox = Int32Rect.Empty;
        ViewerImage.Source = null;
    }

    /// <summary>Shows the gamepadviewer overlay at the moment the player is on (newest wins; one picture at a time).</summary>
    async void ShowViewer(InputFrame frame)
    {
        _viewerWant = frame ?? new InputFrame();
        if (_viewerBusy) return;
        _viewerBusy = true;
        try
        {
            var page = await Viewer();
            InputFrame shown = null;
            while (UseViewer && _viewerWant != null && !ReferenceEquals(shown, _viewerWant))
            {
                shown = _viewerWant;
                var pic = PadViewer.Cut(await page.Shot(shown));
                _viewerBox = PadViewer.Union(_viewerBox, PadViewer.Bounds(pic.Px, pic.W, pic.H));
                if (!_viewerBox.IsEmpty) ViewerImage.Source = PadViewer.Crop(pic, _viewerBox);
            }
        }
        catch (Exception ex)
        {
            TweakEngine.AddLog("clips", "gamepadviewer overlay: " + ex.Message);
            ViewerImage.Visibility = Visibility.Collapsed;
            InputView.Visibility = Visibility.Visible;
        }
        finally { _viewerBusy = false; }
    }

    void VoicePhrase_LostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        var p = VoicePhraseBox.Text.Trim();
        if (p == (string.IsNullOrWhiteSpace(S.VoicePhrase) ? VoiceClip.DefaultPhrase : S.VoicePhrase)) return;
        S.VoicePhrase = p == VoiceClip.DefaultPhrase ? "" : p;
        Changed(restart: true);
    }

    bool _settingsOpen;

    void Settings_Click(object sender, RoutedEventArgs e)
    {
        SelectView(_settingsOpen ? "all" : "settings");
    }

    // ───────── Long recording ─────────

    async void SessionNow_Click(object sender, RoutedEventArgs e)
    {
        SessionNowBtn.IsEnabled = false;
        await ClipsService.ToggleSession();
        UpdateUsage();
    }

    // ───────── What Clips costs ─────────

    bool _costRunning;

    async void Cost_Click(object sender, RoutedEventArgs e)
    {
        var pid = GameDetector.GamePid;
        string exe = null;
        try { if (pid > 0) using (var p = Process.GetProcessById(pid)) exe = p.ProcessName; } catch { }
        if (exe == null) { await MainWindow.Instance.Alert("Start a game first", "The test measures the game you're playing, with Clips off and on."); return; }
        if (!await MainWindow.Instance.Confirm("Test what Clips costs",
                Loc.F("Vanta measures {0} for about 2 minutes: three times with Clips off and three times with it on, taking turns. Keep playing something steady (the same map or a replay) so the runs are comparable.", ClipsService.Game ?? exe), "Start"))
            return;
        _costRunning = true;
        CostBtn.IsEnabled = false;
        CostBox.Visibility = Visibility.Visible;
        var off = new List<RunSummary>();
        var on = new List<RunSummary>();
        try
        {
            for (int i = 0; i < 6; i++)
            {
                bool clipsOn = i % 2 == 1;
                CostText.Text = Loc.F("Run {0} of 6: Clips {1}. Keep playing…", i + 1, Loc.T(clipsOn ? "on" : "off"));
                ClipsService.Paused = !clipsOn;
                await Task.Delay(clipsOn ? 6000 : 3000); // give recording time to start (or stop) before measuring
                var r = await Task.Run(() => PresentMonCapture.Capture(exe, 18));
                if (!r.Ok) throw new InvalidOperationException(r.Error);
                (clipsOn ? on : off).Add(Stats.Summarize(r.FrameTimesMs, r.LatenciesMs));
            }
            double offFps = Stats.Median(off.Select(x => x.AvgFps)), onFps = Stats.Median(on.Select(x => x.AvgFps));
            double offLow = Stats.Median(off.Select(x => x.Low1Fps)), onLow = Stats.Median(on.Select(x => x.Low1Fps));
            double cost = offFps > 0 ? (offFps - onFps) / offFps * 100 : 0;
            CostText.Text = Loc.F("Clips off: {0} FPS (1% low {1}) · Clips on: {2} FPS (1% low {3}).", Math.Round(offFps), Math.Round(offLow), Math.Round(onFps), Math.Round(onLow)) + " " +
                (Math.Abs(cost) < 1.5 ? Loc.T("No difference bigger than normal run-to-run noise.") : cost > 0 ? Loc.F("Clips costs about {0}% FPS here.", cost.ToString("0.#", CultureInfo.CurrentCulture)) : Loc.T("No measurable cost."));
            TweakEngine.AddLog("clips", $"Clips cost test: off {offFps:0} FPS, on {onFps:0} FPS");
        }
        catch (Exception ex) { CostText.Text = Loc.T("The test stopped: ") + Loc.T(ex.Message); }
        finally
        {
            ClipsService.Paused = false;
            _costRunning = false;
            UpdateUsage();
        }
    }

    // ───────── Selecting several clips ─────────

    void Select_Click(object sender, RoutedEventArgs e)
    {
        bool on = SelectToggle.IsChecked == true;
        SelectToggle.Content = Loc.T(on ? "Done" : "Select");
        foreach (var v in _allClips) { v.Selecting = on; if (!on) v.Selected = false; }
        UpdateSelection();
    }

    void UpdateSelection()
    {
        int n = _allClips.Count(v => v.Selected);
        DeleteSelectedBtn.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
        DeleteSelectedBtn.Content = Loc.F("Delete {0}", n);
    }

    async void DeleteSelected_Click(object sender, RoutedEventArgs e)
    {
        StopPreview(fade: false);   // let go of the clip's file
        var picked = _allClips.Where(v => v.Selected).ToList();
        if (picked.Count == 0) return;
        if (!await MainWindow.Instance.Confirm(Loc.F("Delete {0} clips?", picked.Count), Loc.F("{0} will be freed. Favorites are deleted too if selected.", Format.Bytes(picked.Sum(v => v.Clip.Size))), "Delete")) return;
        int failed = 0;
        foreach (var v in picked)
        {
            try
            {
                ClipLibrary.Delete(v.Clip.Path);
                S.Favorites.RemoveAll(f => f.Equals(Path.GetFileName(v.Clip.Path), StringComparison.OrdinalIgnoreCase));
            }
            catch { failed++; }
        }
        TweakEngine.Save();
        TweakEngine.AddLog("clips", $"Deleted {picked.Count - failed} clips");
        SelectToggle.IsChecked = false;
        Select_Click(SelectToggle, e);
        LoadLibrary();
        if (failed > 0) await MainWindow.Instance.Alert("Some clips weren't deleted", Loc.F("{0} are open in another app.", failed));
    }

    /// <summary>The trash button on a clip card: one confirm, then gone (no need to open the clip).</summary>
    async void CardDelete_Click(object sender, RoutedEventArgs e)
    {
        StopPreview(fade: false);   // let go of the clip's file
        e.Handled = true;
        if ((sender as FrameworkElement)?.Tag is not ClipVm vm) return;
        if (!await MainWindow.Instance.Confirm("Delete this clip?", Loc.F("{0} ({1})", vm.Clip.Name, Format.Bytes(vm.Clip.Size)), "Delete")) return;
        try
        {
            ClipLibrary.Delete(vm.Clip.Path);
            S.Favorites.RemoveAll(f => f.Equals(Path.GetFileName(vm.Clip.Path), StringComparison.OrdinalIgnoreCase));
            TweakEngine.Save();
            TweakEngine.AddLog("clips", $"Deleted {Path.GetFileName(vm.Clip.Path)}");
        }
        catch (Exception ex) { await MainWindow.Instance.Alert("Couldn't delete the clip", ex.Message); }
        LoadLibrary();
    }

    // ───────── Rename ─────────

    /// <summary>The title box shows the clip's own name; with none, the game's name is shown greyed as a hint.</summary>
    void ShowTitle()
    {
        if (_open == null) return;
        PlayerTitle.Text = _open.Clip.Heading;
        RenameBox.Text = _open.Clip.CustomName ?? "";
        // With no name of its own, the play or the game shows greyed in the box, with a nudge to name it.
        // With no name of its own, the play or the game shows as the name (click it to give it one).
        TitleHint.Text = (_open.Clip.Title ?? _open.Clip.Game ?? "") is { Length: > 0 } t ? t : Loc.T("Name this clip");
        ShowHint();
    }

    void ShowHint() => TitleHint.Visibility = RenameBox.Text.Length == 0 && !RenameBox.IsKeyboardFocused ? Visibility.Visible : Visibility.Collapsed;
    void RenameBox_TextChanged(object sender, TextChangedEventArgs e) => ShowHint();

    void RenameBox_Focus(object sender, KeyboardFocusChangedEventArgs e)
    {
        ShowHint();
        TitleField.BorderBrush = (Brush)FindResource("AccentBrush");   // a line under the name while you type
    }

    void TitleField_Click(object sender, MouseButtonEventArgs e)
    {
        RenameBox.Focus();
        RenameBox.CaretIndex = RenameBox.Text.Length;
        e.Handled = true;
    }

    /// <summary>The pencil on a card: opens the clip with the title box ready to type in.</summary>
    void CardRename_Click(object sender, RoutedEventArgs e)
    {
        StopPreview(fade: false);   // let go of the clip's file
        e.Handled = true;
        if ((sender as FrameworkElement)?.Tag is not ClipVm) return;
        Clip_Click(sender, null);
        Dispatcher.BeginInvoke(() => { RenameBox.Focus(); RenameBox.SelectAll(); }, System.Windows.Threading.DispatcherPriority.Input);
    }

    /// <summary>
    /// The title a link shows, like Medal's: your name for the clip, else the play ("Ace", "3K"), counted from the
    /// kills in the part being shared, else the game.
    /// </summary>
    string LinkTitle(ClipFile clip, double from, double to)
    {
        if (clip.CustomName is { Length: > 0 } n) return n;
        if (clip.Title is { Length: > 0 } t) return t;
        if (_open?.Clip == clip && Timeline.Moments is { } m)
        {
            if (to <= from) to = double.MaxValue;
            int kills = m.Count(x => x.Kind == "kill" && x.T >= from - 0.05 && x.T <= to + 0.05);
            if (kills >= 5) return "Ace";
            if (kills >= 2) return kills + "K";
        }
        return clip.Game ?? "";
    }

    void Rename_Click(object sender, RoutedEventArgs e) { RenameBox.Focus(); RenameBox.SelectAll(); }

    void RenameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; _ = FinishRename(true); Keyboard.Focus(PlayerLayer); }
        else if (e.Key == Key.Escape) { e.Handled = true; ShowTitle(); Keyboard.Focus(PlayerLayer); }
    }

    void RenameBox_LostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        TitleField.BorderBrush = Brushes.Transparent;
        ShowHint();
        _ = FinishRename(true);
    }

    bool _renaming;

    async Task FinishRename(bool save)
    {
        if (_renaming) return;
        _renaming = true;
        try
        {
            var text = RenameBox.Text.Trim();
            if (!save || _open == null || text == (_open.Clip.CustomName ?? "")) return;
            // The name is kept by Vanta (the file stays where it is, so the player, links and copies keep working).
            // Clearing it goes back to the game's name.
            if (text.Length > 80) text = text[..80];
            if (text.Length == 0) S.Names.Remove(_open.Clip.Name);
            else S.Names[_open.Clip.Name] = text;
            _open.Clip.CustomName = text.Length == 0 ? null : text;
            ShowTitle();
            TweakEngine.Save();
            LoadLibrary();
            await Task.CompletedTask;
        }
        catch (Exception ex) { await MainWindow.Instance.Alert("Couldn't rename the clip", ex.Message); }
        finally { _renaming = false; }
    }

    void Fav_Click(object sender, RoutedEventArgs e)
    {
        if (_open == null) return;
        var name = Path.GetFileName(_open.Clip.Path);
        if (_open.Clip.Favorite) S.Favorites.RemoveAll(f => f.Equals(name, StringComparison.OrdinalIgnoreCase));
        else S.Favorites.Add(name);
        _open.Clip.Favorite = !_open.Clip.Favorite;
        ShowFavorite(_open.Clip.Favorite);
        TweakEngine.Save();
        LoadLibrary();
    }

    void Reveal_Click(object sender, RoutedEventArgs e)
    {
        if (_open == null) return;
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{_open.Clip.Path}\"") { UseShellExecute = true });
    }

    // ───────── Saving: new clips wait in Vanta until you press Save ─────────

    bool _savingClip;

    /// <summary>
    /// Saves a clip into your clips folder, in its game's folder, as a full-quality file that plays at the right shape
    /// everywhere (a stretched clip becomes a real 16:9 picture). Returns the saved path.
    /// </summary>
    async Task<string> SaveClipAsync(ClipFile clip, Action<double> progress)
    {
        if (_open?.Clip.Path == clip.Path) { ClosePlayer(); await Task.Delay(150); } // the player lets go of the file
        var enc = Encoders.Pick(_encoders ?? new(), "h264") ?? BestEncoder();
        var dest = await ClipLibrary.SaveToFolder(clip.Path, S, enc, progress);
        TweakEngine.Save();
        TweakEngine.AddLog("clips", $"Saved {Path.GetFileName(dest)} to {Path.GetDirectoryName(dest)}");
        return dest;
    }

    /// <summary>A card's Save: the clip goes to your clips folder, in its game's folder.</summary>
    async void CardSave_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not ClipVm vm || vm.Clip.Saved || _savingClip) return;
        _savingClip = true;
        vm.SaveLabel = Loc.T("Saving…");
        try
        {
            var dest = await SaveClipAsync(vm.Clip, p => Dispatcher.BeginInvoke(() => vm.SaveLabel = Loc.F("Saving {0}", p.ToString("0%", CultureInfo.CurrentCulture))));
            MainWindow.Instance.Toast(Loc.F("Saved to {0}", Path.GetDirectoryName(dest)), ToastKind.Success);
        }
        catch (Exception ex) { vm.SaveLabel = null; MainWindow.Instance.Toast(ex.Message, ToastKind.Warning); }
        finally { _savingClip = false; }
        LoadLibrary();
    }

    /// <summary>The editor's Save (or, once saved, Show in folder).</summary>
    async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_open == null || _savingClip) return;
        var clip = _open.Clip;
        if (clip.Saved) { Reveal(clip.Path); return; }
        _savingClip = true;
        var steps = new List<ProgressStep> { new("Saving the clip") };
        MainWindow.Instance.ShowSteps("Saving", "", steps, "");
        steps[0].Start();
        try
        {
            var dest = await SaveClipAsync(clip, p => Dispatcher.BeginInvoke(() => { steps[0].Fraction = p; steps[0].Detail = $"{p:0%}"; }));
            steps[0].Finish(Format.Bytes(new FileInfo(dest).Length));
            await MainWindow.Instance.FinishSteps("Clip saved", Loc.F("It's in {0}.", Path.GetDirectoryName(dest)));
            _openWhenLoaded = dest;
        }
        catch (Exception ex)
        {
            steps[0].Skip(Loc.T("Didn't finish"));
            await MainWindow.Instance.FinishSteps("Saving didn't work", ex.Message, ok: false);
        }
        finally { _savingClip = false; }
        LoadLibrary();
    }

    /// <summary>
    /// Copy file: the full-quality clip on your clipboard, ready to paste into Discord or any chat (Ctrl+V). A clip
    /// that isn't saved yet is saved first, so the file plays at the right shape everywhere.
    /// </summary>
    async void CopyFile_Click(object sender, RoutedEventArgs e)
    {
        if (_open == null || _savingClip) return;
        var clip = _open.Clip;
        string path = clip.Path;
        if (!clip.Saved)
        {
            _savingClip = true;
            var steps = new List<ProgressStep> { new("Saving the clip") };
            MainWindow.Instance.ShowSteps("Copying the file", "", steps, "");
            steps[0].Start();
            try
            {
                path = await SaveClipAsync(clip, p => Dispatcher.BeginInvoke(() => { steps[0].Fraction = p; steps[0].Detail = $"{p:0%}"; }));
                steps[0].Finish(Format.Bytes(new FileInfo(path).Length));
                MainWindow.Instance.CloseSteps();
                _openWhenLoaded = path;
            }
            catch (Exception ex)
            {
                steps[0].Skip(Loc.T("Didn't finish"));
                await MainWindow.Instance.FinishSteps("Saving didn't work", ex.Message, ok: false);
                return;
            }
            finally { _savingClip = false; LoadLibrary(); }
        }
        try
        {
            Clipboard.SetFileDropList(new System.Collections.Specialized.StringCollection { path });
            long size = new FileInfo(path).Length;
            MainWindow.Instance.Toast(size <= ClipLibrary.DiscordLimitBytes
                ? Loc.T("File copied. Paste it in Discord or any chat with Ctrl+V.")
                : Loc.F("File copied ({0}). Discord takes files this big with Nitro; without it, use Share link.", Format.Bytes(size)), ToastKind.Success);
        }
        catch (Exception ex) { MainWindow.Instance.Toast(ex.Message, ToastKind.Warning); }
    }

    static void Reveal(string path)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true }); } catch { }
    }

    async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_open == null) return;
        var clip = _open.Clip;
        if (!await MainWindow.Instance.Confirm("Delete this clip?", clip.Name, "Delete")) return;
        ClosePlayer();
        try
        {
            await Task.Delay(150); // let the player let go of the file
            ClipLibrary.Delete(clip.Path);
            S.Favorites.RemoveAll(f => f.Equals(Path.GetFileName(clip.Path), StringComparison.OrdinalIgnoreCase));
            TweakEngine.Save();
        }
        catch (Exception ex) { await MainWindow.Instance.Alert("Couldn't delete the clip", ex.Message); }
        LoadLibrary();
    }

    // ───────── Sidebar (like Medal's library) ─────────

    string _view = "all";

    /// <summary>Library views, then one entry per game, then recording settings. Counts come from the loaded clips.</summary>
    void BuildNav()
    {
        NavItems.Children.Clear();
        void Section(string title, bool first = false) => NavItems.Children.Add(new TextBlock
        {
            Text = Loc.T(title).ToUpper(CultureInfo.CurrentCulture), FontSize = 11, FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("TextFaintBrush"), Margin = new Thickness(12, first ? 2 : 22, 0, 8),
        });
        Section("Library", first: true);
        NavItem("all", "", "All clips", _allClips.Count);
        NavItem("fav", "", "Favorites", _allClips.Count(v => v.Clip.Favorite));
        // New clips wait in Vanta until you press Save; saved ones are in your clips folder, by game.
        if (!S.SaveAutomatically || _allClips.Any(v => !v.Clip.Saved))
        {
            NavItem("unsaved", "\uE823", "Not saved", _allClips.Count(v => !v.Clip.Saved));
            NavItem("saved", "\uE74E", "Saved", _allClips.Count(v => v.Clip.Saved));
        }
        if (_allClips.Any(v => v.Clip.Auto) || S.AutoClip) NavItem("auto", "", "Auto clips", _allClips.Count(v => v.Clip.Auto));
        int matches = Core.Games.MatchStore.All.Count();
        if (matches > 0 || S.MatchRecaps) NavItem("matches", "", "Match recaps", matches);

        var games = _allClips.GroupBy(v => v.Clip.Game).Where(g => g.Key.Length > 0).OrderByDescending(g => g.Count()).ToList();
        if (games.Count > 0)
        {
            Section("Games");
            foreach (var g in games) NavItem("game:" + g.Key, "", g.Key, g.Count(), translate: false, game: g.Key);
        }
        Section("Recording");
        NavItem("settings", "", "Clip settings", -1);
        if (_view.StartsWith("game:", StringComparison.Ordinal) && !games.Any(g => "game:" + g.Key == _view)) _view = "all";
        UpdateStorage();
    }

    void NavItem(string key, string glyph, string title, int count, bool translate = true, string game = null)
    {
        bool on = key == _view;
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var glyphText = new TextBlock
        {
            Text = glyph, FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 14, VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)FindResource(on ? "AccentLineBrush" : "TextDimBrush"),
        };
        g.Children.Add(glyphText);
        // Games show their own icon (found in the background), not a generic controller.
        if (game != null)
        {
            var icon = new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(6), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
            g.Children.Add(icon);
            _ = Task.Run(() => Pulse.Core.Games.GameIcons.For(game)).ContinueWith(task =>
            {
                if (task.Result == null) return;
                icon.Background = new ImageBrush(task.Result) { Stretch = Stretch.UniformToFill };
                icon.Visibility = Visibility.Visible;
                glyphText.Visibility = Visibility.Collapsed;
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }
        var t = new TextBlock
        {
            Text = translate ? Loc.T(title) : title, FontSize = 13.5, FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = (Brush)FindResource(on ? "TextBrush" : "TextDimBrush"), VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(t, 1);
        g.Children.Add(t);
        if (count >= 0)
        {
            // the count in a small pill, accent when selected
            var c = new Border
            {
                CornerRadius = new CornerRadius(8), Padding = new Thickness(7, 1, 7, 2), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                Background = on ? (Brush)FindResource("AccentGradient") : (Brush)FindResource("Surface2Brush"),
                Child = new TextBlock { Text = count.ToString(CultureInfo.CurrentCulture), FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = on ? Brushes.White : (Brush)FindResource("TextFaintBrush") },
            };
            Grid.SetColumn(c, 2);
            g.Children.Add(c);
        }
        // selected: a soft accent fill with a gradient bar on the left edge
        var bar = new Border { Width = 3, CornerRadius = new CornerRadius(2), Margin = new Thickness(-12, 3, 0, 3), HorizontalAlignment = HorizontalAlignment.Left, Background = (Brush)FindResource("AccentGradient"), Visibility = on ? Visibility.Visible : Visibility.Collapsed };
        Grid.SetColumnSpan(bar, 3);
        g.Children.Add(bar);
        var row = new Border
        {
            CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 8, 10, 8), Margin = new Thickness(0, 1, 0, 1), Cursor = Cursors.Hand, Child = g,
            Background = on ? (Brush)FindResource("AccentSoftBrush") : Brushes.Transparent, ToolTip = translate ? null : title,
        };
        if (!on)
        {
            row.MouseEnter += (_, _) => { row.Background = (Brush)FindResource("Surface2Brush"); t.Foreground = (Brush)FindResource("TextBrush"); };
            row.MouseLeave += (_, _) => { row.Background = Brushes.Transparent; t.Foreground = (Brush)FindResource("TextDimBrush"); };
        }
        row.MouseLeftButtonUp += (_, _) => SelectView(key);
        NavItems.Children.Add(row);
    }

    void SelectView(string key)
    {
        _view = key;
        _settingsOpen = key == "settings";
        if (_settingsOpen && _settingsStale) _ = BuildSettings();
        if (key != "matches") _matchFilter = null;
        _visible = PageSize;
        LibraryTitle.Text = key switch
        {
            "fav" => Loc.T("Favorites"),
            "auto" => Loc.T("Auto clips"),
            "matches" => Loc.T("Clips from your matches"),
            _ when key.StartsWith("game:", StringComparison.Ordinal) => key[5..],
            _ => Loc.T("All clips"),
        };
        BuildNav();
        ShowMatches();
        UpdateStatus();
        ApplyLibraryFilter();
        PageHead.Visibility = PageSub.Visibility = _allClips.Count > 0 && !_settingsOpen ? Visibility.Collapsed : Visibility.Visible;
        Scroll.ScrollToTop();
    }

    void UpdateStorage()
    {
        long used = _allClips.Sum(v => v.Clip.Size);
        double limit = Math.Max(1, S.StorageLimitGb) * 1024d * 1024 * 1024;
        FolderPathText.Text = ShortFolder(S.ClipsFolder);
        FolderPathBtn.ToolTip = S.ClipsFolder;
        StorageText.Text = S.StorageLimitGb > 0 ? Loc.F("{0} of {1}", Format.Bytes(used), Format.Bytes((long)limit)) : Format.Bytes(used);
        void Size() => StorageBar.Width = Math.Max(0, ((FrameworkElement)StorageBar.Parent).ActualWidth * Math.Min(1, used / limit));
        if (((FrameworkElement)StorageBar.Parent).ActualWidth > 0) Size();
        else Dispatcher.BeginInvoke(Size, DispatcherPriority.Loaded);
    }

    /// <summary>Fit as many cards as the width allows (each at least 260 wide), all the same size, 16:9 pictures.</summary>
    double _scrollBarW = 12, _fitW = -1;


    /// <summary>Rounds the card's picture to its corners (WPF's ClipToBounds is square).</summary>
    void CardClip_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is FrameworkElement f) f.Clip = new RectangleGeometry(new Rect(e.NewSize), 13, 13);
    }

    // Hover preview: resting on a card plays the clip in its picture, muted and looping. Smooth: it starts only after
    // the mouse rests a moment (sweeping across cards starts nothing), the picture stays until the video is really
    // playing, then the video fades in; a line along the bottom glides with it. One preview at a time, one player
    // moved from card to card.
    MediaElement _preview;
    Border _previewCard;
    DispatcherTimer _previewDelay;
    const double PreviewFade = 0.22;

    void Card_Enter(object sender, MouseEventArgs e)
    {
        if (sender is not Border card || card.Tag is not ClipVm vm || vm.Clip == null || vm.Selecting) return;
        _previewDelay ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(280) };
        _previewDelay.Stop();
        _previewDelay.Tick -= PreviewDelay_Tick;
        _previewDelay.Tick += PreviewDelay_Tick;
        _previewDelay.Tag = card;
        _previewDelay.Start();
    }

    void PreviewDelay_Tick(object sender, EventArgs e)
    {
        _previewDelay.Stop();
        if (_previewDelay.Tag is not Border card || !card.IsMouseOver || card.Tag is not ClipVm vm) return;
        StartPreview(card, vm);
    }

    void StartPreview(Border card, ClipVm vm)
    {
        StopPreview(fade: false);
        if (FindNamed<Border>(card, "PreviewHost") is not { } host || !File.Exists(vm.Clip.Path)) return;
        _preview ??= CreatePreview();
        _preview.Opacity = 0;
        host.Child = _preview;
        _previewCard = card;
        try
        {
            _preview.Source = new Uri(vm.Clip.Path);
            _preview.Position = TimeSpan.Zero;
            _preview.Play();
        }
        catch { StopPreview(fade: false); }
    }

    MediaElement CreatePreview()
    {
        var m = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Manual, IsMuted = true, Volume = 0, Stretch = Stretch.UniformToFill, ScrubbingEnabled = false };
        RenderOptions.SetBitmapScalingMode(m, BitmapScalingMode.HighQuality);
        m.MediaOpened += (_, _) =>
        {
            if (_previewCard == null) return;
            // the first frames are on screen: fade the video in over the picture, and start the play line
            m.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromSeconds(PreviewFade)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            StartPlayBar(m.NaturalDuration.HasTimeSpan ? m.NaturalDuration.TimeSpan : TimeSpan.Zero);
        };
        m.MediaEnded += (_, _) =>
        {
            if (_previewCard == null) return;
            m.Position = TimeSpan.Zero; m.Play();
            StartPlayBar(m.NaturalDuration.HasTimeSpan ? m.NaturalDuration.TimeSpan : TimeSpan.Zero);
        };
        m.MediaFailed += (_, _) => StopPreview(fade: false);
        return m;
    }

    void StartPlayBar(TimeSpan length)
    {
        if (_previewCard == null || FindNamed<Border>(_previewCard, "PlayBar") is not { } bar || length <= TimeSpan.Zero) return;
        // its own transform: the one from the card's template is frozen and can't be animated
        var st = new ScaleTransform(0, 1);
        bar.RenderTransform = st;
        st.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0, 1, length));
    }

    void StopPreview(bool fade = true)
    {
        _previewDelay?.Stop();
        var card = _previewCard;
        _previewCard = null;
        if (card != null && FindNamed<Border>(card, "PlayBar")?.RenderTransform is ScaleTransform { IsFrozen: false } st)
        {
            double now = st.ScaleX;
            st.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(now, 0, TimeSpan.FromSeconds(0.2)));
        }
        var m = _preview;
        if (m == null) return;
        void Detach()
        {
            if (_previewCard != null) return;   // another card took it meanwhile
            try { m.Stop(); m.Source = null; } catch { }
            if (m.Parent is Border host) host.Child = null;
        }
        if (fade && m.Opacity > 0.01)
        {
            var anim = new DoubleAnimation(0, TimeSpan.FromSeconds(PreviewFade));
            anim.Completed += (_, _) => Detach();
            m.BeginAnimation(OpacityProperty, anim);
        }
        else { m.BeginAnimation(OpacityProperty, null); m.Opacity = 0; Detach(); }
    }

    void Card_Leave(object sender, MouseEventArgs e)
    {
        if (sender is Border card && (card == _previewCard || _previewDelay?.Tag == card)) StopPreview();
    }

    static T FindNamed<T>(DependencyObject root, string name) where T : FrameworkElement
    {
        int n = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is T t && t.Name == name) return t;
            if (FindNamed<T>(c, name) is { } found) return found;
        }
        return null;
    }

    void FitCards(double width)
    {
        if (width <= 0) return;
        // Sized as if the scrollbar were always there. Before, the cards made the scrollbar appear, which made the page
        // narrower, which made fewer columns, which made the scrollbar go away, which made more columns... many
        // times a second: the page flickered between layouts, lagged and swallowed clicks.
        bool bar = Scroll.ComputedVerticalScrollBarVisibility == Visibility.Visible;
        if (bar && Scroll.Template?.FindName("PART_VerticalScrollBar", Scroll) is FrameworkElement sb && sb.ActualWidth > 0) _scrollBarW = sb.ActualWidth;
        if (!bar) width -= _scrollBarW;
        if (Math.Abs(width - _fitW) < 1) return; // nothing changed: don't touch the layout
        _fitW = width;
        // width already includes one trailing gap (the grid sticks out 14 px so every card can keep its right margin)
        const double gap = 16, min = 250; // as many a row as fit (one huge card a row looked empty)
        int cols = Math.Max(1, (int)(width / (min + gap)));
        double w = Math.Floor(width / cols - gap) - 0.5;
        Resources["ClipCardW"] = w;
        Resources["ClipThumbH"] = Math.Round(w * 9 / 16);
    }

    void CardReveal_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if ((sender as FrameworkElement)?.Tag is not ClipVm vm) return;
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{vm.Clip.Path}\"") { UseShellExecute = true }); } catch { }
    }

    void CardFav_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if ((sender as FrameworkElement)?.Tag is not ClipVm vm) return;
        var name = Path.GetFileName(vm.Clip.Path);
        if (vm.Clip.Favorite) S.Favorites.RemoveAll(f => f.Equals(name, StringComparison.OrdinalIgnoreCase));
        else S.Favorites.Add(name);
        vm.Clip.Favorite = !vm.Clip.Favorite;
        TweakEngine.Save();
        LoadLibrary();
    }
}
