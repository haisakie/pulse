using System.Windows;
using System.Windows.Controls;

namespace Pulse.Ui;

/// <summary>
/// One row of equal columns that adds columns as the window widens (3 at 1280 px, up to 5 on very wide screens), so
/// picture cards stay a comfortable size instead of growing huge. Children beyond the columns that fit aren't shown.
/// </summary>
public sealed class AutoColumns : Panel
{
    public AutoColumns() { ClipToBounds = true; }

    public double MinItemWidth { get; set; } = 360;
    public int MinColumns { get; set; } = 3;
    public int MaxColumns { get; set; } = 5;
    public double Gap { get; set; } = 16;

    int Columns(double w) => Math.Clamp((int)((w + Gap) / (MinItemWidth + Gap)), MinColumns, MaxColumns);

    protected override Size MeasureOverride(Size available)
    {
        double w = double.IsInfinity(available.Width) ? MinItemWidth * MinColumns + Gap * (MinColumns - 1) : available.Width;
        int n = Columns(w);
        double item = Math.Max(0, (w - Gap * (n - 1)) / n), h = 0;
        for (int i = 0; i < InternalChildren.Count; i++)
        {
            var c = InternalChildren[i];
            if (i < n) { c.Measure(new Size(item, double.PositiveInfinity)); h = Math.Max(h, c.DesiredSize.Height); }
            else c.Measure(new Size(0, 0));
        }
        return new Size(w, h);
    }

    protected override Size ArrangeOverride(Size final)
    {
        int n = Columns(final.Width);
        double item = Math.Max(0, (final.Width - Gap * (n - 1)) / n);
        for (int i = 0; i < InternalChildren.Count; i++)
            InternalChildren[i].Arrange(i < n ? new Rect(i * (item + Gap), 0, item, final.Height) : new Rect(-100000, 0, item, final.Height));   // out of sight (the panel clips)
        return final;
    }
}
