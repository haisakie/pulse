using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Pulse.Core.Poe2;
using Pulse.Pages;
using L = Pulse.Ui.Poe2Look;

namespace Pulse.Ui;

/// <summary>The "how to get it" box shown under a piece of gear when it's clicked, on the page and in the guide.</summary>
public static class Poe2ItemCard
{
    public static Brush Ink(PobItem it) => it.Rarity switch { "UNIQUE" => L.Unique, "RARE" => L.Rare, "MAGIC" => L.Magic, _ => L.Ink };

    /// <summary>The full card (the page's pop-up): name in its rarity colour, a few facts, the mods, three short steps
    /// and two buttons.</summary>
    public static FrameworkElement Build(PobItem it, Action close = null)
    {
        var h = ItemHelp.For(it);
        var sp = new StackPanel();

        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition());
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.Children.Add(L.Text(h.Title, 20, Ink(it), FontWeights.SemiBold, true, true));
        if (close != null)
        {
            var x = new TextBlock { Text = "\uE711", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 12, Foreground = L.Dim, Cursor = System.Windows.Input.Cursors.Hand,
                Padding = new Thickness(6), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(12, -2, -6, 0), ToolTip = Loc.T("Close") };
            x.MouseLeftButtonUp += (_, e) => { e.Handled = true; close(); };
            Grid.SetColumn(x, 1); top.Children.Add(x);
        }
        sp.Children.Add(top);
        if (h.Facts.Count > 0)
        {
            var facts = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            foreach (var f in h.Facts)
                facts.Children.Add(new Border { Background = L.Raised, BorderBrush = L.ChipLine, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(9, 2, 9, 3), Margin = new Thickness(0, 0, 6, 0), Child = L.Text(f, 11.5, L.Dim) });
            sp.Children.Add(facts);
        }

        if (h.AimFor.Count > 0)
        {
            sp.Children.Add(Heading(Loc.T("Mods to look for")));
            foreach (var m in h.AimFor.Take(10))
                sp.Children.Add(L.Text(m, 13, L.Ink, null, true).Also(t => t.Margin = new Thickness(0, 0, 0, 5)));
        }

        sp.Children.Add(Heading(Loc.T("How to get it")));
        foreach (var w in h.Ways)
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 9) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(58) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.Children.Add(L.Text(w.Title, 13, L.Gold, FontWeights.SemiBold));
            var t = L.Text(w.Text, 13, L.Dim, null, true);
            t.LineHeight = 19;
            Grid.SetColumn(t, 1); g.Children.Add(t);
            sp.Children.Add(g);
        }

        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        var copy = L.QuietButton(Loc.T("Copy name"));
        copy.Click += (_, _) => { try { Clipboard.SetText(h.Search); copy.Content = Loc.T("Copied"); } catch { } };
        var trade = L.QuietButton(Loc.T("Open trade site"));
        trade.Margin = new Thickness(8, 0, 0, 0);
        trade.Click += (_, _) => Open(ItemHelp.TradeSite);
        row.Children.Add(copy); row.Children.Add(trade);
        sp.Children.Add(row);
        return sp;
    }

    static TextBlock Heading(string t) => L.Text(t, 12, L.Faint, FontWeights.SemiBold).Also(x => x.Margin = new Thickness(0, 18, 0, 8));

    /// <summary>The small version for the in-game guide: facts on one line, the top mods, the steps, and copy.</summary>
    public static FrameworkElement Compact(PobItem it)
    {
        var h = ItemHelp.For(it);
        var sp = new StackPanel();
        if (h.Facts.Count > 0) sp.Children.Add(L.Text(string.Join(" · ", h.Facts), 10.5, L.Faint));
        if (h.AimFor.Count > 0)
        {
            sp.Children.Add(L.Text(Loc.T("Mods to look for"), 10.5, L.Faint).Also(t => t.Margin = new Thickness(0, 7, 0, 3)));
            foreach (var m in h.AimFor.Take(4)) sp.Children.Add(L.Text(m, 11, L.Ink).Also(t => t.Margin = new Thickness(0, 0, 0, 2)));
            if (h.AimFor.Count > 4) sp.Children.Add(L.Text(Loc.F("+{0} more on the page", h.AimFor.Count - 4), 10.5, L.Faint));
        }
        sp.Children.Add(new Border { Height = 7 });
        foreach (var w in h.Ways)
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(38) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.Children.Add(L.Text(w.Title, 11, L.Gold, FontWeights.SemiBold));
            var t = L.Text(w.Text, 11, L.Dim, null, true);
            Grid.SetColumn(t, 1); g.Children.Add(t);
            sp.Children.Add(g);
        }
        sp.Children.Add(Link(Loc.T("Copy name"), 11, l => { try { Clipboard.SetText(h.Search); l.Text = Loc.T("Copied"); } catch { } }).Also(t => t.Margin = new Thickness(38, 3, 0, 0)));
        return new Border { Background = L.Raised, CornerRadius = new CornerRadius(6), Padding = new Thickness(9, 7, 9, 8), Margin = new Thickness(0, 2, 0, 2), Child = sp };
    }

    static TextBlock Link(string text, double size, Action<TextBlock> click)
    {
        var t = L.Text(text, size, L.Gold, FontWeights.SemiBold);
        t.Cursor = System.Windows.Input.Cursors.Hand;
        t.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(t); };
        return t;
    }

    public static void Open(string url) { try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { } }

    static readonly System.Text.RegularExpressions.Regex Url = new(@"https?://[^\s<>""')\]]+", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>Fills a text block with text whose web links can be clicked.</summary>
    public static void Linkify(TextBlock tb, string text)
    {
        tb.Inlines.Clear();
        int at = 0;
        foreach (System.Text.RegularExpressions.Match m in Url.Matches(text))
        {
            if (m.Index > at) tb.Inlines.Add(new Run(text[at..m.Index]));
            var url = m.Value.TrimEnd('.', ',', ';', ':');
            var link = new Hyperlink(new Run(url)) { Foreground = L.Gold, Cursor = System.Windows.Input.Cursors.Hand, ToolTip = url };
            link.Click += (_, _) => Open(url);
            tb.Inlines.Add(link);
            at = m.Index + url.Length;
        }
        if (at < text.Length) tb.Inlines.Add(new Run(text[at..]));
    }
}
