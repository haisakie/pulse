using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Pulse.Core;
using Pulse.Ui;

namespace Pulse.Pages;

/// <summary>Pulse's own settings in one place: startup, the admin prompt, updates and language.</summary>
public partial class SettingsPage : UserControl, IPage
{
    public SettingsPage() => InitializeComponent();

    public void OnShown(object parameter) => Build();

    Brush Res(string k) => (Brush)FindResource(k);

    Border Section(string title, params UIElement[] rows)
    {
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = Loc.T(title), FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Res("TextBrush"), FontFamily = (FontFamily)FindResource("DisplayFont") });
        foreach (var r in rows) sp.Children.Add(r);
        return new Border { Style = (Style)FindResource("Card"), Padding = new Thickness(22, 18, 22, 10), Margin = new Thickness(0, 0, 0, 14), Child = sp };
    }

    /// <summary>A row: label and explanation on the left, a switch on the right.</summary>
    FrameworkElement SwitchRow(string label, string help, bool on, Func<bool, bool> set)
    {
        var g = new Grid { Margin = new Thickness(0, 14, 0, 8) };
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel();
        left.Children.Add(new TextBlock { Text = Loc.T(label), FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = Res("TextBrush") });
        if (help != null) left.Children.Add(new TextBlock { Text = Loc.T(help), FontSize = 12, Foreground = Res("TextDimBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 24, 0), LineHeight = 17 });
        g.Children.Add(left);
        var sw = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = on, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) };
        sw.Click += (_, _) => { if (!set(sw.IsChecked == true)) sw.IsChecked = !(sw.IsChecked == true); };
        Grid.SetColumn(sw, 1);
        g.Children.Add(sw);
        return g;
    }

    void Build()
    {
        Root.Children.Clear();
        var st = TweakEngine.State.Settings;

        var tray = SwitchRow("Start in the tray", "The window stays closed until you open it from the tray icon.", st.StartInTray,
            v => { st.StartInTray = v; TweakEngine.Save(); return true; });
        tray.Visibility = AppStartup.IsOn ? Visibility.Visible : Visibility.Collapsed;
        Root.Children.Add(Section("Startup",
            SwitchRow("Start Vanta with Windows", "Vanta opens a few seconds after you sign in, so your clips, macros, crosshair, GPU tune and match recaps are ready before you start a game.", AppStartup.IsOn,
                v =>
                {
                    if (!AppStartup.Set(v) && v) { MainWindow.Instance.Toast(Loc.T("Windows didn't allow it."), ToastKind.Warning); return false; }
                    tray.Visibility = v ? Visibility.Visible : Visibility.Collapsed;
                    return true;
                }),
            tray,
            SwitchRow("Show Vanta in the Start menu", "Adds a Vanta shortcut to your Start menu, so searching Windows for Vanta finds it as an app, like Discord. Vanta keeps it pointing at wherever Vanta.exe is.", st.InStartMenu && StartMenu.Exists,
                v =>
                {
                    st.InStartMenu = v; TweakEngine.Save();
                    if (v && !StartMenu.Ensure()) { MainWindow.Instance.Toast(Loc.T("Windows didn't allow it."), ToastKind.Warning); return false; }
                    if (!v) StartMenu.Remove();
                    return true;
                }),
            SwitchRow("Open without the admin prompt", "Vanta needs admin rights to change system settings, so Windows asks each time you open it. With this on, Vanta opens with them straight away through a Windows Task Scheduler entry.", Elevation.IsOn(),
                v =>
                {
                    if (v && !Elevation.Enable()) { MainWindow.Instance.Toast(Loc.T("Windows didn't allow it. Vanta will keep asking."), ToastKind.Warning); return false; }
                    if (!v) Elevation.Disable();
                    TweakEngine.AddLog("app", v ? "Opens without the admin prompt" : "Asks for admin rights again");
                    return true;
                })));

        var check = new Button { Style = (Style)FindResource("GhostButton"), Content = Loc.T("Check now"), HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 4, 0, 10) };
        check.Click += (_, _) => MainWindow.Instance.CheckForUpdatesNow();
        Root.Children.Add(Section("Updates",
            SwitchRow("Check for updates automatically", "Vanta looks for a newer version on its GitHub page when it starts. Nothing is installed without asking.", st.CheckForUpdates,
                v => { st.CheckForUpdates = v; TweakEngine.Save(); return true; }),
            new TextBlock { Text = Loc.F("You have Vanta {0}.", Updater.CurrentVersion), FontSize = 12, Foreground = Res("TextFaintBrush"), Margin = new Thickness(0, 4, 0, 8) },
            check));

        var langs = new WrapPanel { Margin = new Thickness(0, 12, 0, 8) };
        var choice = st.Language ?? "auto";
        var options = new List<(string Code, string Name)> { ("auto", Loc.T("Match Windows")) };
        options.AddRange(Loc.Languages);
        foreach (var (code, name) in options)
        {
            var chip = new RadioButton { Style = (Style)FindResource("Chip"), Content = name, GroupName = "lang", IsChecked = code == choice, Margin = new Thickness(0, 0, 6, 6) };
            var c = code;
            chip.Checked += (_, _) => MainWindow.Instance.SetLanguage(c);
            langs.Children.Add(chip);
        }
        Root.Children.Add(Section("Language", langs));

        // Colour themes: switch instantly, every page at once.
        var themes = new WrapPanel { Margin = new Thickness(0, 12, 0, 8) };
        foreach (var t in Themes.All)
        {
            var sel = t.Id == Themes.Current.Id;
            var tile = new Border
            {
                Width = 120, Height = 84, CornerRadius = new CornerRadius(16), Margin = new Thickness(0, 0, 10, 10), Cursor = System.Windows.Input.Cursors.Hand,
                BorderThickness = new Thickness(sel ? 2 : 1), BorderBrush = sel ? new SolidColorBrush(t.A) : Res("EdgeBrush"),
                Background = new LinearGradientBrush(Color.FromArgb(0xCC, t.Glow1.R, t.Glow1.G, t.Glow1.B), Color.FromArgb(0x66, t.Glow2.R, t.Glow2.G, t.Glow2.B), 45),
                ToolTip = Loc.T(t.Name),
            };
            var inner = new Grid();
            inner.Children.Add(new Border { Width = 34, Height = 12, CornerRadius = new CornerRadius(6), Margin = new Thickness(12, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Background = new LinearGradientBrush(t.A, t.B, 0) });
            inner.Children.Add(new TextBlock { Text = Loc.T(t.Name), FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Margin = new Thickness(12, 0, 0, 10), VerticalAlignment = VerticalAlignment.Bottom });
            tile.Child = inner;
            System.Windows.Automation.AutomationProperties.SetName(tile, Loc.T(t.Name));
            var id = t.Id;
            tile.MouseLeftButtonUp += (_, _) =>
            {
                TweakEngine.State.Settings.Theme = id;
                TweakEngine.Save();
                Themes.Apply(id);
                Build();
            };
            themes.Children.Add(tile);
        }
        Root.Children.Add(Section("Theme", themes));

        // Window glass: Windows 11's Mica, Mica Alt, or a solid background.
        var glassRow = new WrapPanel { Margin = new Thickness(0, 12, 0, 6) };
        foreach (var (code, name) in new[] { ("mica", "Mica"), ("micaalt", "Mica Alt"), ("solid", "Solid") })
        {
            var chip = new RadioButton { Style = (Style)FindResource("Chip"), Content = Loc.T(name), GroupName = "glass", IsChecked = (st.Backdrop ?? "mica") == code, Margin = new Thickness(0, 0, 6, 6), IsEnabled = Ui.Backdrop.Supported || code == "solid" };
            var c = code;
            chip.Checked += (_, _) => { st.Backdrop = c; TweakEngine.Save(); MainWindow.Instance?.ApplyGlass(); };
            glassRow.Children.Add(chip);
        }
        Root.Children.Add(Section("Window glass", glassRow,
            new TextBlock { Text = Loc.T(Ui.Backdrop.Supported ? "Mica tints the window with your wallpaper, like Windows 11's own apps. Windows draws it once, so it costs Vanta nothing while you play." : "Mica needs Windows 11 version 22H2 or newer, so Vanta uses a solid background on this PC."), FontSize = 12, Foreground = Res("TextDimBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) }));

        // Animations: on even when Windows' animation effects are off (the default), follow Windows, or off.
        var anim = new WrapPanel { Margin = new Thickness(0, 12, 0, 6) };
        foreach (var (code, name) in new[] { ("on", "On"), ("windows", "Follow Windows"), ("off", "Off") })
        {
            var chip = new RadioButton { Style = (Style)FindResource("Chip"), Content = Loc.T(name), GroupName = "anim", IsChecked = (st.Animations ?? "on") == code, Margin = new Thickness(0, 0, 6, 6) };
            var c = code;
            chip.Checked += (_, _) => { st.Animations = c; Motion.Setting = c; TweakEngine.Save(); };
            anim.Children.Add(chip);
        }
        Root.Children.Add(Section("Animations", anim,
            new TextBlock { Text = Loc.T("On keeps Vanta's motion even if Windows' animation effects are turned off. Follow Windows uses that switch. Off turns Vanta's motion off."), FontSize = 12, Foreground = Res("TextDimBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) }));

        var setup = new Button { Style = (Style)FindResource("GhostButton"), Content = Loc.T("Run setup again"), HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 12, 0, 10) };
        setup.Click += (_, _) => MainWindow.Instance.ShowSetup();
        Root.Children.Add(Section("Setup",
            new TextBlock { Text = Loc.T("The two-minute walkthrough from the first time you opened Vanta: your games, a PC check, the recommended tweaks and your accounts."), FontSize = 12, Foreground = Res("TextDimBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) },
            setup));

        var move = new Button { Style = (Style)FindResource("GhostButton"), Content = Loc.T("Open Undo & restore"), HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 12, 0, 10) };
        move.Click += (_, _) => MainWindow.Instance.Navigate("safety");
        Root.Children.Add(Section("Backup and undo",
            new TextBlock { Text = Loc.T("Move your settings to another PC, undo tweaks, and make restore points from Undo & restore."), FontSize = 12, Foreground = Res("TextDimBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) },
            move));
    }
}
