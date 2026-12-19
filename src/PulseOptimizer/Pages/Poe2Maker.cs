using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Pulse.Core;
using Pulse.Core.Poe2;
using Pulse.Ui;
using L = Pulse.Ui.Poe2Look;

namespace Pulse.Pages;

/// <summary>
/// The build maker: make your own Path of Exile 2 build from start to finish. Pick a class and ascendancy, your skills
/// and their supports, then the passives you want to reach (keystones, notables, jewel sockets: searched by name or by
/// what they do). Vanta plans the passive tree for you, shortest path first, splits it into leveling, mapping and
/// endgame with the points and about the level each takes, orders your ascendancy, and notes what to look for on each
/// piece of gear. "Use this build" turns it into a normal build: the game's Build Planner, the stages and the small
/// guide over the game all work as for a build from a guide. Display only: nothing here touches the game.
/// </summary>
public sealed partial class Poe2Page
{
    bool _making;
    MakerPlan _plan;
    int _addStage;
    string _skillSearch = "", _passiveSearch = "";
    int _supportFor = -1;
    string _supportSearch = "";

    void StartMaker()
    {
        _plan = BuildMaker.Read(S.Maker) ?? new MakerPlan();
        _making = true;
        _addStage = 0;
        Build();
    }

    void UseMadeBuild()
    {
        if (string.IsNullOrEmpty(_plan.Class) || _plan.Skills.Count == 0) return;
        S.Maker = BuildMaker.Save(_plan);
        S.Code = BuildMaker.ToXml(_plan);
        S.Source = ""; S.Imported = DateTime.Now; S.Edits = "";   // made again: changes on top start over
        TweakEngine.Save();
        TweakEngine.AddLog("games", $"Path of Exile 2 build made: {(_plan.Ascendancy.Length > 0 ? _plan.Ascendancy : _plan.Class)}");
        _making = false; _stage = -1;
        _status = Loc.T("Your build is ready. Add it to the game's Build Planner to see it highlighted on the passive tree."); _statusKind = "good";
        Poe2Overlay.Update();
        Build();
    }

    void SaveDraft() { S.Maker = BuildMaker.Save(_plan); TweakEngine.Save(); }

    // ───────── The maker page ─────────

    UIElement Maker()
    {
        var sp = new StackPanel();

        // Title and the two buttons.
        var head = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var words = new StackPanel();
        words.Children.Add(L.Text(Loc.T("Make your build"), 30, L.Ink, FontWeights.Bold, false, true));
        words.Children.Add(L.Text(Loc.T("Pick your class and skills, then the passives you want. Vanta plans the passive tree for you (the shortest way to each), splits it into leveling, mapping and endgame, and the game's Build Planner highlights it."), 13.5, L.Dim, null, true)
            .Also(t => { t.Margin = new Thickness(0, 6, 0, 0); t.MaxWidth = 760; t.HorizontalAlignment = HorizontalAlignment.Left; t.LineHeight = 21; }));
        head.Children.Add(words);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        var cancel = L.QuietButton(Loc.T("Back"));
        cancel.Click += (_, _) => { SaveDraft(); _making = false; Build(); };
        var use = L.MainButton(Loc.T("Use this build"));
        use.Margin = new Thickness(8, 0, 0, 0);
        use.IsEnabled = _plan.Class.Length > 0 && _plan.Skills.Count > 0;
        use.ToolTip = use.IsEnabled ? Loc.T("Makes it your build: the stages, the in-game guide and the game's Build Planner") : Loc.T("Pick a class and at least one skill first");
        ToolTipService.SetShowOnDisabled(use, true);
        use.Click += (_, _) => UseMadeBuild();
        buttons.Children.Add(cancel); buttons.Children.Add(use);
        Grid.SetColumn(buttons, 1);
        head.Children.Add(buttons);
        sp.Children.Add(head);

        sp.Children.Add(Step(1, Loc.T("Class and ascendancy"), ClassPicker()));
        if (_plan.Class.Length > 0)
        {
            sp.Children.Add(Step(2, Loc.T("Skills"), SkillsEditor(), Loc.T("Your main skill first. Up to 5 supports each.")));
            sp.Children.Add(Step(3, Loc.T("Passives to aim for"), PassivesEditor(), Loc.T("Search a passive by name or by what it does. Vanta paths to each in the order you add them.")));
            if (_plan.Ascendancy.Length > 0) sp.Children.Add(Step(4, Loc.T("Ascendancy"), AscendancyEditor(), Loc.T("Click them in the order you'll take them. You get 2 points per trial, 8 in all.")));
            sp.Children.Add(Step(5, Loc.T("What to look for on gear"), GearEditor(), Loc.T("Click stats in order of importance. They show on each slot in the game's Build Planner.")));
            sp.Children.Add(Step(6, Loc.T("Notes"), NotesEditor()));
        }
        return sp;
    }

    UIElement Step(int n, string title, UIElement body, string sub = null)
    {
        var sp = new StackPanel();
        var t = L.Text($"{n}.  {title}", 17, L.Ink, FontWeights.SemiBold, false, true);
        sp.Children.Add(t);
        if (sub != null) sp.Children.Add(L.Text(sub, 12.5, L.Faint, null, true).Also(x => x.Margin = new Thickness(0, 3, 0, 0)));
        var holder = new ContentControl { Content = body, Margin = new Thickness(0, 12, 0, 0) };
        sp.Children.Add(holder);
        return L.Panel(sp, new Thickness(22, 18, 22, 20));
    }

    /// <summary>A small choice button: white when chosen.</summary>
    Button Choice(string text, bool on, Action click, string tip = null)
    {
        var b = new Button { Content = text, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(14, 7, 14, 7), ToolTip = tip, Cursor = Cursors.Hand };
        if (Application.Current?.TryFindResource(on ? "PrimaryButton" : "GhostButton") is Style st) b.Style = st;
        if (on) { b.Background = Brushes.White; b.Foreground = new SolidColorBrush(Color.FromRgb(0x0B, 0x0B, 0x12)); }
        b.Click += (_, _) => click();
        return b;
    }

    UIElement Search(string hint, string value, Action<string> changed)
    {
        var box = new TextBox { Text = value, Height = 38, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(10, 0, 10, 0), FontSize = 13.5, Background = L.Raised, Foreground = L.Ink, CaretBrush = L.Ink, BorderBrush = L.Line, BorderThickness = new Thickness(1), MaxWidth = 520, HorizontalAlignment = HorizontalAlignment.Left, Width = 520 };
        System.Windows.Automation.AutomationProperties.SetName(box, hint);
        box.ToolTip = hint;
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        t.Tick += (_, _) => { t.Stop(); changed(box.Text); };
        box.TextChanged += (_, _) => { t.Stop(); t.Start(); };
        box.Loaded += (_, _) => { if (box.Text.Length > 0) { box.Focus(); box.CaretIndex = box.Text.Length; } };
        // The hint shows in the empty box.
        var tip = L.Text(hint, 13.5, L.Faint);
        tip.IsHitTestVisible = false; tip.VerticalAlignment = VerticalAlignment.Center; tip.Margin = new Thickness(13, 0, 0, 0);
        tip.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        box.TextChanged += (_, _) => tip.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var g = new Grid { HorizontalAlignment = HorizontalAlignment.Left, Width = 520 };
        g.Children.Add(box); g.Children.Add(tip);
        return g;
    }

    // 1. Class
    UIElement ClassPicker()
    {
        var sp = new StackPanel();
        var classes = new WrapPanel();
        foreach (var (cls, _) in BuildMaker.Classes())
        {
            var c = cls;
            classes.Children.Add(Choice(c, _plan.Class == c, () => { if (_plan.Class != c) { _plan.Class = c; _plan.Ascendancy = ""; _plan.Ascendancies.Clear(); _plan.Targets.Clear(); } Build(); }));
        }
        sp.Children.Add(classes);
        var chosen = BuildMaker.Classes().FirstOrDefault(x => x.Class == _plan.Class);
        if (chosen.Ascendancies is { Count: > 0 })
        {
            sp.Children.Add(L.Text(Loc.T("Ascendancy"), 13, L.Dim).Also(x => x.Margin = new Thickness(0, 8, 0, 8)));
            var asc = new WrapPanel();
            foreach (var a in chosen.Ascendancies)
            {
                var name = a;
                asc.Children.Add(Choice(name, _plan.Ascendancy == name, () => { if (_plan.Ascendancy != name) { _plan.Ascendancy = name; _plan.Ascendancies.Clear(); } Build(); }));
            }
            sp.Children.Add(asc);
        }
        return sp;
    }

    // 2. Skills
    UIElement SkillsEditor()
    {
        var sp = new StackPanel();
        for (int i = 0; i < _plan.Skills.Count; i++)
        {
            int k = i;
            var sk = _plan.Skills[i];
            var row = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
            var top = new Grid();
            top.ColumnDefinitions.Add(new ColumnDefinition());
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var name = L.Text(BuildGuide.GemName(sk.Gem), 15, L.Ink, FontWeights.SemiBold);
            if (sk.Main) name.Inlines.Add(new System.Windows.Documents.Run("   " + Loc.T("main skill")) { Foreground = L.Gold, FontSize = 12, FontWeight = FontWeights.Normal });
            top.Children.Add(name);
            var acts = new StackPanel { Orientation = Orientation.Horizontal };
            for (int s = 0; s < BuildMaker.Stages.Length; s++)
            {
                int st = s;
                acts.Children.Add(Choice(BuildMaker.Stages[s].Title, sk.Stage == s, () => { sk.Stage = st; SaveDraft(); Build(); }, Loc.F("Use it from {0} (level {1}+)", BuildMaker.Stages[st].Title, BuildMaker.Stages[st].From)));
            }
            if (!sk.Main) acts.Children.Add(Choice(Loc.T("Make main"), false, () => { foreach (var x in _plan.Skills) x.Main = false; sk.Main = true; SaveDraft(); Build(); }));
            acts.Children.Add(Choice(Loc.T("Remove"), false, () => { _plan.Skills.RemoveAt(k); if (_plan.Skills.Count > 0 && !_plan.Skills.Any(x => x.Main)) _plan.Skills[0].Main = true; SaveDraft(); Build(); }));
            Grid.SetColumn(acts, 1);
            top.Children.Add(acts);
            row.Children.Add(top);
            var sups = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            foreach (var sup in sk.Supports.ToList())
                sups.Children.Add(Choice(BuildGuide.GemName(sup) + "  ×", false, () => { sk.Supports.Remove(sup); SaveDraft(); Build(); }, Loc.T("Remove this support")));
            if (sk.Supports.Count < 5)
                sups.Children.Add(Choice(_supportFor == k ? Loc.T("Close") : Loc.T("+ Support"), false, () => { _supportFor = _supportFor == k ? -1 : k; _supportSearch = ""; Build(); }));
            row.Children.Add(sups);
            if (_supportFor == k)
            {
                row.Children.Add(Search(Loc.T("Search supports"), _supportSearch, v => { _supportSearch = v; Build(); }));
                var results = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
                foreach (var (id, gname) in BuildMaker.FindGems("support", _supportSearch, 18).Where(g => !sk.Supports.Contains(g.Id)))
                    results.Children.Add(Choice(gname, false, () => { sk.Supports.Add(id); if (sk.Supports.Count >= 5) _supportFor = -1; SaveDraft(); Build(); }));
                row.Children.Add(results);
            }
            sp.Children.Add(row);
        }
        sp.Children.Add(L.Text(_plan.Skills.Count == 0 ? Loc.T("Add your main skill:") : Loc.T("Add another skill (a second attack, a buff, a movement skill):"), 13, L.Dim).Also(x => x.Margin = new Thickness(0, 0, 0, 8)));
        sp.Children.Add(Search(Loc.T("Search skills"), _skillSearch, v => { _skillSearch = v; Build(); }));
        var found = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        var gems = BuildMaker.FindGems("active", _skillSearch, 16).Concat(BuildMaker.FindGems("spirit", _skillSearch, 6));
        foreach (var (id, gname) in gems.Where(g => _plan.Skills.All(s => s.Gem != g.Id)))
            found.Children.Add(Choice(gname, false, () => { _plan.Skills.Add(new MakerSkill { Gem = id, Main = _plan.Skills.Count == 0, Stage = _addStage }); _skillSearch = ""; SaveDraft(); Build(); }));
        sp.Children.Add(found);
        return sp;
    }

    // 3. Passives
    UIElement PassivesEditor()
    {
        var sp = new StackPanel();
        var steps = BuildMaker.PlanTree(_plan, out var unreachable);

        // What's planned, stage by stage: the passives you chose, with the points and about the level.
        int total = 0;
        for (int s = 0; s < BuildMaker.Stages.Length; s++)
        {
            int st = s;
            var goals = _plan.Targets.Where(t => t.Stage == s).ToList();
            int points = steps.Count(x => x.Stage == s);
            total += points;
            var head = L.Text(BuildMaker.Stages[s].Title, 14, L.Ink, FontWeights.SemiBold);
            head.Inlines.Add(new System.Windows.Documents.Run(points > 0 ? "   " + Loc.F("{0} points · {1} in all, about level {2}", points, total, BuildMaker.LevelFor(total)) : "") { FontWeight = FontWeights.Normal, Foreground = L.Faint, FontSize = 12.5 });
            head.Margin = new Thickness(0, s == 0 ? 0 : 12, 0, 6);
            sp.Children.Add(head);
            if (goals.Count == 0) sp.Children.Add(L.Text(Loc.T("Nothing yet."), 12.5, L.Faint).Also(x => x.Margin = new Thickness(0, 0, 0, 4)));
            foreach (var g in goals)
            {
                var node = BuildMaker.Node(g.Node);
                if (node == null) continue;
                var line = new Grid { Margin = new Thickness(0, 0, 0, 6) };
                line.ColumnDefinitions.Add(new ColumnDefinition());
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var info = new StackPanel();
                int path = steps.Count(x => x.For?.Id == node.Id);
                var nm = L.Text(node.Name, 14, node.Keystone ? L.Gold : L.Ink, FontWeights.SemiBold);
                nm.Inlines.Add(new System.Windows.Documents.Run(unreachable.Contains(node.Id) ? "   " + Loc.T("can't be reached from your class") : path > 0 ? "   " + Loc.F("{0} points to get there", path) : "") { FontWeight = FontWeights.Normal, Foreground = unreachable.Contains(node.Id) ? L.Warn : L.Faint, FontSize = 12 });
                info.Children.Add(nm);
                if (node.Stats.Length > 0) info.Children.Add(L.Text(node.Stats, 12.5, L.Dim, null, true));
                line.Children.Add(info);
                var acts = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
                if (s > 0) acts.Children.Add(Choice("↑", false, () => { g.Stage = st - 1; SaveDraft(); Build(); }, Loc.T("Earlier")));
                if (s < BuildMaker.Stages.Length - 1) acts.Children.Add(Choice("↓", false, () => { g.Stage = st + 1; SaveDraft(); Build(); }, Loc.T("Later")));
                acts.Children.Add(Choice("×", false, () => { _plan.Targets.Remove(g); SaveDraft(); Build(); }, Loc.T("Remove")));
                Grid.SetColumn(acts, 1);
                line.Children.Add(acts);
                sp.Children.Add(line);
            }
        }
        if (total > 0)
            sp.Children.Add(L.Text(Loc.F("{0} passive points in all. The game gives about 123 by level 100 (one a level, and more from quests).", total), 12.5, total > 123 ? L.Warn : L.Faint, null, true).Also(x => x.Margin = new Thickness(0, 6, 0, 0)));

        // Add more.
        var add = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 16, 0, 8) };
        add.Children.Add(L.Text(Loc.T("Add to"), 13, L.Dim).Also(x => { x.VerticalAlignment = VerticalAlignment.Center; x.Margin = new Thickness(0, 0, 10, 8); }));
        for (int s = 0; s < BuildMaker.Stages.Length; s++) { int st = s; add.Children.Add(Choice(BuildMaker.Stages[s].Title, _addStage == s, () => { _addStage = st; Build(); })); }
        sp.Children.Add(add);
        sp.Children.Add(Search(Loc.T("Search passives: a name, or what it does (\"life\", \"cast speed\", \"minion\")"), _passiveSearch, v => { _passiveSearch = v; Build(); }));
        foreach (var n in BuildMaker.FindPassives(_passiveSearch, 12).Where(n => _plan.Targets.All(t => t.Node != n.Id)))
        {
            var b = new Button { Cursor = Cursors.Hand, HorizontalContentAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 6, 0, 0), MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left };
            if (Application.Current?.TryFindResource("BareButton") is Style bs) b.Style = bs;
            var info = new StackPanel { Margin = new Thickness(8, 6, 8, 6) };
            var nm = L.Text(n.Name, 14, n.Keystone ? L.Gold : L.Ink, FontWeights.SemiBold);
            nm.Inlines.Add(new System.Windows.Documents.Run("   " + (n.Keystone ? Loc.T("keystone") : n.Jewel ? Loc.T("jewel socket") : Loc.T("notable")) + "  ·  " + Loc.T("click to add")) { FontWeight = FontWeights.Normal, Foreground = L.Faint, FontSize = 12 });
            info.Children.Add(nm);
            if (n.Stats.Length > 0) info.Children.Add(L.Text(n.Stats, 12.5, L.Dim, null, true));
            b.Content = info;
            var id = n.Id;
            b.Click += (_, _) => { _plan.Targets.Add(new MakerTarget { Node = id, Stage = _addStage }); SaveDraft(); Build(); };
            sp.Children.Add(b);
        }
        return sp;
    }

    // 4. Ascendancy
    UIElement AscendancyEditor()
    {
        var sp = new StackPanel();
        var steps = BuildMaker.PlanAscendancy(_plan);
        int points = steps.Count;
        sp.Children.Add(L.Text(points == 0 ? Loc.T("Nothing chosen yet.") : Loc.F("{0} of 8 ascendancy points", points), 13, points > 8 ? L.Warn : L.Dim).Also(x => x.Margin = new Thickness(0, 0, 0, 8)));
        foreach (var n in BuildMaker.AscendancyNotables(_plan.Ascendancy))
        {
            int order = _plan.Ascendancies.IndexOf(n.Id);
            var b = new Button { Cursor = Cursors.Hand, HorizontalContentAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 4, 0, 0), MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left };
            if (Application.Current?.TryFindResource("BareButton") is Style bs) b.Style = bs;
            var info = new StackPanel { Margin = new Thickness(8, 6, 8, 6) };
            var nm = L.Text((order >= 0 ? $"{order + 1}.  " : "") + n.Name, 14, order >= 0 ? L.Gold : L.Ink, FontWeights.SemiBold);
            nm.Inlines.Add(new System.Windows.Documents.Run("   " + (order >= 0 ? Loc.T("click to remove") : Loc.T("click to add"))) { FontWeight = FontWeights.Normal, Foreground = L.Faint, FontSize = 12 });
            info.Children.Add(nm);
            if (n.Stats.Length > 0) info.Children.Add(L.Text(n.Stats, 12.5, L.Dim, null, true));
            b.Content = info;
            var id = n.Id;
            b.Click += (_, _) => { if (!_plan.Ascendancies.Remove(id)) _plan.Ascendancies.Add(id); SaveDraft(); Build(); };
            sp.Children.Add(b);
        }
        return sp;
    }

    // 5. Gear
    UIElement GearEditor()
    {
        var sp = new StackPanel();
        foreach (var (slot, ideas) in BuildMaker.Slots)
        {
            var have = _plan.Gear.TryGetValue(slot, out var l) ? l : new List<string>();
            var row = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.Children.Add(L.Text(slot, 13.5, L.Ink, FontWeights.SemiBold).Also(x => x.Margin = new Thickness(0, 8, 0, 0)));
            var chips = new WrapPanel();
            foreach (var idea in ideas)
            {
                int order = have.IndexOf(idea);
                var i = idea; var sl = slot;
                chips.Children.Add(Choice((order >= 0 ? $"{order + 1}. " : "") + Loc.T(idea), order >= 0, () =>
                {
                    if (!_plan.Gear.TryGetValue(sl, out var list)) _plan.Gear[sl] = list = new List<string>();
                    if (!list.Remove(i)) list.Add(i);
                    SaveDraft(); Build();
                }));
            }
            Grid.SetColumn(chips, 1);
            row.Children.Add(chips);
            sp.Children.Add(row);
        }
        return sp;
    }

    // 6. Notes
    UIElement NotesEditor()
    {
        var box = new TextBox { Text = _plan.Notes, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 90, Padding = new Thickness(10, 8, 10, 8), FontSize = 13.5, Background = L.Raised, Foreground = L.Ink, CaretBrush = L.Ink, BorderBrush = L.Line, BorderThickness = new Thickness(1), MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left, Width = 760 };
        System.Windows.Automation.AutomationProperties.SetName(box, Loc.T("Notes"));
        box.LostKeyboardFocus += (_, _) => { _plan.Notes = box.Text; SaveDraft(); };
        return box;
    }

    // ───────── In the guide: the order to take passives (made builds) ─────────

    /// <summary>For a made build: this stage's passives in the order to take them, as runs toward each passive you chose.</summary>
    UIElement Route(int stage)
    {
        var plan = BuildMaker.Read(S.Maker);
        if (plan == null) return null;
        var steps = BuildMaker.PlanTree(plan, out _).Where(x => x.Stage == stage).ToList();
        if (steps.Count == 0) return null;
        var sp = new StackPanel();
        sp.Children.Add(Section(Loc.T("Passives, in order"), Loc.F("{0} points", steps.Count)));
        int n = 1;
        foreach (var run in steps.GroupBy(x => x.For?.Id ?? 0))
        {
            var list = run.ToList();
            var goal = list[^1].For ?? list[^1].Node;
            int small = list.Count(x => x.Node.Id != goal.Id);
            var t = L.Text($"{n++}.  ", 13.5, L.Faint);
            if (small > 0) t.Inlines.Add(new System.Windows.Documents.Run(Loc.F(small == 1 ? "1 passive toward it, then " : "{0} passives toward it, then ", small)) { Foreground = L.Dim });
            t.Inlines.Add(new System.Windows.Documents.Run(goal.Name) { Foreground = goal.Keystone ? L.Gold : L.Ink, FontWeight = FontWeights.SemiBold });
            t.TextWrapping = TextWrapping.Wrap;
            t.Margin = new Thickness(0, 0, 0, 4);
            t.ToolTip = string.Join(" → ", list.Select(x => x.Node.Name)) + (goal.Stats.Length > 0 ? "\n\n" + goal.Stats : "");
            sp.Children.Add(t);
        }
        return L.Panel(sp, new Thickness(22, 16, 22, 16), new Thickness(0, 0, 0, 14));
    }
}
