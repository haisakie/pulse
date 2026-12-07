using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace Pulse.Ui;

/// <summary>
/// A damped spring: rushes to the target, overshoots a touch and settles, like iOS/macOS motion. Bounce 0 is a
/// smooth glide with no overshoot.
/// </summary>
public sealed class SpringEase : EasingFunctionBase
{
    public double Damping { get; set; } = 6.5;
    public double Frequency { get; set; } = 1.05;

    protected override double EaseInCore(double t)
    {
        // WPF's EaseOut is 1 − EaseInCore(1 − t), so this is the spring's remaining distance, run backwards and
        // scaled so it starts and ends exactly on the values.
        double Raw(double u) => Math.Exp(-Damping * u) * Math.Cos(2 * Math.PI * Frequency * u);
        double end = Raw(1);
        return (Raw(1 - t) - end) / (1 - end);
    }

    protected override Freezable CreateInstanceCore() => new SpringEase();
}

/// <summary>
/// Pulse's motion: one set of curves and timings, so every move in the app feels like the same app. All of it
/// answers something you did (opening a page, hovering, pressing); nothing moves on its own. Windows' "Show
/// animations" setting turned off makes all of it instant.
/// </summary>
public static class Motion
{
    /// <summary>Long, soft ease-out for things travelling across the screen.</summary>
    public static IEasingFunction Glide => new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 6 };
    /// <summary>A spring for things that snap into place (the dock pill, the underline, presses).</summary>
    public static IEasingFunction Snap => new SpringEase { EasingMode = EasingMode.EaseOut };
    public static IEasingFunction Out => new CubicEase { EasingMode = EasingMode.EaseOut };

    public static bool Enabled => SystemParameters.ClientAreaAnimation;

    /// <summary>Stretches every animation (1 = normal). Only the showcase recording changes it, to film motion smoothly
    /// on a slow build machine and play it back at normal speed.</summary>
    public static double TimeScale { get; set; } = 1;

    public static Duration Ms(double ms) => new(TimeSpan.FromMilliseconds(Enabled ? ms * TimeScale : 0));

    public static DoubleAnimation To(double to, double ms, IEasingFunction ease = null, double delay = 0)
    {
        var a = new DoubleAnimation(to, Ms(ms)) { EasingFunction = ease ?? Glide, BeginTime = TimeSpan.FromMilliseconds(Enabled ? delay * TimeScale : 0) };
        Timeline.SetDesiredFrameRate(a, MoveFps);
        return a;
    }

    public static DoubleAnimation FromTo(double from, double to, double ms, IEasingFunction ease = null, double delay = 0)
    {
        var a = new DoubleAnimation(from, to, Ms(ms)) { EasingFunction = ease ?? Glide, BeginTime = TimeSpan.FromMilliseconds(Enabled ? delay * TimeScale : 0), FillBehavior = FillBehavior.HoldEnd };
        Timeline.SetDesiredFrameRate(a, MoveFps);
        return a;
    }

    /// <summary>
    /// Frames per second for Pulse's own short moves (a page, the dock, a press): smooth on high refresh monitors, and
    /// only for the half second they last. Everything that loops (spinners, a blinking dot) runs at a low rate instead
    /// via <see cref="Idle"/>, so Pulse never redraws itself 144 times a second while you play.
    /// </summary>
    const int MoveFps = 240;   // up to the screen's own rate (a 240 Hz screen showed page moves at 120)

    /// <summary>A looping animation (spinner, pulsing dot) at a low frame rate: it reads the same and costs a fraction.</summary>
    public static T Idle<T>(T t, int fps = 30) where T : Timeline { Timeline.SetDesiredFrameRate(t, fps); return t; }

    /// <summary>Was: 144 FPS for every animation in the app. Looping ones kept the whole window redrawing at that rate
    /// while a game ran, which made Pulse choppy and could make it stop responding. Now nothing global is changed.</summary>
    public static void UseHighFrameRate() { }

    /// <summary>How long a page takes to settle; its own refresh starts then (see MainWindow.ShowBuilt).</summary>
    public const int PageSettleMs = 380;

    /// <summary>
    /// A page coming in. It's hidden first and the move starts only once the page has been laid out and drawn once,
    /// so building the page never eats the first frames of the move (that was the "junky" jump when changing tabs).
    /// Then it rises a short way from the side it sits on in the menu (dir −1 from above, +1 from below, 0 from just
    /// below) and fades up on a soft ease-out, drawn as one picture on the graphics card while it moves (BitmapCache).
    /// </summary>
    public static void EnterPage(FrameworkElement host, TranslateTransform t, int dir)
    {
        int token = ++_enterToken;
        host.BeginAnimation(UIElement.OpacityProperty, null);
        t.BeginAnimation(TranslateTransform.XProperty, null);
        t.BeginAnimation(TranslateTransform.YProperty, null);
        t.X = 0;
        if (!Enabled) { host.Opacity = 1; t.Y = 0; host.CacheMode = null; return; }
        double from = 8;   // tabs run left to right now, so every page simply rises a touch
        host.Opacity = 0;
        t.Y = from;
        bool started = false;
        void Go()
        {
            if (started || token != _enterToken) return;
            started = true;
            host.CacheMode = new BitmapCache { SnapsToDevicePixels = true, EnableClearType = false, RenderAtScale = 1 };
            var fade = FromTo(0, 1, 200, Out);
            var slide = FromTo(from, 0, 340, new QuinticEase { EasingMode = EasingMode.EaseOut });
            slide.Completed += (_, _) => { if (token == _enterToken) host.CacheMode = null; };
            host.BeginAnimation(UIElement.OpacityProperty, fade);
            t.BeginAnimation(TranslateTransform.YProperty, slide);
        }
        // Wait for layout, then for one frame to be drawn, then move. A safety timer starts it anyway after 250 ms.
        host.Dispatcher.BeginInvoke(() =>
        {
            int frames = 0;
            void OnFrame(object s, EventArgs e)
            {
                if (++frames < 2 && token == _enterToken) return;
                CompositionTarget.Rendering -= OnFrame;
                Go();
            }
            CompositionTarget.Rendering += OnFrame;
        }, System.Windows.Threading.DispatcherPriority.Loaded);
        var safety = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        safety.Tick += (_, _) => { safety.Stop(); Go(); };
        safety.Start();
    }

    static int _enterToken;

    /// <summary>The blocks of a page (or any panel) rising in one after another.</summary>
    public static void Stagger(FrameworkElement root, double startDelay = 0, int max = 9)
    {
        var panel = MainPanel(root);
        if (panel == null) return;
        int i = 0;
        foreach (UIElement child in panel.Children)
        {
            if (child.Visibility != Visibility.Visible) continue;
            if (i >= max) break;
            double delay = startDelay + i * 45;
            // FillBehavior Stop: when it's done the block is back to its own values, so the page's code stays in charge.
            var fade = FromTo(0, child.Opacity, 420, Out, delay);
            fade.FillBehavior = FillBehavior.Stop;
            child.BeginAnimation(UIElement.OpacityProperty, fade);
            var rt = child.RenderTransform;
            if (rt == null || rt == Transform.Identity || (rt is TranslateTransform mine && Ours.TryGetValue(mine, out _)))
            {
                if (rt is not TranslateTransform tt) { child.RenderTransform = tt = new TranslateTransform(); Ours.Add(tt, null); }
                var rise = FromTo(22, 0, 700, Glide, delay);
                rise.FillBehavior = FillBehavior.Stop;
                tt.BeginAnimation(TranslateTransform.YProperty, rise);
            }
            i++;
        }
    }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TranslateTransform, object> Ours = new();

    /// <summary>The page's main column: down through its scroller and single-child wrappers to the first panel
    /// with several blocks in it.</summary>
    static Panel MainPanel(object el)
    {
        for (int depth = 0; depth < 6 && el != null; depth++)
        {
            switch (el)
            {
                case Panel p when p.Children.Count > 1: return p;
                case Panel p when p.Children.Count == 1: el = p.Children[0]; break;
                case UserControl uc: el = uc.Content; break;
                case ScrollViewer sv: el = sv.Content; break;
                case ContentControl c: el = c.Content; break;
                case Border b: el = b.Child; break;
                case Decorator d: el = d.Child; break;
                default: return null;
            }
        }
        return null;
    }

    /// <summary>A number counting up to its value, easing out as it lands.</summary>
    public static void CountUp(TextBlock tb, double to, string format = "0", double ms = 900, double delay = 0)
    {
        if (!Enabled) { tb.Text = to.ToString(format); return; }
        var start = DateTime.Now.AddMilliseconds(delay);
        tb.Text = 0.ToString(format);
        EventHandler tick = null;
        tick = (_, _) =>
        {
            double t = (DateTime.Now - start).TotalMilliseconds / ms;
            if (t < 0) return;
            if (t >= 1) { tb.Text = to.ToString(format); CompositionTarget.Rendering -= tick; return; }
            double e = 1 - Math.Pow(1 - t, 4);
            tb.Text = (to * e).ToString(format);
        };
        CompositionTarget.Rendering += tick;
    }
}
