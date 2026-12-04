using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Pulse.Core;
using Pulse.Core.Display;
using Pulse.Core.Games;
using Pulse.Core.Games.Deadlock;
using Pulse.Core.Input;
using Pulse.Ui;

namespace Pulse.Pages;

/// <summary>
/// Deadlock: how it runs on this PC (from Pulse's own play log), DirectX 11 and a frame cap through Steam's launch
/// options, mods from GameBanana in a load order, and ready-made macros for its default keys.
/// </summary>
public partial class DeadlockPage : UserControl, IPage
{
    readonly StackPanel _perf = new(), _launch = new(), _builds = new(), _mods = new(), _browse = new(), _macros = new();
    string _sort = GameBanana.Sorts[0].Key, _search = "";
    int _page = 1;
    readonly List<BananaMod> _found = new();
    bool _loadingMods;
    CancellationTokenSource _cts;
    readonly HashSet<int> _installing = new();

    public DeadlockPage()
    {
        InitializeComponent();
        foreach (var (title, host) in new (string, StackPanel)[] { ("How Deadlock runs on your PC", _perf), ("Smoother frames", _launch), ("Best builds", _builds), ("Your mods", _mods), ("Get mods", _browse), ("Ready-made macros", _macros) })
        {
            var card = new Border { Style = Res<Style>("Card"), Margin = new Thickness(0, 16, 0, 0) };
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Style = Res<Style>("CardTitle"), Text = Loc.T(title) });
            sp.Children.Add(host);
            card.Child = sp;
            Anim.SetReveal(card, true);
            Body.Children.Add(card);
        }
    }

    T Res<T>(string key) where T : class => (T)FindResource(key);
    Brush B(string key) => Res<Brush>(key);

    public void OnShown(object parameter)
    {
        DeadlockMods.Forget();
        ShowHero();
        ShowPerf();
        ShowLaunch();
        _ = ShowBuilds();
        ShowMods();
        ShowMacros();
        if (_found.Count == 0) _ = LoadMods(reset: true);
        else ShowBrowse();
    }

    void ShowHero()
    {
        var art = GameArt.Hero(GameCatalog.All.FirstOrDefault(g => g.Id == "deadlock"));
        HeroArt.Background = art == null
            ? new LinearGradientBrush(Color.FromRgb(0x3A, 0x2C, 0x18), Color.FromRgb(0x12, 0x10, 0x0C), 0)
            : new ImageBrush(art) { Stretch = Stretch.UniformToFill, AlignmentX = AlignmentX.Right };
        if (!DeadlockMods.Installed)
            HeroText.Text = Loc.T("Deadlock wasn't found on this PC. Install it from Steam, then come back: everything here works once it's installed.");
    }

    // ───────── how it runs ─────────

    void ShowPerf()
    {
        _perf.Children.Clear();
        var sessions = (TweakEngine.State.Report?.Sessions ?? new()).Where(s => s.Game.Equals("Deadlock", StringComparison.OrdinalIgnoreCase) && s.HasFps)
            .OrderByDescending(s => s.Start).Take(10).ToList();
        if (sessions.Count == 0)
        {
            _perf.Children.Add(Text("Play a match or two and your frame rate shows up here: Vanta counts it while you play (Weekly report must be on, and it is by default)."));
            return;
        }
        double frames = sessions.Sum(s => (double)s.Frames), secs = sessions.Sum(s => s.FrameSeconds);
        double avg = frames / secs;
        double low = sessions.Sum(s => s.Low1 * s.FrameSeconds) / secs;
        var stats = new WrapPanel { Margin = new Thickness(0, 12, 0, 6) };
        stats.Children.Add(Stat(avg.ToString("0", CultureInfo.CurrentCulture), "average FPS"));
        stats.Children.Add(Stat(low.ToString("0", CultureInfo.CurrentCulture), "1% low FPS"));
        stats.Children.Add(Stat(sessions.Count.ToString(CultureInfo.CurrentCulture), sessions.Count == 1 ? "game counted" : "games counted"));
        _perf.Children.Add(stats);

        double ratio = low / Math.Max(avg, 1);
        _perf.Children.Add(Text(ratio < 0.45
            ? Loc.F("Your slowest frames run at about {0}% of your average. That gap is the stutter you feel in fights, more than the average itself. DirectX 11 and a frame cap below are what close it.", Math.Round(ratio * 100))
            : Loc.F("Your slowest frames run at about {0}% of your average, which is steady. A frame cap can still make it feel more even.", Math.Round(ratio * 100)), top: 4));

        // One bar per game: the average, with the 1% low marked inside it.
        double max = sessions.Max(s => s.AvgFps);
        var bars = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
        foreach (var s in sessions)
        {
            var g = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
            g.Children.Add(new TextBlock { Text = s.Start.ToString("ddd HH:mm", CultureInfo.CurrentCulture), FontSize = 12, Foreground = B("TextDimBrush"), VerticalAlignment = VerticalAlignment.Center });
            var track = new Grid { Height = 10, VerticalAlignment = VerticalAlignment.Center };
            track.Children.Add(new Border { CornerRadius = new CornerRadius(5), Background = B("Surface2Brush") });
            var bar = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
            bar.Children.Add(new Border { CornerRadius = new CornerRadius(5), Background = B("AccentBrush"), Opacity = 0.35 });
            bar.Children.Add(new Border { CornerRadius = new CornerRadius(5), Background = B("AccentBrush"), HorizontalAlignment = HorizontalAlignment.Left });
            track.Children.Add(bar);
            track.SizeChanged += (_, e) =>
            {
                bar.Width = Math.Max(10, e.NewSize.Width * s.AvgFps / max);
                ((Border)bar.Children[1]).Width = Math.Max(6, bar.Width * Math.Min(1, s.Low1 / Math.Max(s.AvgFps, 1)));
            };
            Grid.SetColumn(track, 1);
            g.Children.Add(track);
            var num = new TextBlock { Text = Loc.F("{0} avg, {1} low", Math.Round(s.AvgFps), Math.Round(s.Low1)), FontSize = 12, Foreground = B("TextDimBrush"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(num, 2);
            g.Children.Add(num);
            bars.Children.Add(g);
        }
        _perf.Children.Add(bars);
        _perf.Children.Add(Text("The solid part of each bar is the 1% low: the closer it gets to the full bar, the smoother the game felt.", top: 8, faint: true));
    }

    UIElement Stat(string value, string label)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 0, 36, 0) };
        sp.Children.Add(new TextBlock { Text = value, FontSize = 30, FontWeight = FontWeights.Bold, Foreground = B("TextBrush") });
        sp.Children.Add(new TextBlock { Text = Loc.T(label), FontSize = 12, Foreground = B("TextDimBrush") });
        return sp;
    }

    // ───────── launch options ─────────

    bool _dx11;
    int _cap, _resW = -1, _resH = -1;
    string _current;

    void ShowLaunch()
    {
        _launch.Children.Clear();
        _current = SafeGet();
        if (_current == null)
        {
            _launch.Children.Add(Text("Steam's settings for your account weren't found, so Vanta can't set Deadlock's launch options. Start Deadlock from Steam once, then open this page again.", top: 6));
            ShowWideView();
            ShowFpsConfig();
            ShowInGame();
            ShowColor();
            ShowHudFix();
            ShowCompLock();
            return;
        }
        _dx11 = SteamLaunch.HasDx11(_current);
        _cap = SteamLaunch.FpsMax(_current);
        (_resW, _resH) = SteamLaunch.Resolution(_current);
        _launch.Children.Add(Text("Two changes that target stutter, set as Deadlock's launch options in Steam (the same box as Steam → Deadlock → Properties). Vanta keeps anything else you typed there.", top: 6));

        var dx = Switch(_dx11, v => { _dx11 = v; ShowPending(); });
        _launch.Children.Add(Row("Use DirectX 11", "Players on many PCs report Vulkan freezing for a second when big ultimates go off. DirectX 11 doesn't.", dx));

        int hz = Hz();
        var caps = new List<(string, int)> { (Loc.T("No cap"), 0) };
        if (hz >= 60)
        {
            caps.Add((Loc.F("{0} (your refresh rate)", hz), hz));
            caps.Add((Loc.F("{0} (for FreeSync or G-Sync)", hz - 3), hz - 3));
        }
        foreach (var c in new[] { 144, 240 }) if (!caps.Any(x => x.Item2 == c)) caps.Add((c.ToString(CultureInfo.CurrentCulture), c));
        if (_cap > 0 && !caps.Any(x => x.Item2 == _cap)) caps.Add((_cap.ToString(CultureInfo.CurrentCulture), _cap));
        var chips = new WrapPanel();
        foreach (var (label, value) in caps)
        {
            var rb = new RadioButton { Style = Res<Style>("Chip"), Content = label, IsChecked = value == _cap, GroupName = "dlcap", Margin = new Thickness(0, 0, 6, 6) };
            rb.Checked += (_, _) => { _cap = value; ShowPending(); };
            chips.Children.Add(rb);
        }
        _launch.Children.Add(Row("Frame cap", "Steady frame times feel smoother than a higher number that jumps around. A cap a little under your refresh rate keeps your graphics card off 100%, where input lag climbs.", chips));
        ShowStretched();

        _pending = new TextBlock { FontSize = 12, Foreground = B("TextDimBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
        _launch.Children.Add(_pending);
        _applyLaunch = new Button { Style = Res<Style>("PrimaryButton"), Content = Loc.T("Apply"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0), MinWidth = 150 };
        _applyLaunch.Click += async (_, _) => await ApplyLaunch();
        _launch.Children.Add(_applyLaunch);
        ShowPending();
        ShowWideView();
        ShowFpsConfig();
        ShowInGame();
        ShowColor();
        ShowHudFix();
        ShowCompLock();
    }

    /// <summary>FOV up to 150 with the community FOV mod (a mod file, so matchmaking still works).</summary>
    void ShowWideView()
    {
        if (!DeadlockMods.Installed) return;
        var have = DeadlockMods.S.Mods.FirstOrDefault(m => m.BananaId == DeadlockMods.FovMod);
        var btn = new Button { Style = Res<Style>(have == null ? "PrimaryButton" : "GhostButton"), Content = Loc.T(have == null ? "Install" : "Installed"), IsEnabled = have == null, VerticalAlignment = VerticalAlignment.Center, MinWidth = 140 };
        // The mod file, not its installer program. Pulse only ever takes .vpk files out of a download and never runs anything.
        btn.Click += async (_, _) => await InstallBanana(btn, DeadlockMods.FovMod, Loc.T("FOV up to 150"), "Camera", "0ranges_",
            f => !f.Name.Contains("install", StringComparison.OrdinalIgnoreCase),
            Loc.T("FOV mod is in. Start Deadlock, then Settings, Camera FOV: the slider goes up to 150."));
        _launch.Children.Add(Row("Field of view up to 150", have == null
            ? "Deadlock's FOV slider stops at 90. This community mod by 0ranges_ lets the same slider in Settings go up to 150. It's a mod file, so it doesn't touch the part of gameinfo.gi that Deadlock checks before matchmaking. On stretched 4:3 it works too; add the health bar fix below."
            : "Open Deadlock's Settings, Camera FOV: the slider now goes up to 150. Above about 130 the edges stretch like a fisheye.", btn));
    }

    /// <summary>Stretched 4:3: the resolution and fullscreen go in the launch options; the screen's scaling is the player's step.</summary>
    void ShowStretched()
    {
        ModeInfo native = null;
        try { native = Displays.Enumerate().FirstOrDefault(m => m.IsPrimary)?.Current; } catch { }
        var sizes = new List<(int W, int H)>();
        if (native is { Height: > 0 }) sizes.Add((native.Height * 4 / 3 / 2 * 2, native.Height));
        foreach (var r in new[] { (1440, 1080), (1280, 960), (1024, 768) }) if (!sizes.Contains(r) && (native == null || r.Item2 <= native.Height)) sizes.Add(r);
        if (_resW > 0 && !sizes.Contains((_resW, _resH))) sizes.Add((_resW, _resH));

        var chips = new WrapPanel();
        var off = new RadioButton { Style = Res<Style>("Chip"), Content = Loc.T("Off (your normal resolution)"), IsChecked = _resW <= 0, GroupName = "dlres", Margin = new Thickness(0, 0, 6, 6) };
        off.Checked += (_, _) => { _resW = 0; _resH = 0; ShowPending(); };
        chips.Children.Add(off);
        foreach (var (w, h) in sizes)
        {
            var label = native != null && h == native.Height ? Loc.F("{0} (sharpest on your screen)", $"{w}×{h}") : $"{w}×{h}";
            var rb = new RadioButton { Style = Res<Style>("Chip"), Content = label, IsChecked = w == _resW && h == _resH, GroupName = "dlres", Margin = new Thickness(0, 0, 6, 6) };
            rb.Checked += (_, _) => { _resW = w; _resH = h; ShowPending(); };
            chips.Children.Add(rb);
        }
        _launch.Children.Add(Row("Stretched 4:3", "Deadlock starts in fullscreen at a 4:3 size, and your screen stretches it: everyone looks about a third wider, so they're easier to hit. You also get more frames. Bodies get wider, not taller, and a Camera FOV above 90 shrinks them back.", chips));
        if (_resW > 0)
        {
            _launch.Children.Add(Text("For the stretch, your graphics card has to fill the screen instead of adding black bars. NVIDIA Control Panel: Adjust desktop size and position, Full-screen, Perform scaling on GPU. AMD Software: Display, GPU Scaling on, Scaling mode Full panel. Then add the health bar fix below, so 4:3 doesn't push it off the screen.", top: 6, faint: true));
            _launch.Children.Add(Text("Alt+Tab takes a second or two at 4:3: each time, your screen switches between the 4:3 size and your normal one. That's how fullscreen stretched works in every game. If it bothers you, pick Off.", top: 6, faint: true));
        }
    }

    /// <summary>Pulse's FPS config: Deadlock's own video settings, with the costly effects off. Matchmaking doesn't mind it.</summary>
    void ShowFpsConfig()
    {
        if (!DeadlockMods.Installed) return;
        bool on = DeadlockVideo.Applied;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var apply = new Button { Style = Res<Style>(on ? "GhostButton" : "PrimaryButton"), Content = Loc.T(on ? "Applied" : "Apply"), IsEnabled = !on, MinWidth = 120 };
        apply.Click += (_, _) =>
        {
            string err;
            try { err = DeadlockVideo.Apply(); } catch (Exception ex) { err = ex.Message; }
            MainWindow.Instance.Toast(Loc.T(err ?? "Vanta FPS config is in. Start Deadlock to play with it."), err == null ? ToastKind.Success : ToastKind.Warning);
            ShowLaunch();
        };
        buttons.Children.Add(apply);
        if (DeadlockVideo.CanUndo)
        {
            var undo = new Button { Style = Res<Style>("LinkButton"), Content = Loc.T("Undo"), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            undo.Click += (_, _) =>
            {
                string err;
                try { err = DeadlockVideo.Undo(); } catch (Exception ex) { err = ex.Message; }
                MainWindow.Instance.Toast(Loc.T(err ?? "Your own video settings are back."), err == null ? ToastKind.Success : ToastKind.Warning);
                ShowLaunch();
            };
            buttons.Children.Add(undo);
        }
        _launch.Children.Add(Row("Vanta FPS config", "More frames and steadier 1% lows, and the game still looks like Deadlock. Vanta turns off what costs the most for the least you'd notice in a fight: ambient occlusion, distance field shadows and reflections, area lights, motion blur, depth of field and V-Sync. Shadows and fog go to low, smoke and sparks draw at half size, and NVIDIA Reflex goes on. Your textures, resolution and upscaling stay as they are. It uses Deadlock's own video settings, not gameinfo.gi, so matchmaking still works.", buttons));
    }

    /// <summary>Deadlock's own settings that steady the camera and make enemies stand out. The game keeps them; Pulse only points to them.</summary>
    void ShowInGame()
    {
        _launch.Children.Add(Row("Turn these on in Deadlock", "Settings, Game, Camera Settings: Reduce camera shake, so hits and explosions don't knock your aim around. Settings, Accessibility: pick a custom enemy colour that stands out from the map, and turn on Reduce flashing effects. These are Deadlock's own settings, so they're safe, and they stay with your account.", new TextBlock()));
    }

    /// <summary>Deadlock colour: the graphics card's vibrance and Windows' colour curves while Deadlock is in front. Nothing in the game changes.</summary>
    void ShowColor()
    {
        var v = TweakEngine.State.Vibrance ??= new VibranceSettings();
        var on = Switch(v.Deadlock, x => { v.Deadlock = x; TweakEngine.Save(); VibranceService.Refresh(); ShowLaunch(); });
        _launch.Children.Add(Row("Make enemies easier to see", "Brighter colour and lifted shadows while Deadlock is the window in front, so enemies stand out from the map. Vanta uses your graphics card's own colour settings, the same ones in NVIDIA or AMD's app, and puts yours back when you leave the game. Nothing in Deadlock's files changes.", on));
        if (!v.Deadlock) return;
        var looks = new WrapPanel();
        foreach (var (key, name) in new[] { ("pop", "Enemy pop"), ("dark", "See in the dark"), ("crisp", "Crisp") })
        {
            var k = key;
            var rb = new RadioButton { Style = Res<Style>("Chip"), Content = Loc.T(name), IsChecked = v.DeadlockPreset == key, GroupName = "dlcolor", Margin = new Thickness(0, 0, 6, 6) };
            rb.Checked += (_, _) => { v.DeadlockPreset = k; TweakEngine.Save(); VibranceService.Refresh(); };
            looks.Children.Add(rb);
        }
        _launch.Children.Add(Row("Look", "Enemy pop pushes colour hard, so heroes stand out from the browns and greys of the city. See in the dark lifts shadows in the sewers and under bridges. Crisp is a cleaner, sharper picture.", looks));
        _launch.Children.Add(Text("You see it on your screen only: clips, screenshots and stream captures show the normal colours, because the change happens on the way to your monitor.", top: 6, faint: true));
        // Which part works on this PC: the card's vibrance carries most of the look; the colour curves alone are light,
        // and a game in exclusive fullscreen can ignore them.
        var card = VibranceService.Card;
        _launch.Children.Add(card != null
            ? Text(Loc.F("Working through your {0} graphics card's vibrance.", card.Card), top: 4, faint: true)
            : Text("Vanta didn't find a vibrance control on your graphics card (it works with NVIDIA and AMD cards), so only Windows' colour curves change, and Deadlock in fullscreen can ignore those, so you may see little difference.", top: 4, warn: true));
    }

    /// <summary>The 4:3 fix: puts the health bar (and shop) back on 4:3, 5:4 and other narrow screens.</summary>
    void ShowHudFix()
    {
        if (!DeadlockMods.Installed) return;
        var have = DeadlockMods.S.Mods.FirstOrDefault(m => m.BananaId == DeadlockMods.HudFixMod);
        var btn = new Button { Style = Res<Style>(have == null ? "PrimaryButton" : "GhostButton"), Content = Loc.T(have == null ? "Install the fix" : "Installed"), IsEnabled = have == null, VerticalAlignment = VerticalAlignment.Center, MinWidth = 140 };
        btn.Click += async (_, _) => await InstallHudFix(btn);
        _launch.Children.Add(Row("Health bar on 4:3", "Playing stretched 4:3 (or 5:4)? Deadlock pushes your health bar off the screen there, and the shop gets cut off. This community fix by Vergir lays the HUD out properly on narrow screens and changes nothing on 16:9.", btn));
    }

    Task InstallHudFix(Button btn) => InstallBanana(btn, DeadlockMods.HudFixMod, Loc.T("4:3 health bar fix"), "HUD", "Vergir",
        // Size 1.0 is the plain fix (the others also resize the whole HUD).
        f => f.Name.Contains("size1.0", StringComparison.OrdinalIgnoreCase),
        Loc.T("The health bar fix is in. It loads the next time Deadlock starts."));

    /// <summary>Downloads one GameBanana mod (the newest file <paramref name="prefer"/> picks, else the newest) and adds it to your mods.</summary>
    async Task InstallBanana(Button btn, int modId, string name, string category, string author, Func<BananaFile, bool> prefer, string done)
    {
        if (DeadlockMods.GameRunning) { MainWindow.Instance.Toast(Loc.T("Close Deadlock first: it reads mods when it starts."), ToastKind.Info); return; }
        btn.IsEnabled = false;
        string tmp = null;
        try
        {
            btn.Content = Loc.T("Downloading…");
            var files = (await GameBanana.Files(modId)).Where(f => f.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || f.Name.EndsWith(".7z", StringComparison.OrdinalIgnoreCase)
                                                             || f.Name.EndsWith(".rar", StringComparison.OrdinalIgnoreCase) || f.Name.EndsWith(".vpk", StringComparison.OrdinalIgnoreCase)).ToList();
            // Newest preferred file first; a file with no game file in it (a readme-only or manual-edit version) is skipped.
            var order = files.Where(prefer).OrderByDescending(f => f.Added).Concat(files.Where(f => !prefer(f)).OrderByDescending(f => f.Added)).ToList();
            if (order.Count == 0) { MainWindow.Instance.Toast(Loc.T("The mod isn't available on GameBanana right now. Try again later."), ToastKind.Info); return; }
            string err = null;
            foreach (var file in order)
            {
                tmp = System.IO.Path.Combine(DeadlockMods.Root, "downloads", file.Id + "-" + System.IO.Path.GetFileName(file.Name));
                await GameBanana.Download(file, tmp, new Progress<double>(p => btn.Content = Loc.F("Downloading {0}%", Math.Round(p * 100))), CancellationToken.None);
                var info = new DlMod { BananaId = modId, Name = name, Category = category, Author = author, Version = file.Added };
                (_, err) = await Task.Run(() => DeadlockMods.Add(new[] { tmp }, info));
                DeadlockMods.DropDownload(tmp);
                tmp = null;
                if (err == null) break;
            }
            if (err != null) { MainWindow.Instance.Toast(Loc.T(err), ToastKind.Warning); return; }
            ApplyMods(done);
        }
        catch (Exception ex) { MainWindow.Instance.Toast(Loc.T(ex is InvalidOperationException ? ex.Message : "The download didn't finish. Check your connection and try again."), ToastKind.Warning); }
        finally
        {
            if (tmp != null) DeadlockMods.DropDownload(tmp);
            ShowLaunch();
        }
    }

    /// <summary>CompLock (deadlockconfig.com): the community performance pack. Pulse points to it and leaves its files alone.</summary>
    void ShowCompLock()
    {
        bool installed = DeadlockMods.Addons != null && File.Exists(System.IO.Path.Combine(DeadlockMods.Addons, "complock.json"));
        var open = new Button { Style = Res<Style>("GhostButton"), Content = Loc.T(installed ? "Check for updates" : "Open deadlockconfig.com"), VerticalAlignment = VerticalAlignment.Center };
        open.Click += (_, _) => { try { Process.Start(new ProcessStartInfo("https://deadlockconfig.com/") { UseShellExecute = true }); } catch { } };
        _launch.Children.Add(Row(installed ? "CompLock is installed" : "CompLock performance pack",
            installed
                ? "The community pack by HoppCX and jcStani is in your game. Vanta leaves its files alone. If Deadlock says it can't start matchmaking because of ConVars in gameinfo.gi, it's the pack's engine settings: verify the game files in Steam and Vanta puts your mods back."
                : "A community pack by HoppCX and jcStani: a lighter HUD, fewer particle effects and engine settings in gameinfo.gi. Since March 2026 Deadlock won't start matchmaking while those settings are changed, so they only help in bot and private games. The same goes for FPS configs like Optimisationlock.",
            open));
    }

    TextBlock _pending;
    Button _applyLaunch;

    void ShowPending()
    {
        if (_pending == null) return;
        var next = SteamLaunch.Merge(_current, _dx11, _cap, _resW, _resH);
        bool changed = next != _current;
        _applyLaunch.IsEnabled = changed;
        _pending.Text = changed
            ? Loc.F("Launch options will be: {0}", next.Length == 0 ? Loc.T("(none)") : next) + (SteamLaunch.SteamRunning ? "\n" + Loc.T("Steam closes for a moment while Vanta saves this (Steam writes over its settings when it closes), then opens again.") : "")
            : Loc.F("Launch options now: {0}", _current.Length == 0 ? Loc.T("(none)") : _current);
    }

    static string SafeGet() { try { return SteamLaunch.Get(DeadlockMods.AppId); } catch { return null; } }

    static int Hz()
    {
        try { return Displays.Enumerate().FirstOrDefault(m => m.IsPrimary)?.Current.Hz ?? 0; } catch { return 0; }
    }

    async Task ApplyLaunch()
    {
        if (DeadlockMods.GameRunning) { MainWindow.Instance.Toast(Loc.T("Close Deadlock first: launch options are read when it starts."), ToastKind.Info); return; }
        var next = SteamLaunch.Merge(_current, _dx11, _cap, _resW, _resH);
        _applyLaunch.IsEnabled = false;
        bool wasRunning = SteamLaunch.SteamRunning;
        try
        {
            if (wasRunning)
            {
                _applyLaunch.Content = Loc.T("Closing Steam…");
                if (!await SteamLaunch.CloseSteam()) { MainWindow.Instance.Toast(Loc.T("Steam didn't close. Close it from its tray icon, then press Apply again."), ToastKind.Warning); return; }
            }
            await Task.Run(() => SteamLaunch.Set(DeadlockMods.AppId, next));
            TweakEngine.AddLog("deadlock", "Deadlock launch options: " + (next.Length == 0 ? "(none)" : next));
            MainWindow.Instance.Toast(Loc.T("Saved. Deadlock uses them from its next start."));
        }
        catch (Exception ex) { MainWindow.Instance.Toast(Loc.T(ex.Message), ToastKind.Warning); }
        finally
        {
            if (wasRunning) SteamLaunch.StartSteam();
            _applyLaunch.Content = Loc.T("Apply");
            ShowLaunch();
        }
    }

    // ───────── best builds ─────────

    List<DlHero> _heroes;
    CancellationTokenSource _buildsCts;

    async Task ShowBuilds()
    {
        _builds.Children.Clear();
        _builds.Children.Add(Text("The community builds that win most for each hero this week, from every match deadlock-api.com tracked. Builds are ranked by how sure their win rate is, so one that wins a little more over thousands of games beats one that got lucky in a few.", top: 6));
        var status = Text("Loading heroes…", top: 10, faint: true);
        _builds.Children.Add(status);
        try { _heroes ??= await DeadlockBuilds.Heroes(); }
        catch { status.Text = Loc.T("deadlock-api.com didn't answer. Check your connection and open this page again."); return; }
        _builds.Children.Remove(status);
        if (_heroes.Count == 0) return;
        var S = DeadlockMods.S;
        var hero = _heroes.FirstOrDefault(h => h.Id == S.BuildsHero) ?? _heroes[0];

        var picker = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        foreach (var h in _heroes)
        {
            bool on = h.Id == hero.Id;
            var b = new Button
            {
                Style = Res<Style>(on ? "PrimaryButton" : "GhostButton"), ToolTip = h.Name, Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(8, 5, 10, 5),
            };
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            var icon = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Margin = new Thickness(0, 0, 6, 0), Background = B("Surface2Brush") };
            _ = FillIcon(icon, h);
            sp.Children.Add(icon);
            sp.Children.Add(new TextBlock { Text = h.Name, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, Foreground = on ? Brushes.White : B("TextDimBrush") });
            b.Content = sp;
            b.Click += (_, _) => { S.BuildsHero = h.Id; TweakEngine.Save(); _ = ShowBuilds(); };
            picker.Children.Add(b);
        }
        _builds.Children.Add(picker);

        var list = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        _builds.Children.Add(list);
        _builds.Children.Add(Text("To use one: in a match or the Sandbox, press B, open Build Browser, choose the Public tab and search the build's ID. Favorite it and it's there every game.", top: 10, faint: true));

        _buildsCts?.Cancel();
        _buildsCts = new CancellationTokenSource();
        var ct = _buildsCts.Token;
        var loading = Text(Loc.F("Loading {0}'s builds…", hero.Name), faint: true);
        list.Children.Add(loading);
        List<DlBuild> best;
        try { best = await DeadlockBuilds.Best(hero.Id, 7, ct); }
        catch (OperationCanceledException) { return; }
        catch { loading.Text = Loc.T("deadlock-api.com didn't answer. Check your connection and open this page again."); return; }
        if (ct.IsCancellationRequested) return;
        list.Children.Clear();
        if (best.Count == 0) { list.Children.Add(Text(Loc.F("Not enough {0} games with a community build this week to rank them yet.", hero.Name), faint: true)); return; }
        int rank = 1;
        foreach (var b in best.Take(5)) list.Children.Add(BuildRow(b, rank++, ct));
    }

    async Task FillIcon(Border target, DlHero h)
    {
        try
        {
            var file = await DeadlockBuilds.Icon(h);
            if (file != null) target.Background = new ImageBrush(LoadPic(file, 64)) { Stretch = Stretch.UniformToFill };
        }
        catch { }
    }

    UIElement BuildRow(DlBuild b, int rank, CancellationToken ct)
    {
        var row = new Border { CornerRadius = new CornerRadius(12), Background = B("Surface2Brush"), Padding = new Thickness(14, 10, 10, 10), Margin = new Thickness(0, 8, 0, 0) };
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(new TextBlock { Text = rank.ToString(CultureInfo.CurrentCulture), FontSize = 18, FontWeight = FontWeights.Bold, Foreground = B(rank == 1 ? "AccentBrush" : "TextDimBrush"), VerticalAlignment = VerticalAlignment.Center });
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var name = new TextBlock { Text = Loc.T("Loading name…"), FontWeight = FontWeights.SemiBold, FontSize = 14, Foreground = B("TextBrush"), TextTrimming = TextTrimming.CharacterEllipsis };
        info.Children.Add(name);
        info.Children.Add(new TextBlock
        {
            Text = Loc.F("Wins {0}% of {1} games, played by {2} people", (b.WinRate * 100).ToString("0.0", CultureInfo.CurrentCulture), b.Matches.ToString("N0", CultureInfo.CurrentCulture), b.Players.ToString("N0", CultureInfo.CurrentCulture)),
            FontSize = 12, Foreground = B(b.WinRate >= 0.52 ? "GoodBrush" : "TextDimBrush"), Margin = new Thickness(0, 2, 0, 0),
        });
        Grid.SetColumn(info, 1);
        g.Children.Add(info);
        var copy = new Button { Style = Res<Style>("GhostButton"), Content = Loc.F("Copy ID {0}", b.Id), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        copy.Click += (_, _) =>
        {
            try { Clipboard.SetText(b.Id.ToString(CultureInfo.InvariantCulture)); MainWindow.Instance.Toast(Loc.F("Copied {0}. Paste it in Deadlock's Build Browser, Public tab.", b.Id)); }
            catch { }
        };
        Grid.SetColumn(copy, 2);
        g.Children.Add(copy);
        row.Child = g;
        _ = Task.Run(async () =>
        {
            string n = null;
            try { n = await DeadlockBuilds.Name(b.Id, ct); } catch { }
            await Dispatcher.InvokeAsync(() => name.Text = string.IsNullOrWhiteSpace(n) ? Loc.F("Build {0}", b.Id) : n);
        });
        return row;
    }

    // ───────── installed mods ─────────

    void ShowMods()
    {
        _mods.Children.Clear();
        var S = DeadlockMods.S;
        _mods.Children.Add(Text("Mods change how Deadlock looks and sounds on your PC only: other players never see them. Valve allows them, but only use mods that change looks, sounds or the HUD. Anything that shows you things the game hides can get your account banned.", top: 6));
        if (!DeadlockMods.Installed) { _mods.Children.Add(Text("Deadlock wasn't found, so mods can't be installed yet.", top: 10, warn: true)); return; }

        var unmanaged = DeadlockMods.Unmanaged();
        if (S.Mods.Count == 0 && unmanaged.Count == 0)
            _mods.Children.Add(Text("No mods yet. Pick some from Get mods below, or drop a downloaded mod (.zip, .7z, .rar or .vpk) here.", top: 12, faint: true));

        for (int i = 0; i < S.Mods.Count; i++) _mods.Children.Add(ModRow(S.Mods[i], i));
        if (unmanaged.Count > 0)
            _mods.Children.Add(Text(Loc.F("{0} other mod file(s) in the game's addons folder came from somewhere else (another mod manager, or by hand). Vanta leaves them as they are and numbers its own around them: {1}", unmanaged.Count, string.Join(", ", unmanaged.Take(6)) + (unmanaged.Count > 6 ? "…" : "")), top: 10, faint: true));

        var actions = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
        bool inGame = DeadlockMods.InGame();
        var apply = new Button { Style = Res<Style>(inGame ? "GhostButton" : "PrimaryButton"), Content = Loc.T(inGame ? "In the game" : "Put in the game"), IsEnabled = !inGame, Margin = new Thickness(0, 0, 8, 0), MinWidth = 150 };
        apply.Click += (_, _) => ApplyMods();
        actions.Children.Add(apply);
        var add = new Button { Style = Res<Style>("GhostButton"), Content = Loc.T("Add from a file"), Margin = new Thickness(0, 0, 8, 0) };
        add.Click += (_, _) =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Filter = Loc.T("Deadlock mods") + " (*.zip;*.7z;*.rar;*.vpk)|*.zip;*.7z;*.rar;*.vpk" };
            if (dlg.ShowDialog() == true) AddFiles(dlg.FileNames);
        };
        actions.Children.Add(add);
        if (Directory.Exists(DeadlockMods.Addons ?? ""))
        {
            var open = new Button { Style = Res<Style>("GhostButton"), Content = Loc.T("Open the addons folder") };
            open.Click += (_, _) => { try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{DeadlockMods.Addons}\"") { UseShellExecute = true }); } catch { } };
            actions.Children.Add(open);
        }
        _mods.Children.Add(actions);
        if (!inGame && S.Mods.Count > 0)
            _mods.Children.Add(Text(DeadlockMods.GameRunning ? "Close Deadlock, then put your changes in the game: it reads mods when it starts." : "Your changes aren't in the game yet.", top: 8, warn: true));
        _mods.Children.Add(Text("Order matters: when two mods change the same thing, the one higher in the list wins. After a Deadlock update, Vanta puts back the line in gameinfo.gi that makes the game read mods.", top: 10, faint: true));

        AllowDrop = true;
        Drop -= OnDrop;
        Drop += OnDrop;
    }

    void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files) { e.Handled = true; AddFiles(files); }
    }

    async void AddFiles(IEnumerable<string> files)
    {
        var list = files.ToList();
        var (mod, err) = await Task.Run(() => DeadlockMods.Add(list, null));
        if (err != null) { MainWindow.Instance.Toast(Loc.T(err), ToastKind.Warning); return; }
        ApplyMods(Loc.F("Added {0}.", mod.Name));
    }

    async void ApplyMods(string done = null)
    {
        var err = await Task.Run(DeadlockMods.Apply);
        if (err != null) MainWindow.Instance.Toast(Loc.T(err), ToastKind.Info);
        else MainWindow.Instance.Toast(done ?? Loc.T("Mods are in the game. They load the next time Deadlock starts."));
        ShowMods();
        ShowBrowse();
    }

    UIElement ModRow(DlMod m, int index)
    {
        var S = DeadlockMods.S;
        var row = new Border { CornerRadius = new CornerRadius(12), Background = B("Surface2Brush"), Padding = new Thickness(10), Margin = new Thickness(0, 10, 0, 0) };
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var pic = new Border { Width = 96, Height = 54, CornerRadius = new CornerRadius(8), Background = B("SurfaceBrush"), Margin = new Thickness(0, 0, 14, 0) };
        var path = DeadlockMods.PicturePath(m);
        if (path != null && File.Exists(path)) pic.Background = new ImageBrush(LoadPic(path, 200)) { Stretch = Stretch.UniformToFill };
        g.Children.Add(pic);
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        info.Children.Add(new TextBlock { Text = m.Name, FontWeight = FontWeights.SemiBold, FontSize = 14, Foreground = B(m.Enabled ? "TextBrush" : "TextDimBrush"), TextTrimming = TextTrimming.CharacterEllipsis });
        var sub = new List<string>();
        if (m.Category.Length > 0) sub.Add(m.Category);
        if (m.Author.Length > 0) sub.Add(Loc.F("by {0}", m.Author));
        sub.Add(Format.Bytes(m.Bytes));
        info.Children.Add(new TextBlock { Text = string.Join(", ", sub), FontSize = 12, Foreground = B("TextDimBrush"), Margin = new Thickness(0, 2, 0, 0) });
        Grid.SetColumn(info, 1);
        g.Children.Add(info);
        var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var up = Small("Up", index > 0);
        up.Click += (_, _) => { S.Mods.RemoveAt(index); S.Mods.Insert(index - 1, m); TweakEngine.Save(); ShowMods(); };
        var down = Small("Down", index < S.Mods.Count - 1);
        down.Click += (_, _) => { S.Mods.RemoveAt(index); S.Mods.Insert(index + 1, m); TweakEngine.Save(); ShowMods(); };
        var remove = Small("Remove", true);
        remove.Click += async (_, _) =>
        {
            if (DeadlockMods.GameRunning) { MainWindow.Instance.Toast(Loc.T("Close Deadlock first: it reads mods when it starts."), ToastKind.Info); return; }
            var err = await Task.Run(() => DeadlockMods.Remove(m));
            if (err != null) MainWindow.Instance.Toast(Loc.T(err), ToastKind.Info);
            ShowMods();
            ShowBrowse();
        };
        var on = Switch(m.Enabled, v => { m.Enabled = v; TweakEngine.Save(); ShowMods(); });
        on.Margin = new Thickness(12, 0, 0, 0);
        tools.Children.Add(up);
        tools.Children.Add(down);
        tools.Children.Add(remove);
        tools.Children.Add(on);
        Grid.SetColumn(tools, 2);
        g.Children.Add(tools);
        row.Child = g;
        return row;
    }

    // ───────── GameBanana ─────────

    async Task LoadMods(bool reset)
    {
        if (_loadingMods) return;
        _loadingMods = true;
        if (reset) { _page = 1; _found.Clear(); }
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        ShowBrowse(loading: true);
        string error = null;
        try
        {
            var (mods, _) = await GameBanana.List(_sort, _page, _search, ct);
            foreach (var m in mods) if (!_found.Any(f => f.Id == m.Id)) _found.Add(m);
            _hasMore = mods.Count > 0;
        }
        catch (OperationCanceledException) { _loadingMods = false; return; }
        catch (Exception) { error = "GameBanana didn't answer. Check your connection and try again."; }
        _loadingMods = false;
        ShowBrowse(error: error);
    }

    bool _hasMore = true;

    void ShowBrowse(bool loading = false, string error = null)
    {
        _browse.Children.Clear();
        _browse.Children.Add(Text("From GameBanana, where Deadlock's modding community shares its work. Vanta downloads the mod, checks it arrived whole, and keeps a copy so turning it off and on never needs the internet.", top: 6));
        var bar = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var sorts = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        foreach (var (key, label) in GameBanana.Sorts)
        {
            var rb = new RadioButton { Style = Res<Style>("Chip"), Content = Loc.T(label), IsChecked = _search.Length == 0 && key == _sort, GroupName = "dlsort", Margin = new Thickness(0, 0, 6, 6) };
            rb.Checked += (_, _) => { if (_sort == key && _search.Length == 0) return; _sort = key; _search = ""; _ = LoadMods(true); };
            sorts.Children.Add(rb);
        }
        // A shortcut to the trooper (minion) mods: color-blind friendly colors, brighter wax and more.
        var troopers = new RadioButton { Style = Res<Style>("Chip"), Content = Loc.T("Trooper colors"), IsChecked = _search == "trooper", GroupName = "dlsort", Margin = new Thickness(0, 0, 6, 6) };
        troopers.Checked += (_, _) => { if (_search == "trooper") return; _search = "trooper"; _ = LoadMods(true); };
        sorts.Children.Add(troopers);
        bar.Children.Add(sorts);
        var box = new TextBox { Style = Res<Style>("SearchBox"), Text = _search == "trooper" ? "" : _search, Tag = Loc.T("Search mods, like a hero's name"), MinWidth = 220, MaxWidth = 320, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { _search = box.Text.Trim(); _ = LoadMods(true); } };
        Grid.SetColumn(box, 1);
        bar.Children.Add(box);
        _browse.Children.Add(bar);

        var S = DeadlockMods.S;
        var shown = _found.Where(m => S.ShowRated || !m.Rated).ToList();
        // Tiles fill the row: as many columns as fit at about 240 px each.
        var grid = new UniformGrid { Margin = new Thickness(0, 8, -14, 0), Columns = 4 };
        grid.SizeChanged += (_, e) => grid.Columns = Math.Max(1, (int)(e.NewSize.Width / 250));
        foreach (var m in shown) grid.Children.Add(Tile(m));
        _browse.Children.Add(grid);

        if (error != null) _browse.Children.Add(Text(error, top: 10, warn: true));
        else if (loading) _browse.Children.Add(Text("Loading…", top: 10, faint: true));
        else if (shown.Count == 0) _browse.Children.Add(Text(_search.Length > 0 ? "No mods match that search." : "No mods to show.", top: 10, faint: true));
        if (!loading && error == null && _hasMore && shown.Count > 0)
        {
            var more = new Button { Style = Res<Style>("GhostButton"), Content = Loc.T("Show more"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) };
            more.Click += (_, _) => { _page++; _ = LoadMods(false); };
            _browse.Children.Add(more);
        }
        var rated = new CheckBox { Content = Loc.T("Show mods marked for mature content"), IsChecked = S.ShowRated, Foreground = B("TextDimBrush"), Margin = new Thickness(0, 14, 0, 0) };
        rated.Click += (_, _) => { S.ShowRated = rated.IsChecked == true; TweakEngine.Save(); ShowBrowse(); };
        _browse.Children.Add(rated);
    }

    UIElement Tile(BananaMod m)
    {
        var have = DeadlockMods.S.Mods.FirstOrDefault(x => x.BananaId == m.Id);
        var card = new Border { Margin = new Thickness(0, 10, 14, 0), CornerRadius = new CornerRadius(12), Background = B("Surface2Brush"), ClipToBounds = true };
        var sp = new StackPanel();
        var pic = new Border { Height = 140, CornerRadius = new CornerRadius(12, 12, 0, 0), Background = B("SurfaceBrush") };
        _ = FillPicture(pic, m.PictureUrl);
        sp.Children.Add(pic);
        var text = new StackPanel { Margin = new Thickness(12, 10, 12, 12) };
        text.Children.Add(new TextBlock { Text = m.Name, FontWeight = FontWeights.SemiBold, FontSize = 13.5, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = B("TextBrush"), ToolTip = m.Name });
        var sub = string.Join(", ", new[] { m.SubCategory.Length > 0 ? m.SubCategory : m.Category, m.Author.Length > 0 ? Loc.F("by {0}", m.Author) : null }.Where(x => !string.IsNullOrEmpty(x)));
        text.Children.Add(new TextBlock { Text = sub, FontSize = 12, Foreground = B("TextDimBrush"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 10) });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        bool busy = _installing.Contains(m.Id);
        var install = new Button
        {
            Style = Res<Style>(have != null ? "GhostButton" : "PrimaryButton"),
            Content = Loc.T(busy ? "Installing…" : have != null ? "Installed" : "Install"),
            IsEnabled = !busy && have == null && DeadlockMods.Installed,
            MinWidth = 100,
        };
        install.Click += async (_, _) => await Install(m, install);
        buttons.Children.Add(install);
        var page = new Button { Style = Res<Style>("LinkButton"), Content = Loc.T("Page"), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        page.Click += (_, _) => { try { Process.Start(new ProcessStartInfo(m.ProfileUrl) { UseShellExecute = true }); } catch { } };
        buttons.Children.Add(page);
        text.Children.Add(buttons);
        sp.Children.Add(text);
        card.Child = sp;
        return card;
    }

    async Task FillPicture(Border target, string url)
    {
        try
        {
            var file = await GameBanana.Picture(url);
            if (file != null) target.Background = new ImageBrush(LoadPic(file, 480)) { Stretch = Stretch.UniformToFill };
        }
        catch { }
    }

    static BitmapImage LoadPic(string file, int width)
    {
        var b = new BitmapImage();
        b.BeginInit();
        b.UriSource = new Uri(file);
        b.DecodePixelWidth = width;
        b.CacheOption = BitmapCacheOption.OnLoad;
        b.EndInit();
        b.Freeze();
        return b;
    }

    async Task Install(BananaMod m, Button btn)
    {
        if (!DeadlockMods.S.ModsNoticeSeen)
        {
            var ok = MessageBox.Show(Window.GetWindow(this),
                Loc.T("Mods change Deadlock's files on your PC only. Valve hasn't published rules for mods, but Steam's terms let it close accounts that use mods for an unfair advantage. Mods that only change looks, sounds or the HUD are the safest. Ones that show what the game hides, like enemies through walls, are the riskiest.\n\nInstall this mod?"),
                Loc.T("Deadlock mods"), MessageBoxButton.YesNo, MessageBoxImage.Information, MessageBoxResult.Yes);
            if (ok != MessageBoxResult.Yes) return;
            DeadlockMods.S.ModsNoticeSeen = true;
        }
        _installing.Add(m.Id);
        btn.IsEnabled = false;
        string tmp = null;
        try
        {
            var files = await GameBanana.Files(m.Id);
            var file = files.Where(f => f.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || f.Name.EndsWith(".7z", StringComparison.OrdinalIgnoreCase)
                                     || f.Name.EndsWith(".rar", StringComparison.OrdinalIgnoreCase) || f.Name.EndsWith(".vpk", StringComparison.OrdinalIgnoreCase))
                            .OrderByDescending(f => f.Added).FirstOrDefault();
            if (file == null) { MainWindow.Instance.Toast(Loc.T("This mod has no download Vanta can install. Open its page to see how it's installed."), ToastKind.Info); return; }
            tmp = System.IO.Path.Combine(DeadlockMods.Root, "downloads", file.Id + "-" + System.IO.Path.GetFileName(file.Name));
            var progress = new Progress<double>(p => btn.Content = Loc.F("Downloading {0}%", Math.Round(p * 100)));
            await GameBanana.Download(file, tmp, progress, CancellationToken.None);
            btn.Content = Loc.T("Installing…");
            var info = new DlMod { BananaId = m.Id, Name = m.Name, Category = m.SubCategory.Length > 0 ? m.SubCategory : m.Category, Author = m.Author, Version = file.Added };
            var (mod, err) = await Task.Run(() => DeadlockMods.Add(new[] { tmp }, info));
            if (err != null) { MainWindow.Instance.Toast(Loc.T(err), ToastKind.Warning); return; }
            try
            {
                var pic = await GameBanana.Picture(m.PictureUrl);
                if (pic != null)
                {
                    var dest = System.IO.Path.Combine(DeadlockMods.Store, mod.Id, "picture" + System.IO.Path.GetExtension(pic));
                    File.Copy(pic, dest, true);
                    mod.Picture = System.IO.Path.GetFileName(dest);
                    TweakEngine.Save();
                }
            }
            catch { }
            ApplyMods(Loc.F("Installed {0}. It loads the next time Deadlock starts.", m.Name));
        }
        catch (Exception ex) { MainWindow.Instance.Toast(Loc.T(ex is InvalidOperationException ? ex.Message : "The download didn't finish. Check your connection and try again."), ToastKind.Warning); }
        finally
        {
            _installing.Remove(m.Id);
            if (tmp != null) DeadlockMods.DropDownload(tmp);
            ShowBrowse();
        }
    }

    // ───────── macros ─────────

    /// <summary>A ready-made macro: its steps, written as text so the page can show them ("Shift, 90 ms, Space").</summary>
    record Preset(string Name, string Blurb, MacroStep[] Steps, string Mode = "once");

    const int KShift = 0xA0, KCtrl = 0xA2, KSpace = 0x20, KMelee = 0x51;
    static MacroStep Tap(int k) => new() { Do = "tap", Key = k };
    static MacroStep Down(int k) => new() { Do = "down", Key = k };
    static MacroStep Up(int k) => new() { Do = "up", Key = k };
    static MacroStep Wait(int ms) => new() { Do = "wait", Ms = ms };

    // Movement tech on Deadlock's default keys (Shift dash, Space jump, Ctrl crouch and slide, Q melee), timed from the
    // community movement guides for the October 2026 update. Each one is a normal macro: change keys or timing in Macros.
    static readonly Preset[] Presets =
    {
        // The dash jump window opens 0.3 s into the dash and stays open 0.25 s; 400 ms lands in the middle of it.
        new("Dash jump", "The long leap that starts every rotation: dashes, then jumps in the middle of the window where your stamina bars turn blue (it opens 0.3 seconds into the dash). 2 stamina. If you only dash, try a slightly shorter or longer wait in Macros: a miss locks you out until the next dash.",
            new[] { Tap(KShift), Wait(400), Tap(KSpace) }),
        // Hold to hop: crouch stays held and jump is pressed once per hop. A slide hop costs no stamina; only a jump
        // pressed while still in the air would (that's a double jump), so the gap is longer than a hop's airtime.
        new("Bunny hop (hold)", "Hold the key to slide hop: Vanta keeps crouch held and jumps once per hop, so you land straight back into a slide. Slide hops cost no stamina. The gap between jumps is longer than a hop in the air, so it shouldn't double jump on flat ground. Start it out of a dash jump or a dash slide, since a slide needs speed, and let go before you drop off a ledge. Try it in the Sandbox first: if it double jumps, make the wait longer in Macros; if you slow down between hops, make it a little shorter.",
            new[] { Down(KCtrl), Tap(KSpace), Wait(800) }, "hold"),
        new("Dash slide", "Dashes and holds crouch, so the dash turns into a slide that keeps your speed while you shoot. 1 stamina.",
            new[] { Tap(KShift), Wait(40), Down(KCtrl), Wait(700), Up(KCtrl) }),
        new("Short dash", "Cuts a dash short with a quick crouch: a small sidestep to dodge a shot in lane without flying out of position. 1 stamina.",
            new[] { Tap(KShift), Wait(80), Tap(KCtrl) }),
        new("Down dash", "In the air, double-taps crouch to dash straight down: drop off a ledge or out of the sky fast. Half a stamina.",
            new[] { Tap(KCtrl), Wait(60), Tap(KCtrl) }),
        new("Instant air dash", "Jumps and dashes straight away, which skips the slowdown at the end of a ground dash. 1 stamina.",
            new[] { Tap(KSpace), Wait(30), Tap(KShift) }),
        new("Slide hop", "While sliding, jumps with crouch held so you land back in a slide and keep the speed. Free: no stamina. Works after a dash jump or a stored slide.",
            new[] { Down(KCtrl), Wait(40), Tap(KSpace), Wait(600), Up(KCtrl) }),
        new("Dash into heavy melee", "Dashes in and holds melee for the heavy lunge, to close the gap on a low enemy. 1 stamina, then melee's own cooldown.",
            new[] { Tap(KShift), Wait(60), Down(KMelee), Wait(450), Up(KMelee) }),
        new("Bunny hop", "Hold the key to keep slide hopping: crouch stays held and Vanta jumps each time you land, so you chain slides without spending stamina. Start it from a dash jump or a slide. Let go and crouch lets go too. If it jumps in the air (and spends your double jump), make the wait longer; if you skid on the ground between hops, make it shorter.",
            new[] { Down(KCtrl), Tap(KSpace), Wait(620) }, "hold"),
    };

    static string StepsText(MacroStep[] steps) => string.Join(", ", steps.Select(st => st.Do switch
    {
        "wait" => Loc.F("{0} ms", st.Ms),
        "down" => Loc.F("hold {0}", Keys.Display(st.Key)),
        "up" => Loc.F("let go of {0}", Keys.Display(st.Key)),
        _ => Keys.Display(st.Key),
    }));

    void ShowMacros()
    {
        _macros.Children.Clear();
        _macros.Children.Add(Text("Deadlock's movement tech on one key, timed for the current patch with its default keys (Shift dash, Space jump, Ctrl crouch, Q melee). Each one goes to Macros: pick the key that plays it, and change the keys or timing to fit you.", top: 6));
        foreach (var p in Presets)
        {
            var g = new Grid { Margin = new Thickness(0, 12, 0, 0) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = Loc.T(p.Name), FontWeight = FontWeights.SemiBold, FontSize = 14, Foreground = B("TextBrush") });
            sp.Children.Add(new TextBlock { Text = Loc.T(p.Blurb), FontSize = 12.5, Foreground = B("TextDimBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0), MaxWidth = 640, HorizontalAlignment = HorizontalAlignment.Left });
            sp.Children.Add(new TextBlock { Text = StepsText(p.Steps), FontSize = 12, Foreground = B("AccentBrush"), Margin = new Thickness(0, 4, 0, 0) });
            g.Children.Add(sp);
            var add = new Button { Style = Res<Style>("GhostButton"), Content = Loc.T("Add to Macros"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
            add.Click += (_, _) => AddPreset(p);
            Grid.SetColumn(add, 1);
            g.Children.Add(add);
            _macros.Children.Add(g);
        }
        _macros.Children.Add(Text("Valve hasn't said Deadlock bans macros, but it has banned keyboard automation in Counter-Strike 2. You take that risk; Vanta doesn't hide them from the game.", top: 14, warn: true));
    }

    void AddPreset(Preset p)
    {
        // Fresh copies, so editing the macro never changes the preset.
        var steps = p.Steps.Select(st => new MacroStep { Do = st.Do, Key = st.Key, Ms = st.Ms }).ToList();
        var m = new MacroDef { Name = Loc.T(p.Name), Kind = "sequence", Mode = p.Mode, Speed = "fast", Where = "app", App = "deadlock", Steps = steps, StepByStep = true };
        lock (MacroService.Gate) MacroService.List.Add(m);
        MacroService.Save();
        MainWindow.Instance.Navigate("macros", m.Id);
    }

    // ───────── small builders ─────────

    TextBlock Text(string s, double top = 0, bool faint = false, bool warn = false) => new()
    {
        Text = Loc.T(s), TextWrapping = TextWrapping.Wrap, FontSize = faint ? 12 : 13, MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left,
        Foreground = B(warn ? "WarnBrush" : faint ? "TextFaintBrush" : "TextDimBrush"), Margin = new Thickness(0, top, 0, 0), LineHeight = 19,
    };

    CheckBox Switch(bool on, Action<bool> changed)
    {
        var c = new CheckBox { Style = Res<Style>("Switch"), IsChecked = on, VerticalAlignment = VerticalAlignment.Center };
        c.Click += (_, _) => changed(c.IsChecked == true);
        return c;
    }

    Button Small(string label, bool enabled)
    {
        var b = new Button { Style = Res<Style>("GhostButton"), Content = Loc.T(label), IsEnabled = enabled, Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(10, 4, 10, 4), FontSize = 12 };
        return b;
    }

    UIElement Row(string title, string blurb, UIElement control)
    {
        var g = new Grid { Margin = new Thickness(0, 16, 0, 0) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var sp = new StackPanel { Margin = new Thickness(0, 0, 24, 0) };
        sp.Children.Add(new TextBlock { Text = Loc.T(title), FontWeight = FontWeights.SemiBold, FontSize = 14, Foreground = B("TextBrush") });
        sp.Children.Add(new TextBlock { Text = Loc.T(blurb), FontSize = 12.5, Foreground = B("TextDimBrush"), TextWrapping = TextWrapping.Wrap, MaxWidth = 620, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 0) });
        if (control is WrapPanel or StackPanel)
        {
            var stack = new StackPanel();
            stack.Children.Add(sp);
            ((FrameworkElement)control).Margin = new Thickness(0, 8, 0, 0);
            stack.Children.Add(control);
            return stack;
        }
        g.Children.Add(sp);
        Grid.SetColumn(control, 1);
        g.Children.Add(control);
        return g;
    }
}
