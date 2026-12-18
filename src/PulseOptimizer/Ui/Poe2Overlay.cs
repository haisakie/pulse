using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Pulse.Core;
using Pulse.Core.Poe2;
using Pulse.Pages;

namespace Pulse.Ui;

/// <summary>
/// The build guide over Path of Exile 2: your build's stage for your level, its skills and supports, the gear to
/// look for, the area you're in, and when the next stage starts. Drag it by its top line; click the arrow to fold it
/// down to one line. It never takes focus from the game (keys stay with the game) and only shows information.
/// Games in exclusive fullscreen draw over it; windowed fullscreen shows it.
/// </summary>
public static class Poe2Overlay
{
    static Poe2Settings S => TweakEngine.State.Poe2 ??= new Poe2Settings();
    static Window _w;
    static StackPanel _body;

    const int GWL_EXSTYLE = -20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);

    // The look: Vanta's dark glass, quiet text, the theme's accent for what matters now.
    // The game's look: bronze, parchment and gold (see Poe2Look).
    static readonly Brush Ink = Poe2Look.Ink, Dim = Poe2Look.Dim, Faint = Poe2Look.Faint, Chip = Poe2Look.Chip, Line = Poe2Look.GoldSoft;
    static readonly Brush UniqueInk = Poe2Look.Unique, Warn = Poe2Look.Warn, Accent = Poe2Look.Gold;

    public static void Hide() { _w?.Hide(); }

    /// <summary>The guide's panel (for the screenshots).</summary>
    internal static FrameworkElement Panel => _w?.Content as FrameworkElement;

    /// <summary>Shows or refreshes the guide (while the game runs, a build is imported and the guide is on).</summary>
    public static void Update()
    {
        var app = Application.Current;
        if (app == null) return;
        if (!app.Dispatcher.CheckAccess()) { app.Dispatcher.BeginInvoke(Update); return; }
        var build = Poe2Service.Build;
        if (!S.ShowGuide || build == null || !Poe2Service.Running) { Hide(); return; }
        if (_w == null) Create();
        Fill(build);
        if (!_w.IsVisible) _w.Show();
    }

    static void Create()
    {
        _body = new StackPanel();
        var card = new Border
        {
            Width = 300, CornerRadius = new CornerRadius(6), Padding = new Thickness(14, 12, 14, 14),
            Background = Poe2Look.PanelFill, BorderBrush = Poe2Look.PanelEdge, BorderThickness = new Thickness(1),
            Effect = new DropShadowEffect { BlurRadius = 22, ShadowDepth = 3, Opacity = 0.45, Color = Colors.Black },
            Child = _body, Margin = new Thickness(12),
        };
        _w = new Window
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, Topmost = true,
            ShowInTaskbar = false, ShowActivated = false, Focusable = false, SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize, Content = card, Title = "Vanta build guide",
        };
        TextOptions.SetTextFormattingMode(_w, TextFormattingMode.Display);
        var area = SystemParameters.WorkArea;
        _w.Left = S.OverlayLeft >= 0 ? S.OverlayLeft : area.Left + 24;
        _w.Top = S.OverlayTop >= 0 ? S.OverlayTop : area.Top + area.Height * 0.28;
        _w.SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(_w).Handle;
            SetWindowLong(h, GWL_EXSTYLE, GetWindowLong(h, GWL_EXSTYLE) | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
        };
        _w.LocationChanged += (_, _) => { S.OverlayLeft = _w.Left; S.OverlayTop = _w.Top; };
    }

    static TextBlock T(string text, double size, Brush fg, FontWeight? w = null, Thickness? m = null) => new()
    {
        Text = text, FontSize = size, Foreground = fg, FontWeight = w ?? FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis,
        Margin = m ?? new Thickness(0),
    };

    static UIElement Label(string text) => T(text, 11, Poe2Look.Gold, null, new Thickness(0, 12, 0, 6)).Also(x => { x.FontFamily = Poe2Look.Serif; Typography.SetCapitals(x, FontCapitals.SmallCaps); });

    static void Fill(PobBuild build)
    {
        _body.Children.Clear();
        var stages = Poe2Service.Stages;
        int level = Poe2Service.Level;
        var stage = Poe2Service.CurrentStage;
        int si = stage == null ? -1 : stages.IndexOf(stage);

        // Top line: the build, your level, fold. Drag the window by it.
        var head = new Grid { Background = Brushes.Transparent, Cursor = Cursors.SizeAll };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var gem = Poe2Look.Diamond(10, Accent);
        gem.Margin = new Thickness(0, 0, 9, 0);
        head.Children.Add(gem);
        var name = T(string.IsNullOrEmpty(build.MainSkill) ? build.Title : build.Title + " · " + build.MainSkill, 15, Poe2Look.GoldBright);
        name.FontFamily = Poe2Look.Serif;
        name.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(name, 1); head.Children.Add(name);
        if (level > 0)
        {
            var lv = new Border { CornerRadius = new CornerRadius(3), Background = Chip, BorderBrush = Poe2Look.ChipLine, BorderThickness = new Thickness(1), Padding = new Thickness(7, 1, 7, 2), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                Child = T(Loc.F("Lv {0}", level), 11, Ink, FontWeights.SemiBold) };
            Grid.SetColumn(lv, 2); head.Children.Add(lv);
        }
        var fold = new TextBlock { Text = S.Collapsed ? "\uE70D" : "\uE70E", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 11, Foreground = Dim,
            Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand, ToolTip = Loc.T(S.Collapsed ? "Show the guide" : "Fold the guide") };
        fold.MouseLeftButtonUp += (_, e) => { e.Handled = true; S.Collapsed = !S.Collapsed; TweakEngine.Save(); Fill(build); };
        Grid.SetColumn(fold, 3); head.Children.Add(fold);
        head.MouseLeftButtonDown += (_, e) => { if (e.OriginalSource != fold) try { _w.DragMove(); TweakEngine.Save(); } catch { } };
        _body.Children.Add(head);
        if (S.Collapsed || stage == null) return;

        // The stage, and how far into it you are.
        var st = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        st.Children.Add(T(stage.Title, 13.5, Ink).Also(x => x.FontFamily = Poe2Look.Serif));
        var range = T(stage.To >= 100 ? Loc.F("Level {0}+", stage.From) : Loc.F("Levels {0}–{1}", stage.From, stage.To), 11.5, Dim);
        range.HorizontalAlignment = HorizontalAlignment.Right;
        st.Children.Add(range);
        _body.Children.Add(st);
        double span = Math.Max(1, Math.Min(stage.To, 100) - stage.From + 1);
        double fill = level <= 0 ? 0 : Math.Clamp((level - stage.From + 1) / span, 0, 1);
        var bar = new Grid { Height = 3, Margin = new Thickness(0, 7, 0, 0) };
        bar.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = Line });
        bar.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = Accent, HorizontalAlignment = HorizontalAlignment.Left, Width = 272 * fill });
        _body.Children.Add(bar);

        // Skills and their supports.
        var skills = stage.Skills?.Skills.Where(s => s.Enabled && s.Main != null).Take(5).ToList() ?? new();
        if (skills.Count > 0)
        {
            _body.Children.Add(Label(Loc.T("Skills")));
            foreach (var sk in skills)
            {
                var row = new StackPanel { Margin = new Thickness(0, 0, 0, 7) };
                var skillName = new StackPanel { Orientation = Orientation.Horizontal };
                skillName.Children.Add(Poe2Look.GemSocket(11, true));
                skillName.Children.Add(T(sk.Main.Name, 13.5, Ink, null, new Thickness(7, 0, 0, 0)).Also(x => { x.FontFamily = Poe2Look.Serif; x.VerticalAlignment = VerticalAlignment.Center; }));
                row.Children.Add(skillName);
                var sup = sk.Supports.Where(g => g.Support).Select(g => g.Name).ToList();
                if (sup.Count > 0)
                {
                    var wrap = new WrapPanel { Margin = new Thickness(18, 3, 0, 0) };
                    foreach (var s in sup)
                        wrap.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = Chip, BorderBrush = Poe2Look.ChipLine, BorderThickness = new Thickness(1), Padding = new Thickness(6, 0, 6, 1), Margin = new Thickness(0, 0, 4, 4),
                            Child = T(s.Replace(" Support", ""), 10.5, Dim) });
                    row.Children.Add(wrap);
                }
                _body.Children.Add(row);
            }
        }

        // Gear to look for: uniques first, then the bases of the rest.
        var gear = stage.Gear?.Slots.Select(x => build.Items.GetValueOrDefault(x.ItemId)).Where(i => i != null).ToList() ?? new();
        var look = gear.Where(i => i.Unique).Select(i => (i.Name, true)).Concat(gear.Where(i => !i.Unique && i.Base.Length > 0).Select(i => (i.Base, false))).Distinct().Take(4).ToList();
        if (look.Count > 0)
        {
            _body.Children.Add(Label(Loc.T("Look for")));
            var wrap = new WrapPanel();
            foreach (var (n, unique) in look)
                wrap.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = Chip, BorderBrush = Poe2Look.ChipLine, BorderThickness = new Thickness(1), Padding = new Thickness(7, 1, 7, 2), Margin = new Thickness(0, 0, 5, 5),
                    Child = T(n, 11, unique ? UniqueInk : Ink) });
            _body.Children.Add(wrap);
        }

        // Where you are, and what's next.
        var foot = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        foot.Children.Add(new Border { Height = 1, Background = Poe2Look.Fade(Color.FromArgb(0x77, 0xC9, 0xA4, 0x6A)), Margin = new Thickness(0, 0, 0, 9) });
        if (!string.IsNullOrEmpty(Poe2Service.Area))
        {
            var area = T(Poe2Service.AreaLevel > 0 ? Loc.F("{0} · area level {1}", Poe2Service.Area, Poe2Service.AreaLevel) : Poe2Service.Area, 11.5,
                level > 0 && Poe2Service.AreaLevel > level + 5 ? Warn : Dim);
            if (level > 0 && Poe2Service.AreaLevel > level + 5) area.ToolTip = Loc.T("Much higher than you: careful, and you'll get less experience until you catch up");
            foot.Children.Add(area);
        }
        if (si >= 0 && si + 1 < stages.Count)
            foot.Children.Add(T(Loc.F("Next: {0} at level {1}", stages[si + 1].Title, stages[si + 1].From), 11.5, Dim, null, new Thickness(0, 3, 0, 0)));
        foot.Children.Add(T(Loc.T("Passive tree: in the game's Build Planner"), 11, Faint, null, new Thickness(0, 3, 0, 0)));
        _body.Children.Add(foot);
    }
}
