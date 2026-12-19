using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Pulse.Ui;

/// <summary>
/// The press (the redesign): a button, game card or clip card shrinks to 0.97 in 100 ms while held and springs back
/// when let go. One handler for every button in the app, so it follows the reduced-motion setting everywhere.
/// </summary>
public static class Press
{
    static bool _installed;
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<UIElement, object> Held = new();

    public static void Install()
    {
        if (_installed) return;
        _installed = true;
        EventManager.RegisterClassHandler(typeof(Button), UIElement.PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler((s, _) => Down((UIElement)s)), true);
        EventManager.RegisterClassHandler(typeof(Button), UIElement.PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler((s, _) => Up((UIElement)s)), true);
        EventManager.RegisterClassHandler(typeof(Button), UIElement.MouseLeaveEvent, new MouseEventHandler((s, _) => Up((UIElement)s)), true);
    }

    /// <summary>Gives a card (or anything clickable that isn't a button) the same press.</summary>
    public static void Attach(UIElement el)
    {
        el.PreviewMouseLeftButtonDown += (_, _) => Down(el);
        el.PreviewMouseLeftButtonUp += (_, _) => Up(el);
        el.MouseLeave += (_, _) => Up(el);
    }

    static ScaleTransform ScaleOf(UIElement el)
    {
        // Only where nothing else uses the element's transform (entrance motion may still be on it).
        if (el.RenderTransform is ScaleTransform { IsFrozen: false } s) return s;
        if (el.RenderTransform == null || el.RenderTransform == Transform.Identity)
        {
            var t = new ScaleTransform(1, 1);
            el.RenderTransformOrigin = new Point(0.5, 0.5);
            el.RenderTransform = t;
            return t;
        }
        return null;
    }

    static void Down(UIElement el)
    {
        if (!Motion.Enabled || el is FrameworkElement { IsEnabled: false }) return;
        if (ScaleOf(el) is not { } s) return;
        Held.AddOrUpdate(el, null);
        var a = Motion.To(0.97, 100, Motion.Out);
        s.BeginAnimation(ScaleTransform.ScaleXProperty, a);
        s.BeginAnimation(ScaleTransform.ScaleYProperty, a);
    }

    static void Up(UIElement el)
    {
        if (!Held.Remove(el) || el.RenderTransform is not ScaleTransform { IsFrozen: false } s) return;
        var a = Motion.To(1, 320, new ElasticEase { EasingMode = EasingMode.EaseOut, Oscillations = 1, Springiness = 6 });
        s.BeginAnimation(ScaleTransform.ScaleXProperty, a);
        s.BeginAnimation(ScaleTransform.ScaleYProperty, a);
    }
}
