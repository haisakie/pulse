using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Pulse.Core;
using Pulse.Core.Audio;
using Pulse.Ui;

namespace Pulse.Pages;

/// <summary>
/// Sound boost: make any app louder than Windows' 100% (music, a quiet video, a call). The virtual cable is found
/// automatically (VB-Cable, or Voicemeeter's spare inputs); you only pick the app and how loud.
/// </summary>
public sealed class SoundBoostPage : UserControl, IPage
{
    static SoundBoostSettings S => TweakEngine.State.SoundBoost ??= new SoundBoostSettings();

    readonly StackPanel _root = new() { Margin = new Thickness(0, 0, 0, 48), MaxWidth = 980, HorizontalAlignment = HorizontalAlignment.Left };
    readonly TextBlock _statusTitle = new() { FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    readonly TextBlock _statusText = new() { FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
    readonly Border _statusDot = new() { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 7, 14, 0) };
    readonly StackPanel _apps = new();
    readonly StackPanel _advanced = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 20, 0, 0) };
    readonly ComboBox _cable = new() { MinWidth = 380, MinHeight = 38, Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
    readonly ComboBox _output = new() { MinWidth = 380, MinHeight = 38, Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
    readonly Button _change;
    readonly TextBlock _note = new() { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 0) };
    readonly System.Windows.Threading.DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(2) };
    bool _filling;
    List<(string Id, string Name)> _devices = new();

    public SoundBoostPage()
    {
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _root };
        _root.Children.Add(new TextBlock { Text = Loc.T("Sound boost"), Style = Res<Style>("H1") });
        _root.Children.Add(Para("Make any app louder than Windows allows (its mixer stops at 100%). Made for music and videos: there's a slight delay, so not for game sound.", 14)
            .Also(t => t.Margin = new Thickness(0, 8, 0, 0)));

        // Status: what Vanta found, and whether it's boosting.
        var statusRow = new DockPanel();
        _change = new Button { Content = Loc.T("Change"), Style = Res<Style>("GhostButton"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(16, 0, 0, 0) };
        _change.Click += (_, _) => { _advanced.Visibility = _advanced.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible; };
        DockPanel.SetDock(_change, Dock.Right);
        statusRow.Children.Add(_change);
        statusRow.Children.Add(_statusDot);
        statusRow.Children.Add(new StackPanel { Children = { _statusTitle, _statusText } });
        var status = new StackPanel { Children = { statusRow, _advanced } };

        _advanced.Children.Add(Label("Virtual cable"));
        _advanced.Children.Add(Para("Vanta picks this for you. Choose one yourself only if you want a different cable."));
        _advanced.Children.Add(_cable);
        _advanced.Children.Add(Label("Boosted sound plays on").Also(t => t.Margin = new Thickness(0, 20, 0, 0)));
        _advanced.Children.Add(_output);
        _advanced.Children.Add(_note);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 16, 0, 0) };
        var auto = new Button { Content = Loc.T("Pick automatically"), Style = Res<Style>("GhostButton"), Margin = new Thickness(0, 0, 10, 0) };
        auto.Click += (_, _) => { S.AutoCable = true; Apply(); };
        var get = new Button { Content = Loc.T("Get VB-Cable (free)"), Style = Res<Style>("GhostButton") };
        get.Click += (_, _) => { try { Process.Start(new ProcessStartInfo("https://vb-audio.com/Cable/") { UseShellExecute = true }); } catch { } };
        buttons.Children.Add(auto);
        buttons.Children.Add(get);
        _advanced.Children.Add(buttons);
        _root.Children.Add(Card(status));

        // The apps.
        var appsCard = new StackPanel();
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        var refresh = new Button { Content = Loc.T("Refresh"), Style = Res<Style>("GhostButton"), VerticalAlignment = VerticalAlignment.Top };
        refresh.Click += (_, _) => LoadApps();
        DockPanel.SetDock(refresh, Dock.Right);
        head.Children.Add(refresh);
        head.Children.Add(new StackPanel
        {
            Children =
            {
                Label("Apps with sound"),
                Para("Drag past 100% to make an app louder. Vanta has to be running for a boosted app to be heard; closing Vanta puts every app back to normal."),
            },
        });
        appsCard.Children.Add(head);
        appsCard.Children.Add(_apps);
        _root.Children.Add(Card(appsCard));

        _cable.SelectionChanged += (_, _) =>
        {
            if (_filling || (_cable.SelectedItem as ComboBoxItem)?.Tag is not string id) return;
            S.CableId = id; S.CableName = _devices.FirstOrDefault(d => d.Id == id).Name; S.AutoCable = false;
            Apply();
        };
        _output.SelectionChanged += (_, _) => { if (_filling) return; S.OutputId = (_output.SelectedItem as ComboBoxItem)?.Tag as string; Apply(); };
        _tick.Tick += (_, _) => ShowStatus();
        Unloaded += (_, _) => _tick.Stop();
    }

    public void OnShown(object parameter)
    {
        FillDevices();
        LoadApps();
        SoundBoostService.Refresh();
        ShowStatus();
        _tick.Start();
    }

    void FillDevices()
    {
        _devices = CoreAudio.PlaybackDevices();
        var def = CoreAudio.DefaultPlayback();
        if (S.AutoCable && SoundBoost.Suggest(_devices, def) is { } best && best.Id != S.CableId) { S.CableId = best.Id; S.CableName = best.Name; TweakEngine.Save(); }
        _filling = true;
        try
        {
            _cable.Items.Clear();
            _output.Items.Clear();
            // Cables that can be used first, then the rest.
            foreach (var d in _devices.OrderBy(d => SoundBoost.Kind(d.Name) is SoundBoost.CableKind.VbCable or SoundBoost.CableKind.VoicemeeterAux or SoundBoost.CableKind.VoicemeeterVaio3 ? 0 : 1))
                _cable.Items.Add(new ComboBoxItem { Content = d.Name + (d.Id == def ? "   · Windows default" : ""), Tag = d.Id });
            _cable.SelectedItem = _cable.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (i.Tag as string) == S.CableId);
            _output.Items.Add(new ComboBoxItem { Content = Loc.T("Windows default"), Tag = null });
            foreach (var d in _devices) _output.Items.Add(new ComboBoxItem { Content = d.Name, Tag = d.Id });
            _output.SelectedItem = _output.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (i.Tag as string) == S.OutputId) ?? _output.Items[0];
        }
        finally { _filling = false; }
        _note.Text = SoundBoost.Kind(S.CableName) switch
        {
            SoundBoost.CableKind.VoicemeeterAux or SoundBoost.CableKind.VoicemeeterVaio3 => Loc.T("Voicemeeter: on that input's strip, turn off the A1/A2 buttons, or you'll hear the app twice (the normal copy and the boosted one)."),
            SoundBoost.CableKind.VbCable => Loc.T("VB-Cable: if something listens to CABLE Output (a Voicemeeter strip sent to A1, or Discord's microphone), it hears the boosted app too. Turn that off, or pick Voicemeeter's AUX input instead."),
            _ => "",
        };
        _note.Foreground = Res<Brush>("TextFaintBrush");
    }

    void LoadApps()
    {
        var found = CoreAudio.AppsWithSound();
        // One row per program (a browser plays from several processes); boosted apps stay listed even when quiet.
        var rows = new List<(string Program, string Name, string Where, bool Playing)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in found)
            if (seen.Add(a.Program)) rows.Add((a.Program, a.Name, a.DeviceName, a.Playing));
        foreach (var k in S.Apps.Keys)
            if (seen.Add(k)) rows.Add((k, k, null, false));
        _apps.Children.Clear();
        if (rows.Count == 0)
        {
            _apps.Children.Add(Para("Nothing has sound open right now. Start your music or a video, then press Refresh.", 13.5).Also(t => t.Margin = new Thickness(0, 18, 0, 6)));
            return;
        }
        bool first = true;
        foreach (var r in rows)
        {
            if (!first) _apps.Children.Add(new Border { Height = 1, Background = Res<Brush>("EdgeBrush"), Opacity = 0.6 });
            first = false;
            _apps.Children.Add(Row(r.Program, r.Name, r.Where, r.Playing));
        }
    }

    FrameworkElement Row(string program, string name, string where, bool playing)
    {
        double now = S.Apps.TryGetValue(program, out var g) ? g : 1;
        var grid = new Grid { Margin = new Thickness(0, 14, 0, 14), MinHeight = 44 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(260) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(84) });

        var who = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        who.Children.Add(new TextBlock { Text = name, FontSize = 15, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        var sub = now > 1.001 ? Loc.T("Boosted") : playing ? Loc.T("Playing") : Loc.T("Quiet");
        if (!string.IsNullOrEmpty(where) && now <= 1.001) sub += " · " + where;
        who.Children.Add(new TextBlock { Text = sub, FontSize = 12, Foreground = Res<Brush>(now > 1.001 ? "GoodBrush" : "TextFaintBrush"), Margin = new Thickness(0, 3, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });

        var slider = new Slider
        {
            Minimum = 100, Maximum = SoundBoost.MaxGain * 100, Value = Math.Round(now * 100), TickFrequency = 10, IsSnapToTickEnabled = true,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 20, 0),
        };
        var valueText = new TextBlock { FontSize = 14, FontWeight = FontWeights.SemiBold, MinWidth = 44, TextAlignment = TextAlignment.Center };
        var value = new Border
        {
            CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 5, 10, 6), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
            Background = Res<Brush>("IconTileFill"), Child = valueText,
        };
        void Show() => valueText.Text = $"{slider.Value:0}%";
        Show();
        slider.ValueChanged += (_, _) =>
        {
            Show();
            if (slider.Value <= 100.5) S.Apps.Remove(program); else S.Apps[program] = slider.Value / 100;
            Apply(refill: false);
        };
        Grid.SetColumn(slider, 1); Grid.SetColumn(value, 2);
        grid.Children.Add(who); grid.Children.Add(slider); grid.Children.Add(value);
        return grid;
    }

    DateTime _appliedAt;

    void Apply(bool refill = true)
    {
        TweakEngine.Save();
        // Slider drags change this many times a second: apply at most a few times a second.
        if ((DateTime.UtcNow - _appliedAt).TotalMilliseconds > 200) { _appliedAt = DateTime.UtcNow; SoundBoostService.Refresh(); }
        else _ = Task.Delay(250).ContinueWith(_ => SoundBoostService.Refresh());
        Dispatcher.BeginInvoke(() => { if (refill) FillDevices(); ShowStatus(); }, System.Windows.Threading.DispatcherPriority.Background);
    }

    void ShowStatus()
    {
        var def = CoreAudio.DefaultPlayback();
        var cable = SoundBoostService.Cable ?? S.CableName;
        var problem = SoundBoostService.Status ?? SoundBoost.Problem(S.CableId, cable, S.OutputId, def);
        bool any = S.Apps.Count > 0;
        string auto = S.AutoCable ? Loc.T(" (found automatically)") : "";
        string title, text, color;
        if (problem != null) { title = Loc.T("Not ready"); text = problem; color = "WarnBrush"; }
        else if (any && SoundBoostService.Running) { title = Loc.F("Boosting {0}", string.Join(", ", S.Apps.Select(a => $"{a.Key} {a.Value * 100:0}%"))); text = Loc.F("Through {0}{1}.", Short(cable), auto); color = "GoodBrush"; }
        else if (any) { title = Loc.T("Starting…"); text = Loc.F("Through {0}.", Short(cable)); color = "TextDimBrush"; }
        else { title = Loc.T("Ready"); text = Loc.F("Using {0}{1}. Drag an app past 100% below.", Short(cable), auto); color = "GoodBrush"; }
        _statusTitle.Text = title;
        _statusText.Text = text;
        _statusText.Foreground = Res<Brush>("TextDimBrush");
        _statusDot.Background = Res<Brush>(color);
    }

    static string Short(string device) => string.IsNullOrEmpty(device) ? Loc.T("no cable") : device;

    static T Res<T>(string key) where T : class => Application.Current.TryFindResource(key) as T;
    static TextBlock Para(string text, double size = 13) => new() { Text = Loc.T(text), TextWrapping = TextWrapping.Wrap, Foreground = Res<Brush>("TextDimBrush"), FontSize = size, Margin = new Thickness(0, 6, 0, 0), MaxWidth = 780, HorizontalAlignment = HorizontalAlignment.Left, LineHeight = size * 1.45 };
    static TextBlock Label(string text) => new() { Text = Loc.T(text), FontSize = 16, FontWeight = FontWeights.SemiBold };
    static Border Card(UIElement child) => new() { Style = Res<Style>("Card"), Child = child, Margin = new Thickness(0, 24, 0, 0) };
}
