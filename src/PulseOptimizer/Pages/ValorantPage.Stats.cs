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
/// Stats: your own VALORANT numbers from the matches saved on this PC, top to bottom in the order people ask: how am I
/// doing (one sentence and four numbers with their trend), my form match by match, my agents and maps, then each match
/// round by round. Nobody else is looked up, ranked or named.
/// </summary>
public partial class ValorantPage
{
    string _statsOpen;   // the match opened round by round

    void BuildStats()
    {
        var mine = CoachMatches();
        Root.Children.Add(StatsHero(mine));
        if (mine.Count == 0) { Root.Children.Add(WhilePlayingCard()); AutoDownload(); return; }

        var last = mine.Take(20).ToList();
        Root.Children.Add(FormStrip(last));
        var two = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        two.ColumnDefinitions.Add(new ColumnDefinition());
        two.ColumnDefinitions.Add(new ColumnDefinition());
        var agents = AgentsCard(mine); var maps = MapsCard(mine);
        agents.Margin = new Thickness(0, 0, 7, 0); maps.Margin = new Thickness(7, 0, 0, 0);
        Grid.SetColumn(maps, 1);
        two.Children.Add(agents); two.Children.Add(maps);
        Root.Children.Add(two);
        Root.Children.Add(RecentCard(mine.Take(15).ToList()));
        Root.Children.Add(WhilePlayingCard());
        AutoDownload();
    }

    static string Signed(double v, string f) => (v >= 0 ? "+" : "−") + Math.Abs(v).ToString(f, CultureInfo.CurrentCulture);

    /// <summary>
    /// The top: one plain sentence about your form, then the four numbers that matter as big tiles, each with how it
    /// moved over your last 10 matches against the 10 before (green up, amber down).
    /// </summary>
    FrameworkElement StatsHero(List<VMatch> mine)
    {
        var sp = new StackPanel();
        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition());
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel();
        left.Children.Add(new TextBlock { Text = Loc.T("YOUR VALORANT"), FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Res("TextDimBrush") });
        var head = new TextBlock { FontSize = 30, FontWeight = FontWeights.SemiBold, Foreground = Res("TextBrush"), Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
        if (mine.Count == 0) head.Text = Loc.T("No matches yet");
        else
        {
            var l = mine.Take(Math.Min(20, mine.Count)).ToList();
            int wins = l.Count(m => m.Won);
            head.Inlines.Add(new System.Windows.Documents.Run(Loc.F("You won {0} of your last {1}", wins, l.Count)));
            int streak = 0; bool? kind = null;
            foreach (var m in mine) { if (kind == null) kind = m.Won; if (m.Won != kind) break; streak++; }
            if (streak >= 2) head.Inlines.Add(new System.Windows.Documents.Run(" · " + Loc.F(kind == true ? "{0} wins in a row" : "{0} losses in a row", streak)) { Foreground = Res(kind == true ? "GoodBrush" : "WarnBrush"), FontSize = 20 });
        }
        left.Children.Add(head);
        left.Children.Add(Dim(mine.Count == 0
            ? Loc.T("Open VALORANT or the Riot Client, then get your recent matches. Only your own matches are read, and they stay on this PC.")
            : Loc.T("From your own Competitive, Unrated, Premier and Swiftplay matches, saved on this PC."), 13, 6));
        top.Children.Add(left);
        var get = Btn(_downloading ? "Downloading…" : "Get my recent matches", mine.Count < 3);
        get.IsEnabled = !_downloading;
        get.VerticalAlignment = VerticalAlignment.Top;
        get.Margin = new Thickness(16, 0, 0, 0);
        get.Click += async (_, _) => await Download(true);
        Grid.SetColumn(get, 1);
        top.Children.Add(get);
        sp.Children.Add(top);
        _downloadLabel = Faint(_downloadText ?? "", 11.5, 8);
        _downloadLabel.Visibility = _downloadText != null ? Visibility.Visible : Visibility.Collapsed;
        sp.Children.Add(_downloadLabel);

        if (mine.Count > 0)
        {
            var last = mine.Take(20).ToList();
            var t = Analysis.Mine(last);
            bool trend = last.Count >= 12;
            var now = trend ? Analysis.Mine(last.Take(10)) : t;
            var before = trend ? Analysis.Mine(last.Skip(10).Take(10)) : t;
            var tiles = new Grid { Margin = new Thickness(0, 20, 0, 0) };
            var items = new (string Value, string Label, string Help, string Change, bool Up)[]
            {
                (t.KdRatio.ToString("0.00", CultureInfo.CurrentCulture), "K/D", "Kills for each death", trend ? Signed(now.KdRatio - before.KdRatio, "0.00") : null, now.KdRatio >= before.KdRatio),
                ($"{t.Acs:0}", "Combat score", "ACS: 200 is about average", trend ? Signed(now.Acs - before.Acs, "0") : null, now.Acs >= before.Acs),
                (double.IsNaN(t.HeadshotPct) ? "–" : $"{t.HeadshotPct:0}%", "Headshots", "Of the shots that hit", trend && !double.IsNaN(now.HeadshotPct) && !double.IsNaN(before.HeadshotPct) ? Signed(now.HeadshotPct - before.HeadshotPct, "0") + "%" : null, now.HeadshotPct >= before.HeadshotPct),
                ($"{t.Adr:0}", "Damage a round", "ADR: 150 is about average", trend ? Signed(now.Adr - before.Adr, "0") : null, now.Adr >= before.Adr),
            };
            for (int i = 0; i < items.Length; i++)
            {
                var it = items[i];
                tiles.ColumnDefinitions.Add(new ColumnDefinition());
                var tile = new Border
                {
                    CornerRadius = new CornerRadius(18), Padding = new Thickness(18, 14, 18, 14), Margin = new Thickness(i == 0 ? 0 : 6, 0, i == items.Length - 1 ? 0 : 6, 0),
                    Background = new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF)), BorderBrush = Res("EdgeBrush"), BorderThickness = new Thickness(1),
                };
                var ts = new StackPanel();
                var row = new Grid();
                row.Children.Add(new TextBlock { Text = Loc.T(it.Label), FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Res("TextDimBrush") });
                if (it.Change != null)
                    row.Children.Add(new Border
                    {
                        CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 2, 8, 3), HorizontalAlignment = HorizontalAlignment.Right,
                        Background = new SolidColorBrush(Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF)),
                        Child = new TextBlock { Text = it.Change, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = Res(it.Up ? "GoodBrush" : "WarnBrush") },
                        ToolTip = Loc.T("Your last 10 matches against the 10 before"),
                    });
                ts.Children.Add(row);
                ts.Children.Add(new TextBlock { Text = it.Value, FontSize = 32, FontWeight = FontWeights.SemiBold, Foreground = Res("TextBrush"), Margin = new Thickness(0, 6, 0, 0) });
                ts.Children.Add(new TextBlock { Text = Loc.T(it.Help), FontSize = 11.5, Foreground = Res("TextFaintBrush"), Margin = new Thickness(0, 2, 0, 0) });
                tile.Child = ts;
                Grid.SetColumn(tile, i);
                tiles.Children.Add(tile);
            }
            sp.Children.Add(tiles);
            sp.Children.Add(Faint(trend ? Loc.T("The small numbers compare your last 10 matches with the 10 before.") : Loc.T("Play a few more and Vanta shows whether you're improving."), 11.5, 10));
        }
        return new Border { Style = (Style)FindResource("HeroCard"), Padding = new Thickness(26, 22, 26, 20), Margin = new Thickness(0, 0, 0, 14), Child = sp };
    }

    /// <summary>A pill per match, newest on the right: green for a win, red for a loss, taller for a better game.</summary>
    FrameworkElement FormStrip(List<VMatch> last)
    {
        var sp = new StackPanel();
        var hg = new Grid();
        hg.Children.Add(Heading("Your form"));
        var legend = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        foreach (var (txt, br) in new[] { ("Won", "GoodBrush"), ("Lost", "BadBrush") })
        {
            legend.Children.Add(new Border { Width = 9, Height = 9, CornerRadius = new CornerRadius(3), Background = Res(br), Margin = new Thickness(14, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
            legend.Children.Add(new TextBlock { Text = Loc.T(txt), FontSize = 12, Foreground = Res("TextDimBrush"), VerticalAlignment = VerticalAlignment.Center });
        }
        hg.Children.Add(legend);
        sp.Children.Add(hg);
        sp.Children.Add(Dim(Loc.T("Each bar is a match, oldest on the left. Taller means a better combat score. Click one to open it."), 12.5, 4));

        var ordered = last.AsEnumerable().Reverse().ToList();
        var acs = ordered.Select(m => Analysis.Totals(m, m.Me).Acs).Select(v => double.IsNaN(v) ? 0 : v).ToList();
        double max = Math.Max(320, acs.DefaultIfEmpty(0).Max()) * 1.08;
        double avg = acs.Where(v => v > 0).DefaultIfEmpty(0).Average();
        var bars = new Grid { Height = 150, Margin = new Thickness(0, 18, 0, 0) };
        bars.RowDefinitions.Add(new RowDefinition());
        bars.RowDefinitions.Add(new RowDefinition { Height = new GridLength(20) });
        var good = (SolidColorBrush)Res("GoodBrush"); var bad = (SolidColorBrush)Res("BadBrush");
        for (int i = 0; i < ordered.Count; i++)
        {
            bars.ColumnDefinitions.Add(new ColumnDefinition());
            var m = ordered[i];
            int r = m.Outcome(m.MyTeam);
            var c = r > 0 ? good.Color : r < 0 ? bad.Color : Colors.Gray;
            var bar = new Border
            {
                Height = Math.Max(6, 126 * acs[i] / max), VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(4, 0, 4, 0), MaxWidth = 34,
                CornerRadius = new CornerRadius(8, 8, 4, 4),
                Background = new LinearGradientBrush(Color.FromArgb(0xE6, c.R, c.G, c.B), Color.FromArgb(0x66, c.R, c.G, c.B), 90),
                ToolTip = Loc.F("{0} · {1} · {2:0} ACS", m.Map, m.MyAgent, acs[i]) + " · " + Loc.T(r > 0 ? "Won" : r < 0 ? "Lost" : "Draw") + " · " + m.StartUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture),
                Cursor = Cursors.Hand, RenderTransformOrigin = new Point(0.5, 1), RenderTransform = new ScaleTransform(1, 0),
            };
            var id = m.Id;
            bar.MouseLeftButtonUp += (_, _) => { _statsOpen = id; Build(); };
            ((ScaleTransform)bar.RenderTransform).BeginAnimation(ScaleTransform.ScaleYProperty, Motion.To(1, 560, Motion.Glide, 80 + i * 22));
            Grid.SetColumn(bar, i);
            bars.Children.Add(bar);
            var lab = new TextBlock { Text = m.Map.Length > 0 ? m.Map[..Math.Min(3, m.Map.Length)] : "", FontSize = 10.5, Foreground = Res("TextFaintBrush"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom };
            Grid.SetColumn(lab, i); Grid.SetRow(lab, 1);
            bars.Children.Add(lab);
        }
        if (avg > 0)
        {
            var line = new Grid { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 126 * avg / max), IsHitTestVisible = false };
            line.Children.Add(new Border { Height = 1, Background = Res("TextFaintBrush"), Opacity = 0.6, VerticalAlignment = VerticalAlignment.Bottom });
            line.Children.Add(new TextBlock { Text = Loc.F("your average {0:0}", avg), FontSize = 10.5, Foreground = Res("TextDimBrush"), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 0, 3) });
            Grid.SetColumnSpan(line, Math.Max(1, ordered.Count));
            bars.Children.Add(line);
        }
        sp.Children.Add(bars);
        return Card(sp);
    }

    /// <summary>Your agents as tiles: icon, games, win rate and K/D.</summary>
    Border AgentsCard(List<VMatch> mine)
    {
        var sp = new StackPanel();
        sp.Children.Add(Heading("Your agents"));
        sp.Children.Add(Dim(Loc.T("Who you play most, and how it goes."), 12.5, 4));
        var list = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        foreach (var a in mine.Where(m => m.MyAgent.Length > 0).GroupBy(m => m.MyAgent).OrderByDescending(x => x.Count()).Take(5))
        {
            var t = Analysis.Mine(a);
            list.Children.Add(RateRow(MatchArt.AgentIcon(a.Key), a.Key, Loc.F(t.Matches == 1 ? "{0} game · {1} K/D" : "{0} games · {1} K/D", t.Matches, t.KdRatio.ToString("0.00", CultureInfo.CurrentCulture)), t.WinPct));
        }
        sp.Children.Add(list);
        return Card(sp);
    }

    /// <summary>Your maps with a win-rate bar each, so your best and worst maps stand out.</summary>
    Border MapsCard(List<VMatch> mine)
    {
        var sp = new StackPanel();
        sp.Children.Add(Heading("Your maps"));
        sp.Children.Add(Dim(Loc.T("Your win rate on each map, and who you do best with there."), 12.5, 4));
        var list = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        foreach (var m in mine.Where(m => m.Map.Length > 0).GroupBy(m => m.Map).OrderByDescending(x => x.Count()).Take(6))
        {
            var t = Analysis.Mine(m);
            var best = AgentPicks.For(mine, m.Key, take: 1).FirstOrDefault();
            list.Children.Add(RateRow(null, m.Key, best != null ? Loc.F("{0} games · best on {1}", t.Matches, best.Agent) : Loc.F("{0} games", t.Matches), t.WinPct));
        }
        sp.Children.Add(list);
        return Card(sp);
    }

    /// <summary>A row with a name, a line under it, the win rate and a bar that fills to it.</summary>
    FrameworkElement RateRow(ImageSource icon, string name, string sub, double winPct)
    {
        var g = new Grid { Margin = new Thickness(0, 6, 0, 6) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(icon != null ? 48 : 0) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });
        if (icon != null)
        {
            var tile = new Border { Width = 38, Height = 38, CornerRadius = new CornerRadius(11), HorizontalAlignment = HorizontalAlignment.Left, Background = new ImageBrush(icon) { Stretch = Stretch.UniformToFill } };
            RenderOptions.SetBitmapScalingMode(tile, BitmapScalingMode.HighQuality);
            g.Children.Add(tile);
        }
        var mid = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        mid.Children.Add(new TextBlock { Text = name, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Res("TextBrush") });
        mid.Children.Add(new TextBlock { Text = sub, FontSize = 11.5, Foreground = Res("TextFaintBrush"), TextTrimming = TextTrimming.CharacterEllipsis });
        var track = new Grid { Height = 5, Margin = new Thickness(0, 7, 16, 0) };
        track.Children.Add(new Border { CornerRadius = new CornerRadius(2.5), Background = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)) });
        var fill = new Border
        {
            CornerRadius = new CornerRadius(2.5), HorizontalAlignment = HorizontalAlignment.Left, Background = Res(winPct >= 50 ? "GoodBrush" : "WarnBrush"),
            RenderTransformOrigin = new Point(0, 0.5), RenderTransform = new ScaleTransform(0, 1),
        };
        track.SizeChanged += (_, e) => fill.Width = e.NewSize.Width * Math.Clamp(winPct / 100, 0.02, 1);
        ((ScaleTransform)fill.RenderTransform).BeginAnimation(ScaleTransform.ScaleXProperty, Motion.To(1, 700, Motion.Glide, 150));
        track.Children.Add(fill);
        mid.Children.Add(track);
        Grid.SetColumn(mid, 1); g.Children.Add(mid);
        var pct = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        pct.Children.Add(new TextBlock { Text = $"{winPct:0}%", FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Res("TextBrush"), HorizontalAlignment = HorizontalAlignment.Right });
        pct.Children.Add(new TextBlock { Text = Loc.T("won"), FontSize = 11, Foreground = Res("TextFaintBrush"), HorizontalAlignment = HorizontalAlignment.Right });
        Grid.SetColumn(pct, 2); g.Children.Add(pct);
        return g;
    }

    /// <summary>The companion window for a second screen.</summary>
    FrameworkElement WhilePlayingCard()
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(new TextBlock { Text = Loc.T("Companion window"), FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Res("TextBrush") });
        words.Children.Add(Dim(Loc.T("For a second screen: your picks in agent select, then the match round by round. Never drawn over the game."), 12, 2));
        g.Children.Add(words);
        var open = Btn("Open");
        open.VerticalAlignment = VerticalAlignment.Center;
        open.Margin = new Thickness(16, 0, 12, 0);
        open.Click += (_, _) => ValorantCompanion.Open();
        Grid.SetColumn(open, 1); g.Children.Add(open);
        var box = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = CS.Companion, VerticalAlignment = VerticalAlignment.Center, ToolTip = Loc.T("Open it by itself when VALORANT starts") };
        box.Click += (_, _) => { CS.Companion = box.IsChecked == true; TweakEngine.Save(); };
        Grid.SetColumn(box, 2); g.Children.Add(box);
        return Card(g);
    }

    /// <summary>Your recent matches as rows with a clear result badge; click one to open it round by round.</summary>
    FrameworkElement RecentCard(List<VMatch> recent)
    {
        var sp = new StackPanel();
        sp.Children.Add(Heading("Recent matches"));
        sp.Children.Add(Dim(Loc.T("Click a match to see it round by round, and who you played against."), 12.5, 4));
        var list = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        foreach (var m in recent)
        {
            var s = PostMatch.For(m);
            if (s == null) continue;
            bool open = _statsOpen == m.Id;
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(86) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var resBrush = (SolidColorBrush)Res(s.Result > 0 ? "GoodBrush" : s.Result < 0 ? "BadBrush" : "TextDimBrush");
            var badge = new Border
            {
                CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 6, 10, 7), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(Color.FromArgb(0x26, resBrush.Color.R, resBrush.Color.G, resBrush.Color.B)),
                Child = new TextBlock { Text = $"{(s.Result > 0 ? Loc.T("WIN") : s.Result < 0 ? Loc.T("LOSS") : Loc.T("DRAW"))} {s.Us}–{s.Them}", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = resBrush },
            };
            g.Children.Add(badge);
            if (MatchArt.AgentIcon(s.Agent) is { } ai)
            {
                var tile = new Border { Width = 38, Height = 38, CornerRadius = new CornerRadius(11), Background = new ImageBrush(ai) { Stretch = Stretch.UniformToFill }, HorizontalAlignment = HorizontalAlignment.Left };
                Grid.SetColumn(tile, 1); g.Children.Add(tile);
            }
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(new TextBlock { Text = $"{m.Map} · {s.Agent}", FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Res("TextBrush") });
            words.Children.Add(new TextBlock { Text = WhenText(m.StartUtc.ToLocalTime()), FontSize = 11.5, Foreground = Res("TextFaintBrush") });
            Grid.SetColumn(words, 2); g.Children.Add(words);
            var stats = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            void St(string v, string l)
            {
                var b = new StackPanel { Margin = new Thickness(22, 0, 0, 0), MinWidth = 54 };
                b.Children.Add(new TextBlock { Text = v, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Res("TextBrush"), HorizontalAlignment = HorizontalAlignment.Right });
                b.Children.Add(new TextBlock { Text = Loc.T(l), FontSize = 10.5, Foreground = Res("TextFaintBrush"), HorizontalAlignment = HorizontalAlignment.Right });
                stats.Children.Add(b);
            }
            St($"{s.Kills}/{s.Deaths}/{s.Assists}", "K/D/A");
            St($"{s.Acs:0}", "ACS");
            St($"{s.Adr:0}", "ADR");
            Grid.SetColumn(stats, 3); g.Children.Add(stats);
            var body = new StackPanel();
            body.Children.Add(g);
            if (open) body.Children.Add(MatchDetail(m, s));
            var row = new Border
            {
                Padding = new Thickness(12, 10, 14, 10), Margin = new Thickness(0, 0, 0, 6), Child = body, CornerRadius = new CornerRadius(16), Cursor = Cursors.Hand,
                Background = new SolidColorBrush(Color.FromArgb((byte)(open ? 0x1E : 0x0C), 0xFF, 0xFF, 0xFF)),
                BorderBrush = open ? Res("EdgeBrush") : Brushes.Transparent, BorderThickness = new Thickness(1),
            };
            row.MouseEnter += (_, _) => { if (!open) row.Background = new SolidColorBrush(Color.FromArgb(0x16, 0xFF, 0xFF, 0xFF)); };
            row.MouseLeave += (_, _) => { if (!open) row.Background = new SolidColorBrush(Color.FromArgb(0x0C, 0xFF, 0xFF, 0xFF)); };
            var id = m.Id;
            row.MouseLeftButtonUp += (_, e) => { if (e.OriginalSource is FrameworkElement fe && fe.Tag as string == "keep") return; _statsOpen = open ? null : id; Build(); };
            list.Children.Add(row);
        }
        sp.Children.Add(list);
        return Card(sp);
    }

    static string WhenText(DateTime when)
    {
        var d = DateTime.Now - when;
        if (d.TotalMinutes < 60) return Loc.T("Just now");
        if (d.TotalHours < 24) return Loc.F("{0} h ago", (int)d.TotalHours);
        if (d.TotalDays < 2) return Loc.T("Yesterday");
        return when.ToString("MMM d, h:mm tt", CultureInfo.CurrentCulture);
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
        for (int i = 0; i < cols.Length; i++) { var t = new TextBlock { Text = Loc.T(cols[i]).ToUpper(CultureInfo.CurrentCulture), FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = Res("TextFaintBrush") }; Grid.SetColumn(t, i); head.Children.Add(t); }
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
                    FontWeight = i == 3 && kills >= 3 ? FontWeights.SemiBold : FontWeights.Normal,
                };
                Grid.SetColumn(t, i);
                line.Children.Add(t);
            }
            sp.Children.Add(line);
        }
        // The other team, read after the match: rank, peak and smurf chance (hidden players stay hidden).
        sp.Children.Add(Label("Enemy team").Also(l => l.Margin = new Thickness(0, 16, 0, 4)));
        sp.Children.Add(ValorantCompanion.EnemyTable(m));
        return sp;
    }
}
