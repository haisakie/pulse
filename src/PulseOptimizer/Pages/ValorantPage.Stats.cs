using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Pulse.Core;
using Pulse.Core.Games;
using Pulse.Core.Games.Valorant;
using Pulse.Ui;

namespace Pulse.Pages;

/// <summary>
/// Stats: your own VALORANT numbers from the matches saved on this PC. Your form, a bar for each recent match, your
/// agents and maps, and each match round by round. Nobody else is looked up, ranked or named.
/// </summary>
public partial class ValorantPage
{
    string _statsOpen;   // the match opened round by round

    void BuildStats()
    {
        var mine = CoachMatches();
        Root.Children.Add(StatsHeader(mine));
        Root.Children.Add(WhilePlayingCard());
        if (mine.Count == 0) { AutoDownload(); return; }

        var last = mine.Take(20).ToList();
        Root.Children.Add(FormCard(last));
        Root.Children.Add(TrendCard(last));
        Root.Children.Add(AgentsAndMapsCard(mine));
        Root.Children.Add(RecentCard(mine.Take(15).ToList()));
        AutoDownload();
    }

    FrameworkElement StatsHeader(List<VMatch> mine)
    {
        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition());
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel();
        left.Children.Add(Heading("Your stats"));
        left.Children.Add(Dim(mine.Count == 0
            ? Loc.T("Your form, agents, maps and every match round by round, from your own matches. Open VALORANT or the Riot Client and get your recent matches to start.")
            : Loc.F("Your last {0} matches in Competitive, Unrated, Premier and Swiftplay. Only your own matches, only on this PC.", mine.Count), 12.5, 4));
        top.Children.Add(left);
        var get = Btn(_downloading ? "Downloading…" : "Get my recent matches", mine.Count < 3);
        get.IsEnabled = !_downloading;
        get.VerticalAlignment = VerticalAlignment.Top;
        get.Margin = new Thickness(16, 0, 0, 0);
        get.Click += async (_, _) => await Download(true);
        Grid.SetColumn(get, 1);
        top.Children.Add(get);
        var sp = new StackPanel();
        sp.Children.Add(top);
        _downloadLabel = Faint(_downloadText ?? "", 11.5, 8);
        _downloadLabel.Visibility = _downloadText != null ? Visibility.Visible : Visibility.Collapsed;
        sp.Children.Add(_downloadLabel);
        return Card(sp);
    }

    /// <summary>The agent-select popup, and the companion window for a second screen.</summary>
    FrameworkElement WhilePlayingCard()
    {
        var sp = new StackPanel();
        sp.Children.Add(Heading("While you play"));
        sp.Children.Add(Switch("Your best agents in agent select",
            "A popup with the agents you win most with on that map, from your own matches.", CS.AgentTips, v => CS.AgentTips = v));
        sp.Children.Add(Switch("Open the companion window when VALORANT starts",
            "A window for your second screen: your picks in agent select, your usual game on that map during the match, and the match round by round after. It never draws over the game.", CS.Companion, v => CS.Companion = v));
        var open = Btn("Open the companion window");
        open.HorizontalAlignment = HorizontalAlignment.Left;
        open.Margin = new Thickness(0, 12, 0, 0);
        open.Click += (_, _) => ValorantCompanion.Open();
        sp.Children.Add(open);
        return Card(sp);
    }

    FrameworkElement Switch(string title, string text, bool on, Action<bool> set)
    {
        var g = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var words = new StackPanel();
        words.Children.Add(new TextBlock { Text = Loc.T(title), FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = Res("TextBrush") });
        words.Children.Add(Dim(Loc.T(text), 12, 2));
        g.Children.Add(words);
        var box = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = on, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
        box.Click += (_, _) => { set(box.IsChecked == true); TweakEngine.Save(); };
        Grid.SetColumn(box, 1);
        g.Children.Add(box);
        return g;
    }

    /// <summary>The headline numbers over your last 20, and whether you're trending up or down.</summary>
    FrameworkElement FormCard(List<VMatch> last)
    {
        var t = Analysis.Mine(last);
        var sp = new StackPanel();
        sp.Children.Add(Label(Loc.F("Last {0} matches", last.Count)));
        var row = new WrapPanel();
        void Stat(string value, string label, Brush brush = null)
        {
            var b = new StackPanel { Margin = new Thickness(0, 4, 44, 6) };
            b.Children.Add(new TextBlock { Text = value, FontFamily = (FontFamily)FindResource("DisplayFont"), FontSize = 26, FontWeight = FontWeights.Bold, Foreground = brush ?? Res("TextBrush") });
            b.Children.Add(new TextBlock { Text = Loc.T(label), FontSize = 12, Foreground = Res("TextDimBrush"), Margin = new Thickness(0, 2, 0, 0) });
            row.Children.Add(b);
        }
        Stat($"{t.WinPct:0}%", "Won", Res(t.WinPct >= 50 ? "GoodBrush" : "TextBrush"));
        Stat(t.KdRatio.ToString("0.00", CultureInfo.CurrentCulture), "K/D");
        Stat($"{t.Acs:0}", "Combat score (ACS)");
        Stat($"{t.Adr:0}", "Damage a round (ADR)");
        Stat(double.IsNaN(t.HeadshotPct) ? "–" : $"{t.HeadshotPct:0}%", "Headshots");
        Stat(double.IsNaN(t.KastPct) ? "–" : $"{t.KastPct:0}%", "KAST");
        sp.Children.Add(row);
        // Last 10 against the 10 before.
        if (last.Count >= 12)
        {
            var now = Analysis.Mine(last.Take(10));
            var before = Analysis.Mine(last.Skip(10).Take(10));
            double dAcs = now.Acs - before.Acs, dWin = now.WinPct - before.WinPct;
            string Signed(double v, string f) => (v >= 0 ? "+" : "−") + Math.Abs(v).ToString(f, CultureInfo.CurrentCulture);
            sp.Children.Add(Dim(Loc.F("Your last 10 against the 10 before: {0} ACS, {1} points of win rate, {2} K/D.",
                Signed(dAcs, "0"), Signed(dWin, "0"), Signed(now.KdRatio - before.KdRatio, "0.00")), 12.5, 8));
        }
        return Card(sp);
    }

    /// <summary>A bar for each match (oldest on the left): its height is your combat score, its color the result.</summary>
    FrameworkElement TrendCard(List<VMatch> last)
    {
        var sp = new StackPanel();
        sp.Children.Add(Label("Match by match"));
        var ordered = last.AsEnumerable().Reverse().ToList();
        var acs = ordered.Select(m => Analysis.Totals(m, m.Me).Acs).Select(v => double.IsNaN(v) ? 0 : v).ToList();
        double max = Math.Max(300, acs.DefaultIfEmpty(0).Max());
        var bars = new Grid { Height = 120 };
        for (int i = 0; i < ordered.Count; i++)
        {
            bars.ColumnDefinitions.Add(new ColumnDefinition());
            var m = ordered[i];
            int r = m.Outcome(m.MyTeam);
            var bar = new Border
            {
                Height = Math.Max(3, 112 * acs[i] / max), VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(3, 0, 3, 0),
                CornerRadius = new CornerRadius(3, 3, 0, 0), Background = Res(r > 0 ? "AccentBrush" : "Surface2Brush"),
                BorderBrush = Res(r > 0 ? "AccentBrush" : "BorderBrush"), BorderThickness = new Thickness(1),
                ToolTip = Loc.F("{0} · {1} · {2} · {3:0} ACS", m.StartUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture), m.Map, m.MyAgent, acs[i]) + " · " + Loc.T(r > 0 ? "Won" : r < 0 ? "Lost" : "Draw"),
                Cursor = Cursors.Hand,
                RenderTransformOrigin = new Point(0.5, 1), RenderTransform = new ScaleTransform(1, 0),
            };
            var id = m.Id;
            bar.MouseLeftButtonUp += (_, _) => { _statsOpen = id; Build(); };
            ((ScaleTransform)bar.RenderTransform).BeginAnimation(ScaleTransform.ScaleYProperty, Motion.To(1, 520, Motion.Glide, 60 + i * 18));
            Grid.SetColumn(bar, i);
            bars.Children.Add(bar);
        }
        // The 200 ACS line: about an average game.
        bars.Children.Add(new Border { Height = 1, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 112 * 200 / max), Background = Res("TextFaintBrush"), Opacity = 0.5, IsHitTestVisible = false }.Also(b => Grid.SetColumnSpan(b, Math.Max(1, ordered.Count))));
        sp.Children.Add(bars);
        sp.Children.Add(Faint(Loc.T("Filled bars are wins. Taller is a higher combat score; the line is 200, about an average game. Click a bar to see that match."), 11.5, 10));
        return Card(sp);
    }

    /// <summary>Your agents and your maps side by side: games, win rate, ACS.</summary>
    FrameworkElement AgentsAndMapsCard(List<VMatch> mine)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        g.ColumnDefinitions.Add(new ColumnDefinition());

        var agents = new StackPanel();
        agents.Children.Add(Label("Your agents"));
        foreach (var a in mine.Where(m => m.MyAgent.Length > 0).GroupBy(m => m.MyAgent).OrderByDescending(x => x.Count()).Take(8))
        {
            var t = Analysis.Mine(a);
            agents.Children.Add(Line(MatchArt.AgentIcon(a.Key), a.Key, Loc.F("{0} games", t.Matches), $"{t.WinPct:0}%", $"{t.Acs:0} ACS · {t.KdRatio.ToString("0.00", CultureInfo.CurrentCulture)} K/D"));
        }
        g.Children.Add(agents);

        var maps = new StackPanel();
        maps.Children.Add(Label("Your maps"));
        foreach (var m in mine.Where(m => m.Map.Length > 0).GroupBy(m => m.Map).OrderByDescending(x => x.Count()).Take(8))
        {
            var t = Analysis.Mine(m);
            var best = AgentPicks.For(mine, m.Key, take: 1).FirstOrDefault();
            maps.Children.Add(Line(null, m.Key, best != null ? Loc.F("{0} games · best on {1}", t.Matches, best.Agent) : Loc.F("{0} games", t.Matches), $"{t.WinPct:0}%", $"{t.Acs:0} ACS"));
        }
        Grid.SetColumn(maps, 2);
        g.Children.Add(maps);
        return Card(g);
    }

    FrameworkElement Line(ImageSource icon, string name, string sub, string big, string right)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(icon != null ? 40 : 0) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (icon != null) g.Children.Add(new Image { Source = icon, Width = 30, Height = 30, HorizontalAlignment = HorizontalAlignment.Left }.Also(i => RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality)));
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(new TextBlock { Text = name, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Res("TextBrush") });
        words.Children.Add(new TextBlock { Text = sub, FontSize = 11.5, Foreground = Res("TextFaintBrush") });
        Grid.SetColumn(words, 1); g.Children.Add(words);
        var nums = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        nums.Children.Add(new TextBlock { Text = big, FontSize = 15, FontWeight = FontWeights.Bold, Foreground = Res("TextBrush"), HorizontalAlignment = HorizontalAlignment.Right });
        nums.Children.Add(new TextBlock { Text = right, FontSize = 11.5, Foreground = Res("TextDimBrush"), HorizontalAlignment = HorizontalAlignment.Right });
        Grid.SetColumn(nums, 2); g.Children.Add(nums);
        return new Border { BorderBrush = Res("BorderBrush"), BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 8, 0, 8), Child = g };
    }

    /// <summary>Your recent matches; click one to see it round by round.</summary>
    FrameworkElement RecentCard(List<VMatch> recent)
    {
        var sp = new StackPanel();
        sp.Children.Add(Label("Recent matches"));
        foreach (var m in recent)
        {
            var s = PostMatch.For(m);
            if (s == null) continue;
            bool open = _statsOpen == m.Id;
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            if (MatchArt.AgentIcon(s.Agent) is { } ai) g.Children.Add(new Image { Source = ai, Width = 34, Height = 34, HorizontalAlignment = HorizontalAlignment.Left }.Also(i => RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality)));
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(new TextBlock { Text = $"{m.Map} · {s.Agent}", FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Res("TextBrush") });
            words.Children.Add(new TextBlock
            {
                Text = Loc.F("{0}/{1}/{2} · {3:0} ACS · {4:0} ADR · {5}", s.Kills, s.Deaths, s.Assists, s.Acs, s.Adr, m.StartUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)),
                FontSize = 11.5, Foreground = Res("TextDimBrush"),
            });
            Grid.SetColumn(words, 1); g.Children.Add(words);
            var result = new TextBlock
            {
                Text = $"{(s.Result > 0 ? Loc.T("Won") : s.Result < 0 ? Loc.T("Lost") : Loc.T("Draw"))} {s.Us}–{s.Them}",
                FontSize = 15, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center,
                Foreground = Res(s.Result > 0 ? "GoodBrush" : s.Result < 0 ? "BadBrush" : "TextBrush"),
            };
            Grid.SetColumn(result, 2); g.Children.Add(result);
            var body = new StackPanel();
            body.Children.Add(g);
            if (open) body.Children.Add(MatchDetail(m, s));
            var row = new Border
            {
                BorderBrush = Res("BorderBrush"), BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(6, 9, 6, 9), Child = body,
                Background = open ? Res("Surface2Brush") : Brushes.Transparent, CornerRadius = new CornerRadius(6), Cursor = Cursors.Hand,
            };
            var id = m.Id;
            row.MouseLeftButtonUp += (_, e) => { if (e.OriginalSource is FrameworkElement fe && fe.Tag as string == "keep") return; _statsOpen = open ? null : id; Build(); };
            sp.Children.Add(row);
        }
        return Card(sp);
    }

    /// <summary>One match opened: the thing that mattered most, then each round with your kills and the money.</summary>
    FrameworkElement MatchDetail(VMatch m, PostMatch.Summary s)
    {
        var sp = new StackPanel { Margin = new Thickness(44, 12, 0, 4) };
        if (s.Main != null) sp.Children.Add(new TextBlock { Text = Loc.F(s.Main.Format, s.Main.Args), FontSize = 13, TextWrapping = TextWrapping.Wrap, Foreground = Res(s.Main.Problem ? "WarnBrush" : "GoodBrush"), Margin = new Thickness(0, 0, 0, 10) });
        var team = m.MyTeam;
        var head = new Grid { Margin = new Thickness(0, 0, 0, 4) };
        string[] cols = { "Round", "Result", "Side", "Your kills", "You", "Your loadout" };
        double[] widths = { 60, 70, 80, 80, 90, 110 };
        Grid RowGrid() { var r = new Grid(); foreach (var w in widths) r.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) }); return r; }
        head = RowGrid();
        for (int i = 0; i < cols.Length; i++) { var t = new TextBlock { Text = Loc.T(cols[i]).ToUpper(CultureInfo.CurrentCulture), FontSize = 10, FontWeight = FontWeights.Bold, Foreground = Res("TextFaintBrush") }; Grid.SetColumn(t, i); head.Children.Add(t); }
        sp.Children.Add(head);
        foreach (var r in m.Rounds.Where(r => r.Result != "Surrendered"))
        {
            bool won = r.Winner == team;
            int kills = m.Kills.Count(k => k.Round == r.N && k.Killer == m.Me);
            bool died = m.Kills.Any(k => k.Round == r.N && k.Victim == m.Me);
            bool attack = m.Attackers(r.N) == team;
            int loadout = r.Eco.TryGetValue(m.Me, out var eco) ? eco.Loadout : -1;
            var line = RowGrid();
            line.Margin = new Thickness(0, 3, 0, 3);
            string[] cells =
            {
                (r.N + 1).ToString(CultureInfo.CurrentCulture),
                Loc.T(won ? "Won" : "Lost"),
                Loc.T(attack ? "Attack" : "Defense"),
                kills.ToString(CultureInfo.CurrentCulture),
                Loc.T(died ? "Died" : "Survived"),
                loadout >= 0 ? "¤ " + loadout.ToString("N0", CultureInfo.CurrentCulture) : "–",
            };
            for (int i = 0; i < cells.Length; i++)
            {
                var t = new TextBlock
                {
                    Text = cells[i], FontSize = 12.5,
                    Foreground = Res(i == 1 ? (won ? "GoodBrush" : "BadBrush") : i == 3 && kills >= 3 ? "AccentBrush" : "TextDimBrush"),
                    FontWeight = i == 3 && kills >= 3 ? FontWeights.Bold : FontWeights.Normal,
                };
                Grid.SetColumn(t, i);
                line.Children.Add(t);
            }
            sp.Children.Add(line);
        }
        var replay = Btn("Replay the rounds on the map");
        replay.Tag = "keep";
        replay.HorizontalAlignment = HorizontalAlignment.Left;
        replay.Margin = new Thickness(0, 10, 0, 0);
        replay.Click += (_, e) => { e.Handled = true; _mapMode = "rounds"; ShowTab("maps", true); };
        sp.Children.Add(replay);
        return sp;
    }
}
