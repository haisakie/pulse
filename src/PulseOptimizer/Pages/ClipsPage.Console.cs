using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Pulse.Core;
using Pulse.Core.Clips;
using Pulse.Core.Phone;
using Pulse.Ui;

namespace Pulse.Pages;

/// <summary>
/// Two cards on the Clips page, under the settings: Console (record a PS5, Xbox or Switch through a capture card) and
/// Phone (your clips and a Save button on your phone, over your own Wi-Fi).
/// </summary>
public partial class ClipsPage
{
    Border _consoleCard, _phoneCard;
    StackPanel _consoleBody, _phoneBody;
    CheckBox _consoleSwitch, _phoneSwitch, _awakeSwitch;
    WrapPanel _cardChips, _consoleChips, _modeChips, _soundChips;
    TextBlock _cardHint, _previewText, _phoneText, _phoneUrl;
    Image _ccPreview, _qr;
    Border _previewBox, _qrBox;
    DispatcherTimer _previewTimer;
    List<string> _ccCards = new(), _sounds = new();
    List<CaptureMode> _modes = new();
    bool _looking, _consoleLoading;

    static readonly string PreviewFile = Path.Combine(Path.GetTempPath(), "Vanta", "console-preview.jpg");

    // ───────── Shared bits ─────────

    Grid ExtraRow(string label, UIElement content, UIElement right = null)
    {
        var g = new Grid { Style = (Style)FindResource("Row") };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(new TextBlock { Style = (Style)FindResource("RowLabel"), Text = Loc.T(label) });
        Grid.SetColumn(content, 1);
        g.Children.Add(content);
        if (right != null) { Grid.SetColumn(right, 2); g.Children.Add(right); }
        return g;
    }

    TextBlock Dim(string text, double top = 6) => new()
    {
        Text = text, FontSize = 12, Foreground = (Brush)FindResource("TextDimBrush"), TextWrapping = TextWrapping.Wrap,
        MaxWidth = 600, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, top, 0, 0),
    };

    Grid CardHead(string title, string sub, CheckBox sw)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel();
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        line.Children.Add(new TextBlock { Style = (Style)FindResource("H2"), Text = Loc.T(title) });
        line.Children.Add(new Border
        {
            Style = (Style)FindResource("Pill"), Background = (Brush)FindResource("AccentSoftBrush"), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Style = (Style)FindResource("PillText"), Text = Loc.T("New"), Foreground = (Brush)FindResource("TextBrush") },
        });
        left.Children.Add(line);
        left.Children.Add(Dim(Loc.T(sub), 6));
        g.Children.Add(left);
        sw.Style = (Style)FindResource("Switch");
        sw.VerticalAlignment = VerticalAlignment.Top;
        sw.Margin = new Thickness(16, 4, 0, 0);
        Grid.SetColumn(sw, 1);
        g.Children.Add(sw);
        return g;
    }

    void FillChips(WrapPanel panel, string group, IEnumerable<(string Label, string Value)> items, string current, Action<string> picked)
    {
        panel.Children.Clear();
        foreach (var (label, value) in items)
        {
            var rb = new RadioButton { Style = (Style)FindResource("Chip"), Content = label, GroupName = "clips-x-" + group, Tag = value, Margin = new Thickness(0, 3, 6, 3), IsChecked = value == current };
            rb.Checked += (s, _) => { if (!_consoleLoading) picked((string)((FrameworkElement)s).Tag); };
            panel.Children.Add(rb);
        }
    }

    /// <summary>Puts the two cards under the settings card (once), and keeps them shown with it.</summary>
    void EnsureExtraCards()
    {
        if (_consoleCard != null) return;
        if (SettingsCard.Parent is not Panel host) return;
        int at = host.Children.IndexOf(SettingsCard) + 1;
        _consoleCard = BuildConsoleCard();
        _phoneCard = BuildPhoneCard();
        host.Children.Insert(at, _consoleCard);
        host.Children.Insert(at + 1, _phoneCard);
        PhoneService.Changed += () => Dispatcher.BeginInvoke(ShowPhone);
        ClipsService.Changed += () => Dispatcher.BeginInvoke(ShowConsoleStatus);
        Unloaded += (_, _) => _previewTimer?.Stop();
    }

    /// <summary>Called from UpdateStatus: the cards show with the settings.</summary>
    void UpdateExtraCards()
    {
        if (SettingsCard.Visibility == Visibility.Visible) EnsureExtraCards();
        if (_consoleCard == null) return;
        _consoleCard.Visibility = _phoneCard.Visibility = SettingsCard.Visibility;
        if (_consoleCard.Visibility == Visibility.Visible) { ShowConsole(); ShowPhone(); }
        else _previewTimer?.Stop();
    }

    /// <summary>"console" or "phone" from the side menu: the settings, scrolled to that card.</summary>
    void ScrollToExtra(string key)
    {
        EnsureExtraCards();
        var target = key == "phone" ? _phoneCard : key == "console" ? _consoleCard : null;
        if (target == null) return;
        Dispatcher.BeginInvoke(() => target.BringIntoView(new Rect(0, -16, target.ActualWidth, target.ActualHeight)), DispatcherPriority.Loaded);
    }

    // ───────── Console ─────────

    Border BuildConsoleCard()
    {
        var body = new StackPanel();
        _consoleSwitch = new CheckBox();
        _consoleSwitch.Click += (_, _) =>
        {
            S.Source = _consoleSwitch.IsChecked == true ? "console" : "pc";
            Changed(restart: true);
            ShowConsole();
            if (S.RecordsConsole() && _ccCards.Count == 0) _ = LookForCards();
        };
        body.Children.Add(CardHead("Console", "Clip your PS5, Xbox or Switch through a capture card: the same instant replay, library, editor and links as your PC games.", _consoleSwitch));

        _consoleBody = new StackPanel();
        // How to plug it in (always shown: it's the part people get wrong).
        var steps = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, 0, 14) };
        foreach (var (n, t, d) in new[]
        {
            ("1", "Console into the card", "The console's HDMI goes into the card's HDMI IN."),
            ("2", "Card out to your TV", "The card's HDMI OUT goes to your TV or monitor, so you play with no delay."),
            ("3", "Card into this PC", "The card's USB goes into this PC. Vanta keeps the replay."),
        })
        {
            var sp = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
            var num = new Border
            {
                Width = 26, Height = 26, CornerRadius = new CornerRadius(13), HorizontalAlignment = HorizontalAlignment.Left,
                Background = (Brush)FindResource("AccentGradient"),
                Child = new TextBlock { Text = n, Foreground = Brushes.White, FontWeight = FontWeights.Bold, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            sp.Children.Add(num);
            sp.Children.Add(new TextBlock { Text = Loc.T(t), FontWeight = FontWeights.SemiBold, FontSize = 13.5, Margin = new Thickness(0, 8, 0, 0), Foreground = (Brush)FindResource("TextBrush"), TextWrapping = TextWrapping.Wrap });
            sp.Children.Add(Dim(Loc.T(d), 3));
            steps.Children.Add(sp);
        }
        _consoleBody.Children.Add(steps);

        _cardChips = new WrapPanel();
        var look = new Button { Style = (Style)FindResource("LinkButton"), Content = Loc.T("Look again"), VerticalAlignment = VerticalAlignment.Center };
        look.Click += (_, _) => _ = LookForCards();
        var cardCol = new StackPanel();
        cardCol.Children.Add(_cardChips);
        _cardHint = Dim("", 4);
        cardCol.Children.Add(_cardHint);
        _consoleBody.Children.Add(ExtraRow("Capture card", cardCol, look));

        _consoleChips = new WrapPanel();
        _consoleBody.Children.Add(ExtraRow("Console", _consoleChips));
        _modeChips = new WrapPanel();
        var modeCol = new StackPanel();
        modeCol.Children.Add(_modeChips);
        modeCol.Children.Add(Dim(Loc.T("Automatic picks 1080p at the highest frame rate the card sends. Clips are made at that size and frame rate."), 4));
        _consoleBody.Children.Add(ExtraRow("Quality", modeCol));
        _soundChips = new WrapPanel();
        _consoleBody.Children.Add(ExtraRow("Console sound", _soundChips));
        _awakeSwitch = new CheckBox { Style = (Style)FindResource("Switch") };
        _awakeSwitch.Click += (_, _) => { S.ConsoleKeepAwake = _awakeSwitch.IsChecked == true; Changed(restart: false); };
        _consoleBody.Children.Add(ExtraRow("Keep this PC awake", Dim(Loc.T("While it records your console, so the replay doesn't stop when the PC would sleep. The screen can still turn off."), 0), _awakeSwitch));

        // A live look at what the card sends.
        _ccPreview = new Image { Stretch = Stretch.UniformToFill };
        RenderOptions.SetBitmapScalingMode(_ccPreview, BitmapScalingMode.HighQuality);
        _previewBox = new Border
        {
            Width = 384, Height = 216, CornerRadius = new CornerRadius(14), ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Left,
            Background = new SolidColorBrush(Color.FromRgb(0x0B, 0x0C, 0x1C)), BorderBrush = (Brush)FindResource("EdgeBrush"), BorderThickness = new Thickness(1),
            Child = _ccPreview, Margin = new Thickness(0, 6, 0, 0),
        };
        _previewBox.SizeChanged += (_, e) => _previewBox.Clip = new RectangleGeometry(new Rect(e.NewSize), 14, 14);
        var prevCol = new StackPanel();
        prevCol.Children.Add(_previewBox);
        _previewText = Dim("", 8);
        prevCol.Children.Add(_previewText);
        _consoleBody.Children.Add(ExtraRow("Live picture", prevCol));

        _consoleBody.Children.Add(ExtraRow("Saving clips", Dim(Loc.T(
            "Press the clip hotkey on this PC, say your voice clip phrase with Voice clipping on, or tap Save clip on your phone (see Phone, below). " +
            "Clips are filed under your console's name, next to your PC games."), 0)));
        _consoleBody.Children.Add(ExtraRow("Black picture?", Dim(Loc.T(
            "A PlayStation 5 blocks capture cards while HDCP is on: on the PS5, turn off Settings > System > HDMI > Enable HDCP. Games aren't affected; only video apps need it."), 0)));
        body.Children.Add(_consoleBody);

        _previewTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _previewTimer.Tick += async (_, _) => await RefreshPreview();
        return new Border { Style = (Style)FindResource("Card"), Margin = new Thickness(0, 16, 0, 0), Padding = new Thickness(24, 20, 24, 20), Child = body, Visibility = Visibility.Collapsed };
    }

    void ShowConsole()
    {
        if (_consoleCard == null) return;
        _consoleLoading = true;
        bool on = S.RecordsConsole();
        _consoleSwitch.IsChecked = on;
        _awakeSwitch.IsChecked = S.ConsoleKeepAwake;
        foreach (UIElement child in _consoleBody.Children)
            if (child != _consoleBody.Children[0]) child.Visibility = on ? Visibility.Visible : Visibility.Collapsed;   // the plug-in steps always show
        FillChips(_consoleChips, "console", CaptureCards.Consoles.Select(c => (Loc.T(c), c)), S.ConsoleName, v => { S.ConsoleName = v; Changed(restart: true); ShowConsole(); });
        ShowCards();
        ShowModes();
        ShowSounds();
        _consoleLoading = false;
        if (on && _ccCards.Count == 0 && !_looking) _ = LookForCards();
        ShowConsoleStatus();
    }

    void ShowCards()
    {
        var names = _ccCards.OrderBy(CaptureCards.LooksLikeWebcam).ToList();
        if (!string.IsNullOrEmpty(S.CaptureDevice) && !names.Contains(S.CaptureDevice)) names.Insert(0, S.CaptureDevice);   // picked before, unplugged now
        FillChips(_cardChips, "card", names.Select(n => (n, n)), S.CaptureDevice, async v =>
        {
            S.CaptureDevice = v; S.CaptureMode = "auto"; S.CaptureAudio = "";
            _modes.Clear();
            Changed(restart: true);
            await LoadModes();
            ShowConsole();
        });
        _cardHint.Text = _looking ? Loc.T("Looking for capture cards…")
            : !Ffmpeg.Installed ? Loc.T("Turn Clips on first: Vanta looks for capture cards with its recorder.")
            : _ccCards.Count == 0 ? Loc.T("No capture card found. Plug it in (USB 3, the blue port, for 1080p 60), then press Look again. Cards that need their own app to be open aren't seen until it's closed.")
            : string.IsNullOrEmpty(S.CaptureDevice) ? Loc.T("Pick your capture card.")
            : !_ccCards.Contains(S.CaptureDevice) ? Loc.T("This card isn't plugged in right now.") : "";
        _cardHint.Visibility = _cardHint.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void ShowModes()
    {
        var choices = CaptureCards.Choices(_modes);
        var items = new List<(string, string)> { (Loc.T("Automatic"), "auto") };
        items.AddRange(choices.Take(8).Select(m => (m.Label + (m.Compressed ? " · " + Loc.T("compressed") : ""), m.Key)));
        FillChips(_modeChips, "mode", items, S.CaptureMode ?? "auto", v => { S.CaptureMode = v; Changed(restart: true); });
    }

    void ShowSounds()
    {
        var auto = CaptureCards.MatchAudio(S.CaptureDevice, _sounds);
        var items = new List<(string, string)> { (auto != null ? Loc.F("From the card ({0})", auto) : Loc.T("From the card"), "") };
        items.AddRange(_sounds.Where(a => a != auto).Take(6).Select(a => (a, a)));
        items.Add((Loc.T("No console sound"), "none"));
        FillChips(_soundChips, "sound", items, S.CaptureAudio ?? "", v => { S.CaptureAudio = v; Changed(restart: true); });
    }

    async Task LookForCards()
    {
        if (_looking || !Ffmpeg.Installed) { ShowCards(); return; }
        _looking = true;
        ShowCards();
        try
        {
            var (video, audio) = await CaptureCards.Devices();
            _ccCards = video;
            _sounds = audio;
            // One card and nothing picked yet: pick it.
            var real = video.Where(v => !CaptureCards.LooksLikeWebcam(v)).ToList();
            if (string.IsNullOrEmpty(S.CaptureDevice) && real.Count == 1) { S.CaptureDevice = real[0]; TweakEngine.Save(); ClipsService.Restart(); }
            await LoadModes();
        }
        catch (Exception ex) { TweakEngine.AddLog("clips", "Couldn't list capture cards: " + ex.Message); }
        finally { _looking = false; }
        ShowConsole();
    }

    async Task LoadModes()
    {
        if (string.IsNullOrEmpty(S.CaptureDevice) || !Ffmpeg.Installed) return;
        // The card can't be asked while it's recording (it's busy); the modes found before are kept.
        if (ClipsService.Card != null && ClipsService.Card.Video == S.CaptureDevice && _modes.Count > 0) return;
        try { var m = await CaptureCards.Modes(S.CaptureDevice); if (m.Count > 0) _modes = m; }
        catch { }
    }

    void ShowConsoleStatus()
    {
        if (_consoleCard == null || _previewText == null) return;
        bool on = S.RecordsConsole();
        bool live = on && ClipsService.State == ClipsState.Recording && ClipsService.Card != null;
        _previewText.Text = !on ? ""
            : live ? Loc.F("Recording {0} · {1}", ClipsService.Game ?? Loc.T("your console"), ClipsService.Card.Mode?.Label ?? Loc.T("the card's own size"))
            : ClipsService.State == ClipsState.Problem ? Loc.T(ClipsService.Problem)
            : !S.Enabled ? Loc.T("Turn Clips on to record your console.")
            : Loc.T("Starting…");
        _previewText.Foreground = (Brush)FindResource(ClipsService.State == ClipsState.Problem && on ? "WarnBrush" : "TextDimBrush");
        if (live && _consoleCard.Visibility == Visibility.Visible) { if (!_previewTimer.IsEnabled) { _previewTimer.Start(); _ = RefreshPreview(); } }
        else { _previewTimer.Stop(); if (!live) _ccPreview.Source = null; }
    }

    bool _previewBusy;
    async Task RefreshPreview()
    {
        if (_previewBusy || MainWindow.Instance?.Quiet == true) return;
        _previewBusy = true;
        try
        {
            var f = await ClipsService.PreviewFrame(PreviewFile);
            if (f == null) return;
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            bmp.UriSource = new Uri(f);
            bmp.EndInit();
            bmp.Freeze();
            _ccPreview.Source = bmp;
        }
        catch { }
        finally { _previewBusy = false; }
    }

    // ───────── Phone ─────────

    Border BuildPhoneCard()
    {
        var body = new StackPanel();
        _phoneSwitch = new CheckBox();
        _phoneSwitch.Click += (_, _) =>
        {
            S.PhoneEnabled = _phoneSwitch.IsChecked == true;
            TweakEngine.Save();
            PhoneService.Sync();
        };
        body.Children.Add(CardHead("Phone", "Your clips on your phone, and a big Save clip button for the replay. It works over your own Wi-Fi: nothing goes through the internet, and only phones you pair can see your clips.", _phoneSwitch));

        _phoneBody = new StackPanel();
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        _qr = new Image { Width = 184, Height = 184, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(_qr, BitmapScalingMode.NearestNeighbor);
        _qrBox = new Border { Background = Brushes.White, CornerRadius = new CornerRadius(16), Padding = new Thickness(10), Child = _qr, VerticalAlignment = VerticalAlignment.Top };
        row.Children.Add(_qrBox);
        var right = new StackPanel { Margin = new Thickness(22, 2, 0, 0) };
        right.Children.Add(new TextBlock { Text = Loc.T("Scan with your phone's camera"), FontWeight = FontWeights.SemiBold, FontSize = 15, Foreground = (Brush)FindResource("TextBrush") });
        _phoneText = Dim("", 6);
        right.Children.Add(_phoneText);
        _phoneUrl = new TextBlock { Style = (Style)FindResource("Mono"), Margin = new Thickness(0, 10, 0, 0), TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        right.Children.Add(_phoneUrl);
        var links = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        var newKey = new Button { Style = (Style)FindResource("LinkButton"), Content = Loc.T("New pairing code") };
        newKey.Click += (_, _) => PhoneService.NewKey();
        newKey.ToolTip = Loc.T("Phones paired before stop working until they scan the new code.");
        links.Children.Add(newKey);
        right.Children.Add(links);
        right.Children.Add(Dim(Loc.T("Tip: on the phone, use Add to Home Screen and Vanta opens like an app. Your phone and this PC need to be on the same Wi-Fi."), 14));
        right.Children.Add(Dim(Loc.T("If Windows asks whether Vanta may use the network, allow it on private networks."), 6));
        Grid.SetColumn(right, 1);
        row.Children.Add(right);
        _phoneBody.Children.Add(row);
        body.Children.Add(_phoneBody);
        return new Border { Style = (Style)FindResource("Card"), Margin = new Thickness(0, 16, 0, 0), Padding = new Thickness(24, 20, 24, 20), Child = body, Visibility = Visibility.Collapsed };
    }

    string _qrFor;

    void ShowPhone()
    {
        if (_phoneCard == null) return;
        _phoneSwitch.IsChecked = S.PhoneEnabled;
        _phoneBody.Visibility = S.PhoneEnabled ? Visibility.Visible : Visibility.Collapsed;
        if (!S.PhoneEnabled) return;
        var url = PhoneService.PairUrl;
        if (url != null && url != _qrFor) { _qr.Source = QrImage(url); _qrFor = url; }
        _qrBox.Opacity = url != null ? 1 : 0.25;
        if (url == null) _qr.Source = null;
        _phoneText.Text = PhoneService.Problem is { } p ? Loc.T(p)
            : PhoneService.Running ? Loc.F("Running on {0}, port {1}. Opening it on your phone shows your clips; tap Save clip to save the replay.", PhoneService.Address, PhoneService.Port)
            : Loc.T("Starting…");
        _phoneText.Foreground = (Brush)FindResource(PhoneService.Problem != null ? "WarnBrush" : "TextDimBrush");
        _phoneUrl.Text = url != null ? url[..url.IndexOf('#')] : "";
    }

    /// <summary>The pairing code as a picture: one pixel per module with the quiet zone, scaled up sharp.</summary>
    static BitmapSource QrImage(string text)
    {
        var m = QrCode.Encode(text);
        int n = m.GetLength(0), q = 4, size = n + q * 2;
        var px = new byte[size * size];
        for (int i = 0; i < px.Length; i++) px[i] = 255;
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
                if (m[y, x]) px[(y + q) * size + x + q] = 0;
        var bmp = BitmapSource.Create(size, size, 96, 96, PixelFormats.Gray8, null, px, size);
        bmp.Freeze();
        return bmp;
    }
}
