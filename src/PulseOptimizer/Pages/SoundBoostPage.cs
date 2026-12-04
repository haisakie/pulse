using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Pulse.Core;
using Pulse.Core.Audio;
using Pulse.Core.Clips;
using Pulse.Ui;

namespace Pulse.Pages;

/// <summary>
/// Sound boost: make any app louder than Windows' 100% (music, a quiet video, a call). Works with VB-Cable and with
/// Voicemeeter's virtual inputs: the app is sent to the cable, and Vanta plays it louder on your output.
/// </summary>
public sealed class SoundBoostPage : UserControl, IPage
{
    static SoundBoostSettings S => TweakEngine.State.SoundBoost ??= new SoundBoostSettings();
    readonly StackPanel _root = new() { Margin = new Thickness(0, 0, 0, 40) };
    readonly ComboBox _cable = new() { MinWidth = 320, Margin = new Thickness(0, 6, 0, 0) };
    readonly ComboBox _output = new() { MinWidth = 320, Margin = new Thickness(0, 6, 0, 0) };
    readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0), FontSize = 13 };
    readonly StackPanel _apps = new();
    readonly System.Windows.Threading.DispatcherTimer _statusTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    bool _filling;
    string _deviceError;

    public SoundBoostPage()
    {
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _root };
        _root.Children.Add(new TextBlock { Text = Loc.T("Sound boost"), Style = Res<Style>("H1") });
        _root.Children.Add(Para("Make any app louder than Windows lets you (its mixer stops at 100%). Great for music and quiet videos. There's a slight delay, so it's not meant for game sound."));

        // The cable and the output.
        var setup = new StackPanel();
        setup.Children.Add(Label("Virtual cable"));
        setup.Children.Add(Para("The boosted apps play into this, and Vanta plays it louder for you. Use VB-Cable's \"CABLE Input\", or one of Voicemeeter's spare inputs."));
        setup.Children.Add(_cable);
        setup.Children.Add(Label("Plays on").Also(t => t.Margin = new Thickness(0, 16, 0, 0)));
        setup.Children.Add(_output);
        setup.Children.Add(_status);
        setup.Children.Add(Para("With Voicemeeter: if you pick one of its inputs (like VoiceMeeter AUX Input), turn off that strip's A1/A2 buttons in Voicemeeter so you don't hear the app twice. CABLE Input needs no changes, unless something listens to CABLE Output (like Discord's microphone).")
            .Also(t => { t.Margin = new Thickness(0, 12, 0, 0); t.Foreground = Res<Brush>("TextFaintBrush"); }));
        var get = new Button { Content = Loc.T("Get VB-Cable (free)"), Style = Res<Style>("GhostButton"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) };
        get.Click += (_, _) => { try { Process.Start(new ProcessStartInfo("https://vb-audio.com/Cable/") { UseShellExecute = true }); } catch { } };
        setup.Children.Add(get);
        _root.Children.Add(Card(setup));

        // The apps.
        var apps = new StackPanel();
        var head = new DockPanel();
        var refresh = new Button { Content = Loc.T("Refresh"), Style = Res<Style>("GhostButton") };
        DockPanel.SetDock(refresh, Dock.Right);
        refresh.Click += (_, _) => LoadApps();
        head.Children.Add(refresh);
        head.Children.Add(Label("Apps playing sound"));
        apps.Children.Add(head);
        apps.Children.Add(Para("Drag past 100% to boost. Vanta needs to be running for a boosted app to be heard; closing Vanta puts every app back to normal."));
        apps.Children.Add(_apps);
        _root.Children.Add(Card(apps));

        _cable.SelectionChanged += (_, _) => { if (_filling) return; var d = (_cable.SelectedItem as ComboBoxItem)?.Tag as string; S.CableId = d; S.CableName = (_cable.SelectedItem as ComboBoxItem)?.Content as string; Save(); };
        _output.SelectionChanged += (_, _) => { if (_filling) return; S.OutputId = (_output.SelectedItem as ComboBoxItem)?.Tag as string; Save(); };
        _statusTimer.Tick += (_, _) => ShowStatus();
        Unloaded += (_, _) => _statusTimer.Stop();
    }

    public async void OnShown(object parameter)
    {
        // Read on the window thread, like the microphone list on the Clips page (it takes a moment at most).
        await Task.Yield();
        var devices = CoreAudio.PlaybackDevices();
        var def = CoreAudio.DefaultPlayback();
        _deviceError = devices.Count == 0 ? Pulse.Core.Clips.AudioCapture.DeviceError ?? Loc.T("Windows didn't list any playback devices.") : null;
        _filling = true;
        try
        {
            _cable.Items.Clear();
            _output.Items.Clear();
            var virt = devices.Where(d => SoundBoost.IsVirtual(d.Name)).ToList();
            if (virt.Count == 0) _cable.Items.Add(new ComboBoxItem { Content = Loc.T(devices.Count == 0 ? "Couldn't read your sound devices (see below)" : "No virtual cable found: pick a device below, or get VB-Cable"), IsEnabled = false });
            foreach (var d in virt.Concat(devices.Except(virt)))
                _cable.Items.Add(new ComboBoxItem { Content = d.Name + (d.Id == def ? "  (Windows default)" : ""), Tag = d.Id });
            // First time: the best cable (never the device Windows plays everything on).
            if (string.IsNullOrEmpty(S.CableId) && SoundBoost.Suggest(devices, def) is { } best) { S.CableId = best.Id; S.CableName = best.Name; TweakEngine.Save(); }
            _cable.SelectedItem = _cable.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (i.Tag as string) == S.CableId);

            _output.Items.Add(new ComboBoxItem { Content = Loc.T("Windows default"), Tag = null });
            foreach (var d in devices) _output.Items.Add(new ComboBoxItem { Content = d.Name, Tag = d.Id });
            _output.SelectedItem = _output.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (i.Tag as string) == S.OutputId) ?? _output.Items[0];
        }
        finally { _filling = false; }
        LoadApps();
        ShowStatus();
        _statusTimer.Start();
    }

    async void LoadApps()
    {
        var found = await Task.Run(() =>
        {
            var list = new List<(string Key, string Name)>();
            foreach (var (pid, name) in AppAudio.MixerApps())
            {
                try { using var p = Process.GetProcessById(pid); if (p.ProcessName.Equals("Pulse", StringComparison.OrdinalIgnoreCase)) continue; list.Add((p.ProcessName, name)); } catch { }
            }
            return list;
        });
        // Apps already boosted stay listed even while they're quiet or closed (they play into the cable, not the mixer).
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rows = new List<(string Key, string Name)>();
        foreach (var a in found.Concat(S.Apps.Keys.Select(k => (Key: k, Name: k))))
            if (keys.Add(a.Key)) rows.Add(a);
        _apps.Children.Clear();
        if (rows.Count == 0) _apps.Children.Add(Para("Nothing is playing sound right now. Start your music, then press Refresh."));
        foreach (var (key, name) in rows.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)) _apps.Children.Add(Row(key, name));
    }

    FrameworkElement Row(string key, string name)
    {
        double now = S.Apps.TryGetValue(key, out var g) ? g : 1;
        var grid = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
        var label = new TextBlock { Text = name, FontSize = 14, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var slider = new Slider { Minimum = 100, Maximum = SoundBoost.MaxGain * 100, Value = Math.Round(now * 100), TickFrequency = 10, IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 12, 0) };
        var value = new TextBlock { FontSize = 14, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        void Show() => value.Text = $"{slider.Value:0}%";
        Show();
        slider.ValueChanged += (_, _) =>
        {
            Show();
            if (slider.Value <= 100.5) S.Apps.Remove(key); else S.Apps[key] = slider.Value / 100;
            Save();
        };
        Grid.SetColumn(slider, 1); Grid.SetColumn(value, 2);
        grid.Children.Add(label); grid.Children.Add(slider); grid.Children.Add(value);
        return grid;
    }

    DateTime _savedAt;

    void Save()
    {
        // Slider drags change this many times a second: save and apply at most a few times a second.
        TweakEngine.Save();
        if ((DateTime.UtcNow - _savedAt).TotalMilliseconds < 250) { _ = Task.Delay(300).ContinueWith(_ => SoundBoostService.Refresh()); return; }
        _savedAt = DateTime.UtcNow;
        SoundBoostService.Refresh();
        Dispatcher.BeginInvoke(ShowStatus, System.Windows.Threading.DispatcherPriority.Background);
    }

    void ShowStatus()
    {
        var problem = _deviceError ?? SoundBoostService.Status;
        bool any = S.Apps.Count > 0;
        _status.Text = problem != null ? problem
            : !any ? Loc.T("Nothing boosted yet.")
            : SoundBoostService.Running ? Loc.F("Boosting {0}.", string.Join(", ", S.Apps.Keys)) : Loc.T("Starting…");
        _status.Foreground = Res<Brush>(problem != null ? "WarnBrush" : any && SoundBoostService.Running ? "GoodBrush" : "TextDimBrush");
    }

    static T Res<T>(string key) where T : class => Application.Current.TryFindResource(key) as T;
    static TextBlock Para(string text) => new() { Text = Loc.T(text), TextWrapping = TextWrapping.Wrap, Foreground = Res<Brush>("TextDimBrush"), FontSize = 13, Margin = new Thickness(0, 6, 0, 0), MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left };
    static TextBlock Label(string text) => new() { Text = Loc.T(text), FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    static Border Card(UIElement child) => new() { Style = Res<Style>("Card"), Child = child, Margin = new Thickness(0, 18, 0, 0) };
}
