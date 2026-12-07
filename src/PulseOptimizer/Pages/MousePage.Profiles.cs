using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Pulse.Core.Input;
using Pulse.Core.Mouse;
using Pulse.Ui;

namespace Pulse.Pages;

/// <summary>
/// Profiles like G HUB's (named setups you create, switch, link to games, copy and share), the button jobs Vanta runs
/// for the active profile, button binds stored on the mouse (generic drivers and Logitech onboard profiles), and the
/// rest of what drivers can change.
/// </summary>
public partial class MousePage
{
    static MouseSettings Profiles => (Core.TweakEngine.State.Mouse ??= new MouseSettings()).Normalize();

    string _editing;          // the profile whose editor is open on the Profiles tab
    string _profileNote;      // what the last switch did ("1600 DPI · 1K Hz")
    string _listening;        // the button waiting for a key or shortcut ("vanta:back", "onboard:5")

    void Redraw() { if (_current != null) ShowDevice(null); else ShowList(null); }

    /// <summary>A game or a button switched profile: show it (the page may be showing the old one).</summary>
    void OnProfileChanged(MouseProfile p) => Dispatcher.BeginInvoke(() => { if (IsLoaded && _listening == null && DevicesView.Visibility == Visibility.Visible && !_busy) Redraw(); });

    /// <summary>Switches profile by hand (it becomes the default), then reads the mouse back so the page shows what it has.</summary>
    async void UseProfile(MouseProfile p)
    {
        _profileNote = Loc.F("Switching to {0}…", p.Name);
        Redraw();
        var done = await MouseService.Activate(p, manual: true);
        _profileNote = done != null ? Loc.F("{0}: {1}", p.Name, done) : null;
        if (_current != null && _clientId != 0 && !_busy) { _busy = true; try { await ReadStatus(_gen); } catch { } finally { _busy = false; } }
        Redraw();
    }

    // ───────── the profile bar ─────────

    FrameworkElement ProfileBar()
    {
        var s = Profiles;
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 12), LastChildFill = false };
        row.Children.Add(new TextBlock { Text = Loc.T("Profile"), FontSize = 12.5, Foreground = Res("TextDimBrush"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
        var pick = new ComboBox { Width = 220, VerticalAlignment = VerticalAlignment.Center };
        foreach (var p in s.Profiles) pick.Items.Add(new ComboBoxItem { Content = p.Name, Tag = p.Id });
        pick.SelectedItem = pick.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == s.Active.Id);
        pick.SelectionChanged += (_, _) => { if (pick.SelectedItem is ComboBoxItem { Tag: string id } && id != s.ActiveProfile && s.Get(id) is { } p) UseProfile(p); };
        row.Children.Add(pick);
        if (_status.ValueKind == JsonValueKind.Object)
        {
            var save = new Button { Content = Loc.T("Save mouse into profile"), Style = (Style)FindResource("GhostButton"), Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(10, 4, 10, 4),
                ToolTip = Loc.T("Stores the mouse's DPI, polling rate and sensor settings in this profile, so switching to it puts them back.") };
            save.Click += (_, _) =>
            {
                Capture(s.Active);
                Core.TweakEngine.Save();
                _profileNote = Loc.F("Saved into {0}: {1}", s.Active.Name, Loc.T(s.Active.Summary()));
                Redraw();
            };
            row.Children.Add(save);
        }
        var sp = new StackPanel();
        sp.Children.Add(row);
        if (_profileNote != null) sp.Children.Add(new TextBlock { Text = _profileNote, FontSize = 11.5, Foreground = Green, Margin = new Thickness(0, -6, 0, 10), TextWrapping = TextWrapping.Wrap });
        return sp;
    }

    /// <summary>Copies what the mouse has now (only what its driver can also write) into a profile.</summary>
    void Capture(MouseProfile p)
    {
        var stages = Nums("dpiStages");
        if (stages.Count > 0 && _methods.Contains("setDpiStageValue"))
        {
            p.DpiStages = stages.Select(x => (int)x).ToList();
            p.ActiveStage = double.IsNaN(Num("activeDpiStage")) ? -1 : (int)Num("activeDpiStage");
            p.Dpi = 0;
        }
        else if (!double.IsNaN(Num("dpi")) && (_methods.Contains("setDpi") || _methods.Contains("setDpiStageValue"))) { p.Dpi = (int)Num("dpi"); p.DpiStages = new(); }
        if (!double.IsNaN(Num("pollingRateHz")) && _methods.Contains("setPollingRate") && !Hint("pollingReadOnly")) p.PollingHz = (int)Num("pollingRateHz");
        if (Str("liftOffDistance") is { } lod && _methods.Contains("setLiftOffDistance")) p.LiftOff = lod;
        if (!double.IsNaN(Num("debounceMs")) && _methods.Contains("setDebounceTime")) p.DebounceMs = (int)Num("debounceMs");
        if (_methods.Contains("setMotionSync") && Bool("motionSync") is { } ms) p.MotionSync = ms;
        if (_methods.Contains("setAngleSnapping") && Bool("angleSnapping") is { } an) p.AngleSnapping = an;
        if (_methods.Contains("setRippleControl") && Bool("rippleControl") is { } rc) p.RippleControl = rc;
    }

    // ───────── Profiles ─────────

    FrameworkElement ProfilesPanel()
    {
        var s = Profiles;
        var sp = new StackPanel();
        void Save() { Core.TweakEngine.Save(); GameSessionService.Refresh(); }
        sp.Children.Add(Note(Loc.T("Make a profile for each way you play, like in G HUB. Each one keeps its own DPI, polling rate, sensor settings and button jobs. Link games to a profile and Vanta switches to it while they run.")));
        sp.Children.Add(SwitchRow(Loc.T("Switch profiles by game"), Loc.T("When a linked game starts its profile goes on, and your default comes back when it closes."), s.AutoSwitch, v => { s.AutoSwitch = v; Save(); }));

        foreach (var p in s.Profiles.ToList())
        {
            bool on = p.Id == s.ActiveProfile, def = p.Id == s.DefaultProfile, open = p.Id == _editing;
            var card = new StackPanel();
            var head = new DockPanel();
            var actions = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(actions, Dock.Right);
            Button Act(string text, Action click, bool primary = false)
            {
                var b = new Button { Content = Loc.T(text), Style = (Style)FindResource("GhostButton"), Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(10, 4, 10, 4) };
                if (primary) { b.Background = GreenDim; b.BorderBrush = Green; b.Foreground = Green; }
                b.Click += (_, _) => click();
                actions.Children.Add(b);
                return b;
            }
            if (!on) Act("Use", () => UseProfile(p), primary: true);
            Act(open ? "Done" : "Edit", () => { _editing = open ? null : p.Id; Redraw(); });
            Act("Duplicate", () => { var c = p.Copy(s.FreeName(p.Name + " copy")); s.Profiles.Insert(s.Profiles.IndexOf(p) + 1, c); _editing = c.Id; Save(); Redraw(); });
            if (s.Profiles.Count > 1) Act("Delete", () =>
            {
                if (MessageBox.Show(Loc.F("Delete the profile \"{0}\"?", p.Name), "Vanta", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                bool wasOn = on;
                s.Remove(p.Id);
                Save();
                if (wasOn) UseProfile(s.Default); else Redraw();
            });
            head.Children.Add(actions);
            var title = new StackPanel();
            var nameRow = new WrapPanel();
            nameRow.Children.Add(new TextBlock { Text = p.Name, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Res("TextBrush"), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
            if (on) nameRow.Children.Add(Pill(Loc.T("On now"), Green, GreenDim));
            if (def) nameRow.Children.Add(Pill(Loc.T("Default"), Res("TextDimBrush") as SolidColorBrush, Inset));
            title.Children.Add(nameRow);
            var line = Loc.T(p.Summary());
            if (p.Games.Count > 0) line += "  ·  " + Loc.F("Games: {0}", string.Join(", ", p.Games));
            title.Children.Add(new TextBlock { Text = line, FontSize = 11.5, Foreground = Res("TextDimBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
            head.Children.Add(title);
            card.Children.Add(head);
            if (open) card.Children.Add(ProfileEditor(p, Save));
            sp.Children.Add(new Border
            {
                Child = card, Padding = new Thickness(14, 12, 14, 12), Margin = new Thickness(0, 8, 0, 0), CornerRadius = new CornerRadius(8),
                Background = Inset, BorderBrush = on ? Green : CardLine, BorderThickness = new Thickness(1),
            });
        }

        var bottom = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
        Button Bottom(string text, Action click)
        {
            var b = new Button { Content = Loc.T(text), Style = (Style)FindResource("GhostButton"), Margin = new Thickness(0, 0, 8, 0) };
            b.Click += (_, _) => click();
            bottom.Children.Add(b);
            return b;
        }
        Bottom("New profile", () =>
        {
            var p = new MouseProfile { Name = s.FreeName(Loc.T("New profile")) };
            if (_status.ValueKind == JsonValueKind.Object) Capture(p);
            s.Profiles.Add(p);
            _editing = p.Id;
            Save();
            Redraw();
        });
        Button copy = null;
        copy = Bottom("Copy to share", () =>
        {
            try { Clipboard.SetText(JsonSerializer.Serialize(s.Active, new JsonSerializerOptions { WriteIndented = true })); copy!.Content = Loc.T("Copied"); } catch { }
        });
        copy.ToolTip = Loc.T("Copies the profile that's on as text, to paste into Vanta on another PC.");
        Bottom("Paste a profile", () =>
        {
            try
            {
                var p = JsonSerializer.Deserialize<MouseProfile>(Clipboard.GetText());
                if (p == null) throw new FormatException();
                p.Id = MouseProfile.NewId();
                p.Name = s.FreeName(string.IsNullOrWhiteSpace(p.Name) ? Loc.T("Pasted profile") : p.Name.Trim());
                p.Games ??= new(); p.Remaps = (p.Remaps ?? new()).Where(r => ButtonRemap.Buttons.Contains(r.Key) && ButtonRemap.IsValid(r.Value)).ToDictionary(r => r.Key, r => r.Value);
                p.DpiStages = (p.DpiStages ?? new()).Where(d => d is >= 50 and <= 50000).Take(8).ToList();
                if (p.Dpi is < 0 or > 50000) p.Dpi = 0;
                s.Profiles.Add(p);
                _editing = p.Id;
                Save();
            }
            catch { _profileNote = Loc.T("The clipboard doesn't hold a Vanta mouse profile."); }
            Redraw();
        });
        sp.Children.Add(bottom);
        return sp;
    }

    /// <summary>Everything a profile keeps. "Keep" leaves that setting as the mouse has it.</summary>
    FrameworkElement ProfileEditor(MouseProfile p, Action save)
    {
        var s = Profiles;
        var sp = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        bool live = _status.ValueKind == JsonValueKind.Object;
        ComboBox Combo(double width = 140) => new() { Width = width, HorizontalAlignment = HorizontalAlignment.Left };

        var name = new TextBox { Style = (Style)FindResource("SearchBox"), Width = 240, Text = p.Name, HorizontalAlignment = HorizontalAlignment.Left };
        void Rename() { var t = name.Text.Trim(); if (t.Length > 0 && t != p.Name) { p.Name = t.Length > 40 ? t[..40] : t; save(); Redraw(); } }
        name.LostKeyboardFocus += (_, _) => Rename();
        name.KeyDown += (_, e) => { if (e.Key == Key.Enter) Rename(); };
        sp.Children.Add(Field(Loc.T("Name"), name, null));

        var def = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = p.Id == s.DefaultProfile, IsEnabled = p.Id != s.DefaultProfile, HorizontalAlignment = HorizontalAlignment.Left };
        def.Click += (_, _) => { s.DefaultProfile = p.Id; save(); Redraw(); };
        sp.Children.Add(Field(Loc.T("Default profile"), def, Loc.T("Used whenever no linked game is running.")));

        // Linked games
        var games = new WrapPanel();
        foreach (var g in p.Games.ToList())
        {
            var chip = new Button { Content = g + "  ×", Style = (Style)FindResource("GhostButton"), Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(10, 3, 10, 3), ToolTip = Loc.T("Unlink") };
            chip.Click += (_, _) => { p.Games.Remove(g); save(); Redraw(); };
            games.Children.Add(chip);
        }
        var addGame = new ComboBox { Width = 200, IsEditable = true, Margin = new Thickness(0, 0, 6, 6) };
        var taken = s.Profiles.SelectMany(x => x.Games).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var n in Core.Games.GameCatalog.All.Select(x => x.Name).Distinct().OrderBy(n => n)) if (!taken.Contains(n)) addGame.Items.Add(n);
        if (GameSessionService.CurrentGame is { } running && !taken.Contains(running)) addGame.Text = running;
        var link = new Button { Content = Loc.T("Link game"), Style = (Style)FindResource("GhostButton"), Margin = new Thickness(0, 0, 6, 6) };
        link.Click += (_, _) =>
        {
            var g = addGame.Text?.Trim();
            if (string.IsNullOrEmpty(g)) return;
            foreach (var other in s.Profiles) other.Games.RemoveAll(x => string.Equals(x, g, StringComparison.OrdinalIgnoreCase));   // one profile per game
            p.Games.Add(g);
            save();
            Redraw();
        };
        games.Children.Add(addGame);
        games.Children.Add(link);
        sp.Children.Add(Field(Loc.T("Games"), games, Loc.T("A game can belong to one profile.")));

        // DPI
        var dpi = new TextBox { Style = (Style)FindResource("SearchBox"), Width = 240, HorizontalAlignment = HorizontalAlignment.Left,
            Text = p.DpiStages.Count > 0 ? string.Join(", ", p.DpiStages) : p.Dpi > 0 ? p.Dpi.ToString(CultureInfo.CurrentCulture) : "" };
        void SetDpi()
        {
            var values = dpi.Text.Split(new[] { ',', ';', '/', ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(t => TryNum(t, out var v) ? (int)v : 0).Where(v => v is >= 50 and <= 50000).Take(8).ToList();
            if (values.Count > 1) { p.DpiStages = values; p.Dpi = 0; if (p.ActiveStage >= values.Count) p.ActiveStage = 0; }
            else { p.DpiStages = new(); p.Dpi = values.Count == 1 ? values[0] : 0; p.ActiveStage = -1; }
            save();
            Redraw();
        }
        dpi.LostKeyboardFocus += (_, _) => SetDpi();
        dpi.KeyDown += (_, e) => { if (e.Key == Key.Enter) SetDpi(); };
        sp.Children.Add(Field(Loc.T("DPI"), dpi, Loc.T("One value, or your stages separated by commas (400, 800, 1600). Empty keeps what the mouse has.")));
        if (p.DpiStages.Count > 1)
        {
            var stage = Combo();
            for (int i = 0; i < p.DpiStages.Count; i++) stage.Items.Add(new ComboBoxItem { Content = Loc.F("Stage {0}: {1}", i + 1, p.DpiStages[i]), Tag = i });
            stage.SelectedIndex = Math.Clamp(p.ActiveStage, 0, p.DpiStages.Count - 1);
            stage.SelectionChanged += (_, _) => { p.ActiveStage = stage.SelectedIndex; save(); };
            sp.Children.Add(Field(Loc.T("Start on"), stage, null));
        }

        // Polling rate
        var hz = Combo();
        hz.Items.Add(new ComboBoxItem { Content = Loc.T("Keep"), Tag = 0 });
        foreach (var r in live ? Rates() : new List<double> { 125, 250, 500, 1000, 2000, 4000, 8000 })
            hz.Items.Add(new ComboBoxItem { Content = r >= 1000 ? Loc.F("{0}K Hz", r / 1000) : Loc.F("{0} Hz", r), Tag = (int)r });
        hz.SelectedItem = hz.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (int)i.Tag == p.PollingHz) ?? hz.Items[0];
        hz.SelectionChanged += (_, _) => { p.PollingHz = (int)((ComboBoxItem)hz.SelectedItem).Tag; save(); };
        sp.Children.Add(Field(Loc.T("Polling rate"), hz, null));

        // Lift-off
        var lod = Combo();
        foreach (var v in new[] { null, "Low", "Medium", "High" }) lod.Items.Add(new ComboBoxItem { Content = Loc.T(v ?? "Keep"), Tag = v });
        lod.SelectedItem = lod.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == p.LiftOff) ?? lod.Items[0];
        lod.SelectionChanged += (_, _) => { p.LiftOff = (string)((ComboBoxItem)lod.SelectedItem).Tag; save(); };
        sp.Children.Add(Field(Loc.T("Lift-off distance"), lod, null));

        // Sensor switches: Keep / On / Off
        FrameworkElement Tri(bool? value, Action<bool?> set)
        {
            var c = Combo(120);
            foreach (var (text, v) in new (string, bool?)[] { ("Keep", null), ("On", true), ("Off", false) }) c.Items.Add(new ComboBoxItem { Content = Loc.T(text), Tag = v });
            c.SelectedIndex = value == null ? 0 : value.Value ? 1 : 2;
            c.SelectionChanged += (_, _) => { set((bool?)((ComboBoxItem)c.SelectedItem).Tag); save(); };
            return c;
        }
        var switches = new WrapPanel();
        foreach (var (label, value, set) in new (string, bool?, Action<bool?>)[]
        {
            ("Motion sync", p.MotionSync, v => p.MotionSync = v),
            ("Angle snapping", p.AngleSnapping, v => p.AngleSnapping = v),
            ("Ripple control", p.RippleControl, v => p.RippleControl = v),
        })
        {
            var cell = new StackPanel { Margin = new Thickness(0, 0, 14, 6) };
            cell.Children.Add(new TextBlock { Text = Loc.T(label), FontSize = 11.5, Foreground = Res("TextDimBrush"), Margin = new Thickness(0, 0, 0, 4) });
            cell.Children.Add(Tri(value, set));
            switches.Children.Add(cell);
        }
        sp.Children.Add(Field(Loc.T("Sensor"), switches, null));

        var deb = new TextBox { Style = (Style)FindResource("SearchBox"), Width = 70, Text = p.DebounceMs?.ToString(CultureInfo.CurrentCulture) ?? "", HorizontalAlignment = HorizontalAlignment.Left };
        deb.LostKeyboardFocus += (_, _) => { p.DebounceMs = TryNum(deb.Text, out var v) && v is >= 0 and <= 50 ? (int)v : null; deb.Text = p.DebounceMs?.ToString(CultureInfo.CurrentCulture) ?? ""; save(); };
        sp.Children.Add(Field(Loc.T("Click debounce"), deb, Loc.T("In ms. Empty keeps what the mouse has.")));

        var buttons = string.Join(", ", ButtonRemap.Buttons.Where(b => !string.IsNullOrEmpty(p.Remaps.GetValueOrDefault(b))).Select(b => Loc.T(ButtonName(b)) + " → " + ActionText(p.Remaps[b])));
        sp.Children.Add(Field(Loc.T("Buttons"), new TextBlock { Text = buttons.Length > 0 ? buttons : Loc.T("Normal"), FontSize = 12.5, Foreground = Res("TextBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) },
            p.Id == s.ActiveProfile ? Loc.T("Change them on the Buttons tab.") : Loc.T("Switch to this profile to change its buttons.")));

        if (live)
        {
            var fromMouse = new Button { Content = Loc.T("Copy from the mouse"), Style = (Style)FindResource("GhostButton"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
            fromMouse.Click += (_, _) => { Capture(p); save(); Redraw(); };
            sp.Children.Add(fromMouse);
        }
        return sp;
    }

    // ───────── Vanta's button jobs (any mouse) ─────────

    static string ButtonName(string button) => button switch
    {
        "middle" => "Middle button", "back" => "Back (mouse 4)", "forward" => "Forward (mouse 5)",
        "tilt-left" => "Wheel tilt left", "tilt-right" => "Wheel tilt right", _ => button,
    };

    static readonly (string Group, string Code, string Label)[] RemapChoices =
    {
        ("", "", "Normal"), ("", "off", "Disabled"),
        ("Mouse", "button:0", "Left click"), ("Mouse", "button:1", "Right click"), ("Mouse", "button:2", "Middle click"),
        ("Mouse", "button:3", "Back (mouse 4)"), ("Mouse", "button:4", "Forward (mouse 5)"), ("Mouse", "double", "Double click"),
        ("Mouse", "wheel:up", "Scroll up"), ("Mouse", "wheel:down", "Scroll down"),
        ("Shortcuts", "keys:17+67", "Copy"), ("Shortcuts", "keys:17+86", "Paste"), ("Shortcuts", "keys:17+88", "Cut"),
        ("Shortcuts", "keys:17+90", "Undo"), ("Shortcuts", "keys:17+89", "Redo"), ("Shortcuts", "keys:18+9", "Switch app (Alt+Tab)"),
        ("Shortcuts", "keys:91+9", "Task view"), ("Shortcuts", "keys:91+68", "Show desktop"), ("Shortcuts", "keys:91+16+83", "Screenshot (snip)"),
        ("Shortcuts", "keys:17+87", "Close tab"), ("Shortcuts", "keys:17+16+84", "Reopen closed tab"), ("Shortcuts", "keys:18+37", "Browser back"), ("Shortcuts", "keys:18+39", "Browser forward"),
        ("Media", "media:179", "Play / pause"), ("Media", "media:176", "Next track"), ("Media", "media:177", "Previous track"),
        ("Media", "media:175", "Volume up"), ("Media", "media:174", "Volume down"), ("Media", "media:173", "Mute"),
        ("Vanta", "vanta:profile-next", "Next profile"), ("Vanta", "vanta:profile-prev", "Previous profile"),
    };

    static string ActionText(string code)
    {
        if (string.IsNullOrEmpty(code)) return Loc.T("Normal");
        var known = RemapChoices.FirstOrDefault(c => c.Code == code);
        if (known.Label != null) return Loc.T(known.Label);
        return ButtonRemap.ShortcutText(code) ?? code;
    }

    /// <summary>The middle and side buttons and wheel tilt, each with a job; Vanta does it while it runs.</summary>
    FrameworkElement RemapPanel()
    {
        var s = Profiles;
        var p = s.Active;
        var sp = new StackPanel();
        sp.Children.Add(Note(Loc.T("Give the middle button, side buttons and wheel tilt another job: a click, a key, a shortcut, media keys or a profile switch. Works with any mouse while Vanta runs. Saved in this profile, so each profile can have its own.")));
        foreach (var button in ButtonRemap.Buttons)
        {
            var current = p.Remaps.GetValueOrDefault(button) ?? "";
            if (_listening == "vanta:" + button)
            {
                sp.Children.Add(Field(Loc.T(ButtonName(button)), Listening(), null));
                continue;
            }
            var pick = new ComboBox { Width = 260, HorizontalAlignment = HorizontalAlignment.Left };
            string group = null;
            foreach (var (g, code, text) in RemapChoices)
            {
                if (g != group && g.Length > 0) pick.Items.Add(new ComboBoxItem { Content = Loc.T(g), IsEnabled = false, FontSize = 11, Foreground = Res("TextFaintBrush") });
                group = g;
                pick.Items.Add(new ComboBoxItem { Content = Loc.T(text), Tag = code });
            }
            if (current.Length > 0 && !RemapChoices.Any(c => c.Code == current) && ButtonRemap.ShortcutText(current) is { } sc)
                pick.Items.Add(new ComboBoxItem { Content = Loc.F("Keys: {0}", sc), Tag = current });
            pick.Items.Add(new ComboBoxItem { Content = Loc.T("Key or shortcut…"), Tag = "pick" });
            pick.SelectedItem = pick.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag as string == current) ?? pick.Items[0];
            pick.SelectionChanged += (_, _) =>
            {
                if (pick.SelectedItem is not ComboBoxItem { Tag: string code } || code == current) return;
                if (code == "pick") { Listen("vanta:" + button, vks => { if (ButtonRemap.Shortcut(vks) is { } a) SaveRemap(button, a); }); return; }
                SaveRemap(button, code);
            };
            sp.Children.Add(Field(Loc.T(ButtonName(button)), pick, null));
        }
        if (p.Remaps.Values.Any(v => !string.IsNullOrEmpty(v)))
            sp.Children.Add(new TextBlock
            {
                Text = ButtonRemap.Running ? "●  " + Loc.T("Button jobs are on") : Loc.T("Button jobs couldn't start: see the log."), FontSize = 11.5,
                Foreground = ButtonRemap.Running ? Green : Res("BadBrush"), Margin = new Thickness(0, 6, 0, 0),
            });
        sp.Children.Add(new TextBlock
        {
            Text = Loc.T("Some games with kernel anti-cheat (VALORANT, FACEIT) can ignore keys Vanta sends. Binds stored on the mouse (above, when your mouse supports them) always work."),
            FontSize = 11, Foreground = Res("TextFaintBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0),
        });
        return sp;
    }

    void SaveRemap(string button, string code)
    {
        var p = Profiles.Active;
        if (string.IsNullOrEmpty(code)) p.Remaps.Remove(button); else p.Remaps[button] = code;
        Core.TweakEngine.Save();
        ButtonRemap.Apply(p.Remaps);
        Redraw();
    }

    TextBlock Listening() => new() { Text = Loc.T("Press a key or a shortcut… (Esc to cancel)"), FontSize = 13, Foreground = Green, Margin = new Thickness(0, 6, 0, 0) };

    /// <summary>
    /// Waits for a key or shortcut on the keyboard: modifiers are collected, the first other key ends it (a modifier
    /// alone ends it when let go). Esc on its own cancels.
    /// </summary>
    void Listen(string what, Action<List<int>> done)
    {
        _listening = what;
        Redraw();
        var window = Window.GetWindow(this);
        if (window == null) { _listening = null; Redraw(); return; }
        var held = new List<int>();
        KeyEventHandler down = null, up = null;
        void Finish(List<int> keys)
        {
            window.PreviewKeyDown -= down;
            window.PreviewKeyUp -= up;
            _listening = null;
            if (keys != null && keys.Count > 0) done(keys); else Redraw();
        }
        static bool IsModifier(int vk) => HidKeys.ModifierBit(vk) != 0 || vk is 0x10 or 0x11 or 0x12;
        down = (_, e) =>
        {
            e.Handled = true;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            int vk = KeyInterop.VirtualKeyFromKey(key);
            if (key == Key.Escape && held.Count == 0) { Finish(null); return; }
            if (vk is <= 0 or >= 256) return;
            // Left/right modifier keys are saved as the plain ones, which every program reads.
            vk = vk switch { 0xA0 or 0xA1 => 0x10, 0xA2 or 0xA3 => 0x11, 0xA4 or 0xA5 => 0x12, _ => vk };
            if (!held.Contains(vk)) held.Add(vk);
            if (!IsModifier(vk)) Finish(held);
        };
        up = (_, e) => { e.Handled = true; if (held.Count > 0) Finish(held); };
        window.PreviewKeyDown += down;
        window.PreviewKeyUp += up;
    }

    // ───────── binds stored on a Logitech mouse (onboard profiles) ─────────

    bool HasOnboardButtons => _methods.Contains("readOnboardProfiles") && _methods.Contains("writeActiveProfile");

    List<JsonElement> _onboard;   // the mouse's onboard profiles, read for _onboardFor
    int _onboardFor;
    string _onboardError;
    int _onboardSector = -1;      // the onboard profile being edited
    bool _gShift;

    async void LoadOnboard()
    {
        int client = _clientId, gen = _gen;
        _onboardFor = client;
        _onboard = null; _onboardError = null;
        try
        {
            var json = await MouseHost.Instance!.Run("call", client, "readOnboardProfiles", "[]").WaitAsync(TimeSpan.FromSeconds(20));
            if (gen != _gen || client != _clientId) return;
            _onboard = JsonSerializer.Deserialize<List<JsonElement>>(json) ?? new();
        }
        catch (Exception ex) { if (gen != _gen) return; _onboardError = ex.Message; _onboard = new(); }
        if (_tab == "buttons" && _current != null) ShowDevice(null);
    }

    static readonly string[] LogitechActions =
    {
        "Left click", "Right click", "Middle click", "Back", "Forward", "Tilt left", "Tilt right",
        "Next DPI", "Previous DPI", "Cycle DPI", "Default DPI", "DPI Shift",
        "Next profile", "Previous profile", "Cycle profiles", "G-Shift", "Battery indicator", "Disabled",
    };

    static string OnboardButtonName(int i) => i switch
    {
        0 => "Left click", 1 => "Right click", 2 => "Middle button", 3 => "Back (mouse 4)", 4 => "Forward (mouse 5)",
        _ => "G" + (i + 1),
    };

    /// <summary>An onboard assignment as text, with keys and media decoded from its raw record.</summary>
    static string OnboardText(JsonElement a)
    {
        var action = a.TryGetProperty("action", out var ac) ? ac.GetString() : null;
        if (action != "Custom") return action;
        var raw = a.TryGetProperty("raw", out var r) && r.ValueKind == JsonValueKind.Array ? r.EnumerateArray().Select(x => x.GetInt32()).ToList() : new List<int>();
        if (raw.Count == 4 && raw[0] == 0x80 && raw[1] == 0x02)
            return string.Join(" + ", HidKeys.ToVks(raw[3], raw[2]).Select(Keys.Display));
        if (raw.Count == 4 && raw[0] == 0x80 && raw[1] == 0x03)
        {
            int usage = (raw[2] << 8) | raw[3];
            var vk = HidKeys.Consumer.FirstOrDefault(c => c.Value == usage).Key;
            return vk != 0 ? RemapChoices.FirstOrDefault(c => c.Code == "media:" + vk).Label ?? "Media key" : "Media key";
        }
        if (raw.Count == 4 && raw[0] == 0x00) return "Macro";
        return "Set in another app";
    }

    FrameworkElement OnboardButtonsPanel()
    {
        var sp = new StackPanel();
        if (_onboardFor != _clientId) { LoadOnboard(); }
        if (_onboard == null) { sp.Children.Add(Note(Loc.T("Reading the buttons stored on the mouse…"))); return sp; }
        if (_onboardError != null || _onboard.Count == 0)
        {
            sp.Children.Add(Note(_onboardError != null ? Loc.F("Couldn't read the mouse's onboard profiles: {0}", _onboardError) : Loc.T("This mouse has no onboard profiles to edit.")));
            return sp;
        }
        sp.Children.Add(Note(Loc.T("Stored in the mouse's own memory, like G HUB's onboard profiles: they work in every game (anti-cheat included) and on any PC, even without Vanta.")));
        if (Str("deviceMode") == "Host")
        {
            var row = new StackPanel { Margin = new Thickness(0, 4, 0, 8) };
            row.Children.Add(new TextBlock { Text = Loc.T("The mouse is in software mode (G HUB or another app last controlled it), so it isn't using what's stored on it."), FontSize = 12, Foreground = Res("BadBrush"), TextWrapping = TextWrapping.Wrap });
            if (_methods.Contains("setOnboardMode"))
            {
                var use = new Button { Content = Loc.T("Use onboard memory"), Style = (Style)FindResource("GhostButton"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
                use.Click += (_, _) => { _onboardFor = 0; Set("setOnboardMode", "Onboard"); };
                row.Children.Add(use);
            }
            sp.Children.Add(row);
        }

        int Sector(JsonElement e) => e.TryGetProperty("sector", out var v) ? v.GetInt32() : -1;
        bool Flag(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;
        var usable = _onboard.Where(e => Flag(e, "enabled") || Flag(e, "isCurrent")).ToList();
        if (usable.Count == 0) usable = _onboard;
        if (!usable.Any(e => Sector(e) == _onboardSector))
        {
            var cur = usable.FirstOrDefault(e => Flag(e, "isCurrent"));
            _onboardSector = Sector(cur.ValueKind == JsonValueKind.Object ? cur : usable[0]);
        }
        var profile = usable.First(e => Sector(e) == _onboardSector);

        var top = new WrapPanel { Margin = new Thickness(0, 4, 0, 4) };
        if (usable.Count > 1)
        {
            var pick = new ComboBox { Width = 220, Margin = new Thickness(0, 0, 10, 6) };
            int n = 1;
            foreach (var e in usable)
            {
                var label = e.TryGetProperty("name", out var nm) && nm.ValueKind == JsonValueKind.String && nm.GetString()!.Length > 0 ? nm.GetString() : Loc.F("Onboard profile {0}", n);
                if (Flag(e, "isCurrent")) label += "  ·  " + Loc.T("on now");
                pick.Items.Add(new ComboBoxItem { Content = label, Tag = Sector(e) });
                n++;
            }
            pick.SelectedItem = pick.Items.Cast<ComboBoxItem>().First(i => (int)i.Tag == _onboardSector);
            pick.SelectionChanged += (_, _) => { _onboardSector = (int)((ComboBoxItem)pick.SelectedItem).Tag; ShowDevice(null); };
            top.Children.Add(pick);
        }
        bool hasShift = profile.TryGetProperty("gShiftAssignments", out var gs) && gs.ValueKind == JsonValueKind.Array && gs.GetArrayLength() > 0;
        if (hasShift)
        {
            top.Children.Add(Choice(Loc.T("Normal"), !_gShift, true, () => { _gShift = false; ShowDevice(null); }));
            top.Children.Add(Choice(Loc.T("G-Shift layer"), _gShift, true, () => { _gShift = true; ShowDevice(null); }));
        }
        else _gShift = false;
        if (top.Children.Count > 0) sp.Children.Add(top);

        var list = profile.TryGetProperty(_gShift ? "gShiftAssignments" : "buttonAssignments", out var al) && al.ValueKind == JsonValueKind.Array ? al.EnumerateArray().ToList() : new();
        string layer = _gShift ? "g-shift" : "primary";
        foreach (var a in list)
        {
            int button = a.TryGetProperty("button", out var b) ? b.GetInt32() : -1;
            if (button < 0 || (!_gShift && button < 2)) continue;   // left and right click stay as they are, so the mouse can always click
            string label = Loc.T(OnboardButtonName(button));
            if (_listening == $"onboard:{layer}:{button}") { sp.Children.Add(Field(label, Listening(), null)); continue; }
            var now = OnboardText(a) ?? "";
            var pick = new ComboBox { Width = 260, HorizontalAlignment = HorizontalAlignment.Left };
            if (!LogitechActions.Contains(now)) pick.Items.Add(new ComboBoxItem { Content = Loc.T(now), Tag = "" });
            foreach (var act in LogitechActions) pick.Items.Add(new ComboBoxItem { Content = Loc.T(act), Tag = "a:" + act });
            foreach (var (vk, usage) in HidKeys.Consumer)
                if (RemapChoices.FirstOrDefault(c => c.Code == "media:" + vk).Label is { } ml) pick.Items.Add(new ComboBoxItem { Content = Loc.T(ml), Tag = "c:" + usage });
            pick.Items.Add(new ComboBoxItem { Content = Loc.T("Key or shortcut…"), Tag = "pick" });
            pick.SelectedItem = pick.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == "a:" + now) ?? pick.Items[0];
            int btn = button;
            pick.SelectionChanged += (_, _) =>
            {
                if (pick.SelectedItem is not ComboBoxItem { Tag: string tag } || tag.Length == 0) return;
                if (tag == "pick")
                {
                    Listen($"onboard:{layer}:{btn}", vks =>
                    {
                        if (HidKeys.FromVks(vks) is { } k) WriteOnboard(layer, btn, new { kind = "keyboard", key = k.Usage, modifiers = k.Modifiers });
                        else { _hint = Loc.T("The mouse can store one key with Ctrl, Shift, Alt or Win."); ShowDevice(null); }
                    });
                    return;
                }
                if (tag.StartsWith("a:")) WriteOnboard(layer, btn, tag[2..]);
                else if (tag.StartsWith("c:")) WriteOnboard(layer, btn, new { kind = "consumer", usage = int.Parse(tag[2..], CultureInfo.InvariantCulture) });
            };
            sp.Children.Add(Field(label, pick, null));
        }
        if (!_gShift && list.Count > 0)
            sp.Children.Add(new TextBlock { Text = Loc.T("G buttons are numbered as G HUB numbers them. Left and right click can't be changed here, so the mouse can always click."), FontSize = 11, Foreground = Res("TextFaintBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
        return sp;
    }

    void WriteOnboard(string layer, int button, object binding)
    {
        _onboardFor = 0;   // read the profiles again once written
        Set("writeActiveProfile", new { sector = _onboardSector, buttonAssignments = new[] { new { layer, button, binding } } });
    }

    // ───────── the rest of what drivers can change ─────────

    /// <summary>A row of choices for a status field with a setter; nothing when the driver has neither.</summary>
    void ChoiceRow(StackPanel to, string field, IEnumerable<string> choices, string setter, string label, string help)
    {
        if (!_methods.Contains(setter) || Str(field) is not { } now) return;
        var row = new WrapPanel();
        foreach (var c in choices) row.Children.Add(Choice(Loc.T(c), c == now, true, () => Set(setter, c)));
        to.Children.Add(Field(Loc.T(label), row, help == null ? null : Loc.T(help)));
    }

    void BoolRow(StackPanel to, string field, string setter, string label, string help)
    {
        if (!_methods.Contains(setter) || Bool(field) is not { } on) return;
        to.Children.Add(SwitchRow(Loc.T(label), help == null ? null : Loc.T(help), on, v => Set(setter, v)));
    }

    void NumberRow(StackPanel to, string field, string setter, string label, string unit, double min, double max, string help)
    {
        if (!_methods.Contains(setter) || double.IsNaN(Num(field))) return;
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var box = new TextBox { Style = (Style)FindResource("SearchBox"), Width = 70, Text = Num(field).ToString("0", CultureInfo.CurrentCulture) };
        box.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || !TryNum(box.Text, out var v)) return;
            if (v < min || v > max) { _hint = Loc.F("Pick a value between {0} and {1}.", min, max); ShowDevice(null); return; }
            Set(setter, (int)Math.Round(v));
        };
        row.Children.Add(box);
        row.Children.Add(new TextBlock { Text = Loc.F("{0} ({1}–{2}), Enter to set", unit, min, max), FontSize = 12, Foreground = Res("TextDimBrush"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) });
        to.Children.Add(Field(Loc.T(label), row, help == null ? null : Loc.T(help)));
    }

    List<string> StrList(string name) => Has(name) && _status.GetProperty(name).ValueKind == JsonValueKind.Array
        ? _status.GetProperty(name).EnumerateArray().Select(x => x.ToString()).ToList() : new();

    void ExtraPerformance(StackPanel sp)
    {
        if (StrList("powerModes") is { Count: > 0 } modes) ChoiceRow(sp, "powerMode", modes, "setPowerMode", "Power mode", "Faster modes react quicker and use more battery.");
        ChoiceRow(sp, "sensorMode", new[] { "Eco", "High", "Ultra" }, "setSensorMode", "Sensor mode", "Higher modes track more often, for more battery.");
        ChoiceRow(sp, "gamingSurfaceMode", new[] { "Auto", "On", "Off" }, "setGamingSurfaceMode", "Surface tuning", "Tunes the sensor to your mouse pad.");
        ChoiceRow(sp, "lightforceSwitchMode", new[] { "Hybrid", "Optical" }, "setLightforceSwitchMode", "Click switches", "Optical clicks faster; hybrid feels like a classic click and saves battery.");
        var extra = new StackPanel();
        BoolRow(extra, "performanceMode", "setPerformanceMode", "Performance mode", "Keeps the sensor at full speed instead of saving power.");
        BoolRow(extra, "hyperMode", "setHyperMode", "Hyper mode", "The driver's fastest response mode.");
        BoolRow(extra, "turboMode", "setTurboMode", "Turbo mode", null);
        BoolRow(extra, "longRangeMode", "setLongRangeMode", "Long-range wireless", "A stronger signal for a receiver that's far away, for more battery.");
        BoolRow(extra, "motionJitterFilter", "setMotionJitterFilter", "Jitter filter", null);
        BoolRow(extra, "slamclickFilter", "setSlamclickFilter", "Slam-click filter", "Ignores clicks caused by slamming the mouse down.");
        if (extra.Children.Count > 0) sp.Children.Add(Field(Loc.T("Modes"), extra, null));
        NumberRow(sp, "angleTuning", "setAngleTuning", "Angle tuning", "°", -30, 30, "Rotates the sensor to match how you hold the mouse.");

        var wheel = new StackPanel();
        ChoiceRow(wheel, "wheelMode", new[] { "Ratchet", "Freespin" }, "setWheelMode", "Wheel", null);
        NumberRow(wheel, "smartShiftThreshold", "setSmartShiftThreshold", "SmartShift", "", 1, 50, "How hard a flick switches the wheel to free spin.");
        ChoiceRow(wheel, "scrollDirection", new[] { "Forward", "Reverse" }, "setScrollDirection", "Scroll direction", null);
        BoolRow(wheel, "hiResScroll", "setHiResScroll", "Smooth scrolling", "High-resolution wheel steps in apps that support them.");
        BoolRow(wheel, "invertScroll", "setInvertScroll", "Reverse scrolling", null);
        BoolRow(wheel, "wheelAcceleration", "setWheelAcceleration", "Wheel acceleration", null);
        BoolRow(wheel, "thumbWheelInverted", "setThumbWheelInverted", "Reverse thumb wheel", null);
        if (wheel.Children.Count > 0) sp.Children.Add(Field(Loc.T("Scrolling"), wheel, null));
    }

    void ExtraAdvanced(StackPanel sp)
    {
        // The mouse's own onboard profile slots (not Vanta's profiles).
        if (_methods.Contains("setProfile") && Num("profileCount") is var count && count > 1 && !double.IsNaN(Num("activeProfile")))
        {
            int active = (int)Num("activeProfile");
            bool zero = active == 0;
            var names = StrList("profileNames");
            var row = new WrapPanel();
            for (int i = 0; i < (int)count; i++)
            {
                int value = zero ? i : i + 1;
                var text = i < names.Count && names[i].Length > 0 ? names[i] : Loc.F("Slot {0}", i + 1);
                row.Children.Add(Choice(text, value == active, true, () => Set("setProfile", value)));
            }
            sp.Children.Add(Field(Loc.T("Onboard slot"), row, Loc.T("The profile slot stored on the mouse itself. Vanta's own profiles are on the Profiles tab.")));
        }
        BoolRow(sp, "hapticEnabled", "setHapticEnabled", "Haptic feedback", null);
        NumberRow(sp, "hapticIntensity", "setHapticIntensity", "Haptic strength", "%", 0, 100, null);
        BoolRow(sp, "dongleLedEnabled", "setDongleLed", "Receiver light", null);
        if (_methods.Contains("setFriendlyName") && Str("friendlyName") is { } fn)
        {
            var box = new TextBox { Style = (Style)FindResource("SearchBox"), Width = 220, Text = fn, HorizontalAlignment = HorizontalAlignment.Left };
            int max = double.IsNaN(Num("friendlyNameMaxLength")) ? 32 : (int)Num("friendlyNameMaxLength");
            box.MaxLength = max;
            box.KeyDown += (_, e) => { if (e.Key == Key.Enter && box.Text.Trim().Length > 0) Set("setFriendlyName", box.Text.Trim()); };
            sp.Children.Add(Field(Loc.T("Name on the mouse"), box, Loc.T("Shown by Windows Bluetooth and other apps. Enter to save.")));
        }
    }
}
