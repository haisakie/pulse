using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Pulse.Core;

namespace Pulse.Ui;

/// <summary>
/// VALORANT stretched resolution, switched for you: on when you load into a match, back to native after. Type any
/// resolution; the ones you've used stay as chips. Shown on the VALORANT page.
/// </summary>
public static class StretchedCard
{
    public static FrameworkElement Build(FrameworkElement host)
    {
        var useButtons = new List<Button>();
        object FindResource(string k) => host.FindResource(k);
        var st = TweakEngine.State.Stretched;
        var accent = Color.FromRgb(0xFF, 0x46, 0x55);

        var title = new TextBlock { Text = Loc.T("True stretched, automatic"), FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
        var text = new TextBlock
        {
            Text = Loc.T("Vanta switches your screen to the stretched resolution the moment you load into a match, and back to native when the match ends (or VALORANT closes). The same as doing it in the NVIDIA panel each game, without the alt-tab. VALORANT itself isn't touched."),
            FontSize = 12.5, Foreground = (Brush)FindResource("TextDimBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0), MaxWidth = 640, HorizontalAlignment = HorizontalAlignment.Left,
        };
        var sw = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = st.On, VerticalAlignment = VerticalAlignment.Top };
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var words = new StackPanel();
        words.Children.Add(title);
        words.Children.Add(text);
        head.Children.Add(words);
        Grid.SetColumn(sw, 1);
        head.Children.Add(sw);

        // Type any resolution; the ones you've used stay as chips to pick again. Nothing is forced.
        var entry = new TextBox { Style = (Style)FindResource("SearchBox"), Tag = Loc.T("e.g. 1920x1440"), Width = 170, Text = $"{st.Width}x{st.Height}", ToolTip = Loc.T("Width x height, for example 1920x1440 or 1440x1080") };
        var use = new Button { Content = Loc.T("Use"), Style = (Style)FindResource("PrimaryButton"), Margin = new Thickness(8, 0, 0, 0) };
        var typeRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
        typeRow.Children.Add(new TextBlock { Text = Loc.T("Resolution"), FontSize = 12.5, Foreground = (Brush)FindResource("TextDimBrush"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
        typeRow.Children.Add(entry);
        typeRow.Children.Add(use);
        var chips = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        var note = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), MaxWidth = 640, HorizontalAlignment = HorizontalAlignment.Left, Foreground = (Brush)FindResource("TextFaintBrush") };
        void Chips()
        {
            chips.Children.Clear();
            var recent = (st.Recent ?? new()).ToList();
            if (recent.Count == 0) recent.Add($"{st.Width}x{st.Height}");
            if (recent.Count > 0) chips.Children.Add(new TextBlock { Text = Loc.T("Recent"), FontSize = 11.5, Foreground = (Brush)FindResource("TextFaintBrush"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 8) });
            foreach (var r in recent)
            {
                if (!Pulse.Core.Games.Valorant.TrueStretched.TryParse(r, out var w, out var h)) continue;
                bool on = st.Width == w && st.Height == h;
                var b = new Button { Content = $"{w}×{h}", Style = (Style)FindResource(on ? "PrimaryButton" : "GhostButton"), Margin = new Thickness(0, 0, 8, 8) };
                b.Click += (_, _) => { Pulse.Core.Games.Valorant.TrueStretched.Use(w, h); entry.Text = $"{w}x{h}"; Chips(); };
                chips.Children.Add(b);
            }
            note.Foreground = (Brush)FindResource("TextFaintBrush");
            note.Text = Pulse.Core.Games.Valorant.TrueStretched.ScreenOffers(st.Width, st.Height)
                ? Loc.F("Uses {0}×{1}. In your graphics card's panel, set scaling to Full-screen (stretch), done on the GPU, once.", st.Width, st.Height)
                : Loc.F("{0}×{1} isn't offered by your graphics card yet. Create it once as a custom resolution (NVIDIA Control Panel → Change resolution → Customize), with scaling set to Full-screen.", st.Width, st.Height);
        }
        void Apply()
        {
            if (!Pulse.Core.Games.Valorant.TrueStretched.TryParse(entry.Text, out var w, out var h))
            {
                note.Text = Loc.T("Type it as width x height, for example 1920x1440.");
                note.Foreground = new SolidColorBrush(accent);
                return;
            }
            Pulse.Core.Games.Valorant.TrueStretched.Use(w, h);
            entry.Text = $"{w}x{h}";
            Chips();
        }
        use.Click += (_, _) => Apply();
        entry.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) { Apply(); e.Handled = true; } };
        Chips();
        sw.Click += (_, _) =>
        {
            st.On = sw.IsChecked == true;
            TweakEngine.Save();
            if (!st.On) Pulse.Core.Games.Valorant.TrueStretched.LeaveMatch();
            else if (!Pulse.Core.Games.Live.ValorantMatches.Running()) Pulse.Core.Games.Valorant.TrueStretched.EnsureGameSettings();
        };

        var body = new StackPanel();
        body.Children.Add(head);
        body.Children.Add(typeRow);
        body.Children.Add(chips);
        body.Children.Add(note);
        var card = new Border
        {
            CornerRadius = new CornerRadius(12), Padding = new Thickness(22, 18, 22, 18), Margin = new Thickness(0, 0, 0, 16), BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, accent.R, accent.G, accent.B)),
            Background = new LinearGradientBrush(Color.FromArgb(0x22, accent.R, accent.G, accent.B), Color.FromArgb(0x08, accent.R, accent.G, accent.B), 45),
            Child = body,
        };

        // ── Recommendations: what each resolution is for and which pros play on it ──
        int screenH = 0;
        try
        {
            var mon = Displays.Enumerate().FirstOrDefault(m => m.IsPrimary);
            screenH = mon?.EdidNative?.Height ?? mon?.Current?.Height ?? 0;
        }
        catch { }
        var best = Pulse.Core.Games.Valorant.StretchedPicks.BestFor(screenH);
        var list = new StackPanel();
        list.Children.Add(new TextBlock { Text = Loc.T("Recommended resolutions"), FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White });
        list.Children.Add(new TextBlock
        {
            Text = screenH > 0 ? Loc.F("For your {0}p screen. Pros from ProSettings.net's VALORANT list, December 2026.", screenH) : Loc.T("Pros from ProSettings.net's VALORANT list, December 2026."),
            FontSize = 12, Foreground = (Brush)FindResource("TextFaintBrush"), Margin = new Thickness(0, 4, 0, 10),
        });
        foreach (var p in Pulse.Core.Games.Valorant.StretchedPicks.For(screenH))
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var res = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            res.Children.Add(new TextBlock { Text = $"{p.W}×{p.H}", FontFamily = (FontFamily)FindResource("DisplayFont"), FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White });
            var tags = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 0) };
            tags.Children.Add(new TextBlock { Text = p.Shape, FontSize = 11, Foreground = (Brush)FindResource("TextFaintBrush") });
            if (p == best)
                tags.Children.Add(new Border
                {
                    Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(6, 0, 6, 1), CornerRadius = new CornerRadius(3),
                    Background = (Brush)FindResource("AccentSoftBrush"),
                    Child = new TextBlock { Text = Loc.T("Best for your screen"), FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("AccentBrush") },
                });
            res.Children.Add(tags);
            row.Children.Add(res);
            var about = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
            about.Children.Add(new TextBlock { Text = Loc.T(p.Why), FontSize = 13, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("TextBrush") });
            about.Children.Add(new TextBlock
            {
                Text = p.Pros.Length == 0 ? Loc.T("No listed pros right now") : Loc.F("Used by {0}", string.Join(", ", p.Pros)),
                FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0), Foreground = (Brush)FindResource("TextDimBrush"),
            });
            Grid.SetColumn(about, 1);
            row.Children.Add(about);
            var pick = p;
            var useBtn = new Button { Content = Loc.T("Use"), Style = (Style)FindResource(st.Width == p.W && st.Height == p.H ? "PrimaryButton" : "GhostButton"), VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(16, 6, 16, 6) };
            useBtn.Click += (_, _) =>
            {
                Pulse.Core.Games.Valorant.TrueStretched.Use(pick.W, pick.H);
                entry.Text = $"{pick.W}x{pick.H}";
                Chips();
                foreach (var b in useButtons) b.Style = (Style)FindResource("GhostButton");
                useBtn.Style = (Style)FindResource("PrimaryButton");
            };
            useButtons.Add(useBtn);
            Grid.SetColumn(useBtn, 2);
            row.Children.Add(useBtn);
            list.Children.Add(new Border { BorderBrush = (Brush)FindResource("BorderBrush"), BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 12, 0, 12), Child = row });
        }
        var picks = new Border
        {
            CornerRadius = new CornerRadius(12), Padding = new Thickness(22, 18, 22, 8), BorderThickness = new Thickness(1),
            BorderBrush = (Brush)FindResource("BorderBrush"), Background = (Brush)FindResource("SurfaceBrush"), Child = list,
        };

        var all = new StackPanel();
        all.Children.Add(card);
        all.Children.Add(picks);
        return all;
    }
}
