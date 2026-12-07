using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Pulse.Core;
using Pulse.Core.Declutter;
using Pulse.Ui;

namespace Pulse.Pages;

/// <summary>
/// Clean slate: tick the programs you keep, and Vanta removes everything else, properly (uninstaller, then the startup
/// entries, scheduled tasks, services and folder it leaves behind). Windows and your settings stay as they are, so
/// nothing needs setting up again. The picks are remembered for next time.
/// </summary>
public sealed class CleanSlatePage : UserControl, IPage
{
    static List<string> Saved => TweakEngine.State.Settings.CleanSlateKeep ??= new();
    static MainWindow W => MainWindow.Instance;

    readonly StackPanel _root = new() { Margin = new Thickness(0, 6, 0, 40) };
    readonly StackPanel _list = new(), _clutter = new();
    readonly TextBox _search = new();
    readonly StackPanel _files = new();
    readonly TextBlock _filesNote = new();
    readonly Button _filesGo;
    List<PersonalItem> _personal = new();
    bool _filesLoading;
    readonly Button _clutterAll;
    string _filter = "";
    readonly TextBlock _summary = new(), _status = new();
    readonly Button _go;
    readonly Border _reportCard;
    readonly StackPanel _report = new();
    List<SlateItem> _items = new();
    bool _loading, _running;

    public CleanSlatePage()
    {
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _root };
        _root.Children.Add(new TextBlock { Style = Res<Style>("H1"), Text = Loc.T("Clean slate") });
        _root.Children.Add(new TextBlock
        {
            Style = Res<Style>("Sub"), Margin = new Thickness(0, 6, 0, 0), MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Left, TextWrapping = TextWrapping.Wrap,
            Text = Loc.T("Tick the programs you keep. Vanta removes everything else properly: it runs each uninstaller, then turns off the startup entries, scheduled tasks and services they leave behind, and sends leftover folders to the Recycle Bin. Windows and your settings aren't touched, so nothing needs setting up again."),
        });

        // Windows clutter: ads, suggestions, web results in Start, AI features and data collection, all in one place.
        var clutterCard = new Border { Style = Res<Style>("Card"), Margin = new Thickness(0, 18, 0, 0) };
        var csp = new StackPanel();
        var chead = new Grid();
        chead.ColumnDefinitions.Add(new ColumnDefinition());
        chead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var ctext = new StackPanel();
        ctext.Children.Add(new TextBlock { Style = Res<Style>("CardTitle"), Text = Loc.T("Windows clutter") });
        ctext.Children.Add(new TextBlock
        {
            Style = Res<Style>("Body"), Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap, Foreground = B("TextFaintBrush"),
            Text = Loc.T("Ads, suggested apps, web results in Start, AI features and extra data collection that Windows turns on by itself. Each switch can be turned back on any time."),
        });
        chead.Children.Add(ctext);
        _clutterAll = new Button { Style = Res<Style>("PrimaryButton"), Content = Loc.T("Turn all off"), Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        _clutterAll.Click += ClutterAll_Click;
        Grid.SetColumn(_clutterAll, 1);
        chead.Children.Add(_clutterAll);
        csp.Children.Add(chead);
        _clutter.Margin = new Thickness(0, 10, 0, 0);
        csp.Children.Add(_clutter);
        clutterCard.Child = csp;
        _root.Children.Add(clutterCard);

        _reportCard = new Border { Style = Res<Style>("Card"), Margin = new Thickness(0, 18, 0, 0), Visibility = Visibility.Collapsed, Child = _report };
        _root.Children.Add(_reportCard);

        var bar = new Border { Style = Res<Style>("Card"), Margin = new Thickness(0, 18, 0, 0) };
        var barGrid = new Grid();
        barGrid.ColumnDefinitions.Add(new ColumnDefinition());
        barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        _summary.Style = Res<Style>("CardTitle");
        _status.Style = Res<Style>("Body");
        _status.Margin = new Thickness(0, 4, 0, 0);
        _status.TextWrapping = TextWrapping.Wrap;
        left.Children.Add(_summary);
        left.Children.Add(_status);
        barGrid.Children.Add(left);
        _go = new Button { Style = Res<Style>("PrimaryButton"), Content = Loc.T("Remove the rest"), Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsEnabled = false };
        _go.Click += Go_Click;
        Grid.SetColumn(_go, 1);
        barGrid.Children.Add(_go);
        bar.Child = barGrid;
        _root.Children.Add(bar);

        var card = new Border { Style = Res<Style>("Card"), Margin = new Thickness(0, 16, 0, 0) };
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Style = Res<Style>("CardTitle"), Text = Loc.T("What's installed") });
        sp.Children.Add(new TextBlock
        {
            Style = Res<Style>("Body"), Margin = new Thickness(0, 4, 0, 10), TextWrapping = TextWrapping.Wrap, Foreground = B("TextFaintBrush"),
            Text = Loc.T("Everything installed on this PC is listed. Drivers, shared runtimes (Visual C++, .NET, DirectX, WebView2), anti-cheat and the parts of Windows it needs are at the bottom and always stay. Programs that come with something you keep stay too."),
        });
        _search.Style = Res<Style>("SearchBox");
        _search.Tag = Loc.T("Search programs");
        _search.Margin = new Thickness(0, 0, 0, 4);
        _search.TextChanged += (_, _) => { _filter = _search.Text.Trim(); ShowList(); };
        sp.Children.Add(_search);
        sp.Children.Add(_list);
        card.Child = sp;
        _root.Children.Add(card);

        // Your files: Desktop, Documents, Downloads, Pictures, Videos, Music. Nothing is picked until you pick it.
        var fcard = new Border { Style = Res<Style>("Card"), Margin = new Thickness(0, 16, 0, 0) };
        var fsp = new StackPanel();
        var fhead = new Grid();
        fhead.ColumnDefinitions.Add(new ColumnDefinition());
        fhead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var ftext = new StackPanel();
        ftext.Children.Add(new TextBlock { Style = Res<Style>("CardTitle"), Text = Loc.T("Your files") });
        _filesNote.Style = Res<Style>("Body");
        _filesNote.Margin = new Thickness(0, 4, 0, 0);
        _filesNote.TextWrapping = TextWrapping.Wrap;
        _filesNote.Foreground = B("TextFaintBrush");
        _filesNote.Text = Loc.T("Your Desktop, Documents, Downloads, Pictures, Videos and Music. Tick what you keep. Everything else is deleted for good, after you give permission. Your Vanta clips and the folders of apps you keep always stay.");
        ftext.Children.Add(_filesNote);
        fhead.Children.Add(ftext);
        _filesGo = new Button { Style = Res<Style>("PrimaryButton"), Content = Loc.T("Delete the rest"), Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top, IsEnabled = false };
        _filesGo.Click += FilesGo_Click;
        Grid.SetColumn(_filesGo, 1);
        fhead.Children.Add(_filesGo);
        fsp.Children.Add(fhead);
        _files.Margin = new Thickness(0, 8, 0, 0);
        fsp.Children.Add(_files);
        fcard.Child = fsp;
        _root.Children.Add(fcard);
    }

    T Res<T>(string key) where T : class => (T)FindResource(key);
    Brush B(string key) => Res<Brush>(key);

    public async void OnShown(object parameter)
    {
        ShowClutter();
        if (_loading || _running || _items.Count > 0) return;
        await Load();
    }

    async Task Load()
    {
        _loading = true;
        _summary.Text = Loc.T("Looking at what's installed…");
        _status.Text = "";
        _go.IsEnabled = false;
        _list.Children.Clear();
        var apps = await Task.Run(() => { try { return CleanSlate.Inventory(); } catch { return new List<AppEntry>(); } });
        _items = CleanSlate.Build(apps, new HashSet<string>(Saved, StringComparer.OrdinalIgnoreCase));
        _loading = false;
        ShowList();
        Update();
        _ = LoadFiles();
    }

    void ShowList()
    {
        _list.Children.Clear();
        foreach (var (title, group) in new (string, Func<SlateItem, bool>)[]
        {
            ("Programs", i => i.App.Kind is "Program" or "Leftover"),
            ("Games", i => i.App.Kind == "Game"),
            ("Extras that came with Windows or your PC", i => i.App.Kind == "Suggested"),
            ("Microsoft Store apps", i => i.App.Kind == "Store"),
            ("Kept so Windows and your games keep working", i => i.App.Kind == "Protected"),
        })
        {
            var rows = _items.Where(group).Where(i => _filter.Length == 0 || i.Name.Contains(_filter, StringComparison.CurrentCultureIgnoreCase)).OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList();
            if (rows.Count == 0) continue;
            _list.Children.Add(new TextBlock { Style = Res<Style>("Label"), Text = Loc.T(title).ToUpper(), Margin = new Thickness(0, 14, 0, 6) });
            foreach (var it in rows) _list.Children.Add(Row(it));
        }
        if (_items.Count > 0 && _list.Children.Count == 0)
            _list.Children.Add(new TextBlock { Style = Res<Style>("Body"), Margin = new Thickness(0, 12, 0, 0), Text = Loc.T("No programs match your search.") });
        if (_items.Count == 0)
            _list.Children.Add(new TextBlock { Style = Res<Style>("Body"), Text = Loc.T("Vanta couldn't read the list of installed programs. Try again in a moment.") });
    }

    FrameworkElement Row(SlateItem it)
    {
        var g = new Grid { Margin = new Thickness(0, 2, 0, 2), MinHeight = 40 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var box = new CheckBox { Style = Res<Style>("Tick"), IsChecked = it.Kept, IsEnabled = !it.Locked, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        System.Windows.Automation.AutomationProperties.SetName(box, Loc.T("Keep") + " " + it.Name);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var name = new TextBlock { Style = Res<Style>("Body"), Text = it.Name, FontWeight = FontWeights.SemiBold, Foreground = B("TextBrush"), TextTrimming = TextTrimming.CharacterEllipsis };
        var detail = new TextBlock { Style = Res<Style>("Body"), FontSize = 12, Foreground = B("TextFaintBrush") };
        text.Children.Add(name);
        text.Children.Add(detail);
        var right = new TextBlock { Style = Res<Style>("Body"), VerticalAlignment = VerticalAlignment.Center, Foreground = B("TextDimBrush"), Margin = new Thickness(12, 0, 0, 0) };
        void Paint()
        {
            box.IsChecked = it.Kept;
            box.IsEnabled = !it.Locked;
            name.Opacity = it.Kept ? 1 : 0.62;
            var d = it.Detail.Length > 0 ? it.Detail : it.Kept ? "Keeping" : "Will be removed";
            detail.Text = Loc.T(d);
            right.Text = it.App.Size > 0 ? Format.Bytes(it.App.Size) : "";
        }
        Paint();
        it.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(SlateItem.Keep)) Paint(); };
        box.Click += (_, _) =>
        {
            if (it.Locked) return;
            it.Keep = box.IsChecked == true ? SlateKeep.Chosen : SlateKeep.No;
            CleanSlate.Resolve(_items);
            foreach (var x in _items) x.Raise(nameof(SlateItem.Keep));
            SaveKeep();
            Update();
        };
        Grid.SetColumn(box, 0); Grid.SetColumn(text, 1); Grid.SetColumn(right, 2);
        g.Children.Add(box); g.Children.Add(text); g.Children.Add(right);
        return g;
    }

    static readonly string[] ClutterIds = { "suggestions", "more-ads", "ad-id", "web-search", "widgets", "ai-off", "start-clean", "data-collection", "telemetry", "background-apps-2" };

    static List<Tweak> ClutterTweaks()
    {
        var list = new List<Tweak>();
        foreach (var id in ClutterIds)
        {
            var t = TweakCatalog.All.FirstOrDefault(x => x.Id == id);
            if (t == null || !t.GateStatus.Met) continue;
            try { TweakEngine.Refresh(t); } catch { }
            list.Add(t);
        }
        return list;
    }

    async void ShowClutter()
    {
        var tweaks = await Task.Run(ClutterTweaks);
        _clutter.Children.Clear();
        foreach (var t in tweaks)
        {
            var g = new Grid { Margin = new Thickness(0, 6, 0, 6) };
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var tx = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            tx.Children.Add(new TextBlock { Style = Res<Style>("Body"), Text = Loc.T(t.Title), FontWeight = FontWeights.SemiBold, Foreground = B("TextBrush"), TextWrapping = TextWrapping.Wrap });
            if (!string.IsNullOrEmpty(t.Summary))
                tx.Children.Add(new TextBlock { Style = Res<Style>("Body"), FontSize = 12, Foreground = B("TextFaintBrush"), Text = Loc.T(t.Summary), TextWrapping = TextWrapping.Wrap });
            var sw = new CheckBox { Style = Res<Style>("Switch"), IsChecked = t.IsOn, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
            System.Windows.Automation.AutomationProperties.SetName(sw, Loc.T(t.Title));
            var tw = t;
            sw.Click += async (_, _) => { sw.IsEnabled = false; await TweakRunner.Set(tw, sw.IsChecked == true); sw.IsChecked = tw.IsOn; sw.IsEnabled = true; UpdateClutterButton(tweaks); };
            Grid.SetColumn(sw, 1);
            g.Children.Add(tx);
            g.Children.Add(sw);
            _clutter.Children.Add(g);
        }
        UpdateClutterButton(tweaks);
    }

    void UpdateClutterButton(List<Tweak> tweaks)
    {
        int left = tweaks.Count(t => !t.IsOn);
        _clutterAll.IsEnabled = left > 0;
        _clutterAll.Content = left > 0 ? $"{Loc.T("Turn all off")} ({left})" : Loc.T("All off");
    }

    async void ClutterAll_Click(object sender, RoutedEventArgs e)
    {
        var todo = (await Task.Run(ClutterTweaks)).Where(t => !t.IsOn).ToList();
        if (todo.Count == 0) return;
        _clutterAll.IsEnabled = false;
        var (done, failed) = await TweakRunner.SetMany(todo);
        ShowClutter();
        if (failed.Count == 0) W.Toast($"{Loc.T("Turned off")} {done} {Loc.T("kinds of Windows clutter")}.");
        else await W.Alert(Loc.T("Mostly done"),
            $"{Loc.T("Turned off")} {done}. " + Loc.T("Windows protects these settings on your PC, so they were left as they are:") + "\n\n• " +
            string.Join("\n• ", failed.Select(Loc.T)) + "\n\n" + Loc.T("Nothing was left half-changed."));
    }

    // ───────── Your files ─────────

    async Task LoadFiles()
    {
        if (_filesLoading) return;
        _filesLoading = true;
        _files.Children.Clear();
        _files.Children.Add(new TextBlock { Style = Res<Style>("Body"), Text = Loc.T("Measuring your folders…"), Margin = new Thickness(0, 6, 0, 0) });
        var kept = _items.Where(i => i.Kept && i.App.Kind != "Protected").Select(i => i.Name).ToList();
        _personal = await Task.Run(() => { try { return PersonalFiles.List(kept); } catch { return new List<PersonalItem>(); } });
        _filesLoading = false;
        ShowFiles();
    }

    void ShowFiles()
    {
        _files.Children.Clear();
        if (_personal.Any(p => PersonalFiles.InOneDrive(p.Path)))
            _files.Children.Add(new TextBlock
            {
                Style = Res<Style>("Body"), TextWrapping = TextWrapping.Wrap, Foreground = B("WarnBrush"), Margin = new Thickness(0, 4, 0, 6),
                Text = Loc.T("Some of these folders are synced with OneDrive. Removing something there removes it from OneDrive on all your devices too."),
            });
        foreach (var group in _personal.GroupBy(p => p.Folder))
        {
            var items = group.OrderByDescending(p => p.Size).ToList();
            var hg = new Grid { Margin = new Thickness(0, 16, 0, 6) };
            hg.ColumnDefinitions.Add(new ColumnDefinition());
            hg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            hg.Children.Add(new TextBlock { Style = Res<Style>("Label"), Text = $"{Loc.T(group.Key).ToUpper()} · {items.Count} · {Format.Bytes(items.Sum(i => i.Size))}" });
            var removable = items.Where(i => i.KeptBecause.Length == 0).ToList();
            var all = new Button { Style = Res<Style>("LinkButton"), Content = Loc.T("Keep all") };
            all.Click += (_, _) =>
            {
                bool to = removable.Any(i => !i.Keep);
                foreach (var i in removable) i.Keep = to;
                all.Content = Loc.T(to ? "Keep none" : "Keep all");
                UpdateFiles();
            };
            Grid.SetColumn(all, 1);
            hg.Children.Add(all);
            _files.Children.Add(hg);
            foreach (var it in items.Take(60)) _files.Children.Add(FileRow(it));
            if (items.Count > 60)
                _files.Children.Add(new TextBlock { Style = Res<Style>("Body"), FontSize = 12, Foreground = B("TextFaintBrush"), Margin = new Thickness(0, 4, 0, 0),
                    Text = Loc.F("And {0} smaller items, which go unless you press Keep all.", items.Count - 60) });
        }
        if (_personal.Count == 0)
            _files.Children.Add(new TextBlock { Style = Res<Style>("Body"), Text = Loc.T("Your folders are already empty."), Margin = new Thickness(0, 6, 0, 0) });
        UpdateFiles();
    }

    FrameworkElement FileRow(PersonalItem it)
    {
        var g = new Grid { Margin = new Thickness(0, 2, 0, 2), MinHeight = 36 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bool locked = it.KeptBecause.Length > 0;
        var box = new CheckBox { Style = Res<Style>("Tick"), IsChecked = locked || it.Keep, IsEnabled = !locked, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        System.Windows.Automation.AutomationProperties.SetName(box, Loc.T("Keep") + " " + it.Name);
        box.Click += (_, _) => { it.Keep = box.IsChecked == true; UpdateFiles(); };
        it.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(PersonalItem.Keep)) box.IsChecked = it.Keep; };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Style = Res<Style>("Body"), Text = it.Name, Foreground = B("TextBrush"), TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(new TextBlock { Style = Res<Style>("Body"), FontSize = 12, Foreground = B("TextFaintBrush"),
            Text = locked ? Loc.T(it.KeptBecause) : Loc.F(it.IsFolder ? "Folder · changed {0}" : "File · changed {0}", it.Modified.ToString("MMM d, yyyy")) });
        var size = new TextBlock { Style = Res<Style>("Body"), Foreground = B("TextDimBrush"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), Text = it.Size > 0 ? Format.Bytes(it.Size) : "" };
        Grid.SetColumn(text, 1); Grid.SetColumn(size, 2);
        g.Children.Add(box); g.Children.Add(text); g.Children.Add(size);
        return g;
    }

    void UpdateFiles()
    {
        var pick = _personal.Where(p => p.Goes).ToList();
        _filesGo.IsEnabled = pick.Count > 0;
        _filesGo.Content = pick.Count > 0 ? Loc.F("Delete {0} ({1})", pick.Count, Format.Bytes(pick.Sum(p => p.Size))) : Loc.T("Nothing to delete");
    }

    async void FilesGo_Click(object sender, RoutedEventArgs e)
    {
        var pick = _personal.Where(p => p.Goes).ToList();
        if (pick.Count == 0) return;
        var byFolder = string.Join("\n", pick.GroupBy(p => p.Folder).Select(g => $"• {Loc.T(g.Key)}: {g.Count()} {Loc.T(g.Count() == 1 ? "item" : "items")} ({Format.Bytes(g.Sum(p => p.Size))})"));
        var kept = _personal.Count(p => !p.Goes);
        if (!await W.Confirm(Loc.F("Delete {0} items for good?", pick.Count),
                byFolder + "\n\n" +
                Loc.F("That's {0} in all. They won't go to the Recycle Bin and can't be brought back. The {1} items you kept stay.", Format.Bytes(pick.Sum(p => p.Size)), kept) +
                (pick.Any(p => PersonalFiles.InOneDrive(p.Path)) ? "\n\n" + Loc.T("Some are in OneDrive, so they're deleted from OneDrive on your other devices too.") : ""),
                Loc.T("Yes, delete them"), Loc.T("Cancel")))
            return;
        _filesGo.IsEnabled = false;
        W.ShowBusy(Loc.T("Deleting your files"), Loc.T("Deleting everything you didn't keep."), Loc.T("Starting…"));
        var progress = new Progress<string>(m => W.SetBusyStatus(m));
        (int moved, long bytes, List<string> failed) r;
        try { r = await PersonalFiles.DeleteAsync(pick, progress); }
        finally { W.HideOverlay(); }
        if (r.failed.Count == 0) W.Toast(Loc.F("Deleted {0} items, {1} freed.", r.moved, Format.Bytes(r.bytes)));
        else await W.Alert(Loc.T("Mostly done"), Loc.F("Deleted {0} items, {1} freed.", r.moved, Format.Bytes(r.bytes)) + "\n\n" +
            Loc.T("These were in use or Windows didn't allow it, so they stayed:") + "\n• " + string.Join("\n• ", r.failed.Take(12)));
        await LoadFiles();
    }

    void SaveKeep()
    {
        Saved.Clear();
        Saved.AddRange(_items.Where(i => i.Keep == SlateKeep.Chosen).Select(i => i.Name));
        TweakEngine.Save();
    }

    void Update()
    {
        var gone = _items.Where(i => !i.Kept).ToList();
        int keep = _items.Count - gone.Count;
        long bytes = gone.Sum(i => i.App.Size);
        _summary.Text = gone.Count == 0 ? Loc.T("Everything stays") : $"{Loc.T("Keeping")} {keep} · {Loc.T("removing")} {gone.Count}" + (bytes > 0 ? $" ({Format.Bytes(bytes)})" : "");
        _status.Text = Saved.Count == 0
            ? Loc.T("Nothing is ticked yet. Tick each program you want to keep, like your browser, games and the apps you use every day.")
            : Loc.T("Your picks are remembered. A restore point is made before anything is removed.");
        _go.IsEnabled = !_running && gone.Count > 0 && Saved.Count > 0;
        _go.Content = gone.Count > 0 ? $"{Loc.T("Remove")} {gone.Count}" : Loc.T("Remove the rest");
    }

    async void Go_Click(object sender, RoutedEventArgs e)
    {
        var gone = _items.Where(i => !i.Kept).ToList();
        if (gone.Count == 0) return;
        var names = string.Join(", ", gone.Take(8).Select(i => i.Name)) + (gone.Count > 8 ? $" {Loc.T("and")} {gone.Count - 8} {Loc.T("more")}" : "");
        if (!await W.Confirm($"{Loc.T("Remove")} {gone.Count} {Loc.T("programs")}?",
                Loc.T("These will be uninstalled:") + " " + names + ".\n\n" +
                Loc.T("Some uninstallers may open a window you have to click through. Programs you removed can be installed again later, but their settings may not come back. A restore point is made first."),
                Loc.T("Remove them")))
            return;

        _running = true;
        _go.IsEnabled = false;
        await TweakRunner.EnsureRestorePoint();
        W.ShowBusy(Loc.T("Clean slate"), Loc.T("Removing the programs you didn't keep. You can keep using your PC, but don't turn it off."), Loc.T("Starting…"));
        var progress = new Progress<string>(s => W.SetBusyStatus(s));
        SlateReport report;
        try { report = await CleanSlate.RunAsync(_items, progress, CancellationToken.None); }
        finally { W.HideOverlay(); _running = false; }
        ShowReport(report);
        W.Toast($"{Loc.T("Removed")} {report.Removed.Count} {Loc.T("programs")}" + (report.Freed > 0 ? $", {Format.Bytes(report.Freed)} {Loc.T("freed")}." : "."));
        await Load();
    }

    void ShowReport(SlateReport r)
    {
        _report.Children.Clear();
        _report.Children.Add(new TextBlock { Style = Res<Style>("CardTitle"), Text = Loc.T("Done") });
        var lines = new List<string>
        {
            $"{r.Removed.Count} {Loc.T("programs removed")}" + (r.Freed > 0 ? $", {Format.Bytes(r.Freed)} {Loc.T("freed")}" : ""),
        };
        if (r.StartupOff > 0) lines.Add($"{r.StartupOff} {Loc.T("leftover startup entries turned off")}");
        if (r.TasksOff > 0) lines.Add($"{r.TasksOff} {Loc.T("leftover scheduled tasks turned off")}");
        if (r.ServicesOff > 0) lines.Add($"{r.ServicesOff} {Loc.T("leftover services turned off")}");
        if (r.FoldersRecycled > 0) lines.Add($"{r.FoldersRecycled} {Loc.T("leftover folders sent to the Recycle Bin")}");
        foreach (var l in lines) _report.Children.Add(new TextBlock { Style = Res<Style>("Body"), Text = "• " + l, Margin = new Thickness(0, 4, 0, 0) });
        if (r.Failed.Count > 0)
        {
            _report.Children.Add(new TextBlock { Style = Res<Style>("Body"), Margin = new Thickness(0, 12, 0, 0), FontWeight = FontWeights.SemiBold, Text = Loc.T("Couldn't remove") });
            foreach (var (name, why) in r.Failed)
                _report.Children.Add(new TextBlock { Style = Res<Style>("Body"), TextWrapping = TextWrapping.Wrap, Text = $"• {name}: {why}", Foreground = B("TextDimBrush"), Margin = new Thickness(0, 4, 0, 0) });
        }
        _report.Children.Add(new TextBlock
        {
            Style = Res<Style>("Body"), Margin = new Thickness(0, 12, 0, 0), TextWrapping = TextWrapping.Wrap, Foreground = B("TextFaintBrush"),
            Text = Loc.T("Want to undo it? Undo & restore has the restore point Vanta made, and turned-off tasks and services can be switched back on there or in Windows."),
        });
        _reportCard.Visibility = Visibility.Visible;
    }
}
