using System.Windows;
using System.Windows.Controls;

namespace Pulse.Ui;

/// <summary>
/// The target design has no stacks of boxes: a page's parts ("Card" and "HeroCard") are open sections with a hairline
/// on top. Many pages still give their cards a side padding of their own, which without the box would indent the
/// words for no reason; this lines every section up with the page's edge instead (top and bottom padding stay).
/// A card the page fills with a colour of its own keeps its box and padding.
/// </summary>
public static class Sections
{
    static Style _card, _hero, _hover;

    public static void Install()
    {
        EventManager.RegisterClassHandler(typeof(Border), FrameworkElement.LoadedEvent, new RoutedEventHandler(OnLoaded));
    }

    static void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Border b || b.Style == null) return;
        _card ??= Application.Current.TryFindResource("Card") as Style;
        _hero ??= Application.Current.TryFindResource("HeroCard") as Style;
        _hover ??= Application.Current.TryFindResource("HoverCard") as Style;
        if (b.Style != _card && b.Style != _hero) return;
        // A colour set on the card itself means the page wants a box here: leave it.
        if (b.ReadLocalValue(Border.BackgroundProperty) != DependencyProperty.UnsetValue) return;
        var p = b.Padding;
        if (p.Left != 0 || p.Right != 0) b.Padding = new Thickness(0, p.Top, 0, p.Bottom);
    }
}
