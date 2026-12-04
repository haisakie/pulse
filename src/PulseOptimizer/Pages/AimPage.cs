using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Pulse.Core;
using Pulse.Core.Aim;
using Pulse.Ui;

namespace Pulse.Pages;

/// <summary>
/// Aim training: your progress in KovaaK's and Aim Lab (read from the scores both save on this PC), playlists from the
/// people who know aim training best, and how they train.
/// </summary>
public sealed class AimPage : UserControl, IPage
{
    static AimSettings S => TweakEngine.State.Aim ??= new AimSettings();

    readonly StackPanel _root = new() { Margin = new Thickness(0, 6, 0, 40) };
    readonly StackPanel _progress = new(), _routines = new(), _tips = new(), _coach = new(), _sens = new();
    Border _sensCard;
    List<SensMatch> _sensMatches = new();
    List<AimReview> _reviews = new();
    readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromSeconds(5) };
    List<AimRun> _runs = new();
    string _stamp;
    bool _loading, _showAll;
    string _group = "Every day";

    public AimPage()
    {
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _root };
        _root.Children.Add(new TextBlock { Style = Res<Style>("H1"), Text = Loc.T("Aim training") });
        _root.Children.Add(new TextBlock
        {
            Style = Res<Style>("Sub"), Margin = new Thickness(0, 6, 0, 0), MaxWidth = 680, HorizontalAlignment = HorizontalAlignment.Left, TextWrapping = TextWrapping.Wrap,
            Text = Loc.T("Your progress in KovaaK's and Aim Lab, read from the scores they save on this PC, plus the playlists top aimers use and how they train. Nothing is uploaded."),
        });
        foreach (var (title, host) in new (string, StackPanel)[] { ("Coach", _coach), ("Sensitivity", _sens), ("Your progress", _progress), ("Playlists", _routines), ("How top aimers train", _tips) })
        {
            var card = new Border { Style = Res<Style>("Card"), Margin = new Thickness(0, 16, 0, 0) };
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Style = Res<Style>("CardTitle"), Text = Loc.T(title) });
            sp.Children.Add(host);
            card.Child = sp;
            Anim.SetReveal(card, true);
            _root.Children.Add(card);
            if (host == _sens) { _sensCard = card; card.Visibility = Visibility.Collapsed; }
        }
        _watch.Tick += async (_, _) => { if (Stamp() != _stamp) await Load(); };
        IsVisibleChanged += (_, _) => { if (IsVisible) _watch.Start(); else _watch.Stop(); };
        AimRecorder.Reviewed += async _ => { if (IsVisible) await Load(); };
        ShowRoutines();
        ShowTips();
    }

    T Res<T>(string key) where T : class => (T)FindResource(key);
    Brush B(string key) => Res<Brush>(key);

    public async void OnShown(object parameter)
    {
        ShowCoach();
        ShowProgress();
        await Load();
    }

    /// <summary>Changes when a run is added: the newest stats file, and Aim Lab's database time.</summary>
    static string Stamp()
    {
        try
        {
            var dir = KovaaksStats.Folder(S);
            var k = dir == null ? "" : Directory.EnumerateFiles(dir, "* Stats.csv").Count().ToString(CultureInfo.InvariantCulture);
            var db = AimLabStats.Database();
            var a = db == null ? "" : File.GetLastWriteTimeUtc(db).Ticks.ToString(CultureInfo.InvariantCulture);
            return k + "|" + a;
        }
        catch { return ""; }
    }

    async Task Load()
    {
        if (_loading) return;
        _loading = true;
        try
        {
            var (runs, stamp) = await Task.Run(() =>
            {
                var stamp = Stamp();
                var all = KovaaksStats.Load(KovaaksStats.Folder(S));
                all.AddRange(AimLabStats.Load(AimLabStats.Database()));
                return (all, stamp);
            });
            _reviews = await Task.Run(() => Reviews(10));
            _sensMatches = await Task.Run(() =>
            {
                var dir = KovaaksStats.Folder(S);
                var f = dir == null ? null : new DirectoryInfo(dir).GetFiles("* - Challenge - * Stats.csv").OrderByDescending(x => x.LastWriteTimeUtc).FirstOrDefault();
                return f == null ? new List<SensMatch>() : AimSens.Compare(RunDetail.Parse(f.Name, File.ReadAllText(f.FullName)));
            });
            ShowSens();
            _runs = runs;
            _stamp = stamp;
            ShowCoach();
            ShowProgress();
        }
        finally { _loading = false; }
    }

    // ───────── coach ─────────

    /// <summary>Reviews of the newest KovaaK's runs, newest first (with the mouse when Pulse was reading it).</summary>
    static List<AimReview> Reviews(int count)
    {
        var list = new List<AimReview>();
        var dir = KovaaksStats.Folder(S);
        if (dir == null) return list;
        try
        {
            foreach (var f in new DirectoryInfo(dir).GetFiles("* - Challenge - * Stats.csv").OrderByDescending(f => f.LastWriteTimeUtc).Take(count * 2))
            {
                var d = RunDetail.Parse(f.Name, File.ReadAllText(f.FullName));
                if (d == null) continue;
                var history = KovaaksStats.Load(dir).Where(r => r.Key == d.Run.Key).OrderBy(r => r.WhenUtc).ToList();
                list.Add(AimCoach.Review(d, AimRecorder.Load(f.FullName), history));
                if (list.Count == count) break;
            }
        }
        catch { }
        return list;
    }

    void ShowCoach()
    {
        _coach.Children.Clear();
        var top = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.Children.Add(Text("Vanta looks at how you aimed in each KovaaK's run and tells you what to work on. It reads the run's stats file and, while KovaaK's is the window in front, your mouse: movement and clicks, never keys. It all stays on this PC."));
        var sw = new CheckBox { Style = Res<Style>("Switch"), IsChecked = S.ReadMouse, VerticalAlignment = VerticalAlignment.Center };
        sw.Checked += (_, _) => { S.ReadMouse = true; TweakEngine.Save(); };
        sw.Unchecked += (_, _) => { S.ReadMouse = false; TweakEngine.Save(); };
        var swRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(24, 0, 0, 0) };
        swRow.Children.Add(new TextBlock { Text = Loc.T("Read my mouse in KovaaK's"), FontSize = 13, Foreground = B("TextDimBrush"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
        swRow.Children.Add(sw);
        Grid.SetColumn(swRow, 1);
        top.Children.Add(swRow);
        _coach.Children.Add(top);

        if (_reviews.Count == 0)
        {
            _coach.Children.Add(Text(KovaaksStats.Folder(S) == null
                ? "The coach works with KovaaK's. Once Vanta finds it, play a challenge run and the review shows up here."
                : "Play a challenge run in KovaaK's with Vanta open and the review shows up here a moment after it ends.", top: 12));
            return;
        }

        // Habits that keep coming back matter more than any one run.
        var patterns = AimCoach.Patterns(_reviews);
        if (patterns.Count > 0)
        {
            _coach.Children.Add(Heading(Loc.F("Across your last {0} runs", _reviews.Count)));
            foreach (var (finding, runs, of) in patterns.Take(3))
                _coach.Children.Add(Finding(finding, Loc.F("In {0} of {1} runs", runs, of)));
        }

        var last = _reviews[0];
        _coach.Children.Add(Heading(Loc.F("Last run: {0}, {1}", last.Scenario, When(last.EndLocal.ToUniversalTime()))));
        if (last.HadMouse) _coach.Children.Add(Measures(last));
        if (last.Findings.Count == 0)
            _coach.Children.Add(Text(last.HadMouse ? "Nothing stood out in this run. Keep at it, and raise the difficulty when it starts to feel easy." : "Nothing stood out in the stats for this run.", top: 8));
        // Habits already listed above get one line here, not the whole card again.
        var repeated = last.Findings.Where(f => patterns.Any(p => p.Finding.Id == f.Id)).ToList();
        foreach (var f in last.Findings.Except(repeated).Take(3)) _coach.Children.Add(Finding(f, null));
        if (repeated.Count > 0)
            _coach.Children.Add(Text(Loc.F("Also in this run: {0}.", string.Join(Loc.T(", "), repeated.Select(f => Loc.T(f.Title).ToLower(CultureInfo.CurrentCulture)))), top: 8));
        if (!last.HadMouse)
            _coach.Children.Add(Text(S.ReadMouse
                ? "This one is from the stats file only: Vanta wasn't reading your mouse during the run. Play a run with Vanta open for the full breakdown of your flicks, clicks and tracking."
                : "This one is from the stats file only. Turn on reading your mouse (top right) for the full breakdown of your flicks, clicks and tracking.", top: 10, faint: true));
        _coach.Children.Add(Text("Vanta sees your mouse, not the targets: it works out where each target was from the click that killed it. The rules come from Voltaic's guides and aim research, so treat them as a coach's eye, not a verdict, and go by what keeps coming back.", top: 12, faint: true));
    }

    TextBlock Heading(string s) => new() { Text = s, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = B("TextBrush"), Margin = new Thickness(0, 16, 0, 0) };

    UIElement Measures(AimReview r)
    {
        var wp = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        void M(string key, string label, Func<double, string> fmt)
        {
            if (!r.Measures.TryGetValue(key, out var v) || double.IsNaN(v)) return;
            var sp = new StackPanel { Margin = new Thickness(0, 0, 26, 6) };
            sp.Children.Add(new TextBlock { Text = fmt(v), FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = B("TextBrush") });
            sp.Children.Add(new TextBlock { Text = Loc.T(label), FontSize = 11, Foreground = B("TextFaintBrush") });
            wp.Children.Add(sp);
        }
        string Pct(double v) => v.ToString("0%", CultureInfo.CurrentCulture);
        string Ms(double v) => Loc.F("{0} ms", Math.Round(v));
        M("accuracy", "Accuracy", Pct);
        if (r.Tracking)
        {
            M("jitter", "Shake while tracking", Pct);
            M("stopsPerSecond", "Stalls a second", v => v.ToString("0.#", CultureInfo.CurrentCulture));
        }
        else
        {
            M("extent", "First move covers", Pct);
            M("corrections", "Movements per target", v => v.ToString("0.#", CultureInfo.CurrentCulture));
            M("overshootRate", "Flicks past the target", Pct);
            M("dwellMs", "Pause before clicking", Ms);
            M("startDelayMs", "Wait before moving", Ms);
        }
        return wp;
    }

    UIElement Finding(AimFinding f, string when)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        var head = new TextBlock { FontSize = 14, Foreground = B("TextBrush"), TextWrapping = TextWrapping.Wrap };
        head.Inlines.Add(new System.Windows.Documents.Run(Loc.T(f.Title)) { FontWeight = FontWeights.SemiBold });
        if (when != null) head.Inlines.Add(new System.Windows.Documents.Run("   " + when) { FontSize = 12, Foreground = B("TextFaintBrush") });
        sp.Children.Add(head);
        if (!string.IsNullOrEmpty(f.Evidence)) sp.Children.Add(new TextBlock { Text = f.Evidence, FontSize = 12.5, Foreground = B("TextDimBrush"), TextWrapping = TextWrapping.Wrap, MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 0) });
        var fix = new TextBlock { FontSize = 12.5, Foreground = B("TextBrush"), TextWrapping = TextWrapping.Wrap, MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0), LineHeight = 18 };
        fix.Inlines.Add(new System.Windows.Documents.Run(Loc.T("Try this: ")) { Foreground = B("AccentBrush"), FontWeight = FontWeights.SemiBold });
        fix.Inlines.Add(new System.Windows.Documents.Run(Loc.T(f.Fix) + (f.Note != null ? " " + f.Note : "")));
        sp.Children.Add(fix);
        return sp;
    }

    // ───────── sensitivity ─────────

    void ShowSens()
    {
        _sens.Children.Clear();
        if (_sensCard != null) _sensCard.Visibility = _sensMatches.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_sensMatches.Count == 0) return;
        _sens.Children.Add(Text("Training transfers best when a flick turns you as far in KovaaK's as in your game. Vanta compares your newest KovaaK's run with the sensitivity your games have saved; your mouse is the same, so DPI doesn't matter here.", top: 6));
        foreach (var m in _sensMatches)
        {
            bool same = Math.Abs(m.Ratio - 1) <= 0.05;
            var g = new Grid { Margin = new Thickness(0, 12, 0, 0) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = Loc.F("{0}: {1}", m.Game, Sens(m.GameSens)), FontSize = 14, Foreground = B("TextBrush") });
            sp.Children.Add(new TextBlock
            {
                FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0), MaxWidth = 640, HorizontalAlignment = HorizontalAlignment.Left,
                Foreground = B(same ? "GoodBrush" : "AmberBrush"),
                Text = same
                    ? Loc.F("KovaaK's ({0} {1}) matches it.", m.KovaaksScale, Sens(m.KovaaksSens))
                    : Loc.F("KovaaK's ({0} {1}) turns you {2} than {3}. Set KovaaK's to {4} to match.", m.KovaaksScale, Sens(m.KovaaksSens),
                        Loc.F(m.Ratio > 1 ? "{0} faster" : "{0} slower", Math.Abs(m.Ratio - 1).ToString("0%", CultureInfo.CurrentCulture)), m.Game, Sens(m.MatchingKovaaks)),
            });
            g.Children.Add(sp);
            if (!same)
            {
                var copy = new Button { Style = Res<Style>("GhostButton"), Content = Loc.T("Copy value"), VerticalAlignment = VerticalAlignment.Top, MinWidth = 120, Margin = new Thickness(16, 0, 0, 0) };
                copy.Click += (_, _) => { try { Clipboard.SetText(Sens(m.MatchingKovaaks)); } catch { } MainWindow.Instance.Toast(Loc.T("Copied. Paste it into KovaaK's sensitivity setting."), ToastKind.Success); };
                Grid.SetColumn(copy, 1);
                g.Children.Add(copy);
            }
            _sens.Children.Add(g);
        }
        _sens.Children.Add(Text("Deadlock isn't compared: Valve hasn't published how far it turns per mouse count.", top: 12, faint: true));
    }

    static string Sens(double v) => v.ToString(v >= 10 ? "0.##" : "0.###", CultureInfo.CurrentCulture);

    UIElement AimTypesRow(List<ScenarioProgress> list)
    {
        var shares = AimTypes.Shares(_runs, list, DateTime.UtcNow);
        var sp = new StackPanel { Margin = new Thickness(0, 14, 0, 4) };
        var grid = new UniformGrid { Columns = 3 };
        foreach (var s in shares)
        {
            var col = new StackPanel { Margin = new Thickness(0, 0, 20, 0) };
            col.Children.Add(new TextBlock { Text = Loc.T(s.Type.ToString()), FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = B("TextBrush") });
            col.Children.Add(new TextBlock { Text = Loc.F("{0} of your time", s.Share.ToString("0%", CultureInfo.CurrentCulture)), FontSize = 12, Foreground = B("TextDimBrush"), Margin = new Thickness(0, 2, 0, 0) });
            var bar = new Grid { Height = 4, Margin = new Thickness(0, 6, 0, 6), Background = B("BorderBrush") };
            bar.Children.Add(new Border { Background = B(s.Type == AimType.Clicking ? "AccentBrush" : s.Type == AimType.Tracking ? "GoodBrush" : "InfoBrush"), HorizontalAlignment = HorizontalAlignment.Left, Width = Math.Max(2, 200 * s.Share), CornerRadius = new CornerRadius(2) });
            col.Children.Add(bar);
            col.Children.Add(new TextBlock { Text = s.Scenarios == 0 ? Loc.T("Not played lately") : Loc.F("{0} of {1} scenarios improving", s.Improving, s.Scenarios), FontSize = 12, Foreground = B("TextFaintBrush") });
            if (s.BestRank != null) col.Children.Add(new TextBlock { Text = Loc.F("Best Voltaic Novice rank: {0}", Loc.T(s.BestRank)), FontSize = 12, Foreground = B("AmberBrush"), Margin = new Thickness(0, 2, 0, 0) });
            grid.Children.Add(col);
        }
        sp.Children.Add(new TextBlock { Text = Loc.T("Your aim types, last 30 days"), FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = B("TextBrush"), Margin = new Thickness(0, 0, 0, 8) });
        sp.Children.Add(grid);
        if (AimTypes.Neglected(shares) is { } weak)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            row.Children.Add(new TextBlock
            {
                Text = Loc.F("{0} gets only {1} of your training. Voltaic's advice is to cover every aim type, so give it 10 to 15 minutes a day.", Loc.T(weak.Type.ToString()), weak.Share.ToString("0%", CultureInfo.CurrentCulture)),
                FontSize = 12.5, Foreground = B("AmberBrush"), TextWrapping = TextWrapping.Wrap, MaxWidth = 620, VerticalAlignment = VerticalAlignment.Center,
            });
            var go = new Button { Style = Res<Style>("LinkButton"), Content = Loc.T("Show playlists"), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            go.Click += (_, _) => { _group = "Fix a weakness"; ShowRoutines(); _routines.BringIntoView(); };
            row.Children.Add(go);
            sp.Children.Add(row);
        }
        return sp;
    }

    // ───────── progress ─────────

    void ShowProgress()
    {
        _progress.Children.Clear();
        var kovaaks = KovaaksStats.Folder(S);
        var aimlab = AimLabStats.Database();
        if (_runs.Count == 0)
        {
            _progress.Children.Add(Text(kovaaks == null && aimlab == null
                ? "Vanta didn't find KovaaK's or Aim Lab on this PC. Play a scenario in either one and your scores show up here. If KovaaK's is installed somewhere Vanta doesn't look, pick its stats folder."
                : _loading ? "Reading your scores…" : "No scores yet. Play a scenario in KovaaK's (a challenge, not free play) or Aim Lab and it shows up here within a few seconds.", top: 6));
            if (kovaaks == null) _progress.Children.Add(PickFolder());
            return;
        }

        var now = DateTime.UtcNow;
        var (days, runs, minutes) = AimProgress.Week(_runs, now);
        int streak = AimProgress.Streak(_runs, DateTime.Now);
        var stats = new WrapPanel { Margin = new Thickness(0, 10, 0, 4) };
        stats.Children.Add(Stat(days.ToString(CultureInfo.CurrentCulture), days == 1 ? "day trained this week" : "days trained this week"));
        stats.Children.Add(Stat(Math.Round(minutes).ToString(CultureInfo.CurrentCulture), "minutes this week"));
        stats.Children.Add(Stat(runs.ToString(CultureInfo.CurrentCulture), runs == 1 ? "run this week" : "runs this week"));
        stats.Children.Add(Stat(streak.ToString(CultureInfo.CurrentCulture), streak == 1 ? "day in a row" : "days in a row"));
        _progress.Children.Add(stats);

        var list = AimProgress.Scenarios(_runs, now);
        if (list.Count == 0) { _progress.Children.Add(Text("Nothing played in the last 60 days.", top: 8)); return; }
        _progress.Children.Add(AimTypesRow(list));
        _progress.Children.Add(Text("Now is the average of your last 5 runs; Change compares it with two weeks earlier. Worst is the lowest of those 5: raising it is how consistency shows.", top: 6, faint: true));
        var shown = _showAll ? list : list.Take(10).ToList();
        foreach (var p in shown) _progress.Children.Add(Row(p));
        if (list.Count > 10)
        {
            var more = new Button { Style = Res<Style>("LinkButton"), Content = _showAll ? Loc.T("Show fewer") : Loc.F("Show all {0}", list.Count), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
            more.Click += (_, _) => { _showAll = !_showAll; ShowProgress(); };
            _progress.Children.Add(more);
        }
        var sources = new List<string>();
        if (_runs.Any(r => r.Trainer == KovaaksStats.Trainer)) sources.Add("KovaaK's");
        if (_runs.Any(r => r.Trainer == AimLabStats.Trainer)) sources.Add("Aim Lab");
        _progress.Children.Add(Text(Loc.F("Reading {0}. New runs show up by themselves while this page is open.", string.Join(Loc.T(" and "), sources)), top: 12, faint: true));
    }

    UIElement Stat(string value, string label)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 0, 28, 8) };
        sp.Children.Add(new TextBlock { Text = value, FontSize = 26, FontWeight = FontWeights.SemiBold, Foreground = B("TextBrush") });
        sp.Children.Add(new TextBlock { Text = Loc.T(label), FontSize = 12, Foreground = B("TextDimBrush") });
        return sp;
    }

    UIElement Row(ScenarioProgress p)
    {
        var g = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 220 });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
        foreach (var _ in Enumerable.Range(0, 4)) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(84) });

        var name = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        name.Children.Add(new TextBlock { Text = p.Scenario, FontSize = 14, Foreground = B("TextBrush"), TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = p.Scenario });
        name.Children.Add(new TextBlock { Text = Loc.F("{0}, {1} runs, last {2}", p.Trainer, p.Runs, When(p.LastUtc)), FontSize = 12, Foreground = B("TextFaintBrush"), Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
        if (p.Target != null)
            name.Children.Add(new TextBlock
            {
                Text = p.Target.NextRank == null ? Loc.F("Voltaic Novice: {0}", Loc.T(p.Target.Rank)) : Loc.F("Voltaic Novice: {0}, {1} for {2}", Loc.T(p.Target.Rank), Num(p.Target.Next), Loc.T(p.Target.NextRank)),
                FontSize = 12, Foreground = B("AmberBrush"), Margin = new Thickness(0, 2, 0, 0),
            });
        g.Children.Add(name);

        var line = new ScoreLine { Height = 34, Margin = new Thickness(10, 0, 16, 0), Brush = B("AccentBrush"), Faint = B("TextFaintBrush") };
        line.SetValues(p.Scores);
        Grid.SetColumn(line, 1);
        g.Children.Add(line);

        Add(2, "Now", Num(p.Recent), null);
        Add(3, "Worst", Num(p.RecentWorst), null);
        Add(4, "Best", Num(p.Best), null);
        if (p.Change is double c)
            Add(5, "Change", (c >= 0 ? "+" : "") + c.ToString("0%", CultureInfo.CurrentCulture), Math.Abs(c) < 0.02 ? "TextDimBrush" : c > 0 ? "GoodBrush" : "BadBrush");
        else Add(5, "Change", "–", "TextFaintBrush");
        return g;

        void Add(int col, string label, string value, string brush)
        {
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(new TextBlock { Text = value, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = B(brush ?? "TextBrush") });
            sp.Children.Add(new TextBlock { Text = Loc.T(label), FontSize = 11, Foreground = B("TextFaintBrush") });
            Grid.SetColumn(sp, col);
            g.Children.Add(sp);
        }
    }

    static string Num(double v) => v >= 100 ? Math.Round(v).ToString("N0", CultureInfo.CurrentCulture) : v.ToString("0.#", CultureInfo.CurrentCulture);

    static string When(DateTime utc)
    {
        var d = (DateTime.Now.Date - utc.ToLocalTime().Date).Days;
        return d <= 0 ? Loc.T("today") : d == 1 ? Loc.T("yesterday") : Loc.F("{0} days ago", d);
    }

    UIElement PickFolder()
    {
        var b = new Button { Style = Res<Style>("GhostButton"), Content = Loc.T("Pick KovaaK's stats folder"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) };
        b.Click += async (_, _) =>
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog { Title = Loc.T("KovaaK's stats folder, inside FPSAimTrainer") };
            if (dlg.ShowDialog() != true) return;
            S.KovaaksStats = dlg.FolderName;
            TweakEngine.Save();
            await Load();
        };
        return b;
    }

    // ───────── playlists ─────────

    void ShowRoutines()
    {
        _routines.Children.Clear();
        _routines.Children.Add(Text("Copy a share code, then in KovaaK's open Playlists and paste it under share code. Aim Lab playlists open by searching their name in Aim Lab. Makers sometimes replace a playlist, so an old code can stop loading.", top: 6));
        var tabs = new WrapPanel { Margin = new Thickness(0, 12, 0, 4) };
        foreach (var group in AimRoutines.All.Select(r => r.Group).Distinct())
        {
            var g = group;
            var rb = new RadioButton { Style = Res<Style>("Chip"), Content = Loc.T(group), IsChecked = group == _group, GroupName = "aimgroup", Margin = new Thickness(0, 0, 6, 6) };
            rb.Checked += (_, _) => { _group = g; ShowRoutines(); };
            tabs.Children.Add(rb);
        }
        _routines.Children.Add(tabs);
        _routines.Children.Add(WarmupRow());
        _routines.Children.Add(Text(_group switch
        {
            "Test yourself" => "Benchmarks: the same scenarios every time, so you can see real progress. Once a week is enough.",
            "Every day" => "A main routine to play most days. Pick one and stick with it, so your scores compare.",
            "Fix a weakness" => "10 to 15 minutes on top of your main routine, for the aim type you're worst at.",
            "Before you play" => "Short and easy, to get your hands going before you queue.",
            _ => "Playlists pro players have shared. Theirs are tuned for pros, so if one is far too hard, play the Voltaic routine for your level instead.",
        }, top: 4, faint: true));
        foreach (var r in AimRoutines.All.Where(r => r.Group == _group)) _routines.Children.Add(Routine(r));
    }

    UIElement Routine(AimRoutine r)
    {
        var g = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = Loc.T(r.Name), FontSize = 14, Foreground = B("TextBrush"), TextWrapping = TextWrapping.Wrap });
        sp.Children.Add(new TextBlock { Text = Loc.F("{0}, by {1}", r.Trainer, r.By), FontSize = 12, Foreground = B("TextFaintBrush"), Margin = new Thickness(0, 2, 0, 0) });
        if (r.What != null) sp.Children.Add(new TextBlock { Text = Loc.T(r.What), FontSize = 12.5, Foreground = B("TextDimBrush"), TextWrapping = TextWrapping.Wrap, MaxWidth = 620, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) });
        g.Children.Add(sp);
        var copy = new Button
        {
            Style = Res<Style>("GhostButton"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(16, 0, 0, 0), MinWidth = 130,
            Content = Loc.T(r.Code != null ? "Copy code" : "Copy name"),
            ToolTip = r.Code ?? r.Name,
        };
        copy.Click += (_, _) =>
        {
            try { Clipboard.SetText(r.Code ?? r.Name); } catch { }
            MainWindow.Instance.Toast(r.Code != null
                ? Loc.F("Copied {0}. In KovaaK's: Playlists, then paste it as a share code.", r.Code)
                : Loc.T("Name copied. Search it in Aim Lab's playlists."), ToastKind.Success);
        };
        Grid.SetColumn(copy, 1);
        g.Children.Add(copy);
        if (r.Code != null && r.Trainer == "KovaaK's")
        {
            bool mine = S.WarmupCode == r.Code;
            var warm = new Button { Style = Res<Style>("LinkButton"), Content = Loc.T(mine ? "Your warm-up" : "Use as warm-up"), IsEnabled = !mine, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) };
            warm.Click += (_, _) => { S.WarmupCode = r.Code; S.WarmupName = r.Name; TweakEngine.Save(); ShowRoutines(); };
            sp.Children.Add(warm);
        }
        return g;
    }

    UIElement WarmupRow()
    {
        var g = new Grid { Margin = new Thickness(0, 6, 0, 10) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(new TextBlock
        {
            Text = Loc.F("When a shooter starts, Vanta offers a 10-minute warm-up: clicking the notification copies the code for {0} and opens KovaaK's. Not if you trained in the last 3 hours.", Loc.T(S.WarmupName)),
            FontSize = 12.5, Foreground = B("TextDimBrush"), TextWrapping = TextWrapping.Wrap, MaxWidth = 680, HorizontalAlignment = HorizontalAlignment.Left,
        });
        var sw = new CheckBox { Style = Res<Style>("Switch"), IsChecked = S.WarmupPrompt, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(20, 0, 0, 0) };
        sw.Checked += (_, _) => { S.WarmupPrompt = true; TweakEngine.Save(); };
        sw.Unchecked += (_, _) => { S.WarmupPrompt = false; TweakEngine.Save(); };
        Grid.SetColumn(sw, 1);
        g.Children.Add(sw);
        return g;
    }

    // ───────── tips ─────────

    void ShowTips()
    {
        _tips.Children.Clear();
        _tips.Children.Add(Text("What Voltaic (the community behind the KovaaK's and Aim Lab benchmarks) and Aimlabs' coaches agree on.", top: 6, faint: true));
        var grid = new UniformGrid { Columns = 2, Margin = new Thickness(0, 4, 0, 0) };
        foreach (var (title, text) in AimRoutines.Tips)
        {
            var sp = new StackPanel { Margin = new Thickness(0, 14, 24, 0) };
            sp.Children.Add(new TextBlock { Text = Loc.T(title), FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = B("TextBrush") });
            sp.Children.Add(new TextBlock { Text = Loc.T(text), FontSize = 12.5, Foreground = B("TextDimBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0), LineHeight = 18 });
            grid.Children.Add(sp);
        }
        _tips.Children.Add(grid);
    }

    TextBlock Text(string s, double top = 0, bool faint = false) => new()
    {
        Text = Loc.T(s), TextWrapping = TextWrapping.Wrap, FontSize = faint ? 12 : 13, MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left,
        Foreground = B(faint ? "TextFaintBrush" : "TextDimBrush"), Margin = new Thickness(0, top, 0, 0), LineHeight = 19,
    };
}

/// <summary>A run-by-run line of scores, scaled to its own lowest and highest, with the average of the last 5 as a faint line.</summary>
public sealed class ScoreLine : FrameworkElement
{
    public Brush Brush { get; set; } = Brushes.White;
    public Brush Faint { get; set; } = Brushes.Gray;
    IReadOnlyList<double> _v = Array.Empty<double>();
    public void SetValues(IReadOnlyList<double> v) { _v = v ?? Array.Empty<double>(); InvalidateVisual(); }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0 || _v.Count == 0) return;
        double lo = _v.Min(), hi = _v.Max(), span = Math.Max(hi - lo, Math.Abs(hi) * 0.02 + 1e-9);
        Point P(int i, double v) => new(_v.Count == 1 ? w / 2 : i * w / (_v.Count - 1), h - 3 - (v - lo) / span * (h - 6));
        var recent = _v.TakeLast(AimProgress.Window).Average();
        var pen = new Pen(Faint, 1) { DashStyle = DashStyles.Dash };
        pen.Freeze();
        dc.DrawLine(pen, new Point(0, P(0, recent).Y), new Point(w, P(0, recent).Y));
        if (_v.Count == 1) { dc.DrawEllipse(Brush, null, P(0, _v[0]), 2.5, 2.5); return; }
        var geo = new StreamGeometry();
        using (var c = geo.Open())
        {
            c.BeginFigure(P(0, _v[0]), false, false);
            for (int i = 1; i < _v.Count; i++) c.LineTo(P(i, _v[i]), true, true);
        }
        geo.Freeze();
        dc.DrawGeometry(null, new Pen(Brush, 1.6) { LineJoin = PenLineJoin.Round }, geo);
        dc.DrawEllipse(Brush, null, P(_v.Count - 1, _v[^1]), 2.5, 2.5);
    }
}
