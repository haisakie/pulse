using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Pulse.Ui;

/// <summary>
/// Scrolling with the mouse wheel button, like a web browser: click the wheel over anything that scrolls and move the
/// mouse up or down; the further from where you clicked, the faster it goes. Any click, Esc or the wheel stops it.
/// Holding the wheel button and dragging works too, and stops when you let go.
/// </summary>
public static class AutoScroll
{
    static Window _window;
    static ScrollViewer _target;
    static Point _origin;
    static Popup _mark;
    static DateTime _downAt, _lastFrame;
    static bool _moved;
    static Cursor _cursorBefore;

    const double DeadZone = 12;

    /// <summary>Set while something wants the wheel button itself (a macro waiting for the button you press).</summary>
    public static bool Paused { get; set; }

    public static void Install(Window w)
    {
        _window = w;
        w.PreviewMouseDown += OnMouseDown;
        w.PreviewMouseUp += OnMouseUp;
        w.PreviewMouseWheel += (_, _) => Stop();
        w.PreviewKeyDown += (_, e) => { if (_target != null && e.Key == Key.Escape) { Stop(); e.Handled = true; } };
        w.Deactivated += (_, _) => Stop();
    }

    static void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_target != null) { Stop(); e.Handled = true; return; } // any click ends it
        if (e.ChangedButton != MouseButton.Middle || Paused) return;
        var sv = ScrollerAt(e.OriginalSource as DependencyObject);
        if (sv == null) return;
        e.Handled = true;
        _target = sv;
        _origin = e.GetPosition(_window);
        _downAt = DateTime.UtcNow;
        _lastFrame = DateTime.UtcNow;
        _moved = false;
        ShowMark();
        _cursorBefore = _window.Cursor;
        _window.Cursor = Cursors.ScrollNS;
        CompositionTarget.Rendering += Tick;
    }

    static void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_target == null || e.ChangedButton != MouseButton.Middle) return;
        e.Handled = true;
        // Held and dragged: stop on release. A quick click keeps it going until the next click.
        if (_moved && (DateTime.UtcNow - _downAt).TotalMilliseconds > 250) Stop();
    }

    /// <summary>The nearest ScrollViewer around the click that can actually scroll up or down.</summary>
    static ScrollViewer ScrollerAt(DependencyObject d)
    {
        for (; d != null; d = d is Visual || d is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
        {
            if (d is TextBoxBase) return null; // a text box keeps its own middle click (pasting in some apps)
            if (d is ScrollViewer sv && sv.ScrollableHeight > 1 && sv.VerticalScrollBarVisibility != ScrollBarVisibility.Disabled) return sv;
        }
        return null;
    }

    static void Tick(object sender, EventArgs e)
    {
        if (_target == null || !_target.IsVisible) { Stop(); return; }
        var now = DateTime.UtcNow;
        double dt = Math.Min(0.05, (now - _lastFrame).TotalSeconds);
        _lastFrame = now;
        double dy = Mouse.GetPosition(_window).Y - _origin.Y;
        if (Math.Abs(dy) <= DeadZone) return;
        _moved = true;
        // Gentle near the mark, quick further away: pixels per second.
        double over = Math.Abs(dy) - DeadZone;
        double speed = Math.Min(over * 6 + over * over * 0.08, 9000) * Math.Sign(dy);
        _target.ScrollToVerticalOffset(Math.Clamp(_target.VerticalOffset + speed * dt, 0, _target.ScrollableHeight));
    }

    static void ShowMark()
    {
        var c = new Grid { Width = 30, Height = 30, IsHitTestVisible = false };
        c.Children.Add(new Ellipse { Fill = new SolidColorBrush(Color.FromArgb(0xE6, 0x18, 0x18, 0x1D)), Stroke = new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF)), StrokeThickness = 1 });
        c.Children.Add(new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M15 6 L19 11 H11 Z M15 24 L19 19 H11 Z M15 13.5 A1.5 1.5 0 1 1 14.99 13.5"),
            Fill = (Brush)Application.Current.TryFindResource("TextBrush") ?? Brushes.White,
        });
        _mark = new Popup
        {
            Child = c, AllowsTransparency = true, Placement = PlacementMode.Relative, PlacementTarget = _window,
            HorizontalOffset = _origin.X - 15, VerticalOffset = _origin.Y - 15, IsHitTestVisible = false, IsOpen = true,
        };
    }

    public static void Stop()
    {
        if (_target == null) return;
        CompositionTarget.Rendering -= Tick;
        _target = null;
        if (_mark != null) { _mark.IsOpen = false; _mark = null; }
        if (_window != null) _window.Cursor = _cursorBefore;
    }
}
