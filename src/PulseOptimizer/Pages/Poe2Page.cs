using System.Globalization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Pulse.Core;
using Pulse.Core.Poe2;
using Pulse.Ui;
using L = Pulse.Ui.Poe2Look;

namespace Pulse.Pages;

/// <summary>
/// Path of Exile 2: import a build from a guide (PoE Vault's planner, pobb.in, poe.ninja, Maxroll, poe2db or a Path of
/// Building code), send it to the game's own Build Planner (the game then highlights the passive tree, skills and
/// gear for your level), and follow it with a small guide over the game. Three steps along the top; the build's
/// stages as a journey with your level on it; each stage's skills, passives and gear below. In the game's own
/// colours: dark bronze, parchment and gold, drawn by Vanta.
/// </summary>
public sealed class Poe2Page : UserControl, IPage
{
    static Poe2Settings S => TweakEngine.State.Poe2 ??= new Poe2Settings();

    readonly StackPanel _root = new() { Margin = new Thickness(0, 6, 0, 40) };
    int _stage = -1;
    string _status = "", _statusKind = "";
    bool _sent;

    public Poe2Page()
    {
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _root };
        Poe2Service.Changed += () => Dispatcher.BeginInvoke(() => { if (IsVisible) Build(); });
    }

    public void OnShown(object parameter) => Build();

    void Build()
    {
        try { BuildPage(); }
        catch (Exception ex)
        {
            App.CrashLog("poe2 page", ex);
            _root.Children.Clear();
            var retry = L.QuietButton(Loc.T("Try again"));
            retry.HorizontalAlignment = HorizontalAlignment.Left; retry.Margin = new Thickness(0, 12, 0, 0);
            retry.Click += (_, _) => Build();
            var sp = new StackPanel();
            sp.Children.Add(L.Text(Loc.T("This page didn't load. Your build is still saved."), 13.5, L.Warn, null, true));
            sp.Children.Add(retry);
            _root.Children.Add(L.Panel(sp));
        }
    }

    void BuildPage()
    {
        _root.Children.Clear();
        var build = Poe2Service.Build;
        _sent = build != null && File.Exists(System.IO.Path.Combine(BuildGuide.PlannerFolder, FileName(build)));
        _root.Children.Add(Hero(build));
        _root.Children.Add(Steps(build));
        if (build == null) return;

        var stages = Poe2Service.Stages;
        var now = Poe2Service.CurrentStage;
        if (_stage < 0 || _stage >= stages.Count) _stage = now != null ? stages.IndexOf(now) : 0;
        if (stages.Count > 1) _root.Children.Add(Journey(stages, now));
        var stage = stages[_stage];

        var cols = new Grid();
        cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star) });
        cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 300 });
        var left = new StackPanel(); var right = new StackPanel();
        Grid.SetColumn(right, 2);
        cols.Children.Add(left); cols.Children.Add(right);
        left.Children.Add(Skills(stage));
        left.Children.Add(Passives(stages, _stage));
        if (build.Items.Count > 0) right.Children.Add(Gear(build, stage));
        right.Children.Add(InGame());
        _root.Children.Add(cols);
        if (build.Notes.Length > 0) _root.Children.Add(Notes(build.Notes));
    }

    static string Name(PobBuild b) => string.IsNullOrEmpty(b.MainSkill) ? b.Title : b.Title + " · " + b.MainSkill;
    static string FileName(PobBuild b) => BuildGuide.ToBuildFile(b, Name(b)).FileName;

    // ───────── Top: the build, and where you are ─────────

    UIElement Hero(PobBuild build)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var kicker = L.Text(Loc.T("Path of Exile 2 · Build guide"), 13, L.Gold, FontWeights.Normal, false, true);
        Typography.SetCapitals(kicker, FontCapitals.SmallCaps);
        left.Children.Add(kicker);

        var title = new TextBlock { FontFamily = L.Serif, FontSize = 40, Foreground = L.Ink, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
        if (build == null)
        {
            title.Text = Loc.T("Bring your build into the game");
            title.FontSize = 36;
            left.Children.Add(title);
            left.Children.Add(L.Text(Loc.T("Paste a build from any guide. Vanta puts it in the game's own Build Planner, so the game highlights your passives, skills and gear for your level, and keeps a small guide on screen while you play."), 14, L.Dim, null, true).Also(t => { t.Margin = new Thickness(0, 10, 0, 20); t.MaxWidth = 600; t.HorizontalAlignment = HorizontalAlignment.Left; t.LineHeight = 22; }));
            left.Children.Add(ImportBox());
        }
        else
        {
            title.Inlines.Add(new System.Windows.Documents.Run(build.Title));
            if (build.MainSkill.Length > 0) title.Inlines.Add(new System.Windows.Documents.Run("  " + build.MainSkill) { Foreground = L.GoldBright });
            left.Children.Add(title);
            var final = Poe2Service.Stages.LastOrDefault(s => s.Tree != null)?.Tree;
            var meta = new List<string> { build.Class };
            if (final != null) meta.Add(Loc.F("{0} passives", final.Nodes.Count));
            if (Poe2Service.Stages.Count > 1) meta.Add(Loc.F("{0} stages", Poe2Service.Stages.Count));
            meta.Add(SourceName());
            left.Children.Add(L.Text(string.Join("   ◆   ", meta.Where(x => !string.IsNullOrEmpty(x))), 13.5, L.Dim).Also(t => t.Margin = new Thickness(0, 8, 0, 0)));
        }
        if (_status.Length > 0)
            left.Children.Add(L.Text(_status, 13, _statusKind == "bad" ? L.Warn : _statusKind == "good" ? L.Good : L.Dim, null, true).Also(t => { t.Margin = new Thickness(0, 14, 0, 0); t.MaxWidth = 640; t.HorizontalAlignment = HorizontalAlignment.Left; }));
        g.Children.Add(left);
        var art = L.Sigil(build == null ? 170 : 140);
        art.Margin = new Thickness(24, -14, 0, -14);
        art.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(art, 1);
        g.Children.Add(art);

        // An ember glow low in the panel, behind the sigil.
        var host = new Grid();
        host.Children.Add(new Border { Background = new RadialGradientBrush(Color.FromArgb(0x38, 0xA4, 0x4A, 0x18), Colors.Transparent) { Center = new Point(0.82, 0.9), GradientOrigin = new Point(0.82, 0.9), RadiusX = 0.55, RadiusY = 0.9 } });
        host.Children.Add(new Border { Padding = new Thickness(32, 28, 32, 28), Child = g });
        return L.Panel(host, new Thickness(0), new Thickness(0, 0, 0, 14));
    }

    string SourceName()
    {
        if (S.Code.StartsWith(PobBuild.VaultPrefix, StringComparison.Ordinal)) return Loc.T("from PoE Vault");
        return S.Source.Length > 0 && Uri.TryCreate(S.Source, UriKind.Absolute, out var u) ? Loc.F("from {0}", u.Host.Replace("www.", "")) : Loc.T("from a Path of Building code");
    }

    UIElement ImportBox()
    {
        var sp = new StackPanel { MaxWidth = 660, HorizontalAlignment = HorizontalAlignment.Left };
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var box = new TextBox
        {
            Height = 44, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(12, 0, 12, 0), FontSize = 13.5,
            Background = new SolidColorBrush(Color.FromArgb(0xCC, 0x0B, 0x09, 0x07)), Foreground = L.Ink, CaretBrush = L.GoldBright,
            BorderBrush = L.GoldLine, BorderThickness = new Thickness(1),
        };
        var hint = L.Text(Loc.T("Paste a build link or Path of Building code"), 13.5, L.Faint);
        hint.IsHitTestVisible = false; hint.VerticalAlignment = VerticalAlignment.Center; hint.Margin = new Thickness(15, 0, 0, 0);
        box.TextChanged += (_, _) => hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var hold = new Grid(); hold.Children.Add(box); hold.Children.Add(hint);
        row.Children.Add(hold);
        var go = L.GoldButton(Loc.T("Import"));
        go.Margin = new Thickness(10, 0, 0, 0);
        Grid.SetColumn(go, 1);
        row.Children.Add(go);
        async void Import()
        {
            var text = box.Text.Trim();
            if (text.Length == 0) return;
            go.IsEnabled = false; _status = Loc.T("Reading the build…"); _statusKind = "";
            try
            {
                var code = await PobBuild.CodeFrom(text);
                var b = PobBuild.FromCode(code);
                S.Code = code; S.Source = Uri.TryCreate(text, UriKind.Absolute, out _) && !code.StartsWith(PobBuild.VaultPrefix, StringComparison.Ordinal) ? text : ""; S.Imported = DateTime.Now;
                TweakEngine.Save();
                TweakEngine.AddLog("games", $"Path of Exile 2 build imported: {b.Title} {b.MainSkill}".Trim());
                _stage = -1;
                _status = Loc.T("Imported. Next: send it to the game's Build Planner."); _statusKind = "good";
                Poe2Overlay.Update();
            }
            catch (FormatException) { _status = Loc.T("That isn't a build. Copy the whole Path of Building code, or the build's link."); _statusKind = "bad"; }
            catch (InvalidOperationException ex) { _status = Loc.T(ex.Message); _statusKind = "bad"; }
            catch (Exception) { _status = Loc.T("Couldn't read that build. Check the link, or paste the Path of Building code itself."); _statusKind = "bad"; }
            Build();
        }
        go.Click += (_, _) => Import();
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Import(); };
        sp.Children.Add(row);
        var sites = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        sites.Children.Add(L.Text(Loc.T("Works with"), 12, L.Faint).Also(t => { t.Margin = new Thickness(0, 3, 10, 0); }));
        foreach (var s in new[] { "PoE Vault planner", "pobb.in", "poe.ninja", "Maxroll", "poe2db", "Path of Building code" })
            sites.Children.Add(L.Tag(s, L.Dim, 11.5));
        sp.Children.Add(sites);
        return sp;
    }

    // ───────── The three steps ─────────

    UIElement Steps(PobBuild build)
    {
        var g = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, 0, 14) };
        bool imported = build != null, playing = Poe2Service.Running;
        void Step(int n, string title, string text, bool done, bool current, Button action = null)
        {
            var sp = new StackPanel();
            var head = new StackPanel { Orientation = Orientation.Horizontal };
            var mark = new Grid { Width = 26, Height = 26, Margin = new Thickness(0, 0, 10, 0) };
            mark.Children.Add(L.Diamond(26, done ? L.Gold : current ? L.Chip : Brushes.Transparent, done || current ? L.Gold : L.GoldLine));
            mark.Children.Add(new TextBlock { Text = done ? "✓" : n.ToString(CultureInfo.InvariantCulture), FontSize = 12, FontWeight = FontWeights.Bold, Foreground = done ? new SolidColorBrush(Color.FromRgb(0x1A, 0x13, 0x0C)) : current ? L.GoldBright : L.Faint, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            head.Children.Add(mark);
            var t = L.Text(Loc.T(title), 16, done || current ? L.Ink : L.Dim, null, false, true);
            t.VerticalAlignment = VerticalAlignment.Center;
            head.Children.Add(t);
            sp.Children.Add(head);
            sp.Children.Add(L.Text(text, 12.5, L.Dim, null, true).Also(x => { x.Margin = new Thickness(36, 6, 0, 0); x.LineHeight = 19; }));
            if (action != null) { action.Margin = new Thickness(36, 12, 0, 0); action.HorizontalAlignment = HorizontalAlignment.Left; sp.Children.Add(action); }
            var p = L.Panel(sp, new Thickness(18, 16, 18, 18), new Thickness(0, 0, n < 3 ? 12 : 0, 0));
            if (current) p.BorderBrush = L.Gold;
            g.Children.Add(p);
        }
        Step(1, "Import your build", imported ? Loc.F("{0}, {1}.", Name(build), SourceName()) : Loc.T("Paste a link or code above."), imported, !imported,
            imported ? L.QuietButton(Loc.T("Change build")).Also(b => b.Click += (_, _) => { S.Code = ""; S.Source = ""; TweakEngine.Save(); _stage = -1; _status = ""; Poe2Overlay.Update(); Build(); }) : null);
        Button send = null;
        if (imported) { send = _sent ? L.QuietButton(Loc.T("Send again")) : L.GoldButton(Loc.T("Send to the game")); send.Click += (_, _) => SendToGame(build); }
        Step(2, "Send it to the game",
            _sent ? Loc.F("In the game, open the Build Planner and pick \"{0}\". The game highlights your passives, skills and gear.", Name(build))
                  : Loc.T("Vanta writes it into the game's own Build Planner, so the game highlights it as you level."),
            _sent, imported && !_sent, send);
        Step(3, "Play",
            playing ? Loc.F("Playing{0}. {1}", Poe2Service.Level > 0 ? " · " + Loc.F("level {0}", Poe2Service.Level) : "", S.ShowGuide ? Loc.T("The guide is on screen; drag it anywhere.") : Loc.T("The guide over the game is off."))
                    : Loc.T("Start the game in windowed fullscreen: a small guide shows your stage, skills and gear to look for."),
            false, imported && _sent);
        return g;
    }

    void SendToGame(PobBuild build)
    {
        try
        {
            var name = Name(build);
            var e = BuildGuide.ToBuildFile(build, name, S.Source.Length > 0 ? S.Source : null);
            BuildGuide.SendToGame(e);
            TweakEngine.AddLog("games", $"Sent \"{name}\" to Path of Exile 2's Build Planner");
            _status = e.Unmapped > 0 ? Loc.F("Sent. {0} passives weren't recognised (the tree changed since this build was made) and were left out.", e.Unmapped) : Loc.T("Sent to the game's Build Planner.");
            _statusKind = e.Unmapped > 0 ? "" : "good";
        }
        catch (Exception ex)
        {
            App.CrashLog("poe2 send", ex);
            _status = Loc.T("Couldn't write to the game's Build Planner folder (Documents › My Games › Path of Exile 2). Start the game once, then try again.");
            _statusKind = "bad";
        }
        Build();
    }

    // ───────── The journey: stages by level ─────────

    UIElement Journey(List<BuildStage> stages, BuildStage now)
    {
        var sp = new StackPanel();
        sp.Children.Add(L.Heading(Loc.T("Your journey"), Poe2Service.Level > 0 ? Loc.F("you're level {0}", Poe2Service.Level) : Loc.T("pick a stage")));
        var track = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        for (int i = 0; i < stages.Count; i++) track.ColumnDefinitions.Add(new ColumnDefinition());
        int nowIndex = now == null || Poe2Service.Level <= 0 ? -1 : stages.IndexOf(now);
        var line = new Border { Height = 2, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(40, 13, 40, 0), Background = L.GoldLine };
        Grid.SetColumnSpan(line, stages.Count);
        track.Children.Add(line);
        for (int i = 0; i < stages.Count; i++)
        {
            int k = i;
            var s = stages[i];
            bool past = nowIndex >= 0 && i < nowIndex, here = i == nowIndex, picked = i == _stage;
            var stop = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Cursor = Cursors.Hand, Background = Brushes.Transparent, Margin = new Thickness(4, 0, 4, 0) };
            var dot = new Grid { Width = 28, Height = 28 };
            if (picked) dot.Children.Add(new Ellipse { Fill = new RadialGradientBrush(Color.FromArgb(0x66, 0xE6, 0xA9, 0x5A), Colors.Transparent), Margin = new Thickness(-8) });
            dot.Children.Add(L.Diamond(picked ? 22 : 16, here || past ? L.Gold : new SolidColorBrush(Color.FromRgb(0x1A, 0x15, 0x10)), picked ? L.GoldBright : L.Gold));
            stop.Children.Add(dot);
            var t = L.Text(s.Title, 13, picked ? L.GoldBright : here ? L.Ink : L.Dim, picked ? FontWeights.SemiBold : FontWeights.Normal, false, true);
            t.HorizontalAlignment = HorizontalAlignment.Center; t.TextAlignment = TextAlignment.Center; t.Margin = new Thickness(0, 6, 0, 0);
            stop.Children.Add(t);
            var lv = L.Text(here ? Loc.T("You are here") : s.To >= 100 ? Loc.F("Level {0}+", s.From) : Loc.F("Levels {0}–{1}", s.From, s.To), 11.5, here ? L.Good : L.Faint);
            lv.HorizontalAlignment = HorizontalAlignment.Center;
            stop.Children.Add(lv);
            stop.MouseLeftButtonUp += (_, _) => { if (_stage != k) { _stage = k; Build(); } };
            stop.ToolTip = Loc.T("Show this stage");
            Grid.SetColumn(stop, i);
            track.Children.Add(stop);
        }
        sp.Children.Add(track);
        return L.Panel(sp, new Thickness(22, 16, 22, 18));
    }

    // ───────── The stage ─────────

    UIElement Skills(BuildStage stage)
    {
        var sp = new StackPanel();
        var skills = stage.Skills?.Skills.Where(s => s.Enabled && s.Main != null).ToList() ?? new();
        sp.Children.Add(L.Heading(Loc.T("Skills"), stage.Title));
        if (skills.Count == 0) sp.Children.Add(L.Text(Loc.T("This stage has no skills in the build."), 13, L.Faint));
        for (int i = 0; i < skills.Count; i++)
        {
            var sk = skills[i];
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.Children.Add(L.GemSocket(30, true).Also(s => { s.VerticalAlignment = VerticalAlignment.Top; s.Margin = new Thickness(0, 1, 0, 0); }));
            var body = new StackPanel { Margin = new Thickness(14, 0, 0, 0) };
            var name = new TextBlock { FontFamily = L.Serif, FontSize = 17, Foreground = L.Ink };
            name.Inlines.Add(new System.Windows.Documents.Run(sk.Main.Name));
            if (sk.Main.Level > 1) name.Inlines.Add(new System.Windows.Documents.Run("   " + Loc.F("level {0}", sk.Main.Level)) { FontFamily = new FontFamily("Segoe UI"), FontSize = 12, Foreground = L.Faint });
            body.Children.Add(name);
            var sup = sk.Supports.ToList();
            if (sup.Count > 0)
            {
                // Linked supports: a socket chain.
                var wrap = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
                foreach (var gm in sup)
                {
                    var link = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 12, 8) };
                    link.Children.Add(L.GemSocket(12, false));
                    link.Children.Add(L.Text(gm.Name.Replace(" Support", ""), 12.5, gm.Support ? L.Dim : L.Ink).Also(t => { t.Margin = new Thickness(6, 0, 0, 0); t.VerticalAlignment = VerticalAlignment.Center; }));
                    wrap.Children.Add(link);
                }
                body.Children.Add(wrap);
            }
            Grid.SetColumn(body, 1);
            row.Children.Add(body);
            sp.Children.Add(new Border { Padding = new Thickness(12, 10, 12, 4), CornerRadius = new CornerRadius(4), Background = L.Row, Child = row, Margin = new Thickness(0, i == 0 ? 0 : 8, 0, 0) });
        }
        return L.Panel(sp);
    }

    UIElement Passives(List<BuildStage> stages, int index)
    {
        var sp = new StackPanel();
        var all = BuildGuide.PassivesOf(stages[index].Tree);
        var fresh = BuildGuide.NewIn(stages, index).Select(p => p.PobId).ToHashSet();
        sp.Children.Add(L.Heading(Loc.T("Passive tree"), stages[index].Tree == null ? null : Loc.F("{0} points", stages[index].Tree.Nodes.Count)));
        if (all.Count == 0) { sp.Children.Add(L.Text(Loc.T("No passive tree in this stage."), 13, L.Faint)); return L.Panel(sp); }
        var keys = all.Where(p => p.Keystone || p.Ascendancy.Length > 0 && p.Notable).ToList();
        var notables = all.Where(p => p.Notable && p.Ascendancy.Length == 0).ToList();
        if (keys.Count > 0)
        {
            sp.Children.Add(L.Text(Loc.T("Keystones and ascendancy"), 12, L.Faint).Also(t => t.Margin = new Thickness(0, 0, 0, 8)));
            var wrap = new WrapPanel();
            foreach (var p in keys)
            {
                var tile = new StackPanel { Orientation = Orientation.Horizontal };
                tile.Children.Add(L.Diamond(9, L.Gold));
                tile.Children.Add(L.Text(p.Name, 13.5, L.GoldBright, null, false, true).Also(t => t.Margin = new Thickness(8, 0, 0, 0)));
                wrap.Children.Add(new Border { CornerRadius = new CornerRadius(4), BorderBrush = L.Gold, BorderThickness = new Thickness(1), Background = L.Chip, Padding = new Thickness(10, 5, 12, 6), Margin = new Thickness(0, 0, 8, 8), Child = tile,
                    ToolTip = fresh.Contains(p.PobId) && index > 0 ? Loc.T("New in this stage") : null });
            }
            sp.Children.Add(wrap);
        }
        if (notables.Count > 0)
        {
            sp.Children.Add(L.Text(index > 0 ? Loc.T("Notables (new in this stage first)") : Loc.T("Notables"), 12, L.Faint).Also(t => t.Margin = new Thickness(0, 8, 0, 8)));
            var wrap = new WrapPanel();
            foreach (var p in notables.OrderByDescending(p => fresh.Contains(p.PobId) && index > 0))
            {
                bool isNew = fresh.Contains(p.PobId) && index > 0;
                var tag = L.Tag(p.Name, isNew ? L.Ink : L.Dim, 12.5);
                if (isNew) { tag.BorderBrush = L.Good; tag.ToolTip = Loc.T("New in this stage"); }
                wrap.Children.Add(tag);
            }
            sp.Children.Add(wrap);
        }
        int small = all.Count - keys.Count - notables.Count;
        sp.Children.Add(L.Text(Loc.F("+ {0} smaller passives. The game's Build Planner lights them all on the tree.", small), 12, L.Faint, null, true).Also(t => t.Margin = new Thickness(0, 6, 0, 0)));
        return L.Panel(sp);
    }

    UIElement Gear(PobBuild build, BuildStage stage)
    {
        var sp = new StackPanel();
        sp.Children.Add(L.Heading(Loc.T("Equipment")));
        var order = new[] { "Weapon 1", "Weapon 2", "Weapon 1 Swap", "Helmet", "Body Armour", "Gloves", "Boots", "Amulet", "Ring 1", "Ring 2", "Belt" };
        var slots = (stage.Gear?.Slots ?? new()).Where(s => build.Items.ContainsKey(s.ItemId) && !s.Slot.StartsWith("Flask") && !s.Slot.StartsWith("Charm"))
            .OrderBy(s => { int i = Array.IndexOf(order, s.Slot); return i < 0 ? 99 : i; }).ToList();
        if (slots.Count == 0) { sp.Children.Add(L.Text(Loc.T("No gear listed for this stage."), 13, L.Faint)); return L.Panel(sp); }
        foreach (var (slot, id) in slots)
        {
            var item = build.Items[id];
            var ink = item.Rarity switch { "UNIQUE" => L.Unique, "RARE" => L.Rare, "MAGIC" => L.Magic, _ => L.Ink };
            var row = new Grid { ToolTip = item.Mods.Count > 0 ? string.Join("\n", item.Mods) : null, Background = Brushes.Transparent };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(82) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.Children.Add(L.Text(Loc.T(slot.Replace(" 1 Swap", " (swap)")), 12, L.Faint).Also(t => t.Margin = new Thickness(0, 2, 0, 0)));
            var body = new StackPanel();
            body.Children.Add(L.Text(item.Unique ? item.Name : item.Base.Length > 0 ? item.Base : item.Name, 14, ink, null, false, true));
            var mods = item.Mods.Take(item.Unique ? 0 : 2).ToList();
            if (mods.Count > 0) body.Children.Add(L.Text(string.Join("  ·  ", mods), 11.5, L.Dim).Also(t => t.Margin = new Thickness(0, 2, 0, 0)));
            Grid.SetColumn(body, 1);
            row.Children.Add(body);
            sp.Children.Add(new Border { Padding = new Thickness(0, 7, 0, 8), BorderBrush = L.Row, BorderThickness = new Thickness(0, 0, 0, 1), Child = row });
        }
        sp.Children.Add(L.Text(Loc.T("Hover an item for all its stats."), 11.5, L.Faint).Also(t => t.Margin = new Thickness(0, 8, 0, 0)));
        return L.Panel(sp);
    }

    UIElement InGame()
    {
        var sp = new StackPanel();
        sp.Children.Add(L.Heading(Loc.T("While you play")));
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var t = new StackPanel();
        t.Children.Add(L.Text(Loc.T("Guide over the game"), 14, L.Ink));
        t.Children.Add(L.Text(Loc.T("Your stage, skills and gear to look for. Drag it anywhere, fold it to one line. Use windowed fullscreen in the game."), 12, L.Dim, null, true).Also(x => { x.Margin = new Thickness(0, 3, 0, 0); x.LineHeight = 18; }));
        g.Children.Add(t);
        var sw = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = S.ShowGuide, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(14, 2, 0, 0) };
        sw.Click += (_, _) => { S.ShowGuide = sw.IsChecked == true; TweakEngine.Save(); Poe2Overlay.Update(); Build(); };
        Grid.SetColumn(sw, 1);
        g.Children.Add(sw);
        sp.Children.Add(g);

        if (Poe2Service.Running || Poe2Service.Level > 0)
        {
            sp.Children.Add(new Border { Height = 1, Background = L.Fade(Color.FromArgb(0x66, 0xC9, 0xA4, 0x6A)), Margin = new Thickness(0, 16, 0, 14) });
            sp.Children.Add(L.Text(Loc.T(Poe2Service.Running ? "Playing now" : "Last session"), 12, L.Faint));
            var stats = new UniformGrid { Columns = 3, Margin = new Thickness(0, 8, 0, 0) };
            void Stat(string label, string value)
            {
                var s = new StackPanel();
                s.Children.Add(L.Text(value, 24, L.Ink, null, false, true));
                s.Children.Add(L.Text(Loc.T(label), 11.5, L.Faint));
                stats.Children.Add(s);
            }
            Stat("Level", Poe2Service.Level > 0 ? Poe2Service.Level.ToString(CultureInfo.CurrentCulture) : "–");
            Stat("Deaths", Poe2Service.Deaths.ToString(CultureInfo.CurrentCulture));
            Stat("Areas", Poe2Service.Areas.ToString(CultureInfo.CurrentCulture));
            sp.Children.Add(stats);
            var who = new List<string>();
            if (S.Character.Length > 0) who.Add(S.Character);
            if (Poe2Service.Class.Length > 0) who.Add(Poe2Service.Class);
            if (Poe2Service.Area.Length > 0) who.Add(Poe2Service.Area);
            if (who.Count > 0) sp.Children.Add(L.Text(string.Join("  ·  ", who), 12, L.Dim).Also(x => x.Margin = new Thickness(0, 10, 0, 0)));
        }
        return L.Panel(sp);
    }

    UIElement Notes(string notes)
    {
        var sp = new StackPanel();
        sp.Children.Add(L.Heading(Loc.T("Guide notes")));
        bool longOne = notes.Length > 900;
        var text = L.Text(longOne ? notes[..900].TrimEnd() + "…" : notes, 13.5, L.Dim, null, true);
        text.LineHeight = 21;
        sp.Children.Add(text);
        if (longOne)
        {
            var more = L.QuietButton(Loc.T("Show all"));
            more.HorizontalAlignment = HorizontalAlignment.Left; more.Margin = new Thickness(0, 12, 0, 0);
            more.Click += (_, _) => { text.Text = notes; more.Visibility = Visibility.Collapsed; };
            sp.Children.Add(more);
        }
        return L.Panel(sp);
    }
}
