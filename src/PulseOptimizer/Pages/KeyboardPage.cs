using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Pulse.Core;
using Pulse.Core.Input;
using Pulse.Ui;

namespace Pulse.Pages;

/// <summary>
/// The Keyboard page: faster key repeat than Windows' slider allows, through Windows' own FilterKeys (what FilterKeys
/// Setter does), with presets, sliders, a box that measures the repeat as you hold a key, and a way back.
/// </summary>
public sealed class KeyboardPage : UserControl, IPage
{
    static KeyboardSettings S => TweakEngine.State.Keyboard ??= new KeyboardSettings();

    readonly StackPanel _root = new() { Margin = new Thickness(0, 6, 0, 40) };
    readonly StackPanel _body = new();
    // Made fresh on every Build: a TextBlock can only sit in one panel, and Build throws the old panels away.
    TextBlock _status, _measure;
    CheckBox _on;
    bool _loading;
    readonly Stopwatch _held = new();
    Key _heldKey;
    int _repeats;
    double _firstRepeat;

    public KeyboardPage()
    {
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _root };
        _root.Children.Add(new TextBlock { Style = Res<Style>("H1"), Text = Loc.T("Keyboard") });
        _root.Children.Add(new TextBlock
        {
            Style = Res<Style>("Sub"), Margin = new Thickness(0, 6, 0, 0), MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left, TextWrapping = TextWrapping.Wrap,
            Text = Loc.T("Held keys repeat sooner and faster than Windows' own slider allows. It's FilterKeys, the same Windows setting FilterKeys Setter changes, built in: nothing to install, and it stays after a restart without Vanta running."),
        });
        _root.Children.Add(_body);
    }

    T Res<T>(string key) where T : class => (T)FindResource(key);
    Brush B(string key) => TryFindResource(key) as Brush ?? Res<Brush>("TextBrush");

    public void OnShown(object parameter) => Build();

    /// <summary>Builds the page; if that ever fails, the page says so (with a way to retry) rather than going blank.</summary>
    void Build()
    {
        try { BuildPage(); }
        catch (Exception ex)
        {
            _loading = false;
            App.CrashLog("keyboard page", ex);
            _body.Children.Clear();
            var retry = new Button { Style = Res<Style>("GhostButton"), Content = Loc.T("Try again"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
            retry.Click += (_, _) => Build();
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = Loc.T("This page didn't load. Your key repeat setting is still saved in Windows."), Foreground = B("WarnBrush"), TextWrapping = TextWrapping.Wrap });
            sp.Children.Add(retry);
            _body.Children.Add(new Border { Style = Res<Style>("Card"), Margin = new Thickness(0, 16, 0, 0), Child = sp });
        }
    }

    KeyRepeat.FILTERKEYS? Now()
    {
        try { return KeyRepeat.Read(); } catch { return null; }
    }

    void BuildPage()
    {
        _loading = true;
        _body.Children.Clear();
        _status = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        _measure = new TextBlock { FontSize = 13, Margin = new Thickness(0, 8, 0, 0) };
        var now = Now();
        bool on = now is { } n && KeyRepeat.IsVantaStyle(n);
        if (on) { S.Delay = (int)now.Value.iDelayMSec; S.Repeat = (int)now.Value.iRepeatMSec; }

        // ── key repeat ──
        var card = Card(out var sp);
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var t = new StackPanel();
        t.Children.Add(new TextBlock { Style = Res<Style>("CardTitle"), Text = Loc.T("Faster key repeat") });
        t.Children.Add(_status);
        g.Children.Add(t);
        _on = new CheckBox { Style = Res<Style>("Switch"), IsChecked = on, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(16, 2, 0, 0) };
        _on.Click += (_, _) => { if (_on.IsChecked == true) Apply(S.Delay, S.Repeat); else PutBack(); };
        Grid.SetColumn(_on, 1);
        g.Children.Add(_on);
        sp.Children.Add(g);

        sp.Children.Add(Section("Presets"));
        var presets = new WrapPanel();
        foreach (var (name, delay, repeat) in KeyRepeat.Presets)
        {
            bool picked = on && S.Delay == delay && S.Repeat == repeat;
            var chip = new RadioButton { Style = Res<Style>("Chip"), GroupName = "key-preset", IsChecked = picked, Margin = new Thickness(0, 0, 8, 8),
                Content = Loc.T(name) + "  ·  " + Loc.F("{0} ms, then every {1} ms", delay, repeat) };
            chip.Checked += (_, _) => { if (!_loading) Apply(delay, repeat); };
            presets.Children.Add(chip);
        }
        sp.Children.Add(presets);

        sp.Children.Add(Section("Your own"));
        Number(sp, "Delay before repeating", KeyRepeat.MinDelay, KeyRepeat.MaxDelay, S.Delay, v => "", v => { S.Delay = v; Changed(); });
        Number(sp, "Time between repeats", KeyRepeat.MinRepeat, KeyRepeat.MaxRepeat, S.Repeat, v => Loc.F("{0} a second", Math.Round(KeyRepeat.PerSecond(v), 1)), v => { S.Repeat = v; Changed(); });

        // ── try it ──
        sp.Children.Add(Section("Try it"));
        var box = new TextBox { Style = Res<Style>("SearchBox"), MaxWidth = 560, HorizontalAlignment = HorizontalAlignment.Left, Width = 560, Height = 80, TextWrapping = TextWrapping.Wrap, AcceptsReturn = false, VerticalContentAlignment = VerticalAlignment.Top };
        box.PreviewKeyDown += (_, e) => Held(e);
        box.PreviewKeyUp += (_, e) => { if (e.Key == _heldKey) Report(true); };
        box.TextChanged += (_, _) => { if (box.Text.Length > 400) box.Text = box.Text[^100..]; box.CaretIndex = box.Text.Length; };
        sp.Children.Add(box);
        _measure.Foreground = B("TextDimBrush");
        _measure.Text = Loc.T("Click in the box and hold a key: Vanta measures when it starts repeating and how fast.");
        sp.Children.Add(_measure);

        var back = new Button { Style = Res<Style>("GhostButton"), Content = Loc.T("Put back how it was before Vanta"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 18, 0, 0), IsEnabled = S.Saved };
        back.Click += (_, _) => PutBack();
        sp.Children.Add(back);
        _body.Children.Add(card);

        // ── honest notes ──
        var notes = Card(out var nsp);
        nsp.Children.Add(new TextBlock { Style = Res<Style>("CardTitle"), Text = Loc.T("What it does and doesn't do") });
        foreach (var line in new[]
        {
            "It changes how a held key repeats: in chat, typing, menus, and games that move or act on repeated presses. Most games read whether a key is down, so it won't make a single press reach the game sooner.",
            "Slow keys and bounce keys stay off, so every press counts straight away and quick double taps aren't dropped.",
            "The \"hold Shift for 8 seconds\" FilterKeys shortcut is turned off, so it can't pop up in the middle of a game.",
            "Windows' Accessibility settings will show Filter Keys as on. That's this setting.",
        })
            nsp.Children.Add(new TextBlock { Text = "•  " + Loc.T(line), FontSize = 12.5, Foreground = B("TextDimBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Left });
        _body.Children.Add(notes);
        Status(now);
        _loading = false;
    }

    void Status(KeyRepeat.FILTERKEYS? now)
    {
        if (now is not { } n) { _status.Text = Loc.T("Windows didn't say how key repeat is set."); _status.Foreground = B("WarnBrush"); return; }
        if (KeyRepeat.IsVantaStyle(n))
        {
            _status.Text = Loc.F("On: keys start repeating after {0} ms, then every {1} ms ({2} a second). Saved in Windows: it keeps working with Vanta closed and after a restart.", n.iDelayMSec, n.iRepeatMSec, Math.Round(KeyRepeat.PerSecond((int)n.iRepeatMSec)));
            _status.Foreground = B("GoodBrush");
        }
        else if ((n.dwFlags & KeyRepeat.On) != 0)
        {
            _status.Text = Loc.T("Filter Keys is on with other settings (keys may need holding, or double taps may be ignored). Turning this on replaces them; you can put them back below.");
            _status.Foreground = B("WarnBrush");
        }
        else
        {
            _status.Text = Loc.T("Off: Windows' own keyboard repeat is used.");
            _status.Foreground = B("TextDimBrush");
        }
    }

    /// <summary>Sets key repeat (Filter Keys) the way this page does, remembering what was there first so it can be put back. Null, or what went wrong.</summary>
    internal static string SetRepeat(int delay, int repeat)
    {
        try
        {
            var now = KeyRepeat.Read();
            S.Remember(now);
            KeyRepeat.Write(KeyRepeat.Build(now, delay, repeat));
            S.Delay = delay; S.Repeat = repeat;
            TweakEngine.Save();
            TweakEngine.AddLog("keyboard", $"Key repeat: {delay} ms, then every {repeat} ms");
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }

    void Apply(int delay, int repeat, bool rebuild = true)
    {
        if (SetRepeat(delay, repeat) is string error) { _status.Text = error; _status.Foreground = B("WarnBrush"); return; }
        if (rebuild) Build(); else Status(Now());
    }

    void PutBack()
    {
        try
        {
            if (S.Saved) KeyRepeat.Write(S.Original());
            else { var now = KeyRepeat.Read(); now.dwFlags &= ~KeyRepeat.On; KeyRepeat.Write(now); }
            S.Saved = false;
            TweakEngine.Save();
            TweakEngine.AddLog("keyboard", "Key repeat put back");
        }
        catch (Exception ex) { _status.Text = ex.Message; _status.Foreground = B("WarnBrush"); return; }
        Build();
    }

    // ───────── the test box ─────────

    void Held(KeyEventArgs e)
    {
        if (!e.IsRepeat || e.Key != _heldKey)
        {
            _heldKey = e.Key;
            _repeats = 0;
            _firstRepeat = 0;
            _held.Restart();
            return;
        }
        _repeats++;
        if (_repeats == 1) _firstRepeat = _held.Elapsed.TotalMilliseconds;
        if (_repeats % 5 == 0) Report(false);
    }

    void Report(bool done)
    {
        if (_repeats < 2)
        {
            if (done) _measure.Text = Loc.T("Hold the key a little longer to see it repeat.");
            _heldKey = Key.None;
            return;
        }
        double every = (_held.Elapsed.TotalMilliseconds - _firstRepeat) / (_repeats - 1);
        _measure.Text = Loc.F("First repeat after {0} ms, then every {1} ms ({2} a second).", Math.Round(_firstRepeat), Math.Round(every, 1), Math.Round(1000 / every));
        _measure.Foreground = B("TextBrush");
        if (done) _heldKey = Key.None;
    }

    // ───────── pieces ─────────

    Border Card(out StackPanel sp)
    {
        sp = new StackPanel();
        return new Border { Style = Res<Style>("Card"), Margin = new Thickness(0, 16, 0, 0), Child = sp };
    }

    TextBlock Section(string text) => new()
    {
        Text = Loc.T(text).ToUpperInvariant(), FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = B("TextFaintBrush"), Margin = new Thickness(0, 20, 0, 8),
    };

    /// <summary>A typed value or its preset changed: on, it applies at once; off, it's kept for when it's turned on.</summary>
    void Changed()
    {
        if (_on.IsChecked == true) Apply(S.Delay, S.Repeat);
        else { TweakEngine.Save(); Build(); }
    }

    /// <summary>
    /// A box to type milliseconds into. It applies on Enter or when you click away; anything outside the range moves to
    /// its nearest end, and anything that isn't a number puts the box back.
    /// </summary>
    void Number(Panel into, string label, int min, int max, int value, Func<int, string> extra, Action<int> set)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 6) };
        row.Children.Add(new TextBlock { Text = Loc.T(label), FontSize = 12.5, Foreground = B("TextBrush"), VerticalAlignment = VerticalAlignment.Center, Width = 180 });
        var box = new TextBox { Style = Res<Style>("SearchBox"), Text = value.ToString(), Width = 90, MaxLength = 4, HorizontalContentAlignment = HorizontalAlignment.Right };
        row.Children.Add(box);
        row.Children.Add(new TextBlock { Text = "ms", FontSize = 12.5, Foreground = B("TextDimBrush"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) });
        var note = new TextBlock { FontSize = 12, Foreground = B("TextDimBrush"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0), Text = extra(value) };
        row.Children.Add(note);
        row.Children.Add(new TextBlock { FontSize = 11.5, Foreground = B("TextFaintBrush"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0), Text = Loc.F("{0}–{1}", min, max) });
        // Digits only.
        box.PreviewTextInput += (_, e) => e.Handled = !e.Text.All(char.IsDigit);
        DataObject.AddPastingHandler(box, (_, e) => { if (e.DataObject.GetData(typeof(string)) is not string t || !t.Trim().All(char.IsDigit)) e.CancelCommand(); });
        box.TextChanged += (_, _) => { if (int.TryParse(box.Text, out var v)) note.Text = extra(Math.Clamp(v, min, max)); };
        void Commit()
        {
            if (_loading) return;
            if (!int.TryParse(box.Text.Trim(), out var v)) { box.Text = value.ToString(); return; }
            v = Math.Clamp(v, min, max);
            box.Text = v.ToString();
            if (v == value) return;
            value = v;
            set(v);
        }
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Commit(); e.Handled = true; } };
        box.LostKeyboardFocus += (_, _) => Commit();
        into.Children.Add(row);
    }
}
