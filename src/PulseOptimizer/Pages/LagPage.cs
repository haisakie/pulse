using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Pulse.Core;
using Pulse.Core.Input;
using Pulse.Ui;

namespace Pulse.Pages;

/// <summary>
/// Input lag: one checkup of the settings that really add delay or stutter (refresh rate, mouse acceleration, power plan,
/// overlays, USB and network power saving…), each with a one-click fix that can be undone, plus what's using the
/// processor right now. Nothing here touches a game.
/// </summary>
public sealed class LagPage : UserControl, IPage
{
    static MainWindow W => MainWindow.Instance;

    readonly StackPanel _root = new() { Margin = new Thickness(0, 6, 0, 40) };
    readonly StackPanel _findings = new(), _busy = new();
    readonly TextBlock _headline = new(), _sub = new();
    readonly Button _fixAll;
    List<LagFinding> _list = new();
    bool _checking;

    public LagPage()
    {
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _root };
        // One large verdict ("8 things add lag"), what it means, then the causes, the ones to fix first.
        _headline.Text = Loc.T("Input lag");
        _headline.Style = Res<Style>("H1");
        _root.Children.Add(_headline);
        _root.Children.Add(new TextBlock
        {
            Style = Res<Style>("Sub"), Margin = new Thickness(0, 6, 0, 0), MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Left, TextWrapping = TextWrapping.Wrap,
            Text = Loc.T("The settings that really add delay or stutter, checked on your PC. Each fix is explained and can be undone. Vanta never touches your games or their files."),
        });

        var top = new Border { Margin = new Thickness(0, 18, 0, 12) };
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var head = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        _sub.Style = Res<Style>("Body");
        _sub.FontSize = 16;
        _sub.TextWrapping = TextWrapping.Wrap;
        head.Children.Add(_sub);
        g.Children.Add(head);
        var again = new Button { Style = Res<Style>("GhostButton"), Content = Loc.T("Check again"), Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        again.Click += async (_, _) => await Check();
        Grid.SetColumn(again, 1);
        g.Children.Add(again);
        _fixAll = new Button { Style = Res<Style>("PrimaryButton"), Content = Loc.T("Fix all"), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
        _fixAll.Click += FixAll_Click;
        Grid.SetColumn(_fixAll, 2);
        g.Children.Add(_fixAll);
        top.Child = g;
        _root.Children.Add(top);

        _root.Children.Add(_findings);

        var busyCard = new Border { Style = Res<Style>("Card"), Margin = new Thickness(0, 16, 0, 0) };
        var bsp = new StackPanel();
        bsp.Children.Add(new TextBlock { Style = Res<Style>("CardTitle"), Text = Loc.T("Using your processor right now") });
        bsp.Children.Add(new TextBlock
        {
            Style = Res<Style>("Body"), Margin = new Thickness(0, 4, 0, 8), TextWrapping = TextWrapping.Wrap, Foreground = B("TextFaintBrush"),
            Text = Loc.T("Programs busy in the background take time away from your game. Close the ones you don't need while you play, or turn them off at startup."),
        });
        bsp.Children.Add(_busy);
        busyCard.Child = bsp;
        _root.Children.Add(busyCard);
    }

    T Res<T>(string key) where T : class => (T)FindResource(key);
    Brush B(string key) => Res<Brush>(key);

    public async void OnShown(object parameter) => await Check();

    async Task Check()
    {
        if (_checking) return;
        _checking = true;
        _headline.Text = Loc.T("Checking…");
        _sub.Text = "";
        try
        {
            _list = await Task.Run(LagCheck.Run);
            Render();
            var busy = await Task.Run(() => LagCheck.BusyNow());
            _busy.Children.Clear();
            if (busy.Count == 0)
                _busy.Children.Add(new TextBlock { Style = Res<Style>("Body"), Text = Loc.T("Nothing is busy in the background right now.") });
            foreach (var (name, pct) in busy)
            {
                var row = new Grid { Margin = new Thickness(0, 4, 0, 4) };
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Children.Add(new TextBlock { Style = Res<Style>("Body"), Text = name, Foreground = B("TextBrush") });
                var p = new TextBlock { Style = Res<Style>("Mono"), Text = $"{pct:0}%", Foreground = pct >= 10 ? B("WarnBrush") : B("TextDimBrush") };
                Grid.SetColumn(p, 1);
                row.Children.Add(p);
                _busy.Children.Add(row);
            }
        }
        finally { _checking = false; }
    }

    void Render()
    {
        int fix = _list.Count(f => f.State == LagState.Fix);
        _headline.Text = fix == 0 ? Loc.T("Nothing adding lag") : $"{fix} {Loc.T(fix == 1 ? "thing adds lag" : "things add lag")}";
        _sub.Text = fix == 0
            ? Loc.T("Everything Vanta checks is set up for the lowest delay. Check again after big Windows or driver updates.")
            : Loc.T("Fix them one at a time below, or all at once. A restore point is made first.");
        _fixAll.Visibility = _list.Count(f => f.State == LagState.Fix && f.Monitor == null && f.Action.Length == 0) > 1 ? Visibility.Visible : Visibility.Collapsed;

        _findings.Children.Clear();
        // Ranked: what adds lag first, then what's worth knowing, then what's already right.
        foreach (var f in _list.OrderBy(f => f.State switch { LagState.Fix => 0, LagState.Info => 1, _ => 2 })) _findings.Children.Add(Card(f));
    }

    FrameworkElement Card(LagFinding f)
    {
        var card = new Border { Style = Res<Style>("Card") };
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var dot = new Border
        {
            Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Margin = new Thickness(0, 6, 14, 0), VerticalAlignment = VerticalAlignment.Top,
            Background = f.State switch { LagState.Good => B("GoodBrush"), LagState.Fix => B("WarnBrush"), _ => B("InfoBrush") },
        };
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Style = Res<Style>("CardTitle"), Text = f.Title, TextWrapping = TextWrapping.Wrap });
        text.Children.Add(new TextBlock { Style = Res<Style>("Body"), Text = f.Detail, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0), MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left });
        if (f.Tweak != null && f.State == LagState.Fix && f.Tweak.RestartNote.Length > 0)
            text.Children.Add(new TextBlock { Style = Res<Style>("Body"), FontSize = 12, Foreground = B("TextFaintBrush"), Margin = new Thickness(0, 4, 0, 0), Text = Loc.T(f.Tweak.RestartNote) + "." });
        Grid.SetColumn(text, 1);
        g.Children.Add(dot);
        g.Children.Add(text);
        if ((f.State == LagState.Fix || f.Action.Length > 0) && f.FixText.Length > 0)
        {
            var btn = new Button { Style = Res<Style>("GhostButton"), Content = Loc.T(f.FixText), Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            if (f.Action.Length > 0) { btn.Style = Res<Style>("GhostButton"); btn.Click += (_, _) => W.RunAction(f.Action); }
            else btn.Click += async (_, _) => { btn.IsEnabled = false; await Fix(f); await Check(); };
            Grid.SetColumn(btn, 2);
            g.Children.Add(btn);
        }
        card.Child = g;
        return card;
    }

    static async Task Fix(LagFinding f)
    {
        if (f.Action.Length > 0) { W.RunAction(f.Action); return; }
        if (f.Monitor != null && f.BestMode != null)
        {
            await DisplayFixer.Apply($"{f.Monitor.DeviceName}|{f.BestMode.Width}|{f.BestMode.Height}|{f.BestMode.Hz}");
            return;
        }
        if (f.GameBoost)
        {
            var gs = TweakEngine.State.GameSession ??= new Core.Games.GameSessionSettings();
            gs.GameMode = true;
            TweakEngine.Save();
            GameSessionService.Refresh();
            W.Toast(Loc.T("Game boost is on. It switches on by itself when a game starts."));
            return;
        }
        if (f.NvidiaGames is { Count: > 0 } games)
        {
            var failed = new List<string>();
            await Task.Run(() =>
            {
                foreach (var g in games)
                    try { Core.Games.NvidiaLatency.Apply(g); } catch { failed.Add(g.Name); }
            });
            if (failed.Count > 0) await W.Alert(Loc.T("NVIDIA's driver didn't take every change"), string.Join(", ", failed));
            else W.Toast(Loc.T("Low Latency Mode is Ultra for your games without Reflex"));
            return;
        }
        if (f.Tweak != null) await TweakRunner.Set(f.Tweak, true);
    }

    async void FixAll_Click(object sender, RoutedEventArgs e)
    {
        var todo = _list.Where(f => f.State == LagState.Fix && f.Monitor == null && f.Action.Length == 0).ToList();
        if (todo.Count == 0) return;
        if (!await W.Confirm(Loc.T("Fix everything?"), string.Join("\n", todo.Select(f => "• " + f.Title)) + "\n\n" + Loc.T("Each change can be undone from Undo & restore."), Loc.T("Fix all")))
            return;
        _fixAll.IsEnabled = false;
        foreach (var f in todo.Where(f => f.Tweak == null)) await Fix(f);
        var (_, failed) = await TweakRunner.SetMany(todo.Where(f => f.Tweak != null).Select(f => f.Tweak));
        _fixAll.IsEnabled = true;
        await Check();
        if (failed.Count > 0)
            await W.Alert(Loc.T("Mostly done"), Loc.T("Windows protects these settings on your PC, so they were left as they are:") + "\n\n• " + string.Join("\n• ", failed.Select(Loc.T)));
    }
}
