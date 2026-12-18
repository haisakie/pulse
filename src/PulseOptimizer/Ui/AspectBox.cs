using System.Windows;
using System.Windows.Controls;

namespace Pulse.Ui;

/// <summary>Keeps its child at a fixed shape (16:9 by default) at whatever width it's given: picture cards fill their
/// column and keep their shape at every window size, without code watching for size changes.</summary>
public sealed class AspectBox : Decorator
{
    /// <summary>Height as a share of the width (9/16 for wide pictures).</summary>
    public double Ratio { get; set; } = 9.0 / 16;

    protected override Size MeasureOverride(Size available)
    {
        double w = double.IsInfinity(available.Width) ? 320 : available.Width;
        var size = new Size(w, w * Ratio);
        Child?.Measure(size);
        return size;
    }

    protected override Size ArrangeOverride(Size final)
    {
        var size = new Size(final.Width, final.Width * Ratio);
        Child?.Arrange(new Rect(size));
        return size;
    }
}
