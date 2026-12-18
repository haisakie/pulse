using System.Globalization;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Shape = System.Windows.Shapes.Path;
using Pulse.Core;
using Pulse.Core.Poe2;
using Pulse.Ui;

namespace Pulse.Pages;

/// <summary>
/// Path of Exile 2: import a build from a guide (a Path of Building code or a pobb.in, poe.ninja, Maxroll or
/// poe2db link), send it to the game's own Build Planner (the game then highlights the passive tree, skills and gear
/// for your level), and follow it with a small guide over the game. Also death replays and the session's numbers.
/// </summary>
public sealed class Poe2Page : UserControl, IPage
{
    static Poe2Settings S => TweakEngine.State.Poe2 ??= new Poe2Settings();
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    readonly StackPanel _root = new() { Margin = new Thickness(0, 6, 0, 40) };
    int _stage = -1;
    string _status = "", _statusKind = "";

    public Poe2Page()
    {
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _root };
        Poe2Service.Changed += () => Dispatcher.BeginInvoke(() => { if (IsVisible) Build(); });
    }

    T Res<T>(string key) where T : class => (T)FindResource(key);
    Brush B(string key) => TryFindResource(key) as Brush ?? Res<Brush>("TextBrush");
    static Brush Solid(byte r, byte g, byte b, byte a = 0xFF) { var s = new SolidColorBrush(Color.FromArgb(a, r, g, b)); s.Freeze(); return s; }
    static readonly Brush UniqueInk = Solid(0xD9, 0x95, 0x5B), RareInk = Solid(0xE6, 0xD3, 0x7A), MagicInk = Solid(0x9C, 0xA8, 0xFF);
    static readonly Brush ChipFill = Solid(0xFF, 0xFF, 0xFF, 0x12);

    public void OnShown(object parameter) => Build();

    void Build()
    {
        try { BuildPage(); }
        catch (Exception ex)
        {
            App.CrashLog("poe2 page", ex);
            _root.Children.Clear();
            var retry = new Button { Style = Res<Style>("GhostButton"), Content = Loc.T("Try again"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
            retry.Click += (_, _) => Build();
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = Loc.T("This page didn't load. Your build is still saved."), Foreground = B("WarnBrush"), TextWrapping = TextWrapping.Wrap });
            sp.Children.Add(retry);
            _root.Children.Add(new Border { Style = Res<Style>("Card"), Child = sp });
        }
    }

    // ───────── Small pieces ─────────

    TextBlock Text(string t, double size, string brush = "TextBrush", FontWeight? w = null, bool wrap = false) => new()
    {
        Text = t, FontSize = size, Foreground = B(brush), FontWeight = w ?? FontWeights.Normal,
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
    };

    Border Card(UIElement child, Thickness? margin = null) => new() { Style = Res<Style>("Card"), Child = child, Margin = margin ?? new Thickness(0, 0, 0, 16) };

    TextBlock CardTitle(string t, string sub = null)
    {
        var tb = new TextBlock { Style = Res<Style>("CardTitle"), Text = Loc.T(t) };
        if (sub != null) tb.Inlines.Add(new System.Windows.Documents.Run("   " + sub) { FontSize = 12.5, FontWeight = FontWeights.Normal, Foreground = B("TextFaintBrush") });
        return tb;
    }

    Border Pill(string t, Brush fg = null, double size = 12, Brush bg = null) => new()
    {
        CornerRadius = new CornerRadius(8), Background = bg ?? ChipFill, Padding = new Thickness(9, 3, 9, 4), Margin = new Thickness(0, 0, 6, 6),
        Child = new TextBlock { Text = t, FontSize = size, Foreground = fg ?? B("TextDimBrush") },
    };

    /// <summary>A faceted gem in the theme's colours: the page's picture.</summary>
    FrameworkElement Gem(double size)
    {
        var accent = (B("AccentBrush") as SolidColorBrush)?.Color ?? Color.FromRgb(0x8C, 0x7B, 0xFF);
        Color Mix(Color a, Color b, double t) => Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
        var light = Mix(accent, Colors.White, 0.55); var dark = Mix(accent, Colors.Black, 0.45); var deep = Mix(accent, Colors.Black, 0.7);
        var c = new Canvas { Width = 100, Height = 120 };
        void Face(string d, Color a, Color b)
        {
            var g = new LinearGradientBrush(a, b, new Point(0, 0), new Point(1, 1));
            c.Children.Add(new Shape { Data = Geometry.Parse(d), Fill = g, Stroke = new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF)), StrokeThickness = 0.6, StrokeLineJoin = PenLineJoin.Round });
        }
        Face("M50 4 L78 24 L50 34 L22 24 Z", light, accent);          // crown
        Face("M22 24 L50 34 L50 116 Z", accent, dark);                 // left pavilion
        Face("M78 24 L50 34 L50 116 Z", Mix(accent, Colors.White, 0.2), deep);
        Face("M4 30 L22 24 L50 116 Z", dark, deep);                    // far left
        Face("M96 30 L78 24 L50 116 Z", Mix(accent, Colors.Black, 0.25), deep);
        Face("M4 30 L22 24 L50 4 Z", Mix(accent, Colors.White, 0.35), accent);
        Face("M96 30 L78 24 L50 4 Z", Mix(accent, Colors.White, 0.1), dark);
        var glow = new Ellipse { Width = 140, Height = 140, Fill = new RadialGradientBrush(Color.FromArgb(0x55, accent.R, accent.G, accent.B), Colors.Transparent) };
        var host = new Grid { Width = size * 1.4, Height = size * 1.4 };
        host.Children.Add(new Viewbox { Child = glow });
        host.Children.Add(new Viewbox { Width = size, Height = size * 1.2, Child = c });
        return host;
    }

    // ───────── The page ─────────

    void BuildPage()
    {
        _root.Children.Clear();
        var build = Poe2Service.Build;
        _root.Children.Add(Hero(build));
        if (build == null) { _root.Children.Add(HowItWorks()); return; }

        var stages = Poe2Service.Stages;
        var now = Poe2Service.CurrentStage;
        if (_stage < 0 || _stage >= stages.Count) _stage = now != null ? stages.IndexOf(now) : 0;
        var stage = stages[_stage];

        if (stages.Count > 1)
        {
            var tabs = new WrapPanel { Margin = new Thickness(0, 4, 0, 10) };
            for (int i = 0; i < stages.Count; i++)
            {
                int k = i;
                var s = stages[i];
                var label = new StackPanel { Orientation = Orientation.Horizontal };
                if (s == now && Poe2Service.Level > 0)
                    label.Children.Add(new Ellipse { Width = 6, Height = 6, Fill = B("AccentBrush"), Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = Loc.T("Your level now") });
                label.Children.Add(new TextBlock { Text = s.Title });
                label.Children.Add(new TextBlock { Text = "  " + (s.To >= 100 ? s.From + "+" : s.From + "–" + s.To), Opacity = 0.6 });
                var tab = new RadioButton { Style = Res<Style>("Chip"), GroupName = "poe2-stage", Content = label, IsChecked = i == _stage, Margin = new Thickness(0, 0, 8, 8) };
                tab.Checked += (_, _) => { if (_stage != k) { _stage = k; Build(); } };
                tabs.Children.Add(tab);
            }
            _root.Children.Add(tabs);
        }

        // Two columns: skills and passives | gear, in game, last session.
        var cols = new Grid();
        cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.35, GridUnitType.Star) });
        cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 280 });
        var left = new StackPanel(); var right = new StackPanel();
        Grid.SetColumn(right, 2);
        cols.Children.Add(left); cols.Children.Add(right);
        left.Children.Add(Skills(stage));
        left.Children.Add(Passives(stages, _stage));
        right.Children.Add(InGame());
        right.Children.Add(Gear(build, stage));
        if (Poe2Service.Running || Poe2Service.Level > 0) right.Children.Add(Session());
        _root.Children.Add(cols);
        if (build.Notes.Length > 0) _root.Children.Add(Notes(build.Notes));
    }

    UIElement Hero(PobBuild build)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(Text(Loc.T("Path of Exile 2 · Build guide"), 13, "TextDimBrush", FontWeights.Medium));

        if (build == null)
        {
            var h = new TextBlock { Style = Res<Style>("H1"), Text = Loc.T("Bring your build into the game"), Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
            left.Children.Add(h);
            left.Children.Add(new TextBlock { Style = Res<Style>("Sub"), MaxWidth = 560, HorizontalAlignment = HorizontalAlignment.Left, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 18),
                Text = Loc.T("Paste a build from any guide. Vanta puts it in the game's own Build Planner, so the game highlights your passive tree, skills and gear for your level, and keeps a small guide on screen while you play.") });
            left.Children.Add(ImportBox());
        }
        else
        {
            var title = new TextBlock { Style = Res<Style>("H1"), Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
            title.Inlines.Add(new System.Windows.Documents.Run(build.Title));
            if (build.MainSkill.Length > 0) title.Inlines.Add(new System.Windows.Documents.Run("  " + build.MainSkill) { Foreground = B("AccentBrush") });
            left.Children.Add(title);
            var final = Poe2Service.Stages.LastOrDefault(s => s.Tree != null)?.Tree;
            var meta = new List<string> { build.Class };
            if (final != null) meta.Add(Loc.F("{0} passives", final.Nodes.Count));
            int skillCount = Poe2Service.Stages.LastOrDefault()?.Skills?.Skills.Count(s => s.Enabled && s.Main != null) ?? 0;
            if (skillCount > 0) meta.Add(Loc.F("{0} skills", skillCount));
            if (Poe2Service.Stages.Count > 1) meta.Add(Loc.F("{0} stages", Poe2Service.Stages.Count));
            if (S.Source.Length > 0 && Uri.TryCreate(S.Source, UriKind.Absolute, out var u)) meta.Add(Loc.F("from {0}", u.Host.Replace("www.", "")));
            left.Children.Add(Text(string.Join("  ·  ", meta.Where(x => !string.IsNullOrEmpty(x))), 13.5, "TextDimBrush", null, true).Also(t => t.Margin = new Thickness(0, 8, 0, 18)));

            var buttons = new WrapPanel();
            var send = new Button { Style = Res<Style>("PrimaryButton"), Margin = new Thickness(0, 0, 10, 8), Content = Loc.T("Send to the game's Build Planner") };
            send.Click += (_, _) => SendToGame(build);
            var change = new Button { Style = Res<Style>("GhostButton"), Margin = new Thickness(0, 0, 10, 8), Content = Loc.T("Change build") };
            change.Click += (_, _) => { S.Code = ""; S.Source = ""; TweakEngine.Save(); _stage = -1; _status = ""; Poe2Overlay.Update(); Build(); };
            buttons.Children.Add(send); buttons.Children.Add(change);
            left.Children.Add(buttons);
        }
        if (_status.Length > 0)
            left.Children.Add(Text(_status, 12.5, _statusKind == "bad" ? "BadBrush" : _statusKind == "good" ? "GoodBrush" : "TextDimBrush", null, true).Also(t => { t.Margin = new Thickness(0, 6, 0, 0); t.MaxWidth = 620; t.HorizontalAlignment = HorizontalAlignment.Left; }));

        g.Children.Add(left);
        var art = Gem(build == null ? 120 : 104);
        art.Margin = new Thickness(24, -10, 6, -10);
        art.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(art, 1);
        g.Children.Add(art);
        return new Border { Style = Res<Style>("HeroCard"), Child = g, Margin = new Thickness(0, 0, 0, 18), Padding = new Thickness(30, 26, 30, 26) };
    }

    UIElement ImportBox()
    {
        var sp = new StackPanel { MaxWidth = 640, HorizontalAlignment = HorizontalAlignment.Left };
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var box = new TextBox { Style = Res<Style>("SearchBox"), Height = 42, VerticalContentAlignment = VerticalAlignment.Center, ToolTip = Loc.T("A pobb.in, poe.ninja, Maxroll or poe2db link, or a Path of Building code") };
        var hint = new TextBlock { Text = Loc.T("Paste a build link or Path of Building code"), Foreground = B("TextFaintBrush"), IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
        box.TextChanged += (_, _) => hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var hold = new Grid(); hold.Children.Add(box); hold.Children.Add(hint);
        row.Children.Add(hold);
        var go = new Button { Style = Res<Style>("PrimaryButton"), Content = Loc.T("Import"), Margin = new Thickness(10, 0, 0, 0), MinWidth = 96 };
        Grid.SetColumn(go, 1);
        row.Children.Add(go);
        async void Import()
        {
            var text = box.Text.Trim();
            if (text.Length == 0) return;
            go.IsEnabled = false; _status = Loc.T("Reading the build…"); _statusKind = "";
            try
            {
                var code = await PobBuild.CodeFrom(text, Http);
                var b = PobBuild.FromCode(code);
                S.Code = code; S.Source = Uri.TryCreate(text, UriKind.Absolute, out _) ? text : ""; S.Imported = DateTime.Now;
                TweakEngine.Save();
                TweakEngine.AddLog("games", $"Path of Exile 2 build imported: {b.Title} {b.MainSkill}".Trim());
                _stage = -1;
                _status = Loc.T("Imported. Send it to the game's Build Planner so the game highlights it as you level."); _statusKind = "good";
                Poe2Overlay.Update();
            }
            catch (FormatException) { _status = Loc.T("That isn't a Path of Building code. Copy the whole code, or the build's link."); _statusKind = "bad"; }
            catch (InvalidOperationException ex) { _status = Loc.T(ex.Message); _statusKind = "bad"; }
            catch (Exception) { _status = Loc.T("Couldn't read that build. Check the link, or paste the Path of Building code itself."); _statusKind = "bad"; }
            Build();
        }
        go.Click += (_, _) => Import();
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Import(); };
        sp.Children.Add(row);
        var sites = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        foreach (var s in new[] { "pobb.in", "poe.ninja", "Maxroll", "poe2db", "Path of Building code" })
            sites.Children.Add(Pill(s, B("TextFaintBrush"), 11.5));
        sp.Children.Add(sites);
        return sp;
    }

    void SendToGame(PobBuild build)
    {
        try
        {
            var name = string.IsNullOrEmpty(build.MainSkill) ? build.Title : build.Title + " · " + build.MainSkill;
            var e = BuildGuide.ToBuildFile(build, name, S.Source.Length > 0 ? S.Source : null);
            BuildGuide.SendToGame(e);
            TweakEngine.AddLog("games", $"Sent \"{name}\" to Path of Exile 2's Build Planner");
            _status = Loc.F("Sent. In Path of Exile 2, open the Build Planner and pick \"{0}\": the game highlights your passives, skills and gear for your level.", name)
                + (e.Unmapped > 0 ? " " + Loc.F("{0} passives weren't recognised (the tree changed since this build was made) and were left out.", e.Unmapped) : "");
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

    UIElement HowItWorks()
    {
        var g = new UniformGrid { Columns = 3 };
        void Step(string n, string title, string text)
        {
            var sp = new StackPanel { Margin = new Thickness(0, 0, 14, 0) };
            sp.Children.Add(new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(9), Background = ChipFill, HorizontalAlignment = HorizontalAlignment.Left,
                Child = new TextBlock { Text = n, FontWeight = FontWeights.SemiBold, Foreground = B("AccentBrush"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
            sp.Children.Add(Text(Loc.T(title), 14.5, "TextBrush", FontWeights.SemiBold).Also(t => t.Margin = new Thickness(0, 12, 0, 4)));
            sp.Children.Add(Text(Loc.T(text), 12.5, "TextDimBrush", null, true));
            g.Children.Add(Card(sp, new Thickness(0, 0, 14, 0)));
        }
        Step("1", "Import", "Paste a build link from pobb.in, poe.ninja, Maxroll or poe2db, or a Path of Building code from any guide.");
        Step("2", "Send it to the game", "Vanta writes it into the game's own Build Planner, so the passive tree, skills and gear are highlighted for your level.");
        Step("3", "Play", "A small guide shows your stage, skills and gear to look for. When you die, the last 30 seconds are saved as a clip.");
        return g;
    }

    UIElement Skills(BuildStage stage)
    {
        var sp = new StackPanel();
        var skills = stage.Skills?.Skills.Where(s => s.Enabled && s.Main != null).ToList() ?? new();
        sp.Children.Add(CardTitle("Skills", skills.Count > 0 ? skills.Count.ToString(CultureInfo.CurrentCulture) : null));
        if (skills.Count == 0) sp.Children.Add(Text(Loc.T("This stage has no skills in the build."), 12.5, "TextFaintBrush").Also(t => t.Margin = new Thickness(0, 8, 0, 0)));
        bool first = true;
        foreach (var sk in skills)
        {
            var row = new Grid { Margin = new Thickness(0, first ? 12 : 0, 0, 0) };
            if (!first) sp.Children.Add(new Border { Height = 1, Background = B("BorderBrush"), Opacity = 0.6, Margin = new Thickness(0, 12, 0, 12) });
            first = false;
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            var dot = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(10), Background = ChipFill, VerticalAlignment = VerticalAlignment.Top,
                Child = new Shape { Data = Geometry.Parse("M6 0 L12 5 L6 14 L0 5 Z"), Fill = B("AccentBrush"), Width = 10, Height = 12, Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            row.Children.Add(dot);
            var body = new StackPanel { Margin = new Thickness(12, 0, 0, 0) };
            var name = new TextBlock { FontSize = 14.5, FontWeight = FontWeights.SemiBold, Foreground = B("TextBrush") };
            name.Inlines.Add(new System.Windows.Documents.Run(sk.Main.Name));
            if (sk.Main.Level > 1) name.Inlines.Add(new System.Windows.Documents.Run("   " + Loc.F("level {0}", sk.Main.Level)) { FontSize = 12, FontWeight = FontWeights.Normal, Foreground = B("TextFaintBrush") });
            body.Children.Add(name);
            var sup = sk.Supports.ToList();
            if (sup.Count > 0)
            {
                var wrap = new WrapPanel { Margin = new Thickness(0, 7, 0, -6) };
                foreach (var gm in sup) wrap.Children.Add(Pill(gm.Name.Replace(" Support", ""), gm.Support ? B("TextDimBrush") : B("TextBrush"), 12));
                body.Children.Add(wrap);
            }
            Grid.SetColumn(body, 1);
            row.Children.Add(body);
            sp.Children.Add(row);
        }
        return Card(sp);
    }

    UIElement Passives(List<BuildStage> stages, int index)
    {
        var sp = new StackPanel();
        var all = BuildGuide.PassivesOf(stages[index].Tree);
        var fresh = BuildGuide.NewIn(stages, index).Select(p => p.PobId).ToHashSet();
        sp.Children.Add(CardTitle("Passives", stages[index].Tree == null ? null : Loc.F("{0} points", stages[index].Tree.Nodes.Count)));
        if (all.Count == 0)
        {
            sp.Children.Add(Text(Loc.T("No passive tree in this build."), 12.5, "TextFaintBrush").Also(t => t.Margin = new Thickness(0, 8, 0, 0)));
            return Card(sp);
        }
        var keys = all.Where(p => p.Keystone || p.Ascendancy.Length > 0 && p.Notable).ToList();
        var notables = all.Where(p => p.Notable && p.Ascendancy.Length == 0).ToList();
        if (keys.Count > 0)
        {
            sp.Children.Add(Text(Loc.T("Keystones and ascendancy"), 12, "TextFaintBrush", FontWeights.Medium).Also(t => t.Margin = new Thickness(0, 12, 0, 8)));
            var wrap = new WrapPanel();
            foreach (var p in keys)
                wrap.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(9), BorderBrush = B("AccentBrush"), BorderThickness = new Thickness(1), Background = ChipFill,
                    Padding = new Thickness(10, 4, 10, 5), Margin = new Thickness(0, 0, 6, 6),
                    Child = new TextBlock { Text = p.Name, FontSize = 12.5, FontWeight = FontWeights.Medium, Foreground = B("TextBrush") },
                    ToolTip = fresh.Contains(p.PobId) && index > 0 ? Loc.T("New in this stage") : null,
                });
            sp.Children.Add(wrap);
        }
        if (notables.Count > 0)
        {
            sp.Children.Add(Text(Loc.T("Notables"), 12, "TextFaintBrush", FontWeights.Medium).Also(t => t.Margin = new Thickness(0, 10, 0, 8)));
            var wrap = new WrapPanel();
            foreach (var p in notables.OrderByDescending(p => fresh.Contains(p.PobId) && index > 0))
            {
                bool isNew = fresh.Contains(p.PobId) && index > 0;
                var pill = Pill(p.Name, isNew ? B("TextBrush") : B("TextDimBrush"), 12);
                if (isNew) { pill.BorderBrush = B("GoodBrush"); pill.BorderThickness = new Thickness(1); pill.ToolTip = Loc.T("New in this stage"); }
                wrap.Children.Add(pill);
            }
            sp.Children.Add(wrap);
        }
        int small = all.Count - keys.Count - notables.Count;
        sp.Children.Add(Text(Loc.F("+ {0} smaller passives. The game's Build Planner shows them all on the tree.", small), 12, "TextFaintBrush", null, true).Also(t => t.Margin = new Thickness(0, 6, 0, 0)));
        return Card(sp);
    }

    UIElement Gear(PobBuild build, BuildStage stage)
    {
        var sp = new StackPanel();
        sp.Children.Add(CardTitle("Gear"));
        var order = new[] { "Weapon 1", "Weapon 2", "Weapon 1 Swap", "Helmet", "Body Armour", "Gloves", "Boots", "Amulet", "Ring 1", "Ring 2", "Belt" };
        var slots = (stage.Gear?.Slots ?? new()).Where(s => build.Items.ContainsKey(s.ItemId) && !s.Slot.StartsWith("Flask") && !s.Slot.StartsWith("Charm"))
            .OrderBy(s => { int i = Array.IndexOf(order, s.Slot); return i < 0 ? 99 : i; }).ToList();
        if (slots.Count == 0) { sp.Children.Add(Text(Loc.T("No gear in this stage."), 12.5, "TextFaintBrush").Also(t => t.Margin = new Thickness(0, 8, 0, 0))); return Card(sp); }
        foreach (var (slot, id) in slots)
        {
            var item = build.Items[id];
            var row = new StackPanel { Margin = new Thickness(0, 12, 0, 0), ToolTip = item.Mods.Count > 0 ? string.Join("\n", item.Mods) : null };
            var top = new Grid();
            top.Children.Add(Text(Loc.T(slot.Replace(" 1 Swap", " (swap)")), 11.5, "TextFaintBrush"));
            row.Children.Add(top);
            var ink = item.Rarity switch { "UNIQUE" => UniqueInk, "RARE" => RareInk, "MAGIC" => MagicInk, _ => B("TextBrush") };
            var name = new TextBlock { FontSize = 13.5, FontWeight = FontWeights.Medium, Foreground = ink, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) };
            name.Text = item.Unique ? item.Name : item.Base.Length > 0 ? item.Base : item.Name;
            row.Children.Add(name);
            var mods = item.Mods.Take(item.Unique ? 0 : 2).ToList();
            if (mods.Count > 0) row.Children.Add(Text(string.Join("  ·  ", mods), 11.5, "TextDimBrush").Also(t => t.Margin = new Thickness(0, 2, 0, 0)));
            sp.Children.Add(row);
        }
        return Card(sp);
    }

    UIElement InGame()
    {
        var sp = new StackPanel();
        sp.Children.Add(CardTitle("In the game"));
        void Toggle(string title, string text, bool on, Action<bool> set)
        {
            var g = new Grid { Margin = new Thickness(0, 14, 0, 0) };
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var t = new StackPanel();
            t.Children.Add(Text(Loc.T(title), 13.5, "TextBrush", FontWeights.Medium));
            t.Children.Add(Text(Loc.T(text), 12, "TextDimBrush", null, true).Also(x => x.Margin = new Thickness(0, 2, 0, 0)));
            g.Children.Add(t);
            var sw = new CheckBox { Style = Res<Style>("Switch"), IsChecked = on, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(14, 2, 0, 0) };
            sw.Click += (_, _) => { set(sw.IsChecked == true); TweakEngine.Save(); Poe2Overlay.Update(); };
            Grid.SetColumn(sw, 1);
            g.Children.Add(sw);
            sp.Children.Add(g);
        }
        Toggle("Guide over the game", "Your stage, skills and gear to look for. Drag it anywhere; use windowed fullscreen in the game.", S.ShowGuide, v => S.ShowGuide = v);
        Toggle("Death replays", "When you die, the last 30 seconds are saved as a clip named after the area.", S.DeathClips, v => S.DeathClips = v);
        if (S.DeathClips && ClipsService.State == ClipsState.Off)
            sp.Children.Add(Text(Loc.T("Clips are off, so there's nothing to save from. Turn them on in Clips."), 12, "WarnBrush", null, true).Also(t => t.Margin = new Thickness(0, 8, 0, 0)));
        return Card(sp);
    }

    UIElement Session()
    {
        var sp = new StackPanel();
        sp.Children.Add(CardTitle(Poe2Service.Running ? "Playing now" : "Last session"));
        var g = new UniformGrid { Columns = 3, Margin = new Thickness(0, 12, 0, 0) };
        void Stat(string label, string value)
        {
            var s = new StackPanel();
            s.Children.Add(Text(Loc.T(label), 11.5, "TextFaintBrush"));
            s.Children.Add(Text(value, 20, "TextBrush", FontWeights.SemiBold).Also(t => t.Margin = new Thickness(0, 2, 0, 0)));
            g.Children.Add(s);
        }
        Stat("Level", Poe2Service.Level > 0 ? Poe2Service.Level.ToString(CultureInfo.CurrentCulture) : "–");
        Stat("Deaths", Poe2Service.Deaths.ToString(CultureInfo.CurrentCulture));
        Stat("Areas", Poe2Service.Areas.ToString(CultureInfo.CurrentCulture));
        sp.Children.Add(g);
        var who = new List<string>();
        if (S.Character.Length > 0) who.Add(S.Character);
        if (Poe2Service.Class.Length > 0) who.Add(Poe2Service.Class);
        if (Poe2Service.Area.Length > 0) who.Add(Poe2Service.Area);
        if (who.Count > 0) sp.Children.Add(Text(string.Join("  ·  ", who), 12, "TextDimBrush").Also(t => t.Margin = new Thickness(0, 10, 0, 0)));
        return Card(sp);
    }

    UIElement Notes(string notes)
    {
        var sp = new StackPanel();
        sp.Children.Add(CardTitle("Guide notes"));
        bool longOne = notes.Length > 900;
        var text = Text(longOne ? notes[..900].TrimEnd() + "…" : notes, 13, "TextDimBrush", null, true);
        text.Margin = new Thickness(0, 10, 0, 0); text.LineHeight = 20;
        sp.Children.Add(text);
        if (longOne)
        {
            var more = new Button { Style = Res<Style>("LinkButton"), Content = Loc.T("Show all"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
            more.Click += (_, _) => { text.Text = notes; more.Visibility = Visibility.Collapsed; };
            sp.Children.Add(more);
        }
        return Card(sp);
    }
}
