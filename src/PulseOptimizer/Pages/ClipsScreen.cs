using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Pulse.Core.Clips;
using Pulse.Ui;

namespace Pulse.Pages;

/// <summary>
/// The clip screen (the target design): the clip is the screen. It fills the window; over its dark bottom sit the
/// game, when and how much you're keeping, the clip's name huge (click to rename), Save and Share link with everything
/// else under "…", the trim strip, one quiet line (time, kills and deaths, input overlay, sound), and your latest
/// clips as a shelf. The shelf's last tile, Esc and the library's own click bring back all your clips with the
/// recording status, search, sort, filters, select, import and settings, all as before.
/// </summary>
public partial class ClipsPage
{
    const string Newest = "\0newest";
    bool _startPaused, _libraryLoadedOnce;

    static double WinH => Math.Max(MainWindow.WindowSize.Height, 600);
    static double WinW => Math.Max(MainWindow.WindowSize.Width, 800);

    void InitClipScreen()
    {
        // Every choice in "…" closes it.
        if (MorePopup.Child is FrameworkElement more)
            more.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((_, _) => MorePopup.IsOpen = false));
        // The big play button shows while the clip is paused (the player's own timer keeps it right).
        _playerTimer.Tick += (_, _) => { var v = _playing ? Visibility.Collapsed : Visibility.Visible; if (BigPlay.Visibility != v) BigPlay.Visibility = v; };
        // The library keeps its own sidebar of views; it floats like the rest, inside the page edges.
        ClipNav.CornerRadius = new CornerRadius(20);
        ClipNav.BorderThickness = new Thickness(1);
        Action pads = () => Dispatcher.BeginInvoke(new Action(Fit));
        Loaded += (_, _) => { MainWindow.PadsChanged += pads; Fit(); };
        Unloaded += (_, _) => MainWindow.PadsChanged -= pads;
        SizeChanged += (_, _) => Fit();
    }

    void MoreBtn_Click(object sender, RoutedEventArgs e) => MorePopup.IsOpen = !MorePopup.IsOpen;

    /// <summary>Sizes from the window: the page edges, the name's size, where the play button sits, the shelf's height.</summary>
    void Fit()
    {
        double l = MainWindow.PadLeft, r = MainWindow.PadRight;
        ClipDock.Margin = new Thickness(l, 0, r, 24);
        ClipNav.Margin = new Thickness(l - 12, 8, 0, 20);
        Scroll.Margin = new Thickness(24, 0, r, 0);
        double title = Math.Clamp(WinW * 0.04, 40, 76);
        RenameBox.FontSize = TitleHint.FontSize = title;
        BigPlay.Margin = new Thickness(0, Math.Max(80, WinH * 0.36 - 56 - 64), 0, 0);
        double shelf = Math.Clamp(WinH * 0.11, 70, 118);
        foreach (FrameworkElement c in Shelf.Children) c.Height = shelf;
        if (PlayerLayer.Visibility == Visibility.Visible) FitVideo();
    }

    /// <summary>"Game · when · keeping 14.5 s" over the clip's name.</summary>
    void ShowMeta()
    {
        if (_open == null) { ClipMeta.Text = ""; return; }
        var c = _open.Clip;
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(c.Game)) parts.Add(c.Game);
        parts.Add(Core.Format.Ago(c.Created));
        if (Timeline.Duration > 0.1) parts.Add(Loc.F("keeping {0:0.0} s", Timeline.End - Timeline.Start));
        ClipMeta.Text = string.Join(" · ", parts);
    }

    /// <summary>Your six newest clips (the open one outlined in white), then All clips.</summary>
    void ShowShelf()
    {
        Shelf.Children.Clear();
        Shelf.ColumnDefinitions.Clear();
        var newest = _allClips.OrderByDescending(v => v.Clip.Created).Take(6).ToList();
        double h = Math.Clamp(WinH * 0.11, 70, 118);
        for (int i = 0; i <= newest.Count; i++)
        {
            Shelf.ColumnDefinitions.Add(new ColumnDefinition());
            FrameworkElement tile = i < newest.Count ? ShelfTile(newest[i]) : AllClipsTile();
            tile.Height = h;
            tile.Margin = new Thickness(i == 0 ? 0 : 6, 0, i == newest.Count ? 0 : 6, 0);
            Grid.SetColumn(tile, i);
            Shelf.Children.Add(tile);
        }
    }

    FrameworkElement ShelfTile(ClipVm vm)
    {
        bool on = _open?.Clip.Path == vm.Clip.Path;
        var g = new Grid { Cursor = Cursors.Hand, Opacity = on ? 1 : 0.72, ToolTip = vm.Clip.Heading, Focusable = true, FocusVisualStyle = null };
        System.Windows.Automation.AutomationProperties.SetName(g, vm.Clip.Heading);
        var pic = vm.Image;
        g.Children.Add(new Border { CornerRadius = new CornerRadius(14), Background = pic != null ? new ImageBrush(pic) { Stretch = Stretch.UniformToFill } : (Brush)FindResource("Surface2Brush"), Margin = new Thickness(on ? 6 : 0) });
        if (pic == null)
            g.Children.Add(new TextBlock { Text = vm.Clip.Heading, Foreground = Brushes.White, FontSize = 13, Margin = new Thickness(12), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false });
        if (on) g.Children.Add(new Border { CornerRadius = new CornerRadius(18), BorderBrush = Brushes.White, BorderThickness = new Thickness(3), IsHitTestVisible = false });
        g.MouseEnter += (_, _) => { if (!on) g.Opacity = 1; };
        g.MouseLeave += (_, _) => { if (!on) g.Opacity = 0.72; };
        void Open() { if (_open?.Clip.Path != vm.Clip.Path) { ClosePlayerQuiet(); Clip_Click(new FrameworkElement { Tag = vm }, null); } }
        g.MouseLeftButtonUp += (_, e) => { Open(); e.Handled = true; };
        g.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { Open(); e.Handled = true; } };
        Press.Attach(g);
        return g;
    }

    FrameworkElement AllClipsTile()
    {
        var g = new Grid { Cursor = Cursors.Hand, ToolTip = Loc.T("All your clips, recording status and clip settings (Esc)"), Focusable = true, FocusVisualStyle = null };
        System.Windows.Automation.AutomationProperties.SetName(g, Loc.T("All clips"));
        var bd = new Border { CornerRadius = new CornerRadius(14), Background = new SolidColorBrush(Color.FromArgb(0x8C, 0x14, 0x14, 0x1C)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x21, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1) };
        g.Children.Add(bd);
        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false };
        sp.Children.Add(new TextBlock { Text = Loc.T("All clips"), FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center });
        sp.Children.Add(new TextBlock { Text = Loc.F("{0} clips", _allClips.Count), FontSize = 13, Foreground = (Brush)FindResource("TextDimBrush"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) });
        g.Children.Add(sp);
        g.MouseEnter += (_, _) => bd.Background = new SolidColorBrush(Color.FromArgb(0xB3, 0x24, 0x24, 0x2E));
        g.MouseLeave += (_, _) => bd.Background = new SolidColorBrush(Color.FromArgb(0x8C, 0x14, 0x14, 0x1C));
        g.MouseLeftButtonUp += (_, e) => { ClosePlayer(); e.Handled = true; };
        g.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { ClosePlayer(); e.Handled = true; } };
        Press.Attach(g);
        return g;
    }

    /// <summary>Lets go of the open clip before another opens (saves its trimmed picture like closing does), without showing the library in between.</summary>
    void ClosePlayerQuiet()
    {
        if (PlayerLayer.Visibility != Visibility.Visible) return;
        ClosePlayer();
    }
}
