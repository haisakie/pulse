using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Pulse.Core;
using Pulse.Core.Games.Live;
using Pulse.Core.Games.Valorant;

namespace Pulse.Ui;

/// <summary>
/// The VALORANT companion: a plain window for your second screen (never drawn over the game). In agent select it shows
/// your best agents for the map; during the match, your usual numbers on that map and agent; after it, how it went
/// round by round. Everything comes from your own matches. Nothing about other players is shown or looked up.
/// </summary>
public static class ValorantCompanion
{
    static Window _w;
    static StackPanel _body;
    static TextBlock _state;
    static Border _stateDot;
    static bool _autoOpened;
    static ValorantPregame.Info _pregame;
    static VMatch _last;
    static System.Windows.Threading.DispatcherTimer _tick;

    static CoachState CS => TweakEngine.State.Coach ??= new CoachState();
    static Brush Res(string k) => (Brush)Application.Current.FindResource(k);

    public static bool IsOpen => _w != null;

    /// <summary>Opens the window (or brings it forward). <paramref name="auto"/>: opened because VALORANT started.</summary>
    public static void Open(bool auto = false)
    {
        var app = Application.Current;
        if (app == null) return;
        if (!app.Dispatcher.CheckAccess()) { app.Dispatcher.BeginInvoke(() => Open(auto)); return; }
        if (_w != null) { if (!auto) { _w.Activate(); } return; }
        _autoOpened = auto;
        _w = new Window
        {
            Title = "Vanta · VALORANT", Width = 400, Height = 720, MinWidth = 340, MinHeight = 420,
            Background = Res("BgBrush"), Foreground = Res("TextBrush"), FontFamily = (FontFamily)app.FindResource("UiFont"),
            ShowActivated = !auto, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = true,
            Icon = app.MainWindow?.Icon,
        };
        var root = new DockPanel { Margin = new Thickness(22, 18, 22, 18) };
        // Header: what VALORANT is doing.
        var head = new Grid { Margin = new Thickness(0, 0, 0, 16) };
        head.Children.Add(new TextBlock { Text = "VALORANT", FontFamily = (FontFamily)app.FindResource("DisplayFont"), FontSize = 18, FontWeight = FontWeights.Bold });
        var st = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        _stateDot = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = Res("TextFaintBrush"), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        _state = new TextBlock { FontSize = 12.5, Foreground = Res("TextDimBrush"), VerticalAlignment = VerticalAlignment.Center };
        st.Children.Add(_stateDot); st.Children.Add(_state);
        head.Children.Add(st);
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);
        var foot = new TextBlock
        {
            Text = Loc.T("From your own matches only. Put this window on your second screen; it never draws over the game."),
            FontSize = 11, Foreground = Res("TextFaintBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0),
        };
        DockPanel.SetDock(foot, Dock.Bottom);
        root.Children.Add(foot);
        _body = new StackPanel();
        root.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _body });
        _w.Content = root;
        _w.SourceInitialized += (_, _) => PlaceOnSecondScreen(_w);
        _w.Closed += (_, _) => { _w = null; _tick?.Stop(); };
        _tick ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _tick.Tick -= Tick; _tick.Tick += Tick;
        _tick.Start();
        _last ??= AgentPicks.Mine().FirstOrDefault();
        Render();
        _w.Show();
    }

    /// <summary>VALORANT closed: a window that opened by itself closes too.</summary>
    public static void GameClosed()
    {
        Application.Current?.Dispatcher.BeginInvoke(() => { if (_w != null && _autoOpened) _w.Close(); _pregame = null; });
    }

    /// <summary>Agent select started: read the map, then show your picks.</summary>
    public static async void AgentSelect()
    {
        var info = await ValorantPregame.Load();
        if (info == null) return;
        _pregame = info;
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (_w != null) Render();
            if (CS.AgentTips) Tip(info);
        });
    }

    /// <summary>A match was saved (it ended): the recap shows.</summary>
    public static void MatchEnded(VMatch m)
    {
        Application.Current?.Dispatcher.BeginInvoke(() => { _last = m; _pregame = null; if (_w != null) Render(); });
    }

    /// <summary>The popup in agent select: your best agent for the map in one line.</summary>
    static void Tip(ValorantPregame.Info info)
    {
        if (string.IsNullOrEmpty(info.Map)) return;
        var picks = AgentPicks.For(AgentPicks.Mine(), info.Map, take: 2);
        if (picks.Count == 0) return;
        var best = picks[0];
        string detail = best.LineFor(info.Map) + (picks.Count > 1 ? "\n" + Loc.F("Then {0}: {1}", picks[1].Agent, picks[1].LineFor(info.Map)) : "");
        ClipToast.Show(Loc.F("{0}: your best is {1}", info.Map, best.Agent), detail, ClipToast.Kind.Ok);
    }

    static string _shownState;

    static void Tick(object sender, EventArgs e)
    {
        var now = ValorantMatches.Running() ? ValorantMatches.State ?? "MENUS" : "OFF";
        if (now == _shownState) return;
        if (now != "PREGAME" && _shownState == "PREGAME" && now != "INGAME") _pregame = null;
        Render();
    }

    // ───────── What it shows ─────────

    static void Render()
    {
        if (_w == null) return;
        var state = ValorantMatches.Running() ? ValorantMatches.State ?? "MENUS" : "OFF";
        _shownState = state;
        (string label, string brush) = state switch
        {
            "PREGAME" => (Loc.T("Agent select"), "AccentBrush"),
            "INGAME" => (Loc.T("In a match"), "GoodBrush"),
            "OFF" => (Loc.T("VALORANT isn't running"), "TextFaintBrush"),
            _ => (Loc.T("In the menus"), "TextDimBrush"),
        };
        _state.Text = label;
        _stateDot.Background = Res(brush);

        _body.Children.Clear();
        var mine = AgentPicks.Mine();
        if (mine.Count == 0)
        {
            _body.Children.Add(Para(Loc.T("No matches yet. Open the VALORANT page in Vanta and press \"Get my recent matches\" (with VALORANT or the Riot Client open), or just play: each match is added when it ends.")));
            return;
        }
        string map = _pregame?.Map;
        if ((state == "PREGAME" || state == "INGAME") && !string.IsNullOrEmpty(map)) MapSection(mine, map, _pregame.MyAgent);
        Today(mine);
        if (_last != null) LastMatch(_last);
        Fade(_body);
    }

    static void MapSection(List<VMatch> mine, string map, string agent)
    {
        _body.Children.Add(Kicker(map.ToUpperInvariant()));
        var (games, win, acs) = AgentPicks.OnMap(mine, map);
        _body.Children.Add(Big(games == 0 ? Loc.T("New map for you") : Loc.F("{0:0}% won here", win)));
        _body.Children.Add(Para(games == 0 ? Loc.T("No saved matches on this map yet.") : Loc.F("{0} games on {1} · {2:0} ACS on average", games, map, acs)));
        var picks = AgentPicks.For(mine, map, take: 3);
        if (picks.Count > 0)
        {
            _body.Children.Add(Kicker(Loc.T("YOUR BEST AGENTS HERE"), 18));
            int i = 1;
            foreach (var p in picks) _body.Children.Add(Row($"{i++}. {p.Agent}" + (p.Agent == agent ? "  ✓" : ""), p.LineFor(map), p.Agent == agent));
        }
        // During the match: what "a normal game" is for you on this agent, to measure tonight against.
        if (!string.IsNullOrEmpty(agent))
        {
            var on = mine.Where(m => m.MyAgent == agent).ToList();
            if (on.Count >= 2)
            {
                var t = on.Select(m => Analysis.Totals(m, m.Me)).ToList();
                int k = on.Sum(m => m.MeP?.Kills ?? 0), d = on.Sum(m => m.MeP?.Deaths ?? 0);
                _body.Children.Add(Kicker(Loc.F("YOUR USUAL GAME ON {0}", agent.ToUpperInvariant()), 18));
                _body.Children.Add(Para(Loc.F("{0:0} ACS · {1:0.00} K/D · {2:0} ADR · {3:0}% headshots, over {4} games", t.Average(x => x.Acs), d == 0 ? k : (double)k / d, t.Average(x => x.Adr), t.Where(x => !double.IsNaN(x.HeadshotPct)).Select(x => x.HeadshotPct).DefaultIfEmpty(0).Average(), on.Count)));
            }
        }
        _body.Children.Add(Rule());
    }

    /// <summary>Today's session: wins and losses, and how you've played.</summary>
    static void Today(List<VMatch> mine)
    {
        var today = mine.Where(m => m.StartUtc.ToLocalTime().Date == DateTime.Today).ToList();
        _body.Children.Add(Kicker(Loc.T("TODAY")));
        if (today.Count == 0) { _body.Children.Add(Para(Loc.T("No matches yet today."))); _body.Children.Add(Rule()); return; }
        int w = today.Count(m => m.Won), l = today.Count(m => m.Outcome(m.MyTeam) < 0);
        _body.Children.Add(Big(Loc.F("{0} W · {1} L", w, l)));
        int k = today.Sum(m => m.MeP?.Kills ?? 0), d = today.Sum(m => m.MeP?.Deaths ?? 0);
        _body.Children.Add(Para(Loc.F("{0} matches · {1:0} ACS · {2:0.00} K/D", today.Count, today.Average(m => Analysis.Totals(m, m.Me).Acs), d == 0 ? k : (double)k / d)));
        _body.Children.Add(Rule());
    }

    /// <summary>The last match: result, your line, the one thing that mattered, and each round as a square.</summary>
    static void LastMatch(VMatch m)
    {
        var s = PostMatch.For(m);
        if (s == null) return;
        _body.Children.Add(Kicker(Loc.F("LAST MATCH · {0} · {1}", m.Map.ToUpperInvariant(), s.Agent.ToUpperInvariant())));
        string result = s.Result > 0 ? Loc.T("Won") : s.Result < 0 ? Loc.T("Lost") : Loc.T("Draw");
        var big = Big($"{result} {s.Us}–{s.Them}");
        big.Foreground = Res(s.Result > 0 ? "GoodBrush" : s.Result < 0 ? "BadBrush" : "TextBrush");
        _body.Children.Add(big);
        _body.Children.Add(Para(Loc.F("{0}/{1}/{2} · {3:0} ACS · {4:0} ADR · {5:0}% headshots · #{6} on the scoreboard", s.Kills, s.Deaths, s.Assists, s.Acs, s.Adr, double.IsNaN(s.HsPct) ? 0 : s.HsPct, s.Place)));
        if (s.Main != null) _body.Children.Add(Para(Loc.F(s.Main.Format, s.Main.Args), s.Main.Problem ? "WarnBrush" : "GoodBrush"));
        _body.Children.Add(Kicker(Loc.T("ROUND BY ROUND"), 16));
        _body.Children.Add(RoundStrip(m));
        _body.Children.Add(Para(Loc.T("Each square is a round: filled if your team won it, the number is your kills."), "TextFaintBrush", 11));
    }

    static FrameworkElement RoundStrip(VMatch m)
    {
        var wrap = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        var team = m.MyTeam;
        foreach (var r in m.Rounds.Where(r => r.Result != "Surrendered"))
        {
            bool won = r.Winner == team;
            int kills = m.Kills.Count(k => k.Round == r.N && k.Killer == m.Me);
            bool died = m.Kills.Any(k => k.Round == r.N && k.Victim == m.Me);
            var sq = new Border
            {
                Width = 26, Height = 26, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 4, 4),
                Background = won ? Res("AccentBrush") : Brushes.Transparent, BorderThickness = new Thickness(1.2),
                BorderBrush = won ? Res("AccentBrush") : Res("BorderBrush"),
                ToolTip = Loc.F("Round {0}: {1} · {2} kills{3}", r.N + 1, won ? Loc.T("won") : Loc.T("lost"), kills, died ? " · " + Loc.T("you died") : ""),
                Child = new TextBlock
                {
                    Text = kills > 0 ? kills.ToString() : "", FontSize = 11.5, FontWeight = FontWeights.Bold,
                    Foreground = won ? Brushes.White : Res("TextBrush"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                },
            };
            wrap.Children.Add(sq);
        }
        return wrap;
    }

    // ───────── Pieces ─────────

    static TextBlock Kicker(string t, double top = 0) => new() { Text = t, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Res("TextDimBrush"), Margin = new Thickness(0, top, 0, 8) };
    static TextBlock Big(string t) => new() { Text = t, FontFamily = (FontFamily)Application.Current.FindResource("DisplayFont"), FontSize = 30, FontWeight = FontWeights.ExtraBold, TextWrapping = TextWrapping.Wrap };
    static TextBlock Para(string t, string brush = "TextDimBrush", double size = 13) => new() { Text = t, FontSize = size, Foreground = Res(brush), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), LineHeight = size * 1.45 };
    static Border Rule() => new() { Height = 1, Background = Res("BorderBrush"), Margin = new Thickness(0, 18, 0, 18) };

    static FrameworkElement Row(string title, string line, bool on)
    {
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Res(on ? "AccentBrush" : "TextBrush") });
        sp.Children.Add(new TextBlock { Text = line, FontSize = 12, Foreground = Res("TextDimBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        return new Border { BorderBrush = Res("BorderBrush"), BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 9, 0, 9), Child = sp };
    }

    static void Fade(UIElement e)
    {
        if (!Motion.Enabled) return;
        e.BeginAnimation(UIElement.OpacityProperty, Motion.FromTo(0, 1, 260, Motion.Out));
    }

    // ───────── Second screen ─────────

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }
    delegate bool MonitorEnum(IntPtr monitor, IntPtr hdc, ref RECT rect, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnum cb, IntPtr data);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    /// <summary>On a screen that isn't the main one (where the game runs), top left of its work area; else the main screen's right edge.</summary>
    static void PlaceOnSecondScreen(Window w)
    {
        RECT? second = null;
        try
        {
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr mon, IntPtr hdc, ref RECT rc, IntPtr data) =>
            {
                var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                if (GetMonitorInfo(mon, ref mi) && (mi.dwFlags & 1) == 0) { second = mi.rcWork; return false; }
                return true;
            }, IntPtr.Zero);
        }
        catch { }
        var hwnd = new WindowInteropHelper(w).Handle;
        if (second is { } r)
        {
            SetWindowPos(hwnd, IntPtr.Zero, r.Left + 40, r.Top + 40, 0, 0, 0x0001 | 0x0004 | 0x0010);   // no size, no z-order, no activate
            return;
        }
        var area = SystemParameters.WorkArea;
        w.Left = area.Right - w.Width - 24;
        w.Top = area.Top + 24;
    }
}
