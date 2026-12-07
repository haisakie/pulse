using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Pulse.Core;
using Pulse.Core.Games;
using Pulse.Core.Measurement;
using Pulse.Ui;

namespace Pulse.Pages;

public partial class GamesPage : UserControl, IPage
{
    List<GameItem> _games = new();
    List<PlanStep> _steps = new();
    GameItem _current;
    HardwareFacts _hw;
    MonitorInfo _monitor;
    bool _loaded, _checking;

    static GameSessionSettings Session => TweakEngine.State.GameSession ??= new GameSessionSettings();

    public GamesPage()
    {
        InitializeComponent();
        // Keeps the classic look (Themes/ClassicTheme.xaml), including its font.
        FontFamily = (System.Windows.Media.FontFamily)FindResource("UiFont");
        ShowSession();
        // Esc, Backspace or the mouse's back button leave a game.
        PreviewKeyDown += (_, e) =>
        {
            if (DetailView.Visibility == Visibility.Visible && Picker.Visibility != Visibility.Visible
                && (e.Key == System.Windows.Input.Key.Escape || (e.Key == System.Windows.Input.Key.Back && e.OriginalSource is not TextBox)))
            { Back_Click(null, null); e.Handled = true; }
            else if (Picker.Visibility == Visibility.Visible && e.Key == System.Windows.Input.Key.Escape)
            { Picker.Visibility = Visibility.Collapsed; e.Handled = true; }
        };
        PreviewMouseDown += (_, e) =>
        {
            if (e.ChangedButton == System.Windows.Input.MouseButton.XButton1 && DetailView.Visibility == Visibility.Visible)
            { Back_Click(null, null); e.Handled = true; }
        };
        Loaded += (_, _) => Focus();
        Focusable = true;
    }

    public async void OnShown(object parameter)
    {
        if (!_loaded)
        {
            LoadingPanel.Visibility = Visibility.Visible;
            var gamesTask = LatencyPlan.GamesAsync();
            (_hw, _monitor) = await Task.Run(() =>
            {
                var hw = HardwareFacts.Get();
                var mons = PcDiagnostics.LastMonitors.Count > 0 ? PcDiagnostics.LastMonitors : Displays.Enumerate();
                return (hw, mons.FirstOrDefault(m => m.IsPrimary) ?? mons.FirstOrDefault());
            });
            _games = await gamesTask;
            foreach (var g in _games) UpdateProgress(g);
            ShowGrids();
            LoadingPanel.Visibility = Visibility.Collapsed;
            BuildChips();
            _loaded = true;
        }
        else RefreshRunning();

        // Opening Games from the sidebar (no game asked for) always shows the library, never a game left open.
        if (parameter == null && DetailView.Visibility == Visibility.Visible) Back_Click(null, null);

        if (parameter is string id && _games.FirstOrDefault(g => g.Game.Id == id) is GameItem pick) Open(pick);
    }

    void RefreshRunning()
    {
        var running = LatencyPlan.RunningExes();
        foreach (var g in _games) g.Running = g.Game.Exes.Any(running.Contains);
    }

    void UpdateProgress(GameItem g)
    {
        var steps = LatencyPlan.Build(g.Game, _hw, _monitor);
        g.Total = steps.Count;
        g.Done = steps.Count(s => s.Done);
    }

    // ───────── Library ─────────

    void Tile_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not GameItem g) return;
        if (g.Game.IsAddTile) OpenPicker();
        else Open(g);
    }

    // ───────── Add a game ─────────

    public record Candidate(string Name, string Exe, string Where, System.Windows.Media.ImageSource Icon);
    List<Candidate> _candidates = new();

    static readonly System.Text.RegularExpressions.Regex NotTheGame = new(
        @"unins|setup|install|redist|vc_?redist|dxsetup|crash|report|helper|update|patch|prereq|easyanticheat|eac_|battleye|be_service|cef|webhelper|launcher|bootstrap|dotnet|directx|ue4prereq|uploader|benchmark|server",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>The game's main .exe in its folder: the biggest one that isn't an installer, launcher or crash reporter.</summary>
    static string MainExe(string folder)
    {
        try
        {
            var opts = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            return Directory.EnumerateFiles(folder, "*.exe", opts)
                .Where(f => !NotTheGame.IsMatch(Path.GetFileNameWithoutExtension(f)))
                .OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault();
        }
        catch { return null; }
    }

    async void OpenPicker()
    {
        Picker.Visibility = Visibility.Visible;
        Anim.Play((FrameworkElement)Picker.Children[0]);
        PickerSearch.Text = "";
        PickerList.ItemsSource = null;
        PickerEmpty.Visibility = Visibility.Collapsed;
        PickerLoading.Visibility = Visibility.Visible;
        var have = _games.Where(g => g.Installed).Select(g => g.Game).ToList();
        _candidates = await Task.Run(() => PcDiagnostics.LauncherGames()
            .Where(lg => !have.Any(k => k.IsNamed(lg.Name) || k.Name.Equals(lg.Name, StringComparison.OrdinalIgnoreCase)))
            .Where(lg => !lg.Name.Contains("Redistributable", StringComparison.OrdinalIgnoreCase) && !lg.Name.Contains("Steamworks", StringComparison.OrdinalIgnoreCase))
            .Select(lg => (lg, exe: MainExe(lg.Path)))
            .Where(x => x.exe != null)
            .Select(x => new Candidate(x.lg.Name, x.exe, (x.lg.Path.Contains("steamapps", StringComparison.OrdinalIgnoreCase) ? "Steam · " : "Epic Games · ") + x.lg.Path, Native.LargeIcon(x.exe, 64)))
            .OrderBy(c => c.Name).ToList());
        PickerLoading.Visibility = Visibility.Collapsed;
        ShowCandidates();
    }

    void ShowCandidates()
    {
        var q = PickerSearch.Text.Trim();
        var list = q.Length == 0 ? _candidates : _candidates.Where(c => c.Name.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        PickerList.ItemsSource = list;
        PickerEmpty.Visibility = list.Count == 0 && PickerLoading.Visibility != Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
    }

    void PickerSearch_Changed(object sender, TextChangedEventArgs e) => ShowCandidates();
    void PickerClose_Click(object sender, RoutedEventArgs e) => Picker.Visibility = Visibility.Collapsed;

    void PickerRow_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is Candidate c) AddGame(c.Name, c.Exe);
    }

    void PickerBrowse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Pick the game's .exe", Filter = "Games (*.exe)|*.exe", CheckFileExists = true };
        if (dlg.ShowDialog() != true) return;
        var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(dlg.FileName);
        var name = !string.IsNullOrWhiteSpace(info.ProductName) ? info.ProductName.Trim() : Path.GetFileNameWithoutExtension(dlg.FileName);
        AddGame(name, dlg.FileName);
    }

    async void AddGame(string name, string exe)
    {
        var st = TweakEngine.State;
        if (st.CustomGames.Any(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase) || string.Equals(c.Exe, exe, StringComparison.OrdinalIgnoreCase)))
        {
            MainWindow.Instance.Toast($"{name} is already in your games.", ToastKind.Info);
            return;
        }
        st.CustomGames.Add(new CustomGame { Name = name, Exe = exe });
        TweakEngine.AddLog("games", $"Added {name} to your games");
        Picker.Visibility = Visibility.Collapsed;
        await ReloadGames();
        MainWindow.Instance.Toast($"Added {name}.");
        if (_games.FirstOrDefault(g => g.Game.IsCustom && g.Name == name) is GameItem added) Open(added);
    }

    async void RemoveGame_Click(object sender, RoutedEventArgs e)
    {
        var g = _current;
        if (g?.Custom == null) return;
        if (!await MainWindow.Instance.Confirm($"Remove {g.Name} from your games?", "Only Vanta's list changes. The game itself stays installed.", "Remove")) return;
        TweakEngine.State.CustomGames.RemoveAll(c => c.Name == g.Custom.Name && c.Exe == g.Custom.Exe);
        TweakEngine.State.GameChecklist.Remove(g.Game.Id);
        TweakEngine.Save();
        await ReloadGames();
        Back_Click(null, null);
    }

    async Task ReloadGames()
    {
        _games = await LatencyPlan.GamesAsync(refresh: true);
        foreach (var g in _games) UpdateProgress(g);
        ShowGrids();
    }

    /// <summary>Your games (installed, added, running) first; the rest of the supported games below, folded away.</summary>
    void ShowGrids()
    {
        GameGrid.ItemsSource = _games.Where(g => g.Installed || g.Running || g.Game.IsAddTile || g.Game.IsCustom).ToList();
        var rest = _games.Where(g => !(g.Installed || g.Running || g.Game.IsAddTile || g.Game.IsCustom)).OrderBy(g => g.Name).ToList();
        OtherGrid.ItemsSource = rest;
        OtherCount.Text = $"{rest.Count} supported games that aren't on this PC. Each has a checklist and the settings pros use.";
        OtherHeader.Visibility = rest.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void OtherToggle_Click(object sender, RoutedEventArgs e)
    {
        bool show = OtherToggle.IsChecked == true;
        OtherGrid.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        OtherToggle.Content = show ? "Hide" : "Show";
    }

    void Back_Click(object sender, RoutedEventArgs e)
    {
        DetailView.Visibility = Visibility.Collapsed;
        LibraryView.Visibility = Visibility.Visible;
        Anim.Play(LibraryView);
    }

    void BuildChips()
    {
        GenreChips.Children.Clear();
        var labels = new List<(string key, string text)> { ("foryou", "For you"), ("free", "Free to play") };
        labels.AddRange(Suggestions.Genres.Select(g => (g, char.ToUpperInvariant(g[0]) + g[1..])));
        foreach (var (key, text) in labels)
        {
            var chip = new RadioButton { Style = (Style)FindResource("Chip"), Content = text, Tag = key, GroupName = "Genre" };
            chip.Checked += (_, _) => ShowSuggestions(key);
            GenreChips.Children.Add(chip);
        }
        ((RadioButton)GenreChips.Children[0]).IsChecked = true;
    }

    List<string> InstalledNames()
    {
        var names = PcDiagnostics.LauncherGames().Select(g => g.Name).ToList();
        names.AddRange(_games.Where(g => g.Installed).Select(g => g.Name));
        return names;
    }

    async void ShowSuggestions(string key)
    {
        var games = _games;
        var (list, because) = await Task.Run(() =>
        {
            var names = InstalledNames();
            return key == "foryou"
                ? Suggestions.ForYou(games.Where(g => g.Installed && g.Game.Id != "other").Select(g => g.Game), names)
                : (Suggestions.ForGenre(key, names), "");
        });
        SuggestBecause.Text = key == "foryou"
            ? (because.Length > 0 ? because + ", you might like these." : "Install a game and Vanta will tailor this. Meanwhile, some great free ones:")
            : $"Well-reviewed {(key == "free" ? "free" : key)} games you don't have yet.";
        SuggestList.ItemsSource = list;
    }

    void Suggest_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string url) MainWindow.Instance.RunAction("url:" + url);
    }

    // ───────── One game ─────────

    void Open(GameItem g)
    {
        _current = g;
        _steps = LatencyPlan.Build(g.Game, _hw, _monitor);
        StepList.ItemsSource = _steps;
        GameTitle.Text = g.Name;
        ShowBanner(g);
        RemoveGameBtn.Visibility = g.Custom != null ? Visibility.Visible : Visibility.Collapsed;
        GameStatus.Text = g.Game.Id == "other" ? "General steps that work in most games" : g.Game.IsCustom ? "Added by you · general low-delay checklist" : g.StatusText + (g.HasReflex ? " · NVIDIA Reflex" : "") + (g.HasAntiLag2 ? " · AMD Anti-Lag 2" : "");
        Banner.Background = g.Tint;
        BannerIconBox.Background = g.Tint;
        var art = g.CoverImage ?? g.Icon;
        BannerBlur.Source = art;
        BannerIcon.Source = g.Icon ?? g.CoverImage;
        BannerLetters.Text = art == null ? g.Short : "";
        ReflexPill.Visibility = g.HasReflex ? Visibility.Visible : Visibility.Collapsed;
        AntiLagPill.Visibility = g.HasAntiLag2 ? Visibility.Visible : Visibility.Collapsed;

        var gpu = _hw.Gpu switch { GpuVendor.Nvidia => "NVIDIA graphics card", GpuVendor.Amd => "AMD graphics card", GpuVendor.Intel => "Intel graphics", _ => "graphics" };
        var mon = _monitor != null ? $" and {_monitor.Current.Hz} Hz monitor" : "";
        PlanIntro.Text = g.Game.IsGeneric
            ? $"General steps for {(g.Game.IsCustom ? g.Name : "any game")}, for your {gpu}{mon}. {g.Game.Note}"
            : $"For your {gpu}{mon}. Tick each step as you do it; Vanta remembers your progress.";
        CheckIntro.Text = g.Game.Id == "other"
            ? "Start the game, press Check delay, and play for 30 seconds. Vanta finds the running game itself."
            : $"Start {g.Name}, press Check delay, then play normally for 30 seconds. Do it before and after the checklist to see the difference.";

        ShowLastCheck();
        UpdateBar();
        ShowAuto();
        ShowStretched(g);
        LibraryView.Visibility = Visibility.Collapsed;
        DetailView.Visibility = Visibility.Visible;
        DetailScroll.ScrollToTop();
        Anim.Play(PlanPanel);
    }

    // ───────── VALORANT: true stretched, switched for you ─────────

    Border _stretchCard;

    void ShowStretched(GameItem g)
    {
        if (_stretchCard != null) { PlanPanel.Children.Remove(_stretchCard); _stretchCard = null; }
        if (g.Game.Id != "valorant") return;
        var st = TweakEngine.State.Stretched;
        var accent = Color.FromRgb(0xFF, 0x46, 0x55);

        var title = new TextBlock { Text = Loc.T("True stretched, automatic"), FontSize = 16, FontWeight = FontWeights.Bold, Foreground = Brushes.White };
        var text = new TextBlock
        {
            Text = Loc.T("Vanta switches your screen to the stretched resolution the moment you load into a match, and back to native when the match ends (or VALORANT closes). The same as doing it in the NVIDIA panel each game, without the alt-tab. VALORANT itself isn't touched."),
            FontSize = 12.5, Foreground = (Brush)FindResource("TextDimBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0), MaxWidth = 640, HorizontalAlignment = HorizontalAlignment.Left,
        };
        var sw = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = st.On, VerticalAlignment = VerticalAlignment.Top };
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var words = new StackPanel();
        words.Children.Add(title);
        words.Children.Add(text);
        head.Children.Add(words);
        Grid.SetColumn(sw, 1);
        head.Children.Add(sw);

        // Type any resolution; the ones you've used stay as chips to pick again. Nothing is forced.
        var entry = new TextBox { Style = (Style)FindResource("SearchBox"), Tag = Loc.T("e.g. 1920x1440"), Width = 170, Text = $"{st.Width}x{st.Height}", ToolTip = Loc.T("Width x height, for example 1920x1440 or 1440x1080") };
        var use = new Button { Content = Loc.T("Use"), Style = (Style)FindResource("PrimaryButton"), Margin = new Thickness(8, 0, 0, 0) };
        var typeRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
        typeRow.Children.Add(new TextBlock { Text = Loc.T("Resolution"), FontSize = 12.5, Foreground = (Brush)FindResource("TextDimBrush"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
        typeRow.Children.Add(entry);
        typeRow.Children.Add(use);
        var chips = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        var note = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), MaxWidth = 640, HorizontalAlignment = HorizontalAlignment.Left, Foreground = (Brush)FindResource("TextFaintBrush") };
        void Chips()
        {
            chips.Children.Clear();
            var recent = (st.Recent ?? new()).ToList();
            if (recent.Count == 0) recent.Add($"{st.Width}x{st.Height}");
            if (recent.Count > 0) chips.Children.Add(new TextBlock { Text = Loc.T("Recent"), FontSize = 11.5, Foreground = (Brush)FindResource("TextFaintBrush"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 8) });
            foreach (var r in recent)
            {
                if (!Pulse.Core.Games.Valorant.TrueStretched.TryParse(r, out var w, out var h)) continue;
                bool on = st.Width == w && st.Height == h;
                var b = new Button { Content = $"{w}×{h}", Style = (Style)FindResource(on ? "PrimaryButton" : "GhostButton"), Margin = new Thickness(0, 0, 8, 8) };
                b.Click += (_, _) => { Pulse.Core.Games.Valorant.TrueStretched.Use(w, h); entry.Text = $"{w}x{h}"; Chips(); };
                chips.Children.Add(b);
            }
            note.Foreground = (Brush)FindResource("TextFaintBrush");
            note.Text = Pulse.Core.Games.Valorant.TrueStretched.ScreenOffers(st.Width, st.Height)
                ? Loc.F("Uses {0}×{1}. In your graphics card's panel, set scaling to Full-screen (stretch), done on the GPU, once.", st.Width, st.Height)
                : Loc.F("{0}×{1} isn't offered by your graphics card yet. Create it once as a custom resolution (NVIDIA Control Panel → Change resolution → Customize), with scaling set to Full-screen.", st.Width, st.Height);
        }
        void Apply()
        {
            if (!Pulse.Core.Games.Valorant.TrueStretched.TryParse(entry.Text, out var w, out var h))
            {
                note.Text = Loc.T("Type it as width x height, for example 1920x1440.");
                note.Foreground = new SolidColorBrush(accent);
                return;
            }
            Pulse.Core.Games.Valorant.TrueStretched.Use(w, h);
            entry.Text = $"{w}x{h}";
            Chips();
        }
        use.Click += (_, _) => Apply();
        entry.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) { Apply(); e.Handled = true; } };
        Chips();
        sw.Click += (_, _) =>
        {
            st.On = sw.IsChecked == true;
            TweakEngine.Save();
            if (!st.On) Pulse.Core.Games.Valorant.TrueStretched.LeaveMatch();
            else if (!Pulse.Core.Games.Live.ValorantMatches.Running()) Pulse.Core.Games.Valorant.TrueStretched.EnsureGameSettings();
        };

        var body = new StackPanel();
        body.Children.Add(head);
        body.Children.Add(typeRow);
        body.Children.Add(chips);
        body.Children.Add(note);
        _stretchCard = new Border
        {
            CornerRadius = new CornerRadius(12), Padding = new Thickness(22, 18, 22, 18), Margin = new Thickness(0, 0, 0, 16), BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, accent.R, accent.G, accent.B)),
            Background = new LinearGradientBrush(Color.FromArgb(0x22, accent.R, accent.G, accent.B), Color.FromArgb(0x08, accent.R, accent.G, accent.B), 45),
            Child = body,
        };
        PlanPanel.Children.Insert(PlanPanel.Children.IndexOf(AutoCard) + 1, _stretchCard);
    }

    GameBanner _banner;

    /// <summary>Pages with more for one game, by catalog id.</summary>
    static readonly Dictionary<string, string> GamePages = new() { ["valorant"] = "valorant", ["roblox"] = "roblox" };

    void ShowBanner(GameItem g)
    {
        if (_banner == null)
        {
            _banner = new GameBanner(330) { Margin = new Thickness(0, 0, 0, 18) };
            PlanPanel.Children.Insert(PlanPanel.Children.IndexOf(Banner), _banner);
            Banner.Visibility = Visibility.Collapsed;
        }
        var kicker = g.Game.Id == "other" ? Loc.T("General steps that work in most games")
            : g.Game.IsCustom ? Loc.T("Added by you")
            : Loc.T(g.StatusText) + (g.HasReflex ? ", " + Loc.T("NVIDIA Reflex") : "") + (g.HasAntiLag2 ? ", " + Loc.T("AMD Anti-Lag 2") : "");
        _banner.Show(g, g.Name, kicker, g.Game.Id == "other" ? new List<Core.Reports.PlaySession>() : GameBanner.SessionsOf(g.Game, g.Name));
        _banner.ClearButtons();
        if (GamePages.TryGetValue(g.Game.Id, out var page))
            _banner.AddButton(Loc.F("Open the {0} page", g.Name), true, () => MainWindow.Instance.Navigate(page));
        if (TweakEngine.State.Report?.Sessions?.Any(x => g.Game.IsNamed(x.Game) && x.HasFps) == true)
            _banner.AddButton(Loc.T("Weekly report"), !GamePages.ContainsKey(g.Game.Id), () => MainWindow.Instance.Navigate("report"));
    }

    void UpdateBar()
    {
        if (_current == null) return;
        _current.Done = _steps.Count(s => s.Done);
        _current.Total = _steps.Count;
        Anim.Bar(PlanBar, _steps.Count == 0 ? 0 : (double)_current.Done / _steps.Count);
    }

    void StepRow_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        // Clicks on the step's own link button don't toggle it.
        for (var d = e.OriginalSource as DependencyObject; d != null && d != sender; d = d is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is Button) return;
        if ((sender as FrameworkElement)?.DataContext is not PlanStep step || !step.CanTick) return;
        step.Done = !step.Done;
        Step_Click(sender, e);
    }

    void Step_Click(object sender, RoutedEventArgs e)
    {
        if (_current == null) return;
        LatencyPlan.SaveTicks(_current.Game.Id, _steps);
        UpdateBar();
        if (_steps.All(s => s.Done)) MainWindow.Instance.Toast($"Checklist done for {_current.Name}. Check the delay again to see the difference.");
    }

    void StepAction_Click(object sender, RoutedEventArgs e) =>
        MainWindow.Instance.RunAction((sender as FrameworkElement)?.Tag as string);

    // ───────── Apply the pro settings for me ─────────

    void ShowAuto()
    {
        if (_current?.Game.Id == "roblox")
        {
            // Roblox has its own launcher page (frame rate, uncapped FPS, Fast Flags, NVIDIA profile).
            AutoCard.Visibility = Visibility.Visible;
            AutoUndoBtn.Visibility = Visibility.Collapsed;
            AutoBtn.IsEnabled = true;
            AutoTitle.Text = "Uncap and boost Roblox";
            AutoText.Text = "The Roblox page sets an uncapped frame rate, the performance Fast Flags Roblox allows, and NVIDIA settings for Roblox only.";
            AutoBtnText.Text = "Open Roblox page";
            return;
        }
        var p = _current == null ? null : GameConfigs.For(_current.Game.Id);
        if (p == null) { AutoCard.Visibility = Visibility.Collapsed; return; }
        AutoCard.Visibility = Visibility.Visible;
        bool undo = GameConfigs.CanUndo(p.GameId);
        AutoUndoBtn.Visibility = undo ? Visibility.Visible : Visibility.Collapsed;
        var path = p.FilePath;
        if (path == null)
        {
            AutoTitle.Text = "Apply the pro settings for me";
            AutoText.Text = $"Start {_current.Name} once and close it, so it creates its settings file. Then Vanta can set the pro video settings for you.";
            AutoBtn.IsEnabled = false;
            return;
        }
        AutoBtn.IsEnabled = true;
        AutoTitle.Text = undo ? "Pro settings applied" : "Apply the pro settings for me";
        AutoText.Text = undo
            ? $"Vanta changed {TweakEngine.State.GameConfigBackups[p.GameId].Count} video settings in {_current.Name}. Undo puts your old settings back exactly."
            : $"Vanta writes the video and performance settings from the step below straight into {_current.Name}. Your sensitivity, keybinds and crosshair are never touched.";
        AutoBtnText.Text = undo ? "Check again" : "Apply";
    }

    async void Auto_Click(object sender, RoutedEventArgs e)
    {
        var g = _current;
        if (g?.Game.Id == "roblox") { MainWindow.Instance.Navigate("roblox"); return; }
        var p = GameConfigs.For(g.Game.Id);
        var path = p?.FilePath;
        if (path == null) return;

        if (LatencyPlan.RunningExes().Overlaps(g.Game.Exes))
        {
            await MainWindow.Instance.Alert($"Close {g.Name} first", $"{g.Name} saves its settings when it closes, which would overwrite Vanta's changes. Close it completely, then press Apply again.");
            return;
        }

        string text;
        try { text = await File.ReadAllTextAsync(path); }
        catch (Exception ex) { await MainWindow.Instance.Alert("Couldn't read the settings file", ex.Message); return; }
        var changes = p.Plan(text);
        if (changes.Count == 0)
        {
            await MainWindow.Instance.Alert("Already set", $"{g.Name}'s settings already match the pro settings Vanta can apply." + (p.Note.Length > 0 ? "\n\n" + p.Note : ""));
            return;
        }

        var lines = string.Join("\n", changes.Select(c => $"•  {c.Label}: {c.From} → {c.To}"));
        var ok = await MainWindow.Instance.Confirm($"Change {g.Name}'s video settings?",
            $"This changes {changes.Count} of {g.Name}'s video and performance settings:\n\n{lines}\n\n" +
            "Your sensitivity, keybinds, crosshair, audio and field of view are NOT changed. " +
            "Vanta saves a copy of your current settings first, and Undo puts them back exactly." +
            (p.Note.Length > 0 ? "\n\n" + p.Note : ""), "Change settings");
        if (!ok) return;

        try
        {
            await Task.Run(() => GameConfigs.Apply(p, path, text, changes));
            MainWindow.Instance.Toast($"Applied {changes.Count} pro settings to {g.Name}. Start the game to see them.");
        }
        catch (Exception ex)
        {
            await MainWindow.Instance.Alert("The settings weren't changed", ex.Message + "\n\nNothing was written.");
        }
        ShowAuto();
    }

    async void AutoUndo_Click(object sender, RoutedEventArgs e)
    {
        var g = _current;
        if (LatencyPlan.RunningExes().Overlaps(g.Game.Exes))
        {
            await MainWindow.Instance.Alert($"Close {g.Name} first", "Close the game completely, then press Undo again.");
            return;
        }
        if (!await MainWindow.Instance.Confirm($"Put {g.Name}'s settings back?", "Vanta restores the settings file exactly as it was before it applied the pro settings. Any video changes you made in the game since then are replaced too.", "Restore")) return;
        try
        {
            await Task.Run(() => GameConfigs.Undo(g.Game.Id));
            MainWindow.Instance.Toast($"{g.Name}'s original settings are back.");
        }
        catch (Exception ex) { await MainWindow.Instance.Alert("Couldn't restore", ex.Message); }
        ShowAuto();
    }

    // ───────── Delay check ─────────

    string FindRunningExe()
    {
        var running = LatencyPlan.RunningExes();
        var exe = _current.Game.Exes.FirstOrDefault(running.Contains);
        if (exe != null) return exe;
        if (_current.Game.Id == "other")
            return GameDetector.Find(PcDiagnostics.GameInstallFolders()).FirstOrDefault()?.Exe;
        return null;
    }

    async void Check_Click(object sender, RoutedEventArgs e)
    {
        if (_checking || _current == null) return;
        if (!PresentMonCapture.Available)
        {
            await MainWindow.Instance.Alert("The delay recorder is missing", "PresentMon wasn't found next to Pulse. Download Vanta again from the official release so the tools folder is included.");
            return;
        }
        var exe = await Task.Run(() => FindRunningExe());
        if (exe == null)
        {
            await MainWindow.Instance.Alert($"Start {(_current.Game.Id == "other" ? "your game" : _current.Name)} first",
                "Vanta records the delay while the game is running. Start it, get into a match or the practice range, then press Check delay again.");
            return;
        }

        _checking = true;
        CheckBtn.IsEnabled = false;
        CheckRunning.Visibility = Visibility.Visible;
        try
        {
            for (int i = 10; i > 0; i--)
            {
                CheckCount.Text = i.ToString();
                CheckStatus.Text = "Switch to the game now. Recording starts in a moment…";
                CheckRing.AnimateTo((10 - i + 1) * 10, 900);
                await Task.Delay(1000);
            }
            CheckCount.Text = "●";
            CheckStatus.Text = "Recording 30 seconds… keep playing normally.";
            CheckRing.Value = 0;
            CheckRing.AnimateTo(100, 30_000);
            var cap = await Task.Run(() => PresentMonCapture.Capture(exe, 30));
            System.Media.SystemSounds.Asterisk.Play();
            if (!cap.Ok)
            {
                await MainWindow.Instance.Alert("The check didn't record", cap.Error);
                return;
            }
            var s = Stats.Summarize(cap.FrameTimesMs, cap.LatenciesMs);
            var check = new LatencyCheck
            {
                Date = DateTime.Now, AvgFps = s.AvgFps, Low1Fps = s.Low1Fps,
                LatencyMs = s.LatencyMedianMs, LatencyKind = cap.LatencyKind,
            };
            var id = _current.Game.Id;
            if (!TweakEngine.State.GameLatency.TryGetValue(id, out var list)) TweakEngine.State.GameLatency[id] = list = new List<LatencyCheck>();
            list.Insert(0, check);
            if (list.Count > 20) list.RemoveRange(20, list.Count - 20);
            TweakEngine.AddLog("games", $"Checked delay in {_current.Name}" + (check.LatencyMs is double l ? $": {l:0.0} ms" : ""));
            ShowLastCheck();
        }
        finally
        {
            _checking = false;
            CheckBtn.IsEnabled = true;
            CheckRunning.Visibility = Visibility.Collapsed;
        }
    }

    void ShowLastCheck()
    {
        var list = TweakEngine.State.GameLatency.TryGetValue(_current.Game.Id, out var l) ? l : null;
        if (list == null || list.Count == 0)
        {
            ResultGrid.Visibility = Visibility.Collapsed;
            CompareText.Visibility = Visibility.Collapsed;
            CheckBtnText.Text = "Check delay";
            return;
        }
        var last = list[0];
        ResultGrid.Visibility = Visibility.Visible;
        CheckBtnText.Text = "Check again";
        DelayValue.Text = last.LatencyMs is double ms ? $"{ms:0.0} ms" : "—";
        DelayKind.Text = last.LatencyMs.HasValue ? KindText(last.LatencyKind) : "This game didn't report delay data; FPS is still useful.";
        FpsValue.Text = $"{last.AvgFps:0}";
        LowValue.Text = $"{last.Low1Fps:0}";

        if (list.Count > 1)
        {
            var first = list[^1];
            var parts = new List<string>();
            if (last.LatencyMs is double a && first.LatencyMs is double b && first.LatencyKind == last.LatencyKind)
                parts.Add(a < b ? $"Delay is {b - a:0.0} ms lower than your first check ({b:0.0} ms)" : $"Delay is {a - b:0.0} ms higher than your first check ({b:0.0} ms)");
            parts.Add($"1% low FPS {(last.Low1Fps >= first.Low1Fps ? "up" : "down")} from {first.Low1Fps:0} to {last.Low1Fps:0}");
            CompareText.Text = string.Join(". ", parts) + $". Single checks vary by a few percent, so look for clear differences.";
            CompareText.Visibility = Visibility.Visible;
        }
        else
        {
            CompareText.Text = $"Checked {Format.Ago(last.Date)}. Follow the checklist, then check again to compare.";
            CompareText.Visibility = Visibility.Visible;
        }
    }

    static string KindText(string kind) => kind switch
    {
        "Input to photon" => "From your input to the frame on screen",
        "Click to photon" => "From a mouse click to the frame on screen",
        "PC latency" => "PC latency, reported by the game (Reflex)",
        _ => "From the start of a frame to it reaching the screen",
    };

    // ───────── While you play ─────────

    bool _loadingSession;

    void ShowSession()
    {
        _loadingSession = true;
        GameModeSwitch.IsChecked = Session.GameMode;
        BoostSwitch.IsChecked = Session.Boost;
        ShowBoostResult();
        OverlaySwitch.IsChecked = Session.Overlay;
        CornerChips.Children.Clear();
        foreach (var (label, value) in new[] { ("Top left", "tl"), ("Top right", "tr"), ("Bottom left", "bl"), ("Bottom right", "br") })
        {
            var rb = new RadioButton { Style = (Style)FindResource("Chip"), Content = Loc.T(label), GroupName = "overlay-corner", Tag = value, Margin = new Thickness(0, 3, 6, 3), IsChecked = Session.OverlayCorner == value };
            rb.Checked += (s, _) => { if (_loadingSession) return; Session.OverlayCorner = (string)((FrameworkElement)s).Tag; TweakEngine.Save(); GameSessionService.Refresh(); };
            CornerChips.Children.Add(rb);
        }
        BuildOverlayOptions();
        _loadingSession = false;
    }

    /// <summary>A small switch with its label, for option lists.</summary>
    FrameworkElement Toggle(string label, Func<bool> get, Action<bool> set)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 18, 8) };
        var cb = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = get(), RenderTransform = new ScaleTransform(0.8, 0.8), RenderTransformOrigin = new Point(0, 0.5), Margin = new Thickness(0, 0, -6, 0) };
        cb.Click += (_, _) => set(cb.IsChecked == true);
        sp.Children.Add(cb);
        sp.Children.Add(new TextBlock { Text = Loc.T(label), FontSize = 12.5, Foreground = (Brush)FindResource("TextBrush"), VerticalAlignment = VerticalAlignment.Center });
        return sp;
    }

    /// <summary>What the overlay shows and how it looks, with a live preview.</summary>
    void BuildOverlayOptions()
    {
        OverlayOptions.Visibility = Session.Overlay ? Visibility.Visible : Visibility.Collapsed;
        CornerChips.Visibility = OverlayOptions.Visibility;
        var preview = new Pulse.Ui.OverlayView { Settings = Session, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        preview.ShowSample();
        void Changed() { TweakEngine.Save(); preview.ShowSample(); GameSessionService.Refresh(); }

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel { Margin = new Thickness(0, 0, 20, 0) };
        left.Children.Add(new TextBlock { Text = Loc.T("Show"), FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("TextDimBrush"), Margin = new Thickness(0, 0, 0, 6) });
        var items = new WrapPanel();
        void Item(string label, Func<bool> get, Action<bool> set)
        {
            items.Children.Add(Toggle(label, get, v => { set(v); Changed(); }));
        }
        Item("Frame time graph", () => Session.OverlayGraph, v => Session.OverlayGraph = v);
        Item("CPU load", () => Session.OverlayCpu, v => Session.OverlayCpu = v);
        Item("GPU load", () => Session.OverlayGpu, v => Session.OverlayGpu = v);
        Item("GPU temperature", () => Session.OverlayGpuTemp, v => Session.OverlayGpuTemp = v);
        if (Core.Gpu.Nvml.Available)
        {
            Item("GPU clock", () => Session.OverlayGpuClock, v => Session.OverlayGpuClock = v);
            Item("GPU power", () => Session.OverlayGpuPower, v => Session.OverlayGpuPower = v);
        }
        Item("Video memory", () => Session.OverlayVram, v => Session.OverlayVram = v);
        Item("System memory", () => Session.OverlayRam, v => Session.OverlayRam = v);
        Item("Clock", () => Session.OverlayClock, v => Session.OverlayClock = v);
        left.Children.Add(items);

        left.Children.Add(new TextBlock { Text = Loc.T("Layout"), FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("TextDimBrush"), Margin = new Thickness(0, 8, 0, 6) });
        var layout = new WrapPanel();
        foreach (var (label, value) in new[] { ("Stacked", "stack"), ("One row", "row") })
        {
            var rb = new RadioButton { Style = (Style)FindResource("Chip"), Content = Loc.T(label), GroupName = "overlay-layout", IsChecked = Session.OverlayLayout == value, Margin = new Thickness(0, 0, 6, 6) };
            rb.Checked += (_, _) => { if (_loadingSession) return; Session.OverlayLayout = value; Changed(); };
            layout.Children.Add(rb);
        }
        left.Children.Add(layout);
        AddSlider("Size", 0.8, 1.6, 0.1, () => Session.OverlayScale, v => Session.OverlayScale = v, v => Math.Round(v * 100) + "%");
        AddSlider("Background", 0, 1, 0.05, () => Session.OverlayBackground, v => Session.OverlayBackground = v, v => Math.Round(v * 100) + "%");
        void AddSlider(string label, double min, double max, double step, Func<double> get, Action<double> set, Func<double, string> fmt)
        {
            var row = new Grid { Margin = new Thickness(0, 6, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
            row.Children.Add(new TextBlock { Text = Loc.T(label), FontSize = 12.5, Foreground = (Brush)FindResource("TextBrush"), VerticalAlignment = VerticalAlignment.Center });
            var val = new TextBlock { Text = fmt(get()), FontSize = 12, Foreground = (Brush)FindResource("TextDimBrush"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            var sl = new Slider { Style = (Style)FindResource("Seek"), Minimum = min, Maximum = max, TickFrequency = step, IsSnapToTickEnabled = true, Value = get(), VerticalAlignment = VerticalAlignment.Center };
            sl.ValueChanged += (_, e) => { if (_loadingSession) return; set(e.NewValue); val.Text = fmt(e.NewValue); TweakEngine.Save(); preview.ShowSample(); };
            sl.PreviewMouseLeftButtonUp += (_, _) => GameSessionService.Refresh();
            Grid.SetColumn(sl, 1); Grid.SetColumn(val, 2);
            row.Children.Add(sl); row.Children.Add(val);
            left.Children.Add(row);
        }
        var hk = Toggle("Ctrl+Shift+O shows or hides it", () => Session.OverlayHotkey, v => { Session.OverlayHotkey = v; Changed(); });
        hk.Margin = new Thickness(0, 10, 0, 0);
        left.Children.Add(hk);
        var note = new TextBlock { Text = Loc.T("CPU temperature isn't shown: Windows only gives it to apps that install a kernel driver, which anti-cheats flag. Vanta doesn't."), FontSize = 11.5, Foreground = (Brush)FindResource("TextFaintBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
        left.Children.Add(note);
        grid.Children.Add(left);

        var pv = new Border { Background = new SolidColorBrush(Color.FromRgb(0x3A, 0x4A, 0x40)), CornerRadius = new CornerRadius(8), Padding = new Thickness(14), Width = 300, MinHeight = 170, VerticalAlignment = VerticalAlignment.Top, Child = preview, ToolTip = Loc.T("Preview") };
        Grid.SetColumn(pv, 1);
        grid.Children.Add(pv);
        OverlayOptions.Child = grid;
    }

    /// <summary>Did Boost help? Hitches with it on against off, per game, once there are games of both.</summary>
    void ShowBoostResult()
    {
        var lines = new List<string>();
        var lowered = GameBoost.LoweredNames();
        if (lowered.Count > 0) lines.Add(Loc.F("Calmed right now: {0}.", string.Join(", ", lowered.Take(8))));
        foreach (var r in Core.Reports.PlayLog.BoostEffect(TweakEngine.State.Report?.Sessions ?? new()))
            lines.Add(r.HitchChange <= -0.15
                ? Loc.F("{0}: {1}% fewer hitches with Boost ({2} games with it, {3} without).", r.Game, Math.Round(-r.HitchChange * 100), r.With, r.Without)
                : r.HitchChange >= 0.15
                    ? Loc.F("{0}: no fewer hitches with Boost ({1} games with it, {2} without). It may not help on this PC.", r.Game, r.With, r.Without)
                    : Loc.F("{0}: about the same with and without Boost ({1} and {2} games).", r.Game, r.With, r.Without));
        if (Session.Boost && lines.Count == 0) lines.Add(Loc.T("Play a few games with it on: Vanta compares your hitches with and without it here."));
        BoostText.Text = string.Join("\n", lines);
        BoostText.Visibility = lines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    static void SetDetail(TextBlock t, string text)
    {
        t.Text = text ?? "";
        t.Visibility = string.IsNullOrEmpty(t.Text) ? Visibility.Collapsed : Visibility.Visible;
    }

    void Session_Click(object sender, RoutedEventArgs e)
    {
        if (_loadingSession) return;
        Session.GameMode = GameModeSwitch.IsChecked == true;
        Session.Boost = BoostSwitch.IsChecked == true;
        Session.Overlay = OverlaySwitch.IsChecked == true;
        OverlayOptions.Visibility = Session.Overlay ? Visibility.Visible : Visibility.Collapsed;
        CornerChips.Visibility = OverlayOptions.Visibility;
        TweakEngine.Save();
        GameSessionService.Refresh();
        ShowBoostResult();
    }

    async void Net_Click(object sender, RoutedEventArgs e)
    {
        NetBtn.IsEnabled = false;
        NetText.Text = Loc.T("Checking for about 5 seconds…");
        SetDetail(NetDetail, "");
        try
        {
            var gw = NetworkCheck.Gateway();
            var routerTask = gw != null ? NetworkCheck.PingMany(gw) : Task.FromResult<PingStats>(null);
            var netTask = NetworkCheck.PingMany(NetworkCheck.Internet);
            var (router, net) = (await routerTask, await netTask);
            bool wifi = NetworkCheck.OnWifi();
            NetText.Text = Loc.T(NetworkCheck.InternetVerdict(router, net, wifi));
            var parts = new List<string>();
            if (router?.Answered == true) parts.Add(Loc.F("Router{0}: {1} ms, jumps {2} ms, {3}% lost", wifi ? " (Wi-Fi)" : "", Math.Round(router.AvgMs), Math.Round(router.JitterMs), Math.Round(router.LossPercent)));
            if (net?.Answered == true) parts.Add(Loc.F("Internet: {0} ms, jumps {1} ms, {2}% lost", Math.Round(net.AvgMs), Math.Round(net.JitterMs), Math.Round(net.LossPercent)));
            SetDetail(NetDetail, string.Join(", ", parts));
        }
        catch (Exception ex) { NetText.Text = ex.Message; }
        finally { NetBtn.IsEnabled = true; }
    }

    async void Ping_Click(object sender, RoutedEventArgs e)
    {
        PingBtn.IsEnabled = false;
        PingList.Children.Clear();
        PingList.Visibility = Visibility.Collapsed;
        PingText.Text = Loc.T("Pinging Valve's servers…");
        try
        {
            var sites = await ServerPing.Check(ServerPing.Cs2, new Progress<int>(p => PingText.Text = Loc.F("Pinging Valve's servers… {0}%", p)));
            PingText.Text = Loc.T(ServerPing.Verdict(sites));
            foreach (var s in sites.Take(6))
            {
                var row = new Grid { Margin = new Thickness(0, 3, 0, 3) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(240) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var brush = s.Ping.AvgMs <= 40 ? "GoodBrush" : s.Ping.AvgMs <= 80 ? "AmberBrush" : "BadBrush";
                void Cell(int col, string text, string b, bool bold = false)
                {
                    var t = new TextBlock { Text = text, FontSize = 12.5, Foreground = (Brush)FindResource(b), FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };
                    Grid.SetColumn(t, col);
                    row.Children.Add(t);
                }
                Cell(0, s.City, "TextBrush");
                Cell(1, Loc.F("{0} ms", Math.Round(s.Ping.AvgMs)), brush, true);
                Cell(2, Loc.F("jumps {0} ms", Math.Round(s.Ping.JitterMs)), "TextDimBrush");
                Cell(3, s.Ping.LossPercent > 0 ? Loc.F("{0}% lost", Math.Round(s.Ping.LossPercent)) : Loc.T("nothing lost"), s.Ping.LossPercent > 0 ? "WarnBrush" : "TextFaintBrush");
                PingList.Children.Add(row);
            }
            if (sites.Count > 0)
                PingList.Children.Add(new TextBlock { Text = Loc.T("Counter-Strike 2 and Deadlock pick the server for you based on these. VALORANT runs on Riot's own network, which doesn't publish an address for each server: in VALORANT, a custom game's server list shows your ping to each of its servers."), FontSize = 12, Foreground = (Brush)FindResource("TextFaintBrush"), TextWrapping = TextWrapping.Wrap, MaxWidth = 640, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) });
            PingList.Visibility = Visibility.Visible;
        }
        catch (Exception)
        {
            PingText.Text = Loc.T("Couldn't get Valve's server list. Check your connection and try again.");
        }
        finally { PingBtn.IsEnabled = true; }
    }

    async void Stutter_Click(object sender, RoutedEventArgs e)
    {
        var game = await Task.Run(GameDetector.RunningGame);
        string exe = null;
        try { if (game != null) using (var p = System.Diagnostics.Process.GetProcessById(GameDetector.GamePid)) exe = p.ProcessName; } catch { }
        if (exe == null)
        {
            StutterText.Text = Loc.T("Start a game first, then press the button and switch back to the game within a few seconds.");
            return;
        }
        StutterBtn.IsEnabled = false;
        SetDetail(StutterDetail, "");
        try
        {
            for (int i = 5; i > 0; i--) { StutterText.Text = Loc.F("Switch to {0}: starting in {1}…", game, i); await Task.Delay(1000); }
            StutterText.Text = Loc.F("Watching {0} for 30 seconds. Keep playing…", game);
            var r = await Task.Run(() => StutterCheck.Run(exe, 30));
            StutterText.Text = Loc.T(r.Verdict);
            SetDetail(StutterDetail, r.Detail);
            TweakEngine.AddLog("games", $"Stutter check on {game}: {r.Hitches.Count} stutters");
        }
        catch (Exception ex) { StutterText.Text = ex.Message; }
        finally { StutterBtn.IsEnabled = true; }
    }
}
