using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Pulse.Core;
using Pulse.Core.Poe2;
using Pulse.Ui;
using L = Pulse.Ui.Poe2Look;

namespace Pulse.Pages;

/// <summary>
/// Path of Exile 2: import a build from a guide (PoE Vault's planner, pobb.in, poe.ninja, Maxroll, poe2db or a Path of
/// Building code), send it to the game's own Build Planner (the game then highlights the passive tree, skills and
/// gear for your level), and follow it with a small guide over the game. Laid out like a build site: the build and
/// what to do next at the top, the stages as tabs, then the stage's skills, passives and gear as plain lists, in the
/// app's own theme.
/// </summary>
public sealed partial class Poe2Page : UserControl, IPage
{
    static Poe2Settings S => TweakEngine.State.Poe2 ??= new Poe2Settings();

    readonly StackPanel _root = new() { Margin = new Thickness(0, 6, 0, 40) };
    int _stage = -1;
    readonly Grid _pop = new() { Visibility = Visibility.Collapsed };
    /// <summary>For the screenshots: open the first piece of gear.</summary>
    internal static bool OpenFirstForShots;
    string _status = "", _statusKind = "";

    public Poe2Page()
    {
        var layer = new Grid();
        layer.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _root });
        layer.Children.Add(_pop);
        Content = layer;
        KeyDown += (_, e) => { if (e.Key == Key.Escape) HideItem(); };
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
        if (_making) { _root.Children.Add(Maker()); return; }
        var build = Poe2Service.Build;
        if (build == null) { _root.Children.Add(Start()); return; }

        _root.Children.Add(Header(build));
        var stages = Poe2Service.Stages;
        var now = Poe2Service.Level > 0 ? Poe2Service.CurrentStage : null;
        if (_stage < 0 || _stage >= stages.Count) _stage = now != null ? stages.IndexOf(now) : 0;
        if (stages.Count > 1) _root.Children.Add(Tabs(stages, now));
        var stage = stages[_stage];
        if (_editing) _root.Children.Add(EditBar(_stage));

        var cols = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.25, GridUnitType.Star) });
        cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 300 });
        var left = new StackPanel(); var right = new StackPanel();
        Grid.SetColumn(right, 2);
        cols.Children.Add(left); cols.Children.Add(right);
        left.Children.Add(_editing ? SkillsEditor(_stage) : Skills(stage));
        if (!_editing && S.Code.Contains("vantaMaker=\"1\"", StringComparison.Ordinal) && Route(_stage) is { } route) left.Children.Add(route);
        left.Children.Add(_editing ? PassivesEditor(_stage) : Passives(stages, _stage));
        if (_editing) right.Children.Add(GearEditor(build, _stage));
        else if (build.Items.Count > 0 || stage.Gear?.Slots.Count > 0) right.Children.Add(Gear(build, stage));
        if (!_editing) right.Children.Add(InGame());
        _root.Children.Add(cols);
        if (build.Notes.Length > 0) _root.Children.Add(Notes(build.Notes));
    }

    static string BuildName(PobBuild b) => string.IsNullOrEmpty(b.MainSkill) ? b.Title : b.Title + " · " + b.MainSkill;

    string SourceName()
    {
        if (S.Code.StartsWith(PobBuild.VaultPrefix, StringComparison.Ordinal)) return "PoE Vault";
        return S.Source.Length > 0 && Uri.TryCreate(S.Source, UriKind.Absolute, out var u) ? u.Host.Replace("www.", "") : Loc.T("Path of Building code");
    }

    TextBlock Status()
    {
        if (_status.Length == 0) return null;
        return L.Text(_status, 13, _statusKind == "bad" ? L.Warn : _statusKind == "good" ? L.Good : L.Dim, null, true)
            .Also(t => { t.Margin = new Thickness(0, 12, 0, 0); t.MaxWidth = 680; t.HorizontalAlignment = HorizontalAlignment.Left; });
    }

    // ───────── No build yet ─────────

    UIElement Start()
    {
        var sp = new StackPanel { MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Left };
        sp.Children.Add(L.Text(Loc.T("Path of Exile 2 build guide"), 26, L.Ink, null, false, true));
        sp.Children.Add(L.Text(Loc.T("Paste a build from a guide. Vanta adds it to the game's Build Planner, which highlights your passives, skills and gear for your level, and shows a small guide while you play."), 13.5, L.Dim, null, true)
            .Also(t => { t.Margin = new Thickness(0, 8, 0, 18); t.LineHeight = 21; }));
        sp.Children.Add(ImportBox());
        sp.Children.Add(L.Text(Loc.T("Links from PoE Vault's planner, pobb.in, poe.ninja, Maxroll and poe2db work, or a Path of Building code from anywhere."), 12, L.Faint, null, true).Also(t => t.Margin = new Thickness(0, 10, 0, 0)));
        if (Status() is { } st) sp.Children.Add(st);
        var outer = new StackPanel();
        outer.Children.Add(L.Panel(sp, new Thickness(26, 22, 26, 24)));

        // Or make your own, from scratch, with the tree planned for you.
        var mk = new StackPanel { MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Left };
        mk.Children.Add(L.Text(Loc.T("Or make your own build"), 20, L.Ink, FontWeights.SemiBold, false, true));
        mk.Children.Add(L.Text(Loc.T("Pick your class, ascendancy and skills, then the passives you want. Vanta plans the whole passive tree, shortest path first, and splits it into leveling, mapping and endgame."), 13.5, L.Dim, null, true)
            .Also(t => { t.Margin = new Thickness(0, 8, 0, 16); t.LineHeight = 21; }));
        var draft = BuildMaker.Read(S.Maker);
        var make = L.MainButton(draft != null && draft.Class.Length > 0 ? Loc.T("Continue your build") : Loc.T("Make a build"));
        make.HorizontalAlignment = HorizontalAlignment.Left;
        make.Click += (_, _) => StartMaker();
        mk.Children.Add(make);
        outer.Children.Add(L.Panel(mk, new Thickness(26, 22, 26, 24)));
        return outer;
    }

    UIElement ImportBox()
    {
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var box = new TextBox
        {
            Height = 40, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(10, 0, 10, 0), FontSize = 13.5,
            Background = L.Raised, Foreground = L.Ink, CaretBrush = L.Ink,
            BorderBrush = L.Line, BorderThickness = new Thickness(1),
        };
        var hint = L.Text(Loc.T("Build link or Path of Building code"), 13.5, L.Faint);
        hint.IsHitTestVisible = false; hint.VerticalAlignment = VerticalAlignment.Center; hint.Margin = new Thickness(13, 0, 0, 0);
        box.TextChanged += (_, _) => hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var hold = new Grid(); hold.Children.Add(box); hold.Children.Add(hint);
        row.Children.Add(hold);
        var go = L.MainButton(Loc.T("Import"));
        go.Margin = new Thickness(8, 0, 0, 0);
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
                S.Code = code; S.Edits = ""; S.Source = Uri.TryCreate(text, UriKind.Absolute, out _) && !code.StartsWith(PobBuild.VaultPrefix, StringComparison.Ordinal) ? text : ""; S.Imported = DateTime.Now;
                TweakEngine.Save();
                TweakEngine.AddLog("games", $"Path of Exile 2 build imported: {b.Title} {b.MainSkill}".Trim());
                _stage = -1;
                _status = ""; _statusKind = "";
                Poe2Overlay.Update();
            }
            catch (FormatException) { _status = Loc.T("That isn't a build. Copy the whole Path of Building code, or the build's link."); _statusKind = "bad"; }
            catch (InvalidOperationException ex) { _status = Loc.T(ex.Message); _statusKind = "bad"; }
            catch (Exception) { _status = Loc.T("Couldn't read that build. Check the link, or paste the Path of Building code itself."); _statusKind = "bad"; }
            Build();
        }
        go.Click += (_, _) => Import();
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Import(); };
        return row;
    }

    // ───────── The build ─────────

    UIElement Header(PobBuild build)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel();
        var title = new TextBlock { FontFamily = L.Serif, FontSize = 28, FontWeight = FontWeights.SemiBold, Foreground = L.Ink, TextWrapping = TextWrapping.Wrap };
        title.Inlines.Add(new System.Windows.Documents.Run(build.Title));
        if (build.MainSkill.Length > 0) title.Inlines.Add(new System.Windows.Documents.Run("  " + build.MainSkill) { Foreground = L.Gold });
        left.Children.Add(title);
        var final = Poe2Service.Stages.LastOrDefault(s => s.Tree != null)?.Tree;
        var meta = new List<string> { build.Class };
        if (final != null) meta.Add(Loc.F("{0} passives", final.Nodes.Count));
        if (Poe2Service.Stages.Count > 1) meta.Add(Loc.F("{0} stages", Poe2Service.Stages.Count));
        meta.Add(Loc.F("from {0}", SourceName()));
        if (Edits.Any) meta.Add(Loc.T("with your changes"));
        left.Children.Add(L.Text(string.Join("  ·  ", meta.Where(x => !string.IsNullOrEmpty(x))), 13, L.Dim).Also(t => t.Margin = new Thickness(0, 4, 0, 0)));
        if (Status() is { } st) left.Children.Add(st);
        g.Children.Add(left);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        bool sent = File.Exists(System.IO.Path.Combine(BuildGuide.PlannerFolder, BuildGuide.ToBuildFile(build, BuildName(build)).FileName));
        if (S.Code.Contains("vantaMaker=\"1\"", StringComparison.Ordinal))
        {
            var edit = L.QuietButton(Loc.T("Change in the build maker"));
            edit.Margin = new Thickness(0, 0, 8, 0);
            edit.Click += (_, _) => StartMaker();
            buttons.Children.Add(edit);
        }
        if (!_editing)
        {
            var edit = L.QuietButton(Edits.Any ? Loc.T("Edit your changes") : Loc.T("Edit build"));
            edit.Margin = new Thickness(0, 0, 8, 0);
            edit.ToolTip = Loc.T("Change skills, supports, passives, gear and stage levels; the guide over the game follows them");
            edit.Click += (_, _) => { _editing = true; Build(); };
            buttons.Children.Add(edit);
        }
        var change = L.QuietButton(Loc.T("Change build"));
        change.Click += (_, _) => { S.Code = ""; S.Source = ""; S.Edits = ""; _editing = false; TweakEngine.Save(); _stage = -1; _status = ""; Poe2Overlay.Update(); Build(); };
        var send = sent ? L.QuietButton(Loc.T("Update in game")) : L.MainButton(Loc.T("Add to the game's Build Planner"));
        send.Margin = new Thickness(8, 0, 0, 0);
        send.Click += (_, _) => SendToGame(build);
        buttons.Children.Add(change); buttons.Children.Add(send);
        Grid.SetColumn(buttons, 1);
        g.Children.Add(buttons);

        var sp = new StackPanel();
        sp.Children.Add(g);
        if (sent)
            sp.Children.Add(L.Text(Loc.F("In the game: open the passive tree, then the Build Planner, and pick \"{0}\".", BuildName(build)), 12.5, L.Faint, null, true).Also(t => t.Margin = new Thickness(0, 10, 0, 0)));
        return L.Panel(sp, new Thickness(24, 18, 20, 18), new Thickness(0, 0, 0, 12));
    }

    void SendToGame(PobBuild build)
    {
        try
        {
            var name = BuildName(build);
            var e = BuildGuide.ToBuildFile(build, name, S.Source.Length > 0 ? S.Source : null, Poe2Service.Stages);
            BuildGuide.SendToGame(e);
            TweakEngine.AddLog("games", $"Sent \"{name}\" to Path of Exile 2's Build Planner");
            _status = e.Unmapped > 0 ? Loc.F("Added. {0} passives weren't recognised (the tree changed since this build was made) and were left out.", e.Unmapped) : Loc.T("Added to the game's Build Planner.");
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

    /// <summary>The stages as tabs, each with its levels; the one for your level is marked.</summary>
    UIElement Tabs(List<BuildStage> stages, BuildStage now)
    {
        var bar = new WrapPanel();
        for (int i = 0; i < stages.Count; i++)
        {
            int k = i;
            var s = stages[i];
            bool picked = i == _stage, here = s == now;
            var label = new StackPanel { Margin = new Thickness(12, 7, 12, 7) };
            label.Children.Add(L.Text(s.Title, 13, picked ? L.Ink : L.Dim, picked ? FontWeights.SemiBold : FontWeights.Normal));
            label.Children.Add(L.Text(here ? Loc.F("You · level {0}", Poe2Service.Level) : s.To >= 100 ? Loc.F("Level {0}+", s.From) : Loc.F("Levels {0}–{1}", s.From, s.To), 11.5, here ? L.Gold : L.Faint));
            var tab = new Border
            {
                Child = label, Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 2, 0),
                Background = picked ? L.Raised : Brushes.Transparent,
                BorderBrush = picked ? L.Gold : Brushes.Transparent, BorderThickness = new Thickness(0, 0, 0, 2),
            };
            tab.MouseLeftButtonUp += (_, _) => { if (_stage != k) { _stage = k; Build(); } };
            if (!picked) { tab.MouseEnter += (_, _) => tab.Background = L.Row; tab.MouseLeave += (_, _) => tab.Background = Brushes.Transparent; }
            bar.Children.Add(tab);
        }
        return new Border { BorderBrush = L.Line, BorderThickness = new Thickness(0, 0, 0, 1), Child = bar };
    }

    UIElement Section(string title, string sub = null)
    {
        var t = L.Text(title, 15, L.Ink, FontWeights.SemiBold);
        if (sub != null) t.Inlines.Add(new System.Windows.Documents.Run("   " + sub) { FontSize = 12.5, FontWeight = FontWeights.Normal, Foreground = L.Faint });
        t.Margin = new Thickness(0, 0, 0, 10);
        return t;
    }

    UIElement Skills(BuildStage stage)
    {
        var sp = new StackPanel();
        var skills = stage.Skills?.Skills.Where(s => s.Enabled && s.Main != null).ToList() ?? new();
        sp.Children.Add(Section(Loc.T("Skills")));
        if (skills.Count == 0) sp.Children.Add(L.Text(Loc.T("No skills listed for this stage."), 13, L.Faint));
        for (int i = 0; i < skills.Count; i++)
        {
            var sk = skills[i];
            var row = new StackPanel { Margin = new Thickness(0, 9, 0, 9) };
            var name = new TextBlock { FontSize = 14, Foreground = L.Ink, FontWeight = FontWeights.SemiBold };
            name.Inlines.Add(new System.Windows.Documents.Run(sk.Main.Name));
            if (sk.Main.Level > 1) name.Inlines.Add(new System.Windows.Documents.Run("  " + Loc.F("level {0}", sk.Main.Level)) { FontSize = 12, FontWeight = FontWeights.Normal, Foreground = L.Faint });
            row.Children.Add(name);
            // Supports as small tags under the skill.
            var sup = sk.Supports.Select(g => g.Name.Replace(" Support", "")).ToList();
            if (sup.Count > 0)
            {
                var tags = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
                foreach (var x in sup)
                    tags.Children.Add(new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(9, 2, 9, 3), Margin = new Thickness(0, 0, 5, 5),
                        Background = L.Chip, BorderBrush = L.ChipLine, BorderThickness = new Thickness(1), Child = L.Text(x, 12, L.Dim) });
                row.Children.Add(tags);
            }
            sp.Children.Add(row);
            if (i < skills.Count - 1) sp.Children.Add(new Border { Height = 1, Background = L.Line });
        }
        return L.Panel(sp);
    }

    UIElement Passives(List<BuildStage> stages, int index)
    {
        var sp = new StackPanel();
        var all = BuildGuide.PassivesOf(stages[index].Tree);
        var fresh = index > 0 ? BuildGuide.NewIn(stages, index).Select(p => p.PobId).ToHashSet() : new HashSet<int>();
        sp.Children.Add(Section(Loc.T("Passives"), stages[index].Tree == null ? null : Loc.F("{0} points", stages[index].Tree.Nodes.Count)));
        if (all.Count == 0) { sp.Children.Add(L.Text(Loc.T("No passive tree for this stage."), 13, L.Faint)); return L.Panel(sp); }
        var keys = all.Where(p => p.Keystone || p.Ascendancy.Length > 0 && p.Notable).ToList();
        var notables = all.Where(p => p.Notable && p.Ascendancy.Length == 0).OrderByDescending(p => fresh.Contains(p.PobId)).ToList();
        if (keys.Count > 0)
        {
            sp.Children.Add(L.Text(Loc.T("Keystones and ascendancy"), 12, L.Faint).Also(t => t.Margin = new Thickness(0, 0, 0, 4)));
            sp.Children.Add(L.Text(string.Join(", ", keys.Select(k => k.Name)), 13.5, L.Gold, null, true).Also(t => t.Margin = new Thickness(0, 0, 0, 12)));
        }
        if (notables.Count > 0)
        {
            sp.Children.Add(L.Text(fresh.Count > 0 ? Loc.T("Notables (new this stage marked +)") : Loc.T("Notables"), 12, L.Faint).Also(t => t.Margin = new Thickness(0, 0, 0, 6)));
            var grid = new UniformGrid { Columns = 2 };
            foreach (var p in notables)
                grid.Children.Add(L.Text((fresh.Contains(p.PobId) ? "+ " : "") + p.Name, 13, fresh.Contains(p.PobId) ? L.Ink : L.Dim).Also(t => t.Margin = new Thickness(0, 2, 12, 3)));
            sp.Children.Add(grid);
        }
        int small = all.Count - keys.Count - notables.Count;
        sp.Children.Add(L.Text(Loc.F("Plus {0} small passives. The game's Build Planner shows them all on the tree.", small), 12, L.Faint, null, true).Also(t => t.Margin = new Thickness(0, 10, 0, 0)));
        return L.Panel(sp);
    }

    UIElement Gear(PobBuild build, BuildStage stage)
    {
        var sp = new StackPanel();
        sp.Children.Add(Section(Loc.T("Gear"), Loc.T("click an item to see how to get it")));
        var order = new[] { "Weapon 1", "Weapon 2", "Weapon 1 Swap", "Helmet", "Body Armour", "Gloves", "Boots", "Amulet", "Ring 1", "Ring 2", "Belt" };
        var slots = (stage.Gear?.Slots ?? new()).Where(s => build.Items.ContainsKey(s.ItemId) && !s.Slot.StartsWith("Flask") && !s.Slot.StartsWith("Charm"))
            .OrderBy(s => { int i = Array.IndexOf(order, s.Slot); return i < 0 ? 99 : i; }).ToList();
        if (slots.Count == 0) { sp.Children.Add(L.Text(Loc.T("No gear listed for this stage."), 13, L.Faint)); return L.Panel(sp); }
        for (int n = 0; n < slots.Count; n++)
        {
            var (slot, id) = slots[n];
            var item = build.Items[id];
            var ink = item.Rarity switch { "UNIQUE" => L.Unique, "RARE" => L.Rare, "MAGIC" => L.Magic, _ => L.Ink };
            var row = new Grid { Background = Brushes.Transparent, Margin = new Thickness(-10, 2, -10, 2), Cursor = Cursors.Hand, ToolTip = Loc.T("How to get it") };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(94) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var hover = new Border { CornerRadius = new CornerRadius(8), Background = Brushes.Transparent };
            Grid.SetColumnSpan(hover, 3);
            row.Children.Add(hover);
            var chev = new TextBlock { Text = "\uE76C", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 10, Foreground = L.Faint, Opacity = 0,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 10, 0) };
            Grid.SetColumn(chev, 2);
            row.Children.Add(chev);
            row.MouseEnter += (_, _) => { hover.Background = L.Row; chev.Opacity = 1; };
            row.MouseLeave += (_, _) => { hover.Background = Brushes.Transparent; chev.Opacity = 0; };
            row.MouseLeftButtonUp += (_, _) => ShowItem(item);
            row.Children.Add(L.Text(Loc.T(slot.Replace(" 1 Swap", " (swap)")), 12.5, L.Faint).Also(t => t.Margin = new Thickness(10, 7, 0, 0)));
            var body = new StackPanel { Margin = new Thickness(0, 6, 0, 7) };
            body.Children.Add(L.Text(item.Unique ? item.Name : item.Base.Length > 0 ? item.Base : item.Name, 13.5, ink));
            var mods = item.Mods.Take(item.Unique ? 0 : 2).ToList();
            if (mods.Count > 0) body.Children.Add(L.Text(string.Join(", ", mods), 12, L.Dim).Also(t => t.Margin = new Thickness(0, 2, 0, 0)));
            Grid.SetColumn(body, 1);
            row.Children.Add(body);
            sp.Children.Add(row);
        }
        if (OpenFirstForShots && _pop.Visibility != Visibility.Visible) ShowItem(build.Items[slots[0].ItemId]);
        return L.Panel(sp);
    }

    /// <summary>"How to get it" for one item, as a card over the page (click outside, the cross or Esc to close).</summary>
    void ShowItem(PobItem item)
    {
        _pop.Children.Clear();
        var dim = new Border { Background = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)) };
        dim.MouseLeftButtonUp += (_, _) => HideItem();
        _pop.Children.Add(dim);
        var card = L.Panel(Poe2ItemCard.Build(item, HideItem), new Thickness(26, 22, 26, 24), new Thickness(24));
        card.Width = 460; card.HorizontalAlignment = HorizontalAlignment.Center; card.VerticalAlignment = VerticalAlignment.Center;
        if (Application.Current?.TryFindResource("FlyoutFill") is Brush fill) card.Background = fill;
        card.MouseLeftButtonUp += (_, e) => e.Handled = true;
        card.Margin = new Thickness(0);
        // A solid backing so the page doesn't show through the card's glass.
        var hold = new Grid { Width = 460, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24) };
        hold.Children.Add(new Border { CornerRadius = new CornerRadius(16), Background = Application.Current?.TryFindResource("BgBrush") as Brush ?? Brushes.Black });
        hold.Children.Add(card);
        _pop.Children.Add(hold);
        _pop.Visibility = Visibility.Visible;
        Focusable = true; Focus();
    }

    void HideItem() { _pop.Visibility = Visibility.Collapsed; _pop.Children.Clear(); }

    UIElement InGame()
    {
        var sp = new StackPanel();
        sp.Children.Add(Section(Loc.T("In game")));
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var t = new StackPanel();
        t.Children.Add(L.Text(Loc.T("Show the guide over the game"), 13.5, L.Ink));
        t.Children.Add(L.Text(Loc.T("Stage, skills and gear for your level. Drag it to move it. Needs windowed fullscreen."), 12, L.Dim, null, true).Also(x => x.Margin = new Thickness(0, 3, 0, 0)));
        g.Children.Add(t);
        var sw = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = S.ShowGuide, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(14, 2, 0, 0) };
        sw.Click += (_, _) => { S.ShowGuide = sw.IsChecked == true; TweakEngine.Save(); Poe2Overlay.Update(); };
        Grid.SetColumn(sw, 1);
        g.Children.Add(sw);
        sp.Children.Add(g);

        if (Poe2Service.Running || Poe2Service.Level > 0)
        {
            sp.Children.Add(new Border { Height = 1, Background = L.Line, Margin = new Thickness(0, 14, 0, 12) });
            var parts = new List<string>();
            if (S.Character.Length > 0) parts.Add(S.Character);
            if (Poe2Service.Level > 0) parts.Add(Loc.F("level {0}", Poe2Service.Level));
            if (Poe2Service.Area.Length > 0) parts.Add(Poe2Service.Area);
            sp.Children.Add(L.Text((Poe2Service.Running ? Loc.T("Playing: ") : Loc.T("Last played: ")) + string.Join(", ", parts), 12.5, L.Dim, null, true));
            sp.Children.Add(L.Text(Loc.F("{0} deaths, {1} areas this session", Poe2Service.Deaths, Poe2Service.Areas), 12.5, L.Faint).Also(x => x.Margin = new Thickness(0, 4, 0, 0)));
        }
        return L.Panel(sp);
    }

    UIElement Notes(string notes)
    {
        var sp = new StackPanel();
        sp.Children.Add(Section(Loc.T("Notes from the guide")));
        bool longOne = notes.Length > 900;
        var text = L.Text("", 13, L.Dim, null, true);
        Poe2ItemCard.Linkify(text, longOne ? notes[..900].TrimEnd() + "…" : notes);
        text.LineHeight = 20;
        sp.Children.Add(text);
        if (longOne)
        {
            var more = L.QuietButton(Loc.T("Show all"));
            more.HorizontalAlignment = HorizontalAlignment.Left; more.Margin = new Thickness(0, 12, 0, 0);
            more.Click += (_, _) => { Poe2ItemCard.Linkify(text, notes); more.Visibility = Visibility.Collapsed; };
            sp.Children.Add(more);
        }
        return L.Panel(sp);
    }
}
