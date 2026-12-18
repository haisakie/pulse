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

    public static FrameworkElement Build(PobItem it, bool compact)
    {
        var h = ItemHelp.For(it);
        double s = compact ? 11 : 12.5;
        var sp = new StackPanel();
        sp.Children.Add(L.Text(h.BaseLine, s, L.Faint, null, true));
        if (h.AimFor.Count > 0)
        {
            sp.Children.Add(L.Text(Loc.T("Aim for"), s, L.Dim, FontWeights.SemiBold).Also(t => t.Margin = new Thickness(0, compact ? 6 : 8, 0, 2)));
            foreach (var m in h.AimFor.Take(compact ? 5 : 12))
                sp.Children.Add(L.Text("• " + m, s, Ink(it), null, true));
            if (compact && h.AimFor.Count > 5) sp.Children.Add(L.Text(Loc.F("and {0} more", h.AimFor.Count - 5), s, L.Faint));
        }
        sp.Children.Add(L.Text(Loc.T("How to get it"), s, L.Dim, FontWeights.SemiBold).Also(t => t.Margin = new Thickness(0, compact ? 6 : 8, 0, 2)));
        foreach (var w in h.Ways)
            sp.Children.Add(L.Text(w, s, L.Ink, null, true).Also(t => t.Margin = new Thickness(0, 0, 0, 3)));

        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, compact ? 6 : 10, 0, 0) };
        row.Children.Add(Link(Loc.F("Copy \"{0}\"", h.Search), s, l => { try { Clipboard.SetText(h.Search); l.Text = Loc.T("Copied"); } catch { } }));
        row.Children.Add(Link(Loc.T("Trade site"), s, _ => Open(ItemHelp.TradeSite)).Also(t => t.Margin = new Thickness(14, 0, 0, 0)));
        sp.Children.Add(row);
        return new Border
        {
            Background = L.Raised, BorderBrush = L.ChipLine, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(compact ? 6 : 10),
            Padding = compact ? new Thickness(9, 7, 9, 8) : new Thickness(14, 10, 14, 12), Margin = new Thickness(0, 4, 0, compact ? 6 : 8), Child = sp,
        };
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
